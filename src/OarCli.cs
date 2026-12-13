using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FO4Preview;

// The window-less Open Animation Replacer switches.
//
// --oar-inspect <Data folder | MO2 instance | mod folder> [clip name or path] [add=<mod folder>]... [scan=<folder>]...
//               [weapon=<EditorID>] [state=<oar-state.json>] [records=0] [out=<folder>]
//   Mounts the source (add= folders go on top as mod folders), reads every replacer mod and submod the game would see
//   and writes oar-inspect.txt and oar-inspect.json to out= (default: beside the exe). Each scan= folder is read as it
//   is on disk without being mounted, a "Meshes.mohidden" folder included, and reported separately. With a clip, the
//   resolution of every matching clip under the default actor state (or the state= file) is added.
// --oar-test
//   The parser, evaluator and resolver checks on fixtures the test writes. Log: oar-tests.txt.
public static class OarCli
{
    public static readonly string[] Switches=["--oar-inspect","--oar-test","--oar-ui-smoke"];
    public static int? Run(string[] args)
    {
        if(args.Contains("--oar-test")){OarTests.Run();return 0;}
        if(args.Contains("--oar-inspect")){int i=Array.IndexOf(args,"--oar-inspect");return Inspect(args.Skip(i+1).TakeWhile(a=>!a.StartsWith("--")).ToArray());}
        return null;
    }
    /// <summary>The active plugin names for form lookups: every plugin that gave a record, plus the profile's list.</summary>
    public static HashSet<string>? Plugins(Assets assets,Records? records)
    {
        if(records==null||records.All.Count==0)return null;
        var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var r in records.All.Values)set.Add(r.Plugin);
        if(assets.Instance is {} instance)set.UnionWith(instance.ActivePlugins);
        return set;
    }
    public static string Describe(OarSubMod sub)
    {
        var text=new StringBuilder();
        var f=sub.TrackFilter;
        text.AppendLine($"  [{sub.Priority}] {sub.Name}{(sub.Disabled?"  (disabled)":"")}{(sub.Rejected?"  (NOT LOADED BY THE GAME)":"")}");
        text.AppendLine($"      folder {sub.Root}");
        text.AppendLine($"      priority from {sub.PrioritySource}; config.json {(sub.HasConfig?"yes":"no")}, user.json {(sub.HasUserConfig?"yes":"no")}");
        text.AppendLine($"      interruptible {sub.Interruptible}, replaceOnLoop {sub.ReplaceOnLoop}, replaceOnEcho {sub.ReplaceOnEcho}, replaceAnnotations {sub.ReplaceAnnotations}, playOnceFullBody {sub.PlayOnceFullBody}, leafMatching {sub.LeafMatching}, keepRandomResultsOnLoop {sub.KeepRandomResultsOnLoop}, shareRandomResults {sub.ShareRandomResults}");
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,$"      blend in {sub.CustomBlendTimeOnInterrupt:0.###}, blend out {sub.CustomBlendOutTime:0.###}, curve {sub.BlendCurve}, deactivationDelay {sub.DeactivationDelay:0.###}, endClipIfShorter {sub.EndClipIfShorter}, preserveExtractedMotion {sub.PreserveExtractedMotion}, disableIdleStop {sub.DisableIdleStop}"));
        if(sub.SuppressAllAnnotations||sub.SuppressedAnnotations.Count>0)text.AppendLine("      suppressAnnotations: "+(sub.SuppressAllAnnotations?"all":string.Join(", ",sub.SuppressedAnnotations)));
        if(sub.EventsOnStart.Count+sub.EventsOnEnd.Count>0)text.AppendLine($"      eventsOnStart [{string.Join(", ",sub.EventsOnStart)}], eventsOnEnd [{string.Join(", ",sub.EventsOnEnd)}]");
        if(f.Present)text.AppendLine(string.Create(CultureInfo.InvariantCulture,$"      trackFilter: {(f.Enabled?"enabled":"off")}, {f.ModeName}, weight {f.Weight:0.##}, blend {f.BlendInTime:0.###}/{f.BlendOutTime:0.###}{(f.BlendOutAtEnd?" after end":"")}, sampleFrame {f.SampleFrame:0.##}, bones [{string.Join(", ",f.Bones)}]{(f.IncludeChildren?" with children":"")}, exclude [{string.Join(", ",f.ExcludeBones)}]{(f.ExcludeChildren?" with children":"")}, freeze [{string.Join(", ",f.FreezeBones)}]")
            +$", modelSpaceAnchor {f.ModelSpaceAnchor}, nativeIdlePlayback {f.NativeIdlePlayback}, triggerOnlySpecialIdle {f.TriggerOnlySpecialIdle}, syncToSourceCycle {f.SyncToSourceCycle}"+(f.LoopSourcePrefixes.Count>0?$", loopSourcePrefixes [{string.Join(", ",f.LoopSourcePrefixes)}]":""));
        if(sub.Replacements.Any(r=>r.HasVariants))text.AppendLine($"      variants: {(sub.VariantsEnabled?"enabled":"off")}, {(sub.VariantSequential?"sequential":"random")}, {(sub.RerollWhileActive?"whileActive":"onEachPlay")}");
        text.AppendLine(sub.Conditions==null?"      conditions: none (always matches)":$"      conditions ({sub.ConditionsFrom}), all of:"+(sub.Conditions.Count==0?" (empty list, always matches)":""));
        void Write(OarCondition c,int depth){
            text.Append(' ',8+depth*2).Append(c.ToString());if(c.Dropped!=null)text.Append("   <- left out by the game: ").Append(c.Dropped);else if(c.Unregistered)text.Append("   <- not a registered condition");text.AppendLine();
            foreach(var child in c.Children)Write(child,depth+1);
        }
        foreach(var c in sub.Conditions??[])Write(c,0);
        foreach(var r in sub.Replacements)text.AppendLine($"      replaces {r.Suffix}  <-  {(r.HasVariants?string.Join(", ",r.Variants.Select(v=>v.FileName+(Math.Abs(v.Weight-1)>1e-6?$" (weight {v.Weight.ToString("0.##",CultureInfo.InvariantCulture)})":""))):r.Variants[0].FileName)}");
        foreach(var p in sub.Problems)text.AppendLine("      "+p);
        return text.ToString();
    }
    public static string Report(OarLibrary library,string title)
    {
        var text=new StringBuilder();
        text.AppendLine("== "+title+" ==").AppendLine(library.Summary());
        var conditions=library.SubMods.Where(s=>s.Conditions!=null).SelectMany(s=>s.Conditions!.SelectMany(c=>c.Flatten())).ToList();
        text.AppendLine($"Conditions parsed: {conditions.Count} of {conditions.Select(c=>c.Name).Distinct().Count()} type(s): "+string.Join(", ",conditions.GroupBy(c=>c.Name).OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key).Select(g=>$"{g.Key} {g.Count()}")));
        var unknown=conditions.Where(c=>c.Unregistered).GroupBy(c=>c.Name).ToList();
        text.AppendLine("Condition types the plugin does not register: "+(unknown.Count==0?"none":string.Join(", ",unknown.Select(g=>$"{g.Key} {g.Count()}"))));
        var plugin=conditions.Where(c=>c.Spec?.Source==OarSource.Plugin).GroupBy(c=>c.Name).ToList();
        if(plugin.Count>0)text.AppendLine("Conditions registered by another plugin (F4Parkour): "+string.Join(", ",plugin.Select(g=>$"{g.Key} {g.Count()}")));
        text.AppendLine("Conditions the game leaves out (failed to initialize): "+conditions.Count(c=>c.Dropped!=null));
        text.AppendLine($"Submods with a track filter enabled: {library.SubMods.Count(s=>s.TrackFilter.Enabled)}; with variants: {library.SubMods.Count(s=>s.Replacements.Any(r=>r.HasVariants))}; with leafMatching: {library.SubMods.Count(s=>s.LeafMatching)}; disabled: {library.SubMods.Count(s=>s.Disabled)}; without config.json: {library.SubMods.Count(s=>!s.HasConfig)}");
        var problems=library.AllProblems().ToList();
        text.AppendLine("Findings by kind: "+(problems.Count==0?"none":string.Join(", ",problems.GroupBy(p=>p.Problem.Severity+" "+p.Problem.Code).OrderBy(g=>g.Key).Select(g=>$"{g.Key} {g.Count()}"))));
        var rejected=library.SubMods.Where(s=>s.Rejected).ToList();
        text.AppendLine($"Submods the game would not load: {rejected.Count}");
        foreach(var sub in rejected)text.AppendLine($"  {sub.Label}: "+string.Join(" | ",sub.Problems.Concat(sub.Mod.Problems).Where(p=>p.Severity==OarSeverity.Rejected).Select(p=>p.Text)));
        text.AppendLine();
        foreach(var mod in library.Mods){
            text.AppendLine($"MOD {mod.Name}{(mod.Author.Length>0?" by "+mod.Author:"")}  [{mod.SourceLabel}]{(mod.ArchiveOnly?"  (archived)":"")}");
            text.AppendLine($"  folder {mod.Root}");
            if(mod.Description.Length>0)text.AppendLine("  "+mod.Description.ReplaceLineEndings(" "));
            foreach(var p in mod.Problems)text.AppendLine("  "+p);
            foreach(var sub in mod.SubMods.OrderByDescending(s=>s.Priority).ThenBy(s=>s.Order))text.Append(Describe(sub));
            text.AppendLine();
        }
        return text.ToString();
    }
    static object Json(OarLibrary library)=>new{summary=library.Summary(),mods=library.Mods.Select(m=>new{m.Name,m.Author,m.Root,m.Rejected,problems=m.Problems.Select(p=>p.ToString()),
        submods=m.SubMods.Select(s=>new{s.Name,s.Root,s.Priority,s.PrioritySource,s.Disabled,s.Rejected,s.Interruptible,s.ReplaceOnLoop,s.ReplaceOnEcho,s.ReplaceAnnotations,s.PlayOnceFullBody,s.LeafMatching,s.KeepRandomResultsOnLoop,s.ShareRandomResults,
            s.CustomBlendTimeOnInterrupt,s.CustomBlendOutTime,curve=s.BlendCurve.ToString(),s.DeactivationDelay,s.EndClipIfShorter,s.PreserveExtractedMotion,s.SuppressAllAnnotations,s.SuppressedAnnotations,s.EventsOnStart,s.EventsOnEnd,
            variants=new{s.VariantsEnabled,s.VariantSequential,s.RerollWhileActive,s.VariantWeights},
            trackFilter=!s.TrackFilter.Present?null:new{s.TrackFilter.Enabled,mode=s.TrackFilter.ModeName,s.TrackFilter.Weight,s.TrackFilter.BlendInTime,s.TrackFilter.BlendOutTime,s.TrackFilter.BlendOutAtEnd,s.TrackFilter.SampleFrame,s.TrackFilter.Bones,s.TrackFilter.IncludeChildren,s.TrackFilter.ExcludeBones,s.TrackFilter.ExcludeChildren,s.TrackFilter.FreezeBones,s.TrackFilter.ModelSpaceAnchor,s.TrackFilter.NativeIdlePlayback,s.TrackFilter.TriggerOnlySpecialIdle,s.TrackFilter.SyncToSourceCycle,s.TrackFilter.LoopSourcePrefixes},
            conditions=s.Conditions?.Select(Tree),replacements=s.Replacements.Select(r=>new{r.Suffix,r.OriginalPath,files=r.Variants.Select(v=>new{v.File,v.CacheSuffix,v.Weight})}),problems=s.Problems.Select(p=>p.ToString())})})};
    static object Tree(OarCondition c)=>new{condition=c.Name,c.Negated,c.Disabled,parameters=c.Parameters(),dropped=c.Dropped,registered=!c.Unregistered,children=c.Children.Count==0?null:c.Children.Select(Tree)};

    /// <summary>The scene facts a run without a window uses: the player, HumanRace when loaded, male, the view the clip's path names.</summary>
    public static OarSceneFacts DefaultFacts(Records? records,string clipPath,GameRecord? weapon=null)
    {
        var facts=new OarSceneFacts{IsPlayer=true,ClipPath=clipPath,FirstPerson=OarPaths.FirstPerson(clipPath),Weapon=weapon};
        facts.PowerArmor=OarPaths.RootSignature(clipPath).Contains("powerarmor",StringComparison.Ordinal);
        if(records!=null)facts.Race=records.All.Values.FirstOrDefault(r=>r.Kind=="RACE"&&r.EditorId==(facts.PowerArmor?"PowerArmorRace":"HumanRace"));
        if(weapon!=null&&records!=null)facts.WeaponKeywords=new Fo4WeaponAnimations(records).DefaultKeywords(weapon);
        return facts;
    }
    static int Inspect(string[] arguments)
    {
        string? Option(string name)=>arguments.LastOrDefault(a=>a.StartsWith(name+"=",StringComparison.OrdinalIgnoreCase))?[(name.Length+1)..];
        var plain=arguments.Where(a=>!a.Contains('=')||Directory.Exists(a)||File.Exists(a.Split('|')[0])).ToArray();
        if(plain.Length==0){Console.Error.WriteLine("--oar-inspect needs a Data folder, a Mod Organizer 2 instance or a mod folder after it.");return 2;}
        string source=plain[0];string? clipName=plain.Length>1?plain[1]:null;
        string output=Path.GetFullPath(Option("out")??AppContext.BaseDirectory);Directory.CreateDirectory(output);
        var total=Stopwatch.StartNew();var text=new StringBuilder();var json=new Dictionary<string,object?>();
        var assets=new Assets();var records=new Records();
        var watch=Stopwatch.StartNew();
        assets.MountAny(source,false,new Progress<string>(),false).GetAwaiter().GetResult();
        foreach(string add in arguments.Where(a=>a.StartsWith("add=",StringComparison.OrdinalIgnoreCase)).Select(a=>a[4..]))assets.Mount(add,true,new Progress<string>(),false).GetAwaiter().GetResult();
        double mountMs=watch.Elapsed.TotalMilliseconds;watch.Restart();
        bool wantRecords=Option("records")!="0";
        if(wantRecords)records.Load(assets,assets.Instance?.PluginsFile);
        double recordsMs=watch.Elapsed.TotalMilliseconds;watch.Restart();
        var library=OarLibrary.Load(assets);
        double libraryMs=watch.Elapsed.TotalMilliseconds;
        text.AppendLine("OPEN ANIMATION REPLACER INSPECTION").AppendLine("Source: "+source+(assets.Instance is {} instance?$" (MO2 profile {instance.Profile}, {instance.ModFolders.Count:N0} mods enabled)":""));
        foreach(string add in arguments.Where(a=>a.StartsWith("add=",StringComparison.OrdinalIgnoreCase)))text.AppendLine("Mounted on top: "+add[4..]);
        text.AppendLine($"Plugin settings: bEnabled {library.Settings.Enabled}, bDirectPathMatching {library.Settings.DirectPathMatching}, bSkeletonCompatibilityGate {library.Settings.SkeletonCompatibilityGate} ({library.Settings.Source})");
        text.AppendLine(OarRegistry.Coverage());
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,$"Time: mount {mountMs:0} ms, records {recordsMs:0} ms ({records.All.Count:N0} records), replacer files {libraryMs:0} ms")).AppendLine();
        text.Append(Report(library,"MOUNTED FILES: what the game loads"));
        json["source"]=source;json["settings"]=library.Settings;json["coverage"]=OarRegistry.Coverage();json["mounted"]=Json(library);
        json["timeMs"]=new Dictionary<string,double>{["mount"]=mountMs,["records"]=recordsMs,["replacerFiles"]=libraryMs};
        var scans=new List<object>();
        foreach(string folder in arguments.Where(a=>a.StartsWith("scan=",StringComparison.OrdinalIgnoreCase)).Select(a=>a[5..])){
            var scanned=OarLibrary.Load(OarFiles.FromFolder(folder));
            text.Append(Report(scanned,"SCANNED FOLDER, read as it is on disk and not mounted: "+folder));
            scans.Add(new{folder,library=Json(scanned)});
        }
        json["scanned"]=scans;
        // Resolution: the named clip, or with no name every plain clip some submod can replace.
        var state=Option("state") is {} stateFile&&File.Exists(stateFile)?OarActorState.FromJson(File.ReadAllText(stateFile)):new OarActorState{SkeletonGate=library.Settings.SkeletonCompatibilityGate};
        GameRecord? weapon=Option("weapon") is {} weaponId?records.All.Values.FirstOrDefault(r=>r.Kind=="WEAP"&&r.EditorId.Equals(weaponId,StringComparison.OrdinalIgnoreCase)):null;
        var plugins=Plugins(assets,wantRecords?records:null);
        var clips=assets.Paths.Where(p=>p.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)&&p.IndexOf("\\"+OarPaths.Folder+"\\",StringComparison.OrdinalIgnoreCase)<0&&ClipCatalog.IsClip(p)).ToList();
        var targets=clipName!=null
            ?clips.Where(p=>p.EndsWith("\\"+Assets.Normalize(clipName),StringComparison.OrdinalIgnoreCase)||p.Equals(Assets.Normalize(clipName),StringComparison.OrdinalIgnoreCase)||Path.GetFileNameWithoutExtension(p).Equals(clipName,StringComparison.OrdinalIgnoreCase)).ToList()
            :clips.Where(p=>OarResolver.For(library,p).Count>0).ToList();
        text.AppendLine("== RESOLUTION under "+(Option("state")!=null?"the given state":"the default state")+" ==");
        text.AppendLine("State values changed from their defaults: "+(state.Changed().Any()?string.Join("; ",state.Changed()):"none"));
        text.AppendLine(clipName!=null?$"{targets.Count} clip(s) named {clipName}":$"{targets.Count} of {clips.Count:N0} plain clip(s) have a submod that can replace them").AppendLine();
        var resolutions=new List<object>();
        // Clips some submod can replace come first; the list is cut at 60 named clips, or 400 without a name.
        if(clipName!=null)text.AppendLine($"{targets.Count(p=>OarResolver.For(library,p).Count>0)} of them have a submod that can replace them").AppendLine();
        foreach(string clip in targets.OrderBy(p=>OarResolver.For(library,p).Count>0?0:1).ThenBy(p=>p,StringComparer.OrdinalIgnoreCase).Take(clipName!=null?60:400)){
            var facts=DefaultFacts(wantRecords?records:null,clip,weapon);
            var ctx=new OarContext(state,facts,wantRecords?records:null,library){Plugins=plugins};
            var resolution=OarResolver.Resolve(library,clip,ctx);
            text.AppendLine("Actor: "+facts.Describe(records)).Append(resolution.Explain());
            foreach(string note in OarPlayback.From(resolution).Notes)text.AppendLine("Playback: "+note);
            text.AppendLine();
            resolutions.Add(resolution.ToJson());
        }
        json["resolutions"]=resolutions;
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,$"Total time {total.Elapsed.TotalSeconds:0.0} s"));
        File.WriteAllText(Path.Combine(output,"oar-inspect.txt"),text.ToString());
        File.WriteAllText(Path.Combine(output,"oar-inspect.json"),JsonSerializer.Serialize(json,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));
        foreach(string line in text.ToString().Split('\n').Where(l=>l.StartsWith("==")||l.StartsWith("Conditions parsed")||l.StartsWith("Condition types")||l.StartsWith("Submods the game")||l.StartsWith("Time")||l.StartsWith("Total")||l.Contains(" mod(s), ")))Console.WriteLine(line.TrimEnd());
        return 0;
    }
}
