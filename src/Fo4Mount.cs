using System.Diagnostics;
using BSA_BA2_Library_DLL.BethesdaArchive.Core;

namespace FO4Preview;

// Mounts a Fallout 4 load order the way the game sees it under Mod Organizer 2, for --weapon-inspect (records and
// meshes) and --fo4-character-smoke (everything the scene draws). The mounting itself is Assets': a plugins file inside
// a Mod Organizer 2 profile mounts that instance through Mo2Instance and Assets.MountInstance; otherwise the Data
// folder and the given mod folders are mounted with Assets.Mount and the plugins file's order applied with
// Assets.ApplyArchiveLoadOrder. Both follow ArchiveLoadOrder for archives and skip .mohidden folders.
internal static class Fo4Mount
{
    public static readonly string[] BasePlugins=ImplicitPlugins.Official;

    /// <summary>What a mount found: the plugin list in load order with file paths, and counts for the log.</summary>
    internal sealed class Mounted
    {
        public Assets Assets=new();
        public Records Records=new();
        public List<(string Name,string Path)> Plugins=[];
        public List<string> Folders=[];
        public List<string> Notes=[];
        public int Mods,Archives,LooseFiles,ArchiveFiles;
        public double MountSeconds,RecordSeconds;
    }

    internal sealed class Options
    {
        /// <summary>Not used any more: the mount indexes what Assets indexes. Kept so callers still compile.</summary>
        public Func<string,bool> Wanted=Assets.Supported;
        /// <summary>Not used any more: every folder is walked whole, as Assets does. Kept so callers still compile.</summary>
        public string[]? LooseSubfolders;
        /// <summary>Not used any more: archives load by ArchiveLoadOrder's rule only. Kept so callers still compile.</summary>
        public Func<string,bool> SkipArchive=_=>false;
        /// <summary>The assets and records to fill; null makes new ones.</summary>
        public Assets? Assets;
        public Records? Records;
        /// <summary>True keeps the game folder when it is already mounted as the base of <see cref="Assets"/> and adds the
        /// mod folders on top. A Mod Organizer 2 instance always replaces the mount.</summary>
        public bool KeepMounted;
        /// <summary>Not used any more: loose files always go into the engine's file dictionary. Kept so callers still compile.</summary>
        public bool LooseIntoEngine;
        public bool LoadRecords=true;
    }

    sealed class Quiet:IProgress<string>{public void Report(string value){}}

    /// <summary>The Mod Organizer 2 instance a plugins file belongs to, when it sits in a profile folder of one
    /// (instance\profiles\name\plugins.txt), or null.</summary>
    static Mo2Instance? InstanceOf(string pluginsFile,List<string> notes)
    {
        string profile=Path.GetDirectoryName(Path.GetFullPath(pluginsFile))!;
        string instanceFolder=Path.GetFullPath(Path.Combine(profile,"..",".."));
        if(!Mo2Instance.IsInstance(instanceFolder))return null;
        var instance=Mo2Instance.Load(instanceFolder,Path.GetFileName(profile));
        if(!Path.GetFullPath(instance.ProfileFolder).Equals(profile,StringComparison.OrdinalIgnoreCase)){
            notes.Add($"{pluginsFile} is not in a profile folder of {instance.IniPath}; mounting it as a plain load order.");
            return null;
        }
        return instance;
    }

