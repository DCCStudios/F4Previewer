using FO4_Base_Library;
using FO4_Base_Library.Havok.Physics;
using M4=OpenTK.Mathematics.Matrix4;

namespace FO4Preview;

// Havok Cloth on Fallout 4 outfits and hair (BSClothExtraData). The solver is the engine library's ClothCanonico; it
// writes the cloth bones' PhysicsDeltaTransform layer, which normal skinning composes. The engine's render pass would
// step it once per frame on the wall clock; here the previewer owns the clock (HavokPhysicsSettings.ExternalStep), so
// the timeline can be scrubbed:
//   - the cloth advances in fixed ticks of ClothTickMs on the clip timeline, with the pose of each tick applied first;
//   - playing forward or jumping forward steps the same ticks, so both reach the same state;
//   - a jump backward (or a forward jump longer than the pre-roll window) resets the cloth and replays the ticks from
//     the clip start, or from ClothPreRollSeconds before the target on a long clip;
//   - a loop wrap carries on from the end of the clip instead of resetting.
// The cloth sees the actor travel by the clip's root motion even when the view keeps the actor in place: the travel
// goes into the skeleton roots while a tick runs and comes out again before drawing. The cloth bones keep only their
// local delta, so what is drawn is the cloth of a travelling actor on an actor drawn wherever the view puts it.
// All cloth state in the engine is static: one simulation per process, which is one scene here.
public sealed partial class Scene
{
    const string ClothPrefix="Cloth: ";
    /// <summary>Length of one cloth tick in milliseconds (the engine's timer works in whole ms).</summary>
    public const int ClothTickMs=33;
    static double ClothTick=>ClothTickMs/1000.0;
    /// <summary>A reset replays at most this much clip time before the target. Measured on a 12.9 s idle, seeking to 11.6 s
    /// (one tick costs about 1.5 ms of solver per garment and 0.15 ms of pose): the whole clip is 351 ticks, 622 ms with the
    /// coat; 2 s is 61 ticks, 106 ms, and ends 0.34 units (coat) or 1.34 units (dress and long hair) from the state reached by
    /// playing from the start; 4 s halves that difference for twice the time. Clips up to 2 s replay whole, exactly.</summary>
    public double ClothPreRollSeconds=2;
    /// <summary>Feed the clip's root motion to the cloth as actor travel.</summary>
    public bool ClothFollowsRootMotion=true;
    bool simulateCloth=true;
    /// <summary>The user's choice. Cloth runs when this is on, a clip is bound, and a loaded actor shape carries cloth data.</summary>
    public bool SimulateCloth{get=>simulateCloth;set{if(simulateCloth==value)return;simulateCloth=value;ResetCloth(false);}}
    IRenderableShape[] clothShapes=[];
    readonly List<(string Shape,NiflySharp.Blocks.BSClothExtraData Block,string[] Bones)> clothGarments=[];
    /// <summary>Garments (BSClothExtraData blocks) found on the actor's shapes.</summary>
    public int ClothGarments=>clothGarments.Count;
    /// <summary>Garments with at least one bone written by the last cloth step.</summary>
    public int ClothGarmentsSimulated{get;private set;}
    /// <summary>Bones with a cloth layer after the last step.</summary>
    public int ClothBonesWritten{get;private set;}
    public bool ClothActive=>simulateCloth&&clothShapes.Length>0&&HasPose&&Skeleton.HasSkeleton&&Clip!=null;
    // Last tick stepped (on the virtual timeline that keeps counting across loop wraps), -1 after a reset.
    long clothTick=-1;
    double clothLastTime,clothBase;
    System.Numerics.Matrix4x4 clothCarry=System.Numerics.Matrix4x4.Identity,clothCarryBefore=System.Numerics.Matrix4x4.Identity;
    /// <summary>Timing of the last SetTime that stepped: ticks run, whole call, and the solver alone per tick.</summary>
    public int LastClothTicks{get;private set;}
    public double LastClothMs{get;private set;}
    public double LastClothSolverMsPerTick{get;private set;}
    public double LastClothPoseMsPerTick{get;private set;}
    public int ClothResets{get;private set;}
    /// <summary>When set, lines of this engine log file that mention the cloth are copied into Diagnostics by RefreshClothDiagnostics.</summary>
    public string? ClothEngineLog;

