using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using FO4_Base_Library;

namespace FO4Preview;
public sealed record Annotation(double Time,string Text,int Track);
// Clip time against playback time for one clip. MCO binds every attack clip's playbackSpeed to the MCO_AttackSpeed
// graph variable (checked in the MCO behavior files), and each PIE.@SGVF|MCO_AttackSpeed|x annotation sets it, so
// the clip runs at x from that annotation until the next one. The value at the start is whatever the previous clip
// left (MCO resets it to 1 only outside attacks).
public sealed class SpeedMap
{
    // Breakpoints: clip time, the playback time it is reached at, and the speed from there on.
    public readonly List<(double Clip,double Play,double Speed)> Points=[];
    public SpeedMap(IEnumerable<(double Time,double Value)> changes,double startSpeed=1,double duration=double.PositiveInfinity)
    {
        Points.Add((0,0,startSpeed));
        foreach(var (time,value) in changes.OrderBy(c=>c.Time)){
            if(time>duration+1e-9)break;
            var last=Points[^1];double at=Math.Max(time,last.Clip);
            if(at-last.Clip<1e-9)Points[^1]=(last.Clip,last.Play,value);
            else Points.Add((at,last.Play+(at-last.Clip)/last.Speed,value));
        }
    }
    public double StartSpeed=>Points[0].Speed;
    public bool Uniform=>Points.All(p=>Math.Abs(p.Speed-1)<1e-9);
    public double ToPlay(double clip){var p=Points[0];foreach(var q in Points){if(q.Clip<=clip+1e-12)p=q;else break;}return p.Play+(clip-p.Clip)/p.Speed;}
    public double ToClip(double play){var p=Points[0];foreach(var q in Points){if(q.Play<=play+1e-12)p=q;else break;}return p.Clip+(play-p.Play)*p.Speed;}
    public double SpeedAt(double clip){double speed=Points[0].Speed;foreach(var q in Points){if(q.Clip<=clip+1e-12)speed=q.Speed;else break;}return speed;}
    public string Describe()=>string.Join(", ",Points.Select(p=>FormattableString.Invariant($"{p.Speed:0.00}x from {p.Clip:0.000} s")));
}
// One clip on a timeline. Start and Length are in playback time; Speed maps the clip's own time to playback time.
// BasePosition and BaseYaw are where the actor stands when the clip starts: the root motion accumulated by every clip
// before it. HandOver is the clip time at which the next clip takes over (an MCO window annotation, or the clip's
// end); Window names the annotation used, null when the clip plays to its end.
public sealed record ClipSegment(string Name,AnimationClip Clip,double Start,double Length,SpeedMap Speed,Vector3 BasePosition,float BaseYaw,double HandOver,string? Window=null)
{
    // What sets this clip's speed ("MCO_AttackSpeed", or BFCO's pair for a BFCO clip) and the changes in clip time.
    public string SpeedVariable {get;init;}="MCO_AttackSpeed";
    public IReadOnlyList<(double Time,double Value)> Changes {get;init;}=[];
    public double Local(double queueTime){double u=Math.Clamp(queueTime-Start,0,Length);return Math.Min(Clip.Duration,Speed.ToClip(u));}
    // Clip time after the hand-over, while this clip keeps playing under the next one's blend; holds the last frame.
    public double Continued(double queueTime){double u=Math.Max(0,queueTime-Start);return Math.Min(Clip.Duration,Speed.ToClip(u));}
    public double Global(double clipTime)=>Start+Speed.ToPlay(clipTime);
}
public sealed class AnimationClip
{
    public byte[] Bytes=[];
    public double Duration;
    public int Frames,Tracks;
    // The hkaAnimation subclass the clip was stored as (hkaSplineCompressedAnimation, hkaInterleavedUncompressedAnimation, ...).
    public string AnimationClass="";
    public int FloatTracks;
    // Seconds between stored frames as the file states it (spline clips only state it). Playback does not use it: Havok
    // maps time to a frame as time/Duration*(Frames-1), so a clip whose Duration was edited plays faster or slower over
    // the same frames. Fps follows that rule.
    public double FrameDuration;
    public double Fps=>Frames>1&&Duration>0?(Frames-1)/Duration:FrameDuration>0?1/FrameDuration:0;
    // From the clip's hkaAnimationBinding. SkeletonName is originalSkeletonName, the hkaSkeleton the clip was exported
    // for. TrackToBone maps each transform track to a bone index of that skeleton; empty means track i is bone i.
    public bool HasBinding;
    public string SkeletonName="";
    public int[] TrackToBone=[],FloatTrackToSlot=[];
    // The highest skeleton bone index the clip writes. A skeleton with fewer bones is not the clip's skeleton.
    public int MaxBone=>TrackToBone.Length>0?TrackToBone.Max():Tracks-1;
    // hkaAnimationBinding::BlendHint: 0 NORMAL, 1 ADDITIVE_DEPRECATED, 2 ADDITIVE. An additive clip stores offsets to
    // lay over another pose, not a pose of its own.
    public int BlendHint;
    public bool Additive=>BlendHint!=0;
    // Where Translation and Rotation came from: "reference frame" (the clip's hkaDefaultAnimatedReferenceFrame) or "none".
    public string MotionSource="none";
    public int MotionSamples;
    public Vector3 MotionUp=Vector3.UnitZ,MotionForward=Vector3.UnitY;
    // FO4 annotations sorted by what the scene does with them (see Fo4Anim.ReadEvents).
    public List<Fo4BoneCull> BoneCulls=[];
    public List<Fo4AnimObjectEvent> AnimObjects=[];
    public List<Fo4SoundEvent> Sounds=[];
    // CullWeapons hides the equipped weapon and UnCullWeapons shows it again; each entry is the state from that time.
    public List<(double Time,bool Culled)> WeaponCulls=[];
    // weaponFire and weaponAttach with their equip slot (0 when the annotation names none, 2 for a thrown grenade).
    public List<(double Time,int Slot)> WeaponFires=[],WeaponAttaches=[];
    // reloadComplete (the magazine is full again) and EjectShellCasing times.
    public List<double> ReloadCompletes=[],ShellEjects=[];
    public List<Fo4CameraEvent> CameraEvents=[];
    public HashSet<string> CulledBonesAt(double time)=>Fo4Anim.CulledBonesAt(BoneCulls,time);
    // Null when the clip has no CullWeapons or UnCullWeapons; before the first one the weapon is in the other state.
    public bool? WeaponCulledAt(double time)
    {
        if(WeaponCulls.Count==0)return null;
        bool state=!WeaponCulls[0].Culled;
        foreach(var e in WeaponCulls){if(e.Time<=time)state=e.Culled;else break;}
        return state;
    }
    public List<Annotation> Events=[];
    public List<(double Time,Vector3 Value)> Translation=[];
    public List<(double Time,float Value)> Rotation=[];
    // Speed changes inside a clip, in clip time. These came from Skyrim's MCO and BFCO annotations
    // (PIE.@SGVF|MCO_AttackSpeed|x). No FO4 clip carries them (0 of 101,916 annotations in the vanilla, DLC and mod
    // clips swept), so Load leaves both lists empty and a clip plays at its own speed. The lists and SpeedMap stay
    // because the queue and the window code are built on them.
    public List<(double Time,double Value)> SpeedChanges=[];
    public List<(double Time,double Value)> BfcoSpeedChanges=[];
    // weaponDraw puts the weapon in the hand and weaponSheathe takes it out; each entry is the state after that
    // annotation fires. FO4 uses them in a handful of scene and kill-move clips only (13 and 1 clips in vanilla);
    // its WPNEquip and WPNUnequip clips carry neither, and FO4 shows no holstered weapon.
    public List<(double Time,bool Sheathed)> WeaponEvents=[];
    // Set on a timeline: the clips it plays in order. Events, weapon events and Duration are then in playback time.
    public List<ClipSegment>? Segments;
    // True for a queue the user built; false for a single clip played through its speed map.
    public bool Queued;
    // Seconds over which a queued clip's pose blends in from the last pose of the clip before it.
    public double BlendTime;
    public int SegmentIndex(double time){var list=Segments!;int index=0;for(int i=1;i<list.Count;i++){if(list[i].Start<=time+1e-9)index=i;else break;}return index;}
    // Clip time of the first annotation with this name (case and padding ignored), or null.
    public double? AnnotationTime(string name)=>Events.FirstOrDefault(e=>e.Text.Trim().Equals(name,StringComparison.OrdinalIgnoreCase))?.Time;
    // Every distinct time an annotation with this name sits at, earliest first.
    public List<double> AnnotationTimes(string name)=>WindowTimes(Events,name);
    public static List<double> WindowTimes(IEnumerable<Annotation> events,string name)
    {
        var times=new List<double>();
        foreach(var e in events.Where(e=>e.Text.Trim().Equals(name,StringComparison.OrdinalIgnoreCase)).OrderBy(e=>e.Time))
            if(times.Count==0||e.Time-times[^1]>1e-6)times.Add(e.Time);
        return times;
    }
    // Plays the clips one after another. Each clip's root motion starts from where the previous clip left the
    // actor, turned by the yaw accumulated so far, so travel and turns carry through the whole queue. With a window
    // choice (the light or the power window; a BFCO clip uses BFCO_NextWinStart or BFCO_NextPowerWinStart, see
    // Bfco.Window) every clip but the last hands over at that annotation, as a combo does when the next attack is
    // pressed in time; the clip's later annotations then never fire.
    // Each clip starts at the speed the previous clip had reached at its hand-over: MCO only resets MCO_AttackSpeed
    // to 1 outside the attack states, so it carries from one combo attack into the next until the clip sets its own.
    // windowPicks chooses, per clip, which occurrence of the window annotation hands over (0 = the first); a clip with
    // several MCO_WinOpen annotations can then hand over at a later one.
    public static AnimationClip Queue(IReadOnlyList<(string Name,AnimationClip Clip)> items,double blendTime,string? window=null,bool queued=true,IReadOnlyList<int>? windowPicks=null)
    {
        var queue=new AnimationClip{Segments=[],BlendTime=Math.Max(0,blendTime),Queued=queued};
        double start=0,carried=1,carriedBfco=1;Vector3 position=Vector3.Zero;float yaw=0;
        for(int index=0;index<items.Count;index++){
            var (name,clip)=items[index];
            // A BFCO clip plays at BFCO_AttackSpeed, or at MCO_AttackSpeed while that is 1. MCO_AttackSpeed carries into
            // the next clip. BFCO_AttackSpeed starts again at 1, except in a hold loop, its outro and the charge clips,
            // which the graph enters without that reset. Hold loops and NPC clips are not bound and play at 1x, though
            // their annotations still set the variables for the clip after them.
            bool bfco=Bfco.IsClip(name,clip.Events),unbound=Bfco.IsUnbound(name);
            double startBfco=bfco&&Bfco.KeepsBfcoSpeed(name)?carriedBfco:1;
            var changes=EffectiveSpeedChanges(name,clip,carried,startBfco);
            var speed=new SpeedMap(changes,unbound?1:bfco?Bfco.Effective(carried,startBfco):carried,clip.Duration);
            double? opens=null;string? used=null;
            if(window!=null&&index<items.Count-1&&Bfco.Window(name,clip.Events,window) is {Annotation:{} annotation,Times:{Count:>0} times}){used=annotation;opens=times[Math.Clamp(windowPicks!=null&&index<windowPicks.Count?windowPicks[index]:0,0,times.Count-1)];}
            // A damaged file can report a negative duration; Math.Clamp throws when its maximum is below its minimum.
            double handOver=Math.Clamp(opens??clip.Duration,0,Math.Max(0,clip.Duration));
            double length=speed.ToPlay(handOver);
            if(bfco){carriedBfco=Bfco.BfcoSpeedAt(clip,startBfco,handOver);carried=Bfco.McoSpeedAt(clip,carried,handOver);}else{carried=speed.SpeedAt(handOver);carriedBfco=1;}
            var segment=new ClipSegment(name,clip,start,length,speed,position,yaw,handOver,used){SpeedVariable=bfco?"BFCO_AttackSpeed / MCO_AttackSpeed":"MCO_AttackSpeed",Changes=changes};queue.Segments.Add(segment);
            foreach(var e in clip.Events)if(opens==null||e.Time<=handOver+1e-9)queue.Events.Add(new(segment.Global(e.Time),e.Text,e.Track));
            foreach(var e in clip.WeaponEvents)if(opens==null||e.Time<=handOver+1e-9)queue.WeaponEvents.Add((segment.Global(e.Time),e.Sheathed));
            var end=clip.Motion(handOver);
            position+=Vector3.Transform(end.Position,Matrix4x4.CreateRotationZ(yaw));yaw+=end.Yaw;
            start+=segment.Length;queue.Frames+=clip.Frames;queue.Tracks=Math.Max(queue.Tracks,clip.Tracks);
        }
        queue.Duration=start;queue.Events=queue.Events.OrderBy(e=>e.Time).ToList();queue.WeaponEvents=queue.WeaponEvents.OrderBy(e=>e.Time).ToList();
        if(items.Count>0)queue.Bytes=items[0].Clip.Bytes;
        foreach(var segment in queue.Segments)queue.SpeedChanges.AddRange(segment.Changes.Where(c=>c.Time<=segment.HandOver+1e-9).Select(c=>(segment.Global(c.Time),c.Value)));
        return queue;
    }
    // A single clip on its own: the clip itself when it never changes speed, otherwise a one-clip timeline so that
    // pose, root motion, annotations and effects all run on playback time.
    public static AnimationClip Timeline(string name,AnimationClip clip)=>EffectiveSpeedChanges(name,clip,1).All(c=>Math.Abs(c.Value-1)<1e-9)?clip:Queue([(name,clip)],0,null,queued:false);
    // The speed changes that apply to a clip, in clip time: MCO_AttackSpeed for an MCO clip, BFCO's rule for a BFCO
    // clip (carriedMco and startBfco are the two variables when the clip starts), none for a BFCO clip with no speed
    // binding.
    public static List<(double Time,double Value)> EffectiveSpeedChanges(string name,AnimationClip clip,double carriedMco=1,double startBfco=1)
        =>!Bfco.IsClip(name,clip.Events)?clip.SpeedChanges:Bfco.IsUnbound(name)?[]:Bfco.SpeedChanges(clip,carriedMco,startBfco);
    public static List<(double Time,bool Sheathed)> ReadWeaponEvents(IEnumerable<Annotation> events)=>events.OrderBy(e=>e.Time)
        .Select(e=>(e.Time,Name:e.Text.Trim())).Where(e=>e.Name.Equals("weaponDraw",StringComparison.OrdinalIgnoreCase)||e.Name.Equals("weaponSheathe",StringComparison.OrdinalIgnoreCase))
        .Select(e=>(e.Time,e.Name.Equals("weaponSheathe",StringComparison.OrdinalIgnoreCase))).ToList();
    // Null when the clip has neither annotation. Before the first one the weapon is in the opposite state:
    // an equip clip starts sheathed, an unequip clip starts drawn.
    public bool? WeaponSheathedAt(double time)
    {
        if(WeaponEvents.Count==0)return null;
        bool state=!WeaponEvents[0].Sheathed;
        foreach(var e in WeaponEvents){if(e.Time<=time)state=e.Sheathed;else break;}
        return state;
    }
    // Every PIE.@SGVF|<variable>|value annotation with a positive value, in time order.
    public static List<(double Time,double Value)> ReadSpeedChanges(IEnumerable<Annotation> events,string variable="MCO_AttackSpeed")
    {
        var list=new List<(double Time,double Value)>();
        foreach(var e in events.OrderBy(e=>e.Time)){
            var parts=e.Text.Split('|');
            if(parts.Length<3||!parts[0].Trim().EndsWith("@SGVF",StringComparison.OrdinalIgnoreCase)||!parts[1].Trim().Equals(variable,StringComparison.OrdinalIgnoreCase))continue;
            if(!double.TryParse(parts[2].Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out var value)||!double.IsFinite(value)||value<=0)continue;
            list.Add((e.Time,value));
        }
        return list;
    }
    public static AnimationClip Load(byte[] bytes)=>Load(bytes,out _);
    // decoded is the engine's decompressed animation (every track of every frame), for callers that check the samples.
    public static AnimationClip Load(byte[] bytes,out HkxAnimacionDescomprimida_Class decoded)
    {
        // Binary tagfiles are converted to an equivalent packfile first; Bytes keeps the converted form so pose import sees one format.
        bytes=HkxTagfile.EnsurePackfile(bytes);
        var pack=HkxPackfileParser_Class.Parse(bytes);
        var graph=HkxObjectGraphParser_Class.BuildGraph(pack);
        var anim=graph.Animaciones().FirstOrDefault();
        if(anim==null){
            if(graph.AnimacionesFallidas.Count>0)throw new InvalidDataException("Animation did not decode: "+string.Join("; ",graph.AnimacionesFallidas));
            var declared=graph.AnimacionesDeclaradas([]).Select(o=>o.ClassName).Distinct().ToList();
            if(declared.Count>0)throw new NotSupportedException("Unsupported animation class "+string.Join(", ",declared)+".");
            throw new InvalidDataException("No animation in this HKX. Select an animation clip, not a skeleton or a behavior graph.");
        }
        decoded=anim;
        var clip=new AnimationClip {Bytes=bytes,Duration=anim.Animacion.Duration,Frames=anim.NumFrames,Tracks=anim.Animacion.NumberOfTransformTracks,
            FloatTracks=anim.Animacion.NumberOfFloatTracks,AnimationClass=anim.Animacion.Source?.ClassName??"",FrameDuration=anim.FrameDuration};
        if(anim.Binding is {} binding){
            clip.HasBinding=true;clip.SkeletonName=binding.OriginalSkeletonName??"";clip.BlendHint=binding.BlendHint;
            clip.TrackToBone=binding.TransformTrackToBoneIndices?.ToArray()??[];clip.FloatTrackToSlot=binding.FloatTrackToFloatSlotIndices?.ToArray()??[];
        }
        int track=0;
        foreach(var t in anim.Animacion.AnnotationTracks) {
            foreach(var e in t.Annotations)clip.Events.Add(new(e.Time,e.Text ?? "",track));
            track++;
        }
        clip.Events=clip.Events.OrderBy(e=>e.Time).ToList();
        Fo4Anim.ReadRootMotion(graph,anim,clip);
        Fo4Anim.ReadEvents(clip);
        return clip;
    }
    static bool Try(string s,out float v) => float.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out v) && float.IsFinite(v);
    public (Vector3 Position,float Yaw) Motion(double time)
    {
        if(Segments is {Count:>0} list){
            var segment=list[SegmentIndex(time)];var local=segment.Clip.Motion(segment.Local(time));
            return (segment.BasePosition+Vector3.Transform(local.Position,Matrix4x4.CreateRotationZ(segment.BaseYaw)),segment.BaseYaw+local.Yaw);
        }
        // Samples are in time order, so the pair around a time is found by halving. Before the first sample the motion
        // runs from zero at time 0; at or after the last it holds the last value.
        Vector3 pos=Vector3.Zero;float yaw=0;
        int ti=FirstAfter(Translation,time);
        if(ti>=Translation.Count){if(Translation.Count>0)pos=Translation[^1].Value;}
        else{var next=Translation[ti];var prev=ti==0?(0d,Vector3.Zero):Translation[ti-1];pos=Vector3.Lerp(prev.Item2,next.Value,(float)Math.Clamp((time-prev.Item1)/Math.Max(1e-9,next.Time-prev.Item1),0,1));}
        int ri=FirstAfter(Rotation,time);
        if(ri>=Rotation.Count){if(Rotation.Count>0)yaw=Rotation[^1].Value;}
        else{var next=Rotation[ri];var prev=ri==0?(0d,0f):Rotation[ri-1];var q=Quaternion.Slerp(Quaternion.CreateFromAxisAngle(Vector3.UnitZ,prev.Item2),Quaternion.CreateFromAxisAngle(Vector3.UnitZ,next.Value),(float)Math.Clamp((time-prev.Item1)/Math.Max(1e-9,next.Time-prev.Item1),0,1));yaw=2*MathF.Atan2(q.Z,q.W);}
        return(pos,yaw);
    }
    // Index of the first sample later than the time, or the count when there is none.
    static int FirstAfter<T>(List<(double Time,T Value)> samples,double time)
    {
        int low=0,high=samples.Count;
        while(low<high){int mid=(low+high)>>1;if(time>=samples[mid].Time)low=mid+1;else high=mid;}
        return low;
    }
}

