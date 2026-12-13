using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using FO4_Base_Library;

namespace FO4Preview;

// --npc-inspect <dataFolder or MO2 instance> <plugins.txt or -> <EditorID[;EditorID]|*> [modFolder...]
// Resolves NPC looks from records and writes npc-inspection.json beside the exe. "*" resolves every NPC_ of the load
// order and also writes npc-inspection-summary.txt: counts, unresolved references by class and the time taken.
internal static class Fo4NpcInspect
{
    static readonly JsonSerializerOptions Json=new(){WriteIndented=true,IncludeFields=true,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull};
    // What a look names: meshes, morph files, textures, materials, the face bone region tables and string tables.
    static bool Wanted(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".nif" or ".tri" or ".dds" or ".bgsm" or ".bgem" or ".strings" or ".txt" or ".json"||path.EndsWith("skeleton.hkx",StringComparison.OrdinalIgnoreCase);
    static bool Skip(string name)=>name.Contains(" - Voices",StringComparison.OrdinalIgnoreCase)||name.Contains(" - Sounds",StringComparison.OrdinalIgnoreCase)||name.Contains(" - Animations",StringComparison.OrdinalIgnoreCase);

    /// <summary>Mounts what a look reads. The first argument is a Data folder or a Mod Organizer 2 instance; with an
    /// instance the plugins file may be "-" and the profile's own is used.</summary>
    internal static Fo4Mount.Mounted Mount(string source,string? pluginsFile,IReadOnlyList<string> modFolders)
    {
        string data=source;
        if(Mo2Instance.IsInstance(source)){var instance=Mo2Instance.Load(source);data=instance.DataFolder;pluginsFile??=instance.PluginsFile;}
        return Fo4Mount.Mount(data,pluginsFile,modFolders,new Fo4Mount.Options{Wanted=Wanted,LooseSubfolders=["meshes","textures","materials","strings","f4se"],SkipArchive=Skip,LooseIntoEngine=true});
    }

    /// <summary>Compares the shapes of a baked FaceGeom NIF with the head parts the look resolved: the file is the
    /// game's own output, so a part it lacks or an extra shape means the head part rule missed.</summary>
    internal static (List<string> MissingInFile,List<string> ExtraInFile)? CheckBaked(Assets assets,Fo4NpcLook look,out List<Fo4FaceGeomShape>? shapes)
    {
        shapes=null;
        if(!look.Baked.GeometryExists)return null;
        try{shapes=Fo4FaceGeom.Describe(assets,look.Baked.Geometry);}catch(Exception){return null;}
        var inFile=shapes.Select(s=>s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var resolved=look.HeadParts.Where(p=>p.Model!=null).Select(p=>p.EditorId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (resolved.Where(n=>!inFile.Contains(n)).OrderBy(n=>n).ToList(),inFile.Where(n=>!resolved.Contains(n)).OrderBy(n=>n).ToList());
    }

    // Development probe: what the head part files of a look hold beside its baked FaceGeom shapes.
    static IEnumerable<string> Probe(Assets assets,Fo4NpcLooks looks,Fo4NpcLook look)
    {
        var inv=System.Globalization.CultureInfo.InvariantCulture;
        yield return $"== {look.EditorId} ({look.Race}, {(look.Female?"female":"male")}) baked {look.Baked.Geometry} exists {look.Baked.GeometryExists}; intensity {look.MorphIntensity.ToString(inv)} (present {look.HasMorphIntensity})";
        var baked=look.Baked.GeometryExists?Fo4NpcFace.Shapes(assets,look.Baked.Geometry):[];
        static string Box(IReadOnlyList<System.Numerics.Vector3> v){if(v.Count==0)return "empty";var lo=new System.Numerics.Vector3(float.MaxValue);var hi=new System.Numerics.Vector3(float.MinValue);foreach(var p in v){lo=System.Numerics.Vector3.Min(lo,p);hi=System.Numerics.Vector3.Max(hi,p);}return FormattableString.Invariant($"[{lo.X:0.###},{lo.Y:0.###},{lo.Z:0.###} .. {hi.X:0.###},{hi.Y:0.###},{hi.Z:0.###}]");}
        var composite=Fo4NpcFaceTextures.Compose(looks,assets,look);
        if(composite==null)yield return "  no face composite";
        else{
            yield return FormattableString.Invariant($"  face composite {composite.Width}x{composite.Height} from {look.FaceTexture?.Diffuse}: {composite.Layers} layers ({composite.LayersWithOpacity} with opacity), {composite.RegionSwaps} region swaps, {composite.Seconds:0.00} s; {string.Join("; ",composite.Notes)}");
            string folder=Environment.GetEnvironmentVariable("FO4_PREVIEW_FACE_OUT")??Path.Combine(AppContext.BaseDirectory,"npc-face-probe");
            var cmp=Fo4NpcFaceTextures.Compare(assets,look,composite,folder,look.EditorId);
            if(cmp!=null)yield return FormattableString.Invariant($"  against baked {cmp.Baked}: mean abs difference R {cmp.MeanRed:0.00} G {cmp.MeanGreen:0.00} B {cmp.MeanBlue:0.00} A {cmp.MeanAlpha:0.00} of 255, max {cmp.Max:0}, {cmp.PixelsOver16Percent:0.00}% of pixels over 40; resampled {cmp.Resampled}; images {cmp.DifferenceImage}");
            foreach(var layer in look.TintLayers.Where(l=>l.Opacity>0))yield return FormattableString.Invariant($"    layer {layer.Order} {layer.Slot} \"{layer.Name}\" {layer.Kind} {layer.Blend} opacity {layer.Opacity:0.##} rgb ({layer.Rgb[0]},{layer.Rgb[1]},{layer.Rgb[2]}) {layer.Texture}");
            foreach(var swap in look.RegionSwaps)yield return FormattableString.Invariant($"    swap {swap.Name} intensity {swap.Intensity:0.##} mask {swap.Mask} diffuse {swap.Diffuse}");
        }
        foreach(var m in look.Morphs)yield return FormattableString.Invariant($"  morph {m.Key:X8} {m.Kind} value {m.Value:0.####} group {m.Group} name {m.Name} morph {m.Morph} min {m.MorphMin} max {m.MorphMax} texture {m.Texture}");
        foreach(var r in look.FaceRegions)yield return FormattableString.Invariant($"  region {r.Id} {r.Name} known {r.Known} pos ({r.Position[0]:0.###},{r.Position[1]:0.###},{r.Position[2]:0.###}) rot ({r.Rotation[0]:0.###},{r.Rotation[1]:0.###},{r.Rotation[2]:0.###}) scale {r.Scale:0.###}");
        // Geometry rules measured against the baked shapes.
        var table=looks.RegionsFor(look.Race,look.Female);
        var faceSkeleton=Fo4FaceSkeleton.Load(assets,looks.SkeletonNif(look)??@"meshes\actors\character\characterassets\skeleton.nif",look.Female);
        yield return $"  face skeleton {faceSkeleton?.Path} ({faceSkeleton?.Bones.Count} nodes)";
        var rules=new List<Fo4FaceGeometryRule>{new(){Morphs=false,Regions=false},new(){Regions=false},new(){Hierarchy=false},new(){Rotate=false,Scale=false},new(){Rotate=false}};
        rules.Add(new(){RotationSign=1});rules.Add(new());
        if(Environment.GetEnvironmentVariable("FO4_PREVIEW_FACE_RULES")!="1")rules=[new(){Morphs=false,Regions=false},new()];
        foreach(var rule in rules){
            double sum=0,max=0;int count=0;string face="";
            foreach(var part in look.HeadParts){
                if(part.Model==null||!part.ModelExists)continue;
                var match=baked.FirstOrDefault(b=>b.Name.Equals(part.EditorId,StringComparison.OrdinalIgnoreCase));if(match.Shape==null)continue;
                var plain=Fo4NpcFace.Shapes(assets,part.Model).FirstOrDefault().Vertices;if(plain==null||plain.Count!=match.Vertices.Count)continue;
                var made=Fo4NpcFace.Bake(assets,look,part,table,faceSkeleton,rule,[],plain)??plain;
                var d=Fo4NpcFace.Measure(made,match.Vertices);sum+=d.Mean*d.Count;count+=d.Count;max=Math.Max(max,d.Max);
                if(part.Type==1)face=FormattableString.Invariant($"face mean {d.Mean:0.0000} max {d.Max:0.0000} (vertex {d.WorstIndex})");
            }
            if(count>0)yield return FormattableString.Invariant($"  rule [{rule}]: all parts mean {sum/count:0.0000} max {max:0.0000}; {face}");
        }
        foreach(var part in look.HeadParts){
            yield return $"  part {part.EditorId} type {part.Type} model {part.Model} racemorph {part.RaceMorph} tri {part.Tri} chargen {part.ChargenMorph}";
            if(part.Model==null||!part.ModelExists)continue;
            var shapes=Fo4NpcFace.Shapes(assets,part.Model);
            foreach(var (name,shape,vertices) in shapes){
                yield return $"    shape {name}: {vertices.Count} vertices, box {Box(vertices)}, bones [{string.Join(",",shape.ShapeBones.Select(b=>b?.Name?.String).Take(60))}]";
                var match=baked.FirstOrDefault(b=>b.Name.Equals(part.EditorId,StringComparison.OrdinalIgnoreCase));
                if(match.Shape!=null){
                    var d=Fo4NpcFace.Measure(vertices,match.Vertices);
                    yield return FormattableString.Invariant($"    baked {match.Name}: {match.Vertices.Count} vertices, box {Box(match.Vertices)}; distance to the part's own vertices mean {d.Mean:0.####} max {d.Max:0.####} (vertex {d.WorstIndex})");
                }
            }
            foreach(var (label,file) in new[]{("racemorph",part.RaceMorph),("tri",part.Tri),("chargen",part.ChargenMorph)}){
                var tri=Fo4NpcFace.Tri(assets,file);if(tri==null)continue;
                yield return $"    {label} {file}: {tri.NumVertices} vertices, {tri.Morphs.Count} morphs, base box {Box(tri.BaseVertices.Select(v=>new System.Numerics.Vector3(v.X,v.Y,v.Z)).ToList())}";
                yield return "      "+string.Join(", ",tri.Morphs.Select(m=>m.Name+(m.IsModMorph?"*":"")));
            }
        }
    }
    internal static int Run(string[] args)
    {
        int at=Array.IndexOf(args,"--npc-inspect");
        if(args.Length<at+4){Console.Error.WriteLine("--npc-inspect <dataFolder or MO2 instance> <plugins.txt or -> <EditorID[;EditorID]|*> [modFolder...]");return 2;}
        string source=args[at+1],plugins=args[at+2],what=args[at+3];
        var folders=args.Skip(at+4).Where(a=>!a.StartsWith("--")&&Directory.Exists(a)).ToArray();
        string output=Path.Combine(AppContext.BaseDirectory,"npc-inspection.json");
        var total=Stopwatch.StartNew();
        var mounted=Mount(source,plugins=="-"?null:plugins,folders);
        var looks=new Fo4NpcLooks(mounted.Records,mounted.Assets);
        var engine=looks.Engine;
        var load=new{mounted.MountSeconds,appRecordSeconds=mounted.RecordSeconds,engineRecordSeconds=engine.LoadSeconds,plugins=mounted.Plugins.Count,enginePlugins=engine.PluginCount,folders=mounted.Mods,archives=mounted.Archives,looseFiles=mounted.LooseFiles,archiveFiles=mounted.ArchiveFiles,
            records=mounted.Records.All.Count,engineRecords=engine.Plugins.AllRecords.Count,engineKinds=engine.Plugins.RecordsByType.OrderByDescending(k=>k.Value.Count).ToDictionary(k=>k.Key,k=>k.Value.Count)};
        var notes=mounted.Notes.Concat(mounted.Records.Diagnostics).Concat(engine.Notes).Take(200).ToList();

        if(what.StartsWith("probe:",StringComparison.OrdinalIgnoreCase)){
            var lines=new List<string>();
            foreach(string id in what[6..].Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
                var record=looks.Find(id);if(record==null){lines.Add("no NPC "+id);continue;}
                lines.AddRange(Probe(mounted.Assets,looks,looks.Resolve(record)));
            }
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"npc-face-probe.txt"),lines);return 0;
        }
        if(what!="*"){
            var rows=new List<object>();int code=0;
            foreach(string id in what.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
                var record=looks.Find(id);
                if(record==null){
                    var near=mounted.Records.All.Values.Where(r=>r.Kind=="NPC_"&&r.EditorId.Contains(id,StringComparison.OrdinalIgnoreCase)).Select(r=>r.EditorId).OrderBy(n=>n.Length).Take(20);
                    rows.Add(new{editorId=id,error="No NPC_ has this EditorID.",near});code=1;continue;
                }
                var watch=Stopwatch.StartNew();var look=looks.Resolve(record);double ms=watch.Elapsed.TotalMilliseconds;
                var check=CheckBaked(mounted.Assets,look,out var shapes);
                rows.Add(new{look,resolveMs=ms,bakedCheck=check==null?null:new{headPartsNotInFile=check.Value.MissingInFile,shapesNotResolved=check.Value.ExtraInFile},bakedShapes=shapes});
            }
            File.WriteAllText(output,JsonSerializer.Serialize(new{load,notes,npcs=rows,resolveSecondsByPart=looks.Timings,seconds=total.Elapsed.TotalSeconds},Json));
            return code;
        }

        // Every NPC_ of the load order.
        var resolveWatch=Stopwatch.StartNew();
        var entries=looks.Entries();
        var all=new Fo4NpcLook[entries.Count];var failures=new System.Collections.Concurrent.ConcurrentBag<string>();
        for(int i=0;i<entries.Count;i++){
            try{all[i]=looks.Resolve(entries[i].Record);}
            catch(Exception ex){failures.Add($"{entries[i].EditorId}: {ex.GetType().Name}: {ex.Message}");all[i]=new Fo4NpcLook{EditorId=entries[i].EditorId,Key=entries[i].Record.Key,Plugin=entries[i].Plugin,Unresolved={"resolver: "+ex.Message}};}
        }
        double resolveSeconds=resolveWatch.Elapsed.TotalSeconds;
        var checkWatch=Stopwatch.StartNew();
        int checkedFiles=0,exact=0,unreadable=0;var mismatches=new List<string>();
        // Each distinct baked file is checked once (templated NPCs share their template's file).
        foreach(var group in all.Where(l=>l.Baked.GeometryExists).GroupBy(l=>l.Baked.Geometry,StringComparer.OrdinalIgnoreCase)){
            var look=group.First();var check=CheckBaked(mounted.Assets,look,out _);
            if(check==null){unreadable++;continue;}
            checkedFiles++;
            if(check.Value.MissingInFile.Count==0&&check.Value.ExtraInFile.Count==0)exact++;
            else mismatches.Add($"{look.TraitsFrom} {look.Baked.Geometry} ({look.Baked.GeometrySource}): resolved but not in the file [{string.Join(", ",check.Value.MissingInFile)}]; in the file but not resolved [{string.Join(", ",check.Value.ExtraInFile)}]");
        }
        double checkSeconds=checkWatch.Elapsed.TotalSeconds;
        static string Class(string line){int colon=line.IndexOf(':');return colon>0?line[..colon]:line;}
        var human=all.Where(l=>l.HumanLike).ToList();
        var byClass=all.SelectMany(l=>l.Unresolved.Select(u=>(Class:Class(u),Npc:l.EditorId,Line:u))).GroupBy(u=>u.Class).OrderByDescending(g=>g.Count())
            .ToDictionary(g=>g.Key,g=>new{references=g.Count(),npcs=g.Select(u=>u.Npc).Distinct().Count(),examples=g.GroupBy(u=>u.Line).OrderByDescending(x=>x.Count()).Take(8).Select(x=>$"{x.Count()}x {x.Key} (e.g. {x.First().Npc})").ToArray()});
        var bakedFolders=all.Where(l=>l.Baked.GeometryExists).GroupBy(l=>l.Baked.Plugin,StringComparer.OrdinalIgnoreCase).OrderByDescending(g=>g.Count()).ToDictionary(g=>g.Key,g=>g.Count());
        // Baked files of a base game plugin that a mod folder supplies: the folder is named after the plugin that defines the NPC.
        string dataRoot=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Mo2Instance.IsInstance(source)?Mo2Instance.Load(source).DataFolder:source))+Path.DirectorySeparatorChar;
        var replaced=all.Where(l=>l.Baked.GeometryExists&&Fo4Mount.BasePlugins.Contains(l.Baked.Plugin,StringComparer.OrdinalIgnoreCase)&&l.Baked.GeometrySource!=null&&!Path.GetFullPath(l.Baked.GeometrySource).StartsWith(dataRoot,StringComparison.OrdinalIgnoreCase)).ToList();
        var summary=new{
            npcs=all.Length,humanLike=human.Count,
            usingTemplateTraits=all.Count(l=>l.TraitsFrom.Length>0&&!l.TraitsFrom.Equals(l.EditorId,StringComparison.OrdinalIgnoreCase)),
            gameRouteBaked=human.Count(l=>l.Baked.GameRoute=="baked"),gameRouteRunTime=human.Count(l=>l.Baked.GameRoute=="run time"),gameRouteNoHead=human.Count(l=>l.Baked.GameRoute=="no head"),
            notEligibleButBakedFilePresent=human.Count(l=>!l.Baked.Eligible&&l.Baked.GeometryExists),
            notEligibleByReason=human.Where(l=>!l.Baked.Eligible).GroupBy(l=>l.Baked.EligibleReason.Contains("no master flag")?"winning record in a file without the master flag":l.Baked.EligibleReason.StartsWith("its winning record")?"winning record in a master-flagged file that is not the game's own":l.Baked.EligibleReason).ToDictionary(g=>g.Key,g=>g.Count()),
            bodyTintFrom=human.GroupBy(l=>l.BodyTintFrom.StartsWith("skin tone tint layer")?"skin tone tint layer":l.BodyTintFrom).ToDictionary(g=>g.Key,g=>g.Count()),
            bakedGeometryPresent=all.Count(l=>l.Baked.GeometryExists),bakedGeometryPresentHumanLike=human.Count(l=>l.Baked.GeometryExists),
            bakedGeometryOwnRecord=all.Count(l=>l.Baked.GeometryExists&&l.TraitsFrom.Equals(l.EditorId,StringComparison.OrdinalIgnoreCase)),
            bakedGeometryDistinctFiles=all.Where(l=>l.Baked.GeometryExists).Select(l=>l.Baked.Geometry).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            bakedFaceTexturesPresent=all.Count(l=>l.Baked.DiffuseExists&&l.Baked.NormalExists&&l.Baked.SpecularExists),bakedDiffuseOnly=all.Count(l=>l.Baked.DiffuseExists&&!(l.Baked.NormalExists&&l.Baked.SpecularExists)),
            bakedGeometryWithoutTextures=all.Count(l=>l.Baked.GeometryExists&&!l.Baked.DiffuseExists),bakedTexturesWithoutGeometry=all.Count(l=>!l.Baked.GeometryExists&&l.Baked.DiffuseExists),
            humanLikeWithoutBaked=human.Count(l=>!l.Baked.GeometryExists),
            baseGamePluginFilesFromMods=replaced.Count,
            bakedFolders,
            withTintLayers=all.Count(l=>l.TintLayers.Count>0),withMorphs=all.Count(l=>l.Morphs.Count>0),withFaceRegions=all.Count(l=>l.FaceRegions.Count>0),withOwnSkinTone=all.Count(l=>l.SkinTone!=null),withOutfit=all.Count(l=>l.Outfit!=null),
            withUnresolved=all.Count(l=>l.Unresolved.Count>0),unresolvedByClass=byClass,
            bakedFilesChecked=checkedFiles,bakedFilesHeadPartsExact=exact,bakedFilesUnreadable=unreadable,bakedFileMismatches=mismatches.Count,
            resolverFailures=failures.Count,
            resolveSecondsByPart=looks.Timings,
            seconds=new{mount=mounted.MountSeconds,appRecords=mounted.RecordSeconds,engineRecords=engine.LoadSeconds,resolve=resolveSeconds,bakedFileCheck=checkSeconds,total=total.Elapsed.TotalSeconds}};
        var text=new List<string>{
            $"npc-inspect * over {mounted.Plugins.Count} plugins ({engine.PluginCount} loaded by the engine reader), {mounted.Mods} mod folders, {mounted.Archives} archives",
            $"NPC_ records: {summary.npcs}; human-like (race has the FaceGen head flag): {summary.humanLike}; taking traits from a template: {summary.usingTemplateTraits}",
            $"what the game does for the human-like ones: baked head {summary.gameRouteBaked}, head built at run time {summary.gameRouteRunTime}, no head (eligible, baked file missing) {summary.gameRouteNoHead}; not eligible although a baked file exists: {summary.notEligibleButBakedFilePresent}",
            "  not eligible because: "+string.Join("; ",summary.notEligibleByReason.Select(r=>$"{r.Value} {r.Key}")),
            "  body tint taken from: "+string.Join("; ",summary.bodyTintFrom.Select(r=>$"{r.Value} {r.Key}")),
            $"baked FaceGeom present: {summary.bakedGeometryPresent} ({summary.bakedGeometryOwnRecord} for the NPC's own record, the rest through a template; {summary.bakedGeometryDistinctFiles} distinct files); human-like without baked geometry: {summary.humanLikeWithoutBaked}",
            $"baked face textures present (_d, _msn and _s): {summary.bakedFaceTexturesPresent}; geometry without textures: {summary.bakedGeometryWithoutTextures}; textures without geometry: {summary.bakedTexturesWithoutGeometry}",
            $"baked files of base game plugins supplied by a mod folder: {summary.baseGamePluginFilesFromMods}",
            $"with tint layers {summary.withTintLayers}, morphs {summary.withMorphs}, face regions {summary.withFaceRegions}, own skin tone {summary.withOwnSkinTone}, outfit {summary.withOutfit}",
            $"baked files compared with the resolved head parts: {checkedFiles} read, {exact} with exactly the resolved parts, {mismatches.Count} differing, {unreadable} unreadable",
            $"NPCs with unresolved references: {summary.withUnresolved}; resolver failures: {failures.Count}",
            $"time: mount {mounted.MountSeconds:F1} s, app records {mounted.RecordSeconds:F1} s, engine records {engine.LoadSeconds:F1} s, resolve {resolveSeconds:F1} s, baked file check {checkSeconds:F1} s, total {total.Elapsed.TotalSeconds:F1} s",
            "","unresolved references by class:"};
        foreach(var (name,row) in byClass){text.Add($"  {name}: {row.references} references in {row.npcs} NPCs");text.AddRange(row.examples.Select(x=>"      "+x));}
        text.Add("");text.Add("baked files by plugin folder:");text.AddRange(bakedFolders.Take(40).Select(f=>$"  {f.Key}: {f.Value}"));
        text.Add("");text.Add("baked file head part differences (first 60):");text.AddRange(mismatches.Take(60).Select(m=>"  "+m));
        text.Add("");text.Add("resolver failures:");text.AddRange(failures.Take(40).Select(f=>"  "+f));
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"npc-inspection-summary.txt"),text);
        var brief=all.Select(l=>new{l.EditorId,l.Name,l.Plugin,l.Race,l.Female,l.Unique,l.HumanLike,traitsFrom=l.TraitsFrom==l.EditorId?null:l.TraitsFrom,headParts=l.HeadParts.Count,tints=l.TintLayers.Count,morphs=l.Morphs.Count,regions=l.FaceRegions.Count,
            skinTone=l.SkinTone,weights=l.Weights,l.Skin,outfit=l.Outfit?.EditorId,worn=l.Outfit?.Worn,bakedGeometry=l.Baked.GeometryExists?l.Baked.Geometry:null,bakedTextures=l.Baked.DiffuseExists,unresolved=l.Unresolved.Count==0?null:l.Unresolved});
        File.WriteAllText(output,JsonSerializer.Serialize(new{load,notes,summary,mismatches,failures,npcs=brief},Json));
        return 0;
    }
}