    // The host's switches for the engine. Config_App.Current can be replaced by the preferences dialog, so they are
    // written again before every step.
    void ApplyClothSettings()
    {
        bool on=simulateCloth&&clothShapes.Length>0;
        var config=Config_App.Current;
        config.Setting_HavokPhysics=on;config.Setting_HavokPhysicsRelease=on;config.Setting_HavokPhysicsMode=(int)HavokPhysicsMode.FullSimulation;
        HavokPhysicsSettings.ExternalStep=true;
        config.ApplyHavokPhysicsSettings();
    }

    // Drops every live garment and the cloth layer. rescan also looks for the cloth shapes again (after a reload).
    void ResetCloth(bool rescan)
    {
        ClothCanonico.ResetAll();ClothCanonico.LimpiarCapa(Skeleton);
        clothTick=-1;clothBase=0;clothLastTime=0;clothCarry=clothCarryBefore=System.Numerics.Matrix4x4.Identity;
        ClothGarmentsSimulated=0;ClothBonesWritten=0;
        if(rescan)FindClothShapes();
        ApplyClothSettings();
        if(!committing&&poseShapes.Length>0)view.Intent.MarkDirty(RenderDirtyFlags.Pose,poseShapes);
    }
    void FindClothShapes()
    {
        clothGarments.Clear();
        var found=new List<IRenderableShape>();var seen=new HashSet<NiflySharp.Blocks.BSClothExtraData>(ReferenceEqualityComparer.Instance);
        foreach(var shape in shapes.Where(s=>!effectShapes.ContainsKey(s)&&s.HasPhysics)){
            var block=SkeletonClothOverlayHelper_Class.ResolveClothBlockForShape(shape);
            if(block==null)continue;
            found.Add(shape);
            if(!seen.Add(block))continue;
            string[] bones=[];
            try{bones=SkeletonClothOverlayHelper_Class.ParseClothSkeletonForBlock(block)?.Bones?.Where(b=>b!=null&&!string.IsNullOrWhiteSpace(b.Name)).Select(b=>b.Name.Trim()).ToArray()??[];}
            catch(Exception ex){Diagnostics.Add(ClothPrefix+$"{shape.ShapeName}: the cloth skeleton could not be read: {ex.Message}");}
            clothGarments.Add((shape.ShapeName??"",block,bones));
        }
        clothShapes=found.ToArray();
        RefreshClothDiagnostics();
    }
    public void RefreshClothDiagnostics()
    {
        Diagnostics.RemoveAll(d=>d.StartsWith(ClothPrefix,StringComparison.Ordinal));
        if(clothGarments.Count==0)return;
        string names=string.Join(", ",clothGarments.Select(g=>g.Shape).Take(6));
        if(!simulateCloth)Diagnostics.Add(ClothPrefix+$"{clothGarments.Count} garment(s) with Havok cloth data ({names}); Simulate cloth is off.");
        else if(!HasPose)Diagnostics.Add(ClothPrefix+$"{clothGarments.Count} garment(s) with Havok cloth data ({names}); the cloth runs once a clip is playing.");
        else Diagnostics.Add(ClothPrefix+FormattableString.Invariant($"{clothGarments.Count} garment(s) with Havok cloth data ({names}); {ClothGarmentsSimulated} simulated, {ClothBonesWritten} cloth bone(s) moved; {ClothTickMs} ms ticks on the clip timeline, last seek {LastClothTicks} tick(s) in {LastClothMs:0.0} ms ({LastClothSolverMsPerTick:0.00} ms solver per tick), {ClothResets} reset(s)."));
        if(ClothEngineLog!=null&&File.Exists(ClothEngineLog)){
            try{
                using var stream=new FileStream(ClothEngineLog,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);using var reader=new StreamReader(stream);
                // Failures and skipped parts of the solver, and the last per-step layer summary (bones written, bones
                // without a base, bones the solver had to hang because the skeleton has them as roots).
                var lines=new List<string>();string? line,layer=null;int steps=0;
                while((line=reader.ReadLine())!=null){
                    if(line.Contains("[HAVOK-PHYS]")||line.Contains("[CLOTH-CANON]")||line.Contains("[CLOTH-TS]")||line.Contains("[SKEL-CLOTH]"))lines.Add(line);
                    else if(line.Contains("[CLOTH-CANONCAPA]")){layer=line;steps++;}
                }
                static string Text(string l){int at=l.IndexOf("] ",StringComparison.Ordinal);return at>=0?l[(at+2)..]:l;}
                foreach(var group in lines.Select(Text).GroupBy(l=>l).Take(30))
                    Diagnostics.Add(ClothPrefix+"engine log: "+group.Key+(group.Count()>1?$" (x{group.Count()})":""));
                if(layer!=null)Diagnostics.Add(ClothPrefix+$"engine log, last of {steps} layer write(s): "+Text(layer));
                if(lines.Count==0)Diagnostics.Add(ClothPrefix+"engine log: no [HAVOK-PHYS], [CLOTH-CANON], [CLOTH-TS] or [SKEL-CLOTH] line (no failure or skipped part reported).");
            }catch(IOException){}
        }
    }

