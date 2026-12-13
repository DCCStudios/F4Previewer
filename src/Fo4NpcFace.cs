using System.Numerics;
using FO4_Base_Library;
using NiflySharp.Blocks;

namespace FO4Preview;

/// <summary>How the run-time head geometry is built. The defaults are what measured closest to the baked FaceGeom
/// files (see docs and Fo4NpcFace.Compare); the other values exist so the probe can measure them.</summary>
public sealed record Fo4FaceGeometryRule
{
    /// <summary>Apply the chargen morphs (MSDK / MSDV through the race's presets and sliders).</summary>
    public bool Morphs=true;
    /// <summary>Apply the face bone regions (FMRI / FMRS) through the face bones mesh.</summary>
    public bool Regions=true;
    /// <summary>Pose the facial bones through the hierarchy of the face bones skeleton, so that a master bone
    /// carries the bones under it. False poses each bone alone.</summary>
    public bool Hierarchy=true;
    /// <summary>Which of the six axis orders the three Euler angles are applied in, and their sign. The game's
    /// call is NiMatrix3::FromEulerAnglesZXY; the values here were chosen by measuring against baked heads.</summary>
    public int RotationOrder=0;public float RotationSign=-1;
    public bool Rotate=true,Scale=true,Translate=true;
    public override string ToString()=>$"morphs {Morphs} regions {Regions} hierarchy {Hierarchy} rotation {RotationOrder}{(RotationSign<0?"-":"+")} t{(Translate?1:0)}r{(Rotate?1:0)}s{(Scale?1:0)}";
}

/// <summary>The facial bones of a race and sex: the nodes of skeleton_faceBones.nif (skeleton_female_faceBones.nif)
/// with their parents and local transforms. The head part meshes list these bones flat; the hierarchy is only here.</summary>
public sealed class Fo4FaceSkeleton
{
    public string Path="";
    public readonly Dictionary<string,(string? Parent,Matrix4x4 Local)> Bones=new(StringComparer.OrdinalIgnoreCase);
    public static Fo4FaceSkeleton? Load(Assets assets,string skeletonNif,bool female)
    {
        string folder=System.IO.Path.GetDirectoryName(Assets.Normalize(skeletonNif))??"";string stem=System.IO.Path.GetFileNameWithoutExtension(skeletonNif);
        string? path=new[]{female?System.IO.Path.Combine(folder,stem+"_female_faceBones.nif"):null,System.IO.Path.Combine(folder,stem+"_faceBones.nif")}.FirstOrDefault(p=>p!=null&&assets.Exists(p));
        if(path==null)return null;
        var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(path));
        var skeleton=new Fo4FaceSkeleton{Path=path};var parents=new Dictionary<int,string>();
        for(int i=0;i<nif.Blocks.Count;i++)if(nif.Blocks[i] is NiNode node)foreach(int child in node.Children.Indices)if(child>=0)parents[child]=node.Name?.String??"";
        for(int i=0;i<nif.Blocks.Count;i++)if(nif.Blocks[i] is NiNode node){
            string name=node.Name?.String??"";if(name.Length==0||skeleton.Bones.ContainsKey(name))continue;
            var m=new Transform_Class(node).ToMatrix4();
            skeleton.Bones[name]=(parents.GetValueOrDefault(i),new Matrix4x4(m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44));
        }
        return skeleton;
    }
    /// <summary>For every bone: the matrix that takes a point at the bone's rest place to its posed place, in the
    /// skeleton's space. Identity for a bone that neither it nor any bone above it is posed.</summary>
    public Dictionary<string,Matrix4x4> Changes(IReadOnlyDictionary<string,(Vector3 Position,Vector3 Rotation,Vector3 Scale)> poses,Fo4FaceGeometryRule rule)
    {
        var rest=new Dictionary<string,Matrix4x4>(StringComparer.OrdinalIgnoreCase);var posed=new Dictionary<string,Matrix4x4>(StringComparer.OrdinalIgnoreCase);
        Matrix4x4 World(string name,bool withPose,int depth){
            var memo=withPose?posed:rest;if(memo.TryGetValue(name,out var known))return known;
            if(!Bones.TryGetValue(name,out var bone)||depth>64)return Matrix4x4.Identity;
            var local=bone.Local;
            // The pose acts in the bone's own space on its original local transform: the translation is turned by
            // the bone's rotation, the rotation and scale go in front of it (Fo4NpcRules, face regions).
            if(withPose&&poses.TryGetValue(name,out var pose))local=Fo4NpcFace.Delta(pose,rule)*local;
            var world=bone.Parent is {Length:>0} parent&&Bones.ContainsKey(parent)?local*World(parent,withPose&&rule.Hierarchy,depth+1):local;
            return memo[name]=world;
        }
        var changes=new Dictionary<string,Matrix4x4>(StringComparer.OrdinalIgnoreCase);
        foreach(string name in Bones.Keys){
            var from=World(name,false,0);var to=World(name,true,0);
            changes[name]=Matrix4x4.Invert(from,out var inverse)?inverse*to:Matrix4x4.Identity;
        }
        return changes;
    }
}

