using FO4_Base_Library;
using NiflySharp.Blocks;

namespace FO4Preview;

public static class Fo4Scene
{
    // Bone cull annotations: "CullBone.<bone>" hides a bone's subtree and "UncullBone.<bone>" shows it again. The
    // parser also takes a space or a colon as the separator, in any case.
    public static bool TryParseBoneCull(string annotation,out string bone,out bool culled)
    {
        bone="";culled=false;string text=annotation.Trim();
        foreach(var (prefix,state) in new[]{("UncullBone",false),("CullBone",true)}){
            if(!text.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)||text.Length<=prefix.Length+1||text[prefix.Length] is not ('.' or ' ' or ':'))continue;
            bone=text[(prefix.Length+1)..].Trim();culled=state;return bone.Length>0;
        }
        return false;
    }
    /// <summary>Turns an assembled weapon into what the scene mounts: one placement per part, the node moves of its
    /// remapNode keywords, and for every build part its position in the placement list. A part the build marks as a
    /// duplicate of an earlier one (same model, same place) is not placed again and maps to that earlier part. A part
    /// whose NIF is missing stays in the list with an empty model, so indexes hold.</summary>
    public static (List<WeaponPartPlacement> Parts,List<WeaponNodeMove> Moves,int[] BuildPartToPlacement) Placements(WeaponBuild build)
    {
        var parts=new List<WeaponPartPlacement>();var moves=new List<WeaponNodeMove>();var map=new int[build.Parts.Count];
        // -1 until a part is placed, so a reference to a part further down the list reads as "none" and not as part 0.
        Array.Fill(map,-1);
        int At(int buildPart)=>buildPart>=0&&buildPart<map.Length?map[buildPart]:-1;
        foreach(var p in build.Parts){
            if(p.DuplicateOf>=0&&p.DuplicateOf<p.Index){map[p.Index]=map[p.DuplicateOf];continue;}
            map[p.Index]=parts.Count;
            Dictionary<string,float>? colors=null;
            if(p.MaterialColors.Count>0){
                // Keyed by the material the shape ends up with, because the swap has renamed the shader by the time the scene looks.
                colors=new(StringComparer.Ordinal);
                foreach(var (original,color) in p.MaterialColors)colors[MaterialOverrides.MaterialKey(p.Materials.TryGetValue(original,out var final)?final:original)]=color;
            }
            parts.Add(new WeaponPartPlacement(p.Attached&&p.Exists&&p.Loaded?p.Model:"",p.Transform,p.Materials.Count>0?new Dictionary<string,string>(p.Materials,StringComparer.OrdinalIgnoreCase):null,ParentNode:p.ParentNodePart>=0?p.ParentNode:null,PaletteScale:p.ColorIndex){
                ParentPart=At(p.ParentNodePart),LocalToParentNode=p.ParentNodePart>=0?p.LocalToParentNode:null,ReplaceRootLocal=true,MaterialPaletteScales=colors,Label=p.OmodEditorId,DrivenNodes=p.DrivenNodes,DirectChildLocal=p.DirectChildLocal});
        }
        foreach(var r in build.NodeRemaps){
            if(r.Part<0||r.SocketPart<0||r.SocketParentNodePart<0)continue;
            moves.Add(new WeaponNodeMove(At(r.Part),r.Node,At(r.SocketParentNodePart),r.SocketParentNode,r.LocalToParentNode,r.Keyword));
        }
        return (parts,moves,map);
    }
    // Test assembly for the smoke: places each further NIF on the connect point of an earlier one whose name the NIF
    // lists as a child point (BSConnectPoint::Parents "P-Mag" on the receiver, BSConnectPoint::Children "P-Mag" on the
    // magazine). The weapon lane's OMOD assembly produces the same kind of list from records.
    public static List<WeaponPartPlacement> AssembleByConnectPoints(Assets assets,IReadOnlyList<string> models,List<string>? log=null)
    {
        var parts=new List<WeaponPartPlacement>();
        var points=new List<(BSConnectPointReader.ConnectPointInfo Point,OpenTK.Mathematics.Matrix4 ParentBind,bool HasNode)>();
        foreach(string model in models){
            string path=Fo4Character.MeshPath(model);
            if(!assets.Exists(path)){log?.Add("weapon part missing: "+path);continue;}
            var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(path));
            var local=OpenTK.Mathematics.Matrix4.Identity;string? parentNode=null;
            if(parts.Count>0){
                var wanted=BSConnectPointReader.ReadChildren(nif).PointNames;
                // A parent point P-Grip takes the child point C-Grip.
                static string Key(string name)=>name.Length>2&&name[1]=='-'?name[2..]:name;
                var match=points.FirstOrDefault(p=>wanted.Any(w=>Key(w).Equals(Key(p.Point.Name),StringComparison.OrdinalIgnoreCase)));
                if(match.Point==null)log?.Add($"weapon part {path}: none of its child points [{string.Join(", ",wanted)}] is on an earlier part; placed on the weapon root");
                else{
                    var point=new Transform_Class{Translation=match.Point.Translation,Rotation=BSConnectPointReader.QuatToMatrix33(match.Point.Rotation),Scale=match.Point.Scale}.ToMatrix4();
                    local=point*match.ParentBind;parentNode=match.HasNode?match.Point.ParentBoneName:null;
                    log?.Add($"weapon part {path}: on connect point {match.Point.Name} (parent node \"{match.Point.ParentBoneName}\"), offset ({local.M41:0.###}, {local.M42:0.###}, {local.M43:0.###})");
                }
            }else log?.Add($"weapon base {path}");
            var nodes=new Dictionary<string,OpenTK.Mathematics.Matrix4>(StringComparer.OrdinalIgnoreCase);
            foreach(var node in nif.Blocks.OfType<NiNode>()){string name=node.Name?.String??"";if(name.Length>0&&!nodes.ContainsKey(name))nodes[name]=Transform_Class.GetGlobalTransform(node,nif).ToMatrix4()*local;}
            foreach(var point in BSConnectPointReader.ReadParents(nif)){
                bool has=nodes.TryGetValue(point.ParentBoneName??"",out var bind);
                points.Add((point,has?bind:local,has&&!ReferenceEquals(nif.GetRootNode(),nif.Blocks.OfType<NiNode>().FirstOrDefault(n=>(n.Name?.String??"").Equals(point.ParentBoneName,StringComparison.OrdinalIgnoreCase)))));
            }
            parts.Add(new WeaponPartPlacement(path,ParticleNif.Matrix(local),ParentNode:parentNode));
        }
        return parts;
    }
    // Which float order a NIF quaternion has in NiflySharp's struct. For every NiTransformInterpolator that a controller or
    // a sequence ties to a node, the node's rest rotation matrix is compared with the matrix of the interpolator's rest
    // quaternion (and of its first rotation key), read four ways: fields as named (x,y,z,w) or as the file order
    // w,x,y,z (so x=Y, y=Z, z=W, w=X), each as the row-vector matrix or its transpose. A file whose animation starts
    // away from the node's rest pose matches none, so the counts of clear matches are what to read.
    public static IEnumerable<string> QuaternionOrderProbe(Assets assets,IReadOnlyList<string> paths)
    {
        string[] names=["fields as named, row matrix","fields as named, transposed","file order w,x,y,z, row matrix","file order w,x,y,z, transposed"];
        int files=0,failed=0,interpolators=0,noNode=0,nearIdentity=0;var best=new int[4];int none=0,ambiguous=0,onlyNamed=0,onlyFileOrder=0;var worst=new double[4];var examples=new List<string>();
        foreach(string path in paths){
            Nifcontent_Class_Manolo nif;
            try{nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(path));files++;}catch{failed++;continue;}
            var targets=new Dictionary<object,NiAVObject>(ReferenceEqualityComparer.Instance);
            foreach(var block in nif.Blocks){
                if(block is NiTimeController controller&&NifAnimation.Get(block,"Interpolator") is NiflySharp.INiRef reference&&nif.GetBlock(reference) is {} single&&nif.GetBlock(controller.Target) is NiAVObject target)targets.TryAdd(single,target);
                if(block is NiControllerSequence sequence)foreach(var binding in NifAnimation.Items(NifAnimation.Get(sequence,"ControlledBlocks"))){
                    string node=NifAnimation.Get(binding,"NodeName")?.ToString()??"";
                    if(node.Length>0&&NifAnimation.Get(binding,"Interpolator") is NiflySharp.INiRef bound&&nif.GetBlock(bound) is {} interpolator&&nif.Blocks.OfType<NiAVObject>().FirstOrDefault(n=>(n.Name?.String??"")==node) is {} named)targets.TryAdd(interpolator,named);
                }
            }
            foreach(var block in nif.Blocks.OfType<NiTransformInterpolator>()){
                interpolators++;
                if(!targets.TryGetValue(block,out var node)){noNode++;continue;}
                var r=node.Rotation;float[] rest=[r.M11,r.M12,r.M13,r.M21,r.M22,r.M23,r.M31,r.M32,r.M33];
                var sources=new List<(string What,System.Numerics.Quaternion Q)>();
                if(NifAnimation.Get(NifAnimation.Get(block,"Transform"),"Rotation") is System.Numerics.Quaternion own)sources.Add(("rest value",own));
                if(NifAnimation.Get(block,"Data") is NiflySharp.INiRef dataRef&&nif.GetBlock(dataRef) is {} data&&NifAnimation.Items(NifAnimation.Get(data,"QuaternionKeys")).FirstOrDefault() is {} key&&NifAnimation.Get(key,"Value") is System.Numerics.Quaternion first)sources.Add(("first key",first));
                foreach(var (what,q) in sources){
                    if(q.X<-1e30f||q.LengthSquared()<0.01f)continue;
                    var errors=new double[4];
                    for(int c=0;c<4;c++){
                        var m=System.Numerics.Matrix4x4.CreateFromQuaternion(System.Numerics.Quaternion.Normalize(c<2?q:new System.Numerics.Quaternion(q.Y,q.Z,q.W,q.X)));
                        float[] made=c%2==0?[m.M11,m.M12,m.M13,m.M21,m.M22,m.M23,m.M31,m.M32,m.M33]:[m.M11,m.M21,m.M31,m.M12,m.M22,m.M32,m.M13,m.M23,m.M33];
                        errors[c]=Enumerable.Range(0,9).Max(i=>Math.Abs(made[i]-rest[i]));
                    }
                    int matches=errors.Count(e=>e<1e-3);
                    if(matches==0){none++;continue;}
                    bool named=errors[0]<1e-3||errors[1]<1e-3,fileOrder=errors[2]<1e-3||errors[3]<1e-3;
                    if(named&&!fileOrder)onlyNamed++;else if(fileOrder&&!named)onlyFileOrder++;
                    if(matches>1){ambiguous++;if(errors.All(e=>e<1e-3))nearIdentity++;continue;}
                    int winner=Array.FindIndex(errors,e=>e<1e-3);best[winner]++;worst[winner]=Math.Max(worst[winner],errors[winner]);
                    if(examples.Count<12)examples.Add(FormattableString.Invariant($"{path}: node {node.Name} {what} raw fields ({q.X:0.####}, {q.Y:0.####}, {q.Z:0.####}, {q.W:0.####}) matches \"{names[winner]}\" with error {errors[winner]:0.#######}; the other readings miss by {string.Join(", ",errors.Where((_,i)=>i!=winner).Select(e=>e.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)))}"));
                }
            }
        }
        yield return $"quaternion order probe: {files} NIFs read ({failed} failed), {interpolators} NiTransformInterpolator blocks, {noNode} with no node found";
        for(int c=0;c<4;c++)yield return FormattableString.Invariant($"  only \"{names[c]}\" reproduces the node's rest rotation: {best[c]} (worst error {worst[c]:0.########})");
        yield return $"  by field order alone, whichever way the matrix is laid out: only the file order w,x,y,z fits {onlyFileOrder}, only the fields as named fit {onlyNamed}";
        yield return $"  more than one reading fits (symmetric rotation): {ambiguous}, of which every reading fits: {nearIdentity}; no reading fits (the animation starts away from rest): {none}";
        foreach(string example in examples)yield return "  "+example;
    }
    // For a NIF: how many shapes it has, how many are skinned, the bones those use, and the names of the nodes its
    // unskinned shapes hang under.
    public static (int Shapes,int SkinnedShapes,List<string> Bones,List<string> ParentNodes) SkinSummary(Assets assets,string path)
    {
        var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(path));
        var parents=new Dictionary<int,NiNode>();
        foreach(var node in nif.Blocks.OfType<NiNode>())foreach(int index in node.Children.Indices)if(index>=0)parents[index]=node;
        int shapes=0,skinned=0;var bones=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var nodes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<nif.Blocks.Count;i++){
            if(nif.Blocks[i] is not NiflySharp.INiShape shape)continue;
            shapes++;
            if(shape.SkinInstanceRef!=null&&shape.SkinInstanceRef.Index>=0){
                skinned++;
                if(nif.GetBlock(shape.SkinInstanceRef) is BSSkin_Instance skin)foreach(int b in skin.Bones.Indices)if(b>=0&&nif.Blocks[b] is NiAVObject bone)bones.Add(bone.Name?.String??"");
            }else if(parents.TryGetValue(i,out var parent))nodes.Add(parent.Name?.String??"");
        }
        return (shapes,skinned,bones.ToList(),nodes.ToList());
    }
    // Whether a fully skinned model was made for another body than this skeleton: none of its skin bones is in the
    // skeleton, or every one that is sits far from where the skeleton has that bone (a Mr Handy hat is skinned to a
    // bone called Chest that rests 22 units below and 29 in front of a human's). Returns the reason, or null.
    public static string? SkinnedForAnotherBody(Assets assets,string path,SkeletonInstance skeleton,float limit=12)
    {
        var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(path));
        int shapes=0,skinned=0;var bones=new Dictionary<string,NiNode>(StringComparer.OrdinalIgnoreCase);
        foreach(var block in nif.Blocks){
            if(block is not NiflySharp.INiShape shape)continue;
            shapes++;
            if(shape.SkinInstanceRef==null||shape.SkinInstanceRef.Index<0||nif.GetBlock(shape.SkinInstanceRef) is not BSSkin_Instance skin)continue;
            skinned++;
            foreach(int b in skin.Bones.Indices)if(b>=0&&b<nif.Blocks.Count&&nif.Blocks[b] is NiNode bone&&(bone.Name?.String??"").Length>0)bones.TryAdd(bone.Name!.String,bone);
        }
        if(shapes==0||skinned<shapes||bones.Count==0)return null;
        int known=0;float nearest=float.MaxValue;
        foreach(var (name,node) in bones){
            if(!skeleton.SkeletonDictionary.TryGetValue(name,out var own))continue;
            known++;
            var a=Transform_Class.GetGlobalTransform(node,nif).Translation;var b=own.OriginalGetGlobalTransform.Translation;
            nearest=Math.Min(nearest,(a-b).Length());
        }
        if(known==0)return $"its skin bones ({string.Join(", ",bones.Keys.Take(4))}) are not in this skeleton";
        return nearest>limit?FormattableString.Invariant($"its skin bones ({string.Join(", ",bones.Keys.Take(4))}) rest {nearest:0.#} units or more from this skeleton's bones of those names"):null;
    }
    // Shape names of dismemberment caps, by name only: "...Cap" or "...Caps" before the ":n" suffix. The game hides them
    // through the segment data of the dismember skin instance, which this build does not read.
    public static bool IsGoreCap(string shapeName)
    {
        string name=shapeName;int colon=name.LastIndexOf(':');if(colon>0)name=name[..colon];
        return name.EndsWith("Cap",StringComparison.OrdinalIgnoreCase)||name.EndsWith("Caps",StringComparison.OrdinalIgnoreCase);
    }
    // A dismemberment cap by its name or by what it is made of: the caps of creatures whose shapes are not named
    // "...Cap" (Brahmin, Radstag) use a gore material or the meat tile textures.
    public static bool IsGoreShape(IRenderableShape shape)
    {
        if(IsGoreCap(shape.ShapeName))return true;
        static bool Gore(string? text)=>!string.IsNullOrEmpty(text)&&(text.Contains("gore",StringComparison.OrdinalIgnoreCase)||text.Contains("meattile",StringComparison.OrdinalIgnoreCase)||text.Contains("meatcap",StringComparison.OrdinalIgnoreCase));
        if(Gore((shape.NifShader as NiObjectNET)?.Name?.String))return true;
        if(shape.NifShader is BSLightingShaderProperty lit&&shape.NifContent.GetBlock(lit.TextureSetRef) is BSShaderTextureSet set&&set.Textures.Count>0&&Gore(set.Textures[0].Content))return true;
        return false;
    }
    // The node tree of a NIF with each shape's skin bones and material name, for probing how a model is built.
    public static IEnumerable<string> DescribeNif(Assets assets,string path)
    {
        path=Assets.Normalize(path);
        if(!assets.Exists(path)){yield return "nif missing: "+path;yield break;}
        var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(path));
        yield return $"nif {path}: {nif.Blocks.Count} blocks";
        var lines=new List<string>();
        void Walk(NiAVObject node,int depth){
            var t=node.Translation;string line=new string(' ',depth*2)+node.GetType().Name+" \""+node.Name+"\" t=("+t.X.ToString("0.###")+","+t.Y.ToString("0.###")+","+t.Z.ToString("0.###")+") s="+node.Scale.ToString("0.###")+" flags=0x"+Convert.ToUInt32(NifAnimation.Get(node,"Flags")??0u).ToString("X");
            var r=node.Rotation;
            if(Math.Abs(r.M11-1)>1e-4||Math.Abs(r.M22-1)>1e-4||Math.Abs(r.M33-1)>1e-4)line+=FormattableString.Invariant($" r=[{r.M11:0.###} {r.M12:0.###} {r.M13:0.###}; {r.M21:0.###} {r.M22:0.###} {r.M23:0.###}; {r.M31:0.###} {r.M32:0.###} {r.M33:0.###}]");
            if(node is NiCamera camera)line+=FormattableString.Invariant($" frustum L{camera.FrustumLeft:0.###} R{camera.FrustumRight:0.###} T{camera.FrustumTop:0.###} B{camera.FrustumBottom:0.###} near {camera.FrustumNear:0.###} far {camera.FrustumFar:0.###}");
            if(node is NiflySharp.INiShape shape){
                var shader=nif.GetBlock(shape.ShaderPropertyRef) as NiflySharp.INiShader;
                line+=" skinned="+(shape.SkinInstanceRef!=null&&shape.SkinInstanceRef.Index>=0)+" verts="+shape.VertexCount+" material=\""+(shader as NiObjectNET)?.Name+"\" shader="+shader?.GetType().Name;
                if(nif.GetBlock(shape.SkinInstanceRef) is BSSkin_Instance skin)line+=" bones=["+string.Join(",",skin.Bones.Indices.Select(i=>(nif.Blocks[i] as NiAVObject)?.Name?.ToString()))+"]";
            }
            lines.Add(line);
            if(node is NiNode parent)foreach(int child in parent.Children.Indices)if(child>=0&&nif.Blocks[child] is NiAVObject next)Walk(next,depth+1);
        }
        if(nif.Blocks.Count>0&&nif.Blocks[0] is NiAVObject root)Walk(root,0);
        foreach(var extra in nif.Blocks.OfType<NiExtraData>())lines.Add("  extra "+extra.GetType().Name+" \""+extra.Name+"\""+(extra is NiStringExtraData s?" = "+s.StringData:""));
        foreach(string line in lines)yield return line;
    }
}