    // Called by SetTime after the pose at t is applied. Steps the cloth ticks up to t; see the top of the file.
    void StepCloth(double t)
    {
        if(!ClothActive){if(clothTick>=0||ClothBonesWritten>0)ResetCloth(false);return;}
        var watch=System.Diagnostics.Stopwatch.StartNew();
        double duration=Math.Max(Clip!.Duration,1e-6);
        double window=Math.Max(ClothTick,ClothPreRollSeconds);
        if(clothTick>=0){
            double delta=t-clothLastTime;
            if(delta<0){
                // A loop wrap: playback went past the end and came back to the start.
                double wrapped=duration-clothLastTime+t;
                if(duration>.4&&wrapped>=0&&wrapped<=.25){
                    var end=ClothActorPlacement(duration);
                    clothCarryBefore=clothCarry;clothCarry=end*clothCarry;
                    // Far from the origin the solver loses precision; a jump back of more than 100 units makes the
                    // engine teleport the cloth with the root, which moves every particle and keeps its velocity.
                    if(clothCarry.Translation.Length()>2000)clothCarry=System.Numerics.Matrix4x4.Identity;
                    clothBase+=duration;
                }
                else StartClothAt(t,window);
            }
            else if((clothBase+t)/ClothTick-clothTick>window/ClothTick+1)StartClothAt(t,window);
        }
        else StartClothAt(t,window);
        long target=(long)Math.Floor((clothBase+t)/ClothTick+1e-6);
        int ticks=(int)Math.Max(0,target-clothTick);
        double solverMs=0,poseMs=0;
        if(ticks>0){
            var targetPose=Skeleton.Pose;
            var byInstance=new Dictionary<SkeletonInstance,List<IRenderableShape>>{[Skeleton]=clothShapes.ToList()};
            ApplyClothSettings();
            try{
                for(long k=clothTick+1;k<=target;k++){
                    long p0=System.Diagnostics.Stopwatch.GetTimestamp();
                    double virtualTime=k*ClothTick;bool before=virtualTime<clothBase-1e-9;
                    double clipTime=Math.Clamp(before?virtualTime-(clothBase-duration):virtualTime-clothBase,0,duration);
                    Skeleton.ApplyPose(PoseAt(clipTime,"Cloth"));
                    if(ClothFollowsRootMotion)InjectClothTravel(ClothActorPlacement(clipTime)*(before?clothCarryBefore:clothCarry));
                    long p1=System.Diagnostics.Stopwatch.GetTimestamp();
                    ClothCanonico.StepShapes(byInstance,ClothTickMs);
                    long p2=System.Diagnostics.Stopwatch.GetTimestamp();
                    poseMs+=(p1-p0)*1000.0/System.Diagnostics.Stopwatch.Frequency;solverMs+=(p2-p1)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                    clothTick=k;
                }
            }catch(Exception ex){
                string issue=ClothPrefix+"the cloth step failed and the cloth is left at its last state: "+ex.GetType().Name+": "+ex.Message;
                if(!Diagnostics.Contains(issue))Diagnostics.Add(issue);
            }finally{Skeleton.ApplyPose(targetPose);}
            CountClothWritten();
        }
        clothLastTime=t;
        if(ticks>0){LastClothTicks=ticks;LastClothMs=watch.Elapsed.TotalMilliseconds;LastClothSolverMsPerTick=solverMs/ticks;LastClothPoseMsPerTick=poseMs/ticks;}
        if(ticks>1||clothDiagnosticTicks++%120==0)RefreshClothDiagnostics();
    }
    int clothDiagnosticTicks;
    void StartClothAt(double t,double window)
    {
        ClothCanonico.ResetAll();ClothCanonico.LimpiarCapa(Skeleton);ClothResets++;
        clothBase=0;clothCarry=clothCarryBefore=System.Numerics.Matrix4x4.Identity;
        // The first tick replayed is the clip start, or the tick a window before the target on a long clip.
        long first=t>window?(long)Math.Floor((t-window)/ClothTick):0;
        clothTick=first-1;
    }
    System.Numerics.Matrix4x4 ClothActorPlacement(double time)
    {
        var motion=Clip!=null?Clip.Motion(time):(System.Numerics.Vector3.Zero,0f);
        return System.Numerics.Matrix4x4.CreateRotationZ(motion.Item2)*System.Numerics.Matrix4x4.CreateTranslation(motion.Item1);
    }
    // Puts the actor placement above every skeleton root through the pose layer, which the next ApplyPose clears:
    // new local = placement then old local, so every bone's world gains the placement.
    void InjectClothTravel(System.Numerics.Matrix4x4 placement)
    {
        if(placement.IsIdentity)return;
        var actor=new Transform_Class(new M4(placement.M11,placement.M12,placement.M13,placement.M14,placement.M21,placement.M22,placement.M23,placement.M24,placement.M31,placement.M32,placement.M33,placement.M34,placement.M41,placement.M42,placement.M43,placement.M44));
        foreach(var root in Skeleton.SkeletonStructure.ToArray()){
            if(root==null||root.Parent!=null)continue;
            var structural=root.OriginalLocaLTransform;
            if(root.MountDeltaTransform!=null)structural=structural.ComposeTransforms(root.MountDeltaTransform);
            if(root.MorphDeltaTransform!=null)structural=structural.ComposeTransforms(root.MorphDeltaTransform);
            root.DeltaTransform=structural.Inverse().ComposeTransforms(actor.ComposeTransforms(root.LocaLTransformWithoutPhysics));
        }
    }
    void CountClothWritten()
    {
        int garments=0,bones=0;
        foreach(var garment in clothGarments){
            int written=0;
            foreach(string name in garment.Bones)if(Skeleton.SkeletonDictionary.TryGetValue(name,out var bone)&&bone.PhysicsDeltaTransform!=null)written++;
            if(written>0)garments++;bones+=written;
        }
        ClothGarmentsSimulated=garments;ClothBonesWritten=bones;
    }

