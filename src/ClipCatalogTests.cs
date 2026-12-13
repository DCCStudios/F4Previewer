using System.Text.Json;

namespace FO4Preview;
public static class ClipCatalogTests
{
    public static void Run()
    {
        List<string> log=[];
        void Check(bool ok,string message){log.Add((ok?"PASS ":"FAIL ")+message);File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"catalog-tests.txt"),log);if(!ok)throw new InvalidDataException(message);}
        void Skip(string message){log.Add("SKIP "+message);File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"catalog-tests.txt"),log);}
        using(var conditionDoc=JsonDocument.Parse("""{"conditions":[{"condition":"OR","Conditions":[{"condition":"CustomCheck","negated":true,"disabled":true,"requiredPlugin":"Custom.dll","Form":{"pluginName":"Example.esp","formID":"ABC"},"Comparison":">="},{"condition":"AND","Conditions":[]}]}]}""")){
            var outline=ConditionOutline.Render(conditionDoc.RootElement);
            Check(outline.Contains("ANY (OR)")&&outline.Contains("ALL (AND)")&&outline.Contains("[disabled] NOT CustomCheck"),"Readable condition outline preserves nested groups, negation and disabled state");
            Check(outline.Contains("Example.esp")&&outline.Contains("ABC")&&outline.Contains("Custom.dll")&&outline.Contains("Comparison = \">=\""),"Condition arguments and unknown plugin metadata retain their authored values");
            Check(outline.Contains("not evaluated here"),"Readable conditions never imply live actor eligibility");
        }
        // Which skeleton a clip needs: the actor folder before "animations", and the race whose ANAM names a skeleton there.
        Check(MainWindow.ClipProject(@"meshes\actors\werewolfbeast\animations\ww_walkforward.hkx")==@"meshes\actors\werewolfbeast\"
            &&MainWindow.ClipProject(@"meshes\actors\character\animations\OpenAnimationReplacer\Mod\Sub\mco_attack1.hkx")==@"meshes\actors\character\"
            &&MainWindow.ClipProject(@"meshes\actors\ambient\chicken\animations\mt_idle.hkx")==@"meshes\actors\ambient\chicken\"
            &&MainWindow.ClipProject(@"meshes\weapons\bow\animations\bow_release.hkx")==null,"A clip's actor project is the folder before its animations folder, OAR folders included");
        static Field Text(string tag,string text)=>new(tag,System.Text.Encoding.UTF8.GetBytes(text+"\0"));
        var werewolf=new GameRecord{Kind="RACE",Fields=[Text("EDID","WerewolfBeastRace"),new("DATA",new byte[4]),new("MNAM",[]),Text("ANAM",@"Actors\WerewolfBeast\Character Assets\skeleton.nif"),new("FNAM",[]),Text("ANAM",@"Actors\WerewolfBeast\Character Assets\skeleton.nif"),new("NAM1",[]),new("MNAM",[]),Text("MODL",@"Actors\Character\Character Assets\Tail.nif")]};
        var nord=new GameRecord{Kind="RACE",Fields=[Text("EDID","NordRace"),new("MNAM",[]),Text("ANAM",@"Actors\Character\Character Assets\skeleton.nif"),new("FNAM",[]),Text("ANAM",@"Actors\Character\Character Assets Female\skeleton_female.nif"),new("NAM0",[]),new("MNAM",[]),Text("ANAM",@"wrong.nif")]};
        var maleOnly=new GameRecord{Kind="RACE",Fields=[Text("EDID","BearBlackRace"),new("MNAM",[]),Text("ANAM",@"\Actors\Bear\Character Assets\skeleton.nif"),new("FNAM",[])]};
        Check(MainWindow.DeclaredSkeleton(werewolf,false)==@"meshes\Actors\WerewolfBeast\Character Assets\skeleton.nif"
            &&MainWindow.DeclaredSkeleton(nord,true)==@"meshes\Actors\Character\Character Assets Female\skeleton_female.nif"
            &&MainWindow.DeclaredSkeleton(nord,false)==@"meshes\Actors\Character\Character Assets\skeleton.nif","A race's skeleton is the ANAM after its MNAM or FNAM marker, not a field in the body or head blocks");
        var follower=new GameRecord{Kind="RACE",Fields=[Text("EDID","SC_FF7R_Cloud_Race"),new("MNAM",[]),Text("ANAM",@"SC\0_Followers\000_Cloud\Body\skeleton.nif"),new("NAM1",[]),new("MNAM",[]),Text("MODL",@"Actors\Character\Tail.nif"),new("NAM3",[]),new("MNAM",[]),Text("MODL",@"Actors\Character\DefaultMale.hkx"),new("FNAM",[]),Text("MODL",@"Actors\Character\DefaultFemale.hkx"),new("NAM4",[])]};
        var wolfBehavior=new GameRecord{Kind="RACE",Fields=[Text("EDID","WolfRace"),new("NAM3",[]),new("MNAM",[]),Text("MODL",@"Actors\Canine\WolfProject.hkx")]};
        Check(MainWindow.RaceBehaviorProject(follower,false)==@"meshes\Actors\Character\"&&MainWindow.RaceBehaviorProject(follower,true)==@"meshes\Actors\Character\"&&MainWindow.RaceBehaviorProject(wolfBehavior,true)==@"meshes\Actors\Canine\"&&MainWindow.RaceBehaviorProject(nord,false)==null,"A race animates in its behavior graph's folder, even when its skeleton NIF sits elsewhere (a follower race)");
        Check(MainWindow.DeclaredSkeleton(maleOnly,true)==@"meshes\Actors\Bear\Character Assets\skeleton.nif"&&MainWindow.DeclaredSkeleton(new GameRecord{Kind="RACE"},false)==null,"A race without a female skeleton uses the male one; a race naming none has no declared skeleton");
        // Where a clip sits, from its path alone.
        Check(ClipCatalog.Classify(@"meshes\actors\character\animations\weapon\huntingrifle\player\wpnreload.hkx")==("character",ClipCatalog.ThirdPersonLabel,@"weapon\huntingrifle\player")
            &&ClipCatalog.Classify(@"Meshes\Actors\Character\_1stPerson\Animations\HuntingRifle\WPNReload.hkx")==("Character",ClipCatalog.FirstPersonLabel,"HuntingRifle")
            &&ClipCatalog.Classify(@"meshes\actors\powerarmor\animations\mt_idle.hkx")==("powerarmor",ClipCatalog.ThirdPersonLabel,"")
            &&ClipCatalog.Classify(@"meshes\actors\dlc03\fogcrawler\animations\attack\attack1.hkx")==(@"dlc03\fogcrawler",ClipCatalog.ThirdPersonLabel,"attack"),
            "A clip's actor is the folder under meshes\\actors, its perspective comes from _1stPerson, and its category is the folders below Animations");
        Check(ClipCatalog.Classify(@"meshes\actors\character\behaviors\weaponbehavior.hkx")==null&&ClipCatalog.Classify(@"meshes\actors\character\characterassets\skeleton.hkx")==null
            &&ClipCatalog.Classify(@"meshes\actors\character\characters\character.hkx")==null&&ClipCatalog.Classify(@"Meshes\Actors\Turret\TurretMounted.hkx")==null
            &&ClipCatalog.Classify(@"meshes\actors\dlc03\angler\anglerproject.hkx")==null&&ClipCatalog.Classify(@"meshes\setdressing\jukebox\jukebox01.hkx")==null
            &&!ClipCatalog.IsClip(@"sound\voice\fallout4.esm\npcmsturges\0001a934_1.hkx"),
            "Behavior, character, skeleton and project files, and voice gesture files, are not clips");
        Check(ClipCatalog.Classify(@"Meshes\Actors\DLC03\PowerArmor\1stPerson\LeverRifle\WPNSprint.hkx")==(@"DLC03\PowerArmor",ClipCatalog.FirstPersonLabel,"LeverRifle")
            &&ClipCatalog.Classify(@"Meshes\Actors\DLC03\PowerArmor\Weapon\LeverAction\WPNReload.hkx")==(@"DLC03\PowerArmor",ClipCatalog.ThirdPersonLabel,@"Weapon\LeverAction")
            &&ClipCatalog.Classify(@"Meshes\Actors\DLC04\PowerArmor\1stPerson\Animations\AcidSoaker\WPNSprint.hkx")==(@"DLC04\PowerArmor",ClipCatalog.FirstPersonLabel,"AcidSoaker"),
            "The add-on power armor folders that drop the Animations folder or the underscore of _1stPerson still classify");
        Check(ClipCatalog.FolderPriority("250 Sprint")==250&&ClipCatalog.FolderPriority("-5")==-5&&ClipCatalog.FolderPriority("Sprint 250")==0,"A submod folder name gives a priority only when it starts with a number");
        var assets=new Assets();
        // The real mod samples need the mod folders; the fixture section below writes its own data and always runs.
        string realRoot=Path.Combine(SelfTest.Mods,"F4Parkour");
        if(!Directory.Exists(Path.Combine(realRoot,"meshes")))Skip("Real Open Animation Replacer mod catalog checks and the dropped clip checks that use them: "+SelfTest.Missing("F4Parkour"));else{
            assets.Mount(realRoot,false,new Progress<string>()).GetAwaiter().GetResult();
            var hkx=Directory.GetFiles(realRoot,"*.hkx",SearchOption.AllDirectories).Select(f=>Assets.Normalize(Path.GetRelativePath(realRoot,f))).Where(ClipCatalog.IsClip).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Check(hkx.Count>0&&hkx.SetEquals(assets.Clips.Select(c=>c.Path)),"F4Parkour: every animation HKX is represented in the library");
            Check(assets.Clips.All(c=>c.Framework==(c.Path.Contains("OpenAnimationReplacer\\",StringComparison.OrdinalIgnoreCase)?"OAR":ClipOverrides.Plain))&&assets.Clips.All(c=>c.SourceName=="F4Parkour"),"F4Parkour: replacer and ordinary files are identified separately and keep their mod folder");
            var vault=assets.Clips.First(c=>c.Framework=="OAR"&&c.Group.StartsWith("F4Parkour - 3P Vault Low ·"));
            Check(vault.Mod=="F4Parkour"&&vault.Priority==3005&&vault.ReplacementKey.EndsWith(@"animations\F4Parkour\Vault.hkx",StringComparison.OrdinalIgnoreCase)&&vault.Actor.Equals("character",StringComparison.OrdinalIgnoreCase)&&vault.Perspective==ClipCatalog.ThirdPersonLabel&&vault.Category=="F4Parkour",
                "A real submod's name, priority, replaced file and grouping are read from its own config and path");
            Check(vault.Config.Contains("ACTIVE CONDITION OUTLINE")&&vault.Config.IndexOf("ACTIVE CONDITION OUTLINE")<vault.Config.IndexOf("SUBMOD · CONFIGURATION"),"Real conditions appear before the complete source configuration");
            var firstPerson=assets.Clips.FirstOrDefault(c=>c.Framework=="OAR"&&c.Path.Contains(@"_1stPerson\OpenAnimationReplacer",StringComparison.OrdinalIgnoreCase));
            Check(firstPerson==null||firstPerson.Perspective==ClipCatalog.FirstPersonLabel&&firstPerson.ReplacementKey.Contains(@"_1stPerson\Animations\",StringComparison.OrdinalIgnoreCase),"A replacer folder placed straight under _1stPerson is keyed to the clip under _1stPerson\\Animations it replaces");
            var dropped=assets.Drop(Path.Combine(realRoot,vault.Path));
            Check(dropped.Framework=="OAR"&&dropped.Priority==3005,"Dragging an HKX from a replacer folder preserves its configuration context");
            assets.RebuildClips();
            Check(assets.Clips.Count(c=>c.Path.Equals(dropped.Path,StringComparison.OrdinalIgnoreCase))==1,"Dropped replacer clip survives library rebuild without duplicate entries");
            assets.Drop(dropped.Path.ToUpperInvariant());
            Check(assets.DroppedPaths.Count==1,"Repeated drops are deduplicated without regard to path casing");
            // The path index is shared by every Assets instance, so the mounted mod is cleared before a second one is used.
            var saved=assets.DroppedPaths.ToArray();assets.Reset();
            var restored=new Assets();
            restored.RestoreDroppedPaths(saved);
            Check(restored.Clips.Single().Priority==3005,"Restored dropped animation retains the adjacent submod configuration");
            string absent=Path.Combine(AppContext.BaseDirectory,"missing-dropped-test.hkx");
            restored.RestoreDroppedPaths(new[]{absent});
            restored.RebuildClips();
            Check(restored.DroppedPaths.Count==2&&restored.Diagnostics.Count(d=>d.StartsWith("Dropped animation unavailable: "))==1,"Missing dropped files retain their saved path and produce one diagnostic across refreshes");
            bool missingRejected=false;
            try{restored.Drop(absent);}catch(FileNotFoundException){missingRejected=true;}
            Check(missingRejected,"New drops reject missing files");
        }
        string fixture=Path.Combine(SelfTest.RepoRoot,@"verification\catalog-fixture");
        if(Directory.Exists(fixture))Directory.Delete(fixture,true);
        assets=new Assets();assets.Reset();assets.Roots.Add(fixture);
        void Write(string path,string body){string full=Path.Combine(fixture,path);Directory.CreateDirectory(Path.GetDirectoryName(full)!);File.WriteAllText(full,body);assets.External[path]=full;}
        const string animations=@"meshes\actors\character\animations";
        const string parent=animations+@"\OpenAnimationReplacer\Folder Name";
        const string sub=parent+@"\Subfolder";
        Write(parent+@"\config.json","""{"name":"Author mod","author":"Fixture author","description":"Parent metadata","priority":5000,"conditions":[{"condition":"IgnoredAtModLevel"}]}""");
        Write(sub+@"\config.json","""{"name":"Author submod","priority":10,"conditions":[{"condition":"AuthorCondition"}],"variants":{"mode":"sequential","weights":{"idle_1.hkx":3}}}""");
        Write(sub+@"\user.json","""{"name":"Must not replace author name","priority":99,"conditions":[{"condition":"UserCondition"}]}""");
        Write(sub+@"\Weapon\idle.hkx","");Write(sub+@"\Weapon\idle_1.hkx","");Write(sub+@"\Weapon\idle_2.hkx","");Write(sub+@"\Weapon\reload_2.hkx","");
        Write(parent+@"\stray.hkx","");
        assets.RebuildClips();
        ClipEntry Clip(string path)=>assets.Clips.Single(c=>c.Path.Equals(path,StringComparison.OrdinalIgnoreCase));
        var one=Clip(sub+@"\Weapon\idle_1.hkx");var two=Clip(sub+@"\Weapon\idle_2.hkx");var idle=Clip(sub+@"\Weapon\idle.hkx");
        Check(one.Framework=="OAR"&&one.Mod=="Author mod"&&one.Config.Contains("Fixture author")&&one.Config.Contains("Parent metadata"),"The mod folder's config supplies name, author and description");
        Check(one.Config.Replace("\r","").Contains("ACTIVE CONDITION OUTLINE (inspection only)\nALL of the following:\n  UserCondition")&&!one.Config[..one.Config.IndexOf("MOD · CONFIGURATION")].Contains("IgnoredAtModLevel"),"The condition outline uses the user's conditions when user.json sets them, and never the mod folder's");
        Check(one.Group.StartsWith("Author submod")&&one.Priority==99&&idle.Priority==99,"user.json overrides priority field by field while the author's name stays");
        Check(one.ConfigPath.EndsWith("config.json")&&one.Config.Contains("AuthorCondition")&&one.Config.Contains("UserCondition"),"Author and user data are separately readable");
        Check(one.VariantGroup=="idle.hkx"&&one.VariantDetails=="variant 1 · weight 3 · sequential"&&two.VariantDetails=="variant 2 · sequential"&&idle.VariantGroup=="","A numbered file beside its base file is a variant of it, with its weight and the submod's mode: "+one.VariantGroup+" / "+one.VariantDetails);
        Check(one.ReplacementKey.Equals(animations+@"\Weapon\idle.hkx",StringComparison.OrdinalIgnoreCase)&&idle.ReplacementKey==one.ReplacementKey,"A variant is keyed by the animation file its base replaces");
        Check(Clip(sub+@"\Weapon\reload_2.hkx").VariantGroup==""&&Clip(sub+@"\Weapon\reload_2.hkx").ReplacementKey.EndsWith(@"\Weapon\reload_2.hkx"),"A numbered file with no base file beside it replaces the file of its own name");
        Check(one.Actor=="character"&&one.Perspective==ClipCatalog.ThirdPersonLabel&&one.Category=="Weapon","A replacer clip is grouped where the clip it replaces sits");
        Check(Clip(parent+@"\stray.hkx").Framework==ClipOverrides.Plain,"An HKX directly in the mod folder, outside any submod, is not a replacement");
        Write(sub+@"\user.json","""{"priority":"invalid","disabled":true}""");
        one=assets.Describe(sub+@"\Weapon\idle_1.hkx");
        Check(one.Priority==10&&one.Disabled&&one.DisplayName.Contains("disabled"),"A user priority that is not a number leaves the author's priority, and the user's disabled flag applies");
        Write(sub+@"\user.json","{ malformed");
        one=assets.Describe(sub+@"\Weapon\idle_1.hkx");
        Check(one.Config.Contains("PARSE ERROR")&&one.Priority==10&&assets.Diagnostics.Count==1,"Malformed user JSON stays inspectable with a parse diagnostic");
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"catalog-fixture-details.txt"),one.Config);
        File.Delete(Path.Combine(fixture,sub+@"\user.json"));assets.External.Remove(sub+@"\user.json");
        // Submods without a config still load.
        Write(parent+@"\250 Numbered\mt_idle.hkx","");Write(parent+@"\Unnumbered\mt_idle.hkx","");
        // A replacer folder straight under _1stPerson, and folder names in another case.
        const string firstRoot=@"meshes\actors\Character\_1stPerson";
        Write(firstRoot+@"\OpenAnimationReplacer\Pack\Low\Rifle\attack.hkx","");Write(firstRoot+@"\Animations\Rifle\attack.hkx","");
        // Overriding folders: the same animation file in several submods, a plain file, a disabled submod and a variant.
        const string low=parent+@"\Override low",high=parent+@"\Override high",off=parent+@"\Override off",top=parent+@"\Override top";
        Write(animations+@"\ovr_attack.hkx","");Write(animations+@"\ovr_alone.hkx","");
        Write(low+@"\config.json","""{"name":"Low","priority":100}""");Write(low+@"\ovr_attack.hkx","");Write(low+@"\ovr_only_low.hkx","");
        Write(high+@"\config.json","""{"name":"High","priority":500}""");Write(high+@"\ovr_attack.hkx","");
        Write(off+@"\config.json","""{"name":"Off","priority":900,"disabled":true}""");Write(off+@"\ovr_attack.hkx","");
        Write(top+@"\config.json","""{"name":"Top","priority":700}""");Write(top+@"\ovr_attack.hkx","");Write(top+@"\ovr_attack_1.hkx","");
        assets.RebuildClips();
        var numbered=Clip(parent+@"\250 Numbered\mt_idle.hkx");var unnumbered=Clip(parent+@"\Unnumbered\mt_idle.hkx");
        Check(numbered.Framework=="OAR"&&numbered.Priority==250&&numbered.Group.Contains("(no config)")&&unnumbered.Priority==0&&numbered.Config.Contains("no config.json"),"A submod without a config still loads, with the priority its folder name starts with, or 0");
        var direct=Clip(firstRoot+@"\OpenAnimationReplacer\Pack\Low\Rifle\attack.hkx");
        Check(direct.ReplacementKey.Equals(firstRoot+@"\Animations\Rifle\attack.hkx",StringComparison.OrdinalIgnoreCase)&&direct.Perspective==ClipCatalog.FirstPersonLabel&&direct.Category=="Rifle","A replacer folder straight under _1stPerson is keyed to the clip under _1stPerson\\Animations");
        Check(assets.Clips.Select(c=>c.Actor).Distinct(StringComparer.Ordinal).Count()==1,"Actor folders spelled in different case group under one name: "+string.Join(", ",assets.Clips.Select(c=>c.Actor).Distinct(StringComparer.Ordinal)));
        var index=ClipOverrides.Index(assets.Clips);
        string Names(string path)=>string.Join(",",ClipOverrides.For(Clip(path),index).Select(o=>o.Priority));
        Check(Clip(low+@"\ovr_attack.hkx").ReplacementKey.Equals(animations+@"\ovr_attack.hkx",StringComparison.OrdinalIgnoreCase)&&Clip(top+@"\ovr_attack_1.hkx").ReplacementKey.Equals(animations+@"\ovr_attack.hkx",StringComparison.OrdinalIgnoreCase),
            "A replacer clip and a variant are keyed by the animation file they replace");
        Check(Names(animations+@"\ovr_attack.hkx")=="700,500,100","A plain file is overridden by every enabled submod holding it, highest priority first, a submod with variants counted once");
        Check(Names(low+@"\ovr_attack.hkx")=="700,500"&&Names(high+@"\ovr_attack.hkx")=="700","Only folders with a higher priority override a submod's clip");
        Check(Names(top+@"\ovr_attack_1.hkx")==""&&Names(off+@"\ovr_attack.hkx")=="","The highest enabled priority is not overridden: a disabled submod does not count, nor do its own variants");
        Check(Names(low+@"\ovr_only_low.hkx")==""&&Names(animations+@"\ovr_alone.hkx")==""&&Names(firstRoot+@"\Animations\Rifle\attack.hkx")=="0","A file no other folder holds has no overrides, and a first person clip is overridden only by first person submods");
        string described=ClipOverrides.Describe(Clip(animations+@"\ovr_attack.hkx"),ClipOverrides.For(Clip(animations+@"\ovr_attack.hkx"),index),2);
        Check(described.StartsWith("Overridden by 3 higher-priority folders holding ovr_attack.hkx")&&described.Contains("Top")&&described.Contains("High")&&!described.Contains("Low ·")&&described.Contains("and 1 more"),"The hover text names each overriding submod and folder, and says how many are left out");
        // Open Animation Replacer: the parser, the condition evaluator and the resolver, on fixtures of their own.
        OarTests.Run(Check);
    }
}
