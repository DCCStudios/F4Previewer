using System.Numerics;
using FO4_Base_Library;
using NiflySharp;
using NiflySharp.Blocks;

namespace FO4Preview;

// What the assembler needs from one part NIF: its object tree as the game loads it, its connect points, its named
// nodes and the material each shape names.
//
// The game reads connect points as extra data of a node: BSConnectPoint::Parents under the name "CPA" (the sockets,
// looked up on whichever node the search is standing on, 1.10.163 RVA 0x1D68AE0) and BSConnectPoint::Children under
// the name "CPT" (the plugs and the skinned byte, looked up on the root of the part being attached, 0x1D67DC0).
// A part whose root has no CPT at all is a different case from a part whose CPT lists no name: see Fo4Weapon.cs.
//
// Matrix convention used by everything in Fo4Weapon*.cs: System.Numerics row vectors, v' = v * M, translation in
// M41..M43, and a child's transform is multiplied on the left of its parent's (world = local * parentWorld).
// A NIF stores a node rotation as the Gamebryo matrix G (parent = G * child for column vectors) in the file order
// G11 G12 G13 G21.. . NiflySharp names those floats M11 M21 M31 M12.., so its Matrix33 is G transposed, which is
// exactly the row vector matrix: new Matrix4x4(M11,M12,M13,0, M21,M22,M23,0, M31,M32,M33,0, Tx,Ty,Tz,1).
// A connect point stores a quaternion as w,x,y,z (the game reads w at +0x18 of the entry). NiflySharp reads four
// floats into X,Y,Z,W without reordering, so the real quaternion is (x=Y, y=Z, z=W, w=X), and
// Matrix4x4.CreateFromQuaternion of it is the row vector matrix.

/// <summary>One entry of BSConnectPoint::Parents: a named socket ("P-Barrel") fixed to a node of this NIF.</summary>
public sealed class Fo4ConnectPoint
{
    /// <summary>Socket name as written, for example "P-Barrel".</summary>
    public string Name="";
    /// <summary>Name of the node the socket hangs from. Empty means the node that carries the socket.</summary>
    public string ParentNode="";
    public Quaternion Rotation=Quaternion.Identity;
    public Vector3 Translation;
    public float Scale=1;
    /// <summary>True when <see cref="ParentNode"/> names a node of this NIF.</summary>
    public bool ParentNodeFound;
    /// <summary>Socket to its parent node: scale, then rotation, then translation. A part mounted on the socket gets
    /// exactly this as its root's local transform (0x1D67355 onward stores rotation, translation and scale).</summary>
    public Matrix4x4 Local=>Matrix4x4.CreateScale(Scale)*Matrix4x4.CreateFromQuaternion(Rotation)*Matrix4x4.CreateTranslation(Translation);
    /// <summary>Socket to the NIF root node's space: Local * (parent node chain up to, not including, the root).</summary>
    public Matrix4x4 ToRoot=Matrix4x4.Identity;
    /// <summary>Index in <see cref="Fo4NifInfo.Tree"/> of the node whose extra data holds the socket.</summary>
    public int Carrier;
}

/// <summary>One object of a part NIF's tree: a node, or a leaf (a shape, a particle system). A leaf is listed because a
/// lookup by name walks over it like over a node and can stop on it.</summary>
public sealed class Fo4NifNode
{
    /// <summary>Position in <see cref="Fo4NifInfo.Tree"/>: depth first, an object before its children, children in the
    /// order of the file's children array.</summary>
    public int Index;
    /// <summary>Index of the parent, -1 for the root.</summary>
    public int Parent=-1;
    public string Name="";
    public bool IsNode;
    /// <summary>The file stores a BSFadeNode here. The root of a loaded weapon part is a fade node whatever the file says.</summary>
    public bool Fade;
    /// <summary>Position among the nodes alone, in the same order, -1 for a leaf. The scene lists a part's nodes in this order.</summary>
    public int NodeOrdinal=-1;
    public Matrix4x4 Local=Matrix4x4.Identity;
    /// <summary>The children array as stored: an index into the tree per slot, -1 for an empty slot.</summary>
    public int[] Slots=[];
    /// <summary>The BSConnectPoint::Parents this node carries, or null when it carries none.</summary>
    public List<Fo4ConnectPoint>? Sockets;
}

public sealed class Fo4NifShape
{
    public string Name="";
    /// <summary>The shader property's name, which in Fallout 4 is the BGSM / BGEM path. Empty when the shape has none.</summary>
    public string Material="";
    public bool Skinned;
    public string[] Bones=[];
    /// <summary>Name of the node the shape hangs from.</summary>
    public string ParentNode="";
    /// <summary>Centre of the shape's bounding sphere in the NIF root node's space, and its radius.</summary>
    public Vector3 Center;
    public float Radius;
}