    // Skeleton-space world of a bone without the cloth layer anywhere in its chain: the rigid pose.
    static Transform_Class RigidWorld(HierarchiBone_class bone)=>bone.Parent==null?bone.LocaLTransformWithoutPhysics:RigidWorld(bone.Parent).ComposeTransforms(bone.LocaLTransformWithoutPhysics);
    /// <summary>Cloth bones of the loaded garments that are in the skeleton, with their world position now and in the rigid pose.</summary>
    public IEnumerable<(string Bone,System.Numerics.Vector3 World,System.Numerics.Vector3 Rigid)> ClothBonePositions()
    {
        var done=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var garment in clothGarments)foreach(string name in garment.Bones){
            if(!done.Add(name)||!Skeleton.SkeletonDictionary.TryGetValue(name,out var bone))continue;
            yield return (name,bone.GetGlobalTransform.Translation,RigidWorld(bone).Translation);
        }
    }
    // MergeModelBones clones every NIF node the skeleton lacks, under the matching parent node of the NIF. Cloth bones
    // hang straight off the armor NIF's root, and a Fallout 4 skeleton has no NPC node to anchor them, so they became
    // skeleton roots resting at their bind position: the garment did not follow the body, and the cloth solver had to
    // hang them by hand (its log counts them as "colgados"). The engine injects them itself, with the parents of the
    // cloth's own hkaSkeleton, when they are missing (PrepareForShapes). So they come out of the merge here, between
    // MergeModelBones and PrepareForShapes. A merged bone below one of them goes too.
    public int ClothBonesUnmerged{get;private set;}
    void UnmergeClothBones()
    {
        ClothBonesUnmerged=0;
        if(mergedBones.Count==0)return;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen=new HashSet<NiflySharp.Blocks.BSClothExtraData>(ReferenceEqualityComparer.Instance);
        foreach(var shape in shapes.Where(s=>!effectShapes.ContainsKey(s)&&s.HasPhysics)){
            var block=SkeletonClothOverlayHelper_Class.ResolveClothBlockForShape(shape);
            if(block==null||!seen.Add(block))continue;
            try{foreach(var bone in SkeletonClothOverlayHelper_Class.ParseClothSkeletonForBlock(block)?.Bones??[])if(bone!=null&&!string.IsNullOrWhiteSpace(bone.Name))names.Add(bone.Name.Trim());}catch(Exception){}
        }
        if(names.Count==0)return;
        var removed=new HashSet<HierarchiBone_class>(ReferenceEqualityComparer.Instance);
        bool Below(HierarchiBone_class bone){for(var b=bone;b!=null;b=b.Parent)if(removed.Contains(b))return true;return false;}
        foreach(var bone in mergedBones)if(names.Contains(bone.BoneName)||Below(bone))removed.Add(bone);
        int notCloth=0;
        foreach(var bone in removed){
            if(bone.Parent==null)Skeleton.SkeletonStructure.Remove(bone);else bone.Parent.Childrens.Remove(bone);
            if(Skeleton.SkeletonDictionary.TryGetValue(bone.BoneName,out var current)&&ReferenceEquals(current,bone))Skeleton.SkeletonDictionary.Remove(bone.BoneName);
            if(!names.Contains(bone.BoneName))notCloth++;
        }
        mergedBones.RemoveAll(removed.Contains);
        ClothBonesUnmerged=removed.Count;
        string note=$"Cloth bones: {removed.Count} merged bone(s) left to the engine's cloth-bone injection, which parents them as the garment's cloth skeleton does"+(notCloth>0?$"; {notCloth} of them are not in a cloth skeleton and are not injected again.":".");
        if(removed.Count>0&&!Diagnostics.Contains(note))Diagnostics.Add(note);
    }
    /// <summary>Check of InjectClothTravel at a clip time: how far the COM bone's world ends up from where the render would
    /// put it (bone world, then the actor placement), and how far the placement moves it.</summary>
    public (float Error,float Travel) ClothTravelCheck(double time)
    {
        if(!Skeleton.SkeletonDictionary.TryGetValue("COM",out var com))return(float.NaN,float.NaN);
        var pose=Skeleton.Pose;
        var before=com.GetGlobalTransform.ToMatrix4();var placement=ClothActorPlacement(time);
        InjectClothTravel(placement);
        var after=com.GetGlobalTransform.ToMatrix4();var expected=before*RenderMatrix(placement);
        Skeleton.ApplyPose(pose);
        return((after.Row3.Xyz-expected.Row3.Xyz).Length,placement.Translation.Length());
    }
    /// <summary>Starts the cloth again from the clip start at the next SetTime.</summary>
    public void RestartCloth(){ResetCloth(false);}
}

