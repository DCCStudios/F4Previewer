namespace FO4Preview;

// Checks for the Fallout 4 layers that need no game files: the first-person FOV rule, annotation sorting and bone
// culls, skeleton path rules and material path keys. Expected values come from the documented rules in each target
// file, not from the code's output. Writes fo4-tests.txt beside the exe; returns 0 when every check passes.
internal static class Fo4Tests
{
    static readonly List<string> lines=[];static int failed;
    static string LogPath=>Path.Combine(AppContext.BaseDirectory,"fo4-tests.txt");
    static void Check(bool ok,string message){lines.Add((ok?"PASS ":"FAIL ")+message);if(!ok)failed++;}
    static void Near(double actual,double expected,double tolerance,string message)=>Check(Math.Abs(actual-expected)<=tolerance,$"{message} (got {actual:0.####}, want {expected:0.####})");
    static void Same(string? actual,string? expected,string message)=>Check(actual==expected,$"{message} (got '{actual}', want '{expected}')");

    public static int Run()
    {
        lines.Clear();failed=0;
        foreach(var (name,section) in new (string,Action)[]{("fov",Fov),("annotations",Annotations),("bone culls",BoneCulls),("skeleton paths",SkeletonPaths),("scene bone cull parser",SceneBoneCull),("first-person skeleton",FirstPersonSkeleton),("material paths",MaterialPaths),("root motion",RootMotion),("records",()=>Fo4TestsRecords.Run(Check)),("decoders",()=>Fo4TestsDecoders.Run(Check)),("subgraph",()=>Fo4TestsSubgraph.Run(Check))}){
            try{section();}catch(Exception e){Check(false,$"{name}: threw {e.GetType().Name}: {e.Message}");}
        }
        File.WriteAllLines(LogPath,lines);
        return failed==0?0:1;
    }

    // Fo4SceneCamera.cs: the setting is the horizontal angle at 16:9; vertical = 2 atan(tan(fov/2) * 9/16).
    static void Fov()
    {
        Near(Scene.VerticalFov(80),50.53,0.005,"fov: 80 gives 50.53 vertical");
        Near(Scene.HorizontalFov(80,16f/9f),80.00,0.005,"fov: 80 gives 80.00 across at 16:9");
        Near(Scene.HorizontalFov(80,4f/3f),64.37,0.005,"fov: 80 gives 64.37 across at 4:3");
        Near(Scene.VerticalFov(70),43.00,0.005,"fov: 70 gives 43.00 vertical");
        Near(Scene.HorizontalFov(70,Scene.FovReferenceAspect),70.00,0.005,"fov: 70 gives 70.00 across at the reference aspect");
        Check(Scene.HorizontalFov(80,21f/9f)>80,"fov: a wider picture than 16:9 shows more than the setting across");
    }

    // AnimationClip.Motion: samples are in time order. Before the first sample the motion runs from zero at time 0,
    // between two samples it is the straight line, and at or after the last sample it holds the last value.
    static void RootMotion()
    {
        var clip=new AnimationClip{Duration=2};
        clip.Translation.Add((1,new System.Numerics.Vector3(10,0,0)));clip.Translation.Add((2,new System.Numerics.Vector3(20,4,0)));
        clip.Rotation.Add((1,0.5f));clip.Rotation.Add((2,1.5f));
        Near(clip.Motion(0.5).Position.X,5,1e-3,"root motion: half way to the first sample is half its value");
        Near(clip.Motion(1).Position.X,10,1e-3,"root motion: a time on a sample gives that sample");
        Near(clip.Motion(1.5).Position.X,15,1e-3,"root motion: between two samples is the straight line");
        Near(clip.Motion(1.5).Position.Y,2,1e-3,"root motion: every axis is interpolated");
        Near(clip.Motion(5).Position.X,20,1e-3,"root motion: after the last sample the last value holds");
        Near(clip.Motion(1.5).Yaw,1.0,1e-3,"root motion: yaw between two samples");
        Near(clip.Motion(9).Yaw,1.5,1e-3,"root motion: yaw after the last sample holds");
        Near(new AnimationClip{Duration=1}.Motion(0.5).Position.Length(),0,1e-6,"root motion: a clip without samples does not move");
        var many=new AnimationClip{Duration=100};for(int i=1;i<=1000;i++)many.Translation.Add((i*0.1,new System.Numerics.Vector3(i,0,0)));
        Near(many.Motion(73.25).Position.X,732.5,1e-2,"root motion: 1,000 samples, a time deep in the list");
    }