public sealed class Fo4NifInfo
{
    public string Path="";
    public bool Exists,Loaded;
    public string? Error;
    /// <summary>Material files the model names that could not be read. The model still loads; those shapes use their shader block.</summary>
    public string[] MaterialErrors=[];
    public string RootName="";
    /// <summary>The root node's sockets (its BSConnectPoint::Parents). <see cref="Tree"/> has every node's.</summary>
    public List<Fo4ConnectPoint> Parents=[];
    /// <summary>BSConnectPoint::Children names of the root as written, for example "C-Barrel".</summary>
    public List<string> Children=[];
    /// <summary>The root carries a BSConnectPoint::Children block, with or without names in it.</summary>
    public bool HasPlugData;
    /// <summary>The Skinned byte of BSConnectPoint::Children.</summary>
    public bool ChildrenSkinned;
    /// <summary>Connect point blocks whose extra data name is not the "CPA" or "CPT" the game asks for by name.</summary>
    public int ConnectDataMisnamed;
    /// <summary>The object tree from the root, as loaded. Empty when the NIF did not load.</summary>
    public List<Fo4NifNode> Tree=[];
    /// <summary>Every named node, with its transform to the root node's own space: the root maps to identity and its
    /// local transform (<see cref="RootLocal"/>) is left out, because a part's placement replaces it.</summary>
    public Dictionary<string,Matrix4x4> Nodes=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The root node's local transform as stored in the file.</summary>
    public Matrix4x4 RootLocal=Matrix4x4.Identity;
    /// <summary>Parent node name of every named node; the root maps to "".</summary>
    public Dictionary<string,string> NodeParents=new(StringComparer.OrdinalIgnoreCase);
    public List<Fo4NifShape> Shapes=[];
    public Vector3 BoundsMin,BoundsMax;
    public bool HasBounds;

    /// <summary>Every socket of the NIF, the root's first, then those of the other nodes in tree order.</summary>
    public IEnumerable<Fo4ConnectPoint> AllSockets=>Tree.Where(n=>n.Sockets!=null).SelectMany(n=>n.Sockets!);

    /// <summary>The two parts the game compares a connect point name by (0x1D67B50): the first two characters are
    /// dropped whatever they are, the text up to the first ',' or '|' is the tail and the text after it is the
    /// variant. Null for a name shorter than two characters, which the game reads past the end of.</summary>
    public static (string Tail,string Variant)? Split(string name)
    {
        if(name.Length<2)return null;
        string rest=name[2..];int cut=rest.IndexOfAny([',','|']);
        return cut<0?(rest,""):(rest[..cut],rest[(cut+1)..]);
    }
    /// <summary>The tail alone, or the whole name when it is too short to have one. For reports and loose lookups;
    /// the assembly itself goes through <see cref="Split"/>.</summary>
    public static string Tail(string name)=>Split(name)?.Tail??name;
    /// <summary>The tail as this tool cut it before the game's own rule was read: "P-" or "C-" removed only when the
    /// name starts with one of them. Kept to tell which parts the old reading placed differently.</summary>
    public static string TailByPrefix(string name)=>name.Length>=2&&(name[0] is 'P' or 'p' or 'C' or 'c')&&name[1]=='-'?name[2..]:name;

    public static Matrix4x4 Local(NiAVObject node)
    {
        var r=node.Rotation;var t=node.Translation;float s=node.Scale;
        return new Matrix4x4(r.M11*s,r.M12*s,r.M13*s,0,r.M21*s,r.M22*s,r.M23*s,0,r.M31*s,r.M32*s,r.M33*s,0,t.X,t.Y,t.Z,1);
    }

