using FO4_Base_Library;
using NiflySharp.Blocks;
using M4=OpenTK.Mathematics.Matrix4;
using V3=OpenTK.Mathematics.Vector3;

namespace FO4Preview;

// A Fallout 4 weapon: one or more NIFs under the skeleton's WEAPON bone. The game attaches the base NIF's root to that
// bone and each further part to a connect point of an earlier part. Its animation graph then writes the clip's bone
// transforms into every node of the actor's 3D that carries a skeleton bone's name, weapon nodes included
// (WeaponBolt, WeaponMagazine, WeaponTrigger, WeaponExtra1..3, WeaponOptics1..2). The vanilla weapon meshes checked
// are not skinned: each moving piece is a plain shape under such a node. So the scene keeps the node tree of every
// part and, per frame, gives a node the local transform of the posed skeleton bone with its name when the clip has a
// track for it, and the NIF's own local transform otherwise. A bone name can be in several parts at once (in mod-made
// guns WeaponMagazine is often only in the magazine NIF, in vanilla ones in the receiver), so every node of that name
// in every part is driven. Skinned weapon shapes take the normal skinning path.
public sealed partial class Scene
{
    sealed class RigNode
    {
        public string Name="";public RigNode? Parent;public RigPart Part=null!;
        // Local: the node's local transform as the rig uses it (a moved node has the move's). BindInNif: the node in its
        // NIF's own space, root local included, which is the space the renderer's base mesh transforms are in.
        public M4 Local,BindInNif,BindInWeapon;public HierarchiBone_class? Bone;
        // SkeletonBone: the actor's skeleton had a bone of this name before any weapon node was merged into it.
        public bool SkeletonBone,Moved;
        public long Frame=-1;public M4 Live;
    }
    sealed class RigPart
    {
        public WeaponPartPlacement Placement=null!;public int Index;public RigNode Root=null!;public RigNode? Attach;public M4 AttachOffset,Local;
        public List<RigNode> Nodes=[];public List<IRenderableShape> Shapes=[];public string Path="";
        public RigNode? Find(string? name)=>string.IsNullOrEmpty(name)?null:Nodes.FirstOrDefault(n=>n.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
    }
    readonly List<WeaponPartPlacement> weaponPartRequests=[];
    readonly List<WeaponNodeMove> weaponNodeMoves=[];
    readonly List<RigPart> weaponParts=[];
    readonly Dictionary<IRenderableShape,(RigNode Node,M4 InverseBind)> rigShapes=new(ReferenceEqualityComparer.Instance);
    readonly HashSet<IRenderableShape> weaponBloodShapes=new(ReferenceEqualityComparer.Instance);
    readonly HashSet<string> culledBones=new(StringComparer.OrdinalIgnoreCase);
    HashSet<string> posedBones=new(StringComparer.OrdinalIgnoreCase);
    long rigFrame;
    public IReadOnlyList<WeaponPartPlacement> WeaponParts=>weaponPartRequests;
    public IReadOnlyList<WeaponNodeMove> WeaponNodeMoves=>weaponNodeMoves;
    public int WeaponRigShapes=>rigShapes.Count;
    public int WeaponSkinnedShapes{get;private set;}
    /// <summary>How many of <see cref="WeaponNodeMoves"/> took effect in the last build. The others named a part or a
    /// node that is not there; the actor report's notes say which.</summary>
    public int WeaponNodeMovesApplied{get;private set;}
    /// <summary>Material swaps the last build applied to weapon parts (shaders whose material path changed).</summary>
    public int WeaponMaterialSwapsApplied{get;private set;}
    /// <summary>Weapon shapes whose material is the blood overlay (materials\blood\...): a second skin over the blade
    /// or the bat that the game only fades in once the weapon has drawn blood. Drawn as it stands it covers the weapon
    /// in opaque red, so it stays hidden unless <see cref="ShowWeaponBlood"/> is set.</summary>
    public int WeaponBloodShapes=>weaponBloodShapes.Count;
    bool showWeaponBlood;public bool ShowWeaponBlood{get=>showWeaponBlood;set{showWeaponBlood=value;view.UpdateRequired=true;view.Invalidate();}}
    /// <summary>Weapon nodes that carry a skeleton bone's name, so a clip track with that name moves them.</summary>
    public IEnumerable<string> WeaponBoneNodes=>weaponParts.SelectMany(p=>p.Nodes).Where(n=>n.Bone!=null&&n!=n.Part.Root).Select(n=>n.Name).Distinct(StringComparer.OrdinalIgnoreCase);
    /// <summary>Of <see cref="WeaponBoneNodes"/>, the ones the bound clip has a track for at the current time.</summary>
    public IEnumerable<string> WeaponDrivenNodes=>WeaponBoneNodes.Where(posedBones.Contains);