    static AnimationClip Clip(params (double Time,string Text)[] events)
    {
        var clip=new AnimationClip{Duration=1};
        foreach(var (time,text) in events)clip.Events.Add(new Annotation(time,text,0));
        Fo4Anim.ReadEvents(clip);return clip;
    }
    // Fo4Anim.ReadEvents: names match without regard to case; CullBone, UncullBone and SoundPlay need an argument;
    // AnimObjectLoad is the long spelling of AnimObjLoad; weaponFire with no slot is slot 0.
    static void Annotations()
    {
        var clip=Clip((0.1,"CullBone.WeaponMagazine"),(0.2,"Cullbone.WeaponBolt"),(0.3,"UNCULLBONE.WeaponMagazine"),(0.35,"uncullBone.WeaponBolt"),(0.4,"CullBone."),(0.45,"CullBone"),(0.5,"  CullBone.Spaced  "),
            (0.6,"SoundPlay.WPNRifleReload"),(0.61,"soundplay."),(0.62,"SoundPlayAt.NPCHumanStep.Node.Child"),(0.63,"SoundStop.WPNRifleReload"),
            (0.7,"AnimObjLoad.AnimObjectPistol"),(0.71,"AnimObjectLoad.AnimObjectRifle"),(0.72,"animobjunequip"),
            (0.8,"weaponFire.2"),(0.81,"weaponFire"),(0.82,"WeaponFire.x"));
        var culls=clip.BoneCulls;
        Check(culls.Count==5,$"annotations: five bone culls from seven cull texts, empty and argument-less ones dropped (got {culls.Count})");
        Check(culls.Count>=4&&culls[0] is {Bone:"WeaponMagazine",Culled:true,Time:0.1}&&culls[1] is {Bone:"WeaponBolt",Culled:true}&&culls[2] is {Bone:"WeaponMagazine",Culled:false,Time:0.3}&&culls[3] is {Bone:"WeaponBolt",Culled:false},"annotations: CullBone and UncullBone in mixed case give cull and uncull with the bone name kept as written");
        Check(culls.Count==5&&culls[4].Bone=="Spaced","annotations: surrounding spaces are trimmed off the annotation");
        Check(clip.Sounds.Count(s=>s.Kind=="SoundPlay")==1&&clip.Sounds.First(s=>s.Kind=="SoundPlay").Name=="WPNRifleReload","annotations: SoundPlay.<sound> gives one sound; an empty SoundPlay. is dropped");
        Check(clip.Sounds.FirstOrDefault(s=>s.Kind=="SoundPlayAt") is {Name:"NPCHumanStep",Node:"Node.Child"},"annotations: SoundPlayAt splits at the first dot after the sound, the node keeps its dots");
        Check(clip.Sounds.Any(s=>s.Kind=="SoundStop"&&s.Name=="WPNRifleReload"),"annotations: SoundStop is read");
        Check(clip.AnimObjects.Count==3&&clip.AnimObjects[0] is {Kind:"AnimObjLoad",Argument:"AnimObjectPistol"}&&clip.AnimObjects[1] is {Kind:"AnimObjLoad",Argument:"AnimObjectRifle"},"annotations: AnimObjLoad and its long spelling AnimObjectLoad both give AnimObjLoad");
        Check(clip.AnimObjects.Count==3&&clip.AnimObjects[2] is {Kind:"AnimObjUnequip",Argument:""},"annotations: AnimObjUnequip without an argument is kept");
        Check(clip.WeaponFires.Count==3&&clip.WeaponFires[0]==(0.8,2)&&clip.WeaponFires[1]==(0.81,0)&&clip.WeaponFires[2]==(0.82,0),"annotations: weaponFire.2 is slot 2, no slot and a non-number slot are slot 0");
        Same(Fo4Anim.VocabularyKey(" SoundPlay.WPNRifleReload "),"SoundPlay.*","annotations: vocabulary key drops the argument");
        Same(Fo4Anim.VocabularyKey("reloadComplete"),"reloadComplete","annotations: vocabulary key keeps a name without argument");
        Check(Fo4Anim.Split(".hidden")==(".hidden",""),"annotations: a leading dot is not a separator");
    }