// The Simulate cloth tick box (Character tab) and the cloth options of --fo4-character-smoke.
public sealed partial class MainWindow
{
    readonly CheckBox simulateCloth=new(){Text="Simulate cloth (Havok cloth on coats, dresses, hair)",Checked=true,AutoSize=true};
    void BuildClothControls(FlowLayoutPanel stack)
    {
        stack.Controls.Add(simulateCloth);
        simulateCloth.CheckedChanged+=(_,_)=>{scene.SimulateCloth=simulateCloth.Checked;scene.SetTime(clock.Time);viewport.InvalidateRender();scene.RefreshClothDiagnostics();if(!busy&&!selecting)SaveSession();};
    }

    // cloth=0 turns the cloth off; clothlog=1 writes the engine log (cloth-engine.log in the output folder) and copies
    // its cloth lines into the diagnostics; clothtravel=0 keeps the cloth from seeing the clip's root motion;
    // clothwindow=<seconds> sets the pre-roll window; clothcheck=1 runs the determinism and cost check at the end.
    void ClothSmokeSetup(Func<string,string?> option,string output)
    {
        // The engine's Release contract: with the host's opt-in off, Setting_HavokPhysics alone turns nothing on.
        var config=Config_App.Current;bool savedOn=config.Setting_HavokPhysics,savedOptIn=config.Setting_HavokPhysicsRelease;
        config.Setting_HavokPhysics=true;config.Setting_HavokPhysicsRelease=false;config.ApplyHavokPhysicsSettings();bool withoutOptIn=HavokPhysicsSettings.Enabled;
        config.Setting_HavokPhysicsRelease=true;config.ApplyHavokPhysicsSettings();bool withOptIn=HavokPhysicsSettings.Enabled;
        config.Setting_HavokPhysics=savedOn;config.Setting_HavokPhysicsRelease=savedOptIn;config.ApplyHavokPhysicsSettings();
#if DEBUG
        clothContract=(true,"Debug build: the engine honours Setting_HavokPhysics without the opt-in, as before");
#else
        clothContract=(!withoutOptIn&&withOptIn,$"Release build: Setting_HavokPhysics without the opt-in gives Enabled={withoutOptIn} (want False), with it Enabled={withOptIn} (want True)");
#endif
        scene.SimulateCloth=option("cloth")!="0";simulateCloth.Checked=scene.SimulateCloth;
        if(option("clothtravel")=="0")scene.ClothFollowsRootMotion=false;
        if(option("clothwindow") is {} window)scene.ClothPreRollSeconds=double.Parse(window,System.Globalization.CultureInfo.InvariantCulture);
        if(option("clothlog")=="1"){
            string file=Path.Combine(output,"cloth-engine.log");
            Logger.AllowInReleaseBuilds=true;Logger.Enabled=true;Logger.Initialize(file);scene.ClothEngineLog=file;
        }
    }
    readonly List<Dictionary<string,object?>> clothSamples=[];
    (bool Ok,string Detail) clothContract=(true,"not checked");
    void ClothSmokeSample(double t)
    {
        if(scene.ClothGarments==0)return;
        var bones=scene.ClothBonePositions().ToArray();
        var moved=bones.Select(b=>(b.Bone,Distance:(b.World-b.Rigid).Length())).OrderByDescending(b=>b.Distance).ToArray();
        clothSamples.Add(new(){["time"]=Math.Round(t,4),["maxDisplacement"]=moved.Length>0?Math.Round(moved[0].Distance,3):0,["meanDisplacement"]=moved.Length>0?Math.Round(moved.Average(m=>m.Distance),3):0,["worstBone"]=moved.FirstOrDefault().Bone,
            ["bonesMoved"]=moved.Count(m=>m.Distance>.01f),["seekTicks"]=scene.LastClothTicks,["seekMs"]=Math.Round(scene.LastClothMs,2),["solverMsPerTick"]=Math.Round(scene.LastClothSolverMsPerTick,3),["poseMsPerTick"]=Math.Round(scene.LastClothPoseMsPerTick,3),
            ["finite"]=bones.All(b=>float.IsFinite(b.World.X)&&float.IsFinite(b.World.Y)&&float.IsFinite(b.World.Z))});
    }
    async Task ClothSmokeFinish(Func<string,string?> option,Dictionary<string,object?> result,List<string> log)
    {
        var cloth=new Dictionary<string,object?>{["simulate"]=scene.SimulateCloth,["garments"]=scene.ClothGarments,["garmentsSimulated"]=scene.ClothGarmentsSimulated,["bonesWritten"]=scene.ClothBonesWritten,["tickMs"]=Scene.ClothTickMs,["preRollSeconds"]=scene.ClothPreRollSeconds,["followsRootMotion"]=scene.ClothFollowsRootMotion,["samples"]=clothSamples};
        log.Add($"cloth: {scene.ClothGarments} garment(s), simulate {scene.SimulateCloth}, {scene.ClothGarmentsSimulated} simulated, {scene.ClothBonesWritten} bone(s) written");
        log.Add((clothContract.Ok?"PASS ":"FAIL ")+"cloth opt-in contract: "+clothContract.Detail);cloth["optInContract"]=clothContract.Ok;
        if(!clothContract.Ok)Environment.ExitCode=1;
        foreach(var s in clothSamples)log.Add("  cloth sample "+System.Text.Json.JsonSerializer.Serialize(s));
        if(option("clothcheck")=="1"&&scene.Clip!=null&&scene.ClothActive){
            double duration=scene.Clip.Duration;
            double at=option("clothcheckat") is {} text?double.Parse(text,System.Globalization.CultureInfo.InvariantCulture)*duration:duration*.75;
            Dictionary<string,System.Numerics.Vector3> Snapshot()=>scene.ClothBonePositions().ToDictionary(b=>b.Bone,b=>b.World,StringComparer.OrdinalIgnoreCase);
            static float Largest(Dictionary<string,System.Numerics.Vector3> a,Dictionary<string,System.Numerics.Vector3> b)=>a.Keys.Intersect(b.Keys).Select(k=>(a[k]-b[k]).Length()).DefaultIfEmpty(float.NaN).Max();
            // 1. A jump from the clip start straight to the target: reset and pre-roll.
            scene.RestartCloth();scene.SetTime(0);scene.SetTime(at);var jumped=Snapshot();double jumpMs=scene.LastClothMs;int jumpTicks=scene.LastClothTicks;double solver=scene.LastClothSolverMsPerTick,pose=scene.LastClothPoseMsPerTick;
            // 2. Playing forward at 60 frames per second from the start.
            scene.RestartCloth();var frameMs=new List<double>();
            for(double time=0;time<at-1e-9;time+=1/60.0){var w=System.Diagnostics.Stopwatch.StartNew();scene.SetTime(time);frameMs.Add(w.Elapsed.TotalMilliseconds);}
            scene.SetTime(at);var played=Snapshot();
            // 3. A backward jump to the target from later in the clip (reset and pre-roll again).
            scene.SetTime(Math.Min(duration,at+.3));scene.SetTime(at);var back=Snapshot();
            // 4. Played at an uneven frame rate (a stuttering window): the ticks are the same, so the state must be too.
            scene.RestartCloth();var random=new Random(7);for(double time=0;time<at-1e-9;time+=.005+random.NextDouble()*.06)scene.SetTime(time);scene.SetTime(at);var uneven=Snapshot();
            float playedVsJump=Largest(jumped,played),backVsJump=Largest(jumped,back),unevenVsJump=Largest(jumped,uneven);
            // 5. Two loops at 60 frames per second, as looping playback wraps the time: the wrap must carry on, not reset.
            scene.RestartCloth();scene.SetTime(0);int resetsBefore=scene.ClothResets;float wrapWorst=0;bool wrapFinite=true;
            for(int frame=1;frame<=(int)Math.Ceiling(2*duration*60);frame++){
                scene.SetTime(frame/60.0%duration);
                foreach(var b in scene.ClothBonePositions()){float d=(b.World-b.Rigid).Length();if(!float.IsFinite(d))wrapFinite=false;else if(frame>duration*60)wrapWorst=Math.Max(wrapWorst,d);}
            }
            int wrapResets=scene.ClothResets-resetsBefore;
            cloth["loopCheck"]=new Dictionary<string,object?>{["loops"]=2,["resetsDuringPlayback"]=wrapResets,["secondLoopMaxDisplacement"]=wrapWorst,["finite"]=wrapFinite};
            log.Add(FormattableString.Invariant($"cloth loop check: two loops at 60 fps, {wrapResets} reset(s) while playing (want 0), largest cloth bone displacement in the second loop {wrapWorst:0.###}, finite {wrapFinite}"));
            var travel=scene.ClothTravelCheck(at);
            cloth["travelCheck"]=new Dictionary<string,object?>{["time"]=Math.Round(at,4),["placementTravel"]=travel.Travel,["comWorldError"]=travel.Error};
            log.Add(FormattableString.Invariant($"cloth travel check at {at:0.###} s: the root motion moves the actor {travel.Travel:0.###} units; COM world with the travel injected is {travel.Error:0.######} from bone world then placement"));
            cloth["check"]=new Dictionary<string,object?>{["time"]=Math.Round(at,4),["bones"]=jumped.Count,["playedVsJumpMax"]=playedVsJump,["backwardJumpVsJumpMax"]=backVsJump,["unevenFramesVsJumpMax"]=unevenVsJump,
                ["preRollTicks"]=jumpTicks,["preRollMs"]=Math.Round(jumpMs,2),["solverMsPerTick"]=Math.Round(solver,3),["poseMsPerTick"]=Math.Round(pose,3),["playFrameMsMean"]=Math.Round(frameMs.DefaultIfEmpty(0).Average(),3),["playFrameMsMax"]=Math.Round(frameMs.DefaultIfEmpty(0).Max(),3)};
            log.Add(FormattableString.Invariant($"cloth check at {at:0.###} s over {jumped.Count} bones: played forward vs jump {playedVsJump:0.######}, backward jump vs jump {backVsJump:0.######}, uneven frames vs jump {unevenVsJump:0.######}; pre-roll {jumpTicks} ticks in {jumpMs:0.0} ms ({solver:0.000} ms solver + {pose:0.000} ms pose per tick); playing at 60 fps {frameMs.DefaultIfEmpty(0).Average():0.000} ms mean, {frameMs.DefaultIfEmpty(0).Max():0.000} ms max per frame"));
            await Task.Yield();
        }
        scene.RefreshClothDiagnostics();
        result["cloth"]=cloth;
    }
}
