namespace FO4Preview;

/// <summary>One NIF of an assembled weapon.
/// <para><paramref name="Local"/> places the part's root relative to the weapon root (the base NIF's root, which sits on
/// the skeleton's WEAPON bone) in the weapon's rest pose, in NIF units, row-vector convention (translation in M41..M43).
/// A one-part list with the identity is a plain weapon.</para>
/// <para><paramref name="MaterialSwaps"/> maps an original BGSM / BGEM path to its replacement; it is applied to the
/// part's shaders before they resolve their material.</para>
/// <para><paramref name="ParentNode"/> names the node the part hangs from, as the parent field of the connect point it
/// was attached to gives it (WeaponMagazine for a magazine). The part then follows that node when the clip moves it.
/// Null hangs the part from the weapon root. The node is looked up in the parts earlier in the list, or in the part
/// <see cref="ParentPart"/> names.</para>
/// <para><paramref name="PaletteScale"/> is the palette row a colour remap selects, as the material's
/// GrayscaleToPaletteScale (0..1). <paramref name="ColorRemapIndex"/> is kept for the weapon lane; the scene applies it
/// as that scale only when PaletteScale is null and the index is 0 or 1.</para></summary>
public sealed record WeaponPartPlacement(string Model,System.Numerics.Matrix4x4 Local,IReadOnlyDictionary<string,string>? MaterialSwaps=null,int? ColorRemapIndex=null,string? ParentNode=null,float? PaletteScale=null)
{
    /// <summary>Index in the list of the part that holds <see cref="ParentNode"/>, or -1 to search the earlier parts
    /// by name. With an index and a name that part lacks, the part hangs from that part's root.</summary>
    public int ParentPart{get;init;}=-1;
    /// <summary>The part's root relative to its parent node. Null derives it from <see cref="Local"/> and the parent
    /// node's rest transform.</summary>
    public System.Numerics.Matrix4x4? LocalToParentNode{get;init;}
    /// <summary>True drops the local transform of the NIF's own root node: the placement stands in its place, as the
    /// game does for a part put on a connect point. False keeps it under the placement.</summary>
    public bool ReplaceRootLocal{get;init;}
    /// <summary>Palette row per material, keyed by <see cref="MaterialOverrides.MaterialKey"/> of the material the
    /// shape ends up with (after <see cref="MaterialSwaps"/>). A material without an entry uses <see cref="PaletteScale"/>.</summary>
    public IReadOnlyDictionary<string,float>? MaterialPaletteScales{get;init;}
    /// <summary>Text for logs: the object mod the part comes from.</summary>
    public string? Label{get;init;}
    /// <summary>Names of this part's nodes that follow a clip's bone of the same name. The game binds each bone to one
    /// node only, the first of that name in the assembled weapon, and the assembler says here which part holds it.
    /// Null: the scene takes the first node of the name over the parts in list order.</summary>
    public IReadOnlyCollection<string>? DrivenNodes{get;init;}
    /// <summary>Set for a part mounted through a skinned plug (the Skinned byte of its BSConnectPoint::Children): the
    /// game leaves the part root without a transform and gives every direct child of the root, node or shape, this
    /// transform in place of its own.</summary>
    public System.Numerics.Matrix4x4? DirectChildLocal{get;init;}
}

/// <summary>Moves a node of one weapon part under a node of another, with a new local transform (the game's
/// remapNode keywords: a front sight onto the barrel's socket, the projectile node onto the muzzle). Indexes are
/// positions in the placement list. A <paramref name="ParentNode"/> the parent part lacks means that part's root.</summary>
public sealed record WeaponNodeMove(int Part,string Node,int ParentPart,string ParentNode,System.Numerics.Matrix4x4 Local,string? Label=null);