    // Fo4Anim.CulledBonesAt: a bone is hidden when its latest annotation at or before the time is a CullBone; before
    // its first annotation it is shown. The scene wraps the clip time when looping, so the answer must depend on the
    // time alone and not on the previous query.
    static void BoneCulls()
    {
        var culls=new List<Fo4BoneCull>{new(0.8,"weaponmagazine",false),new(0.2,"WeaponMagazine",true),new(0.5,"PipboyBone",true)};
        Check(Fo4Anim.CulledBonesAt(culls,0.1).Count==0,"bone culls: nothing hidden before the first annotation");
        var at=Fo4Anim.CulledBonesAt(culls,0.2);
        Check(at.Count==1&&at.Contains("WeaponMagazine"),"bone culls: a cull applies at its own time");
        at=Fo4Anim.CulledBonesAt(culls,0.6);
        Check(at.Count==2&&at.Contains("WeaponMagazine")&&at.Contains("pipboybone"),"bone culls: two bones hidden at 0.6, lookup ignores case");
        at=Fo4Anim.CulledBonesAt(culls,0.9);
        Check(at.Count==1&&at.Contains("PipboyBone"),"bone culls: an uncull in other case shows the bone again; list order does not matter");
        at=Fo4Anim.CulledBonesAt(culls,0.3);
        Check(at.Count==1&&at.Contains("WeaponMagazine"),"bone culls: scrubbing back to 0.3 after 0.9 gives the 0.3 answer");
        at=Fo4Anim.CulledBonesAt(culls,5.0);
        Check(at.Count==1&&at.Contains("PipboyBone"),"bone culls: past the end every annotation has applied");
        var clip=new AnimationClip{Duration=1,BoneCulls=culls};
        double wrapped=1.3%clip.Duration;
        Check(clip.CulledBonesAt(wrapped).SetEquals(Fo4Anim.CulledBonesAt(culls,0.3)),"bone culls: a looped time 1.3 wrapped to 0.3 hides what 0.3 hides");
    }