// The run-time head: what the game does for an actor that has no baked FaceGen head (Fo4NpcRules). Geometry here,
// textures in Fo4NpcFaceTextures. The baked FaceGeom files are the game's own output for the same records, so every
// step is measured against them (Compare) before it is trusted.
//
// A head part comes in two meshes with the same vertices: the plain one, skinned to the head and neck, and
// <name>_faceBones.nif, skinned to the facial bones (skin_bone_*). A baked shape has the vertex count and order of
// both and is skinned like the plain one, so baking moves the vertices: the chargen morphs of the part's TRI file,
// then the facial bones posed by the NPC's face regions. This class does the same and writes the result into the
// plain mesh's vertices.
public static class Fo4NpcFace
{
    /// <summary>The shapes of a NIF by name with their vertex positions in the NIF's own space.</summary>
    public static List<(string Name,IRenderableShape Shape,List<Vector3> Vertices)> Shapes(Assets assets,string path)
    {
        var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(path));
        return NifRenderableShape.FromNif(nif).Select(s=>(s.ShapeName,(IRenderableShape)s,s.Geometry.GetVertexPositions())).ToList();
    }
    public static TriHeadFile? Tri(Assets assets,string? path)
    {
        if(string.IsNullOrEmpty(path)||!assets.Exists(path))return null;
        try{return TriHeadParser.ParseTriHeadFromBytes(assets.Read(path));}catch(Exception){return null;}
    }
    public readonly record struct Distance(int Count,double Mean,double Max,double Rms,int WorstIndex);
    public static Distance Measure(IReadOnlyList<Vector3> a,IReadOnlyList<Vector3> b)
    {
        int n=Math.Min(a.Count,b.Count);if(n==0)return default;double sum=0,sq=0,max=0;int worst=0;
        for(int i=0;i<n;i++){double d=(a[i]-b[i]).Length();sum+=d;sq+=d*d;if(d>max){max=d;worst=i;}}
        return new(n,sum/n,max,Math.Sqrt(sq/n),worst);
    }
    // For each mesh vertex the index of the TRI base vertex at the same place (within 0.02 units), or -1.
    static int[] MapByPosition(IReadOnlyList<Vector3> mesh,OpenTK.Mathematics.Vector3[] tri)
    {
        const float Cell=0.05f,Limit=0.02f;
        var grid=new Dictionary<(int,int,int),List<int>>();
        static (int,int,int) Key(float x,float y,float z)=>((int)MathF.Floor(x/Cell),(int)MathF.Floor(y/Cell),(int)MathF.Floor(z/Cell));
        for(int i=0;i<tri.Length;i++){var key=Key(tri[i].X,tri[i].Y,tri[i].Z);if(!grid.TryGetValue(key,out var list))grid[key]=list=[];list.Add(i);}
        var map=new int[mesh.Count];
        for(int v=0;v<mesh.Count;v++){
            var p=mesh[v];var (cx,cy,cz)=Key(p.X,p.Y,p.Z);int best=-1;float bestDistance=Limit*Limit;
            for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)for(int dz=-1;dz<=1;dz++){
                if(!grid.TryGetValue((cx+dx,cy+dy,cz+dz),out var list))continue;
                foreach(int i in list){float d=(new Vector3(tri[i].X,tri[i].Y,tri[i].Z)-p).LengthSquared();if(d<bestDistance){bestDistance=d;best=i;}}
            }
            map[v]=best;
        }
        return map;
    }
    /// <summary>The face bones mesh that goes with a head part model: the same path with _faceBones before the extension.</summary>
    public static string FaceBonesPath(string model)=>Path.Combine(Path.GetDirectoryName(model)??"",Path.GetFileNameWithoutExtension(model)+"_faceBones.nif");
    static Matrix4x4 M(OpenTK.Mathematics.Matrix4 m)=>new(m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44);

    /// <summary>The morph weights of a look by TRI morph name: a preset's morph at its value, a slider's maximum
    /// morph at a positive value and its minimum morph at the size of a negative one.</summary>
    public static Dictionary<string,float> MorphWeights(Fo4NpcLook look,float scale=1)
    {
        var weights=new Dictionary<string,float>(StringComparer.OrdinalIgnoreCase);
        // Binary (0x6827A0): a weight outside [-1, 1], or not a number, is not applied at all (it is not clamped).
        void Add(string? name,float value){if(!string.IsNullOrEmpty(name)&&value!=0&&value>=-1&&value<=1)weights[name]=weights.GetValueOrDefault(name)+value*scale;}
        static string? Or(string? first,string? second)=>string.IsNullOrEmpty(first)?second:first;
        foreach(var m in look.Morphs){
            if(m.Kind=="preset")Add(m.Morph,m.Value);
            // Binary (0x5C1FA0): the slider's second name for a value of zero or more, its first for a negative one,
            // falling back to the other when that name is empty; the weight is the size of the value.
            else if(m.Kind=="slider")Add(m.Value>=0?Or(m.MorphMax,m.MorphMin):Or(m.MorphMin,m.MorphMax),MathF.Abs(m.Value));
        }
        return weights;
    }
    /// <summary>The pose of each facial bone from the look's face regions: per bone a translation, Euler angles in
    /// degrees and a scale offset, each region value moving from the default towards the bone's maximum (positive)
    /// or minimum (negative).</summary>
    public static Dictionary<string,(Vector3 Position,Vector3 Rotation,Vector3 Scale)> BonePoses(Fo4NpcLook look,FacialBoneRegionsFile? table)
    {
        var poses=new Dictionary<string,(Vector3,Vector3,Vector3)>(StringComparer.OrdinalIgnoreCase);
        if(table==null)return poses;
        // Binary (0x2A3300): each of the seven region floats takes the bone's maximum when positive and its minimum
        // otherwise, times its size and the morph intensity (FMIN). One scale float serves all three axes. A bone that
        // several regions list gets the sum.
        float intensity=look.HasMorphIntensity?look.MorphIntensity:1;
        float Lerp(float value,float min,float max)=>MathF.Abs(value)*(value>0?max:min)*intensity;
        static Vector3 V(Vector3 v)=>v;
        foreach(var region in look.FaceRegions){
            if(!table.Regions.TryGetValue(region.Id,out var known))continue;
            float px=region.Position[0],py=region.Position[1],pz=region.Position[2],rx=region.Rotation[0],ry=region.Rotation[1],rz=region.Rotation[2],s=region.Scale;
            foreach(var bone in known.Bones){
                var minP=V(bone.MinimaPosition);var maxP=V(bone.MaximaPosition);var minR=V(bone.MinimaRotation);var maxR=V(bone.MaximaRotation);var minS=V(bone.MinimaScale);var maxS=V(bone.MaximaScale);
                var position=new Vector3(Lerp(px,minP.X,maxP.X),Lerp(py,minP.Y,maxP.Y),Lerp(pz,minP.Z,maxP.Z));
                var rotation=new Vector3(Lerp(rx,minR.X,maxR.X),Lerp(ry,minR.Y,maxR.Y),Lerp(rz,minR.Z,maxR.Z));
                var size=new Vector3(Lerp(s,minS.X,maxS.X),Lerp(s,minS.Y,maxS.Y),Lerp(s,minS.Z,maxS.Z));
                // The table names bones without the "skin_" the mesh's bones carry.
                string name=bone.Bone.StartsWith("skin_",StringComparison.OrdinalIgnoreCase)?bone.Bone:"skin_"+bone.Bone;
                var sum=poses.GetValueOrDefault(name);poses[name]=(sum.Item1+position,sum.Item2+rotation,sum.Item3+size);
            }
        }
        return poses;
    }
    internal static Matrix4x4 Delta((Vector3 Position,Vector3 Rotation,Vector3 Scale) pose,Fo4FaceGeometryRule rule)
    {
        const float Degrees=0.0174533f;
        var s=rule.Scale?Matrix4x4.CreateScale(Vector3.One+pose.Scale):Matrix4x4.Identity;
        var x=Matrix4x4.CreateRotationX(pose.Rotation.X*Degrees*rule.RotationSign);var y=Matrix4x4.CreateRotationY(pose.Rotation.Y*Degrees*rule.RotationSign);var z=Matrix4x4.CreateRotationZ(pose.Rotation.Z*Degrees*rule.RotationSign);
        var r=!rule.Rotate?Matrix4x4.Identity:rule.RotationOrder switch{0=>z*x*y,1=>y*x*z,2=>x*y*z,3=>z*y*x,4=>x*z*y,_=>y*z*x};
        var t=rule.Translate?Matrix4x4.CreateTranslation(pose.Position):Matrix4x4.Identity;
        return s*r*t;
    }

    /// <summary>The vertices of one head part shape as the game's bake would leave them, in the shape's own space:
    /// morphed by the look's chargen morphs and carried by the facial bones posed from its face regions. Null when
    /// the part's files do not fit together (different vertex counts); <paramref name="notes"/> says what was used.</summary>
    public static List<Vector3>? Bake(Assets assets,Fo4NpcLook look,Fo4NpcHeadPart part,FacialBoneRegionsFile? table,Fo4FaceSkeleton? skeleton,Fo4FaceGeometryRule rule,List<string> notes,IReadOnlyList<Vector3>? plain=null,int shapeIndex=0)
    {
        if(part.Model==null||!assets.Exists(part.Model))return null;
        var basis=plain?.ToList()??Shapes(assets,part.Model).Skip(shapeIndex).FirstOrDefault().Vertices;
        if(basis==null||basis.Count==0)return null;
        var vertices=new List<Vector3>(basis);bool changed=false;
        // 1. Chargen morphs, from the part's chargen morph TRI (its third TRI slot).
        if(rule.Morphs&&look.Morphs.Count>0&&Tri(assets,part.ChargenMorph) is {} tri){
            // A TRI file and its mesh usually have the same vertices in the same order. Some differ in count (the male
            // head has 1,696 vertices, its chargen TRI 1,690): then each mesh vertex takes the morph of the TRI vertex
            // at its own position, and a mesh vertex with no TRI vertex there is not morphed.
            int[]? map=tri.NumVertices==vertices.Count?null:MapByPosition(vertices,tri.BaseVertices);
            int unmapped=map?.Count(i=>i<0)??0;
            if(map!=null&&unmapped>vertices.Count/4)notes.Add($"{part.EditorId}: {Path.GetFileName(part.ChargenMorph)} has {tri.NumVertices} vertices, the mesh {vertices.Count}, and {unmapped} of them match no TRI vertex; its morphs are left out");
            else{
                int used=0;
                foreach(var (name,weight) in MorphWeights(look)){
                    var morph=tri.GetMorph(name);if(morph==null)continue;used++;
                    for(int i=0;i<vertices.Count;i++){int from=map==null?i:map[i];if(from<0)continue;var d=morph.Vertices[from];vertices[i]+=new Vector3(d.X,d.Y,d.Z)*weight;}
                }
                if(used>0){changed=true;notes.Add($"{part.EditorId}: {used} chargen morphs from {Path.GetFileName(part.ChargenMorph)}"+(map!=null?$" (matched by position: mesh {vertices.Count} vertices, TRI {tri.NumVertices}, {unmapped} unmatched)":""));}
            }
        }
        // 2. Facial bones.
        if(rule.Regions&&look.FaceRegions.Count>0&&table!=null){
            string facePath=FaceBonesPath(part.Model);
            if(!assets.Exists(facePath))notes.Add($"{part.EditorId}: no face bones mesh ({Path.GetFileName(facePath)}); the face regions do not move it");
            else{
                var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(facePath));
                var shape=NifRenderableShape.FromNif(nif).Skip(shapeIndex).FirstOrDefault();
                if(shape==null||shape.Geometry.VertexCount!=vertices.Count)notes.Add($"{part.EditorId}: {Path.GetFileName(facePath)} has {shape?.Geometry.VertexCount} vertices, the mesh {vertices.Count}; the face regions do not move it");
                else{
                    var poses=BonePoses(look,table);
                    var changes=skeleton?.Changes(poses,rule);
                    var bones=shape.ShapeBones;var binds=shape.ShapeBoneTransforms;var skin=shape.Geometry.GetSkinning();
                    // Per bone: the matrix that carries a vertex from the shape's space to where the posed bone puts it
                    // (skin to bone, the bone's rest world transform in the mesh, then the change the pose makes).
                    var moved=new Matrix4x4[bones.Count];int posed=0;
                    Matrix4x4 toShape=Matrix4x4.Identity;bool haveShape=false;
                    for(int b=0;b<bones.Count;b++){
                        var world=M(Transform_Class.GetGlobalTransform(bones[b],nif).ToMatrix4());var bind=M(binds[b].ToMatrix4());
                        var rest=bind*world;
                        if(!haveShape&&Matrix4x4.Invert(rest,out var inverse)){toShape=inverse;haveShape=true;}
                        string name=bones[b].Name?.String??"";
                        if(changes!=null&&changes.TryGetValue(name,out var change)){moved[b]=rest*change;if(!change.IsIdentity)posed++;}
                        else if(changes==null&&poses.TryGetValue(name,out var pose)){moved[b]=bind*Delta(pose,rule)*world;posed++;}
                        else moved[b]=rest;
                    }
                    if(posed>0&&haveShape&&skin.BoneIndices!=null&&skin.WeightsPerVertex>0){
                        for(int i=0;i<vertices.Count;i++){
                            var indices=skin.GetBoneIndices(i);var weights=skin.GetBoneWeights(i);
                            Vector3 sum=Vector3.Zero;float total=0;
                            for(int k=0;k<indices.Length&&k<weights.Length;k++){
                                float w=(float)weights[k];if(w<=0||indices[k]>=moved.Length)continue;
                                sum+=Vector3.Transform(vertices[i],moved[indices[k]])*w;total+=w;
                            }
                            if(total>1e-6f)vertices[i]=Vector3.Transform(sum/total,toShape);
                        }
                        changed=true;notes.Add($"{part.EditorId}: {posed} of {bones.Count} facial bones moved by the face regions ({Path.GetFileName(facePath)})");
                    }
                }
            }
        }
        return changed?vertices:null;
    }
}