    public static Fo4NifInfo Read(string path,byte[]? bytes)
    {
        var info=new Fo4NifInfo{Path=path,Exists=bytes!=null};
        if(bytes==null)return info;
        try{
            var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(bytes);info.MaterialErrors=nif.MaterialLoadErrors.ToArray();
            var root=nif.GetRootNode();
            if(root==null){info.Error="no root node";return info;}
            info.RootName=root.Name?.String??"";info.RootLocal=Local(root);
            var parentOf=new Dictionary<INiObject,NiNode>();
            foreach(var node in nif.Blocks.OfType<NiNode>())foreach(int index in node.Children.Indices)
                if(index>=0&&index<nif.Blocks.Count)parentOf.TryAdd(nif.Blocks[index],node);
            var world=new Dictionary<INiObject,Matrix4x4>();
            Matrix4x4 World(NiAVObject node,int depth=0)
            {
                if(world.TryGetValue(node,out var known))return known;
                var m=ReferenceEquals(node,root)?Matrix4x4.Identity:Local(node);
                if(depth<256&&parentOf.TryGetValue(node,out var parent))m*=World(parent,depth+1);
                return world[node]=m;
            }
            foreach(var node in nif.Blocks.OfType<NiNode>()){
                string name=node.Name?.String??"";
                if(name.Length==0||info.Nodes.ContainsKey(name))continue;
                info.Nodes[name]=World(node);
                info.NodeParents[name]=parentOf.TryGetValue(node,out var parent)?parent.Name?.String??"":"";
            }
            // The tree from the root, with each node's own connect points.
            var placed=new HashSet<INiObject>(ReferenceEqualityComparer.Instance);int ordinal=0;
            int Add(NiAVObject block,int parent,int depth)
            {
                var entry=new Fo4NifNode{Index=info.Tree.Count,Parent=parent,Name=block.Name?.String??"",Local=Local(block)};
                info.Tree.Add(entry);placed.Add(block);
                if(block is not NiNode node)return entry.Index;
                entry.IsNode=true;entry.Fade=block is BSFadeNode;entry.NodeOrdinal=ordinal++;
                if(node.ExtraDataList!=null)foreach(var reference in node.ExtraDataList.References){
                    var extra=nif.GetBlock(reference);
                    if(extra is BSConnectPoint_Parents parents){
                        if(!"CPA".Equals(parents.Name?.String,StringComparison.OrdinalIgnoreCase))info.ConnectDataMisnamed++;
                        entry.Sockets??=[];
                        if(parents.ConnectPoints!=null)foreach(var cp in parents.ConnectPoints){
                            var q=cp.Rotation;
                            var point=new Fo4ConnectPoint{Name=cp.Name?.Content??"",ParentNode=cp.Parent?.Content??"",Translation=cp.Translation,Scale=cp.Scale,Carrier=entry.Index,
                                Rotation=q.LengthSquared()<1e-12f?Quaternion.Identity:Quaternion.Normalize(new Quaternion(q.Y,q.Z,q.W,q.X))};
                            point.ParentNodeFound=info.Nodes.TryGetValue(point.ParentNode,out var parentWorld);
                            point.ToRoot=point.Local*(point.ParentNodeFound?parentWorld:World(node));
                            entry.Sockets.Add(point);
                        }
                    }
                    else if(extra is BSConnectPoint_Children children&&entry.Index==0){
                        if(!"CPT".Equals(children.Name?.String,StringComparison.OrdinalIgnoreCase))info.ConnectDataMisnamed++;
                        info.HasPlugData=true;
                        if(children.Skinned.HasValue&&children.Skinned.Value)info.ChildrenSkinned=true;
                        if(children.PointName!=null)foreach(var name in children.PointName)if(!string.IsNullOrEmpty(name?.Content))info.Children.Add(name.Content);
                    }
                }
                var slots=node.Children.Indices.ToArray();entry.Slots=new int[slots.Length];
                for(int i=0;i<slots.Length;i++){
                    int at=slots[i];
                    entry.Slots[i]=depth<256&&at>=0&&at<nif.Blocks.Count&&nif.Blocks[at] is NiAVObject child&&!placed.Contains(child)?Add(child,entry.Index,depth+1):-1;
                }
                return entry.Index;
            }
            Add(root,-1,0);
            info.Parents=info.Tree[0].Sockets??[];
            foreach(var shape in nif.GetShapes()){
                var s=new Fo4NifShape{Name=(shape as NiObjectNET)?.Name?.String??"",Material=(nif.GetShader(shape) as NiObjectNET)?.Name?.String??""};
                try{var bones=nif.GetShapeBoneNames(shape);if(bones!=null&&bones.Count>0){s.Skinned=true;s.Bones=bones.ToArray();}}catch(Exception){ }
                if(shape is INiObject o&&parentOf.TryGetValue(o,out var holder))s.ParentNode=holder.Name?.String??"";
                // Diagnostic only. The sphere centre is read as being in the space of the shape's parent node; with that
                // reading the missile shape of the missile launcher barrel sits 0.014 units from the P-Missile socket.
                if(shape is NiAVObject av){var holderWorld=parentOf.TryGetValue(av,out var h)?World(h):Matrix4x4.Identity;s.Center=Vector3.Transform(shape.Bounds.Center,holderWorld);s.Radius=shape.Bounds.Radius;}
                info.Shapes.Add(s);
            }
            info.Loaded=true;
        }catch(Exception ex){info.Error=ex.GetType().Name+": "+ex.Message;}
        return info;
    }
}