    // Fo4Anim.SkeletonFor: the nearest folder above the clip with characterassets\skeleton.hkx; DLC clips are tried
    // again without the DLC folder; outside any such folder the human skeleton by 1stperson and powerarmor.
    static void SkeletonPaths()
    {
        var third=Fo4Anim.SkeletonFor(@"meshes\actors\character\animations\gun\rifle\reload.hkx");
        Check(third is {Hkx:Fo4Anim.ThirdPersonSkeleton,Kind:"third person",Found:true}&&third.Nif==@"meshes\actors\character\characterassets\skeleton.nif","skeleton: third-person clip gives the character skeleton and its nif");
        var first=Fo4Anim.SkeletonFor(@"D:/Mods/My Mod/Meshes/Actors/Character/_1stPerson/Animations/Reload.HKX");
        Check(first is {Hkx:Fo4Anim.FirstPersonSkeleton,Kind:"first person",Found:true},"skeleton: first-person clip in a mod folder with forward slashes and capitals");
        var armor=Fo4Anim.SkeletonFor(@"meshes\actors\powerarmor\animations\walk.hkx");
        Check(armor is {Hkx:Fo4Anim.PowerArmorSkeleton,Kind:"power armor"},"skeleton: power armor clip");
        var armorFirst=Fo4Anim.SkeletonFor(@"meshes\actors\powerarmor\_1stperson\animations\fire.hkx");
        Check(armorFirst is {Hkx:Fo4Anim.PowerArmorFirstPersonSkeleton,Kind:"power armor first person"},"skeleton: power armor first-person clip");
        var creature=Fo4Anim.SkeletonFor(@"meshes\actors\deathclaw\animations\attack.hkx");
        Check(creature is {Hkx:@"meshes\actors\deathclaw\characterassets\skeleton.hkx",Kind:"actor",Found:true},"skeleton: creature clip uses its own actor folder");
        var present=new HashSet<string>{Fo4Anim.FirstPersonSkeleton,@"meshes\actors\deathclaw\characterassets\skeleton.hkx"};
        var dlc=Fo4Anim.SkeletonFor(@"meshes\actors\dlc03\character\_1stperson\animations\x.hkx",present.Contains);
        Check(dlc is {Hkx:Fo4Anim.FirstPersonSkeleton,Found:true},"skeleton: DLC clip of the human falls back to the base skeleton when the DLC folder has none");
        var nested=Fo4Anim.SkeletonFor(@"meshes\actors\deathclaw\animations\sub\deep\x.hkx",present.Contains);
        Check(nested is {Hkx:@"meshes\actors\deathclaw\characterassets\skeleton.hkx",Found:true},"skeleton: with an exists check the nearest folder that has the skeleton wins");
        Same(Fo4Anim.WithoutDlcFolder(@"meshes\actors\dlc03\powerarmor\1stperson\animations\x.hkx"),@"meshes\actors\powerarmor\_1stperson\animations\x.hkx","skeleton: DLC folder removed and 1stperson spelled _1stperson");
        Same(Fo4Anim.WithoutDlcFolder(@"meshes\actors\dlcfoo\x.hkx"),null,"skeleton: dlc followed by letters is not a DLC folder");
        Same(Fo4Anim.WithoutDlcFolder(@"meshes\actors\character\x.hkx"),null,"skeleton: no DLC folder gives null");
        Func<string,bool> none=_=>false;
        Check(Fo4Anim.SkeletonFor(@"meshes\animations\1stperson\reload.hkx",none) is {Hkx:Fo4Anim.FirstPersonSkeleton,Found:false},"skeleton: clip outside any actor folder with 1stperson gets the first-person human skeleton, not found");
        Check(Fo4Anim.SkeletonFor(@"meshes\animations\powerarmor\walk.hkx",none) is {Hkx:Fo4Anim.PowerArmorSkeleton,Found:false},"skeleton: outside clip with powerarmor gets the power armor skeleton");
        Check(Fo4Anim.SkeletonFor(@"meshes\misc\idle.hkx",none) is {Hkx:Fo4Anim.ThirdPersonSkeleton,Kind:"third person",Found:false},"skeleton: outside clip with neither gets the third-person human skeleton");
        Same(Fo4Anim.GamePath(@"C:\Games\Data\Meshes\Actors\X.hkx"),@"meshes\actors\x.hkx","skeleton: game path drops everything before meshes");
    }

