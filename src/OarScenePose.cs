using FO4_Base_Library;

namespace FO4Preview;

// Layered posing for the scene: one pose made from the bound clip and a second clip.
//   1. Open Animation Replacer's partial body track filter: the replacement ("donor") sampled onto the filtered bones
//      over the original clip, which keeps the rest of the body (Hooks.cpp:12929-13188).
//   2. Its full body blend: the original pose, frozen at the swap, fading into the replacement (Hooks.cpp:11285-11346).
//   3. An additive clip laid over a base clip, which the scene could not do before.
// Poses here are the engine's: per bone, the offset from the skeleton's own local transform, keyed by bone name. Two
// poses of the same skeleton can therefore be mixed bone by bone.
public sealed partial class Scene
{
    /// <summary>A track filter to lay over the bound clip. Donor is the replacement clip.</summary>
    public sealed class OarOverlay
    {
        public AnimationClip Donor=null!;
        public string Name="";
        public OarTrackFilter Filter=null!;
        public OarBlendCurve Curve=OarBlendCurve.Quadratic;
        /// <summary>The host clip loops in the behavior graph: the donor follows its time and wraps. Otherwise the donor
        /// plays once from the start of the play and holds its last frame (Hooks.cpp:12452-12639).</summary>
        public bool HostLoops;
        /// <summary>Length of the host clip, for syncToSourceCycle.</summary>
        public double HostDuration;
    }
    HkxPoseImportSession? oarDonor,oarBlendFrom,oarBase;
    OarOverlay? oarOverlay;AnimationClip? oarBaseClip;
    HashSet<string> oarBones=new(StringComparer.OrdinalIgnoreCase),oarFrozen=new(StringComparer.OrdinalIgnoreCase),oarRoots=new(StringComparer.OrdinalIgnoreCase);
    List<string> oarMissing=[];int oarWanted;
    Poses_class? oarFrozenPose,oarBlendSnapshot;
    double oarBlendTime;OarBlendCurve oarBlendCurve;
    bool oarInside;
    bool OarLayered=>oarDonor!=null||oarBlendFrom!=null||oarBase!=null;
    /// <summary>Takes every layer off. BindClip calls this, so a new clip starts plain.</summary>
    public void OarClear()
    {
        oarDonor=oarBlendFrom=oarBase=null;oarOverlay=null;oarBaseClip=null;oarFrozenPose=oarBlendSnapshot=null;oarBones.Clear();oarFrozen.Clear();oarRoots.Clear();oarMissing=[];oarWanted=0;oarBlendTime=0;
    }
    HkxPoseImportSession? OarSession(AnimationClip clip,string name)
    {
        if(!Skeleton.HasSkeleton)return null;
        try{return HkxPoseImportSession.Create(assets.Exists(SkeletonHkx)?assets.Read(SkeletonHkx):null,clip.Bytes,Skeleton,name,SkeletonHkx);}
        catch(Exception ex){Diagnostics.Add($"Animation binding ({name}): {ex.Message}");return null;}
    }
    // Bones a session has a track for and the skeleton has a bone for. The list is a private field of the engine's
    // session, read the way Scene.NoteClipTracks reads it.
    static HashSet<string> OarTracked(HkxPoseImportSession session)
    {
        var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(typeof(HkxPoseImportSession).GetField("_tracks",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)?.GetValue(session) is not System.Collections.IEnumerable tracks)return set;
        foreach(object? track in tracks){
            if(track==null)continue;var type=track.GetType();
            if(type.GetProperty("LiveBone")?.GetValue(track)!=null&&type.GetProperty("BoneName")?.GetValue(track) is string name)set.Add(name);
        }
        return set;
    }
    /// <summary>The bones a track filter drives on a skeleton, as ResolveForChar works them out (Hooks.cpp:1891-2012): the
    /// named bones with their children (every bone when none is named), minus the excluded bones with their children,
    /// minus the frozen bones with all of theirs. Names are matched without regard to case.</summary>
    public static (HashSet<string> Driven,HashSet<string> Frozen,List<string> Missing) OarFilterBones(OarTrackFilter filter,SkeletonInstance skeleton)
    {
        var all=skeleton.SkeletonDictionary;var missing=new List<string>();
        HashSet<string> Named(List<string> names,bool children)
        {
            var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string name in names){if(all.TryGetValue(name,out var bone))set.Add(bone.BoneName);else if(!missing.Contains(name,StringComparer.OrdinalIgnoreCase))missing.Add(name);}
            if(!children)return set;
            var queue=new Queue<HierarchiBone_class>(set.Select(n=>all[n]));
            while(queue.Count>0)foreach(var child in queue.Dequeue().Childrens)if(child.BoneName!=null&&set.Add(child.BoneName))queue.Enqueue(child);
            return set;
        }
        var driven=filter.Bones.Count==0?new HashSet<string>(all.Keys,StringComparer.OrdinalIgnoreCase):Named(filter.Bones,filter.IncludeChildren);
        var excluded=Named(filter.ExcludeBones,filter.ExcludeChildren);driven.ExceptWith(excluded);
        var frozen=Named(filter.FreezeBones,true);driven.ExceptWith(frozen);
        // With nativeIdlePlayback an excluded bone is held, not left alone (Hooks.cpp:2002-2012).
        if(filter.NativeIdlePlayback)frozen.UnionWith(excluded);
        return (driven,frozen,missing);
    }
    /// <summary>Lays a track filter over the bound clip. Call after BindClip. Returns what was bound, for the diagnostics.</summary>
    public string BindOarOverlay(OarOverlay overlay)
    {
        oarDonor=OarSession(overlay.Donor,overlay.Name);oarOverlay=overlay;oarFrozenPose=null;
        if(oarDonor==null){oarOverlay=null;return "The replacement could not be bound to this skeleton, so the track filter is not shown.";}
        var (driven,frozen,missing)=OarFilterBones(overlay.Filter,Skeleton);
        oarWanted=driven.Count;oarMissing=missing;oarFrozen=frozen;
        var tracked=OarTracked(oarDonor);
        // A filtered bone the donor has no track for is left to the original clip (Hooks.cpp:12935-12942). The plugin
        // never writes the Camera bone into the pose (Hooks.cpp:12947-12954, 13103).
        driven.IntersectWith(tracked);driven.RemoveWhere(b=>b.Equals("Camera",StringComparison.OrdinalIgnoreCase));
        oarBones=driven;
        // Chain roots: driven bones whose parent is not driven (Hooks.cpp:13111-13113).
        oarRoots=new(driven.Where(b=>Skeleton.SkeletonDictionary[b].Parent is not {} parent||!driven.Contains(parent.BoneName??"")),StringComparer.OrdinalIgnoreCase);
        // Weapon nodes follow a bone only when a clip drives it; the donor's bones count from now on.
        posedBones.UnionWith(driven);rigFrame++;
        return $"Track filter of {overlay.Name}: {oarWanted} bone(s) selected on this skeleton, {driven.Count} of them driven by the replacement's tracks, {frozen.Count} frozen"+(missing.Count>0?$"; not on this skeleton: {string.Join(", ",missing)}":"")+".";
    }
    /// <summary>Bones the bound track filter drives, bones it freezes, and the names it lists that the skeleton lacks.</summary>
    public (IReadOnlyCollection<string> Driven,IReadOnlyCollection<string> Frozen,IReadOnlyList<string> Missing,int Selected) OarOverlayBones=>(oarBones,oarFrozen,oarMissing,oarWanted);
    /// <summary>Full body replacement with a blend time: the original clip's pose at the swap fades into the bound
    /// (replacement) clip over that many seconds. Call after BindClip.</summary>
    public void BindOarBlendIn(AnimationClip original,double seconds,OarBlendCurve curve)
    {
        oarBlendFrom=seconds>0?OarSession(original,"Original clip"):null;oarBlendTime=seconds;oarBlendCurve=curve;oarBlendSnapshot=null;
    }
    /// <summary>The clip an additive clip is laid over, or null for none. An additive clip stores offsets, so alone it
    /// only shows those offsets against the bind pose; over a base clip it shows what the game shows. The base loops under
    /// the additive clip. Call after BindClip; a clip that is not additive ignores the base.</summary>
    public void BindBaseClip(AnimationClip? clip)
    {
        oarBaseClip=clip;oarBase=clip==null||Clip is not {Additive:true}?null:OarSession(clip,"Base clip");
    }
    public AnimationClip? BaseClip=>oarBase==null?null:oarBaseClip;
    /// <summary>EvaluateBlendCurve (Hooks.cpp:1280-1305): every curve runs from 0 at t = 0 to 1 at t = 1.</summary>
    public static float OarCurve(OarBlendCurve curve,float t)
    {
        if(t<=0)return 0;if(t>=1)return 1;
        return curve switch{
            OarBlendCurve.Linear=>t,
            OarBlendCurve.Cubic=>t<.5f?4*t*t*t:1-.5f*MathF.Pow(-2*t+2,3),
            OarBlendCurve.HermiteCubic=>t*t*(3-2*t),
            OarBlendCurve.Sinusoidal=>.5f*(1-MathF.Cos(t*MathF.PI)),
            OarBlendCurve.Exponential=>t<.5f?.5f*MathF.Pow(2,20*t-10):1-.5f*MathF.Pow(2,-20*t+10),
            _=>t<.5f?2*t*t:t*(4-2*t)-1};
    }
    /// <summary>Where the donor is and how strongly it applies at a host clip time (Hooks.cpp:12415-12639, 12102).</summary>
    public static (double DonorTime,float Weight) OarOverlayAt(OarOverlay overlay,double time)
    {
        var f=overlay.Filter;double length=overlay.Donor.Duration;
        float alpha=1;
        if(!overlay.HostLoops){
            // One play: fade in from the start, and fade out so that the fade ends on the donor's last frame, or starts
            // there with blendOutAtEnd. After that the overlay is off until the clip starts again.
            if(f.BlendInTime>0)alpha=OarCurve(overlay.Curve,(float)(time/f.BlendInTime));
            // A held frame (sampleFrame) has no end of its own, so only a donor that follows playback fades out (Hooks.cpp:14272-14281).
            if(f.SampleFrame<0){
                double start=f.BlendOutAtEnd?length:length-f.BlendOutTime;
                if(f.BlendOutTime>0&&time>=start)alpha=Math.Min(alpha,1-OarCurve(overlay.Curve,(float)((time-start)/f.BlendOutTime)));
                else if(f.BlendOutTime<=0&&time>=length&&length>0)alpha=0;
                if(f.BlendOutAtEnd&&time>=length+f.BlendOutTime)alpha=0;
            }
        }
        double donor;
        if(f.SampleFrame>=0)donor=length>.001?Math.Min(f.SampleFrame/30.0,length):f.SampleFrame/30.0;
        else if(length<=.001)donor=0;
        else if(overlay.HostLoops)donor=f.SyncToSourceCycle&&overlay.HostDuration>.001?time%overlay.HostDuration/overlay.HostDuration*length:time%length;
        else donor=Math.Min(time,length);
        return (donor,f.Weight*alpha);
    }
    static Poses_class OarEmpty(Poses_class like)=>new(){Name=like.Name,Skeleton=like.Skeleton,Version=like.Version,Source=like.Source,Transforms=new(StringComparer.OrdinalIgnoreCase)};
    static Poses_class OarCopy(Poses_class pose){var copy=OarEmpty(pose);foreach(var (bone,data) in pose.Transforms)copy.Transforms[bone]=data;return copy;}
    // Mixes the named bones of two poses and writes them into target: weight 0 keeps "from", 1 gives "to". A bone
    // missing from a pose is at rest there.
    static void OarMix(Poses_class target,Poses_class from,Poses_class to,IEnumerable<string> bones,float weight)
    {
        var a=OarEmpty(from);var b=OarEmpty(from);
        foreach(string bone in bones){
            bool inFrom=from.Transforms.TryGetValue(bone,out var x),inTo=to.Transforms.TryGetValue(bone,out var y);
            if(!inFrom&&!inTo)continue;
            if(inFrom)a.Transforms[bone]=x!;if(inTo)b.Transforms[bone]=y!;
        }
        if(a.Transforms.Count+b.Transforms.Count==0)return;
        foreach(var (bone,data) in BlendPoses(a,b,weight).Transforms)target.Transforms[bone]=data;
    }
    // modelSpaceAnchor (Hooks.cpp:12730-12751, 13108-13124): a chain root takes the transform that puts it where the
    // donor has it in the skeleton's space, under the host's parent chain: inverse(host parent) * donor bone.
    Poses_class OarAnchored(Poses_class host,Poses_class donor)
    {
        var world=new Dictionary<string,Transform_Class>(StringComparer.OrdinalIgnoreCase);
        var kept=Skeleton.Pose;
        try{
            Skeleton.ApplyPose(donor);
            foreach(string root in oarRoots)if(Skeleton.SkeletonDictionary.TryGetValue(root,out var bone)&&bone.Parent!=null)world[root]=bone.GetGlobalTransform;
            if(world.Count==0)return donor;
            Skeleton.ApplyPose(host);
            var anchored=OarCopy(donor);
            foreach(var (root,donorWorld) in world){
                var bone=Skeleton.SkeletonDictionary[root];
                // The bone's own local transform without the pose: the posed local with the pose offset taken off again.
                var offset=host.Transforms.TryGetValue(root,out var data)?new Transform_Class(data,host.Source):new Transform_Class();
                var structural=bone.LocaLTransform.ComposeTransforms(offset.Inverse());
                var local=bone.Parent.GetGlobalTransform.Inverse().ComposeTransforms(donorWorld);
                anchored.Transforms[root]=HkxPoseImportSession.ToPoseTransformData(structural.Inverse().ComposeTransforms(local));
            }
            return anchored;
        }finally{Skeleton.ApplyPose(kept);}
    }
    // The pose of the bound clip with the layers applied. PoseAt hands over to this while a layer is bound.
    Poses_class? OarPoseAt(double time,string label)
    {
        Poses_class? pose;
        oarInside=true;try{pose=PoseAt(time,label);}finally{oarInside=false;}
        if(pose==null)return null;
        if(oarBase!=null&&oarBaseClip!=null&&Clip is {Additive:true} additive){
            // Additive over a base. The engine's pose import gives the additive offset in the form "skeleton local times
            // offset" for blend hint 2 and "offset times skeleton local" for blend hint 1; laid over a base pose that
            // becomes base * offset and offset * base (HkxPoseImportHelper.vb, ArmarPose).
            double length=Math.Max(.001,oarBaseClip.Duration);
            var below=oarBase.BuildPoseAtTime((float)(time%length),label,false).Pose;
            var composed=OarEmpty(pose);
            foreach(string bone in below.Transforms.Keys.Concat(pose.Transforms.Keys).Distinct(StringComparer.OrdinalIgnoreCase)){
                var b=below.Transforms.TryGetValue(bone,out var bd)?new Transform_Class(bd,below.Source):new Transform_Class();
                var o=pose.Transforms.TryGetValue(bone,out var od)?new Transform_Class(od,pose.Source):new Transform_Class();
                composed.Transforms[bone]=HkxPoseImportSession.ToPoseTransformData(additive.BlendHint==2?b.ComposeTransforms(o):o.ComposeTransforms(b));
            }
            pose=composed;
        }
        if(oarDonor!=null&&oarOverlay!=null){
            var (donorTime,weight)=OarOverlayAt(oarOverlay,time);
            // Frozen bones hold the pose the host had when the overlay started (Hooks.cpp:13377).
            if(oarFrozen.Count>0&&oarFrozenPose==null){oarInside=true;try{oarFrozenPose=PoseAt(0,label);}finally{oarInside=false;}}
            if(weight>.001f){
                var donor=oarDonor.BuildPoseAtTime((float)donorTime,label,false).Pose;
                if(oarOverlay.Filter.ModelSpaceAnchor&&oarOverlay.Filter.Override&&oarOverlay.Filter.SampleFrame<0&&oarRoots.Count>0)donor=OarAnchored(pose,donor);
                var result=OarCopy(pose);
                // Override lerps each driven bone to the donor (Hooks.cpp:13180). Additive adds the donor's difference
                // from the pose already there (Hooks.cpp:13182, 1817-1839), which for the clip that hosts the filter is
                // the same mix.
                OarMix(result,pose,donor,oarBones,Math.Clamp(weight,0,1));
                if(oarFrozenPose!=null)OarMix(result,pose,oarFrozenPose,oarFrozen,Math.Clamp(weight,0,1));
                pose=result;
            }
        }
        if(oarBlendFrom!=null&&oarBlendTime>0&&time<oarBlendTime){
            oarBlendSnapshot??=oarBlendFrom.BuildPoseAtTime(0,label,false).Pose;
            float alpha=OarCurve(oarBlendCurve,(float)(time/oarBlendTime));
            pose=BlendPoses(oarBlendSnapshot,pose,alpha);
        }
        return pose;
    }
}
