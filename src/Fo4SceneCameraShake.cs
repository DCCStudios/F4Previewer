using System.Numerics;
using FO4_Base_Library;
using NiflySharp.Blocks;

namespace FO4Preview;

// Camera annotations of Fallout 4 clips, as Fallout4.exe 1.10.163 handles them (RVAs in that build).
//   CameraShake.<a>[,<b>[,<c>]]   CameraShakeHandler 0xF6D250: a = number before the first comma, b = after it
//       (default 0), c = after the second comma (default 1). Nothing happens unless a > 0, and a bare CameraShake
//       does nothing. ShakeCamera 0x82DBE0 turns a into a strength by the distance d from the camera to the actor,
//       and b into the time the shake lasts (1.25 s, fCameraShakeTime, when b is 0). A new shake replaces the one
//       running; one that is too far away to take leaves it alone.
//   The shake itself (0x82DD50, applied at 0x124C100): the animated rotation of the single node of
//       Meshes\Actors\Character\CameraShake.nif, taken relative to its first key, turned into three Euler angles,
//       each multiplied by the strength, and multiplied onto the camera rotation (camera x shake). In the last
//       0.25 s (fCameraShakeFadeTime) the strength falls to 0 with the time left.
//   StartAnimatedCamera.<node>   the game leaves first person for an animated camera that follows <node> on the
//       third-person skeleton (0x124BC70), until EndAnimatedCamera. The previewer only reports the span.
public sealed record Fo4CameraShakeCall(double Time,string Text,float A,float B,float C);
/// <summary>The shake running at the scene time. <see cref="Strength"/> is what the distance rule gave, <see cref="Applied"/>
/// the factor the angles were multiplied by (strength x fade x the user's scale, 0 when shake is off). Angles are the ones
/// applied, in degrees, about the camera's right (pitch), forward (roll) and up (yaw) axes.</summary>
public sealed record Fo4ActiveCameraShake(Fo4CameraShakeCall Call,double Started,double Elapsed,float TimeLeft,float Strength,float Fade,float Applied,Vector3 AnglesDegrees);

public static class Fo4CameraShake
{
    public const float DefaultTime=1.25f,FadeTime=.25f,MultMin=0;
    public const string NifPath=@"meshes\actors\character\camerashake.nif";
    /// <summary>Reads a CameraShake annotation. The first number may hold a dot (CameraShake.1.2,0.4,0.1), so the
    /// argument is split on commas only. False for other annotations and for a bare CameraShake.</summary>
    public static bool TryParse(string annotation,out float a,out float b,out float c)
    {
        a=0;b=0;c=1;string text=annotation.Trim();int dot=text.IndexOf('.');
        if(dot<0||!text[..dot].Equals("CameraShake",StringComparison.OrdinalIgnoreCase))return false;
        string argument=text[(dot+1)..];if(argument.Trim().Length==0)return false;
        var parts=argument.Split(',');
        a=Atof(parts[0]);if(parts.Length>1)b=Atof(parts[1]);if(parts.Length>2)c=Atof(parts[2]);
        return true;
    }
    /// <summary>ShakeCamera 0x82DBE0: false when nothing happens (a not above 0, or the camera at or beyond start + delta).</summary>
    public static bool TryStart(float a,float b,float c,float distance,out float strength,out float timer)
    {
        strength=0;timer=0;
        if(!(a>0))return false;
        float start=Math.Max(2000*a,300),delta=2500*a;
        if(c!=1){start*=c;delta*=c;}
        if(distance>=start+delta)return false;
        if(distance>start)a*=1-(distance-start)/delta;
        strength=Math.Clamp(a,MultMin,1);timer=b>0?b:DefaultTime;
        return true;
    }
    /// <summary>The fade of the last 0.25 s: time left / 0.25, 1 before that, 0 once the time is up.</summary>
    public static float Fade(float timeLeft)=>timeLeft<=0?0:timeLeft<FadeTime?timeLeft/FadeTime:1;
    // C atof: the longest leading number, 0 when there is none.
    static float Atof(string s)
    {
        s=s.Trim();int end=0;
        if(end<s.Length&&(s[end]=='+'||s[end]=='-'))end++;
        while(end<s.Length&&char.IsAsciiDigit(s[end]))end++;
        if(end<s.Length&&s[end]=='.'){end++;while(end<s.Length&&char.IsAsciiDigit(s[end]))end++;}
        return float.TryParse(s.AsSpan(0,end),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float v)?v:0;
    }
    /// <summary>A rotation from XYZ Euler angles in radians, composed the way <see cref="NifAnimation"/> applies a NIF's XYZ
    /// rotation keys: CreateRotationX * CreateRotationY * CreateRotationZ, row-vector matrices.</summary>
    public static Matrix4x4 FromEuler(Vector3 e)=>Matrix4x4.CreateRotationX(e.X)*Matrix4x4.CreateRotationY(e.Y)*Matrix4x4.CreateRotationZ(e.Z);
    /// <summary>The inverse of <see cref="FromEuler"/> for angles inside +-90 degrees about Y.</summary>
    public static Vector3 ToEuler(Matrix4x4 m)=>new(MathF.Atan2(m.M23,m.M33),MathF.Asin(Math.Clamp(-m.M13,-1f,1f)),MathF.Atan2(m.M12,m.M11));
}

