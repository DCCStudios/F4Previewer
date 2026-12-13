using System.Diagnostics;
using System.Text;
using FO4_Base_Library;

namespace FO4Preview;

// Window-less checks of the asset layer against a real installation. Each writes a text report beside the exe.
internal static class Fo4CatalogProbe
{
    static readonly Progress<string> Quiet=new();
    static string Out(string name)=>Path.Combine(AppContext.BaseDirectory,name);
    /// <summary>Mounts a Data folder, or a Mod Organizer 2 instance when the argument is ModOrganizer.ini or a folder
    /// that holds one.</summary>
    internal static async Task<Assets> Mount(string target,string? profile,bool clips=true)
    {
        var assets=new Assets();
        bool instance=target.EndsWith(".ini",StringComparison.OrdinalIgnoreCase)||File.Exists(Path.Combine(target,"ModOrganizer.ini"));
        if(instance)await assets.MountInstance(Mo2Instance.Load(target,profile),Quiet,clips);else await assets.Mount(target,false,Quiet,clips);
        return assets;
    }
    // Compares the mounted winner of sampled conflicting paths with Mod Organizer's rule worked out a second way:
    // straight from modlist.txt and the disk, top line first, without the index.
    static void ConflictCheck(Assets assets,Mo2Instance instance,Action<string> line)
    {
        var enabled=File.ReadLines(Path.Combine(instance.ProfileFolder,"modlist.txt")).Where(l=>l.StartsWith('+')).Select(l=>Path.Combine(instance.ModsFolder,l[1..].TrimEnd())).Where(Directory.Exists).ToList();
        string Expected(string path){
            string overwrite=Path.Combine(instance.OverwriteFolder,path);if(File.Exists(overwrite))return overwrite;
            foreach(string mod in enabled){string file=Path.Combine(mod,path);if(File.Exists(file))return file;}
            string data=Path.Combine(instance.DataFolder,path);if(File.Exists(data))return data;
            return assets.ArchivesHolding(path).LastOrDefault()??"";
        }
        var providers=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        foreach(string folder in assets.Folders)foreach(string file in assets.LooseFiles(folder))providers[file]=providers.GetValueOrDefault(file)+1;
        var conflicts=providers.Where(p=>p.Value>1&&p.Key.Contains('\\')).Select(p=>p.Key).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).ToArray();
        line($"loose paths provided by more than one folder: {conflicts.Length:N0} of {providers.Count:N0}");
        var random=new Random(4);int matched=0,total=0;
        var sample=Enumerable.Range(0,14).Select(_=>conflicts[random.Next(conflicts.Length)]).ToList();
        // Also paths that exist both loose and inside an active archive, and paths two active archives both hold.
        var looseAndArchive=providers.Keys.Where(p=>p.EndsWith(".nif",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)).Where(p=>assets.ArchivesHolding(p).Any()).Take(4000).ToArray();
        sample.AddRange(Enumerable.Range(0,Math.Min(6,looseAndArchive.Length)).Select(_=>looseAndArchive[random.Next(looseAndArchive.Length)]));
        var archiveOnly=assets.Paths.Where(p=>!providers.ContainsKey(p)&&p.EndsWith(".nif",StringComparison.OrdinalIgnoreCase)).Where(p=>assets.ArchivesHolding(p).Skip(1).Any()).Take(4).ToArray();
        sample.AddRange(archiveOnly);
        foreach(string path in sample){
            string expected=Expected(path),actual=assets.Source(path);bool ok=expected.Equals(actual,StringComparison.OrdinalIgnoreCase);total++;if(ok)matched++;
            var holders=assets.ArchivesHolding(path).Select(Path.GetFileName).ToArray();
            line($"  {(ok?"MATCH":"DIFFERENT")} {path}: {providers.GetValueOrDefault(path)} loose providers, archives [{string.Join(", ",holders)}] -> {actual}{(ok?"":"  expected "+expected)}");
        }
        line($"conflict check: {matched} of {total} sampled winners match Mod Organizer's rule");
    }
    // Textures from DX10 archives, picked evenly across the archives that hold any, base game and mods alike.
    static IEnumerable<string> DdsSample(Assets assets,string[] paths)=>paths.Where(p=>p.EndsWith(".dds",StringComparison.OrdinalIgnoreCase)&&assets.FromArchive(p))
        .GroupBy(assets.Source,StringComparer.OrdinalIgnoreCase).OrderBy(g=>g.Key,StringComparer.OrdinalIgnoreCase).Where((_,i)=>i%Math.Max(1,7)==0).Take(40).Select(g=>g.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).ElementAt(g.Count()/2));
    // --mount-probe <Data folder | ModOrganizer.ini | instance folder> [profile]
    internal static void MountProbe(string target,string? profile)
    {
        var log=new List<string>();
        void Line(string text){log.Add(text);File.WriteAllLines(Out("mount-probe.txt"),log);}
        long before=GC.GetTotalMemory(true);
        var watch=Stopwatch.StartNew();
        var assets=Mount(target,profile).GetAwaiter().GetResult();
        Line($"target: {target}");
        if(assets.Instance is {} mo)Line($"instance: {mo}; data {mo.DataFolder}; overwrite {mo.OverwriteFolder}; ini {string.Join(" + ",mo.IniFiles)}");
        Line($"mount: {assets.LastMount}");
        Line($"wall time including instance read: {watch.ElapsedMilliseconds:N0} ms");
        Line($"managed memory held by the index and catalog: {(GC.GetTotalMemory(true)-before)/1048576.0:N0} MB; process working set {Process.GetCurrentProcess().WorkingSet64/1048576.0:N0} MB");
        var paths=assets.Paths.ToArray();
        Line("paths by extension: "+string.Join(", ",paths.GroupBy(p=>Path.GetExtension(p).ToLowerInvariant()).OrderByDescending(g=>g.Count()).Select(g=>$"{g.Key} {g.Count():N0}")));
        Line($"paths from archives {paths.Count(assets.FromArchive):N0}, loose {paths.Count(p=>!assets.FromArchive(p)):N0}");
        Line($"clips: {assets.Clips.Count:N0}");
        foreach(var group in assets.Clips.GroupBy(c=>(c.Framework,c.Actor,c.Perspective)).OrderByDescending(g=>g.Count()).Take(60))
            Line($"  {group.Key.Framework} | {group.Key.Actor} | {group.Key.Perspective}: {group.Count():N0} clips in {group.Select(c=>c.Category).Distinct(StringComparer.OrdinalIgnoreCase).Count():N0} categories");
        var oar=assets.Clips.Where(c=>c.Framework=="OAR").ToList();
        Line($"OAR: {oar.Count:N0} clips, {oar.Select(c=>c.ConfigPath.Length>0?c.ConfigPath:c.Mod+"/"+c.Group).Distinct(StringComparer.OrdinalIgnoreCase).Count():N0} submods, {oar.Select(c=>c.Mod).Distinct().Count():N0} replacer mods");
        foreach(var sub in oar.GroupBy(c=>(c.Mod,c.Group,c.Priority,c.Disabled,c.SourceName)).OrderBy(g=>g.Key.Mod).ThenByDescending(g=>g.Key.Priority))
            Line($"  {sub.Key.Mod} / {sub.Key.Group} [{sub.Key.SourceName}] priority {sub.Key.Priority}{(sub.Key.Disabled?" disabled":"")}: {sub.Count()} clips, {sub.Count(c=>c.VariantGroup.Length>0)} variants, e.g. {sub.First().Path} -> {sub.First().ReplacementKey}");
        var index=ClipOverrides.Index(assets.Clips);
        Line($"plain clips an OAR submod can replace: {assets.Clips.Count(c=>c.Framework==ClipOverrides.Plain&&ClipOverrides.For(c,index).Count>0):N0}");
        Line($"hkx paths that are not clips: {paths.Count(p=>p.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase))-assets.Clips.Count:N0}");
        var others=paths.Where(p=>p.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)&&!ClipCatalog.IsClip(p)).ToArray();
        Line("  by folder name: "+string.Join(", ",others.GroupBy(p=>Path.GetFileName(Path.GetDirectoryName(p))??"",StringComparer.OrdinalIgnoreCase).OrderByDescending(g=>g.Count()).Take(40).Select(g=>$"{g.Key} {g.Count()}")));
        Line("  clips with a folder named like a non-clip folder: "+string.Join(" | ",assets.Clips.Where(c=>c.Path.Split('\\').Any(s=>s.ToLowerInvariant() is "behaviors" or "characters" or "characterassets" or "character assets")).Take(8).Select(c=>c.Path)));
        Line("  odd actors: "+string.Join(" | ",assets.Clips.Where(c=>c.Actor.Contains("1stPerson",StringComparison.OrdinalIgnoreCase)||c.Actor.Length==0).Take(6).Select(c=>c.Path)));
        File.WriteAllLines(Out("mount-probe-nonclips.txt"),others.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase));
        File.WriteAllLines(Out("mount-probe-clips.txt"),assets.Clips.Select(c=>$"{c.Path}	{c.Framework}	{c.Mod}	{c.Actor}	{c.Perspective}	{c.Category}	{c.ReplacementKey}"));
        Line($"archives ({assets.Archives.Count(a=>a.Active)} active of {assets.Archives.Count}):");
        foreach(var (file,active,entries) in assets.Archives.Take(400))Line($"  {(active?"+":"-")} {entries,7:N0}  {file}");
        if(assets.Instance is {} instance)ConflictCheck(assets,instance,Line);
        Line("diagnostics: "+assets.Diagnostics.Count);
        foreach(string d in assets.Diagnostics.Take(40))Line("  "+d);
        // A texture from a DX10 archive must come back as a whole DDS file, a general archive entry as its own bytes.
        foreach(string sample in new[]{@"textures\actors\character\basehumanmale\basemalehead_d.dds",@"textures\weapons\huntingrifle\huntingrifle_d.dds",@"meshes\actors\character\characterassets\skeleton.nif",
            @"meshes\actors\character\animations\weapon\huntingrifle\wpnreload.hkx",@"materials\weapons\huntingrifle\huntingrifle.bgsm",@"strings\fallout4_en.strings"}.Concat(DdsSample(assets,paths))){
            if(!assets.Exists(sample)){Line("sample missing: "+sample);continue;}
            byte[] bytes=assets.Read(sample);string magic=Encoding.ASCII.GetString(bytes,0,Math.Min(4,bytes.Length)).Replace('\0','.');
            string detail="";
            if(sample.EndsWith(".dds",StringComparison.OrdinalIgnoreCase)&&bytes.Length>128){
                int height=BitConverter.ToInt32(bytes,12),width=BitConverter.ToInt32(bytes,16),mips=BitConverter.ToInt32(bytes,28);string fourCc=Encoding.ASCII.GetString(bytes,84,4);
                int header=fourCc=="DX10"?148:128;uint dxgi=fourCc=="DX10"?BitConverter.ToUInt32(bytes,128):0;
                // Block-compressed size of the full mip chain, to compare with the payload that came back.
                int block=fourCc is "DXT1" or "ATI1" or "BC4U"||dxgi is 71 or 72 or 80 or 81?8:16;long expected=0;
                bool blocks=fourCc is "DXT1" or "DXT3" or "DXT5" or "ATI1" or "ATI2" or "BC4U" or "BC5U"||dxgi is >=70 and <=84 or >=94 and <=99;
                for(int m=0,w=width,h=height;m<Math.Max(1,mips);m++,w=Math.Max(1,w/2),h=Math.Max(1,h/2))expected+=Math.Max(1,(w+3)/4)*(long)Math.Max(1,(h+3)/4)*block;
                detail=$" {width}x{height} mips {mips} fourCC {fourCc} dxgi {dxgi} payload {bytes.Length-header:N0}"+(blocks?$" expected {expected:N0} {(expected==bytes.Length-header?"MATCH":"MISMATCH")}":"");
                try{var texture=DirectXTexWrapperCLI.Loader.LoadTextures([bytes],false,true)[0];detail+=$" loader decoded {texture.Levels[0].Width}x{texture.Levels[0].Height}, {texture.Levels.Count} levels";}catch(Exception ex){detail+=" LOADER FAILED "+ex.Message;}
            }
            Line($"sample {sample}: {bytes.Length:N0} bytes, magic {magic}{detail}, from {assets.Source(sample)}");
        }
    }
}
internal static class Fo4SubgraphProbe
{
    static string Out(string name)=>Path.Combine(AppContext.BaseDirectory,name);
    // --weapon-anims <Data folder | ModOrganizer.ini> [profile]
    internal static void Run(string target,string? profile)
    {
        var log=new List<string>();
        void Line(string text){log.Add(text);File.WriteAllLines(Out("weapon-anims.txt"),log);}
        var watch=System.Diagnostics.Stopwatch.StartNew();
        // The rule checks on made-up records first; their own log is fo4-subgraph-tests.txt.
        try{Fo4SubgraphTests.Run();Line("subgraph rule checks: all passed");}catch(Exception ex){Line("subgraph rule checks FAILED: "+ex.Message);}
        var assets=Fo4CatalogProbe.Mount(target,profile).GetAwaiter().GetResult();
        long mounted=watch.ElapsedMilliseconds;
        var records=new Records();records.Load(assets,assets.Instance?.PluginsFile);
        Line($"mounted in {mounted:N0} ms, records loaded in {watch.ElapsedMilliseconds-mounted:N0} ms: {records.All.Count:N0} records, {records.Diagnostics.Count} diagnostics");
        foreach(string d in records.Diagnostics.Take(10))Line("  "+d);
        var races=records.Of("RACE").ToList();
        File.WriteAllText(Out("subgraphs.txt"),string.Join("\n",races.Select(r=>Fo4Subgraphs.Dump(records,r))));
        Line($"races {races.Count}, with own subgraph entries {races.Count(r=>Fo4Subgraphs.Own(r).Count>0)}");
        var human=records.All.Values.First(r=>r.Kind=="RACE"&&r.EditorId=="HumanRace");
        // The plugin order Records.Load used, worked out again here, so additive entries go in true load order.
        var loadOrder=LoadOrder(assets);
        var map=new Fo4WeaponAnimations(records,loadOrder);var subgraphs=map.Subgraphs(human);var store=map.Store(human);
        string Name(string key)=>map.KeywordName(key);
        string Entry(Fo4Subgraph s)=>$"{s.Race}#{s.Index} actor[{string.Join(", ",s.ActorKeywords.Select(Name))}] target[{string.Join(", ",s.TargetKeywords.Select(Name))}]";
        bool SameFolders(Fo4Subgraph a,Fo4Subgraph b)=>Fo4WeaponAnimations.FolderPaths(a).SequenceEqual(Fo4WeaponAnimations.FolderPaths(b),StringComparer.OrdinalIgnoreCase);
        Line($"load order: {loadOrder.Count} plugins; HumanRace uses the list of {store.Source.EditorId} [{store.Source.Key}]");
        Line($"HumanRace: {subgraphs.Count:N0} entries kept; by role and perspective: "+string.Join(", ",subgraphs.GroupBy(s=>s.RoleName+(s.FirstPerson?" 1st":" 3rd")).Select(g=>$"{g.Key} {g.Count()}")));
        Line($"  dropped at load: {store.Dropped.Count:N0}; "+string.Join(", ",store.Dropped.GroupBy(d=>$"{d.Reason}, {d.Entry.RoleName} {(d.Entry.FirstPerson?"1st":"3rd")}").OrderByDescending(g=>g.Count()).Select(g=>$"{g.Key}: {g.Count()}")));
        var sources=races.Select(map.Store).GroupBy(st=>st.Source.Key).Select(g=>g.First()).ToList();
        Line($"  all races: {sources.Count} distinct subgraph lists, dropped {sources.Sum(st=>st.Dropped.Count):N0}: "+string.Join(", ",sources.SelectMany(st=>st.Dropped).GroupBy(d=>d.Reason).Select(g=>$"{g.Key} {g.Count():N0}")));
        var lost=store.Dropped.Where(d=>d.Entry.Race!=store.Source.Key&&d.DuplicateOf!=null&&d.Entry.Role==Fo4Subgraph.RoleWeapon&&!SameFolders(d.Entry,d.DuplicateOf)).ToList();
        Line($"  dropped entries that came from records adding to the race: {store.Dropped.Count(d=>d.Entry.Race!=store.Source.Key):N0}; of those, Weapon entries whose folders differ from the kept entry: {lost.Count:N0}");
        foreach(var d in lost.Take(12))
            Line($"    {(d.Entry.FirstPerson?"1st":"3rd")} {Entry(d.Entry)} first folder {Fo4WeaponAnimations.FolderPaths(d.Entry).FirstOrDefault()}; kept {d.DuplicateOf!.Race}#{d.DuplicateOf.Index} first folder {Fo4WeaponAnimations.FolderPaths(d.DuplicateOf).FirstOrDefault()}");
        var additives=Fo4Subgraphs.Additives(records,Fo4Subgraphs.PluginRank(records,loadOrder));
        Line($"  records adding to HumanRace itself, ignored because it names a template: {additives[human.Key].Count()}; adding to {store.Source.EditorId}: {additives[store.Source.Key].Count()}");
        var guessed=Fo4Subgraphs.Additives(records);
        var trueOrder=additives[store.Source.Key].Select(r=>r.Key).ToList();var guessedOrder=guessed[store.Source.Key].Select(r=>r.Key).ToList();
        int firstOff=Enumerable.Range(0,Math.Min(trueOrder.Count,guessedOrder.Count)).FirstOrDefault(i=>trueOrder[i]!=guessedOrder[i],-1);
        Line($"  additive order from record insertion matches true load order: {trueOrder.SequenceEqual(guessedOrder)}"+(firstOff<0?"":$"; first difference at {firstOff}: true {trueOrder[firstOff]}, guessed {guessedOrder[firstOff]}; records out of place {Enumerable.Range(0,trueOrder.Count).Count(i=>trueOrder[i]!=guessedOrder[i])}"));
        var templated=records.All.Values.Where(r=>r.Kind=="RACE"&&(r.First("SRAC")?.UInt()??0)!=0).ToList();
        Line($"  races naming a template: {templated.Count}; of those with inline entries the template rule ignores: {templated.Count(r=>Fo4Subgraphs.Own(r).Count>0)} ({string.Join(", ",templated.Where(r=>Fo4Subgraphs.Own(r).Count>0).Take(8).Select(r=>$"{r.EditorId} {Fo4Subgraphs.Own(r).Count}"))})");
        Line($"  weapon entries without target keywords: {subgraphs.Count(s=>s.Role==Fo4Subgraph.RoleWeapon&&s.TargetKeywords.Length==0)}; of those with actor keywords: "+string.Join("; ",subgraphs.Where(s=>s.Role==Fo4Subgraph.RoleWeapon&&s.TargetKeywords.Length==0&&s.ActorKeywords.Length>0).Select(s=>(s.FirstPerson?"1st ":"3rd ")+Entry(s))));
        Line($"  path folders named: {subgraphs.SelectMany(Fo4WeaponAnimations.FolderPaths).Distinct(StringComparer.OrdinalIgnoreCase).Count():N0}");
        var raceKeywords=Fo4Subgraphs.Keywords(human);
        Line($"  HumanRace keywords: {string.Join(", ",raceKeywords.Select(Name))}; weapon entries whose actor keywords include one of them: {subgraphs.Count(s=>s.Role==Fo4Subgraph.RoleWeapon&&s.ActorKeywords.Any(raceKeywords.Contains))}");
        var playerNpc=records.All.GetValueOrDefault("fallout4.esm|000007");
        Line($"  AnimArchetypePlayer resolves to {map.KeywordKey("AnimArchetypePlayer")}; KYWD records named so: {string.Join(", ",records.All.Values.Where(r=>r.Kind=="KYWD"&&r.EditorId.Equals("AnimArchetypePlayer",StringComparison.OrdinalIgnoreCase)).Select(r=>r.Key))}; Player NPC keywords: {(playerNpc==null?"no record":string.Join(", ",Fo4Subgraphs.Keywords(playerNpc).Select(Name)))}");
        Line($"  KYWD editor IDs held by more than one record: {records.All.Values.Where(r=>r.Kind=="KYWD").GroupBy(r=>r.EditorId,StringComparer.OrdinalIgnoreCase).Count(g=>g.Count()>1)}");
        Line($"  actor keyword counts of weapon entries: "+string.Join(", ",subgraphs.Where(s=>s.Role==Fo4Subgraph.RoleWeapon).GroupBy(s=>(s.FirstPerson,s.ActorKeywords.Length)).OrderBy(g=>g.Key).Select(g=>$"{(g.Key.FirstPerson?"1st":"3rd")} {g.Key.Length}: {g.Count()}")));
        Line("  actor keywords used by weapon entries: "+string.Join(", ",subgraphs.Where(s=>s.Role==Fo4Subgraph.RoleWeapon).SelectMany(s=>s.ActorKeywords).GroupBy(k=>k,StringComparer.OrdinalIgnoreCase).OrderByDescending(g=>g.Count()).Select(g=>$"{Name(g.Key)} {g.Count()}")));
        var clipFolders=assets.Clips.GroupBy(c=>Path.GetDirectoryName(c.ReplacementKey)??"",StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.Count(),StringComparer.OrdinalIgnoreCase);
        var weapons=records.All.Values.Where(r=>r.Kind=="WEAP").ToList();
        var states=new (string Label,bool First,string[] Actor)[]{("3rd",false,[]),("3rdPlayer",false,["AnimArchetypePlayer"]),("1st",true,[])};
        var timing=System.Diagnostics.Stopwatch.StartNew();foreach(var w in weapons)map.DefaultKeywords(w);
        Line($"default keywords of every weapon from the record-only assembler: {timing.ElapsedMilliseconds:N0} ms");
        // Every weapon's result for the three actor states, one line each, for diffing two builds.
        var all=new List<string>();var keyed=new int[3];var several=new int[3];var empty=new int[3];
        foreach(var w in weapons.OrderBy(w=>w.Key,StringComparer.OrdinalIgnoreCase)){
            string keywords=string.Join(",",map.DefaultKeywords(w).Select(Name).OrderBy(k=>k,StringComparer.OrdinalIgnoreCase));
            for(int i=0;i<states.Length;i++){
                var (label,first,actor)=states[i];
                var f=map.Folders(human,w,first,null,null,actor);var s=f.Entry;
                if(s==null)empty[i]++;else if(s.TargetKeywords.Length>0)keyed[i]++;
                if(f.Several)several[i]++;
                all.Add(string.Join("\t",w.Key,w.EditorId,label,s==null?"-":$"{s.Race}#{s.Index}",f.Subgraphs.Count,f.Folders.FirstOrDefault()??"-",
                    s==null?"":string.Join(",",s.ActorKeywords.Select(Name)),s==null?"":string.Join(",",s.TargetKeywords.Select(Name)),keywords));
            }
        }
        File.WriteAllLines(Out("weapon-anims-all.tsv"),all);
        for(int i=0;i<states.Length;i++)Line($"WEAP records {weapons.Count:N0}, {states[i].Label}: first result has target keywords {keyed[i]:N0}, more than one result {several[i]:N0}, no result {empty[i]:N0}");
        Line($"  from WEAP keywords alone, without object mods: {weapons.Count(w=>map.Folders(human,w,false,Array.Empty<GameRecord>()).Entry is {NoTargetKeywords:false}):N0} third person with a keyworded first result");
        // The indexed match must give what a plain scan of every stored entry gives.
        int compared=0,differ=0;
        foreach(var w in weapons.Where((_,i)=>i%4==0))for(int i=0;i<states.Length;i++){
            var actor=map.ActorKeywords(human,states[i].Actor);var weaponKeywords=map.DefaultKeywords(w);
            var indexed=map.Match(human,Fo4Subgraph.RoleWeapon,states[i].First,actor,weaponKeywords);
            var scanned=Fo4WeaponAnimations.MatchOrdered(map.Entries(human,Fo4Subgraph.RoleWeapon,states[i].First),actor,weaponKeywords);
            compared++;if(!indexed.SequenceEqual(scanned))differ++;
        }
        Line($"indexed match against a full scan: {differ} of {compared} weapon and state pairs differ");
        // What the approximate plugin order (no load order passed) changes.
        var guessMap=new Fo4WeaponAnimations(records);int orderDiffer=0;
        foreach(var w in weapons)for(int i=0;i<states.Length;i++)if(!map.Folders(human,w,states[i].First,null,null,states[i].Actor).Subgraphs.Select(s=>(s.Race,s.Index)).SequenceEqual(guessMap.Folders(human,w,states[i].First,null,null,states[i].Actor).Subgraphs.Select(s=>(s.Race,s.Index))))orderDiffer++;
        Line($"results that change when the load order is guessed from record insertion: {orderDiffer} of {weapons.Count*states.Length}; entries dropped that way {guessMap.Store(human).Dropped.Count}");
        // The record side against a full default build with the real files, for a sample.
        var assembler=new Fo4WeaponAssembler(records,assets);int builds=0,keywordDiffer=0;
        foreach(var w in weapons.Where(w=>!w.Plugin.StartsWith("Fallout4",StringComparison.OrdinalIgnoreCase)).Where((_,i)=>i%60==0).Take(150)){
            builds++;if(!assembler.DefaultBuild(w).Keywords.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(map.DefaultKeywords(w)))keywordDiffer++;
        }
        Line($"default keywords from the record-only assembler against a full default build: {keywordDiffer} of {builds} sampled weapons differ");
        var mods=records.All.Values.Where(r=>r.Kind=="OMOD").ToList();
        var adds=mods.SelectMany(m=>(Fo4ObjectMods.Read(records,m)?.Properties??[]).Where(p=>p.FormKey!=null&&records.All.GetValueOrDefault(p.FormKey) is {Kind:"KYWD"}).Select(p=>(m,p))).ToList();
        Line($"OMOD records {mods.Count:N0}; properties whose value is a keyword, by (value type, function, property): "+string.Join(", ",adds.GroupBy(a=>((byte)a.p.ValueType,a.p.Function,a.p.Target)).OrderByDescending(g=>g.Count()).Take(8).Select(g=>$"{g.Key} x{g.Count()}")));
        Line("  keywords named Anims* that object mods add: "+adds.Where(a=>a.p.Target==Fo4ObjectMods.WeaponPropertyKeywords).Select(a=>Name(a.p.FormKey!)).Where(n=>n.StartsWith("Anims",StringComparison.OrdinalIgnoreCase)).Distinct().Count());
        var data=Fo4Records.For(records);
        Line($"  template combination keyword properties (target 31) by (value type, function): "+string.Join(", ",weapons.SelectMany(w=>data.Moddable(w)?.Combinations??[]).SelectMany(c=>c.Properties).Where(p=>p.Target==Fo4PropertyTarget.WeaponKeywords).GroupBy(p=>((byte)p.ValueType,p.Function)).Select(g=>$"{g.Key} x{g.Count()}")));
        string[] wanted=["HuntingRifle","10mm","Machete","BaseballBat","LaserGun","Ripper","WPNAKS74u","WPNM4Complex","m14AssaultRifle","CombatRifle","Protectron02LeftArmLaserGun","LBT_Weap_ProtonAxe","InstituteInstituteMissileLauncher_ITO"];
        int verified=0,checkedWeapons=0;
        foreach(string name in wanted){
            var found=weapons.Where(w=>w.EditorId.Equals(name,StringComparison.OrdinalIgnoreCase)).ToList();
            if(found.Count==0){Line($"weapon {name}: no WEAP record");continue;}
            foreach(var weapon in found){
                var item=data.Moddable(weapon);
                Line($"weapon {weapon.EditorId} [{weapon.Key}] \"{records.FullName(weapon)}\" keywords: {string.Join(", ",Fo4Subgraphs.Keywords(weapon).Select(Name))}");
                if(item?.Note!=null||item?.Error!=null)Line($"  record note: {item.Note} {item.Error}");
                Line($"  default combination #{item?.DefaultCombination?.Index} of {item?.Combinations.Length}; default object mods: {string.Join(", ",Fo4ObjectMods.DefaultMods(records,weapon).Select(m=>m.EditorId))}");
                var recordBuild=Fo4ObjectMods.RecordAssembler(records).DefaultBuild(weapon);
                if(recordBuild.ModsNotAttached.Count>0)Line($"  default mods left out because nothing offers their attach point: {string.Join(", ",recordBuild.ModsNotAttached.Select(Name))}; attach points the record offers: {string.Join(", ",(item?.AttachParentSlots??[]).Select(Name))}");
                Line($"  keywords the default build adds: {string.Join(", ",map.DefaultKeywords(weapon).Except(Fo4Subgraphs.Keywords(weapon)).Select(Name))}; removes: {string.Join(", ",Fo4Subgraphs.Keywords(weapon).Except(map.DefaultKeywords(weapon)).Select(Name))}");
                foreach(var (label,first,actor,npc) in new (string,bool,string[],GameRecord?)[]{("3rd person",false,[],null),("3rd person, player",false,["AnimArchetypePlayer"],null),("1st person",true,[],null),("1st person, Player NPC record",true,[],playerNpc)}){
                    var folders=map.Folders(human,weapon,first,null,null,actor,npc);
                    if(folders.Entry is not {} s){Line($"  {label}: no entry matches");continue;}
                    if(npc!=null){Line($"  {label}: entry {Entry(s)}, {(s==map.Folders(human,weapon,first,null,null,actor).Entry?"same as without it":"DIFFERENT from without it")}");continue;}
                    // The check asked for: the entry asks for a weapon keyword, its first folder exists and holds clips.
                    checkedWeapons++;if(!s.NoTargetKeywords&&clipFolders.GetValueOrDefault(folders.Folders[0])>0)verified++;
                    Line($"  {label}: entry {Entry(s)} graph {s.BehaviorGraph} (exists {assets.Exists("meshes\\"+s.BehaviorGraph)})");
                    foreach(var other in folders.Subgraphs.Skip(1))Line($"    also returned: {Entry(other)}");
                    foreach(string folder in folders.Folders)Line($"      {folder}: {clipFolders.GetValueOrDefault(folder)} clips");
                    foreach(string file in new[]{"WPNReload.hkx","WPNFireSingleReady.hkx","WPNEquip.hkx","WPNSprint.hkx","AttackA.hkx","WPNMelee.hkx"}){
                        string? played=Fo4WeaponAnimations.Resolve(assets,folders,file);
                        if(played==null)continue;
                        var users=map.WeaponsUsing(assets,human,played);
                        Line($"      {file} -> {played} [{assets.SourceLabel(played)}]; weapons that play this file: {users.Count} {(users.Any(u=>u.Key==weapon.Key)?"including this one":"NOT including this one")}: {string.Join(", ",users.Take(6).Select(u=>u.EditorId))}");
                    }
                }
            }
        }
        Line($"weapon and perspective pairs whose entry asks for a weapon keyword and whose first folder holds clips: {verified} of {checkedWeapons}");
        Line($"total {watch.ElapsedMilliseconds:N0} ms");
    }
    // The order Records.Load reads plugins in: the base game masters that exist, the implicit plugins, then plugins.txt.
    static List<string> LoadOrder(Assets assets)
    {
        var names=assets.Paths.Where(p=>!p.Contains('\\')&&Path.GetExtension(p).ToLowerInvariant() is ".esm" or ".esp" or ".esl").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var order=new List<string>();string? plugins=assets.Instance?.PluginsFile;
        if(plugins==null||!File.Exists(plugins))return order;
        order.AddRange(new[]{"Fallout4.esm","DLCRobot.esm","DLCworkshop01.esm","DLCCoast.esm","DLCworkshop02.esm","DLCworkshop03.esm","DLCNukaWorld.esm","DLCUltraHighResolution.esm"}.Where(names.Contains));
        order.AddRange(ImplicitPlugins.Read(assets.Roots));
        order.AddRange(File.ReadLines(plugins).Select(l=>l.Trim()).Where(l=>l.StartsWith('*')).Select(l=>l[1..].Trim()));
        return order.Distinct(StringComparer.OrdinalIgnoreCase).Where(assets.Exists).ToList();
    }
}
internal static class Fo4SoundProbe
{
    // The SoundPlay.<EditorID> annotation texts in an animation file, read straight from its bytes: annotation text is
    // stored as plain null-terminated strings, so this does not depend on the animation reader.
    internal static List<string> SoundIds(byte[] bytes)
    {
        var ids=new List<string>();var span=bytes.AsSpan();int at=0;
        while(true){
            int next=span[at..].IndexOf("SoundPlay."u8);if(next<0)break;at+=next+10;
            int end=at;while(end<bytes.Length&&bytes[end]>32&&bytes[end]<127)end++;
            if(end>at)ids.Add(System.Text.Encoding.ASCII.GetString(bytes,at,end-at));
        }
        return ids;
    }
    // --sound-probe <Data folder | ModOrganizer.ini> [profile]
    internal static void Run(string target,string? profile)
    {
        var log=new List<string>();
        void Line(string text){log.Add(text);File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"sound-probe.txt"),log);}
        var assets=Fo4CatalogProbe.Mount(target,profile).GetAwaiter().GetResult();
        var records=new Records();records.Load(assets,assets.Instance?.PluginsFile);
        var library=new SoundLibrary(records,assets);
        Line($"records: {records.All.Values.Count(r=>r.Kind=="SNDR"):N0} SNDR, {records.All.Values.Count(r=>r.Kind=="SOUN"):N0} SOUN, {records.All.Values.Count(r=>r.Kind=="SNCT"):N0} SNCT");
        Line("descriptor types: "+string.Join(", ",records.All.Values.Where(r=>r.Kind=="SNDR").GroupBy(r=>r.First("CNAM")?.UInt()??0).OrderByDescending(g=>g.Count()).Select(g=>$"{g.Key:X8} x{g.Count()}")));
        var soundPaths=assets.Paths.Where(p=>p.StartsWith(@"sound\",StringComparison.OrdinalIgnoreCase)).ToArray();
        Line("sound files mounted: "+string.Join(", ",soundPaths.GroupBy(p=>Path.GetExtension(p).ToLowerInvariant()+(assets.FromArchive(p)?" in archives":" loose")).OrderByDescending(g=>g.Count()).Select(g=>$"{g.Key} {g.Count():N0}")));
        // Weapon clips of the base game (served from an archive of the Data folder) and of mods (anything else).
        bool Vanilla(ClipEntry c)=>assets.FromArchive(c.Path)&&Path.GetFileName(assets.Source(c.Path)).StartsWith("Fallout4 - ",StringComparison.OrdinalIgnoreCase);
        var reloads=assets.Clips.Where(c=>c.Name.StartsWith("WPNReload",StringComparison.OrdinalIgnoreCase)||c.Name.StartsWith("WPNEquip",StringComparison.OrdinalIgnoreCase)||c.Name.StartsWith("WPNBoltCharge",StringComparison.OrdinalIgnoreCase)).ToList();
        var sets=new (string Label,List<ClipEntry> Clips)[]{("base game",reloads.Where(Vanilla).OrderBy(c=>c.Path,StringComparer.OrdinalIgnoreCase).Take(400).ToList()),("mods",reloads.Where(c=>!Vanilla(c)).OrderBy(c=>c.Path,StringComparer.OrdinalIgnoreCase).Take(1200).ToList())};
        using var player=new SoundPlayer{Offline=true};
        foreach(var (label,clips) in sets){
            var events=new List<(string Clip,string Id)>();int unreadable=0;
            foreach(var clip in clips){try{foreach(string id in SoundIds(assets.Read(clip.Path)))events.Add((clip.Path,id));}catch(Exception){unreadable++;}}
            var ids=events.Select(e=>e.Id).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(i=>i,StringComparer.OrdinalIgnoreCase).ToList();
            int resolved=0,playable=0,decoded=0,rendered=0;var failures=new List<string>();var examples=new List<string>();var kinds=new Dictionary<string,int>();
            foreach(string id in ids){
                var info=library.Resolve(id);
                if(info.Descriptor==null){failures.Add($"{id}: {string.Join(" ",info.Problems)} (in {events.First(e=>e.Id.Equals(id,StringComparison.OrdinalIgnoreCase)).Clip})");continue;}
                resolved++;
                if(!info.Playable){failures.Add($"{id}: {info.Summary()} {string.Join(" ",info.Problems)}");continue;}
                playable++;
                try{
                    double seconds=0;
                    foreach(string file in info.AllFiles){var (samples,format)=player.Decode(assets,file);if(samples.Length==0)throw new InvalidDataException(file+" decoded to no samples");string kind=Path.GetExtension(file).ToLowerInvariant()+(assets.FromArchive(file)?" from an archive":" loose");kinds[kind]=kinds.GetValueOrDefault(kind)+1;seconds=Math.Max(seconds,samples.Length/(double)format.SampleRate/format.Channels);}
                    decoded++;
                    player.StopAll();player.Play(info,assets,0);var buffer=new float[44100];player.Render(buffer);
                    if(buffer.Any(v=>Math.Abs(v)>1e-5f))rendered++;
                    if(examples.Count<14)examples.Add($"{id}: {info.Summary()}; longest file {seconds:0.00} s; e.g. {info.AllFiles.First()} [{assets.SourceLabel(info.AllFiles.First())}]");
                }catch(Exception ex){failures.Add($"{id}: decode failed: {ex.Message}");}
            }
            Line($"{label}: {clips.Count:N0} clips read ({unreadable} unreadable), {events.Count:N0} SoundPlay events, {ids.Count:N0} distinct sounds: {resolved} resolve to a descriptor, {playable} have files mounted, {decoded} decode in full, {rendered} give audible output in the offline mix");
            Line("  files decoded: "+string.Join(", ",kinds.OrderByDescending(k=>k.Value).Select(k=>$"{k.Key} {k.Value}"))+$"; descriptor types among the playable: {string.Join(", ",ids.Select(library.Resolve).Where(i=>i.Playable).GroupBy(i=>i.TypeName).Select(g=>$"{g.Key} {g.Count()}"))}");
            foreach(string example in examples)Line("  ok   "+example);
            foreach(string failure in failures.Take(25))Line("  FAIL "+failure);
            if(failures.Count>25)Line($"  and {failures.Count-25} more failures");
        }
        foreach(string problem in player.Problems.Take(10))Line("player: "+problem);
    }
}
