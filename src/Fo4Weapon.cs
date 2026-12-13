using System.Collections.Concurrent;
using System.Numerics;

namespace FO4Preview;

// Fallout 4 object assembly, independent of rendering. The rules below were read out of Fallout4.exe 1.10.163; the
// numbers in brackets are RVAs in that executable.
//
// WHICH MODS (record side). A weapon instance is the WEAP record plus a list of object mods (OMOD). The game makes
// the list when it creates the instance from the object template [0x3B5C0, 0x4A8D0, walker 0x4BAA0]:
//   - It walks the includes of the chosen combination, then those of its parent combinations.
//   - A mod is skipped, with everything it includes, when its {attach point, index} pair is already taken; a mod whose
//     attach point is its parent's own is not tested. A mod with record flag 0x80 does not take its pair.
//   - A mod's includes are all walked, unless the include that named the mod has "don't use all" or the mod's own
//     second flag is set: then one is drawn at random. The preview takes the first of the lowest minimum level and
//     says so (Fo4Selection.Picks, an Info issue).
//   - A nested include's first byte is tested as a minimum level only when the instance has a level, which without an
//     actor it has only if the combination names a level range. The same byte is the nested mod's attach index.
//   - After the walk: the offered set is the WEAP's attach parent slots plus the slots of every walked mod. The first
//     mod whose attach point is not in the set is removed and its own slots are erased from the set, and the scan
//     starts again, until nothing changes. A mod with no attach point stays. The list keeps the walk order.
//   InstanceList is that last step and is the one place that decides which installed mods a build uses.
//
// WHERE THEY SIT (NIF side). Attach point keywords play no part from here on [0x408A0, 0x412B0 read no keyword].
//   - The weapon is built without a parent. Pass 1 loads and clones the model of every mod in the list that has one,
//     in list order. Pass 2 attaches them in the same order. Then the instance keywords run (node remaps), then the
//     weapon root's local transform is overwritten with identity [0x1C2215], then the weapon is hung on the actor.
//   - A part whose root has no BSConnectPoint::Children at all is attached to the search parent with its own root
//     local transform kept [0x1D67DF9]. That counts as a failure, so the fallback below re-attaches it under each
//     other loaded model in turn and it ends under the last of them.
//   - Otherwise the search starts at the weapon root and walks the tree built so far depth first, a node before its
//     children, children in array order [0x1D691E0]. On each node that carries BSConnectPoint::Parents the part's plug
//     names are tried in order against that node's sockets in array order; the first hit wins [0x1D68AE0].
//   - Names [0x1D67B50]: both names lose their first two characters whatever they are; the rest splits at the first
//     ',' or '|' into a tail and a variant. Tails are compared byte for byte. Variants are compared ignoring case and
//     only when both sides have one; the plug's variant is the mod's attach index as "%u" when that is not zero.
//     The bytes compared are those of pooled strings, and the pool ignores case [0x1B43DB0]: two whole names that
//     differ only in case are one string in the game and always fit. A plug and a socket differ in their first two
//     characters, so they are two strings, each spelled the way the running game first met it; they are compared
//     here as the files write them. No part of the load order this was measured on depends on that.
//   - Fallback [0x2F4CA0]: when the search from the weapon root fails, it is repeated inside every other loaded mod
//     model, attached or not, indices n-2 down to 0, then 0 up to n-1. So a part can plug into a later mod's socket.
//     A part that finds no socket anywhere is not attached and is never drawn.
//   - Mounting [0x1D67180]: the socket's parent node is looked up by name in the subtree of the node that carries
//     the socket, then in the nearest fade node at or above it (each loaded part root is one); an empty name, no hit
//     or a hit that is not a node gives the carrying node [0x1D670B0]. The part root is renamed to the socket's name
//     and put in the parent's first free child slot. Its local transform is overwritten with the socket's rotation,
//     translation and scale. With the Skinned byte set the root gets identity and every direct child of the root
//     gets the socket transform [0x1D69EE0].
//   - Remap keywords [0x1B1290, 0x1B14F0, 0x1B1C00]: the EditorID of a Function Call keyword is cut at "_"; token 0
//     is "remapNode", token 1 the node (default ProjectileNode), token 2 the socket (default P-ProjectileNode). The
//     node is the first object of that name depth first from the weapon root. The socket is searched children first,
//     then the node itself, from the weapon root. The node keeps its rotation and scale, takes the socket's
//     translation, and moves under the socket's parent node (looked up in the carrying node's subtree only).
//   - Bones [0x1704610, 0x1BA2CC0]: after all that, each Havok bone is bound to the first object of its name, depth
//     first from the actor's root. For the weapon bones that is a node of the weapon; only that node follows a clip.
//
// Matrices are System.Numerics row vector matrices (v' = v * M); see Fo4WeaponNif.cs for how they map to NIF data.

/// <summary>An installed mod: the OMOD and the attach index the template or the instance gave it.</summary>
public sealed record Fo4InstalledMod(string OmodKey,byte Index=0);

/// <summary>A collection the game draws one include from at random when it creates an instance (each eligible include
/// gets a chance, 50 without filter keywords; one roll decides). <paramref name="Chosen"/> is what the preview took,
/// or null when nothing was eligible. An optional collection can come out empty in the game.</summary>
public sealed record Fo4RandomPick(string Collection,string? Chosen,IReadOnlyList<string> Alternatives,bool Optional);

/// <summary>The mods installed on one object instance, in the order of the game's instance list.</summary>
public sealed class Fo4Selection
{
    public List<Fo4InstalledMod> Mods {get;}=[];
    /// <summary>Index of the template combination the selection started from, or -1.</summary>
    public int Combination=-1;
    /// <summary>The choices the game makes at random, with what the preview took for each.</summary>
    public List<Fo4RandomPick> Picks {get;}=[];
    public Fo4Selection Clone(){var copy=new Fo4Selection{Combination=Combination};copy.Mods.AddRange(Mods);copy.Picks.AddRange(Picks);return copy;}
}

public sealed record Fo4ModOption(string Key,string EditorId,string Name,string? Model,bool IsDefault,bool Installed,bool Craftable);
/// <summary>An attach point the object offers right now. <paramref name="Provider"/> is the OMOD that offers it, or
/// null when the base record does. <paramref name="Installed"/> is the OMOD plugged into it, or null when it is empty.</summary>
public sealed record Fo4AttachPointInfo(string Keyword,string EditorId,string Name,string? Provider,string? Installed,string? Default,IReadOnlyList<Fo4ModOption> Options)
{
    /// <summary>Set when the installed mod is one the game draws at random: the keys it draws from.</summary>
    public IReadOnlyList<string>? OneOf {get;init;}
    /// <summary>With <see cref="OneOf"/>: the game may also leave the point empty.</summary>
    public bool MayBeEmpty {get;init;}
}

/// <summary>One material substitution to apply to a part. Compare <see cref="OriginalKey"/> with
/// <see cref="Fo4Records.MaterialKey"/> of the shape's material. <see cref="Replacement"/> is a game path
/// ("materials\..."), or empty when the swap only changes the colour remapping index.</summary>
public sealed record Fo4MaterialChange(string OriginalKey,string Original,string Replacement,float? ColorIndex,string SwapEditorId,string Source);