/// <summary>The shake signal: the NiTransformController of CameraShake.nif (vanilla: one node, start 0, stop 3.3333 s,
/// looping, 101 quadratic XYZ Euler keys per axis, about +-2 degrees, all zero at the first key).</summary>
sealed class Fo4CameraShakeSignal
{
    readonly NiTransformController controller;readonly object? data,interpolator;
    public readonly string Node;public readonly double Start,Stop;
    Fo4CameraShakeSignal(NiTransformController controller,object? interpolator,object? data,string node){this.controller=controller;this.interpolator=interpolator;this.data=data;Node=node;Start=controller.StartTime;Stop=controller.StopTime;}
    public static Fo4CameraShakeSignal? Load(Assets assets,out string note)
    {
        if(!assets.Exists(Fo4CameraShake.NifPath)){note=$"{Fo4CameraShake.NifPath} is not in the loaded files, so camera shake has no signal";return null;}
        try{
            var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(Fo4CameraShake.NifPath));var animation=new NifAnimation(nif);
            var controller=nif.Blocks.OfType<NiTransformController>().FirstOrDefault();
            if(controller==null){note=$"{Fo4CameraShake.NifPath} has no NiTransformController, so camera shake has no signal";return null;}
            var interpolator=animation.Block(NifAnimation.Get(controller,"Interpolator"));var data=animation.Block(NifAnimation.Get(interpolator,"Data"));
            string node=NifAnimation.Get(animation.Block(controller.Target),"Name")?.ToString()??"";
            var signal=new Fo4CameraShakeSignal(controller,interpolator,data,node);
            note=FormattableString.Invariant($"shake signal: {Fo4CameraShake.NifPath} node {node}, {signal.Start:0.###} to {signal.Stop:0.####} s");
            return signal;
        }catch(Exception ex){note=$"{Fo4CameraShake.NifPath} could not be read: {ex.Message}";return null;}
    }
    // The node's local rotation at a controller time, as NifAnimation.ApplyTransform builds it.
    Matrix4x4 Rotation(double time)
    {
        var xyz=NifAnimation.Items(NifAnimation.Get(data,"XYZRotations"));
        if(xyz.Length==3)return Fo4CameraShake.FromEuler(new(NifAnimation.Number(NifAnimation.Sample(xyz[0],time)),NifAnimation.Number(NifAnimation.Sample(xyz[1],time)),NifAnimation.Number(NifAnimation.Sample(xyz[2],time))));
        // A replacer with quaternion keys: NiflySharp holds w,x,y,z in X,Y,Z,W (see NifAnimation.ApplyTransform).
        var q=NifAnimation.SampleKeys(NifAnimation.Items(NifAnimation.Get(data,"QuaternionKeys")),time)??NifAnimation.Get(NifAnimation.Get(interpolator,"Transform"),"Rotation");
        if(q is Quaternion r&&r.X>-1e30f&&r.LengthSquared()>.01f)return Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(new Quaternion(r.Y,r.Z,r.W,r.X)));
        return Matrix4x4.Identity;
    }
    /// <summary>Euler angles in radians of R(t) x inverse(R(start)) at <paramref name="elapsed"/> seconds of signal time.
    /// In the game's column-vector form that product is rot(t) * inverse(rot(start)); in this tool's row-vector form it is
    /// inverse(R(start)) * R(t). The vanilla first key is zero, so both orders give the same angles.</summary>
    public Vector3 Euler(double elapsed)
    {
        double time=NifAnimation.ControllerTime(controller,elapsed);
        Matrix4x4.Invert(Rotation(Start),out var inverse);
        return Fo4CameraShake.ToEuler(inverse*Rotation(time));
    }
}

