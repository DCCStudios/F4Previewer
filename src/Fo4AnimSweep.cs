using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using FO4_Base_Library;

namespace FO4Preview;

// Window-less checks over Fallout 4 HKX files.
//   --hkx-sweep <folder or .ba2> [more]   loads every .hkx, classifies it and decodes every animation clip
//   --ba2-extract <archive.ba2> <output folder> [path filter ...]   copies matching files out of an archive
// The sweep writes hkx-sweep.txt, hkx-sweep.json and fo4-annotation-vocabulary.txt beside the exe.
public static class Fo4AnimSweep
{
    public sealed record Row(string Source,string Path,string Kind,string? Class,string? Error,double Duration,int Frames,double Fps,int Tracks,int FloatTracks,int BlendHint,string? Skeleton,int Annotations,string Motion,double MotionDistance,double MotionYawDegrees,string? Warning,int MaxBone=-1)
    {
        // Filled after the sweep: the skeleton the path resolves to and whether the clip fits it.
        public string? SkeletonFile {get;set;}
        public string? SkeletonFit {get;set;}
    }

    static IEnumerable<(string Source,string Path,Func<byte[]> Read)> Files(string root)
    {
        if(File.Exists(root)&&root.EndsWith(".ba2",StringComparison.OrdinalIgnoreCase)){
            var stream=new FileStream(root,FileMode.Open,FileAccess.Read,FileShare.Read);
            var reader=new BSA_BA2_Library_DLL.BethesdaArchive.Core.BethesdaReader(stream);
            foreach(var entry in reader.EntriesFiles){
                if(!entry.FullPath.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase))continue;
                int index=entry.Index;yield return (Path.GetFileName(root),entry.FullPath.Replace('/','\\'),()=>reader.ExtractToMemory(index));
            }
            reader.Dispose();stream.Dispose();yield break;
        }
        if(File.Exists(root)){yield return (Path.GetDirectoryName(root)??"",Path.GetFileName(root),()=>File.ReadAllBytes(root));yield break;}
        foreach(string file in Directory.EnumerateFiles(root,"*.hkx",SearchOption.AllDirectories))
            yield return (root,Path.GetRelativePath(root,file),()=>File.ReadAllBytes(file));
    }
    // What a Havok file is, from the classes it holds. An animation container with clips is an animation; one with
    // only skeletons is a skeleton; the hkb classes mark the behavior project files.
    public static string Classify(HkxObjectGraph_Class graph,out string? animationClass)
    {
        animationClass=null;
        var names=graph.Objects.Select(o=>o.ClassName??"").ToHashSet(StringComparer.Ordinal);
        var declared=graph.AnimacionesDeclaradas([]);
        if(declared.Count>0){animationClass=string.Join("+",declared.Select(o=>o.ClassName).Distinct());return "animation";}
        if(names.Contains("hkbBehaviorGraph"))return "behavior graph";
        if(names.Contains("hkbCharacterData"))return "character";
        if(names.Contains("hkbProjectData"))return "project";
        if(names.Contains("hkaSkeleton"))return "skeleton";
        if(names.Any(n=>n.StartsWith("hkp",StringComparison.Ordinal)||n.StartsWith("hknp",StringComparison.Ordinal)))return "physics";
        return "other ("+string.Join(", ",names.Where(n=>n!="hkRootLevelContainer").OrderBy(n=>n).Take(4))+")";
    }
    // Checks every decoded sample: finite numbers and unit rotations. Returns a warning or null.
    public static string? CheckSamples(HkxAnimacionDescomprimida_Class decoded,bool additive)
    {
        int bad=0,offUnit=0;double worst=0;
        foreach(var t in decoded.TrackTransforms){
            if(t==null||t.Length<12){bad++;continue;}
            bool finite=true;for(int i=0;i<11;i++)if(i!=3&&!float.IsFinite(t[i])){finite=false;break;}
            if(!finite){bad++;continue;}
            double length=Math.Sqrt(t[4]*(double)t[4]+t[5]*(double)t[5]+t[6]*(double)t[6]+t[7]*(double)t[7]);
            double error=Math.Abs(length-1);if(error>worst)worst=error;
            if(error>0.02)offUnit++;
        }
        if(bad>0)return $"{bad} samples with NaN or infinity";
        if(offUnit>0)return string.Create(CultureInfo.InvariantCulture,$"{offUnit} of {decoded.TrackTransforms.Count} rotations off unit length (worst {worst:0.###})");
        return null;
    }
    public static Row Inspect(string source,string path,byte[] bytes,Dictionary<string,(int Count,int Files,string Example)>? vocabulary=null,List<string>? eventLines=null,Dictionary<string,byte[]>? rigFiles=null)
    {
        string kind="unreadable";string? cls=null;
        try{
            if(HkxTagfile.IsTagfile(bytes)){kind="animation";cls="Havok 2010 tagfile";}
            else{
                if(!HkxPackfileParser_Class.EsPackfileHavok(bytes)){
                    string magic=bytes.Length>=8?Convert.ToHexString(bytes,0,8):"too short";
                    return new(source,path,"not a packfile",null,"magic "+magic,0,0,0,0,0,0,null,0,"none",0,0,null);
                }
                var pack=HkxPackfileParser_Class.Parse(bytes);var graph=HkxObjectGraphParser_Class.BuildGraph(pack);
                kind=Classify(graph,out cls);
                // Skeleton and character files are kept for the rig lookup after the sweep; a later source replaces an
                // earlier one at the same game path, as a mod's loose file replaces the archive's.
                if(rigFiles!=null&&kind is "character" or "skeleton")rigFiles[Fo4Anim.GamePath(@"\"+path)]=bytes;
                if(kind=="character"){
                    try{var (rig,clips)=Fo4Anim.ReadCharacter(bytes,@"\"+path);return new(source,path,kind,null,null,0,0,0,clips.Count,0,0,rig,0,"none",0,0,null);}
                    catch(Exception ex){return new(source,path,kind,null,null,0,0,0,0,0,0,null,0,"none",0,0,"character data: "+ex.Message);}
                }
                if(kind!="animation"){var skeleton=kind=="skeleton"?graph.EsqueletoDeAnimacion()??graph.EsqueletoPrincipal():null;return new(source,path,kind,null,null,0,0,0,skeleton?.Bones?.Count??0,0,0,skeleton?.Name,0,"none",0,0,null);}
            }
            var clip=AnimationClip.Load(bytes,out var decoded);
            string? warning=CheckSamples(decoded,clip.Additive);
            if(clip.Frames<1)warning=Join(warning,"no frames");
            if(!(clip.Duration>=0)||clip.Duration>600)warning=Join(warning,"duration "+clip.Duration.ToString("0.###",CultureInfo.InvariantCulture));
            // The stated frame time must agree with duration and frame count: duration is (frames-1) or frames times it.
            if(clip.Frames>1&&clip.FrameDuration>0){
                double a=clip.Duration/(clip.Frames-1),b=clip.Duration/clip.Frames;
                if(Math.Abs(a-clip.FrameDuration)>1e-4&&Math.Abs(b-clip.FrameDuration)>1e-4)warning=Join(warning,string.Create(CultureInfo.InvariantCulture,$"frame time {clip.FrameDuration:0.######} matches neither duration/(frames-1) {a:0.######} nor duration/frames {b:0.######}"));
            }
            if(!clip.HasBinding)warning=Join(warning,"no binding");
            else if(clip.TrackToBone.Length!=0&&clip.TrackToBone.Length!=clip.Tracks)warning=Join(warning,$"binding maps {clip.TrackToBone.Length} tracks, clip has {clip.Tracks}");
            if(vocabulary!=null){
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(var e in clip.Events){
                    string key=Fo4Anim.VocabularyKey(e.Text);
                    var entry=vocabulary.TryGetValue(key,out var v)?v:(0,0,e.Text.Trim());
                    vocabulary[key]=(entry.Item1+1,entry.Item2+(seen.Add(key)?1:0),entry.Item3);
                }
            }
            if(eventLines!=null&&clip.Events.Count>0)eventLines.Add(source+" | "+path+" | "+string.Join("; ",clip.Events.Select(e=>e.Time.ToString("0.###",CultureInfo.InvariantCulture)+" "+e.Text.ReplaceLineEndings(" "))));
            var end=clip.Motion(clip.Duration);
            return new(source,path,kind,clip.AnimationClass,null,clip.Duration,clip.Frames,Math.Round(clip.Fps,3),clip.Tracks,clip.FloatTracks,clip.BlendHint,clip.SkeletonName,clip.Events.Count,clip.MotionSource,Math.Round(end.Position.Length(),3),Math.Round(end.Yaw*180/Math.PI,2),warning,clip.TrackToBone.Length>0?clip.TrackToBone.Max():clip.Tracks-1);
        }catch(Exception ex){
            string message=ex.GetType().Name+": "+ex.Message.ReplaceLineEndings(" ");
            return new(source,path,kind,cls,message.Length>400?message[..400]:message,0,0,0,0,0,0,null,0,"none",0,0,null);
        }
    }
    static string? Join(string? a,string b)=>a==null?b:a+"; "+b;
    // A failure class is the exception text with the numbers that vary per file removed.
    static string FailureClass(string error)
    {
        int bracket=error.IndexOf("  [",StringComparison.Ordinal);if(bracket>0)error=error[..bracket];
        var text=new StringBuilder();bool digits=false;
        foreach(char c in error){bool d=char.IsAsciiDigit(c)||(digits&&(char.IsAsciiHexDigit(c)||c=='x'));if(d){if(!digits)text.Append('#');digits=true;}else{digits=false;text.Append(c);}}
        return text.ToString();
    }
    public static int Run(string[] roots)
    {
        var rows=new List<Row>();var vocabulary=new Dictionary<string,(int Count,int Files,string Example)>(StringComparer.OrdinalIgnoreCase);
        var watch=System.Diagnostics.Stopwatch.StartNew();var eventLines=new List<string>();var rigFiles=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(string root in roots){
            if(!File.Exists(root)&&!Directory.Exists(root)){rows.Add(new(root,"","missing source",null,"not found",0,0,0,0,0,0,null,0,"none",0,0,null));continue;}
            foreach(var (source,path,read) in Files(root)){
                byte[] bytes;
                try{bytes=read();}catch(Exception ex){rows.Add(new(source,path,"unreadable",null,"read: "+ex.Message,0,0,0,0,0,0,null,0,"none",0,0,null));continue;}
                rows.Add(Inspect(source,path,bytes,vocabulary,eventLines,rigFiles));
            }
        }
        // Skeleton fit: each clip against the skeleton its path resolves to (Fo4Anim.SkeletonFor). A later source's
        // skeleton replaces an earlier one at the same game path, as a mod's loose file replaces the archive's.
        var index=new Fo4RigIndex(rigFiles.Keys,p=>rigFiles[p]);int pathRuleSame=0;
        foreach(var r in rows.Where(r=>r.Kind=="animation"&&r.Error==null)){
            var choice=index.Resolve(@"\"+r.Path,new AnimationClip{SkeletonName=r.Skeleton??"",Tracks=r.MaxBone+1});r.SkeletonFile=choice.Hkx;
            if(Fo4Anim.SkeletonFor(@"\"+r.Path,index.Exists).Hkx==choice.Hkx)pathRuleSame++;
            if(index.Rig(choice.Hkx) is not {} rig)r.SkeletonFit="skeleton file not in the swept sources";
            else if(!index.Fits(choice.Hkx,r.MaxBone))r.SkeletonFit=$"clip uses bone {r.MaxBone}, skeleton has {rig.Bones}";
            else r.SkeletonFit=!choice.Found?"fits (human skeleton assumed from the path)":string.Equals(r.Skeleton,rig.Name,StringComparison.OrdinalIgnoreCase)?"fits":"fits (binding names a different skeleton)";
        }
        var inv=CultureInfo.InvariantCulture;var text=new List<string>();
        var clips=rows.Where(r=>r.Kind=="animation").ToList();var decoded=clips.Where(r=>r.Error==null).ToList();var failed=clips.Where(r=>r.Error!=null).ToList();
        text.Add($"HKX sweep: {rows.Count} files from {roots.Length} sources in {watch.Elapsed.TotalSeconds.ToString("0.0",inv)} s");
        foreach(var g in rows.GroupBy(r=>r.Source))text.Add($"  source {g.Key}: {g.Count()} files, {g.Count(r=>r.Kind=="animation")} animation clips, {g.Count(r=>r.Kind=="animation"&&r.Error!=null)} failed");
        text.Add("");text.Add("File kinds:");
        foreach(var g in rows.GroupBy(r=>r.Kind).OrderByDescending(g=>g.Count()))text.Add($"  {g.Count(),6}  {g.Key}");
        text.Add("");text.Add($"Animation clips: {clips.Count}, decoded {decoded.Count}, failed {failed.Count}");
        text.Add("Animation classes (decoded / failed):");
        foreach(var g in clips.GroupBy(r=>r.Class??"?").OrderByDescending(g=>g.Count()))text.Add($"  {g.Count(r=>r.Error==null),6} / {g.Count(r=>r.Error!=null),-5} {g.Key}");
        text.Add("Blend hint (0 normal, 1 additive deprecated, 2 additive):");
        foreach(var g in decoded.GroupBy(r=>r.BlendHint).OrderBy(g=>g.Key))text.Add($"  {g.Count(),6}  {g.Key}");
        text.Add("Frame rate (frames per second, rounded):");
        foreach(var g in decoded.GroupBy(r=>Math.Round(r.Fps)).OrderByDescending(g=>g.Count()))text.Add($"  {g.Count(),6}  {g.Key.ToString("0",inv)}");
        text.Add("Root motion source:");
        foreach(var g in decoded.GroupBy(r=>r.Motion).OrderByDescending(g=>g.Count()))text.Add($"  {g.Count(),6}  {g.Key}   ({g.Count(r=>r.MotionDistance>1||Math.Abs(r.MotionYawDegrees)>1)} with travel over 1 unit or a turn over 1 degree)");
        text.Add("Float tracks:");
        text.Add($"  {decoded.Count(r=>r.FloatTracks>0),6}  clips with float tracks (largest {(decoded.Count>0?decoded.Max(r=>r.FloatTracks):0)})");
        text.Add("Binding skeleton names:");
        foreach(var g in decoded.GroupBy(r=>r.Skeleton??"").OrderByDescending(g=>g.Count()).Take(40))text.Add($"  {g.Count(),6}  \"{g.Key}\"  tracks {g.Min(r=>r.Tracks)} to {g.Max(r=>r.Tracks)}");
        text.Add("");text.Add("Skeleton fit (each clip resolved with Fo4RigIndex.Resolve against the swept skeleton and character files):");
        foreach(var g in decoded.GroupBy(r=>FailureClass(r.SkeletonFit??"")).OrderByDescending(g=>g.Count())){text.Add($"  {g.Count(),6}  {g.Key}");if(!g.Key.StartsWith("fits",StringComparison.Ordinal)||g.Key!="fits")foreach(var r in g.GroupBy(r=>r.SkeletonFile+" | "+(r.Skeleton??"")).OrderByDescending(x=>x.Count()).Take(12))text.Add($"            {r.Count(),5}  {r.Key}  e.g. {r.First().Path}");}
        text.Add($"The path-only rule (Fo4Anim.SkeletonFor) picks the same file for {pathRuleSame} of {decoded.Count} clips.");
        text.Add("Skeleton files chosen:");
        foreach(var g in decoded.GroupBy(r=>r.SkeletonFile??"").OrderByDescending(g=>g.Count()).Take(30))text.Add($"  {g.Count(),6}  {g.Key}");
        text.Add("");text.Add($"Failures by class ({failed.Count}):");
        foreach(var g in failed.GroupBy(r=>FailureClass(r.Error!)).OrderByDescending(g=>g.Count())){text.Add($"  {g.Count(),6}  {g.Key}");foreach(var r in g.Take(5))text.Add($"            {r.Source} | {r.Path}");}
        var other=rows.Where(r=>r.Kind!="animation"&&r.Error!=null).ToList();
        text.Add("");text.Add($"Files that are not readable packfiles ({other.Count}):");
        foreach(var g in other.GroupBy(r=>r.Kind+": "+FailureClass(r.Error!)).OrderByDescending(g=>g.Count())){text.Add($"  {g.Count(),6}  {g.Key}");foreach(var r in g.Take(5))text.Add($"            {r.Source} | {r.Path}");}
        var warned=decoded.Where(r=>r.Warning!=null).ToList();
        text.Add("");text.Add($"Decoded clips with a warning ({warned.Count}):");
        foreach(var g in warned.GroupBy(r=>FailureClass(r.Warning!)).OrderByDescending(g=>g.Count())){text.Add($"  {g.Count(),6}  {g.Key}");foreach(var r in g.Take(8))text.Add($"            {r.Source} | {r.Path} | {r.Warning}");}
        string folder=AppContext.BaseDirectory;
        File.WriteAllLines(Path.Combine(folder,"hkx-sweep.txt"),text);
        // Every clip's annotations on one line (source | path | time text; ...), for searching.
        File.WriteAllLines(Path.Combine(folder,"hkx-sweep-events.txt"),eventLines);
        File.WriteAllText(Path.Combine(folder,"hkx-sweep.json"),JsonSerializer.Serialize(rows,new JsonSerializerOptions{WriteIndented=false}).Replace("},{","},\n{"));
        var words=new List<string>{$"FO4 annotation vocabulary: {vocabulary.Count} distinct keys, {vocabulary.Values.Sum(v=>v.Count)} annotations in {decoded.Count} decoded clips.","A key is the annotation text with its argument removed (Fo4Anim.VocabularyKey): the part before the first '.' for dotted events, otherwise the whole text.","count  clips  key  (example)",""};
        foreach(var (key,v) in vocabulary.OrderByDescending(v=>v.Value.Count).ThenBy(v=>v.Key,StringComparer.OrdinalIgnoreCase))words.Add($"{v.Count,7} {v.Files,6}  {key}  ({v.Example})");
        File.WriteAllLines(Path.Combine(folder,"fo4-annotation-vocabulary.txt"),words);
        foreach(string line in text.Take(12))Console.WriteLine(line);
        return failed.Count==0?0:1;
    }
    public static int Extract(string archive,string output,string[] filters)
    {
        int written=0;var listing=new List<string>();
        using var stream=new FileStream(archive,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var reader=new BSA_BA2_Library_DLL.BethesdaArchive.Core.BethesdaReader(stream);
        string full=Path.GetFullPath(output);
        if(full.StartsWith(@"F:\",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Refusing to write under F:\\.");
        foreach(var entry in reader.EntriesFiles){
            string path=entry.FullPath.Replace('/','\\');listing.Add(path);
            if(filters.Length>0&&!filters.Any(f=>path.Contains(f,StringComparison.OrdinalIgnoreCase)))continue;
            string target=Path.GetFullPath(Path.Combine(full,path));
            if(!target.StartsWith(full,StringComparison.OrdinalIgnoreCase))continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.WriteAllBytes(target,reader.ExtractToMemory(entry.Index));written++;
        }
        Directory.CreateDirectory(full);File.WriteAllLines(Path.Combine(full,Path.GetFileNameWithoutExtension(archive)+".files.txt"),listing);
        Console.WriteLine($"{written} of {listing.Count} files written to {full}");
        return 0;
    }
}