public sealed class WeaponPart
{
    /// <summary>Position in <see cref="WeaponBuild.Parts"/>. A part that hangs from another comes after it.</summary>
    public int Index;
    /// <summary>Position among the modelled mods in the game's instance list (0 for the first), -1 for the base model.
    /// This is the order the game loads and attaches them in.</summary>
    public int InstanceOrder=-1;
    /// <summary>Game path of the part's NIF, lower case ("meshes\weapons\10mmpistol\10mmpistol.nif").</summary>
    public string Model="";
    public bool Exists,Loaded;
    /// <summary>The part is in the weapon's tree and is drawn. False for a part whose file is missing, whose plug
    /// found no socket in any loaded model, or that sits on a part that is itself not attached.</summary>
    public bool Attached;
    /// <summary>Why <see cref="Attached"/> is false, for reports.</summary>
    public string? NotAttachedReason;
    /// <summary>True when a first person build took the "_1" file beside the model the record names.</summary>
    public bool FirstPersonVariant;
    /// <summary>The OMOD this part comes from, or null for the base record's own model.</summary>
    public string? Omod,OmodEditorId;
    /// <summary>The attach point keyword the OMOD plugs into (record side).</summary>
    public string? AttachPoint,AttachPointEditorId;
    /// <summary>Index of the part whose socket this part sits on, or -1 for the root and for parts with no socket.</summary>
    public int Parent=-1;
    /// <summary>The matched socket of the parent part ("P-Barrel") and this part's own plug ("C-Barrel").</summary>
    public string? ParentConnectPoint,ChildConnectPoint;
    /// <summary>Where the search found the socket: "weapon root", "tree" (a node below the root, in a part mounted
    /// earlier) or "other model" (the fallback over the other loaded mod models).</summary>
    public string? FoundIn;
    /// <summary>The node the part root hangs from, by the name its NIF gives it. When that node is a skeleton bone
    /// (<see cref="ParentNodeIsSkeletonBone"/>) the part follows the bone as the actor animates it.</summary>
    public string ParentNode="";
    /// <summary>Index of the part that holds <see cref="ParentNode"/>, -1 for the base part and for a part that is not attached.</summary>
    public int ParentNodePart=-1;
    /// <summary>Position of <see cref="ParentNode"/> among the nodes of its NIF (Fo4NifNode.NodeOrdinal). The name can be
    /// ambiguous, this is not.</summary>
    public int ParentNodeOrdinal=-1;
    /// <summary>Set when the socket names a weapon bone that the lookup does not find (the part then hangs from the
    /// node that carries the socket, and a node of that name inside the part itself is what a clip moves).</summary>
    public string? SocketNamesMissingBone;
    public bool ParentNodeIsSkeletonBone;
    /// <summary>This part's NIF root to the weapon root, at rest.</summary>
    public Matrix4x4 Transform=Matrix4x4.Identity;
    /// <summary>The part root's local transform under <see cref="ParentNode"/>: the socket's transform, identity for a
    /// skinned plug, the NIF's own root transform for a part with no plug.</summary>
    public Matrix4x4 LocalToParentNode=Matrix4x4.Identity;
    /// <summary>The Skinned byte of the part's BSConnectPoint::Children.</summary>
    public bool Skinned;
    /// <summary>For a mounted skinned plug: the transform every direct child of the part root got in place of its own.</summary>
    public Matrix4x4? DirectChildLocal;
    /// <summary>Substitutions in the order the game applies them: the model's own swap first, then object-wide ones.</summary>
    public List<Fo4MaterialChange> MaterialSwaps=[];
    /// <summary>The result for this part's shapes: material path as the NIF names it, to the game path to load instead.</summary>
    public Dictionary<string,string> Materials=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Colour remapping index per material (same keys as <see cref="Materials"/>), from the substitution's
    /// own CNAM. A material without an entry uses <see cref="ColorIndex"/>.</summary>
    public Dictionary<string,float> MaterialColors=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Colour remapping index for the whole part: the model's own (MODC) or else the object-wide one.</summary>
    public float? ColorIndex;
    /// <summary>Nodes of this NIF whose names are skeleton bones (Weapon, WeaponMagazine, WeaponBolt, ...).</summary>
    public string[] SkeletonNodes=[];
    /// <summary>Of the nodes of this NIF, the names for which this part holds the first object of that name in the
    /// assembled weapon, depth first. A clip's bone moves that node and no other of the name. Names the human
    /// skeleton NIF has itself are left out: those bones stay bound to the skeleton's own nodes.</summary>
    public string[] DrivenNodes=[];
    /// <summary>Distance between this part's origin and its socket, measured through the engine's own transform class.</summary>
    public float Residual;
    /// <summary>The NIF root has no BSConnectPoint::Children. The part keeps its own root transform and hangs from the
    /// root of the last other modelled mod, or from the weapon root when it is the only one.</summary>
    public bool NoPlug;
    /// <summary>The mod is one the game draws at random from this many.</summary>
    public int OneOf;
    /// <summary>Index of an earlier part with the same model at the same place, else -1. Drawing both changes nothing
    /// for opaque shapes and doubles blended ones, so a renderer can skip this part; its sockets stay in use.</summary>
    public int DuplicateOf=-1;
    public Fo4NifInfo? Nif;
}

/// <summary>A node that the instance moves onto a socket: a keyword of type Function Call (KYWD TNAM 8) named
/// "remapNode_&lt;node&gt;_&lt;socket&gt;" on the instance. The node keeps the rotation and scale its NIF gave it,
/// takes the socket's translation and moves under the socket's parent node. Two uses in the base game: the
/// projectile node of a receiver moves to the muzzle of whatever barrel is installed (bare "remapNode",
/// <see cref="Distance"/> is the barrel length), and a moving piece of a barrel NIF is handed to a weapon bone so
/// reload clips drive it ("remapNode_CMissile_P-Missile": the missile rests on its socket and follows
/// WeaponMagazineChild1).</summary>
/// <param name="Part">Part that holds the node, or -1 when no attached part has it (the keyword then does nothing).</param>
/// <param name="SocketPart">Part that holds the socket, or -1 when no attached part has it.</param>
/// <param name="SocketParentNode">The node the socket hangs from: the remapped node's new parent.</param>
/// <param name="SocketParentNodePart">Part that holds <paramref name="SocketParentNode"/>, -1 when the move cannot be shown.</param>
/// <param name="LocalToParentNode">The node's new local transform under its new parent: its own rotation and scale, the socket's translation.</param>
/// <param name="SocketTransform">The node's new transform to the weapon root at rest.</param>
/// <param name="NodeTransform">Where the NIF authored the node, to the weapon root at rest.</param>
/// <param name="Distance">Distance between the two at rest.</param>
public sealed record WeaponNodeRemap(string Keyword,string Node,int Part,string Socket,int SocketPart,string SocketParentNode,int SocketParentNodePart,bool SocketParentIsSkeletonBone,Matrix4x4 LocalToParentNode,Matrix4x4 SocketTransform,Matrix4x4 NodeTransform,float Distance)
{
    /// <summary>Degrees between the node's orientation at rest and the socket's own. The game does not turn the node
    /// to the socket, so this is how far a reading that copies the whole socket transform would be off.</summary>
    public float TurnFromSocket {get;init;}
    /// <summary>Why the move is not handed to the scene, or null.</summary>
    public string? Note {get;init;}
}

/// <summary>Something the build could not do as the records ask. Classes, by severity:
/// Failed: MissingNif, NifError, UnresolvedMod, RecordError, NotModdable (geometry is missing from the result).
/// Warning: UnmatchedConnectPoint (a plug no loaded model has a socket for: the game does not attach the part),
/// NotAttached (the part sits on a part that is itself not attached), NoChildConnectPoint, AttachPointNotOffered,
/// SocketParentNodeMissing, AttachLoop, FormTypeMismatch, UnresolvedMaterialSwap, RecordNote, MaterialError (a material
/// file the model names could not be read; the shape is drawn with its shader block).
/// Info: NoBaseModel (the record has no model of its own, which is normal for unarmed and creature attacks),
/// RandomPick (the game draws this mod at random from several; the preview shows one of them).</summary>
public sealed record WeaponIssue(string Class,string Detail)
{
    public string Severity=>Class switch{"MissingNif" or "NifError" or "UnresolvedMod" or "RecordError" or "NotModdable"=>"Failed","NoBaseModel" or "RandomPick"=>"Info",_=>"Warning"};
}

public sealed class WeaponBuild
{
    public string Weapon="",EditorId="",FormType="WEAP";
    public bool FirstPerson;
    /// <summary>True when the build took the player's models (first person, or third person with PlayerModels on).</summary>
    public bool Player;
    public Fo4Selection Selection=new();
    public List<WeaponPart> Parts=[];
    /// <summary>Object-wide substitutions (WEAP model swap is on part 0; these come from mod properties), in order.</summary>
    public List<Fo4MaterialChange> MaterialSwaps=[];
    /// <summary>Object-wide colour remapping index after the mods' properties, or null when nothing sets one.</summary>
    public float? ColorIndex;
    /// <summary>Keywords of the instance: the record's own plus what installed mods add or remove. Keys.</summary>
    public List<string> Keywords=[];
    public string? Zoom;
    /// <summary>Nodes the instance keywords move onto sockets. See <see cref="WeaponNodeRemap"/>.</summary>
    public List<WeaponNodeRemap> NodeRemaps=[];
    /// <summary>Installed mods that carry no geometry (receivers' stat mods, paint, legendary effects).</summary>
    public List<string> ModsWithoutModel=[];
    /// <summary>Installed mods the game leaves out of the instance because nothing in it offers their attach point.</summary>
    public List<string> ModsNotAttached=[];
    public List<WeaponIssue> Issues=[];
    /// <summary>No warning and no failure. An Info line does not count.</summary>
    public bool Clean=>Issues.All(i=>i.Severity=="Info");
    public bool Failed=>Issues.Any(i=>i.Severity=="Failed");
}