public sealed partial class Scene
{
    bool cameraShakeEnabled=true;float cameraShakeScale=1;
    /// <summary>Applies CameraShake annotations to the first person camera. On by default.</summary>
    public bool CameraShakeEnabled{get=>cameraShakeEnabled;set{cameraShakeEnabled=value;view.UpdateRequired=true;view.Invalidate();}}
    /// <summary>Multiplies the shake strength (default 1; 0 to 4), for a gentler or stronger look than the game's.</summary>
    public float CameraShakeScale{get=>cameraShakeScale;set{cameraShakeScale=Math.Clamp(float.IsFinite(value)?value:1,0,4);view.UpdateRequired=true;view.Invalidate();}}
    /// <summary>The clip plays as a loop, so a shake or animated camera span that starts near the end still runs after the
    /// wrap. Set by the window from its Loop box.</summary>
    public bool ClipLoops{get;set;}=true;
    /// <summary>The shake running at the scene time, or null.</summary>
    public Fo4ActiveCameraShake? ActiveCameraShake{get;private set;}
    /// <summary>One line on the camera shake at the scene time ("" when the clip has no CameraShake annotation).</summary>
    public string CameraShakeStatus{get;private set;}="";
    /// <summary>The scene time is inside a StartAnimatedCamera span, where the game leaves first person.</summary>
    public bool AnimatedCameraSpanActive{get;private set;}
    /// <summary>The node the game's animated camera follows in the current span, or "".</summary>
    public string AnimatedCameraSpanNode{get;private set;}="";
    /// <summary>One line on the animated camera span at the scene time, or "".</summary>
    public string AnimatedCameraSpanStatus{get;private set;}="";
    /// <summary>The short text for the Camera tab: the running shake and the animated camera span, or "".</summary>
    public string CameraEventNote{get;private set;}="";
    /// <summary>Raised from the frame update when <see cref="CameraEventNote"/> changes.</summary>
    public event Action? CameraEventNoteChanged;
    /// <summary>The first-person camera's view direction before the shake, on the last frame it was applied.</summary>
    public System.Numerics.Vector3? FirstPersonCameraUnshakenForward{get;private set;}
    Fo4CameraShakeSignal? shakeSignal;long shakeSignalRevision=long.MinValue;string shakeSignalNote="";
    AnimationClip? cameraEventsClip;int cameraEventsCount=-1;
    readonly List<Fo4CameraShakeCall> shakeCalls=[];readonly List<(double Time,string Node,bool Start)> animatedCameraCalls=[];