    // ---- Weapon by record ----
    GameRecord? weaponRecord;Fo4Selection? weaponSelection;Fo4WeaponAssembler? weaponAssembler;long weaponAssemblerRevision=-1;int[] weaponBuildParts=[];
    /// <summary>The WEAP record shown through <see cref="SetWeapon"/>, or null.</summary>
    public GameRecord? WeaponRecord=>weaponRecord;
    /// <summary>The assembled weapon on show: from <see cref="SetWeapon"/>, <see cref="ChooseWeaponMod"/> or
    /// <see cref="SetWeaponBuild"/>. Null after <see cref="SetWeaponParts"/> or with no weapon.</summary>
    public WeaponBuild? WeaponBuild{get;private set;}
    /// <summary>The actor is the player: a third person weapon then uses the player's models (MOD4, "_1" files) as the
    /// game does. Off shows an NPC's weapon. Takes effect on the next <see cref="SetWeapon"/> or actor rebuild.</summary>
    public bool WeaponAsPlayer{get;set;}
    /// <summary>The assembler over the scene's records and mounted files. Null when the scene has no records.</summary>
    public Fo4WeaponAssembler? WeaponAssembler
    {
        get{
            if(records==null)return null;
            long revision=records.Revision*1000003+assets.Revision;
            if(weaponAssembler==null||weaponAssemblerRevision!=revision){weaponAssembler=new Fo4WeaponAssembler(records,assets);weaponAssemblerRevision=revision;}
            weaponAssembler.PlayerModels=WeaponAsPlayer;
            return weaponAssembler;
        }
    }
    /// <summary>Shows a weapon by its WEAP record with the given mods (null: the record's default template), assembled
    /// for the view <see cref="FirstPerson"/> names, and rebuilds the actor if one is loaded. A later change of
    /// <see cref="FirstPerson"/> followed by <see cref="RebuildFo4Actor"/> assembles it again for the other view.
    /// Null removes the weapon. Returns the build, whose Issues list says what could not be done.</summary>
    public WeaponBuild? SetWeapon(GameRecord? weapon,Fo4Selection? selection=null)
    {
        weaponRecord=weapon;weaponSelection=selection;
        if(weapon==null||WeaponAssembler is not {} assembler){weaponRecord=null;weaponSelection=null;SetBuildRequests(null);if(fo4Race!=null)RebuildFo4Actor();return null;}
        var build=assembler.Build(weapon,selection,FirstPerson);weaponSelection=build.Selection;
        SetBuildRequests(build);
        if(fo4Race!=null)RebuildFo4Actor();
        return build;
    }
    /// <summary>The mods installed on the shown weapon, or null.</summary>
    public Fo4Selection? WeaponSelection=>weaponSelection;
    /// <summary>The attach points the shown weapon offers with what is installed now, each with the mods that fit it.</summary>
    public IReadOnlyList<Fo4AttachPointInfo> WeaponAttachPoints()=>weaponRecord!=null&&WeaponAssembler is {} assembler?assembler.AttachPoints(weaponRecord,weaponSelection):[];
    /// <summary>Installs a mod on an attach point of the shown weapon (null empties the point) and shows the result.
    /// <paramref name="attachPoint"/> is <see cref="Fo4AttachPointInfo.Keyword"/>, <paramref name="omodKey"/> is
    /// <see cref="Fo4ModOption.Key"/>.</summary>
    public WeaponBuild? ChooseWeaponMod(string attachPoint,string? omodKey)
    {
        if(weaponRecord==null||WeaponAssembler is not {} assembler)return null;
        return SetWeapon(weaponRecord,assembler.Choose(weaponRecord,weaponSelection??assembler.DefaultSelection(weaponRecord),attachPoint,omodKey));
    }
    /// <summary>Shows an assembled weapon as it is. The scene does not assemble it again when <see cref="FirstPerson"/>
    /// changes; use <see cref="SetWeapon"/> for that.</summary>
    public void SetWeaponBuild(WeaponBuild? build)
    {
        weaponRecord=null;weaponSelection=null;SetBuildRequests(build);
        if(fo4Race!=null)RebuildFo4Actor();
    }
    /// <summary>Position in <see cref="WeaponParts"/> of a part of <see cref="WeaponBuild"/>, or -1. A part the build
    /// marks as a duplicate of an earlier one gives that earlier part's position.</summary>
    public int WeaponPartIndexOfBuildPart(int buildPart)=>buildPart>=0&&buildPart<weaponBuildParts.Length?weaponBuildParts[buildPart]:-1;
    void SetBuildRequests(WeaponBuild? build)
    {
        WeaponBuild=build;weaponPartRequests.Clear();weaponNodeMoves.Clear();weaponBuildParts=[];
        if(build==null)return;
        var (parts,moves,map)=Fo4Scene.Placements(build);
        weaponPartRequests.AddRange(parts);weaponNodeMoves.AddRange(moves);weaponBuildParts=map;
    }
    // A weapon shown by record follows the view: BuildFo4Actor comes through here before it loads the parts.
    void RefreshWeaponBuild()
    {
        if(weaponRecord==null||WeaponBuild==null||WeaponBuild.FirstPerson==FirstPerson&&WeaponBuild.Player==(FirstPerson||WeaponAsPlayer)||WeaponAssembler is not {} assembler)return;
        SetBuildRequests(assembler.Build(weaponRecord,weaponSelection,FirstPerson));
    }

