using FO4_Base_Library;
using FO4_Base_Library.Havok.Canon.Objects;
using M4=OpenTK.Mathematics.Matrix4;

namespace FO4Preview;

// Paired animations: which clip is the other half of a pair, and the SyncAnimOffset a clip holds.
public static class Fo4Paired
{
    // The clip's hkSimpleLocalFrame named SyncAnimOffset as a row-vector matrix (v x M places a point), or null.
    // The file stores 16 floats: rotation columns 0, 1, 2, then the translation. The engine's reader does not always
    // resolve the frame's name, so a file with one local frame and the text SyncAnimOffset in it is accepted; named
    // is false then.
    public static System.Numerics.Matrix4x4? SyncOffset(byte[] packfile,out float[]? floats,out bool named)
    {
        floats=null;named=false;
        var graph=HkxObjectGraphParser_Class.BuildGraph(HkxPackfileParser_Class.Parse(packfile));
        var frames=HkObj_HkSimpleLocalFrame.Todos(graph);
        var frame=frames.FirstOrDefault(f=>string.Equals(f.Name,"SyncAnimOffset",StringComparison.OrdinalIgnoreCase));
        named=frame!=null;
        if(frame==null&&frames.Count==1&&packfile.AsSpan().IndexOf("SyncAnimOffset"u8)>=0)frame=frames[0];
        if(frame?.Transform is not {Length:>=16} f)return null;
        floats=f.Take(16).ToArray();
        return new System.Numerics.Matrix4x4(f[0],f[1],f[2],0,f[4],f[5],f[6],0,f[8],f[9],f[10],0,f[12],f[13],f[14],1);
    }
    public static System.Numerics.Matrix4x4? SyncOffset(byte[] packfile)=>SyncOffset(packfile,out _,out _);

    static readonly string[] LeadRoles=["attackerlead","humanlead","lead"],PartnerRoles=["victim"];
    // The game paths that could hold the other half of a paired clip, best first. The vanilla files are named
    // <pair>_attackerlead or <pair>_lead for one actor and <pair>_victim for the other, in a folder named paired. A
    // first-person lead clip (the player's arms) pairs with the third-person victim clip. Empty for a clip that does
    // not follow that naming.
    public static List<string> PartnerPaths(string clipPath)
    {
        var list=new List<string>();
        string path=clipPath.Replace('/','\\');string name=Path.GetFileNameWithoutExtension(path),folder=Path.GetDirectoryName(path)??"";
        int cut=name.LastIndexOf('_');if(cut<=0)return list;
        string stem=name[..cut],role=name[(cut+1)..].ToLowerInvariant();
        string[] others=LeadRoles.Contains(role)?PartnerRoles:PartnerRoles.Contains(role)?LeadRoles:[];
        // The first-person clips add "1stp" to some pair names (pairedbloodbughumansyphon1stp_humanlead).
        string third=folder.Replace(@"\_1stperson\",@"\",StringComparison.OrdinalIgnoreCase).Replace(@"\1stperson\",@"\",StringComparison.OrdinalIgnoreCase);
        foreach(string place in new[]{folder,third}.Distinct(StringComparer.OrdinalIgnoreCase))
            foreach(string s in new[]{stem,stem.EndsWith("1stp",StringComparison.OrdinalIgnoreCase)?stem[..^4]:stem}.Distinct(StringComparer.OrdinalIgnoreCase))
                foreach(string other in others)list.Add(Path.Combine(place,s+"_"+other+".hkx"));
        return list;
    }
    public static bool LooksPaired(string clipPath)=>PartnerPaths(clipPath).Count>0;
}

// The second actor of a paired animation: a body on a skeleton of its own, posed by its own clip.
//
// Placement, as Fallout4.exe 1.10.163 computes it every frame (0x80E860, notes in E:\tmp\fo4prev\re-paired\NOTES.md):
//   partner relative to the first actor = inverse(Off_a x M_a(t)) x (Off_b x M_b(t))
// Off is the actor's SyncAnimOffset and M its clip's root motion since time 0. Both offsets are used and nothing
// compensates a Root track that also holds the offset. The game steers the actors toward that pose and reaches it
// over the first half second; the previewer shows the pose itself. The game takes the offsets from
// Meshes\AnimTextData\SyncAnimData\ResolvedSyncAnimData.txt; the previewer reads the same numbers from the clips.
public sealed partial class Scene
{
    SkeletonInstance partnerSkeleton=new();
    readonly HashSet<IRenderableShape> partnerShapes=new(ReferenceEqualityComparer.Instance);
    AnimationClip? partnerClip;HkxPoseImportSession? partnerSession;string partnerHkx="";
    M4 partnerOffset=M4.Identity,ownOffsetInverse=M4.Identity;bool addingPartner;
    /// <summary>The partner's clip, or null when the scene shows one actor.</summary>
    public AnimationClip? PartnerClip=>partnerClip;
    public int PartnerShapeCount=>partnerShapes.Count;
    public bool PartnerPosed=>partnerSession!=null;

