using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Text;
using FO4_Base_Library;
using BSA_BA2_Library_DLL.BethesdaArchive.Core;
using Location=FO4_Base_Library.FilesDictionary_class.File_Location;

namespace FO4Preview;

public sealed record ClipEntry(string Path, string Framework, string Mod, string Group, string ConfigPath, string Config)
{
    public string SourceName {get;init;}="";
    public string VariantGroup {get;init;}="";
    public string VariantDetails {get;init;}="";
    public bool Disabled {get;init;}
    public int? Priority {get;init;}
    // The animation file this clip stands in for, from "meshes" down: an OAR clip's path with the replacer
    // folders taken out, a plain clip's own path. Clips with the same key compete for one animation.
    public string ReplacementKey {get;init;}="";
    // The folder under meshes\actors that owns the clip ("Character", "PowerArmor", "Deathclaw"); empty for a clip
    // outside meshes\actors.
    public string Actor {get;init;}="";
    // "3rd person" for <actor>\Animations, "1st person" for <actor>\_1stPerson\Animations.
    public string Perspective {get;init;}="";
    // The folders between Animations and the file, replacer folders taken out ("HuntingRifle", "Furniture\Chair").
    // Empty for a clip that sits directly in Animations.
    public string Category {get;init;}="";
    // Where a plain clip comes from: "" for the base game (its archives and the Data folder), ClipOverrides.Replacer
    // for a mod's file that takes the place of a file in the base game's archives, ClipOverrides.ModOwn for a mod's
    // file the base game does not have. Empty for replacer framework clips.
    public string Origin {get;init;}="";
    public bool FirstPerson => Perspective==ClipCatalog.FirstPersonLabel;
    public string Name => System.IO.Path.GetFileName(Path);
    public string DisplayName => Name+(Disabled?"  [disabled in OAR]":"")+(VariantDetails.Length>0?"  · "+VariantDetails:"");
    public string LibraryMod => Framework=="OAR"&&SourceName.Length>0&&SourceName!=Mod?Mod+" · "+SourceName:Mod;
    public override string ToString() => Name;
}

/// <summary>What the last mount indexed and how long each step took, in milliseconds.</summary>
public sealed record MountReport(int Folders,int Archives,int ActiveArchives,long LooseFiles,long ArchiveEntries,int Paths,long EnumerateMs,long ArchiveMs,long BuildMs,long ClipsMs,long TotalMs)
{
    public override string ToString()=>$"{Folders:N0} folders, {LooseFiles:N0} loose files, {ActiveArchives:N0} of {Archives:N0} archives active ({ArchiveEntries:N0} entries), {Paths:N0} paths; "+
        $"folders {EnumerateMs:N0} ms, archives {ArchiveMs:N0} ms, index {BuildMs:N0} ms, clips {ClipsMs:N0} ms, total {TotalMs:N0} ms";
}