    /// <summary>Sets the weapon the actor holds as a list of placed NIFs and rebuilds the actor if one is loaded. An empty
    /// list removes the weapon. <paramref name="moves"/> reparent nodes once every part is in place.</summary>
    public void SetWeaponParts(IReadOnlyList<WeaponPartPlacement> parts,IReadOnlyList<WeaponNodeMove>? moves=null)
    {
        var list=parts.ToArray();var moved=moves?.ToArray()??[];
        weaponRecord=null;weaponSelection=null;WeaponBuild=null;weaponBuildParts=[];
        weaponPartRequests.Clear();weaponPartRequests.AddRange(list);weaponNodeMoves.Clear();weaponNodeMoves.AddRange(moved);
        if(fo4Race!=null)RebuildFo4Actor();
    }
    static M4 ToRender(System.Numerics.Matrix4x4 m)=>new(m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44);
    // Culls that came from a clip's events do not outlive the weapon they were set on: the next SetTime works them out
    // again. Culls set by hand (ClipDrivesBoneCulls off) stay.
    void ClearWeaponRig(){weaponParts.Clear();rigShapes.Clear();weaponBloodShapes.Clear();WeaponSkinnedShapes=0;WeaponNodeMovesApplied=0;WeaponMaterialSwapsApplied=0;if(ClipDrivesBoneCulls)culledBones.Clear();}
    void AddWeaponPartModels(Fo4ActorReport report)
    {
        ClearWeaponRig();RefreshWeaponBuild();
        Skeleton.SkeletonDictionary.TryGetValue("WEAPON",out var weaponBone);
        if(weaponPartRequests.Count>0&&weaponBone==null)report.Notes.Add("The skeleton has no WEAPON bone; the weapon is placed at the actor root.");
        // Bone names of the actor itself. Weapon nodes merged into the skeleton further down are not among them.
        var skeletonNames=new HashSet<string>(Skeleton.SkeletonDictionary.Keys,StringComparer.OrdinalIgnoreCase);
        foreach(var request in weaponPartRequests){
            var part=new RigPart{Placement=request,Index=weaponParts.Count,Local=ToRender(request.Local)};weaponParts.Add(part);
            // A part with no model (a record without one, or a NIF that is not there) keeps its place in the list as a
            // bare root, so the indexes the other parts and the node moves use stay right.
            void Bare(){part.Root=new RigNode{Part=part,Local=M4.Identity,BindInNif=M4.Identity,BindInWeapon=part.Local};part.Nodes.Add(part.Root);}
            // The node the part hangs from. Bind transforms are in weapon space at rest.
            if(request.ParentPart>=0&&request.ParentPart<part.Index){
                var holder=weaponParts[request.ParentPart];part.Attach=holder.Find(request.ParentNode)??holder.Root;
            }else if(!string.IsNullOrEmpty(request.ParentNode)){
                part.Attach=weaponParts.Take(part.Index).SelectMany(p=>p.Nodes).FirstOrDefault(n=>n.Name.Equals(request.ParentNode,StringComparison.OrdinalIgnoreCase));
                if(part.Attach==null)report.Notes.Add($"{request.Model}: parent node {request.ParentNode} is in no earlier part; the part hangs from the weapon root.");
            }
            part.AttachOffset=part.Attach==null?part.Local:request.LocalToParentNode is {} given?ToRender(given):part.Local*part.Attach.BindInWeapon.Inverted();
            if(string.IsNullOrEmpty(request.Model)){Bare();continue;}
            string path=Fo4Character.MeshPath(request.Model);part.Path=path;
            if(!assets.Exists(path)){report.MissingModels.Add(path);Diagnostics.Add("Missing weapon part: "+path);Bare();continue;}
            int before=shapes.Count,swapsBefore=MaterialSwapsApplied;
            AddModel(path,weapon:true,materialSwaps:request.MaterialSwaps);
            WeaponMaterialSwapsApplied+=MaterialSwapsApplied-swapsBefore;
            var nif=lastModelNif;if(nif==null||nif.GetRootNode() is not NiNode root){report.Notes.Add(path+" did not load.");Bare();continue;}
            var byBlock=new Dictionary<NiNode,RigNode>(ReferenceEqualityComparer.Instance);
            void Walk(NiNode node,RigNode? parent){
                var local=new Transform_Class(node).ToMatrix4();
                var rig=new RigNode{Name=node.Name?.String??"",Parent=parent,Part=part,Local=local};
                rig.BindInNif=parent==null?local:local*parent.BindInNif;
                // With the root's own local dropped, the rest of the NIF sits directly under the placement.
                rig.BindInWeapon=request.ReplaceRootLocal?(parent==null?part.Local:local*parent.BindInWeapon):rig.BindInNif*part.Local;
                if(parent==null&&request.ReplaceRootLocal)rig.Local=M4.Identity;
                if(parent!=null&&parent==part.Root&&request.DirectChildLocal is {} forced)rig.Local=ToRender(forced);
                byBlock[node]=rig;part.Nodes.Add(rig);if(parent==null)part.Root=rig;
                foreach(int index in node.Children.Indices)if(index>=0&&index<nif.Blocks.Count&&nif.Blocks[index] is NiNode child)Walk(child,rig);
            }
            Walk(root,null);
            // Nodes the skeleton lacks become bones under WEAPON, so a clip track with that name has a bone to drive.
            if(weaponBone!=null)MergeChildren(nif,root,weaponBone,[]);
            // One node per bone name follows the clip (the game binds a bone to the first object of its name, 1.10.163 RVA 0x1BA2CC0): the one the placement names, else the first over the parts in list order.
            foreach(var node in part.Nodes)if(node!=part.Root&&node.Name.Length>0&&Skeleton.SkeletonDictionary.TryGetValue(node.Name,out var bone)){node.SkeletonBone=skeletonNames.Contains(node.Name);if(request.DrivenNodes is {} driven?driven.Contains(node.Name,StringComparer.OrdinalIgnoreCase)&&!part.Nodes.Any(n=>n.Bone==bone):!weaponParts.SelectMany(p=>p.Nodes).Any(n=>n.Bone==bone))node.Bone=bone;}
            var parents=new Dictionary<int,NiNode>();
            foreach(var node in nif.Blocks.OfType<NiNode>())foreach(int index in node.Children.Indices)if(index>=0)parents[index]=node;
            foreach(var shape in lastModelShapes){
                part.Shapes.Add(shape);
                if(MaterialOverrides.MaterialKey((shape.NifShader as NiObjectNET)?.Name?.String).StartsWith(@"blood\",StringComparison.Ordinal))weaponBloodShapes.Add(shape);
                // Vertices with skin data but no bone to follow: the game draws such a shape as a rigid one under its node. The engine applies no node transform to it, so the rig supplies the shape's own local as well.
                bool boneless=shape.IsSkinned&&shape.ShapeBones is not {Count:>0};
                if(shape.IsSkinned&&!boneless){WeaponSkinnedShapes++;continue;}
                int block=nif.Blocks.FindIndex(b=>ReferenceEquals(b,shape.NifShape));
                var owner=parents.TryGetValue(block,out var parentNode)&&byBlock.TryGetValue(parentNode,out var found)?found:part.Root;
                var shapeLocal=new Transform_Class(shape.NifShape).ToMatrix4();M4? socketLocal=owner==part.Root&&request.DirectChildLocal is {} forcedLocal?ToRender(forcedLocal):null;
                rigShapes[shape]=(owner,boneless?socketLocal??shapeLocal:socketLocal is {} direct?(shapeLocal*owner.BindInNif).Inverted()*direct:owner.BindInNif.Inverted());
            }
            float? palette=request.PaletteScale??(request.ColorRemapIndex is 0 or 1?request.ColorRemapIndex:null);
            if(palette!=null||request.MaterialPaletteScales is {Count:>0})
                foreach(var shape in part.Shapes){
                    float? scale=request.MaterialPaletteScales!=null&&request.MaterialPaletteScales.TryGetValue(MaterialOverrides.MaterialKey((shape.NifShader as NiObjectNET)?.Name?.String),out float own)?own:palette;
                    if(scale==null)continue;
                    MaterialResolver.EnsureShapeMaterialResolved(shape);if(shape.ShapeMaterial?.material is {} material)material.GrayscaleToPaletteScale=scale.Value;
                }
            report.Models.Add($"weapon part {part.Index}: {path}, {shapes.Count-before} shape(s)"+(part.Attach!=null?$", on {(part.Attach.Name.Length>0?part.Attach.Name:"the root")} of part {part.Attach.Part.Index}":"")+(request.Label!=null?$" ({request.Label})":""));
        }
        // Node moves, once every part is in place: the node leaves its NIF parent for a node of another part.
        foreach(var move in weaponNodeMoves){
            string what=move.Label??$"{move.Node} of part {move.Part}";
            if(move.Part<0||move.Part>=weaponParts.Count||move.ParentPart<0||move.ParentPart>=weaponParts.Count||weaponParts[move.Part].Find(move.Node) is not {} node){report.Notes.Add($"node move {what}: the node is in no part; nothing moved.");continue;}
            if(node==node.Part.Root){report.Notes.Add($"node move {what}: the node is its part's root; nothing moved.");continue;}
            var target=weaponParts[move.ParentPart].Find(move.ParentNode)??weaponParts[move.ParentPart].Root;
            bool loop=false;for(var up=target;up!=null;up=up.Parent??up.Part.Attach)if(up==node){loop=true;break;}
            if(loop){report.Notes.Add($"node move {what}: the new parent {move.ParentNode} is under the node itself; nothing moved.");continue;}
            node.Parent=target;node.Local=ToRender(move.Local);node.Moved=true;WeaponNodeMovesApplied++;
        }
    }
    void AfterFo4Commit(){rigFrame++;}
    // A node with a skeleton bone's name takes the bone's local transform while the clip has a track for it. The track
    // value is the bone's whole local transform under its parent, not an offset from the node's rest. Measured on the
    // load order: the seated value of a track equals the NIF node's own local (hunting rifle WeaponBolt 0, 16.807,
    // 3.601 in both; 10mm WeaponMagazine -0.017, 0.135, -1.274 turned 26.5 degrees in both; AK74M WeaponMagazine
    // 0.22, 8.697, 0.252 against 0.208, 8.699, 0.258), while the bone's rest in skeleton.hkx is unrelated to either.
    // Adding the track to the node's rest would seat every such part twice as far out. The part root is never
    // driven, though mod receivers name it WEAPON: the hand bone already carries it.
    bool Driven(RigNode node)=>node.Bone!=null&&node!=node.Part.Root&&posedBones.Contains(node.Name);
    M4 RigLive(RigNode node,M4 weaponRoot)
    {
        if(node.Frame==rigFrame)return node.Live;
        M4 live;
        if(node.Parent==null){
            var part=node.Part;
            live=node.Local*(part.Attach==null?part.Local*weaponRoot:part.AttachOffset*RigLive(part.Attach,weaponRoot));
        }else{
            var local=Driven(node)?node.Bone!.LocaLTransform.ToMatrix4():node.Local;
            live=local*RigLive(node.Parent,weaponRoot);
        }
        node.Frame=rigFrame;node.Live=live;return live;
    }
    bool RigCulled(RigNode? node)
    {
        for(;node!=null;node=node.Parent??node.Part.Attach)if(culledBones.Contains(node.Name))return true;
        return false;
    }
    // Called from BeforeFrame for a weapon shape. False when the shape is not part of a Fallout 4 weapon rig.
    bool PlaceRigShape(PreviewModel.RenderableMesh mesh,IRenderableShape shape,M4 actor)
    {
        if(!rigShapes.TryGetValue(shape,out var entry))return false;
        var weaponRoot=WeaponBone(Time,out var bone)?bone.GetGlobalTransform.ToMatrix4()*actor:actor;
        mesh.MeshData.Transform=bases.GetValueOrDefault(shape,M4.Identity)*entry.InverseBind*RigLive(entry.Node,weaponRoot);
        shape.RenderHide=!showWeapon||RigCulled(entry.Node)||!showWeaponBlood&&weaponBloodShapes.Contains(shape);
        return true;
    }
    /// <summary>Bones the bound clip has a track for, and the track names that found no bone in the skeleton. The engine's
    /// pose only lists bones whose value differs from rest, so "has a track" is read from the session's resolved track
    /// list instead (a private field of the engine's pose session, read by reflection; the Havok files are another lane's).</summary>
    public IReadOnlyCollection<string> ClipTrackBones=>posedBones;
    public IReadOnlyList<string> ClipTracksUnmatched=>unmatchedTracks;
    public int ClipTrackCount{get;private set;}
    List<string> unmatchedTracks=[];
    void NoteClipTracks()
    {
        posedBones=new(StringComparer.OrdinalIgnoreCase);unmatchedTracks=[];ClipTrackCount=0;rigFrame++;
        // The clip changed or went away: culls its events left behind no longer apply. SetTime sets them again from the new clip.
        if(ClipDrivesBoneCulls)culledBones.Clear();
        foreach(var session in segmentSessions.Append(Session)){
            if(session==null)continue;
            if(typeof(HkxPoseImportSession).GetField("_tracks",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)?.GetValue(session) is not System.Collections.IEnumerable tracks){
                // Without the list no weapon node follows the clip, so say why instead of showing a still weapon.
                const string missing="The engine's pose session has no track list (_tracks); weapon parts cannot follow the clip.";
                if(!Diagnostics.Contains(missing))Diagnostics.Add(missing);
                continue;
            }
            foreach(object? track in tracks){
                if(track==null)continue;var type=track.GetType();ClipTrackCount++;
                string name=type.GetProperty("BoneName")?.GetValue(track) as string??"";
                if(type.GetProperty("LiveBone")?.GetValue(track)!=null)posedBones.Add(name);else if(!unmatchedTracks.Contains(name,StringComparer.OrdinalIgnoreCase))unmatchedTracks.Add(name);
            }
        }
    }

    // ---- Bone culling (annotation events) ----
    /// <summary>Hides or shows everything under a weapon node, as the game's bone cull events do.</summary>
    public void SetBoneCulled(string bone,bool culled){if(culled)culledBones.Add(bone);else culledBones.Remove(bone);view.UpdateRequired=true;view.Invalidate();}
    public void ClearBoneCulls(){culledBones.Clear();view.UpdateRequired=true;view.Invalidate();}
    public IReadOnlyCollection<string> CulledBones=>culledBones;
    /// <summary>When true (the default), SetTime applies the bound clip's cull annotations up to that time.</summary>
    public bool ClipDrivesBoneCulls{get;set;}=true;
    /// <summary>Sets the culled bones to what the events leave at a time: every cull annotation up to it, in order,
    /// starting from nothing culled. The anim lane's event list can call this with its own events.</summary>
    public void ApplyBoneCullEvents(IEnumerable<Annotation> events,double time)
    {
        culledBones.Clear();
        foreach(var e in events.OrderBy(e=>e.Time)){
            if(e.Time>time+1e-9)break;
            if(Fo4Scene.TryParseBoneCull(e.Text,out var bone,out bool culled)){if(culled)culledBones.Add(bone);else culledBones.Remove(bone);}
        }
    }

    // ---- Measurements ----
    M4 ActorMatrix()
    {
        var motion=RootMotion&&Clip!=null?Clip.Motion(Time):(System.Numerics.Vector3.Zero,0f);
        return M4.CreateRotationZ(motion.Item2)*M4.CreateTranslation(motion.Item1.X,motion.Item1.Y,motion.Item1.Z);
    }
    M4 WeaponRootNow(){var actor=ActorMatrix();return WeaponBone(Time,out var bone)?bone.GetGlobalTransform.ToMatrix4()*actor:actor;}
    /// <summary>World transform of a weapon node at the current time, or null when no part has a node of that name.</summary>
    public System.Numerics.Matrix4x4? WeaponNodeWorld(string name)
    {
        var node=weaponParts.SelectMany(p=>p.Nodes).FirstOrDefault(n=>n.Name.Equals(name,StringComparison.OrdinalIgnoreCase));if(node==null)return null;
        rigFrame++;
        return ParticleNif.Matrix(RigLive(node,WeaponRootNow()));
    }
    /// <summary>World transform of a node of one weapon part at the current time; a null or empty name gives the part's
    /// root. Null when the part or the node is not there.</summary>
    public System.Numerics.Matrix4x4? WeaponNodeWorld(int partIndex,string? name)
    {
        if(partIndex<0||partIndex>=weaponParts.Count)return null;
        var node=string.IsNullOrEmpty(name)?weaponParts[partIndex].Root:weaponParts[partIndex].Find(name);if(node==null)return null;
        rigFrame++;
        return ParticleNif.Matrix(RigLive(node,WeaponRootNow()));
    }
    /// <summary>World transform of a skeleton bone at the current time (root motion included), or null.</summary>
    public System.Numerics.Matrix4x4? BoneWorld(string name)
        =>Skeleton.SkeletonDictionary.TryGetValue(name,out var bone)?ParticleNif.Matrix(bone.GetGlobalTransform.ToMatrix4()*ActorMatrix()):null;
    /// <summary>Local transform of a skeleton bone under its parent: at rest (the skeleton's own, which for the weapon
    /// bones is the reference pose of skeleton.hkx) and as the bound clip poses it now. Null when the bone is not there.</summary>
    public (System.Numerics.Matrix4x4 AtRest,System.Numerics.Matrix4x4 Posed,string Parent)? BoneLocal(string name)
        =>Skeleton.SkeletonDictionary.TryGetValue(name,out var bone)?(ParticleNif.Matrix(bone.OriginalLocaLTransform.ToMatrix4()),ParticleNif.Matrix(bone.LocaLTransform.ToMatrix4()),bone.Parent?.BoneName??""):null;
    /// <summary>World position of the centre of a weapon part's unskinned shapes: the centre of each shape's bounding box
    /// (the box the renderer culls with, in the space of the drawn vertices), moved by the mesh transform the renderer
    /// used for the last frame, averaged over the shapes by vertex count. Null when the part has none that match.</summary>
    public System.Numerics.Vector3? WeaponPartCentroid(int partIndex,string? shapeNameContains=null,string? onNode=null)
    {
        if(partIndex<0||partIndex>=weaponParts.Count)return null;
        var part=weaponParts[partIndex];V3 sum=V3.Zero;long count=0;
        bool ownsNode=onNode!=null&&part.Find(onNode)!=null;
        foreach(var mesh in view.Model.meshes){
            var shape=mesh.MeshData.Shape;
            if(!part.Shapes.Contains(shape)||!rigShapes.ContainsKey(shape))continue;
            if(shapeNameContains!=null&&!shape.ShapeName.Contains(shapeNameContains,StringComparison.OrdinalIgnoreCase))continue;
            if(shapeNameContains==null&&ownsNode&&!rigShapes[shape].Node.Name.Equals(onNode,StringComparison.OrdinalIgnoreCase))continue;
            var lo=mesh.MeshData.Meshgeometry.Minv;var hi=mesh.MeshData.Meshgeometry.Maxv;int weight=Math.Max(1,shape.Geometry.VertexCount);
            sum+=V3.TransformPosition(new V3((float)((lo.X+hi.X)*.5),(float)((lo.Y+hi.Y)*.5),(float)((lo.Z+hi.Z)*.5)),mesh.MeshData.Transform)*weight;count+=weight;
        }
        return count==0?null:new System.Numerics.Vector3(sum.X/count,sum.Y/count,sum.Z/count);
    }
    /// <summary>Index of the part to measure for a node: the part that hangs from it and has a matching shape, else the
    /// part that owns the node. -1 when no part has the node.</summary>
    public int WeaponPartOfNode(string node,string? shapeNameContains=null)
    {
        bool Matches(RigPart p)=>p.Shapes.Any(s=>rigShapes.ContainsKey(s)&&(shapeNameContains==null||s.ShapeName.Contains(shapeNameContains,StringComparison.OrdinalIgnoreCase)));
        var hanging=weaponParts.FirstOrDefault(p=>p.Attach!=null&&p.Attach!=p.Attach.Part.Root&&p.Attach.Name.Equals(node,StringComparison.OrdinalIgnoreCase)&&Matches(p));
        if(hanging!=null)return hanging.Index;
        var owner=weaponParts.FirstOrDefault(p=>p.Nodes.Any(n=>n.Name.Equals(node,StringComparison.OrdinalIgnoreCase)&&rigShapes.Any(r=>r.Value.Node==n)));
        return owner?.Index??-1;
    }
    /// <summary>One group of weapon shapes that move together: the shapes whose nearest node with a skeleton bone's
    /// name, going up through their own part and the parts it hangs from, is <see cref="Node"/> of part
    /// <see cref="Part"/>. <see cref="Driven"/> says whether the bound clip has a track for that bone.
    /// <see cref="Center"/> is the vertex-weighted centre of the shapes' bounds in world space as drawn in the last
    /// frame; <see cref="NodeWorld"/> is that node's world transform at the current time.</summary>
    public sealed record WeaponMovingGroup(int Part,string Node,bool Driven,bool Culled,IReadOnlyList<string> Shapes,int Vertices,System.Numerics.Vector3 Center,System.Numerics.Matrix4x4 NodeWorld);
    /// <summary>Every group of weapon shapes under a node with a skeleton bone's name, from the transforms of the last
    /// drawn frame. Shapes under no such node are fixed to the weapon root and are not listed.</summary>
    public IReadOnlyList<WeaponMovingGroup> WeaponMovingGroups()
    {
        var groups=new Dictionary<RigNode,(List<string> Shapes,V3 Sum,long Count)>(ReferenceEqualityComparer.Instance);
        foreach(var mesh in view.Model.meshes){
            var shape=mesh.MeshData.Shape;if(!rigShapes.TryGetValue(shape,out var entry))continue;
            RigNode? carrier=null;
            for(var node=entry.Node;node!=null;node=node.Parent??node.Part.Attach)if(node.SkeletonBone&&node!=node.Part.Root){carrier=node;break;}
            if(carrier==null)continue;
            var lo=mesh.MeshData.Meshgeometry.Minv;var hi=mesh.MeshData.Meshgeometry.Maxv;int weight=Math.Max(1,shape.Geometry.VertexCount);
            var world=V3.TransformPosition(new V3((float)((lo.X+hi.X)*.5),(float)((lo.Y+hi.Y)*.5),(float)((lo.Z+hi.Z)*.5)),mesh.MeshData.Transform);
            var g=groups.TryGetValue(carrier,out var have)?have:(new List<string>(),V3.Zero,0L);
            g.Item1.Add($"{weaponParts.FindIndex(p=>p.Shapes.Contains(shape))}:{shape.ShapeName}");groups[carrier]=(g.Item1,g.Item2+world*weight,g.Item3+weight);
        }
        rigFrame++;var weaponRoot=WeaponRootNow();
        return groups.OrderBy(g=>g.Key.Part.Index).ThenBy(g=>g.Key.Name,StringComparer.OrdinalIgnoreCase).Select(g=>new WeaponMovingGroup(g.Key.Part.Index,g.Key.Name,Driven(g.Key),RigCulled(g.Key),g.Value.Shapes,(int)g.Value.Count,
            new System.Numerics.Vector3(g.Value.Sum.X/g.Value.Count,g.Value.Sum.Y/g.Value.Count,g.Value.Sum.Z/g.Value.Count),ParticleNif.Matrix(RigLive(g.Key,weaponRoot)))).ToList();
    }
    /// <summary>The rest local transform of every weapon node with a skeleton bone's name, per part: what the NIF
    /// authored, to compare with the bone's reference pose and with a clip's track.</summary>
    public IEnumerable<(int Part,string Node,string Parent,System.Numerics.Matrix4x4 Local,int ShapesDirect)> WeaponBoneNodeLocals()
        =>weaponParts.SelectMany(p=>p.Nodes).Where(n=>n.SkeletonBone&&n!=n.Part.Root).Select(n=>(n.Part.Index,n.Name,n.Parent?.Name??"",ParticleNif.Matrix(n.Local),rigShapes.Count(r=>r.Value.Node==n)));
    /// <summary>Per drawn weapon shape: its node and the centre of its bounds in weapon space, from the transforms of the last frame.</summary>
    public IEnumerable<string> DescribeWeaponShapes()
    {
        if(BoneWorld("WEAPON") is not {} weapon||!System.Numerics.Matrix4x4.Invert(weapon,out var inverse))yield break;
        foreach(var mesh in view.Model.meshes){
            var shape=mesh.MeshData.Shape;if(!rigShapes.TryGetValue(shape,out var entry))continue;
            var lo=mesh.MeshData.Meshgeometry.Minv;var hi=mesh.MeshData.Meshgeometry.Maxv;
            var world=V3.TransformPosition(new V3((float)((lo.X+hi.X)*.5),(float)((lo.Y+hi.Y)*.5),(float)((lo.Z+hi.Z)*.5)),mesh.MeshData.Transform);
            var c=System.Numerics.Vector3.Transform(new System.Numerics.Vector3(world.X,world.Y,world.Z),inverse);
            yield return FormattableString.Invariant($"shape {shape.ShapeName} on {entry.Node.Name} of part {entry.Node.Part.Index}: centre in weapon space ({c.X:0.##}, {c.Y:0.##}, {c.Z:0.##}), hidden {shape.RenderHide}, material {shape.ShapeMaterial?.path}");
        }
    }
    public IEnumerable<string> DescribeWeaponRig()
    {
        foreach(var part in weaponParts){
            yield return $"part {part.Index} {part.Path}: {part.Shapes.Count} shape(s), {part.Shapes.Count(s=>s.IsSkinned)} skinned"+(part.Attach!=null?$", hangs from {(part.Attach.Name.Length>0?part.Attach.Name:"the root")} of part {part.Attach.Part.Index}":", on the weapon root");
            foreach(var node in part.Nodes.Where(n=>n!=part.Root))yield return $"    node {node.Name}: {(!node.SkeletonBone&&!Driven(node)?"static":Driven(node)?"driven by the clip":"skeleton bone, no clip track")}{(node.Moved?$", moved under {(node.Parent!.Name.Length>0?node.Parent.Name:"the root")} of part {node.Parent.Part.Index}":"")}, shapes [{string.Join(", ",rigShapes.Where(r=>r.Value.Node==node).Select(r=>r.Key.ShapeName))}]";
        }
    }
}