    static M4 ToM4(System.Numerics.Matrix4x4 m)=>new(m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44);
    /// <summary>Sets or clears the partner. ownOffset is the SyncAnimOffset of the clip the scene's actor plays,
    /// partnerSyncOffset the partner clip's. The partner's body is added by the next <see cref="BuildFo4Actor"/>.</summary>
    public void SetPartner(AnimationClip? clip,System.Numerics.Matrix4x4 ownOffset,System.Numerics.Matrix4x4 partnerSyncOffset)
    {
        partnerClip=clip;partnerSession=null;
        if(clip==null){partnerOffset=M4.Identity;ownOffsetInverse=M4.Identity;return;}
        partnerOffset=ToM4(partnerSyncOffset);ownOffsetInverse=ToM4(ownOffset).Inverted();
        BindPartner();
    }
    // The partner is a generic actor of the same race and sex in third person: the race's skin and default head.
    void AddPartnerModels(GameRecord race,bool female,string skeletonNif,Fo4ActorReport report)
    {
        partnerShapes.Clear();partnerSession=null;
        if(partnerClip==null||records==null)return;
        if(!assets.Exists(skeletonNif)){report.Notes.Add("Paired partner not drawn: no skeleton at "+skeletonNif);return;}
        partnerSkeleton=new SkeletonInstance();
        if(!partnerSkeleton.LoadFromBytes(assets.Read(skeletonNif))){report.Notes.Add("Paired partner not drawn: "+skeletonNif+" did not load.");return;}
        partnerHkx=Path.ChangeExtension(skeletonNif,"hkx");
        if(assets.Exists(partnerHkx))partnerSkeleton.MergeHkxSkeleton(assets.Read(partnerHkx));
        addingPartner=true;
        try{
            void Take(){foreach(var shape in lastModelShapes)if(shapes.Contains(shape))partnerShapes.Add(shape);}
            if(Fo4Character.Skin(records,race) is {} skin)foreach(var addon in Fo4Character.SkinAddons(records,skin,race,null)){
                string? model=Fo4Character.AddonModel(addon,female,false);
                if(model==null||!assets.Exists(model))continue;
                AddModel(model,materialSwaps:Fo4Character.AddonMaterialSwaps(records,addon,female,false));
                foreach(var shape in lastModelShapes.Where(Fo4Scene.IsGoreShape).ToArray()){shapes.Remove(shape);modelOwners.Remove(shape);}
                if(Fo4Character.AddonSkinTextures(records,addon,female) is {} skinSet)ApplyTextureSet(lastModelShapes,skinSet,m=>m.SkinTint);
                Take();
            }
            var drawn=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var top in records.DefaultHeadParts(race,female))foreach(var part in records.HeadPartRecords([top])){
                if(!drawn.Add(part.Key))continue;
                uint type=Fo4Character.HeadPartType(part),owner=Fo4Character.HeadPartType(top);
                if(type==7||owner==7)continue;
                string? model=part.First("MODL")?.Text;if(string.IsNullOrWhiteSpace(model))continue;
                model=Fo4Character.MeshPath(model);if(!assets.Exists(model))continue;
                AddModel(model);
                if(Fo4Character.TextureSet(records.Resolve(part,part.First("TNAM")?.UInt()??0),"head part") is {} partSet)ApplyTextureSet(lastModelShapes,partSet,_=>true);
                else if(type==1&&Fo4Character.DefaultFaceTextures(records,race,female) is {} faceSet)ApplyTextureSet(lastModelShapes,faceSet,m=>m.Facegen||m.SkinTint);
                foreach(var shape in lastModelShapes){
                    MaterialResolver.EnsureShapeMaterialResolved(shape);
                    if(shape.ShapeMaterial?.material is {Facegen:true} face){face.Facegen=false;face.SkinTint=true;}
                }
                Take();
            }
        }finally{addingPartner=false;}
        report.Notes.Add($"Paired partner: a generic {race.EditorId} {(female?"female":"male")} in third person, {partnerShapes.Count} shapes.");
    }
    ISkeletonResolver ActorResolver()
    {
        if(partnerShapes.Count==0)return new SingleInstanceSkeletonResolver(Skeleton);
        var map=new Dictionary<IRenderableShape,SkeletonInstance>(ReferenceEqualityComparer.Instance);
        foreach(var shape in partnerShapes)map[shape]=partnerSkeleton;
        return new MultiInstanceSkeletonResolver(map,Skeleton);
    }
    void BindPartner()
    {
        partnerSession=null;
        if(partnerClip==null||partnerShapes.Count==0)return;
        try{partnerSession=HkxPoseImportSession.Create(assets.Exists(partnerHkx)?assets.Read(partnerHkx):null,partnerClip.Bytes,partnerSkeleton,"Paired partner",partnerHkx);}
        catch(Exception ex){Diagnostics.Add("Paired partner binding: "+ex.Message);}
    }
    // The partner plays on the scene's clock and holds its last pose when its clip is the shorter one.
    double PartnerTime(double time)=>partnerClip==null?0:Math.Clamp(time,0,Math.Max(0,partnerClip.Duration));
    void PosePartner(double time)
    {
        if(partnerSession==null)return;
        partnerSkeleton.ApplyPose(partnerSession.BuildPoseAtTime((float)PartnerTime(time),"Paired partner",false).Pose);
    }
    static M4 MotionMatrix((System.Numerics.Vector3 Position,float Yaw) motion)=>M4.CreateRotationZ(motion.Yaw)*M4.CreateTranslation(motion.Position.X,motion.Position.Y,motion.Position.Z);
    // Where the partner's actor root is, given where the scene draws its own actor (which stands still when Root
    // motion is off): partner = M_b x Off_b x inverse(Off_a) x inverse(M_a) x actor, in row-vector order.
    M4 PartnerWorld(M4 actor)
    {
        if(partnerClip==null||Clip==null)return actor;
        return MotionMatrix(partnerClip.Motion(PartnerTime(Time)))*partnerOffset*ownOffsetInverse*MotionMatrix(Clip.Motion(Time)).Inverted()*actor;
    }
    /// <summary>World position of a partner bone at the scene's time, or null.</summary>
    public System.Numerics.Vector3? PartnerBoneWorld(string bone)
    {
        if(partnerSession==null||!partnerSkeleton.SkeletonDictionary.TryGetValue(bone,out var found))return null;
        var world=found.GetGlobalTransform.ToMatrix4()*PartnerWorld(ActorMatrix());
        return new(world.M41,world.M42,world.M43);
    }
}
