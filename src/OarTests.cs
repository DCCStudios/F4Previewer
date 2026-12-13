using System.Text;
using System.Text.Json;

namespace FO4Preview;

// Open Animation Replacer checks that need no game data: the test writes its own replacer folders and records.
// --oar-test runs them alone (oar-tests.txt); the catalog suite of --ci-test runs them too.
public static class OarTests
{
    public static void Run()
    {
        List<string> log=[];string file=Path.Combine(AppContext.BaseDirectory,"oar-tests.txt");
        Run((ok,message)=>{log.Add((ok?"PASS ":"FAIL ")+message);File.WriteAllLines(file,log);if(!ok)throw new InvalidDataException(message);});
    }
    public static void Run(Action<bool,string> Check)
    {
        // ---- Path and number rules copied from the plugin ----
        Check(OarPaths.Suffix(@"Meshes\Actors\Character\_1stPerson\Animations\SCAR\WPNReload.hkx")==@"scar\wpnreload"&&OarPaths.Suffix("meshes/actors/character/animations/MT_Idle.hkx")=="mt_idle"
            &&OarPaths.Suffix(@"actors\character\1stattack.hkx")==@"character\1stattack"&&OarPaths.Suffix("vault.hkx")=="vault","The match key is the lower case path after Animations\\ without the extension; a path with no Animations folder gives its last two parts");
        Check(OarPaths.FolderPriority("250 Sprint")==250&&OarPaths.FolderPriority("  -5x")==-5&&OarPaths.FolderPriority("Sprint 250")==0&&OarPaths.FolderPriority("99999999999")==0,"A submod folder name gives the priority std::stoi reads from its start, 0 when there is none or it does not fit an int");
        Check(OarPaths.Stoul("0x4822",16)==0x4822&&OarPaths.Stoul("4822",16)==0x4822&&OarPaths.Stoul(" 14 ",16)==0x14&&OarPaths.Stoul("0x0004A0A3",0)==0x4A0A3&&OarPaths.Stoul("12",0)==12,"A string formID is read as hex, with or without 0x");
        bool threw=false;try{OarPaths.Stoul("zz",16);}catch(OarTypeError){threw=true;}
        Check(threw,"A formID string with no number throws, as std::stoul does");
        Check(OarPaths.RootSignature(@"meshes\actors\character\_1stperson\animations\OpenAnimationReplacer\a\b\x.hkx")==@"character\_1stperson"&&OarPaths.RootSignature(@"meshes\actors\powerarmor\animations\x.hkx")=="powerarmor"&&OarPaths.RootSignature(@"meshes\actors\character\_1stperson\OpenAnimationReplacer\a\b\x.hkx")=="","The skeleton root of a path is what sits between actors\\ and \\animations\\");
        // ---- JSON as nlohmann reads it ----
        Check(OarJson.Parse(Encoding.UTF8.GetBytes("﻿{ /* note */ \"a\":1 // tail\n}"),out _)!=null&&OarJson.Parse(Encoding.UTF8.GetBytes("{\"a\":1,}"),out _)==null&&OarJson.Parse([],out _)==null,"Config JSON may hold comments and a byte order mark; a trailing comma or an empty file makes it unreadable");
        using(var doc=JsonDocument.Parse("""{"s":"x","b":true,"n":3.9,"i":7}""")){
            var root=doc.RootElement;
            Check(OarJson.Int(root.GetProperty("n"),"n")==3&&OarJson.Int(root.GetProperty("b"),"b")==1&&OarJson.Float(root.GetProperty("i"),"i")==7,"A number field takes any number, truncated toward zero, and a boolean");
            int thrown=0;
            try{OarJson.Bool(root.GetProperty("i"),"i");}catch(OarTypeError){thrown++;}
            try{OarJson.Str(root.GetProperty("i"),"i");}catch(OarTypeError){thrown++;}
            try{OarJson.Int(root.GetProperty("s"),"s");}catch(OarTypeError){thrown++;}
            Check(thrown==3,"A boolean field given a number, a string field given a number and a number field given a string all throw");
        }
        Check(OarRegistry.BuiltIn.Length==104&&OarRegistry.BuiltIn.Select(s=>s.Name).Distinct().Count()==104&&OarRegistry.Plugin.Length==9,"The registry holds the 104 conditions the plugin registers and the 9 F4Parkour registers");

        // ---- A replacer tree written to disk ----
        string fixture=Path.Combine(SelfTest.RepoRoot,@"verification\oar-fixture");
        if(Directory.Exists(fixture))Directory.Delete(fixture,true);
        void Write(string path,string body=""){string full=Path.Combine(fixture,path);Directory.CreateDirectory(Path.GetDirectoryName(full)!);File.WriteAllText(full,body);}
        const string third=@"meshes\actors\character\animations",first=@"meshes\actors\character\_1stPerson\animations";
        const string pack=third+@"\OpenAnimationReplacer\Pack";
        // Plain clips the replacements stand in for.
        Write(third+@"\Rifle\WPNReload.hkx");Write(first+@"\Rifle\WPNReload.hkx");Write(third+@"\Pistol\WPNMelee.hkx");Write(third+@"\Rifle\WPNMelee.hkx");Write(third+@"\F4Parkour\Vault.hkx");Write(third+@"\MT_Idle.hkx");
        Write(pack+@"\config.json","""{"name":"Fixture pack","author":"Tester","description":"For tests","priority":9000,"conditions":[]}""");
        Write(pack+@"\loose.hkx");
        Write(pack+@"\All fields\config.json","""
            { // every field the parser reads
              "name":"Everything","description":"d","priority":1200,"disabled":false,"interruptible":true,"replaceOnLoop":false,"replaceOnEcho":false,
              "keepRandomResultsOnLoop":true,"shareRandomResults":true,"replaceAnnotations":false,"preserveExtractedMotion":true,"suppressAnnotations":["WeaponFire","SoundPlay.X"],
              "customBlendTimeOnInterrupt":0.25,"customBlendOutTime":0.5,"blendCurve":"smoothstep","customBlendTimeOnLoop":0.1,"deactivationDelay":0.75,"playOnceFullBody":true,"endClipIfShorter":true,
              "disableIdleStop":true,"suppressIdleStopSounds":false,"leafMatching":false,"eventsOnStart":["A"],"eventsOnEnd":["B","C"],"requiredProjectName":"P","mystery":1,
              "variants":{"enabled":true,"mode":"sequential","rerollPolicy":"whileActive","weights":{"WPNReload_1.hkx":2.5,"wpnreload_2.hkx":4,"Nope.hkx":1}},
              "conditions":[
                {"condition":"IsForm","Form":{"pluginName":"Fallout4.esm","formID":"0x14"}},
                {"condition":"CurrentMagazineAmmo","comparison":1,"numericValue":{"type":"Static","value":0.0},"negated":true},
                {"condition":"OR","conditions":[{"condition":"IsEquippedHasKeyword","editorID":"TestKeyword"},{"condition":"IsWeaponType","weaponType":"WeaponTypeRifle","formID":"0x0004A0A1","disabled":true}]},
                {"condition":"Mystery_Condition","anything":5},
                {"condition":"IsADS","graceMs":"soon"},
                {"condition":"HasGraphVariable","variableName":"iSyncSprintState","type":"Int","comparison":3,"value":2},
                {"condition":"MathStatement","expression":"a * 2 >= b and not c","variables":[{"name":"a","numericValue":{"type":"Static","value":3}},{"name":"b","numericValue":{"value":6}},{"name":"c","numericValue":{"type":"ActorValue","actorValue":"Health"}}]}
              ],
              "trackFilter":{"enabled":true,"mode":"override","weight":0.8,"blendInTime":0.1,"blendOutTime":0.2,"blendOutAtEnd":true,"sampleFrame":12,"bones":["LArm_Collarbone","Camera"],"excludeBones":["WeaponBolt"],"freezeBones":["Weapon"],"modelSpaceAnchor":true,"excludeChildren":false,"loopSourcePrefixes":["wpnidle",5]}
            }
            """);
        Write(pack+@"\All fields\Rifle\WPNReload.hkx");Write(pack+@"\All fields\Rifle\WPNReload_1.hkx");Write(pack+@"\All fields\Rifle\WPNReload_2.hkx");Write(pack+@"\All fields\Rifle\WPNReload_10.hkx");Write(pack+@"\All fields\Rifle\Orphan_3.hkx");
        Write(pack+@"\300 No config\Rifle\WPNReload.hkx");
        Write(pack+@"\User typed wrong\config.json","""{"name":"User wrong","priority":700}""");Write(pack+@"\User typed wrong\user.json","""{"disabled":1}""");Write(pack+@"\User typed wrong\Rifle\WPNReload.hkx");
        Write(pack+@"\User override\config.json","""{"name":"User override","priority":10,"disabled":true,"conditions":[{"condition":"IsSneaking"}]}""");
        Write(pack+@"\User override\user.json","""{"name":"ignored","priority":650,"disabled":false,"conditions":[{"condition":"IsSprinting"}],"trackFilter":{"enabled":true}}""");Write(pack+@"\User override\Rifle\WPNReload.hkx");
        Write(pack+@"\Broken json\config.json","""{"name":"Broken","priority":5000,"conditions":[{"condition":"IsSneaking"}],}""");Write(pack+@"\Broken json\Rifle\WPNReload.hkx");
        Write(pack+@"\Bad condition name\config.json","""{"conditions":[{"condition":7}]}""");Write(pack+@"\Bad condition name\MT_Idle.hkx");
        Write(pack+@"\Nested bad name\config.json","""{"priority":40,"conditions":[{"condition":"OR","conditions":[{"condition":7}]},{"condition":"IsSneaking"},{"negated":true},{"condition":"IsRace","form":{"pluginName":"Fallout4.esm","formID":"0x13746"}}]}""");Write(pack+@"\Nested bad name\MT_Idle.hkx");
        Write(pack+@"\Conditions not array\config.json","""{"priority":30,"conditions":{"condition":"IsSneaking"}}""");Write(pack+@"\Conditions not array\MT_Idle.hkx");
        Write(pack+@"\Bones typed wrong\config.json","""{"trackFilter":{"enabled":true,"bones":["A",2]}}""");Write(pack+@"\Bones typed wrong\MT_Idle.hkx");
        // The two structure mistakes: files one level too shallow, and behaviour in the mod folder's config.
        const string shallow=third+@"\OpenAnimationReplacer\Shallow";
        Write(shallow+@"\config.json","""{"name":"Shallow pack","priority":2000,"conditions":[{"condition":"IsSneaking"}],"trackFilter":{"enabled":true}}""");Write(shallow+@"\F4Parkour\Vault.hkx");
        // Another mod with a bad name type, a first person pack, a folder outside meshes\actors and a misspelled folder.
        Write(third+@"\OpenAnimationReplacer\Bad mod\config.json","""{"name":5}""");Write(third+@"\OpenAnimationReplacer\Bad mod\Sub\MT_Idle.hkx");
        const string firstPack=first+@"\OpenAnimationReplacer\First pack";
        Write(firstPack+@"\Reload 1p\config.json","""{"priority":900,"conditions":[{"condition":"IsFirstPerson"}]}""");Write(firstPack+@"\Reload 1p\Rifle\WPNReload.hkx");
        Write(@"meshes\weapons\OpenAnimationReplacer\Stray\Sub\MT_Idle.hkx");
        Write(@"meshes\actors\dog\animations\openanimationreplacer\Lower\Sub\Dog_Idle.hkx");
        // Leaf matching: one melee file claims every weapon's melee clip.
        const string leafPack=third+@"\OpenAnimationReplacer\Leaf pack";
        Write(leafPack+@"\Melee anywhere\config.json","""{"priority":50,"leafMatching":true,"conditions":[{"condition":"IsSneaking"}]}""");Write(leafPack+@"\Melee anywhere\Rifle\WPNMelee.hkx");
        Write(leafPack+@"\Pistol melee\config.json","""{"priority":800}""");Write(leafPack+@"\Pistol melee\Pistol\WPNMelee.hkx");
        Write(leafPack+@"\Tie A\config.json","""{"priority":77,"conditions":[{"condition":"IsInCombat"}]}""");Write(leafPack+@"\Tie A\MT_Idle.hkx");
        Write(leafPack+@"\Tie B\config.json","""{"priority":77,"conditions":[{"condition":"IsInCombat"}]}""");Write(leafPack+@"\Tie B\MT_Idle.hkx");
        Write(leafPack+@"\Unknown gate\config.json","""{"priority":90,"conditions":[{"condition":"DetectedBy","conditions":[]}]}""");Write(leafPack+@"\Unknown gate\MT_Idle.hkx");

        var library=OarLibrary.Load(OarFiles.FromFolder(fixture,whole:true));
        OarMod Mod(string name)=>library.Mods.Single(m=>m.Folder==name);
        OarSubMod Sub(string folder)=>library.SubMods.Single(s=>s.Folder==folder);
        bool Has(IEnumerable<OarProblem> problems,string code,OarSeverity severity)=>problems.Any(p=>p.Code==code&&p.Severity==severity);
        // ---- Mods ----
        var fixturePack=Mod("Pack");
        Check(fixturePack.Name=="Fixture pack"&&fixturePack.Author=="Tester"&&fixturePack.Description=="For tests","A mod folder's config.json gives name, author and description");
        Check(Has(fixturePack.Problems,"mod-level-behaviour",OarSeverity.Warning)&&fixturePack.Problems.First(p=>p.Code=="mod-level-behaviour").Text.Contains("priority, conditions"),"Behaviour settings in a mod folder's config.json are flagged: the game drops them silently");
        Check(Has(fixturePack.Problems,"stray-hkx",OarSeverity.Warning),"An .hkx directly in a mod folder is flagged: it is never loaded");
        Check(Mod("Bad mod").Rejected&&library.SubMods.Single(s=>s.Mod.Folder=="Bad mod").Rejected,"A mod config with a wrongly typed name costs the whole mod");
        Check(Mod("Stray").Rejected&&Mod("Stray").Problems[0].Code=="outside-actors","A replacer folder outside meshes\\actors is not loaded while any mod under meshes\\actors exists");
        Check(Has(Mod("Lower").Problems,"folder-case",OarSeverity.Warning),"A replacer folder not spelled OpenAnimationReplacer is flagged");
        // ---- Submod fields and defaults ----
        var all=Sub("All fields");
        Check(all.Name=="Everything"&&all.Priority==1200&&all.PrioritySource=="config.json"&&all.Interruptible&&!all.ReplaceOnLoop&&!all.ReplaceOnEcho&&all.KeepRandomResultsOnLoop&&all.ShareRandomResults&&!all.ReplaceAnnotations&&all.PreserveExtractedMotion
            &&all.CustomBlendTimeOnInterrupt==.25f&&all.CustomBlendOutTime==.5f&&all.BlendCurve==OarBlendCurve.HermiteCubic&&all.DeactivationDelay==.75f&&all.PlayOnceFullBody&&all.EndClipIfShorter&&all.DisableIdleStop&&!all.SuppressIdleStopSounds
            &&all.EventsOnStart.SequenceEqual(["A"])&&all.EventsOnEnd.SequenceEqual(["B","C"])&&all.SuppressedAnnotations.SequenceEqual(["WeaponFire","SoundPlay.X"])&&all.IsAnnotationSuppressed("weaponfire")&&!all.IsAnnotationSuppressed("WeaponFire2"),
            "Every submod setting is read, and suppressAnnotations matches whole names without regard to case");
        var none=Sub("300 No config");
        Check(!none.HasConfig&&none.Priority==300&&none.PrioritySource=="folder name"&&none.Conditions==null&&!none.Disabled&&!none.Interruptible&&none.ReplaceOnLoop&&none.ReplaceOnEcho&&none.ReplaceAnnotations&&none.VariantsEnabled&&!none.VariantSequential&&none.CustomBlendTimeOnInterrupt==-1
            &&none.BlendCurve==OarBlendCurve.Quadratic&&none.SuppressIdleStopSounds&&!none.TrackFilter.Enabled&&!none.TrackFilter.Override&&Has(none.Problems,"no-config",OarSeverity.Info),"A submod without config.json loads with the plugin's defaults and the priority its folder name starts with");
        Check(Has(all.Problems,"unread-keys",OarSeverity.Info)&&all.Problems.Any(p=>p.Text.Contains("mystery"))&&Has(all.Problems,"no-effect",OarSeverity.Info),"Keys the parser does not read, and settings nothing acts on, are listed");
        // ---- Conditions ----
        var set=all.Conditions!;
        Check(set.Count==7&&set[0].Name=="IsForm"&&set[0].Form is {Present:true,Plugin:"Fallout4.esm",LocalId:0x14}&&set[1].Negated&&set[1].Comparison==1&&set[1].Numeric is {Type:"Static",Value:0},"Form references and comparisons are read into typed fields");
        Check(set[2].Children.Count==2&&set[2].Children[0] is {HasEditorId:true,EditorId:"TestKeyword"}&&set[2].Children[1] is {Disabled:true,Int:>=0}&&OarRegistry.WeaponTypes[set[2].Children[1].Int].EditorId=="WeaponTypeRifle","Groups keep their children; a keyword is read by EditorID and a weapon type by name");
        Check(set[3] is {Unregistered:true,Name:"Mystery_Condition"}&&set[3].Raw.Contains("\"anything\":5")&&Has(all.Problems,"condition-unknown",OarSeverity.Warning),"A condition name the plugin does not register is kept with its JSON and reported");
        Check(set[4].Dropped!=null&&set[4].Dropped!.Contains("graceMs")&&Has(all.Problems,"condition-dropped",OarSeverity.Warning),"A condition whose parameter has the wrong type is marked as left out by the game");
        Check(set[5] is {Text:"iSyncSprintState",VarType:"Int",Int:2,Comparison:3}&&set[6].Variables.Count==3&&set[6].Variables[1].Value is {Type:"Static",Value:6}&&set[6].Variables[2].Value.Type=="ActorValue","HasGraphVariable and MathStatement keep every parameter");
        Check(Sub("Bad condition name").Rejected&&Sub("Bad condition name").Replacements.Count==0,"A top level condition whose name is not a string costs the whole submod");
        var nested=Sub("Nested bad name");
        Check(!nested.Rejected&&nested.Conditions!.Count==4&&nested.Conditions[0].Dropped!=null&&nested.Conditions[1].Dropped==null&&nested.Conditions[2].Dropped!=null,"A bad name inside a group costs only that group; an entry with no condition key is left out too");
        Check(Has(nested.Problems,"condition-no-form",OarSeverity.Warning),"A form condition with no \"Form\" object (capital F) is flagged as always false");
        Check(Sub("Conditions not array").Conditions==null&&Has(Sub("Conditions not array").Problems,"conditions-not-array",OarSeverity.Warning),"A conditions value that is not an array is skipped and flagged");
        Check(Sub("Bones typed wrong").Rejected,"A track filter bone that is not a string costs the submod");
        // ---- user.json ----
        var over=Sub("User override");
        Check(over.Name=="User override"&&over.Priority==650&&over.PrioritySource=="user.json"&&!over.Disabled&&over.ConditionsFrom=="user.json"&&over.Conditions!.Single().Name=="IsSprinting"&&!over.TrackFilter.Enabled,"user.json overrides the fields it may set, replaces the condition set, and cannot rename or set a track filter");
        var wrong=Sub("User typed wrong");
        Check(wrong.Rejected&&wrong.Problems.Any(p=>p.Severity==OarSeverity.Rejected&&p.Text.Contains("user.json: disabled")),"A wrongly typed value in user.json costs the whole submod: "+string.Join(" ",wrong.Problems.Select(p=>p.Text)));
        var broken=Sub("Broken json");
        Check(!broken.Rejected&&broken.Name=="Broken json"&&broken.Priority==0&&broken.Conditions==null&&Has(broken.Problems,"config-invalid",OarSeverity.Warning),"A config.json that is not valid JSON is ignored whole: defaults, folder priority, no conditions");
        // ---- Variants ----
        var reload=all.Replacements.Single(r=>r.Suffix==@"rifle\wpnreload");
        Check(reload.Variants.Select(v=>v.FileName).SequenceEqual(["WPNReload.hkx","WPNReload_1.hkx","WPNReload_2.hkx","WPNReload_10.hkx"])&&reload.Variants.Select(v=>v.CacheSuffix).SequenceEqual([@"rifle\wpnreload",@"rifle\wpnreload__v1",@"rifle\wpnreload__v2",@"rifle\wpnreload__v10"]),"Numbered files beside a base file are its variants in number order, each with its own cache key");
        Check(reload.Variants[1].Weight==2.5f&&reload.Variants[2].Weight==1&&Has(all.Problems,"weight-unused",OarSeverity.Warning)&&all.Problems.First(p=>p.Code=="weight-unused").Text.Contains("wpnreload_2.hkx"),"Variant weights match the file name with exact case; a weight that names no file is flagged");
        Check(all.Replacements.Any(r=>r.Suffix==@"rifle\orphan_3"&&!r.HasVariants)&&all.VariantSequential&&all.RerollWhileActive&&Has(all.Problems,"sequential",OarSeverity.Info),"A numbered file with no base file is a replacement of its own; sequential mode is explained");
        // ---- Track filter ----
        var tf=all.TrackFilter;
        Check(tf is {Enabled:true,Override:true,BlendOutAtEnd:true,ModelSpaceAnchor:true,IncludeChildren:true,ExcludeChildren:false,SampleFrame:12}&&tf.Weight==.8f&&tf.Bones.SequenceEqual(["LArm_Collarbone","Camera"])&&tf.ExcludeBones.SequenceEqual(["WeaponBolt"])&&tf.FreezeBones.SequenceEqual(["Weapon"])&&tf.LoopSourcePrefixes.SequenceEqual(["wpnidle"]),"The track filter's settings and bone lists are read");
        // ---- The silent structure mistakes ----
        var vault=library.SubMods.Single(s=>s.Mod.Folder=="Shallow");
        Check(vault.Folder=="F4Parkour"&&vault.Replacements.Single().Suffix=="vault"&&Has(vault.Problems,"too-shallow",OarSeverity.Warning)&&Has(Mod("Shallow").Problems,"mod-level-behaviour",OarSeverity.Warning)&&vault.Conditions==null,
            "One level too shallow: the mirrored folder is read as the submod, the file registers under the wrong key, and the mod folder's settings are dropped");
        // ---- Lookup tables ----
        Check(library.BySuffix[@"rifle\wpnreload"].Select(r=>r.SubMod.Name).SequenceEqual(["Everything","Reload 1p","User override","300 No config","Broken json"]),"Candidates for one path stand highest priority first, first and third person packs together: "+string.Join(", ",library.BySuffix[@"rifle\wpnreload"].Select(r=>r.SubMod.Name)));
        Check(library.LeafOverride["wpnmelee"].SequenceEqual([@"rifle\wpnmelee"])&&library.LeafToSuffixes["wpnmelee"].SequenceEqual([@"rifle\wpnmelee",@"pistol\wpnmelee"]),"A Leaf Matching submod's path is listed first for its file name");

        // ---- Evaluation ----
        static Field Text(string tag,string text)=>new(tag,Encoding.UTF8.GetBytes(text+"\0"));
        static Field Ids(string tag,params uint[] ids)=>new(tag,ids.SelectMany(BitConverter.GetBytes).ToArray());
        var records=new Records();
        void Add(GameRecord r){r.Key=r.Reference(r.Id);records.All[r.Key]=r;}
        var keyword=new GameRecord{Kind="KYWD",Plugin="Test.esp",Id=0x801,Fields=[Text("EDID","TestKeyword")]};Add(keyword);
        var rifleType=new GameRecord{Kind="KYWD",Plugin="Fallout4.esm",Id=0x4A0A1,Fields=[Text("EDID","WeaponTypeRifle")]};Add(rifleType);
        var gun=new GameRecord{Kind="WEAP",Plugin="Test.esp",Id=0x01000800,Masters=["Fallout4.esm"],Fields=[Text("EDID","TestGun"),Ids("KWDA",0x0004A0A1)]};Add(gun);
        var human=new GameRecord{Kind="RACE",Plugin="Fallout4.esm",Id=0x13746,Fields=[Text("EDID","HumanRace")]};Add(human);
        var player=new GameRecord{Kind="NPC_",Plugin="Fallout4.esm",Id=0x7,Fields=[Text("EDID","Player"),Ids("ACBS",0x20),new("SNAM",[..BitConverter.GetBytes(0x1C21Cu),0]),Ids("PRKR",0x4A0B5)]};Add(player);
        var state=new OarActorState();
        var facts=new OarSceneFacts{IsPlayer=true,Race=human,Weapon=gun,WeaponKeywords=new(Fo4Subgraphs.Keywords(gun),StringComparer.OrdinalIgnoreCase),ClipPath=third+@"\Rifle\WPNReload.hkx",ClipDuration=2,ClipTime=.5};
        OarContext Context()=>new(state,facts,records,library){Plugins=new(StringComparer.OrdinalIgnoreCase){"Fallout4.esm","Test.esp"}};
        OarTri Eval(string json){using var doc=JsonDocument.Parse(json);return OarEvaluator.Evaluate(OarRegistry.Parse(doc.RootElement),Context(),"t").Result;}
        const OarTri T=OarTri.True,F=OarTri.False,U=OarTri.Unknown;
        Check(Eval("""{"condition":"IsForm","Form":{"pluginName":"Fallout4.esm","formID":"0x14"}}""")==T&&Eval("""{"condition":"IsForm","Form":{"pluginName":"Fallout4.esm","formID":20}}""")==T&&Eval("""{"condition":"IsForm","Form":{"pluginName":"Missing.esp","formID":"0x14"}}""")==F&&Eval("""{"condition":"IsForm"}""")==F,
            "IsForm: the player is Fallout4.esm 0x14; a form from a plugin that is not loaded, or no form, is false");
        facts.IsPlayer=false;
        Check(Eval("""{"condition":"IsForm","Form":{"pluginName":"Fallout4.esm","formID":"0x14"}}""")==F&&Eval("""{"condition":"IsForm","Form":{"pluginName":"Test.esp","formID":"0x900"}}""")==U&&Eval("""{"condition":"PLAYER","conditions":[{"condition":"IsSneaking"}]}""")==U&&Eval("""{"condition":"IsInLocation","Form":{"pluginName":"Fallout4.esm","formID":"0x1"}}""")==F,
            "For an NPC: not the player reference, unknown against another reference until one is set, PLAYER is unknown, the location conditions are false");
        state.ReferenceForm="Test.esp|0x900";
        Check(Eval("""{"condition":"IsForm","Form":{"pluginName":"Test.esp","formID":"0x900"}}""")==T,"The NPC reference form set by hand answers IsForm");
        facts.IsPlayer=true;state.ReferenceForm="";
        Check(Eval("""{"condition":"IsActorBase","Form":{"pluginName":"Fallout4.esm","formID":"0x7"}}""")==T&&Eval("""{"condition":"IsRace","Form":{"pluginName":"Fallout4.esm","formID":"0x13746"}}""")==T&&Eval("""{"condition":"IsUnique"}""")==T&&Eval("""{"condition":"IsGhost"}""")==F
            &&Eval("""{"condition":"IsInFaction","Form":{"pluginName":"Fallout4.esm","formID":"0x1C21C"}}""")==T&&Eval("""{"condition":"HasPerk","Form":{"pluginName":"Fallout4.esm","formID":"0x4A0B5"}}""")==T&&Eval("""{"condition":"FactionRank","Form":{"pluginName":"Fallout4.esm","formID":"0x1C21C"},"numericValue":{"value":1}}""")==F,
            "The actor's race, base record, flags, factions and perks come from the records; FactionRank compares rank 0 for a member");
        Check(Eval("""{"condition":"IsEquipped","Form":{"pluginName":"Test.esp","formID":"0x800"}}""")==T&&Eval("""{"condition":"IsEquippedHasKeyword","editorID":"WeaponTypeRifle"}""")==T&&Eval("""{"condition":"IsEquippedHasKeyword","editorID":"TestKeyword"}""")==F
            &&Eval("""{"condition":"IsEquippedType","Form":{"pluginName":"Fallout4.esm","formID":"0x4A0A1"}}""")==T&&Eval("""{"condition":"IsWeaponType","weaponType":"WeaponTypeRifle"}""")==T&&Eval("""{"condition":"IsWeaponType","formID":"0x0004A0A0"}""")==F&&Eval("""{"condition":"IsWeaponType"}""")==F
            &&Eval("""{"condition":"IsWornHasKeyword","editorID":"WeaponTypeRifle"}""")==T&&Eval("""{"condition":"IsWorn","Form":{"pluginName":"Test.esp","formID":"0x800"}}""")==T,
            "The equipped weapon answers IsEquipped, IsEquippedHasKeyword, IsEquippedType, IsWeaponType, IsWorn and IsWornHasKeyword");
        facts.WeaponKeywords.Add(keyword.Key);
        Check(Eval("""{"condition":"IsEquippedHasKeyword","editorID":"TestKeyword"}""")==T,"A keyword an object mod adds to the weapon counts");
        state.MagazineAmmo=0;
        Check(Eval("""{"condition":"CurrentMagazineAmmo","comparison":0,"numericValue":{"type":"Static","value":0}}""")==T&&Eval("""{"condition":"CurrentMagazineAmmo","comparison":1,"numericValue":{"type":"Static","value":0}}""")==F&&Eval("""{"condition":"CurrentMagazineAmmo","comparison":2,"numericValue":{"type":"GlobalVariable","Form":{"pluginName":"Test.esp","formID":"0x5"}}}""")==U
            &&Eval("""{"condition":"CurrentMagazineAmmo","comparison":0,"numericValue":{"type":"ActorValue","actorValue":"Health"}}""")==T&&Eval("""{"condition":"CurrentMagazineAmmo","comparison":9,"numericValue":{"value":0}}""")==F,
            "Comparisons follow the six operators; a global with no value is unknown, the ActorValue numeric kind reads 0 as in the plugin, an operator outside 0 to 5 is false");
        state.MagazineAmmo=10;state.Sneaking=true;
        Check(Eval("""{"condition":"IsSneaking"}""")==T&&Eval("""{"condition":"IsSneaking","negated":true}""")==F&&Eval("""{"condition":"IsSprinting","disabled":true}""")==T&&Eval("""{"condition":"IsSprinting","disabled":true,"negated":true}""")==T,"Negated inverts; a disabled condition passes, negated or not");
        Check(Eval("""{"condition":"OR","conditions":[]}""")==T&&Eval("""{"condition":"AND","conditions":[]}""")==T&&Eval("""{"condition":"XOR","conditions":[]}""")==F&&Eval("""{"condition":"OR","conditions":[{"condition":"IsSprinting"},{"condition":"IsSneaking"}]}""")==T
            &&Eval("""{"condition":"XOR","conditions":[{"condition":"IsSneaking"},{"condition":"IsWeaponDrawn"}]}""")==F&&Eval("""{"condition":"AND","conditions":[{"condition":"IsSneaking"},{"condition":"IsSprinting"}]}""")==F,"OR passes when empty or when any child passes, AND when all do, XOR when exactly one does");
        Check(Eval("""{"condition":"AND","conditions":[{"condition":"Detects"},{"condition":"IsSprinting"}]}""")==F&&Eval("""{"condition":"AND","conditions":[{"condition":"Detects"},{"condition":"IsSneaking"}]}""")==U&&Eval("""{"condition":"OR","conditions":[{"condition":"Detects"},{"condition":"IsSneaking"}]}""")==T
            &&Eval("""{"condition":"OR","conditions":[{"condition":"Detects"},{"condition":"IsSprinting"}]}""")==U&&Eval("""{"condition":"Detects","negated":true}""")==U&&Eval("""{"condition":"XOR","conditions":[{"condition":"Detects"},{"condition":"IsSneaking"}]}""")==U
            &&Eval("""{"condition":"DetectionDistance"}""")==F&&Eval("""{"condition":"DetectedBy","conditions":[{"condition":"DetectionDistance"}]}""")==U&&Eval("""{"condition":"Nobody_Registers_This"}""")==U,
            "Unknown spreads only where it can change the result: false beats it in AND, true beats it in OR, negation keeps it");
        Check(Eval("""{"condition":"LightLevel"}""")==F&&Eval("""{"condition":"CurrentWeather","Form":{"pluginName":"Fallout4.esm","formID":"0x1"},"negated":true}""")==T&&Eval("""{"condition":"CurrentFurniture","Form":{"pluginName":"Fallout4.esm","formID":"0x1"}}""")==F,"The plugin's stubs answer false, and CurrentFurniture with a form is false");
        state.GunState=OarGunState.FireSighted;
        Check(Eval("""{"condition":"IsADS"}""")==T&&Eval("""{"condition":"IsFiring"}""")==T&&Eval("""{"condition":"IsAttacking"}""")==T&&Eval("""{"condition":"IsReloading"}""")==F,"Gun state FireSighted is aiming, firing and attacking, not reloading");
        state.GunState=OarGunState.Reloading;state.Medium=OarMedium.Swimming;
        Check(Eval("""{"condition":"IsReloading"}""")==T&&Eval("""{"condition":"IsADS","graceMs":500}""")==F&&Eval("""{"condition":"IsInAir"}""")==T&&Eval("""{"condition":"IsSwimming"}""")==T,"Reloading is gun state 4; swimming also counts as in the air, as in the plugin");
        state.GunState=OarGunState.Drawn;state.Medium=OarMedium.OnGround;state.Direction=OarDirection.Left;state.GraphVariables="iSyncSprintState=2, bCustom=true";
        Check(Eval("""{"condition":"IsMovementDirection","direction":3}""")==T&&Eval("""{"condition":"IsMovementDirection","direction":0}""")==F&&Eval("""{"condition":"HasGraphVariable","variableName":"iSyncSprintState","type":"Int","comparison":3,"value":2}""")==T
            &&Eval("""{"condition":"HasGraphVariable","variableName":"bCustom","type":"Bool","value":true}""")==T&&Eval("""{"condition":"HasGraphVariable","variableName":"fNotListed","value":1}""")==U&&Eval("""{"condition":"HasGraphVariable","variableName":"LoadedAmmoCount","type":"Int","comparison":0,"value":10}""")==T
            &&Eval("""{"condition":"IsFemale"}""")==F&&Eval("""{"condition":"CompareActorValue","actorValue":"Health","comparison":3,"numericValue":{"value":100}}""")==T&&Eval("""{"condition":"CompareActorValue","actorValue":"Mystery","numericValue":{"value":1}}""")==U,
            "Graph variables and actor values come from the lists set by hand; a name that is not listed is unknown");
        Check(Eval("""{"condition":"MathStatement","expression":"a * 2 >= b and not c","variables":[{"name":"a","numericValue":{"value":3}},{"name":"b","numericValue":{"value":6}}]}""")==T&&Eval("""{"condition":"MathStatement","expression":"(1 + 2) * 3 == 9 or 1 / 0"}""")==T
            &&Eval("""{"condition":"MathStatement","expression":"-2 + 2"}""")==F&&Eval("""{"condition":"MathStatement","expression":""}""")==F&&Math.Abs(OarMath.Evaluate("10 / 4 - .5",[])-2)<1e-9,"MathStatement evaluates arithmetic, comparisons and and, or, not; an unknown name and a division by zero give 0");
        Check(Eval("""{"condition":"AnimTimeElapsed","comparison":3,"numericValue":{"value":0.5}}""")==T&&Eval("""{"condition":"AnimTimeRemaining","comparison":2,"numericValue":{"value":1.6}}""")==F&&Eval("""{"condition":"AnimProgress","comparison":4,"numericValue":{"value":0.3}}""")==T,"The animation time conditions read the playback time and the clip's length");
        Check(Eval("""{"condition":"IsReplacerEnabled","modName":"Fixture pack","subModName":"Everything"}""")==T&&Eval("""{"condition":"IsReplacerEnabled","modName":"Fixture pack","subModName":"everything"}""")==F&&Eval("""{"condition":"IsReplacerEnabled","modName":"Fixture pack"}""")==T&&Eval("""{"condition":"IsReplacerEnabled","subModName":"User wrong"}""")==F,
            "IsReplacerEnabled reads the parsed mods by exact name; a submod the game rejected is not there");
        state.ParkourMove=OarParkourMove.VaultLow;
        Check(Eval("""{"condition":"Parkour_IsVault"}""")==T&&Eval("""{"condition":"Parkour_IsVaultLow"}""")==T&&Eval("""{"condition":"Parkour_IsMantle"}""")==F&&Eval("""{"condition":"Parkour_IsAnyMove"}""")==T&&Eval("""{"condition":"HasKeyword","editorID":"AnimsParkourVaultKeyword"}""")==T
            &&Eval("""{"condition":"HasKeyword","editorID":"AnimsParkourMantleLowKeyword"}""")==F&&Eval("""{"condition":"HasGraphVariable","variableName":"F4Parkour_Type","type":"Int","value":0}""")==T,"The F4Parkour move drives its conditions, its run time keywords and its graph variable");
        state.ParkourMove=OarParkourMove.None;
        var rolls=Enumerable.Range(0,400).Select(i=>{state.Play=i;return Eval("""{"condition":"Random","threshold":0.25}""");}).ToList();state.Play=0;
        Check(rolls.Count(r=>r==T) is >60 and <140&&Eval("""{"condition":"Random","threshold":0.25}""")==rolls[0]&&Eval("""{"condition":"Random","threshold":1.5}""")==T&&Eval("""{"condition":"Random","threshold":0}""")==F,$"Random repeats for one seed and play number and passes about threshold of the plays ({rolls.Count(r=>r==T)} of 400 at 0.25)");
        state=new OarActorState();

        // ---- Resolution ----
        OarResolution Resolve(string clip,int? variant=null,int loop=0){facts.ClipPath=clip;facts.FirstPerson=OarPaths.FirstPerson(clip);return OarResolver.Resolve(library,clip,Context(),variant,loop);}
        state.MagazineAmmo=0;
        var third1=Resolve(third+@"\Rifle\WPNReload.hkx");
        // "Everything" needs an unknown name, "Reload 1p" is first person only, "User override" needs sprinting, "300 No config" always matches.
        Check(third1.Candidates.Select(c=>c.SubMod.Name).SequenceEqual(["Everything","Reload 1p","User override","300 No config","Broken json"])&&third1.Winner?.SubMod.Name=="300 No config"&&third1.RestsOnUnknown&&third1.Kind==OarPlayKind.FullBody&&third1.Mode=="exact path",
            "The first submod, highest priority first, whose conditions pass wins; a higher one that rests on an unknown is passed over and the result says so: "+third1.Headline);
        state.UnknownPasses=true;
        Check(Resolve(third+@"\Rifle\WPNReload.hkx") is {RestsOnUnknown:true,Winner.SubMod.Name:"Everything",Kind:OarPlayKind.TrackFilter},"With unknown conditions counted as passing, the submod that rests on one wins, still marked");
        state.UnknownPasses=false;state.Sprinting=true;
        Check(Resolve(third+@"\Rifle\WPNReload.hkx").Winner?.SubMod.Name=="User override","Changing one state value changes the winner");
        state.Sprinting=false;
        var first1=Resolve(first+@"\Rifle\WPNReload.hkx");
        Check(first1.Winner?.SubMod.Name=="Reload 1p"&&!first1.Winner.OtherRoot&&first1.Candidates.Single(c=>c.SubMod.Name=="300 No config").OtherRoot,"A first person clip takes the first person pack; the third person submods are candidates for it too, because the key leaves out the folders before Animations");
        state.SkeletonGate=true;state.Sprinting=true;
        var gated=Resolve(first+@"\Rifle\WPNReload.hkx");
        Check(gated.Winner?.SubMod.Name=="Reload 1p"&&gated.Candidates.Where(c=>c.SubMod.Mod.Folder=="Pack"&&!c.Disabled).All(c=>c.GateBlocked),"With the skeleton gate on, a submod under another skeleton folder is blocked");
        state.Sprinting=false;state.SkeletonGate=false;
        Check(Resolve(third+@"\Unregistered\WPNReload.hkx") is {Winner:null,Candidates.Count:0},"With direct path matching, a clip whose own path has no registration gets no replacement, whatever shares its file name");
        // Leaf matching: the flagged submod claims another weapon's clip when its conditions pass, ahead of the path match.
        Check(Resolve(third+@"\Pistol\WPNMelee.hkx") is {Winner.SubMod.Name:"Pistol melee"} plainMelee&&plainMelee.Mode.StartsWith("file name matching"),"A Leaf Matching submod whose conditions fail leaves the clip to its own path's submod");
        state.Sneaking=true;
        var claimed=Resolve(third+@"\Pistol\WPNMelee.hkx");
        Check(claimed.Winner?.SubMod.Name=="Melee anywhere"&&claimed.ResolvedSuffix==@"rifle\wpnmelee"&&claimed.PlayFile.EndsWith(@"Melee anywhere\Rifle\WPNMelee.hkx")&&claimed.Winner.Status.Contains("Leaf Matching"),"A Leaf Matching submod whose conditions pass outranks the path match and plays its own file, priority 50 over 800");
        state.Sneaking=false;
        // Path unresolved: fall back to the file name.
        state.PathUnresolved=true;
        Check(Resolve(third+@"\Elsewhere\Vault.hkx") is {Winner.SubMod.Folder:"F4Parkour"} fallback&&fallback.Mode.StartsWith("file name fallback"),"When the game cannot resolve a clip's path, a single registration with the same file name applies");
        state.PathUnresolved=false;
        // Ties and unknown.
        state.InCombat=true;
        var tie=Resolve(third+@"\MT_Idle.hkx");
        Check(tie.Winner?.SubMod.Name=="Tie A"&&tie.Notes.Any(n=>n.Contains("share priority 77"))&&tie.RestsOnUnknown,"Equal priorities stand in folder order and are pointed out; an unknown submod above the winner marks the result");
        state.InCombat=false;
        Check(Resolve(third+@"\MT_Idle.hkx") is {Winner.SubMod.Folder:"Conditions not array",RestsOnUnknown:true},"A submod whose conditions were skipped always matches");
        // Variants.
        state.UnknownPasses=true;
        var picks=Enumerable.Range(0,300).Select(i=>{state.Play=i;return Resolve(third+@"\Rifle\WPNReload.hkx").VariantIndex;}).ToList();state.Play=0;
        Check(picks.All(i=>i==0)&&Resolve(third+@"\Rifle\WPNReload.hkx").VariantWhy.Contains("sequential"),"Sequential with whileActive stays on the base file, as this version of the plugin does");
        all.VariantSequential=false;all.RerollWhileActive=false;
        picks=Enumerable.Range(0,600).Select(i=>{state.Play=i;return Resolve(third+@"\Rifle\WPNReload.hkx").VariantIndex;}).ToList();state.Play=0;
        int heavy=picks.Count(i=>i==1),light=picks.Count(i=>i==2);
        Check(picks.Distinct().Count()==4&&heavy>light*1.6&&Resolve(third+@"\Rifle\WPNReload.hkx").VariantIndex==picks[0],$"The random pick repeats for one seed and play, and follows the weights (weight 2.5 picked {heavy} times, weight 1 {light} times of 600)");
        Check(Resolve(third+@"\Rifle\WPNReload.hkx",variant:3) is {VariantIndex:3,Variant.FileName:"WPNReload_10.hkx"}&&Resolve(third+@"\Rifle\WPNReload.hkx",loop:0).VariantIndex==Resolve(third+@"\Rifle\WPNReload.hkx",loop:5).VariantIndex,"The stepper forces a variant; with keepRandomResultsOnLoop the pick survives a loop");
        all.KeepRandomResultsOnLoop=false;
        Check(Enumerable.Range(0,40).Select(l=>Resolve(third+@"\Rifle\WPNReload.hkx",loop:l).VariantIndex).Distinct().Count()>1,"Without keepRandomResultsOnLoop every loop rolls again");
        all.VariantsEnabled=false;
        Check(Resolve(third+@"\Rifle\WPNReload.hkx").VariantIndex==0,"With variants.enabled false the base file plays");
        Check(OarResolver.WeightedIndex([new(){Weight=0},new(){Weight=0}],.7f)==0&&OarResolver.WeightedIndex([new(){Weight=1},new(){Weight=3}],.2f)==0&&OarResolver.WeightedIndex([new(){Weight=1},new(){Weight=3}],.3f)==1,"The weighted pick walks the running sum of the weights; all zero weights give the base");
        state=new OarActorState();
        // ---- Track filter timing and curves ----
        var donor=new AnimationClip{Duration=2};
        var overlay=new Scene.OarOverlay{Donor=donor,Filter=new OarTrackFilter{Enabled=true,Override=true,Weight=.5f,BlendInTime=.4f,BlendOutTime=.5f},Curve=OarBlendCurve.Linear,HostDuration=3};
        (double Time,float Weight) At(double t)=>Scene.OarOverlayAt(overlay,t);
        Check(Math.Abs(At(.2).Weight-.25f)<1e-5&&Math.Abs(At(1).Weight-.5f)<1e-5&&Math.Abs(At(1.75).Weight-.25f)<1e-5&&At(2).Weight<1e-5&&At(2.6).Weight<1e-5&&Math.Abs(At(2.6).Time-2)<1e-9&&Math.Abs(At(1.3).Time-1.3)<1e-9,
            "A one shot track filter fades in from the start, fades out so that it ends on the replacement's last frame, and then is off");
        overlay.Filter.BlendOutAtEnd=true;
        Check(Math.Abs(At(1.9).Weight-.5f)<1e-5&&Math.Abs(At(2.25).Weight-.25f)<1e-5&&At(2.5).Weight<1e-5,"With blendOutAtEnd the fade starts on the last frame");
        overlay.HostLoops=true;
        Check(Math.Abs(At(2.6).Time-.6)<1e-9&&Math.Abs(At(2.6).Weight-.5f)<1e-5,"Under a looping host the replacement wraps at its own length and stays on");
        overlay.Filter.SyncToSourceCycle=true;
        Check(Math.Abs(At(1.5).Time-1)<1e-9,"syncToSourceCycle stretches the replacement over the host's cycle");
        overlay.Filter.SampleFrame=15;
        Check(Math.Abs(At(2.9).Time-.5)<1e-9,"sampleFrame holds one frame at 30 frames per second");
        Check(new[]{OarBlendCurve.Linear,OarBlendCurve.Quadratic,OarBlendCurve.Cubic,OarBlendCurve.HermiteCubic,OarBlendCurve.Sinusoidal,OarBlendCurve.Exponential}.All(c=>Scene.OarCurve(c,0)==0&&Scene.OarCurve(c,1)==1&&Math.Abs(Scene.OarCurve(c,.5f)-.5f)<1e-4&&Scene.OarCurve(c,.25f)<Scene.OarCurve(c,.75f)),"Every blend curve runs from 0 to 1 through one half");
        // ---- State file ----
        var saved=new OarActorState{Sneaking=true,GunState=OarGunState.Sighted,MagazineAmmo=0,ParkourMove=OarParkourMove.MantleMid,GraphVariables="x=1"};
        var loaded=OarActorState.FromJson(saved.ToJson());
        Check(loaded is {Sneaking:true,GunState:OarGunState.Sighted,MagazineAmmo:0,ParkourMove:OarParkourMove.MantleMid,GraphVariables:"x=1",WeaponDrawn:true}&&loaded.Changed().Count()==5&&!new OarActorState().Changed().Any()&&OarActorState.FromJson("{ broken").Changed().Any()==false,"The actor state saves and loads, lists what differs from the defaults, and a damaged file gives the defaults");
        Check(OarActorState.FormKey("Fallout4.esm|0x14")=="fallout4.esm|000014"&&OarActorState.FormKey("My Mod.esp:1F")=="my mod.esp|00001F"&&OarActorState.FormKey("nothing")==null,"A form typed as Plugin|hex ID becomes the key records use");
    }
}