public sealed class Fo4WeaponAssembler
{
    public const string SkeletonPath=@"meshes\actors\character\characterassets\skeleton.nif";
    public Fo4Records Data {get;}
    readonly Func<string,byte[]?> read;
    readonly ConcurrentDictionary<string,Fo4NifInfo> nifs=new(StringComparer.OrdinalIgnoreCase);
    HashSet<string>? skeleton,skeletonNif;
    /// <summary>Counters filled while building, for checking the matching rules against a whole load order.</summary>
    public ConcurrentDictionary<string,int> Stats {get;}=new();
    void Count(string what)=>Stats.AddOrUpdate(what,1,(_,n)=>n+1);

    /// <param name="read">Returns the bytes of a game path ("meshes\..."), or null when the file is not there.</param>
    public Fo4WeaponAssembler(Records records,Func<string,byte[]?> read){Data=Fo4Records.For(records);this.read=read;}
    public Fo4WeaponAssembler(Records records,Assets assets):this(records,path=>{
        if(!assets.Exists(path))return null;
        try{var bytes=assets.Read(path);return bytes.Length==0?null:bytes;}catch(IOException){return null;}
    }){}

    public Fo4NifInfo Nif(string path)=>nifs.GetOrAdd(path,p=>{
        byte[]? bytes;try{bytes=read(p);}catch(Exception ex){return new Fo4NifInfo{Path=p,Error=ex.Message};}
        return Fo4NifInfo.Read(p,bytes);
    });
    /// <summary>The weapon bones of the human Havok skeletons (third and first person skeleton.hkx list the same ones).
    /// skeleton.nif only has WEAPON and WeaponLeft: the others exist as nodes only inside weapon NIFs, so a clip's
    /// tracks for them can only land on the equipped weapon's own nodes of these names.</summary>
    public static readonly string[] WeaponBones=["Weapon","WeaponLeft","WeaponBolt","WeaponExtra1","WeaponExtra2","WeaponExtra3","WeaponMagazine","WeaponMagazineChild1","WeaponMagazineChild2","WeaponMagazineChild3","WeaponMagazineChild4","WeaponMagazineChild5","WeaponOptics1","WeaponOptics2","WeaponTrigger"];
    /// <summary>Names a clip can drive: the weapon bones plus every node of the human skeleton.nif, ignoring case.</summary>
    public HashSet<string> SkeletonBones=>skeleton??=new(Nif(SkeletonPath).Nodes.Keys.Concat(WeaponBones),StringComparer.OrdinalIgnoreCase);
    /// <summary>Node names of the human skeleton.nif itself. A bone of one of these names is bound to the skeleton's
    /// node, which comes before the weapon in the actor's tree, never to a weapon node.</summary>
    HashSet<string> SkeletonNifNodes=>skeletonNif??=new(Nif(SkeletonPath).Nodes.Keys,StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ record side

    /// <summary>The mods the game puts on a fresh instance, as its walker collects them [0x4BAA0]: the includes of the
    /// default template combination (the first one flagged Default, else the first), then of its parents. See the
    /// file header for the rules. Where the game draws one include of several at random the preview takes the first
    /// of the lowest minimum level and records the draw in <see cref="Fo4Selection.Picks"/>. The list still holds
    /// mods whose attach point nothing offers; <see cref="Build"/> leaves those out and reports them.</summary>
    public Fo4Selection DefaultSelection(GameRecord record,int combination=-1)
    {
        var selection=new Fo4Selection();
        var item=Data.Moddable(record);if(item==null)return selection;
        var combo=combination>=0&&combination<item.Combinations.Length?item.Combinations[combination]:item.DefaultCombination;
        if(combo==null)return selection;
        selection.Combination=combo.Index;
        // The chosen combination first, then its parents [0x3B6D3 loop]: with first come first served on
        // {attach point, index}, a combination's own includes win over its parent's.
        var chain=new List<Fo4Combination>();var seen=new HashSet<int>();
        for(var c=combo;c!=null&&seen.Add(c.Index);c=c.Parent>=0&&c.Parent<item.Combinations.Length?item.Combinations[c.Parent]:null)chain.Add(c);
        // Without an actor the instance level is 0 and no include is tested against its minimum level, unless a
        // combination names a level range: then the level is min + (min + max) / 2 [0x3B6D9].
        int level=0;
        foreach(var c in chain)if(c.LevelMin!=0||c.LevelMax!=0){level=c.LevelMin+(c.LevelMin+c.LevelMax)/2;break;}
        var taken=new HashSet<(string,int)>();var path=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(Fo4Include entry,string? parentPoint,int indexOverride)
        {
            int index=indexOverride>=0?indexOverride:entry.IndexOrLevel;
            var mod=Data.Omod(entry.ModKey);
            if(mod==null){selection.Mods.Add(new(entry.ModKey,(byte)index));return;} // The game skips it. Kept so Build reports the unresolved reference.
            if(path.Count>32||!path.Add(mod.Key))return;
            try{
                if(mod.AttachPoint is {} point){
                    var pair=(point.ToLowerInvariant(),index);
                    if(!point.Equals(parentPoint,StringComparison.OrdinalIgnoreCase)&&taken.Contains(pair))return;
                    if(!mod.Collection)taken.Add(pair);
                }
                // The game lists every walked mod. A bare collection (no attach point, slots, properties or model)
                // changes nothing in a build and is left out of the list the window shows.
                if(mod.AttachPoint!=null||mod.Properties.Length>0||mod.Model!=null||mod.AttachParentSlots.Length>0)selection.Mods.Add(new(mod.Key,(byte)index));
                if(mod.Includes.Length==0)return;
                var eligible=mod.Includes.Where(i=>level==0||i.IndexOrLevel<=level).ToArray();
                if(entry.DontUseAll||mod.ChildrenExclusive){
                    var pick=eligible.Where(i=>Data.Omod(i.ModKey)!=null).MinBy(i=>i.IndexOrLevel);
                    selection.Picks.Add(new(mod.Key,pick?.ModKey,eligible.Select(i=>i.ModKey).ToArray(),entry.Optional));
                    if(pick!=null)Walk(pick,mod.AttachPoint,index);
                }
                else foreach(var include in eligible)Walk(include,mod.AttachPoint,-1);
            }finally{path.Remove(mod.Key);}
        }
        foreach(var c in chain)foreach(var include in c.Includes)Walk(include,null,-1);
        return selection;
    }

    sealed class Placed{public Fo4InstalledMod Installed=null!;public Fo4Omod Mod=null!;public Placed? Provider;}
    sealed class Instance
    {
        public List<Placed> Kept=[];                            // The game's instance list, in its order.
        public List<Fo4InstalledMod> Dropped=[];                // Attach point not offered: the game removes these.
        public List<string> Missing=[];
        public List<(string Slot,Placed? Provider)> Slots=[];   // Every attach point on offer, in offer order.
        public IEnumerable<Placed> Attached=>Kept.Where(p=>p.Mod.AttachPoint!=null);
    }
    /// <summary>Measurement switch: keep the mods whose attach point nothing offers, to see what a build would look
    /// like if the game tried them. Off is what the game does.</summary>
    public bool KeepUnofferedMods;
    /// <summary>Which of the installed mods are in the instance. This is the single place that decides it, and it is
    /// the game's own last step when it creates an instance [0x4AA80 loop]: the offered set is the object's attach
    /// parent slots plus the slots of every listed mod; the first mod whose attach point is not in the set is
    /// removed, its own slots are erased from the set (even when another mod offers the same slot), and the scan
    /// starts again. So a later mod can validate an earlier one, a mod can validate itself, and a mod without an
    /// attach point always stays. The order of the list does not change.</summary>
    Instance InstanceList(Fo4Moddable item,Fo4Selection selection)
    {
        var result=new Instance();
        foreach(var installed in selection.Mods){
            var mod=Data.Omod(installed.OmodKey);
            if(mod==null)result.Missing.Add(installed.OmodKey);else result.Kept.Add(new Placed{Installed=installed,Mod=mod});
        }
        var offered=new List<string>();
        void Offer(string slot){if(!offered.Contains(slot,StringComparer.OrdinalIgnoreCase))offered.Add(slot);}
        foreach(string slot in item.AttachParentSlots)Offer(slot);
        foreach(var placed in result.Kept)foreach(string slot in placed.Mod.AttachParentSlots)Offer(slot);
        for(int i=0;!KeepUnofferedMods&&i<result.Kept.Count;){
            var mod=result.Kept[i].Mod;
            if(mod.AttachPoint==null||offered.Contains(mod.AttachPoint,StringComparer.OrdinalIgnoreCase)){i++;continue;}
            foreach(string slot in mod.AttachParentSlots)offered.RemoveAll(s=>s.Equals(slot,StringComparison.OrdinalIgnoreCase));
            result.Dropped.Add(result.Kept[i].Installed);result.Kept.RemoveAt(i);i=0;
        }
        foreach(string slot in offered)
            result.Slots.Add((slot,item.AttachParentSlots.Contains(slot,StringComparer.OrdinalIgnoreCase)?null:result.Kept.FirstOrDefault(p=>p.Mod.AttachParentSlots.Contains(slot,StringComparer.OrdinalIgnoreCase))));
        foreach(var placed in result.Attached)placed.Provider=result.Slots.FirstOrDefault(s=>s.Slot.Equals(placed.Mod.AttachPoint,StringComparison.OrdinalIgnoreCase)).Provider;
        return result;
    }

    /// <summary>Instance keywords: the record's own, then every Keywords property of the template combination and of
    /// the installed mods (ADD adds, REM removes, SET replaces the list).</summary>
    List<string> Keywords(Fo4Moddable item,Fo4Selection selection,IEnumerable<Fo4Omod> mods)
    {
        var list=new List<string>(item.Keywords);ushort? target=Fo4PropertyTarget.Keywords(item.FormType);
        void Apply(IEnumerable<Fo4Property> properties){
            foreach(var p in properties){
                // Keywords are a "FormID,Int" property (value type 4): SET / REM / ADD. Type 6 uses SET / MUL+ADD / ADD.
                if(p.Target!=target||p.ValueType!=Fo4ValueType.FormInt||p.FormKey==null)continue;
                if(p.Function==0){list.Clear();list.Add(p.FormKey);}
                else if(p.Function==1)list.RemoveAll(k=>k.Equals(p.FormKey,StringComparison.OrdinalIgnoreCase));
                else if(!list.Contains(p.FormKey,StringComparer.OrdinalIgnoreCase))list.Add(p.FormKey);
            }
        }
        if(selection.Combination>=0&&selection.Combination<item.Combinations.Length)Apply(item.Combinations[selection.Combination].Properties);
        foreach(var mod in mods)Apply(mod.Properties);
        return list;
    }

    /// <summary>True when the mod is meant for this object: it targets the object's form type and one of its mod
    /// association keywords (MNAM, ma_*) is among the instance keywords.</summary>
    public bool Fits(Fo4Omod mod,string formType,IEnumerable<string> keywords)=>
        (mod.FormType==formType||mod.FormType=="NONE")&&mod.TargetKeywords.Any(k=>keywords.Contains(k,StringComparer.OrdinalIgnoreCase));

    /// <summary>Every attach point the object offers with the given mods installed, and the mods that fit each.
    /// Pass null to list them for the default build.</summary>
    public IReadOnlyList<Fo4AttachPointInfo> AttachPoints(GameRecord record,Fo4Selection? selection=null)
    {
        var item=Data.Moddable(record);if(item==null)return [];
        selection??=DefaultSelection(record);
        var resolved=InstanceList(item,selection);var defaults=InstanceList(item,DefaultSelection(record));
        var keywords=Keywords(item,selection,resolved.Kept.Select(p=>p.Mod));
        var result=new List<Fo4AttachPointInfo>();
        foreach(var (slot,provider) in resolved.Slots){
            // A collection and the mod drawn from it can sit on the same attach point; the drawn mod is listed last.
            var installed=resolved.Attached.LastOrDefault(p=>p.Mod.AttachPoint!.Equals(slot,StringComparison.OrdinalIgnoreCase));
            var standard=defaults.Attached.LastOrDefault(p=>p.Mod.AttachPoint!.Equals(slot,StringComparison.OrdinalIgnoreCase));
            var options=Data.OmodsFor(slot).Where(m=>Fits(m,item.FormType,keywords)||m.Key==installed?.Mod.Key||m.Key==standard?.Mod.Key)
                .Select(m=>new Fo4ModOption(m.Key,m.EditorId,Data.Name(m.Record)??m.EditorId,m.Model,m.Key==standard?.Mod.Key,m.Key==installed?.Mod.Key,Data.Craftable(m.Key))).ToList();
            var keyword=Data.Get(slot);
            // KYWD NNAM is the slot's display name ("Muzzle"); its FULL is what the game shows for an empty slot ("No Muzzle").
            string name=keyword?.First("NNAM")?.Text is {Length:>0} display?display:keyword?.EditorId??slot;
            var pick=installed==null?null:selection.Picks.FirstOrDefault(p=>installed.Mod.Key.Equals(p.Chosen,StringComparison.OrdinalIgnoreCase));
            result.Add(new(slot,keyword?.EditorId??slot,name,provider?.Mod.Key,installed?.Mod.Key,standard?.Mod.Key,options){OneOf=pick?.Alternatives,MayBeEmpty=pick?.Optional==true});
        }
        return result;
    }

    /// <summary>Installs <paramref name="omodKey"/> on its attach point (or empties <paramref name="attachPoint"/> when
    /// null) and drops every mod whose attach point is no longer offered. Returns a new selection.</summary>
    public Fo4Selection Choose(GameRecord record,Fo4Selection selection,string attachPoint,string? omodKey)
    {
        var item=Data.Moddable(record);var next=selection.Clone();if(item==null)return next;
        bool On(Fo4InstalledMod m)=>Data.Omod(m.OmodKey)?.AttachPoint?.Equals(attachPoint,StringComparison.OrdinalIgnoreCase)==true;
        int at=next.Mods.FindIndex(On);
        if(at>=0)next.Mods.RemoveAll(On);else at=next.Mods.Count;
        if(omodKey!=null)next.Mods.Insert(at,new(omodKey));
        var resolved=InstanceList(item,next);
        next.Mods.RemoveAll(m=>resolved.Dropped.Contains(m));
        // A draw the user replaced is no longer a draw.
        next.Picks.RemoveAll(p=>p.Chosen!=null&&!next.Mods.Any(m=>m.OmodKey.Equals(p.Chosen,StringComparison.OrdinalIgnoreCase)));
        return next;
    }

    // ------------------------------------------------------------------ geometry side

    /// <summary>One object of the weapon while it is assembled: what the game has as a NiAVObject. Built per build
    /// from the NIF's tree, then changed the way the game changes it (renamed roots, attached parts, moved nodes).</summary>
    sealed class Obj(WeaponPart part,Fo4NifNode? source)
    {
        public readonly WeaponPart Part=part;public readonly Fo4NifNode? Source=source;
        public string Name=source?.Name??"";public Obj? Parent;public readonly List<Obj?> Slots=[];
        public Matrix4x4 Local=source?.Local??Matrix4x4.Identity,World=Matrix4x4.Identity;
        public bool IsNode=source?.IsNode??true,Fade=source?.Fade??true,Reached;
        public List<Fo4ConnectPoint>? Sockets=source?.Sockets;
        /// <summary>The name the NIF gave the object, which is the name the scene knows it by.</summary>
        public string NifName=>Source?.Name??"";
        public bool IsPartRoot=>Source==null||Source.Index==0;
    }
    /// <summary>One loaded mod model of pass 1, in instance order. Root is null when the file is missing or broken;
    /// the game keeps the empty entry so the two passes stay in step [0x2F31C0].</summary>
    sealed class Model
    {
        public WeaponPart Part=null!;public Fo4Omod Mod=null!;public Obj? Root;public string Variant="";
        public Fo4ConnectPoint? Socket;public Obj? Holder;public string? Plug;public bool Loop;
    }
    static Obj Instantiate(WeaponPart part)
    {
        if(part.Nif is not {Loaded:true,Tree.Count:>0} nif)return new Obj(part,null);
        var made=nif.Tree.Select(n=>new Obj(part,n)).ToArray();
        // Weapon models are loaded with the create fade node flag [0x1C2002, 0x2F3031]: a root that is not a fade node
        // in the file is rebuilt as one, and its children are moved over one by one, which closes the empty slots of
        // its children array [0x27D089D]. Empty slots of other nodes are assumed to stay as the file has them.
        foreach(var n in nif.Tree)foreach(int slot in n.Slots){
            if(slot<0&&n.Index==0&&!n.Fade)continue;
            made[n.Index].Slots.Add(slot<0?null:made[slot]);if(slot>=0)made[slot].Parent=made[n.Index];
        }
        made[0].Fade=true;
        return made[0];
    }
    /// <summary>NiNode::AttachChild with first available slot: leaves the old parent (its slot stays, empty) and takes
    /// the new parent's first empty slot, else a new one at the end. The local transform is not touched.</summary>
    static void AttachChild(Obj parent,Obj child)
    {
        if(child.Parent is {} old){int was=old.Slots.IndexOf(child);if(was>=0)old.Slots[was]=null;}
        int free=parent.Slots.IndexOf(null);
        if(free>=0)parent.Slots[free]=child;else parent.Slots.Add(child);
        child.Parent=parent;
    }
    /// <summary>GetObjectByName: the object itself, then its children in slot order, depth first. Shapes count. Names
    /// are pooled strings in the game, so the comparison ignores case.</summary>
    static Obj? Find(Obj from,string name)
    {
        if(name.Length==0)return null;
        if(from.Name.Equals(name,StringComparison.OrdinalIgnoreCase))return from;
        foreach(var child in from.Slots)if(child!=null&&Find(child,name) is {} hit)return hit;
        return null;
    }
    static bool Under(Obj? node,Obj ancestor){for(;node!=null;node=node.Parent)if(node==ancestor)return true;return false;}
    /// <summary>The first socket a name fits [0x1D67B50]. <paramref name="wanted"/> is the whole name being looked for
    /// (a plug, or a remap keyword's socket piece), <paramref name="tail"/> its tail and <paramref name="variant"/>
    /// the variant to hold against the socket's. Tails are compared byte for byte, but on pooled strings: the game
    /// keeps one copy of a name whatever its case [0x1B43DB0 hashes the folded characters and compares with
    /// _stricmp], so a socket whose whole name equals the wanted name ignoring case is the very same string and
    /// fits. Two names that differ in their first two characters are two strings; whether their tails then agree in
    /// case depends on which spelling the running game met first, which a preview cannot know. They are compared as
    /// written.</summary>
    static Fo4ConnectPoint? Match(List<Fo4ConnectPoint> sockets,string wanted,string tail,string variant)
    {
        foreach(var socket in sockets){
            if(Fo4NifInfo.Split(socket.Name) is not {} s)continue;
            if(s.Variant.Length>0&&variant.Length>0&&!s.Variant.Equals(variant,StringComparison.OrdinalIgnoreCase))continue;
            if(s.Tail==tail||socket.Name.Equals(wanted,StringComparison.OrdinalIgnoreCase))return socket;
        }
        return null;
    }
    /// <summary>The node a socket hangs from [0x1D670B0]. <paramref name="fade"/> is null for a remap, which looks in
    /// the carrying node's subtree only. With a variant, a name "X|0..." is looked up as "X|" + variant [0x1D68010].</summary>
    static Obj SocketParent(Fo4ConnectPoint socket,Obj holder,Obj? fade,string variant,out string how)
    {
        string name=socket.ParentNode;
        if(name.Length==0){how="empty";return holder;}
        if(variant.Length>0&&name.IndexOf('|') is var bar and >=0&&bar+1<name.Length&&name[bar+1]=='0')name=name[..(bar+1)]+variant;
        var hit=Find(holder,name);how="subtree";
        if(hit==null&&fade!=null&&fade!=holder){hit=Find(fade,name);how="fade node";}
        // A mounted part's root carries its socket's name by now, so a socket that names its own NIF root finds
        // nothing and gets the carrying node, which is that root.
        if(hit==null){how=name.Equals(holder.NifName,StringComparison.OrdinalIgnoreCase)?"its own renamed root":"missing";return holder;}
        if(!hit.IsNode){how="shape";return holder;}
        return hit;
    }
    static Matrix4x4 ToRoot(Obj node,Obj root){var m=Matrix4x4.Identity;for(Obj? up=node;up!=null&&up!=root;up=up.Parent)m*=up.Local;return m;}
    static float Degrees(Matrix4x4 a,Matrix4x4 b)
    {
        static Quaternion Q(Matrix4x4 m){Matrix4x4.Decompose(m,out _,out var q,out _);return q;}
        float dot=MathF.Abs(Quaternion.Dot(Quaternion.Normalize(Q(a)),Quaternion.Normalize(Q(b))));
        return float.IsNaN(dot)?0:2*MathF.Acos(Math.Clamp(dot,0,1))*180/MathF.PI;
    }

    public WeaponBuild DefaultBuild(GameRecord record,bool firstPerson=false)=>Build(record,null,firstPerson);

    /// <summary>Assembles the object with the given mods (null: the default template).</summary>
    public WeaponBuild Build(GameRecord record,Fo4Selection? selection=null,bool firstPerson=false)
    {
        var build=new WeaponBuild{Weapon=record.Key,EditorId=record.EditorId,FormType=record.Kind,FirstPerson=firstPerson};
        var item=Data.Moddable(record);
        if(item==null){build.Issues.Add(new("NotModdable",record.Kind));return build;}
        if(item.Error!=null)build.Issues.Add(new("RecordError",item.Error));
        if(item.Note!=null)build.Issues.Add(new("RecordNote",item.Note));
        selection??=DefaultSelection(record);build.Selection=selection;
        var instance=InstanceList(item,selection);
        foreach(string key in instance.Missing)build.Issues.Add(new("UnresolvedMod",key));
        // A mod whose attach point nothing offers is not in the instance. Without a model that changes nothing to look at.
        foreach(var m in instance.Dropped){
            var mod=Data.Omod(m.OmodKey)!;build.ModsNotAttached.Add(mod.Key);
            if(mod.Model!=null)build.Issues.Add(new("AttachPointNotOffered",$"{mod.EditorId} needs {Data.EditorId(mod.AttachPoint)}"));
        }
        var active=instance.Kept.Select(p=>p.Mod).ToList();
        foreach(var mod in active){
            if(mod.Error!=null)build.Issues.Add(new("RecordError",$"{mod.EditorId}: {mod.Error}"));
            if(mod.Note!=null)build.Issues.Add(new("RecordNote",$"{mod.EditorId} {mod.Note}"));
            if(mod.FormType!=item.FormType&&mod.FormType!="NONE")build.Issues.Add(new("FormTypeMismatch",$"{mod.EditorId} targets {mod.FormType}"));
        }
        foreach(var pick in selection.Picks){
            if(pick.Chosen!=null&&!selection.Mods.Any(m=>m.OmodKey.Equals(pick.Chosen,StringComparison.OrdinalIgnoreCase)))continue;
            build.Issues.Add(new("RandomPick",$"{Data.EditorId(pick.Collection)}: {(pick.Chosen==null?"nothing":Data.EditorId(pick.Chosen))} shown, one of {pick.Alternatives.Count} the game picks at random{(pick.Optional?", or none":"")}"));
        }
        build.Keywords=Keywords(item,selection,active);
        build.Zoom=item.Zoom;build.ColorIndex=null;

        // Object-wide properties, in instance order: material swaps, colour remapping index, zoom data.
        ushort? swapTarget=Fo4PropertyTarget.MaterialSwaps(item.FormType),colorTarget=Fo4PropertyTarget.ColorRemappingIndex(item.FormType);
        void Properties(IEnumerable<Fo4Property> properties,string source){
            foreach(var p in properties){
                if(p.Target==swapTarget&&p.IsForm){
                    if(p.FormKey==null)continue;
                    var swap=Data.MaterialSwap(p.FormKey);
                    if(swap==null){build.Issues.Add(new("UnresolvedMaterialSwap",$"{source}: {p.FormKey}"));continue;}
                    if(p.Function==0)build.MaterialSwaps.Clear();
                    if(p.Function==1){build.MaterialSwaps.RemoveAll(c=>c.SwapEditorId==swap.EditorId);continue;}
                    build.MaterialSwaps.AddRange(Changes(swap,source));
                }
                else if(p.Target==colorTarget&&p.ValueType==Fo4ValueType.Float){
                    float now=build.ColorIndex??0;
                    build.ColorIndex=p.Function switch{0=>p.Float1,1=>now*p.Float1+p.Float2,_=>now+p.Float1};
                }
                else if(item.FormType=="WEAP"&&p.Target==Fo4PropertyTarget.WeaponZoomData&&p.IsForm&&p.FormKey!=null&&p.Function!=1)build.Zoom=p.FormKey;
            }
        }
        if(selection.Combination>=0&&selection.Combination<item.Combinations.Length)Properties(item.Combinations[selection.Combination].Properties,"template");
        foreach(var mod in active)Properties(mod.Properties,mod.EditorId);

        // Part 0 is the record's own model. An object without one still gets a root; it has no socket, so nothing can
        // be attached to it. The game keys the detailed models on "this is the player", not on the view (biped weapon
        // loader at 0x1BFEE0 takes MOD4 for either of the player's bipeds; the mod model loader at 0x2F2F80 tries
        // "_1st" for the first person biped, else "_1", only when the owner is the player). An NPC gets the plain files.
        bool player=firstPerson||PlayerModels;build.Player=player;
        string? rootModel=player&&item.FirstPersonModel!=null?item.FirstPersonModel:item.Model;
        var rootSwap=player&&item.FirstPersonModel!=null?item.FirstPersonMaterialSwapKey:item.MaterialSwapKey;
        var root=new WeaponPart{Index=0,Model=rootModel??"",Attached=true,ColorIndex=player&&item.FirstPersonModel!=null?item.FirstPersonColorIndex:item.ColorIndex};
        if(rootModel==null)build.Issues.Add(new("NoBaseModel",item.EditorId));else Load(build,root,item.EditorId);
        OwnSwap(build,root,rootSwap,item.EditorId);
        var weapon=Instantiate(root);

        // Pass 1 [0x408A0]: the model of every mod in the instance that names one, in instance order.
        var models=new List<Model>();
        foreach(var placed in instance.Kept){
            var mod=placed.Mod;
            // A bare collection wrapper (no model, no property) is in the game's list but changes nothing; it is not counted as a stat mod.
            if(mod.Model==null){if(!mod.Collection||mod.Properties.Length>0)build.ModsWithoutModel.Add(mod.Key);continue;}
            // An OMOD has one model field. For the player the game looks for a file beside it: "_1st" in the first
            // person view, else "_1" (395 of the 486 base game weapon mod models ship a "_1" sibling no record names).
            string model=mod.Model;
            if(player&&FirstPersonSibling(model,firstPerson) is {} sibling)model=sibling;
            var part=new WeaponPart{InstanceOrder=models.Count,Model=model,FirstPersonVariant=model!=mod.Model,Omod=mod.Key,OmodEditorId=mod.EditorId,AttachPoint=mod.AttachPoint,AttachPointEditorId=Data.EditorId(mod.AttachPoint),ColorIndex=mod.ColorIndex};
            if(selection.Picks.FirstOrDefault(p=>mod.Key.Equals(p.Chosen,StringComparison.OrdinalIgnoreCase)) is {} pick)part.OneOf=pick.Alternatives.Count;
            Load(build,part,mod.EditorId);
            OwnSwap(build,part,mod.MaterialSwapKey,mod.EditorId);
            models.Add(new Model{Part=part,Mod=mod,Root=part.Loaded?Instantiate(part):null,Variant=placed.Installed.Index!=0?placed.Installed.Index.ToString(System.Globalization.CultureInfo.InvariantCulture):""});
        }
        // Pass 2 [0x412B0, 0x2F3290]: attach each in the same order; on failure try inside the other loaded models.
        for(int k=0;k<models.Count;k++){
            var m=models[k];if(m.Root==null)continue;
            bool done=TryAttach(build,weapon,weapon,m);
            for(int i=models.Count-2;i>=0&&!done;i--)if(models[i].Root is {} other&&other!=m.Root)done=TryAttach(build,weapon,other,m);
            for(int i=0;i<models.Count&&!done;i++)if(models[i].Root is {} other&&other!=m.Root)done=TryAttach(build,weapon,other,m);
        }
        var moves=Remaps(build,weapon);
        Finish(build,root,weapon,models,moves);

        foreach(var part in build.Parts){
            part.MaterialSwaps.AddRange(build.MaterialSwaps);
            part.ColorIndex??=build.ColorIndex;
            if(part.Nif==null)continue;
            foreach(var shape in part.Nif.Shapes){
                if(shape.Material.Length==0||part.Materials.ContainsKey(shape.Material))continue;
                // Each swap looks at the material the shape has by then, so two swaps can chain.
                // A substitution with no replacement path only sets the colour remapping index of that material.
                string key=Fo4Records.MaterialKey(shape.Material);string? final=null;float? color=null;
                foreach(var change in part.MaterialSwaps){
                    if(change.OriginalKey!=key)continue;
                    if(change.ColorIndex!=null)color=change.ColorIndex;
                    if(change.Replacement.Length>0){final=change.Replacement;key=Fo4Records.MaterialKey(final);}
                }
                if(final!=null)part.Materials[shape.Material]=final;
                if(color!=null)part.MaterialColors[shape.Material]=color.Value;
            }
        }
        return build;
    }

    /// <summary>One attach attempt with a search parent [0x2F3570, 0x1D67DC0]. A root without BSConnectPoint::Children
    /// is put under the search parent as it is and the attempt counts as failed, which is what sends such a part on
    /// through the fallback loop. Otherwise the tree under the search parent is searched for a socket.</summary>
    bool TryAttach(WeaponBuild build,Obj weapon,Obj parent,Model m)
    {
        var child=m.Root!;
        if(!m.Part.Nif!.HasPlugData){
            m.Part.NoPlug=true;
            if(!Under(parent,child))AttachChild(parent,child);
            return false;
        }
        return Search(build,weapon,parent,parent,m);
    }
    /// <summary>The socket search [0x1D691E0]: this node, then its child nodes in slot order, depth first.</summary>
    bool Search(WeaponBuild build,Obj weapon,Obj start,Obj node,Model m)
    {
        if(node.Sockets!=null)foreach(string plug in m.Part.Nif!.Children){
            if(Fo4NifInfo.Split(plug) is not {} p)continue;
            if(Match(node.Sockets,plug,p.Tail,m.Variant.Length>0?m.Variant:p.Variant) is not {} socket)continue;
            Mount(build,weapon,start,node,socket,plug,m);
            return true;
        }
        foreach(var child in node.Slots)if(child is {IsNode:true}&&Search(build,weapon,start,child,m))return true;
        return false;
    }
    /// <summary>Puts a part on a socket [0x1D67180].</summary>
    void Mount(WeaponBuild build,Obj weapon,Obj start,Obj holder,Fo4ConnectPoint socket,string plug,Model m)
    {
        var part=m.Part;var child=m.Root!;
        // The nearest fade node at or above the carrying node, else the topmost node.
        var fade=holder;while(!fade.Fade&&fade.Parent!=null)fade=fade.Parent;
        var parent=SocketParent(socket,holder,fade,m.Variant,out string how);
        m.Socket=socket;m.Holder=holder;m.Plug=plug;
        part.FoundIn=start!=weapon?"other model":holder==weapon?"weapon root":"tree";
        Count("socket found: "+part.FoundIn);Count("socket parent node: "+how);
        if(plug!=part.Nif!.Children[0])Count("socket matched by a later plug name");
        if(!holder.IsPartRoot)Count("socket carried by a node that is not a part root");
        if(Fo4NifInfo.TailByPrefix(socket.Name)!=Fo4NifInfo.TailByPrefix(plug))Count("socket matched only because two characters are dropped unseen");
        if(Fo4NifInfo.Tail(socket.Name)!=Fo4NifInfo.Tail(plug))Count("socket matched because the two names are one pooled string");
        if(Under(parent,child)){
            // The game would hang the part under its own subtree here, which cuts it loose from the weapon.
            m.Loop=true;build.Issues.Add(new("AttachLoop",$"{part.OmodEditorId}: {socket.Name} is on a part that already hangs from {part.Model}"));return;
        }
        if(how=="missing"){
            if(SkeletonBones.Contains(socket.ParentNode))part.SocketNamesMissingBone=socket.ParentNode;
            else build.Issues.Add(new("SocketParentNodeMissing",$"{holder.Part.Model}: {socket.Name} names node '{socket.ParentNode}'"));
        }
        child.Name=socket.Name;
        AttachChild(parent,child);
        if(part.Skinned){
            Count("skinned plug mounted");
            foreach(var direct in child.Slots)if(direct!=null)direct.Local=socket.Local;
            child.Local=Matrix4x4.Identity;part.DirectChildLocal=socket.Local;
        }
        else child.Local=socket.Local;
        // With an attach index, names "X|0" inside the part become "X|<index>" [0x1D68130, visitor 0x1D681C0]. Which
        // objects the visit covers was not read; every object of the part is assumed.
        if(m.Variant.Length>0&&m.Variant!="0"){
            void Rename(Obj o){if(o.Name.IndexOf('|') is var bar and >=0&&bar+1<o.Name.Length&&o.Name[bar+1]=='0')o.Name=o.Name[..(bar+1)]+m.Variant;foreach(var c in o.Slots)if(c!=null&&c.Part==part)Rename(c);}
            Rename(child);
        }
    }

    /// <summary>Splits a Function Call keyword's EditorID the way the game does [0x1B1290]: at every "_", empty pieces
    /// dropped. "remapNode_CMissile_P-Missile" gives the node CMissile and the socket P-Missile; the bare "remapNode"
    /// gives ProjectileNode and P-ProjectileNode [0x1B14F0, 0x1B1CAC]; further pieces are not read. A node or socket
    /// name can therefore not contain "_".</summary>
    public static (string Node,string Socket)? ParseRemap(string editorId)
    {
        var tokens=editorId.Split('_',StringSplitOptions.RemoveEmptyEntries);
        if(tokens.Length==0||!tokens[0].Equals("remapNode",StringComparison.OrdinalIgnoreCase))return null;
        return (tokens.Length>1?tokens[1]:"ProjectileNode",tokens.Length>2?tokens[2]:"P-ProjectileNode");
    }
    sealed record Move(string Keyword,string NodeName,string SocketName,Obj? Node,Obj? Holder,Fo4ConnectPoint? Socket,Obj? Parent,Matrix4x4 Before,string? Note);
    /// <summary>Runs the remap keywords in instance keyword order on the assembled tree [0x1B14F0, 0x1B1C00].</summary>
    List<Move> Remaps(WeaponBuild build,Obj weapon)
    {
        var moves=new List<Move>();
        foreach(string key in build.Keywords){
            if(Data.KeywordType(key)!=8||ParseRemap(Data.EditorId(key)) is not {} remap)continue;
            string id=Data.EditorId(key);
            var node=Find(weapon,remap.Node);
            (Fo4ConnectPoint Socket,Obj Holder)? found=null;
            if(Fo4NifInfo.Split(remap.Socket) is {} wanted){
                // Children first, then the object itself; the first object whose own sockets have the name ends the walk.
                (Fo4ConnectPoint,Obj)? Walk(Obj o){
                    foreach(var c in o.Slots)if(c!=null&&Walk(c) is {} below)return below;
                    return o.Sockets!=null&&Match(o.Sockets,remap.Socket,wanted.Tail,wanted.Variant) is {} s?(s,o):((Fo4ConnectPoint,Obj)?)null;
                }
                found=Walk(weapon);
            }
            Count(node==null?"remap: node not in the weapon":found==null?"remap: socket not in the weapon":"remap: node and socket found");
            // A keyword can name a node or socket that only another barrel or scope brings, so neither is an issue.
            if(node==null){moves.Add(new(id,remap.Node,remap.Socket,null,found?.Holder,found?.Socket,null,Matrix4x4.Identity,"the node is in no attached part"));continue;}
            if(found is not {} hit){moves.Add(new(id,remap.Node,remap.Socket,node,null,null,null,Matrix4x4.Identity,"the socket is in no attached part"));continue;}
            var before=ToRoot(node,weapon);
            var parent=SocketParent(hit.Socket,hit.Holder,null,"",out _);
            string? note=node==weapon?"the node is the weapon root":Under(parent,node)?"the socket's parent node is under the node itself":null;
            if(note==null){
                // Translation only [0x1B1D03]: the node keeps its rotation and scale.
                node.Local.Translation=hit.Socket.Translation;
                AttachChild(parent,node);
            }
            moves.Add(new(id,remap.Node,hit.Socket.Name,node,hit.Holder,hit.Socket,parent,before,note));
        }
        return moves;
    }

    /// <summary>Reads the finished tree back into the build: which parts are attached and where, the part order, the
    /// node moves, and which node each bone name lands on.</summary>
    void Finish(WeaponBuild build,WeaponPart rootPart,Obj weapon,List<Model> models,List<Move> moves)
    {
        // The weapon root's own local transform is replaced by identity before it goes on the actor [0x1C2215].
        void Reach(Obj o,Matrix4x4 parent,bool first){o.World=first?Matrix4x4.Identity:o.Local*parent;o.Reached=true;foreach(var c in o.Slots)if(c!=null)Reach(c,o.World,false);}
        Reach(weapon,Matrix4x4.Identity,true);
        foreach(var m in models)m.Part.Attached=m.Root is {Reached:true};
        // Part order: every attached part after the part it hangs from, otherwise instance order.
        build.Parts.Add(rootPart);
        var waiting=models.Select(m=>m).ToList();
        while(waiting.Count>0){
            int at=waiting.FindIndex(m=>!m.Part.Attached||build.Parts.Contains(m.Root!.Parent!.Part));
            if(at<0)at=0;
            waiting[at].Part.Index=build.Parts.Count;build.Parts.Add(waiting[at].Part);waiting.RemoveAt(at);
        }
        foreach(var m in models){
            var part=m.Part;
            if(m.Root==null){part.NotAttachedReason="the model did not load";continue;}
            var nif=part.Nif!;
            if(m.Socket!=null){part.ParentConnectPoint=m.Socket.Name;part.ChildConnectPoint=m.Plug;}
            if(!part.Attached){
                if(part.NoPlug){
                    var host=m.Root.Parent?.Part??part;
                    Count("part without plug: ends under a part that is not attached");
                    part.NotAttachedReason=$"no plug; the game leaves it under {host.Model}, which is not attached";
                    build.Issues.Add(new("NotAttached",$"{part.OmodEditorId}: {part.Model} has no plug and ends under {host.OmodEditorId}, which is not attached"));
                }
                else if(m.Loop){Count("plug mounted into a loop");part.NotAttachedReason="its socket is on a part that hangs from it";}
                else if(m.Socket==null){
                    Count("plug without socket: not attached");
                    // Would the reading this tool used before have found one? Prefix cut only for "P-" / "C-", tails compared ignoring case.
                    string? loose=null;
                    foreach(var other in models.Where(o=>o!=m&&o.Part.Nif is {Loaded:true}).Select(o=>o.Part).Prepend(rootPart)){
                        if(other.Nif is not {Loaded:true} host)continue;
                        foreach(string plug in nif.Children)if(host.AllSockets.FirstOrDefault(s=>Fo4NifInfo.TailByPrefix(s.Name).Equals(Fo4NifInfo.TailByPrefix(plug),StringComparison.OrdinalIgnoreCase)) is {} near){loose??=$"{near.Name} of {other.Model}";}
                    }
                    if(loose!=null)Count("plug without socket that the old name rule matched");
                    part.NotAttachedReason=nif.Children.Count==0?"its plug data lists no name":"no loaded model has a socket for its plug";
                    build.Issues.Add(new("UnmatchedConnectPoint",$"{part.OmodEditorId}: {part.Model} has {string.Join(", ",nif.Children.DefaultIfEmpty("no plug name"))}; no socket in any loaded model, so the game does not attach it"+(loose!=null?$" (ignoring case or the prefix it would fit {loose})":"")));
                }
                else{
                    Count("plug mounted on a part that is not attached");
                    part.NotAttachedReason=$"it sits on {m.Socket.Name} of {m.Holder!.Part.Model}, which is not attached";
                    build.Issues.Add(new("NotAttached",$"{part.OmodEditorId}: {part.Model} sits on {m.Socket.Name} of {m.Holder.Part.OmodEditorId??"the base model"}, which is not attached"));
                }
                continue;
            }
            var r=m.Root;var parent=r.Parent!;
            part.Transform=r.World;part.LocalToParentNode=r.Local;
            part.ParentNodePart=parent.Part.Index;part.ParentNode=parent.NifName;part.ParentNodeOrdinal=parent.Source?.NodeOrdinal??0;
            part.ParentNodeIsSkeletonBone=SkeletonBones.Contains(part.ParentNode);
            // The scene finds the node by name in that part. Say so when the name would land on another node there.
            if(!parent.IsPartRoot&&parent.Part.Nif!.Tree.FirstOrDefault(n=>n.IsNode&&n.Name.Equals(parent.NifName,StringComparison.OrdinalIgnoreCase))!=parent.Source)Count("parent node name is not the first of that name in its NIF");
            if(part.NoPlug){
                Count(parent==weapon?"part without plug: under the weapon root":"part without plug: under the last other model");
                if(!parent.IsPartRoot)Count("part without plug: parent is not a part root");
            }
            else{
                part.Parent=m.Holder!.Part.Index;
                if(!part.Skinned)part.Residual=Residual(part,parent.World,m.Socket!);
            }
        }
        // A mod whose model is the base model again, at the same place (a common pattern in mod-made weapons: the WEAP
        // names the receiver NIF and so does its receiver mod).
        foreach(var part in build.Parts.Skip(1))if(part.Attached&&build.Parts.Take(part.Index).FirstOrDefault(e=>e.Loaded&&e.Attached&&e.Model.Equals(part.Model,StringComparison.OrdinalIgnoreCase)&&e.Transform.Equals(part.Transform)) is {} twin)part.DuplicateOf=twin.Index;

        foreach(var move in moves){
            if(move.Node==null||move.Socket==null||move.Holder==null||move.Parent==null){
                build.NodeRemaps.Add(new(move.Keyword,move.NodeName,move.Node?.Part.Index??-1,move.SocketName,move.Holder?.Part.Index??-1,"",-1,false,Matrix4x4.Identity,Matrix4x4.Identity,Matrix4x4.Identity,float.NaN){Note=move.Note});continue;
            }
            var node=move.Node;var after=node.World;
            float distance=Vector3.Distance(after.Translation,move.Before.Translation);
            float turn=Degrees(after,move.Socket.Local*move.Parent.World);
            Count(distance<0.05f?"remap: node rests on its socket (under 0.05)":distance<1?"remap: node rests near its socket (under 1)":"remap: node rests away from its socket");
            if(turn>0.1f)Count("remap: node keeps an orientation the socket does not have (over 0.1 degrees)");
            string? note=move.Note??(!node.IsNode?"the name lands on a shape, which the scene cannot move":node.IsPartRoot?"the node is a part root":null);
            if(note==null&&node.Part.Nif!.Tree.FirstOrDefault(n=>n.IsNode&&n.Name.Equals(node.NifName,StringComparison.OrdinalIgnoreCase))!=node.Source){Count("remapped node is not the first of its name in its NIF");}
            if(note!=null)Count("remap: "+note);
            build.NodeRemaps.Add(new(move.Keyword,node.NifName.Length>0?node.NifName:move.NodeName,node.Part.Index,move.Socket.Name,move.Holder.Part.Index,move.Parent.NifName,note==null?move.Parent.Part.Index:-1,
                SkeletonBones.Contains(move.Parent.NifName),node.Local,after,move.Before,distance){TurnFromSocket=turn,Note=note});
        }
        // A part with no plug is normal when the instance remaps its nodes onto sockets (the Nuka-World handmade rifle's
        // iron sights are one CFrontSight node, remapped to the barrel's P-FrontSight). Otherwise it is worth a warning.
        foreach(var part in build.Parts)if(part.NoPlug&&part.Attached&&!build.NodeRemaps.Any(r=>r.Part==part.Index&&r.SocketPart>=0))build.Issues.Add(new("NoChildConnectPoint",$"{part.OmodEditorId}: {part.Model}"));

        // Which node each bone name lands on [0x1BA2CC0]: the first object of the name, an object before its children,
        // children in slot order. Mounted part roots carry their socket's name by now.
        var first=new Dictionary<string,Obj>(StringComparer.OrdinalIgnoreCase);
        void Scan(Obj o){if(o.Name.Length>0)first.TryAdd(o.Name,o);foreach(var c in o.Slots)if(c!=null)Scan(c);}
        Scan(weapon);
        var skeletonNodes=SkeletonNifNodes;
        foreach(var group in first.Where(f=>f.Value.IsNode&&!f.Value.IsPartRoot&&f.Value!=weapon&&!skeletonNodes.Contains(f.Key)).GroupBy(f=>f.Value.Part)){
            var part=group.Key;var owner=part.DuplicateOf>=0?build.Parts[part.DuplicateOf]:part;
            owner.DrivenNodes=owner.DrivenNodes.Concat(group.Where(f=>part.Nif!.Tree.FirstOrDefault(n=>n.IsNode&&n.Name.Equals(f.Value.NifName,StringComparison.OrdinalIgnoreCase))==f.Value.Source).Select(f=>f.Value.NifName)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        var bones=SkeletonBones;
        foreach(var f in first)if(bones.Contains(f.Key)&&!skeletonNodes.Contains(f.Key)){
            if(!f.Value.IsNode)Count("bone name lands on a shape");else if(f.Value.IsPartRoot)Count("bone name lands on a part root");
        }
    }

    /// <summary>Use the player's models (MOD4 and the "_1" files) in a third person build too, as the game does for the
    /// player. Off shows what an NPC holds. A first person build always uses them.</summary>
    public bool PlayerModels;
    /// <summary>"meshes\x\barrel.nif" gives "meshes\x\barrel_1st.nif" (first person only) or "meshes\x\barrel_1.nif",
    /// whichever exists first, else null.</summary>
    public string? FirstPersonSibling(string model,bool firstPerson=true)
    {
        if(!model.EndsWith(".nif",StringComparison.OrdinalIgnoreCase)||model.EndsWith("_1.nif",StringComparison.OrdinalIgnoreCase)||model.EndsWith("_1st.nif",StringComparison.OrdinalIgnoreCase))return null;
        if(firstPerson){string first=model[..^4]+"_1st.nif";if(Nif(first).Exists)return first;}
        string sibling=model[..^4]+"_1.nif";
        return Nif(sibling).Exists?sibling:null;
    }
    IEnumerable<Fo4MaterialChange> Changes(Fo4MaterialSwap swap,string source)=>swap.Substitutions.Select(s=>
        new Fo4MaterialChange(Fo4Records.MaterialKey(s.Original),s.Original,Fo4Records.MaterialPath(s.Replacement),s.ColorIndex,swap.EditorId,source));
    void OwnSwap(WeaponBuild build,WeaponPart part,string? swapKey,string source)
    {
        if(swapKey==null)return;
        var swap=Data.MaterialSwap(swapKey);
        if(swap==null){build.Issues.Add(new("UnresolvedMaterialSwap",$"{source}: {swapKey}"));return;}
        part.MaterialSwaps.AddRange(Changes(swap,source));
    }
    void Load(WeaponBuild build,WeaponPart part,string source)
    {
        var nif=Nif(part.Model);part.Nif=nif;part.Exists=nif.Exists;part.Loaded=nif.Loaded;
        if(!nif.Exists){build.Issues.Add(new("MissingNif",$"{source}: {part.Model}"));return;}
        if(!nif.Loaded){build.Issues.Add(new("NifError",$"{source}: {part.Model}: {nif.Error}"));return;}
        foreach(string material in nif.MaterialErrors)build.Issues.Add(new("MaterialError",$"{source}: {part.Model}: {material}"));
        part.Skinned=nif.ChildrenSkinned;
        var bones=SkeletonBones;
        part.SkeletonNodes=nif.Nodes.Keys.Where(bones.Contains).OrderBy(n=>n,StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Recomputes where the socket is with the engine's Transform_Class (its own compose code, OpenTK types)
    /// and returns how far the part's origin is from it. A convention mismatch between this file and the engine shows
    /// up here as a non-zero distance on any rotated socket.</summary>
    static float Residual(WeaponPart part,Matrix4x4 parentNodeWorld,Fo4ConnectPoint socket)
    {
        static FO4_Base_Library.Transform_Class From(Matrix4x4 m)=>new(new OpenTK.Mathematics.Matrix4(m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44));
        var q=socket.Rotation;
        var socketLocal=new FO4_Base_Library.Transform_Class{Translation=socket.Translation,Scale=socket.Scale,
            Rotation=FO4_Base_Library.BSConnectPointReader.QuatToMatrix33(new Quaternion(q.W,q.X,q.Y,q.Z))};
        var world=From(parentNodeWorld).ComposeTransforms(socketLocal);
        var t=world.Translation;
        return Vector3.Distance(new Vector3(t.X,t.Y,t.Z),part.Transform.Translation);
    }
}