    void ReadCameraEvents()
    {
        if(ReferenceEquals(cameraEventsClip,Clip)&&cameraEventsCount==(Clip?.Events.Count??-1))return;
        cameraEventsClip=Clip;cameraEventsCount=Clip?.Events.Count??-1;shakeCalls.Clear();animatedCameraCalls.Clear();
        if(Clip==null)return;
        foreach(var e in Clip.Events.OrderBy(e=>e.Time)){
            if(Fo4CameraShake.TryParse(e.Text,out float a,out float b,out float c)){shakeCalls.Add(new(e.Time,e.Text.Trim(),a,b,c));continue;}
            string text=e.Text.Trim();int dot=text.IndexOf('.');string name=dot<0?text:text[..dot];
            // StartAnimatedCameraDelta acts only while an animated camera already runs, so from first person it does nothing.
            if(name.Equals("StartAnimatedCamera",StringComparison.OrdinalIgnoreCase))animatedCameraCalls.Add((e.Time,dot<0?"":text[(dot+1)..],true));
            else if(name.Equals("EndAnimatedCamera",StringComparison.OrdinalIgnoreCase))animatedCameraCalls.Add((e.Time,"",false));
        }
    }
    // When an item that happened at clip time t counts at the scene time: t itself when it is not later, and in a looping
    // clip t minus one clip length too (the previous pass). The latest such moment wins. Pure function of the time, so a
    // jump and a step to the same time agree. Annotation times are not exact (an annotation at 0 reads a hair above it),
    // so an item counts from a tenth of a millisecond before its time.
    const double AnnotationSlack=1e-4;
    double? Occurrence(double at,double time)
    {
        if(at<=time+AnnotationSlack)return at;
        if(ClipLoops&&Clip is {Duration:>0} clip&&at-clip.Duration<=time+AnnotationSlack)return at-clip.Duration;
        return null;
    }
    /// <summary>Works out the shake and the animated camera span at the scene time and returns the shake rotation in the
    /// camera's own axes (X right, Y forward, Z up; row-vector form), identity when no shake applies.</summary>
    Matrix4x4 UpdateCameraEvents(float distance)
    {
        ReadCameraEvents();
        // Animated camera span.
        (double At,string Node,bool Start)? lastCall=null;
        foreach(var call in animatedCameraCalls)if(Occurrence(call.Time,Time) is double at&&(lastCall==null||at>=lastCall.Value.At))lastCall=(at,call.Node,call.Start);
        AnimatedCameraSpanActive=lastCall is {Start:true};AnimatedCameraSpanNode=AnimatedCameraSpanActive?lastCall!.Value.Node:"";
        if(AnimatedCameraSpanActive){
            double start=lastCall!.Value.At;bool previousPass=start<0;if(previousPass)start+=Clip!.Duration;string node=AnimatedCameraSpanNode.Length>0?AnimatedCameraSpanNode:"(no node named)";
            var end=animatedCameraCalls.Where(c=>!c.Start).Select(c=>c.Time).Where(t=>t>Time+AnnotationSlack).DefaultIfEmpty(double.NaN).Min();
            AnimatedCameraSpanStatus=FormattableString.Invariant($"The game switches to an animated third-person camera on {node} here: StartAnimatedCamera at {start:0.###} s{(previousPass?" on the previous pass of the loop":"")}, {(double.IsNaN(end)?"no EndAnimatedCamera after it in the clip":$"until EndAnimatedCamera at {end:0.###} s")}. The previewer keeps the first person view.");
        }else AnimatedCameraSpanStatus="";
        // Camera shake: the latest call that takes replaces the one before.
        Fo4CameraShakeCall? latest=null;double started=0;float strength=0,timer=0;
        foreach(var call in shakeCalls){
            if(Occurrence(call.Time,Time) is not double at||!Fo4CameraShake.TryStart(call.A,call.B,call.C,distance,out float s,out float t))continue;
            if(latest==null||at>=started){latest=call;started=at;strength=s;timer=t;}
        }
        ActiveCameraShake=null;var rotation=Matrix4x4.Identity;
        if(shakeCalls.Count==0)CameraShakeStatus="";
        else if(latest==null)CameraShakeStatus=FormattableString.Invariant($"camera shake: none running ({shakeCalls.Count} CameraShake annotation(s) in the clip, camera {distance:0.#} from the actor)");
        else{
            double elapsed=Math.Max(0,Time-started);float left=(float)(timer-elapsed);
            if(left<=0)CameraShakeStatus=FormattableString.Invariant($"camera shake: {latest.Text} at {latest.Time:0.###} s ended at {started+timer:0.###} s");
            else{
                if(assets.Revision!=shakeSignalRevision){shakeSignal=Fo4CameraShakeSignal.Load(assets,out shakeSignalNote);shakeSignalRevision=assets.Revision;}
                float fade=Fo4CameraShake.Fade(left),applied=cameraShakeEnabled?strength*fade*cameraShakeScale:0;
                // Signal time is the time since the shake started. In game it is a global clock the event does not restart;
                // a previewer that scrubs needs the same picture for the same clip time, so the shake starts at signal time 0.
                var euler=shakeSignal?.Euler(elapsed)??Vector3.Zero;var scaled=euler*applied;
                ActiveCameraShake=new(latest,started,elapsed,left,strength,fade,applied,scaled*(180/MathF.PI));
                if(applied>0)rotation=Fo4CameraShake.FromEuler(scaled);
                var d=ActiveCameraShake.AnglesDegrees;
                CameraShakeStatus=FormattableString.Invariant($"camera shake: {latest.Text} at {latest.Time:0.###} s, strength {strength:0.###} at distance {distance:0.#}, {left:0.###} s left, fade {fade:0.###}, ")
                    +(cameraShakeEnabled?FormattableString.Invariant($"scale {cameraShakeScale:0.##}: applied {applied:0.###}, pitch {d.X:0.###}, roll {d.Y:0.###}, yaw {d.Z:0.###} degrees"):"not applied (Camera shake is off)")
                    +(shakeSignal==null?"; "+shakeSignalNote:"");
            }
        }
        string note=string.Join("\n",new[]{ActiveCameraShake is {} shake?FormattableString.Invariant($"Camera shake from {shake.Call.Text}: strength {shake.Strength:0.##}, {Math.Round(shake.TimeLeft/.05)*.05:0.00} s left")+(cameraShakeEnabled?"":" (off)")+(shakeSignal==null?". "+shakeSignalNote:"."):"",AnimatedCameraSpanStatus}.Where(s=>s.Length>0));
        if(note!=CameraEventNote){CameraEventNote=note;CameraEventNoteChanged?.Invoke();}
        return rotation;
    }
}
