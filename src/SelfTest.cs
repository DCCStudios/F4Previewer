using System.Numerics;
namespace FO4Preview;
internal static class SelfTest
{
    // Local data the wider checks read. FO4_PREVIEW_TEST_MODS names a folder of mod folders; test-data beside the
    // source can hold a small Fallout 4 Data folder.
    // The repository root: the nearest folder above the exe that holds the solution, looking no further than six levels,
    // or four levels up (the build output layout) when there is none.
    public static readonly string RepoRoot=FindRepoRoot();
    static string FindRepoRoot()
    {
        var directory=new DirectoryInfo(AppContext.BaseDirectory);
        for(int level=0;level<6&&directory!=null;level++,directory=directory.Parent)if(File.Exists(Path.Combine(directory.FullName,"FO4AnimationPreviewer.sln")))return directory.FullName;
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,@"..\..\..\.."));
    }
    // The folder of mods the wider checks read: FO4_PREVIEW_TEST_MODS, or the first line of test-mods.txt at the
    // repository root (a local file git ignores). Empty when neither is set, and those checks then report that they
    // were skipped.
    public static readonly string Mods=FindMods();
    static string FindMods()
    {
        if(Environment.GetEnvironmentVariable("FO4_PREVIEW_TEST_MODS") is {Length:>0} mods)return mods;
        try{string file=Path.Combine(RepoRoot,"test-mods.txt");if(File.Exists(file)&&File.ReadLines(file).Select(l=>l.Trim()).FirstOrDefault(l=>l.Length>0) is {} line)return line;}catch(IOException){}catch(UnauthorizedAccessException){}
        return "";
    }
    public static readonly string TestData=Path.Combine(RepoRoot,"test-data");
    public static readonly string GameData=Path.GetFullPath(Path.Combine(Mods.Length>0?Mods:RepoRoot,@"..\Stock Game\Data"));
    public static bool HasTestData=>File.Exists(Path.Combine(TestData,"Fallout4.esm"));
    public static bool HasMods=>Directory.Exists(Mods)&&Directory.EnumerateDirectories(Mods).Any();
    // Mod folders the particle NIF audit reads when they exist under Mods. None are named for Fallout 4 yet.
    public static readonly string[] TestMods=[];
    public static bool HasMod(string name)=>Directory.Exists(Path.Combine(Mods,name));
    // The running suite sets this so shared sub-tests can log a "SKIP " line when their data is missing.
    public static Action<string> Skip=_=>{};
    public static string Missing(string file)=>Path.GetFileName(file)+" is missing under "+Mods;
    // --self-test: checks that need no game files. Writes self-test.txt beside the exe.
    public static void Run()
    {
        List<string> log=[];void Check(bool ok,string msg){log.Add((ok?"PASS ":"FAIL ")+msg);if(!ok)throw new InvalidDataException(msg);}
        try{
            Check(Math.Abs(PlaybackClock.Normalize(2.6,2,true)-.6)<1e-6,"Loop overshoot preserves time");
            var clock=new PlaybackClock{Duration=10};clock.Seek(1.25);clock.SourceFps=60;Check(clock.Time==1.25,"FPS change does not alter playback time");
            clock.Step(1);Check(Math.Abs(clock.Time-1.25-1d/60)<1e-6,"Frame step uses the selected sample rate");
            clock.SourceFps=240;clock.Seek(1);clock.Step(1);Check(Math.Abs(clock.Time-1-1d/240)<1e-6,"Frame step follows a 240 FPS clip");
            var motion=new AnimationClip{Translation=[(1,new Vector3(10,20,30)),(2,new Vector3(20,40,60))],Rotation=[(2,MathF.PI/2)]};
            Check(Vector3.Distance(motion.Motion(.5).Position,new(5,10,15))<1e-5,"Root motion interpolates between its keys");
            // Fallout 4 annotation spans in the Annotations tab.
            AnnotationRow Row(double time,string text)=>new(time,text,true,text);
            var rows=new[]{Row(0,AnnotationActivity.ReloadRow),Row(.2,"CullBone.WeaponMagazine"),Row(.3,"SoundPlay.WPNReloadMagOut"),Row(.6,"UncullBone.WeaponMagazine"),Row(.7,"AnimObjLoad.AnimObjectMag"),Row(.8,"AnimObjDraw.AnimObjectMag"),Row(1.2,"AnimObjUnequip"),Row(1.5,"reloadComplete"),Row(1.8,"SoundPlay.WPNReloadEnd")};
            string At(double t)=>string.Join(",",AnnotationActivity.ActiveAt(rows,t,null).OrderBy(i=>i));
            Check(At(.1)=="0","The reload row is active from the start of a reload clip");
            Check(At(.25)=="0,1"&&At(.4)=="0,1,2","CullBone stays active while later annotations fire");
            Check(At(.65)=="0,3","UncullBone ends the cull and is itself active until the next annotation");
            Check(At(.75)=="0,4"&&At(.9)=="0,5","AnimObjLoad, then AnimObjDraw, holds the animation object state");
            Check(At(1.3)=="0,6","AnimObjUnequip ends the animation object state");
            Check(At(1.6)=="7"&&At(1.9)=="8","reloadComplete ends the reload state");
            Check(AnnotationActivity.Channel("CullBone.WeaponMagazine")!=AnnotationActivity.Channel("CullBone.WeaponBolt")&&AnnotationActivity.Channel("cullbone.weaponmagazine")==AnnotationActivity.Channel("UncullBone.WeaponMagazine"),"Culls are tracked per bone, whatever the letter case");
        }catch(Exception ex){log.Add("FAILED: "+ex.Message);File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"self-test.txt"),log);throw;}
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"self-test.txt"),log);
    }
}