    /// <summary>Reads one file straight out of a BA2, whatever the mounted load order has in its place. For comparing a
    /// base game file with the loose file that replaces it. Null when the archive has no such path.</summary>
    public static byte[]? ReadArchiveFile(string archive,string gamePath)
    {
        gamePath=Assets.Normalize(gamePath);
        using var stream=new FileStream(archive,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var reader=new BethesdaReader(stream);
        foreach(var entry in reader.EntriesFiles)if(Assets.Normalize(entry.FullPath).Equals(gamePath,StringComparison.OrdinalIgnoreCase))return reader.ExtractToMemory(entry.Index);
        return null;
    }

    /// <summary>Mounts <paramref name="data"/> and what goes over it. With no <paramref name="modFolders"/> and a
    /// <paramref name="pluginsFile"/> in a Mod Organizer 2 profile, the instance's enabled mods and overwrite folder;
    /// otherwise the given mod folders, lowest priority first.</summary>
    public static Mounted Mount(string data,string? pluginsFile,IReadOnlyList<string> modFolders,Options? options=null)
    {
        options??=new Options();
        var mounted=new Mounted();if(options.Assets!=null)mounted.Assets=options.Assets;if(options.Records!=null)mounted.Records=options.Records;
        var assets=mounted.Assets;var quiet=new Quiet();
        var clock=Stopwatch.StartNew();
        data=Path.TrimEndingDirectorySeparator(Path.GetFullPath(data));
        var instance=modFolders.Count==0&&pluginsFile!=null?InstanceOf(pluginsFile,mounted.Notes):null;
        List<string> order;
        if(instance!=null){
            if(!Path.GetFullPath(instance.DataFolder).Equals(data,StringComparison.OrdinalIgnoreCase))
                mounted.Notes.Add($"The instance's game Data folder {instance.DataFolder} is mounted, not {data}.");
            // Task.Run keeps the awaits inside off any synchronization context of the caller.
            Task.Run(()=>assets.MountInstance(instance,quiet,rebuildClips:false)).GetAwaiter().GetResult();
            mounted.Notes.Add($"Mod Organizer 2 instance {instance.InstanceFolder}, profile {instance.Profile}: {instance.ModFolders.Count} mod folders");
            mounted.Notes.AddRange(assets.Diagnostics);
            order=instance.ActivePlugins.ToList();
        }else{
            Task.Run(async()=>{
                bool keep=options.KeepMounted&&assets.Roots.Count>0&&Path.TrimEndingDirectorySeparator(Path.GetFullPath(assets.Roots[0])).Equals(data,StringComparison.OrdinalIgnoreCase)&&assets.Instance==null;
                if(!keep)await assets.Mount(data,false,quiet,rebuildClips:false);
                foreach(string folder in modFolders)await assets.Mount(folder,true,quiet,rebuildClips:false);
            }).GetAwaiter().GetResult();
            // Plugin order: the official masters, Fallout4.ccc, then the active lines of plugins.txt. Without a plugins
            // file, every plugin at the top of the mount, masters first (.esm, .esl, .esp by name).
            order=[..BasePlugins,..ImplicitPlugins.Read([data])];
            if(pluginsFile!=null)order.AddRange(File.ReadLines(pluginsFile).Select(l=>l.Trim()).Where(l=>l.StartsWith('*')).Select(l=>l[1..].Trim()));
            else order.AddRange(assets.Paths.Where(p=>!p.Contains('\\')&&Path.GetExtension(p).ToLowerInvariant() is ".esm" or ".esl" or ".esp")
                .OrderBy(n=>Path.GetExtension(n).ToLowerInvariant() switch{".esm"=>0,".esl"=>1,_=>2}).ThenBy(n=>n,StringComparer.OrdinalIgnoreCase));
            order=order.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if(pluginsFile!=null)assets.ApplyArchiveLoadOrder(order.Where(assets.Exists),pluginsFile);
            mounted.Notes.AddRange(assets.Diagnostics);
        }
        // The plugins that are present, with their files. A missing official or Creation Club plugin is normal (not every
        // install has every DLC or every Creation Club file); a missing plugins.txt line is reported.
        var implicitNames=BasePlugins.Concat(ImplicitPlugins.Read([instance?.DataFolder??data])).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(string name in order.Distinct(StringComparer.OrdinalIgnoreCase)){
            string source=assets.Exists(name)?assets.Source(name):"";
            if(Path.IsPathRooted(source)&&File.Exists(source))mounted.Plugins.Add((name,source));
            else if(pluginsFile!=null&&!implicitNames.Contains(name))mounted.Notes.Add("Active plugin is missing: "+name);
        }
        mounted.Folders=assets.Folders.ToList();mounted.Mods=Math.Max(0,mounted.Folders.Count-1);
        var activeArchives=assets.Archives.Where(a=>a.Active).ToList();
        mounted.Archives=activeArchives.Count;mounted.ArchiveFiles=activeArchives.Sum(a=>a.Entries);
        mounted.LooseFiles=mounted.Folders.Sum(assets.LooseCount);
        mounted.MountSeconds=clock.Elapsed.TotalSeconds;clock.Restart();
        if(options.LoadRecords)mounted.Records.LoadPlugins(mounted.Plugins,assets);
        mounted.RecordSeconds=clock.Elapsed.TotalSeconds;
        return mounted;
    }
}