// Source-frame stepping, playback time, and presentation frequency are separate quantities.
public sealed class PlaybackClock
{
    readonly Func<double> wallTime;double anchorTime,anchorWall;double speed=1;
    public PlaybackClock(Func<double>? timeSource=null){var watch=Stopwatch.StartNew();wallTime=timeSource??(()=>watch.Elapsed.TotalSeconds);}
    public bool Playing {get;private set;}
    public bool Loop {get;set;}=true;
    public double Duration {get;set;}=1;
    public double SourceFps {get;set;}=30;
    public double Speed {get=>speed;set {var t=Absolute;anchorTime=t;anchorWall=wallTime();speed=Math.Clamp(value,0.05,4);}}
    public double Absolute => anchorTime+(Playing?(wallTime()-anchorWall)*speed:0);
    public double Time => !Playing&&anchorTime==Duration?Duration:Normalize(Absolute,Duration,Loop);
    public static double Normalize(double absolute,double duration,bool loop) => duration<=0?0:loop?((absolute%duration)+duration)%duration:Math.Clamp(absolute,0,duration);
    public void Play() {if(Playing)return;anchorWall=wallTime();Playing=true;}
    public void Pause() {anchorTime=Absolute;Playing=false;}
    public void Seek(double seconds) {anchorTime=Math.Clamp(seconds,0,Duration);anchorWall=wallTime();}
    public void Step(int frames) {Pause();Seek(Time+frames/SourceFps);}
}