// The mounted file set: the game Data folder, mod folders on top of it, and the BA2 archives the game would load.
// Precedence is the game's. Archives named by the ini resource lists come first, then the archives of each active
// plugin in load order, a later archive winning. Every loose file beats every archive, and among loose files the
// folder mounted last wins (for a Mod Organizer 2 instance that is the mod with the highest priority, then overwrite).
public sealed class Assets
{
    sealed class ArchiveIndex
    {
        public string File="",Name="";
        public Dictionary<string,Location> Entries=new(0);
        // The file as it was when it was indexed, so a remount can tell whether it changed.
        public long Length;
        public DateTime LastWriteUtc;
        // The engine's content generation the entries were stamped with; -1 when there are none.
        public int Generation=-1;
        // Entry numbers whose directory size is 0. Reading one of them gives an empty array legitimately.
        public HashSet<int> EmptyEntries=[];
    }
    sealed class Root
    {
        public string Folder="",Label="";
        // Paths relative to Folder, as they are on disk, of every file with an indexed extension.
        public string[] Files=[];
        public List<ArchiveIndex> Archives=[];
        // A base game folder added only for its archives; its loose files are not mounted.
        public bool FallbackOnly;
    }
    // The mounted folders, lowest priority first. A mount builds a new list and swaps it in when it publishes, so a
    // reader that enumerates this list (or Roots, or Diagnostics) on another thread never sees it change.
    List<Root> roots=[];
    Dictionary<string,Root>? rootLookup;
    string[]? activePlugins;
    string[] iniFiles=[];
    string orderSignature="";
    string[]? pathSnapshot;
    /// <summary>The folders the user mounted: the game Data folder first, then folders added on top. The mod folders
    /// of a mounted Mod Organizer 2 instance are not listed here; see <see cref="Instance"/> and <see cref="Folders"/>.</summary>
    public List<string> Roots {get;private set;}=[];
    /// <summary>The Mod Organizer 2 instance this mount came from, or null for a plain Data folder.</summary>
    public Mo2Instance? Instance {get;private set;}
    /// <summary>Every folder that contributes loose files, lowest priority first.</summary>
    public IEnumerable<string> Folders=>roots.Where(r=>!r.FallbackOnly).Select(r=>r.Folder);
    public long Revision {get;private set;}
    public MountReport? LastMount {get;private set;}
    public List<ClipEntry> Clips { get; } = [];
    readonly HashSet<string> droppedPaths=new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<string> DroppedPaths=>droppedPaths;
    /// <summary>Problems found while mounting and reading. A mount replaces the list with a new one.</summary>
    public List<string> Diagnostics {get;private set;}=[];
    /// <summary>Files placed over the mount by hand (test fixtures, a generated file): game path to real file. These
    /// win over everything mounted. Folder contents are not listed here; use <see cref="LooseCount"/> for those.</summary>
    public Dictionary<string,string> External {get;private set;}=new(StringComparer.OrdinalIgnoreCase);
    public IEnumerable<string> Paths
    {
        get{
            var snapshot=pathSnapshot??=FilesDictionary_class.Dictionary.Keys.ToArray();
            return External.Count==0?snapshot:snapshot.Concat(External.Keys).Distinct(StringComparer.OrdinalIgnoreCase);
        }
    }
    // The extensions that get indexed. Everything else in a mod folder or an archive is skipped while mounting.
    static readonly string[] Extensions=[".hkx",".nif",".dds",".bgsm",".bgem",".tri",".xml",".json",".txt",".ini",".toml",".yaml",".pex",".esp",".esm",".esl",
        ".wav",".xwm",".fuz",".hkt",".strings",".dlstrings",".ilstrings"];
    internal static bool Indexed(ReadOnlySpan<char> name)
    {
        var extension=Path.GetExtension(name);
        if(extension.Length<4)return false;
        foreach(string known in Extensions)if(extension.Equals(known,StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }
    public static bool Supported(string path)=>Indexed(path);
    // The engine's own scan is not used, but its lookups by extension read this list.
    static Assets()=>FilesDictionary_class.RegisterExtensions(".wav",".xwm",".fuz");
    public static string Normalize(string path) => path.Replace('/', '\\').TrimStart('\\');
    public static string GamePath(string path)
    {
        path=Normalize(path);
        foreach(string root in new[]{"textures","meshes"}){
            int at=path.IndexOf("\\"+root+"\\",StringComparison.OrdinalIgnoreCase);
            if(at>=0)return path[(at+1)..];
        }
        return path;
    }
    public bool Exists(string path)
    {
        if(System.IO.Path.IsPathRooted(path))return File.Exists(path);
        path=Normalize(path);
        return External.ContainsKey(path)||FilesDictionary_class.Dictionary.ContainsKey(path);
    }
    public byte[] Read(string path)
    {
        if (System.IO.Path.IsPathRooted(path)) return File.ReadAllBytes(path);
        path = Normalize(path);
        if (External.TryGetValue(path, out var actual)) return File.ReadAllBytes(actual);
        if (FilesDictionary_class.Dictionary.TryGetValue(path, out var loc)){
            if(loc.IsLosseFile)return File.ReadAllBytes(loc.FullPath);
            var bytes=loc.GetBytes();
            // The engine returns an empty array for every extraction failure. An entry the archive directory gives a
            // size must not read as an empty file.
            if(bytes.Length==0&&activeOrder.Find(a=>a.File.Equals(loc.BA2File,StringComparison.OrdinalIgnoreCase)) is {} archive&&!archive.EmptyEntries.Contains(loc.Index))
                throw ArchiveReadFailure(path,archive.File);
            return bytes;
        }
        throw new FileNotFoundException("Asset is not present in the mounted files", path);
    }
    // Archive entries already reported, so each failure adds one line to Diagnostics. Cleared when a mount publishes.
    readonly HashSet<string> failedReads=new(StringComparer.OrdinalIgnoreCase);
    InvalidDataException ArchiveReadFailure(string path,string archive)
    {
        string message=$"Could not read {path} from archive {archive}: the archive lists it with a size, but extracting it returned no bytes (damaged or unsupported entry).";
        lock(failedReads)if(failedReads.Add(archive+"|"+path))Diagnostics.Add(message);
        return new InvalidDataException(message);
    }
    public string Text(string path) => Encoding.UTF8.GetString(Read(path)).TrimStart('\uFEFF');
    /// <summary>The real file behind a game path: the loose file, or the archive that holds it.</summary>
    public string Source(string path)
    {
        if (External.TryGetValue(Normalize(path), out var ext)) return ext;
        if (FilesDictionary_class.Dictionary.TryGetValue(Normalize(path), out var loc)) return string.IsNullOrEmpty(loc.BA2File) ? loc.FullPath : loc.BA2File;
        return path;
    }
    HashSet<string>? baseGamePaths;long baseGameRevision=-1;
    static bool BaseGameArchive(string name)=>name.StartsWith("Fallout4 - ",StringComparison.OrdinalIgnoreCase)||name.StartsWith("DLC",StringComparison.OrdinalIgnoreCase);
    /// <summary>True when one of the game's own archives (Fallout4 - *.ba2, DLC*.ba2) holds this path, whether or
    /// not that copy is the one that wins.</summary>
    public bool InBaseGame(string path)
    {
        if(baseGamePaths==null||baseGameRevision!=Revision){
            var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var archive in roots.SelectMany(r=>r.Archives))if(BaseGameArchive(archive.Name))foreach(string key in archive.Entries.Keys)set.Add(Normalize(key));
            baseGamePaths=set;baseGameRevision=Revision;
        }
        return baseGamePaths.Contains(Normalize(path));
    }
    /// <summary>True when the winning copy of a game path comes from a mod: a loose file or an archive in a mounted
    /// folder other than the game Data folder. A file dropped in from outside is not a mod's.</summary>
    public bool FromMod(string path)
    {
        string key=Normalize(path);
        if(External.ContainsKey(key)||!FilesDictionary_class.Dictionary.TryGetValue(key,out var loc))return false;
        string folder=loc.IsLosseFile?loc.LooseRoot??"":System.IO.Path.GetDirectoryName(loc.BA2File)??"";
        var found=roots.FindLast(r=>r.Folder.Equals(folder,StringComparison.OrdinalIgnoreCase));
        return found!=null&&!found.FallbackOnly&&!found.Folder.Equals(DataFolder,StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>True when the winning copy of a game path sits inside an archive.</summary>
    public bool FromArchive(string path)=>!External.ContainsKey(Normalize(path))&&FilesDictionary_class.Dictionary.TryGetValue(Normalize(path),out var loc)&&!loc.IsLosseFile;
    /// <summary>The name to show for where a game path comes from: the mod folder, or for a file in an archive of the
    /// game Data folder the archive's file name.</summary>
    public string SourceLabel(string path)
    {
        string key=Normalize(path);
        if(!External.ContainsKey(key)&&FilesDictionary_class.Dictionary.TryGetValue(key,out var loc)){
            string folder=loc.IsLosseFile?loc.LooseRoot??"":System.IO.Path.GetDirectoryName(loc.BA2File)??"";
            if(rootLookup==null){
                var lookup=new Dictionary<string,Root>(StringComparer.OrdinalIgnoreCase);foreach(var r in roots)lookup[r.Folder]=r;
                rootLookup=lookup;
            }
            if(rootLookup.TryGetValue(folder,out var root))return !loc.IsLosseFile&&(root.FallbackOnly||root.Folder.Equals(DataFolder,StringComparison.OrdinalIgnoreCase))?System.IO.Path.GetFileName(loc.BA2File):root.Label;
        }
        string source=Source(path);
        foreach(string root in Roots.OrderByDescending(r=>r.Length))
            if(source.StartsWith(root.TrimEnd('\\','/')+"\\",StringComparison.OrdinalIgnoreCase))
                return System.IO.Path.GetFileName(root.TrimEnd('\\','/'));
        if(System.IO.Path.IsPathRooted(source)){
            if(source.EndsWith(".ba2",StringComparison.OrdinalIgnoreCase))return System.IO.Path.GetFileName(source);
            int meshes=source.IndexOf("\\meshes\\",StringComparison.OrdinalIgnoreCase);
            if(meshes>0)return System.IO.Path.GetFileName(source[..meshes]);
        }
        return "Mounted Data";
    }
    /// <summary>How many loose files a mounted folder holds (winners and overridden files alike).</summary>
    /// <summary>The relative paths of the indexed loose files in one mounted folder.</summary>
    public IReadOnlyList<string> LooseFiles(string folder)=>roots.FindLast(r=>!r.FallbackOnly&&r.Folder.Equals(Clean(folder),StringComparison.OrdinalIgnoreCase))?.Files??[];
    /// <summary>The active archives that hold a game path, in load order (the last one is the archive that wins).</summary>
    public IEnumerable<string> ArchivesHolding(string path){string key=Normalize(path);return activeOrder.Where(a=>a.Entries.ContainsKey(key)).Select(a=>a.File);}
    List<ArchiveIndex> activeOrder=[];
    public int LooseCount(string folder)=>roots.FindLast(r=>!r.FallbackOnly&&r.Folder.Equals(Clean(folder),StringComparison.OrdinalIgnoreCase))?.Files.Length??0;
    /// <summary>The archives found at the top of the mounted folders: the active ones in the order they load, then the
    /// ones no active plugin or ini list loads.</summary>
    public IReadOnlyList<(string File,bool Active,int Entries)> Archives {get;private set;}=[];
    public void Reset()
    {
        Roots=[];roots=[];rootLookup=null;Instance=null;activePlugins=null;iniFiles=[];orderSignature="";External=new(StringComparer.OrdinalIgnoreCase);Diagnostics=[];Clips.Clear();droppedPaths.Clear();
        lock(failedReads)failedReads.Clear();
        FilesDictionary_class.Dictionary.Clear();pathSnapshot=null;Archives=[];activeOrder=[];LastMount=null;Revision++;
    }
    static string Clean(string folder)=>System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(folder));
    // One pass over a folder: the relative path of every file with an indexed extension, plus the .ba2 files at the top.
    static (string[] Files,string[] Archives) Enumerate(string folder)
    {
        int skip=folder.Length+1;
        var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
        var found=new FileSystemEnumerable<string>(folder,(ref FileSystemEntry entry)=>{
            var directory=entry.Directory;
            return directory.Length>skip?string.Concat(directory[skip..],"\\",entry.FileName):entry.FileName.ToString();
        },options){ShouldIncludePredicate=(ref FileSystemEntry entry)=>!entry.IsDirectory&&(Indexed(entry.FileName)||
            entry.Directory.Length<skip&&System.IO.Path.GetExtension(entry.FileName).Equals(".ba2",StringComparison.OrdinalIgnoreCase)),
            // Mod Organizer hides a folder from the game by renaming it with this suffix.
            ShouldRecursePredicate=(ref FileSystemEntry entry)=>!entry.FileName.EndsWith(".mohidden",StringComparison.OrdinalIgnoreCase)};
        List<string> files=[],archives=[];
        foreach(string path in found){
            if(path.EndsWith(".ba2",StringComparison.OrdinalIgnoreCase))archives.Add(System.IO.Path.Combine(folder,path));else files.Add(path);
        }
        archives.Sort(StringComparer.OrdinalIgnoreCase);
        return (files.ToArray(),archives.ToArray());
    }
    static ArchiveIndex ReadArchive(string file)
    {
        // The size and time are taken before the read: a change made while reading shows up as a change next time.
        var info=new FileInfo(file);long length=info.Length;var written=info.LastWriteTimeUtc;
        List<KeyValuePair<string,int>> index=[];HashSet<int> empty=[];
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var reader=new BethesdaReader(stream))
            foreach(var entry in reader.EntriesFiles){
                string path=Normalize(entry.FullPath);
                if(!Indexed(path)||System.IO.Path.IsPathRooted(path)||path.Contains("..")&&path.Split('\\').Any(p=>p==".."))continue;
                index.Add(new(path,entry.Index));
                if(entry.DecompressedSize==0)empty.Add(entry.Index);
            }
        var entries=FilesDictionary_class.BuildExternalArchiveLocations(file,index,0);
        return new ArchiveIndex{File=file,Name=System.IO.Path.GetFileName(file),Entries=entries,Length=length,LastWriteUtc=written,
            Generation=entries.Values.FirstOrDefault()?.ArchiveGen??-1,EmptyEntries=empty};
    }
    // An archive whose file has the same length and write time as when it was indexed keeps its index. Indexing it
    // again would bump its generation in the engine's file dictionary, and until the new index is published every read
    // through the old one would come back empty (about 3 s while a 644 archive instance remounts). The generation check
    // catches anyone else having re-stamped the archive in between.
    static ArchiveIndex ReadOrReuse(string file,IReadOnlyDictionary<string,ArchiveIndex> indexed)
    {
        if(indexed.TryGetValue(file,out var known)){
            var info=new FileInfo(file);
            if(info.Exists&&info.Length==known.Length&&info.LastWriteTimeUtc==known.LastWriteUtc&&(known.Entries.Count==0||FilesDictionary_class.CurrentArchiveGeneration(file)==known.Generation))return known;
        }
        return ReadArchive(file);
    }
    // The archives the current mount holds, by full path, for ReadOrReuse.
    Dictionary<string,ArchiveIndex> IndexedArchives()
    {
        var map=new Dictionary<string,ArchiveIndex>(StringComparer.OrdinalIgnoreCase);
        foreach(var root in roots)foreach(var archive in root.Archives)map[archive.File]=archive;
        return map;
    }
    // Lists a folder and reads the directory of each archive at its top. A failed archive is reported and left out.
    static Root Index(string folder,ConcurrentQueue<string> problems,IReadOnlyDictionary<string,ArchiveIndex> indexed,bool loose=true)
    {
        var (files,archives)=loose?Enumerate(folder):([],Directory.EnumerateFiles(folder,"*.ba2",SearchOption.TopDirectoryOnly).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).ToArray());
        var root=new Root{Folder=folder,Label=System.IO.Path.GetFileName(folder),Files=files,FallbackOnly=!loose};
        var read=new ArchiveIndex?[archives.Length];
        Parallel.For(0,archives.Length,new ParallelOptions{MaxDegreeOfParallelism=Workers},i=>{
            try{read[i]=ReadOrReuse(archives[i],indexed);}
            catch(Exception ex){problems.Enqueue("Could not mount archive "+archives[i]+": "+ex.Message);}
        });
        root.Archives.AddRange(read.Where(a=>a!=null)!);
        return root;
    }
    static int Workers=>Math.Clamp(Environment.ProcessorCount,2,16);
    string? DataFolder=>roots.Find(r=>!r.FallbackOnly)?.Folder;
    // The plugin order to assume when no profile was given: the official masters, the Creation Club list, then the
    // rest of the plugins present, masters first.
    static string[] InferredPlugins(List<Root> mount)
    {
        var present=mount.Where(r=>!r.FallbackOnly).SelectMany(r=>r.Files).Where(f=>!f.Contains('\\')&&System.IO.Path.GetExtension(f).ToLowerInvariant() is ".esm" or ".esl" or ".esp")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        int Rank(string name)=>System.IO.Path.GetExtension(name).ToLowerInvariant() switch{".esm"=>0,".esl"=>1,_=>2};
        string? data=mount.Find(r=>!r.FallbackOnly)?.Folder;
        return ImplicitPlugins.Official.Concat(ImplicitPlugins.Read(data is {}?[data]:[])).Where(present.Contains)
            .Concat(present.OrderBy(Rank).ThenBy(n=>n,StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    // Works out which archives of the mount <paramref name="next"/> load and in what order, then rebuilds the path index
    // from the highest priority down, so only the winning copy of each path costs an entry. Nothing that readers see
    // changes until the end: then the new folder list, plugins, ini files and diagnostics are swapped in together,
    // <paramref name="commit"/> runs, and, when the order changed or <paramref name="force"/> is set, the new index is
    // published. If anything throws before that, the previous mount stays whole. Returns false when the index was not
    // rebuilt.
    bool Rebuild(List<Root> next,string[]? plugins,string[] inis,List<string> diagnostics,bool force,Action? commit,out long archiveEntries,out int active)
    {
        // An archive name is one virtual Data file: the copy in the folder mounted last replaces the others whole.
        var byName=new Dictionary<string,ArchiveIndex>(StringComparer.OrdinalIgnoreCase);
        foreach(var root in next)foreach(var archive in root.Archives)byName[archive.Name]=archive;
        // Without a profile every archive loads. The folder mounted last wins, like loose files; inside one folder the
        // archives follow the plugins found, then the name.
        var inferred=plugins==null?InferredPlugins(next).Select((p,i)=>(Name:System.IO.Path.GetFileNameWithoutExtension(p),i)).GroupBy(p=>p.Name,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First().i,StringComparer.OrdinalIgnoreCase):null;
        var names=next.SelectMany(r=>r.Archives.Where(a=>byName[a.Name]==a).Select(a=>a.Name)
            .OrderBy(n=>inferred!=null&&inferred.TryGetValue(ArchiveLoadOrder.Owner(n),out int rank)?rank:int.MaxValue).ThenBy(ArchiveLoadOrder.ComponentRank).ThenBy(n=>n,StringComparer.OrdinalIgnoreCase)).ToList();
        string? data=next.Find(r=>!r.FallbackOnly)?.Folder;
        var useInis=inis.Length>0?inis:data!=null?ArchiveLoadOrder.DefaultIniFiles(data):[];
        var order=ArchiveLoadOrder.Build(names,plugins??[],useInis,plugins==null,out bool usedIni).Select(n=>byName[n]).ToList();
        diagnostics.RemoveAll(d=>d.StartsWith("Archive load order:",StringComparison.Ordinal));
        if(!usedIni&&names.Count>0&&plugins!=null&&data!=null&&File.Exists(System.IO.Path.Combine(data,"Fallout4.esm")))diagnostics.Add("Archive load order: no Fallout4.ini with archive lists was found for the profile; the shipped Fallout4 - *.ba2 lists are used, followed by active plugin archives.");
        archiveEntries=order.Sum(a=>(long)a.Entries.Count);active=order.Count;
        string signature=string.Join("|",order.Select(a=>a.File));
        bool rebuild=force||signature!=orderSignature;
        ConcurrentDictionary<string,Location>? index=null;(string File,bool Active,int Entries)[]? listing=null;
        if(rebuild){
            var activeSet=order.ToHashSet();
            listing=order.Select(a=>(a.File,true,a.Entries.Count)).Concat(next.SelectMany(r=>r.Archives).Where(a=>!activeSet.Contains(a)).Select(a=>(a.File,false,a.Entries.Count))).ToArray();
            long capacity=Math.Min(int.MaxValue/4,next.Sum(r=>(long)r.Files.Length)+archiveEntries);
            index=new ConcurrentDictionary<string,Location>(Workers,(int)capacity,StringComparer.OrdinalIgnoreCase);
            for(int r=next.Count-1;r>=0;r--){
                var root=next[r];
                foreach(string file in root.Files)index.GetOrAdd(file,static (key,folder)=>new Location{FullPath=key,LooseRoot=folder,BA2File="",Index=-1,SourceOrder=int.MaxValue},root.Folder);
            }
            for(int a=order.Count-1;a>=0;a--)foreach(var (key,location) in order[a].Entries)index.TryAdd(key,location);
        }
        // Publish.
        roots=next;rootLookup=null;activePlugins=plugins;iniFiles=inis;Diagnostics=diagnostics;
        commit?.Invoke();
        if(!rebuild)return false;
        lock(failedReads)failedReads.Clear();
        orderSignature=signature;activeOrder=order;Archives=listing!;
        FilesDictionary_class.PublishHostIndex(data??"",index!);
        pathSnapshot=null;Revision++;
        return true;
    }
    public async Task Mount(string folder, bool overlay, IProgress<string> progress,bool rebuildClips=true)
    {
        folder = Clean(folder);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        var total=Stopwatch.StartNew();long listed=0,built=0,entries=0;int active=0;
        progress.Report(overlay?"Indexing "+folder:"Indexing loose files and archives…");
        await Task.Run(()=>{
            var problems=new ConcurrentQueue<string>();
            var root=Index(folder,problems,IndexedArchives());listed=total.ElapsedMilliseconds;
            // Mounting a folder again re-indexes it on top; it is listed once, so a saved session does not mount it twice.
            var next=overlay?roots.Where(r=>r.FallbackOnly||!r.Folder.Equals(folder,StringComparison.OrdinalIgnoreCase)).ToList():[];next.Add(root);
            var folders=overlay?Roots.Where(r=>!Clean(r).Equals(folder,StringComparison.OrdinalIgnoreCase)).ToList():[];folders.Add(folder);
            var diagnostics=overlay?new List<string>(Diagnostics):[];diagnostics.AddRange(problems);
            Rebuild(next,overlay?activePlugins:null,overlay?iniFiles:[],diagnostics,true,()=>{
                Roots=folders;
                if(!overlay){Instance=null;External=new(StringComparer.OrdinalIgnoreCase);}
            },out entries,out active);
            built=total.ElapsedMilliseconds-listed;
        });
        long clips=0;
        if(rebuildClips){var watch=Stopwatch.StartNew();await Task.Run(RebuildClips);clips=watch.ElapsedMilliseconds;}
        LastMount=Report(0,listed,built,clips,total.ElapsedMilliseconds,entries,active);
    }
    MountReport Report(long archiveMs,long listed,long built,long clips,long total,long entries,int active)=>
        new(roots.Count(r=>!r.FallbackOnly),roots.Sum(r=>r.Archives.Count),active,roots.Sum(r=>(long)r.Files.Length),entries,FilesDictionary_class.Dictionary.Count,listed,archiveMs,built,clips,total);
    /// <summary>Mounts a whole Mod Organizer 2 profile in one step: the game Data folder, every enabled mod folder in
    /// priority order, the overwrite folder, and the archives the profile's plugins and ini files load.</summary>
    public async Task MountInstance(Mo2Instance instance,IProgress<string> progress,bool rebuildClips=true)
    {
        if(!Directory.Exists(instance.DataFolder))throw new DirectoryNotFoundException(instance.DataFolder);
        var total=Stopwatch.StartNew();long listed=0,archiveMs=0,built=0,entries=0;int active=0;
        progress.Report($"Indexing {instance.ModFolders.Count:N0} mod folders of {instance.Profile}…");
        await Task.Run(()=>{
            var problems=new ConcurrentQueue<string>();
            var folders=new List<(string Folder,string Label)>{(Clean(instance.DataFolder),"Data")};
            folders.AddRange(instance.ModFolders.Select(m=>(Clean(m),System.IO.Path.GetFileName(Clean(m)))));
            if(Directory.Exists(instance.OverwriteFolder))folders.Add((Clean(instance.OverwriteFolder),"Overwrite"));
            var listings=new (string[] Files,string[] Archives)[folders.Count];
            Parallel.For(0,folders.Count,new ParallelOptions{MaxDegreeOfParallelism=Workers},i=>{
                try{listings[i]=Enumerate(folders[i].Folder);}
                catch(Exception ex){listings[i]=([],[]);problems.Enqueue("Could not list "+folders[i].Folder+": "+ex.Message);}
            });
            listed=total.ElapsedMilliseconds;
            // Only the copy of an archive that Mod Organizer would show the game is read: the one in the folder with the
            // highest priority. Of those, only the archives the game loads are read: the ones the ini lists name and the
            // exact Main, Textures and voice archives of each active plugin.
            var plugins=instance.ActivePlugins.ToArray();var inis=instance.IniFiles.ToArray();
            var winner=new Dictionary<string,(int Folder,string File)>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<folders.Count;i++)foreach(string file in listings[i].Archives)winner[System.IO.Path.GetFileName(file)]=(i,file);
            var loads=ArchiveLoadOrder.Build(winner.Keys.ToList(),plugins,inis,false,out _).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var wanted=winner.Where(p=>loads.Contains(p.Key)).Select(p=>p.Value).ToArray();
            var indexed=IndexedArchives();
            var read=new ArchiveIndex?[wanted.Length];
            Parallel.For(0,wanted.Length,new ParallelOptions{MaxDegreeOfParallelism=Workers},i=>{
                try{read[i]=ReadOrReuse(wanted[i].File,indexed);}
                catch(Exception ex){problems.Enqueue("Could not mount archive "+wanted[i].File+": "+ex.Message);}
            });
            archiveMs=total.ElapsedMilliseconds-listed;
            var next=new List<Root>(folders.Count);
            for(int i=0;i<folders.Count;i++){
                var root=new Root{Folder=folders[i].Folder,Label=folders[i].Label,Files=listings[i].Files};
                for(int a=0;a<wanted.Length;a++)if(wanted[a].Folder==i&&read[a]!=null)root.Archives.Add(read[a]!);
                next.Add(root);
            }
            var diagnostics=new List<string>(problems);diagnostics.AddRange(instance.Diagnostics);
            Rebuild(next,plugins,inis,diagnostics,true,()=>{Roots=[folders[0].Folder];Instance=instance;External=new(StringComparer.OrdinalIgnoreCase);},out entries,out active);
            built=total.ElapsedMilliseconds-listed-archiveMs;
        });
        long clips=0;
        if(rebuildClips){var watch=Stopwatch.StartNew();await Task.Run(RebuildClips);clips=watch.ElapsedMilliseconds;}
        LastMount=Report(archiveMs,listed,built,clips,total.ElapsedMilliseconds,entries,active);
    }
    /// <summary>What to save so the mount can be made again later: for a Mod Organizer 2 instance its ModOrganizer.ini
    /// and profile as "path|profile", then the folders added on top; otherwise the mounted folders. Each entry is
    /// something <see cref="MountAny"/> accepts, the first with overlay off and the rest with overlay on.</summary>
    public IReadOnlyList<string> SessionRoots=>Instance==null?Roots.ToArray():[Instance.IniPath+"|"+Instance.Profile,..Roots.Skip(1)];
    /// <summary>Mounts a Data folder, a mod folder, or a Mod Organizer 2 instance, whichever <paramref name="path"/>
    /// is. An instance is named by its folder, its ModOrganizer.ini, or "ini path|profile name", and always replaces
    /// what is mounted. After an instance mount <see cref="Instance"/> is set; load records with its PluginsFile.</summary>
    public Task MountAny(string path,bool overlay,IProgress<string> progress,bool rebuildClips=true)
    {
        string? profile=null;int bar=path.IndexOf('|');
        if(bar>0){profile=path[(bar+1)..];path=path[..bar];}
        if(!Mo2Instance.IsInstance(path))return Mount(path,overlay,progress,rebuildClips);
        if(overlay)throw new InvalidOperationException("A Mod Organizer 2 instance is a whole load order and cannot be added on top of another source. Open it as the base instead.");
        return MountInstance(Mo2Instance.Load(path,profile),progress,rebuildClips);
    }
    /// <summary>Mounts again whatever is mounted now: the Mod Organizer 2 profile when there is one, otherwise each
    /// listed folder in order. Folders added on top of an instance are kept.</summary>
    public async Task Remount(IProgress<string> progress,bool rebuildClips=true)
    {
        var folders=Roots.ToArray();var instance=Instance;
        if(instance!=null){
            await MountInstance(Mo2Instance.Load(instance.IniPath,instance.Profile),progress,rebuildClips&&folders.Length<=1);
            for(int i=1;i<folders.Length;i++)await Mount(folders[i],true,progress,rebuildClips&&i==folders.Length-1);
        }else for(int i=0;i<folders.Length;i++)await Mount(folders[i],i>0,progress,rebuildClips&&i==folders.Length-1);
    }
    /// <summary>Adds the .ba2 archives at the top of <paramref name="folder"/> (a game Data folder) to a mount that has
    /// none of its own, for example a single mod folder opened by itself. The folder's loose files are not mounted, and
    /// an archive name a mounted folder already provides is left alone. The archives take their normal place in the
    /// load order, which for base game archives is below every mod. Returns archives read and paths added.</summary>
    public (int Archives,int Files) AddFallbackArchives(string folder)
    {
        folder=Clean(folder);
        var problems=new ConcurrentQueue<string>();
        var root=Index(folder,problems,IndexedArchives(),loose:false);
        var diagnostics=new List<string>(Diagnostics);
        foreach(string problem in problems)diagnostics.Add(problem.Replace("Could not mount archive","Could not read base archive"));
        int before=FilesDictionary_class.Dictionary.Count;
        var mounted=roots.Where(r=>!r.FallbackOnly).SelectMany(r=>r.Archives).Select(a=>a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        root.Archives.RemoveAll(a=>mounted.Contains(a.Name));
        var next=roots.Where(r=>!(r.FallbackOnly&&r.Folder.Equals(folder,StringComparison.OrdinalIgnoreCase))).ToList();next.Insert(0,root);
        Rebuild(next,activePlugins,iniFiles,diagnostics,true,null,out _,out _);
        return (root.Archives.Count,FilesDictionary_class.Dictionary.Count-before);
    }
    /// <summary>Sets the active plugins, in load order, and the profile they came from. Archives of plugins that are
    /// not in the list stop contributing files. The ini files beside <paramref name="profileFile"/> name the base archives.</summary>
    public void ApplyArchiveLoadOrder(IEnumerable<string> plugins,string profileFile)
    {
        var inis=Instance==null||!Instance.PluginsFile.Equals(profileFile,StringComparison.OrdinalIgnoreCase)?ArchiveLoadOrder.IniFilesBeside(profileFile,DataFolder):iniFiles;
        if(Rebuild(roots,plugins.ToArray(),inis,new List<string>(Diagnostics),false,null,out _,out _))RebuildClips();
    }
    public void RebuildClips()
    {
        Clips.Clear();
        var catalog=new ClipCatalog(this);
        Clips.AddRange(catalog.Build());
        Diagnostics.RemoveAll(d=>d.StartsWith("Dropped animation unavailable: ",StringComparison.Ordinal));
        foreach(var file in droppedPaths) {
            if(!File.Exists(file)){Diagnostics.Add("Dropped animation unavailable: "+file);continue;}
            if(!Clips.Any(c=>c.Path.Equals(file,StringComparison.OrdinalIgnoreCase)))Clips.Add(DescribeDropped(file));
        }
        Clips.Sort((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.Path,b.Path));
    }
    public ClipEntry Describe(string path)=>new ClipCatalog(this).Describe(path);
    public ClipEntry Drop(string file)
    {
        file=System.IO.Path.GetFullPath(file);
        if(!file.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Drop HKX animation files or a folder containing them.");
        if(!File.Exists(file))throw new FileNotFoundException("Dropped animation does not exist.",file);
        var clip=DescribeDropped(file);
        droppedPaths.Add(file);
        if(!Clips.Any(c=>c.Path.Equals(file,StringComparison.OrdinalIgnoreCase))) Clips.Add(clip);
        return clip;
    }
    public void RestoreDroppedPaths(IEnumerable<string> paths)
    {
        foreach(var path in paths) {
            try {
                var file=Path.GetFullPath(path);
                if(file.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase))droppedPaths.Add(file);
            }catch(ArgumentException){ }catch(NotSupportedException){ }
        }
        RebuildClips();
    }
    ClipEntry DescribeDropped(string file)
    {
        var recognized=Describe(file);
        return recognized.Framework=="OAR"?recognized:recognized with{Framework="Dropped",Mod="External animations",Group=System.IO.Path.GetDirectoryName(file) ?? "",ConfigPath="",
            Config="External animation; original file is read without moving or converting it.",SourceName="",ReplacementKey=""};
    }
}
