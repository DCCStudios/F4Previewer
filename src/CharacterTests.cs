using System.Text;

namespace FO4Preview;
public static class CharacterTests
{
    // Fallout 4 actor and weapon helpers that need no game files.
    public static void Fo4Checks(Action<bool,string> check)
    {
        check(Fo4Scene.TryParseBoneCull("CullBone.WeaponMagazine",out var bone,out bool culled)&&bone=="WeaponMagazine"&&culled,"CullBone.<bone> culls the bone");
        check(Fo4Scene.TryParseBoneCull("uncullbone.weaponextra3",out bone,out culled)&&bone=="weaponextra3"&&!culled,"UncullBone is read in any case");
        check(Fo4Scene.TryParseBoneCull("UnCullBone.WeaponMagazine",out bone,out culled)&&!culled,"The UnCullBone spelling is read");
        check(!Fo4Scene.TryParseBoneCull("reloadComplete",out _,out _)&&!Fo4Scene.TryParseBoneCull("CullBone.",out _,out _),"Other annotations and an empty bone name are not cull events");
        check(Fo4Character.FirstPersonSkeleton(@"meshes\actors\Character\CharacterAssets\skeleton.nif").Equals(@"meshes\actors\Character\_1stPerson\CharacterAssets\skeleton.nif",StringComparison.OrdinalIgnoreCase),"The first-person skeleton sits in _1stPerson beside CharacterAssets");
        check(Fo4Character.ActorFolder(@"meshes\actors\Character\_1stPerson\CharacterAssets\skeleton.nif").Equals(@"meshes\actors\Character",StringComparison.OrdinalIgnoreCase),"The actor folder of a first-person skeleton is the actor's own");
        check(MaterialOverrides.MaterialKey(@"Data\Materials\Weapons\10mmPistol\10mmPistol.BGSM")==@"weapons\10mmpistol\10mmpistol.bgsm"&&MaterialOverrides.MaterialKey("materials/weapons/10mmpistol/10mmpistol.bgsm")==@"weapons\10mmpistol\10mmpistol.bgsm","Material paths compare without the data and materials prefixes");
        check(Math.Abs(Scene.VerticalFov(80)-50.53f)<0.02f&&Math.Abs(Scene.HorizontalFov(80,16f/9f)-80)<0.01f&&Math.Abs(Scene.HorizontalFov(80,4f/3f)-64.37f)<0.02f&&Math.Abs(Scene.VerticalFov(70)-43.00f)<0.02f,"A game FOV of 80 is 80 degrees across at 16:9, 50.5 vertical and 64.4 across at 4:3; 70 is 43.0 vertical");
        check(Fo4CameraShake.TryParse("CameraShake.1.2,0.4,0.1",out float shakeA,out float shakeB,out float shakeC)&&shakeA==1.2f&&shakeB==.4f&&shakeC==.1f&&Fo4CameraShake.TryStart(shakeA,shakeB,shakeC,120,out float shakeStrength,out float shakeTimer)&&shakeStrength==1&&shakeTimer==.4f,"CameraShake.1.2,0.4,0.1 splits on commas and gives strength 1 for 0.4 s at eye height (start 240)");
        check(Fo4CameraShake.TryParse("CameraShake.0.4,0.35,0.1",out shakeA,out shakeB,out shakeC)&&Fo4CameraShake.TryStart(shakeA,shakeB,shakeC,120,out shakeStrength,out shakeTimer)&&Math.Abs(shakeStrength-.4f*(1-40f/100))<1e-5f&&shakeTimer==.35f,"A third number below 1 shrinks the range: CameraShake.0.4,0.35,0.1 at 120 units has strength 0.24");
        check(!Fo4CameraShake.TryParse("CameraShake",out _,out _,out _)&&Fo4CameraShake.TryParse("CameraShake.0.9",out shakeA,out shakeB,out shakeC)&&shakeB==0&&shakeC==1&&Fo4CameraShake.TryStart(shakeA,shakeB,shakeC,120,out _,out shakeTimer)&&shakeTimer==1.25f&&!Fo4CameraShake.TryStart(0,1,1,0,out _,out _)&&!Fo4CameraShake.TryStart(.9f,.35f,1,5000,out _,out _),"A bare CameraShake does nothing; the time defaults to 1.25 s and the range factor to 1; a of 0 or a camera beyond start + delta does nothing");
        check(Fo4CameraShake.Fade(.5f)==1&&Math.Abs(Fo4CameraShake.Fade(.1f)-.4f)<1e-6f&&Fo4CameraShake.Fade(0)==0,"Camera shake fades over its last 0.25 s");
        var shakeEuler=new System.Numerics.Vector3(.03f,-.02f,.01f);check((Fo4CameraShake.ToEuler(Fo4CameraShake.FromEuler(shakeEuler))-shakeEuler).Length()<1e-6f,"Camera shake Euler angles round trip through the rotation");
        var armor=new GameRecord{Kind="ARMO",Fields=[new("INDX",[0,0]),new("MODL",[1,0,0,0]),new("INDX",[2,0]),new("MODL",[2,0,0,0]),new("INDX",[1,0]),new("MODL",[3,0,0,0])]};
        check(Fo4Character.AddonIndices(armor).SequenceEqual(new[]{0,1,2}),"Armor addon indices are read from INDX");
        check(Fo4Scene.IsGoreCap("DeathclawBodyCap:0")&&Fo4Scene.IsGoreCap("DeathclawCrippleCaps:1")&&!Fo4Scene.IsGoreCap("BaseMaleBody:0"),"Dismemberment caps are told from body shapes by name");
        var saved=FO4_Base_Library.Config_App.Current.Game;
        try{
            FO4_Base_Library.Config_App.Current.Game=FO4_Base_Library.Config_App.Game_Enum.Fallout4;
            check(!WeightBlend.Applies,"The Skyrim weight blend is off for Fallout 4, where a _1.nif name is another model");
        }finally{FO4_Base_Library.Config_App.Current.Game=saved;}
    }
    public static void Run()
    {
        List<string> log=[];
        void Check(bool ok,string message){log.Add((ok?"PASS ":"FAIL ")+message);File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"character-tests.txt"),log);if(!ok)throw new InvalidDataException(message);}
        var records=new Records();
        Fo4Checks(Check);
        GameRecord Head(uint id,byte flags,string mesh){
            var record=new GameRecord{Kind="HDPT",Plugin="fixture.esp",Id=id,Key=$"fixture.esp|{id:X6}",
                Fields=[new("DATA",[flags]),new("MODL",Encoding.UTF8.GetBytes(mesh+"\0"))]};
            records.All[record.Key]=record;return record;
        }
        var male=Head(1,3,"male.nif");var female=Head(2,5,"female.nif");var both=Head(3,7,"both.nif");
        var extra=Head(4,8,"hairline.nif");male.Fields.Add(new("HNAM",BitConverter.GetBytes(4u)));
        extra.Fields.Add(new("HNAM",BitConverter.GetBytes(1u)));
        Check(records.HeadParts(null,false).Select(h=>h.Id).SequenceEqual(new uint[]{1,3}),"Playable bit is independent of male head-part compatibility");
        Check(records.HeadParts(null,true).Select(h=>h.Id).SequenceEqual(new uint[]{2,3}),"Female compatibility uses flag 0x04 and omits male-only parts");
        Check(records.HeadPartModels([male,male]).SequenceEqual(new[]{@"meshes\male.nif",@"meshes\hairline.nif"}),"Linked extra head parts load once and recursive links terminate");

        var textureSet=new GameRecord{Kind="TXST"};
        for(int i=0;i<8;i++)textureSet.Fields.Add(new($"TX{i:00}",Encoding.UTF8.GetBytes($"slot{i}.dds\0")));
        Check(records.TexturePaths(textureSet)!.SequenceEqual(new[]{0,1,3,4,5,2,6,7}.Select(i=>@"textures\slot"+i+".dds")),
            "Texture-set record channels map to the correct NIF diffuse, normal, glow, height, environment and mask slots");
        textureSet.Plugin="fixture.esp";textureSet.Id=20;textureSet.Key="fixture.esp|000014";records.All[textureSet.Key]=textureSet;
        var femaleSet=new GameRecord{Kind="TXST",Plugin="fixture.esp",Id=21,Key="fixture.esp|000015",Fields=[new("TX00",Encoding.UTF8.GetBytes("female.dds\0"))]};
        records.All[femaleSet.Key]=femaleSet;
        var addon=new GameRecord{Kind="ARMA",Plugin="fixture.esp",Fields=[new("NAM0",BitConverter.GetBytes(20u)),new("NAM1",BitConverter.GetBytes(21u))]};
        Check(records.ArmorSkinTextures(addon,false)![0]==@"textures\slot0.dds"&&records.ArmorSkinTextures(addon,true)![0]==@"textures\female.dds",
            "Armor skin texture links select the requested gender");
        Check(records.ArmorSkinTextures(new GameRecord{Kind="ARMA"},false)==null,"Absent armor skin link preserves NIF materials");
        var nif=new FO4_Base_Library.Nifcontent_Class_Manolo();nif.Create(NiflySharp.NiVersion.GetSSE(),true);
        var shared=new NiflySharp.Blocks.BSShaderTextureSet{Textures=[new("original.dds")]};
        int sharedId=nif.AddBlock(shared);
        var skinShader=new NiflySharp.Blocks.BSLightingShaderProperty{Type=NiflySharp.Helpers.ShaderHelper.ShaderGameType.SK,ShaderType_SK_FO4=NiflySharp.Enums.BSLightingShaderType.SkinTint,TextureSetRef=new(sharedId)};
        var metalShader=new NiflySharp.Blocks.BSLightingShaderProperty{Type=NiflySharp.Helpers.ShaderHelper.ShaderGameType.SK,TextureSetRef=new(sharedId)};
        nif.AddBlock(skinShader);nif.AddBlock(metalShader);
        Check(MaterialOverrides.Apply(nif,skinTextures:records.ArmorSkinTextures(addon,true))==1,
            "Armor texture override applies to skin shaders only");
        Check(ReferenceEquals(nif.GetBlock(metalShader.TextureSetRef),shared)&&!ReferenceEquals(nif.GetBlock(skinShader.TextureSetRef),shared)&&shared.Textures[0].Content=="original.dds",
            "Skin texture replacement detaches shared texture blocks without modifying metal materials");
        Check(MaterialOverrides.Apply(nif,allTextures:records.TexturePaths(textureSet))==2,
            "Full head-part texture override still applies to every lighting shader");
        string game=Path.Combine(SelfTest.Mods,@"..\Game Root\Data\Skyrim.esm");
        foreach(var record in Records.Parse(File.ReadAllBytes(game),"Skyrim.esm"))records.All[record.Key]=record;
        var race=records.Of("RACE").Single(r=>r.EditorId=="NordRace");
        var maleDefaults=records.DefaultHeadParts(race,false).ToArray();
        var femaleDefaults=records.DefaultHeadParts(race,true).ToArray();
        Check(maleDefaults.Any(h=>h.First("PNAM")?.UInt()==1)&&maleDefaults.All(h=>!h.EditorId.Contains("Manekin",StringComparison.OrdinalIgnoreCase)),
            "Nord male face defaults come from the race's own HEAD records");
        Check(femaleDefaults.Any(h=>h.First("PNAM")?.UInt()==1)&&!maleDefaults.Select(h=>h.Key).SequenceEqual(femaleDefaults.Select(h=>h.Key)),
            "Male and female race head defaults are read from their separate sections");
        var defaultHair=records.HeadHairColor(maleDefaults.First(),race,false);
        Check(defaultHair.HasValue&&defaultHair.Value!=Color.White,"Race default hair color resolves from the gendered CLFM link");
        var skin=records.Resolve(race,race.First("WNAM")!.UInt())!;
        var naked=records.ArmorModels(skin,race,false).ToArray();
        var cuirass=records.Of("ARMO").Single(r=>r.EditorId=="ArmorIronCuirass");
        uint occupied=records.ArmorAddons(cuirass,race).Aggregate(0u,(mask,a)=>mask|a.Slots);
        var covered=records.ArmorModels(skin,race,false,occupied).ToArray();
        Check(naked.Length>=3&&covered.Length<naked.Length&&covered.Any(p=>p.Contains("hands",StringComparison.OrdinalIgnoreCase))&&covered.Any(p=>p.Contains("feet",StringComparison.OrdinalIgnoreCase)),
            "Real iron cuirass replaces the Nord body skin while preserving uncovered hands and feet");
        Check(records.ArmorModels(cuirass,race,false).Any()&&records.ArmorModels(cuirass,race,true).Any(),"Real iron armor resolves both male and female race-compatible addons");
        var femaleHeads=records.HeadParts(race,true).ToArray();
        Check(femaleHeads.Length>0&&femaleHeads.All(h=>(h.First("DATA")!.Bytes[0]&6)==0||(h.First("DATA")!.Bytes[0]&4)!=0),
            "Actual Nord female choices contain no male-only head parts");
        var hair=records.HeadParts(race,false).First(h=>h.First("PNAM")?.UInt()==3&&h.All("HNAM").Any());
        Check(records.HeadPartModels([hair]).Count()>1,"An actual Skyrim hairstyle brings in its linked extra geometry");
        foreach(var record in Records.Parse(File.ReadAllBytes(Path.Combine(SelfTest.Mods,@"SC_FF7R_Cloud\SC_FF7R_Cloud.esp")),"SC_FF7R_Cloud.esp"))records.All[record.Key]=record;
        var cloud=records.Of("RACE").Single(r=>r.EditorId=="SC_FF7R_Cloud_Race");
        var cloudHair=records.DefaultHeadParts(cloud,false).Single(h=>h.First("PNAM")?.UInt()==3);
        Check(records.HeadHairColor(cloudHair,cloud,false)==Color.FromArgb(255,92,88,80),"Cloud sole allowed PlatinumBlond CLFM resolves when HCLF is empty");
        Check(records.RaceSkinColor(cloud,false)?.ToArgb()==Color.White.ToArgb(),"Cloud male default skin color is read from the correct tint group");
        Check(records.RaceSkinColor(cloud,true)!=null,"Female skin tone resolves independently");
        var overrideColor=new GameRecord{Kind="CLFM",Plugin="fixture.esp",Id=40,Key="fixture.esp|000028",Fields=[new("CNAM",[20,60,90,0])]};records.All[overrideColor.Key]=overrideColor;
        male.Fields.Add(new("CNAM",BitConverter.GetBytes(40u)));
        Check(records.HeadHairColor(male,cloud,false)==Color.FromArgb(255,20,60,90),"Explicit head-part color overrides race fallback");
        var clock=new PlaybackClock(()=>0){Duration=2,Loop=true};clock.Seek(2);
        Check(clock.Time==2,"Paused looped animation holds its scrubbed final frame");clock.Play();Check(clock.Time==0,"Looped playback resumes at the beginning from its end");
        log.Add("Naked: "+string.Join("; ",naked));log.Add("With iron cuirass: "+string.Join("; ",covered));
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"character-tests.txt"),log);
    }
}