    // Fo4Scene.TryParseBoneCull: CullBone or UncullBone, any case, then a dot, space or colon, then a bone name.
    static void SceneBoneCull()
    {
        void Expect(string text,bool ok,string bone,bool culled){bool got=Fo4Scene.TryParseBoneCull(text,out var b,out var c);Check(got==ok&&(!ok||b==bone&&c==culled),$"scene cull: '{text}' gives {ok} {bone} {culled} (got {got} {b} {c})");}
        Expect("CullBone.WeaponMagazine",true,"WeaponMagazine",true);
        Expect("uncullbone:Bolt",true,"Bolt",false);
        Expect("CULLBONE Spine",true,"Spine",true);
        Expect("  UncullBone. PipboyBone ",true,"PipboyBone",false);
        Expect("CullBone.",false,"",false);
        Expect("CullBone.   ",false,"",false);
        Expect("CullBoneX.A",false,"",false);
        Expect("CullWeapons",false,"",false);
        Expect("CullBone-Arm",false,"",false);
    }

    // Fo4Character.FirstPersonSkeleton: the same actor folder with _1stPerson in front of CharacterAssets.
    static void FirstPersonSkeleton()
    {
        Same(Fo4Character.FirstPersonSkeleton(@"meshes\actors\character\characterassets\skeleton.nif"),@"meshes\actors\character\_1stPerson\characterassets\skeleton.nif","first person: _1stPerson goes in front of characterassets");
        Same(Fo4Character.FirstPersonSkeleton("meshes/actors/character/characterassets/skeleton.nif"),@"meshes\actors\character\_1stPerson\characterassets\skeleton.nif","first person: forward slashes become backslashes");
        Same(Fo4Character.FirstPersonSkeleton(@"Meshes\Actors\Deathclaw\CharacterAssets\Skeleton.nif"),@"Meshes\Actors\Deathclaw\_1stPerson\CharacterAssets\Skeleton.nif","first person: case kept as written for another actor");
        Same(Fo4Character.ActorFolder(@"meshes\actors\character\_1stPerson\characterassets\skeleton.nif"),@"meshes\actors\character","first person: actor folder of the first-person skeleton");
        Same(Fo4Character.ActorFolder(@"meshes\actors\character\characterassets\skeleton.nif"),@"meshes\actors\character","first person: actor folder of the third-person skeleton");
        Same(Fo4Character.MeshPath("Actors/Character/x.nif"),@"meshes\Actors\Character\x.nif","first person: mesh path gains meshes\\");
        Same(Fo4Character.MeshPath(@"Meshes\x.nif"),@"Meshes\x.nif","first person: mesh path keeps an existing meshes\\");
    }

    // Fo4Records.MaterialKey: lower case, backslashes, no leading data\ and no materials\ prefix.
    static void MaterialPaths()
    {
        Same(Fo4Records.MaterialKey(@"Materials\Weapons\X.BGSM"),@"weapons\x.bgsm","material: NIF form with Materials prefix");
        Same(Fo4Records.MaterialKey("weapons/x.bgsm"),@"weapons\x.bgsm","material: forward slashes");
        Same(Fo4Records.MaterialKey(@"Weapons\X.BGSM"),@"weapons\x.bgsm","material: MSWP form");
        Same(Fo4Records.MaterialKey(@" Data\Materials\Weapons//X.bgsm "),@"weapons\x.bgsm","material: data\\ prefix, doubled slashes and spaces");
        Same(Fo4Records.MaterialKey(@"\Materials\A.bgsm"),"a.bgsm","material: leading backslash");
        Same(Fo4Records.MaterialKey(@"rawmaterials\a.bgsm"),@"rawmaterials\a.bgsm","material: materials inside a longer folder name is not a prefix");
        Same(Fo4Records.MaterialKey(null),"","material: null is empty");
        Same(Fo4Records.MaterialKey("   "),"","material: blank is empty");
        Same(Fo4Records.MaterialPath(@"Weapons\X.BGSM"),@"materials\weapons\x.bgsm","material: game path gains materials\\");
        Same(Fo4Records.MaterialPath(@"Materials\Weapons\X.BGSM"),@"materials\weapons\x.bgsm","material: game path does not double materials\\");
        Same(Fo4Records.MaterialPath(""),"","material: empty stays empty");
    }
}
