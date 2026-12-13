namespace FO4Preview;

// Every rule about how Fallout 4 turns an NPC_ record into a visible actor that this program does not get from the
// engine library's own code sits here, each with where it comes from:
//   "binary"   read out of Fallout4.exe 1.10.163 by the worker studying the executable, forwarded with the address
//   "cited"    an engine library comment that quotes the game's or the Creation Kit's disassembly
//   "verified" checked against game files in this project
//   "assumed"  none of the above
// A rule that turns out different is a change in this file only.
public static class Fo4NpcRules
{
    // ---- Templates (binary, 0x5B81B0) ----
    // Per category c the template form is TPTA[c] when set, else TPLT, and it is used only when ACBS template flag bit
    // c is set. Templates nest. The template must be an NPC_; a leveled actor (LVLN) is resolved by the spawn code, not
    // statically. Traits (bit 0) copies sex, race, skin (WNAM), height, body weights (MWGT) and all face data: hair
    // and facial hair colour, face texture set, QNAM, head parts, MSDK / MSDV morphs, tint layers and FMRI / FMRS
    // region values, and makes the template the actor's "face NPC".
    public const int TemplateTraits=0,TemplateInventory=8;
    public const int TemplateDepthLimit=16;
    // Preview choice: for a leveled actor the first entry that leads to an NPC_ is taken, and the look says so.
    // Assumed: FMIN (morph intensity) and MRSV (body region values) travel with the traits, and the default outfit
    // (DOFT) with the Inventory category (bit 8).

    // ---- Baked FaceGen: when (binary, 0x67B970 and 0x679B20) ----
    // With bUseFaceGenPreprocessedHeads (default 1) the game loads the baked NIF of the root of the face NPC chain when
    // that root is eligible. An eligible actor whose baked file is missing gets NO head in game: there is no run-time
    // fallback. An actor that is not eligible has its head built at run time from the record.
    /// <summary>False builds every head at run time, as bUseFaceGenPreprocessedHeads=0 does.</summary>
    public static bool UsePreprocessedHeads=true;
    public static readonly string[] OfficialMasters=["DLCRobot.esm","DLCworkshop01.esm","DLCCoast.esm","DLCworkshop02.esm","DLCworkshop03.esm","DLCNukaWorld.esm","DLCUltraHighResolution.esm"];
    // The two spouse forms are named by EditorID here (Fallout4.esm 0A7D34 and 0A7D35); that these are the forms the
    // executable tests is inferred from their names.
    public static readonly string[] PlayerSpouses=["MQ101PlayerSpouseMale","MQ101PlayerSpouseFemale"];
    public const string PlayerChildKeyword="PlayerChildKeyword";
    /// <summary>What the eligibility test reads about the root of the face NPC chain. WinningFileIsMaster is the
    /// master flag of the file that holds the winning record: bit 0 of its header flags, which the .esm and .esl
    /// extensions force. WinningFileIsFirst is "compile index 0", in practice Fallout4.esm.</summary>
    public readonly record struct BakedSubject(uint ObjectId,string DefinedIn,string EditorId,string WinningFile,bool WinningFileIsMaster,bool WinningFileIsFirst,bool WinningFileInCcc,IReadOnlyCollection<string> Keywords,bool RaceHasFaceGenHead);
    /// <summary>The one place that decides whether the game uses the baked head of an actor (the root of its face NPC
    /// chain). Binary, 0x679B20 in 1.10.163 and 0x68B900 in 1.10.984, confirmed branch by branch: eligible only when the
    /// actor is not the player (form 7), not a player spouse form, has no PlayerChildKeyword, and the file of its
    /// WINNING record has the master flag and is the first file, one of the seven DLC masters or a Fallout4.ccc plugin.
    /// A master-flagged mod plugin does not pass: its actors are built at run time even when it ships FaceGeom files.
    /// A save's face changes also make an actor ineligible, which a previewer cannot know.</summary>
    public static (bool Eligible,string Reason) BakedEligible(BakedSubject s)
    {
        if(!s.RaceHasFaceGenHead)return (false,"the race has no FaceGen head");
        if(!UsePreprocessedHeads)return (false,"preprocessed heads are turned off");
        if(s.ObjectId==7&&s.DefinedIn.Equals("Fallout4.esm",StringComparison.OrdinalIgnoreCase))return (false,"the player's head is always built at run time");
        if(PlayerSpouses.Contains(s.EditorId,StringComparer.OrdinalIgnoreCase))return (false,"a player spouse form is always built at run time");
        if(s.Keywords.Contains(PlayerChildKeyword,StringComparer.OrdinalIgnoreCase))return (false,"an actor with PlayerChildKeyword is always built at run time");
        if(!s.WinningFileIsMaster)return (false,$"its winning record is in {s.WinningFile}, which has no master flag");
        if(!(s.WinningFileIsFirst||OfficialMasters.Contains(s.WinningFile,StringComparer.OrdinalIgnoreCase)||s.WinningFileInCcc))return (false,$"its winning record is in {s.WinningFile}, which is not a file of the game (Fallout4.esm, a DLC master or a Fallout4.ccc plugin)");
        return (true,"its winning record is in "+s.WinningFile);
    }
    // Binary (TESNPC::Load): the game does not even load the TETI / TEND tint subrecords of an actor without the ACBS
    // flag "Is CharGen Face Preset" (bit 2) when preprocessed heads are on and its file is the first file or a DLC or
    // Fallout4.ccc name. A baked head is exactly its baked textures.

    // ---- Baked FaceGen: where and what (binary, 0x5B8F90 and 0x68E6F0) ----
    // Path: Meshes\Actors\Character\FaceGenData\FaceGeom\<first source file of the root NPC>\<%08X>.NIF, the id being
    // formID & 0xFFFFFF, or & 0xFFF when that file is light. The engine library cites the same masking
    // (PluginManager.vb, ToFaceGenLocalFormID). Verified: Fallout4 - Meshes.ba2 holds FaceGeom\Fallout4.esm\00002F1E.NIF.
    public static string FaceGeomPath(string plugin,uint localId)=>$@"meshes\actors\character\facegendata\facegeom\{plugin}\{localId:X8}.nif";
    public static uint FaceGenLocalId(uint objectId,bool light)=>light?objectId&0xFFF:objectId&0xFFFFFF;
    // The game takes the LAST child of the NIF's root and clones every skinned geometry child of it into the face node.
    // The actor's head part list does not choose geometry: the baked NIF replaces all head parts, hair included.
    // Textures (binary, inferred there): the baked route binds no per-actor texture path. The shapes use the paths
    // stored in the NIF. No tint layer is composited on a baked head. So the scene reads the texture paths from the
    // NIF; the path below is only where the Creation Kit writes the face textures and where the run-time route names
    // its output (Data\Textures\Actors\Character\FaceCustomization\<first file>\<id>_d.dds, _msn.dds, _s.dds), used
    // here to count what exists and as the ground truth for comparing a run-time composite.
    public static string FaceTexturePath(string plugin,uint localId,string suffix)=>$@"textures\actors\character\facecustomization\{plugin}\{localId:X8}{suffix}.dds";

    // ---- Run-time head (binary, 0x6938A0 and 0x68BFC0) ----
    // The composited diffuse, normal and specular replace texture set slots 0, 1 and 7 of every head shape whose
    // BSLightingShaderProperty type is 4 (face tint). Every head shape of type 5 (skin tint) gets the body tint below.
    public const int ShaderTypeFaceTint=4,ShaderTypeSkinTint=5,ShaderTypeHairTint=6;

    // ---- Head parts ----
    // The composition for a run-time head (the NPC's parts replace the race's defaults per part type, the first of a
    // type wins, type 5 scars accumulate) is CanonInterpretacion.ResolverPartesDeCabeza, measured there against Creation
    // Kit FaceGeom output. Verified here on Fallout4.esm: a baked NIF holds the composed parts plus their extra parts
    // (HNAM), for example Piper's nine PNAM parts plus FemaleNeckGore and MouthShadowFemale.
    // HDPT PNAM types: 0 misc, 1 face, 2 eyes, 3 hair, 4 facial hair, 5 scar, 6 eyebrows, 7 meatcaps, 8 teeth, 9 head rear.
    public const int HeadPartFace=1,HeadPartEyes=2,HeadPartHair=3,HeadPartFacialHair=4,HeadPartMeatcap=7;
    /// <summary>Meat caps (the neck gore) only show on a dismembered actor. Assumed from their purpose.</summary>
    public static bool DrawnOnIntactActor(int headPartType)=>headPartType!=HeadPartMeatcap;

    // ---- Hair colour (binary, run-time head build 0x68BFC0) ----
    // For every head part, whatever its type: the colour form is the head part's own (HDPT CNAM) when it has one, else
    // the NPC's hair colour (HCLF), else the race's default for the sex. A colour form with the remapping flag (flags
    // bit 1) sets the material's palette row to its remapping index; the shader looks the row up in the material's
    // palette texture. The facial hair colour (BCLF) is not read by the head build. A baked head keeps what its NIF
    // holds (inferred there; verified here that the Creation Kit writes the row into every shader of the baked NIF).
    // Assumed: a colour form without the remapping flag changes nothing.

    // ---- Body skin tint: source (binary, 0x5B58E0) ----
    // For an actor that is not the player and is eligible for baked heads: red, green, blue and alpha are the QNAM
    // values. Otherwise the tint is taken from the tint layers: the first layer whose template slot is 12 (skin tone)
    // gives its colour, and its value / 100 as alpha; with no such layer the tint is (128, 128, 128, 255) / 255.
    // So a mod's NPC ignores QNAM and its skin tone tint layer colours the body.
    public const int SkinToneSlot=12;
    public static readonly float[] NeutralSkinTint=[128/255f,128/255f,128/255f,1f];
    /// <summary>Whether the body tint comes from QNAM (true) or from the skin tone tint layer.</summary>
    public static bool BodyTintFromQnam(bool isPlayer,bool bakedEligible)=>!isPlayer&&UsePreprocessedHeads&&bakedEligible;
    // Assumed: "the first layer of slot 12" is looked for in the layer list the engine library's builder produces,
    // which is the NPC's own layers followed by the race's defaults for options the NPC leaves out.
    // ---- Body skin tint: use (binary, visitor 0x1C7C10 and SetupMaterial 0x289D410) ----
    // The tint goes to the material of every geometry whose shader flags have Skin_Tint (bit 21), on the body and on
    // worn armor addons alike. When the addon has a skin texture set (ARMA NAM0 / NAM1), the material's textures are
    // replaced from it. The face material (type 4) gets no tint: it shows the composited or baked textures as they
    // are. The shader constant is the colour raised to 2.2 with the alpha as it is.
    // Cited (Shader_Class.vb 1270..1278, from shader bytecode): the tint is soft-light blended over the diffuse in
    // display space, then mixed in by the alpha. That is the skin tint the engine library's renderer implements and
    // what the preview draws.
    // Not done: the material file a skin texture set names is read for its textures only.

    // ---- Body weight (binary, 0x5B1900 and 0x5C24F0) ----
    // Bone scaling, not morphs: see Fo4NpcBody for the data and the formula. MWGT is thin, muscular, fat. All three
    // unset (FLT_MAX): the game rolls a point per placed actor; one unset: 1 minus the other two.
    // Not traced in the executable, so not applied: which bones the five MRSV region values drive, and how the bone
    // scales of an armor addon (ARMA BSMP) combine with the race's.

    // ---- Face morphs and face regions (binary, 0x5C1FA0, 0x6827A0, 0x2A3300, 0x5C09B0) ----
    // Morphs: a MSDK key that is a race morph preset applies that preset's morph at the MSDV value; any other key is
    // a race slider, whose second name is used for a value of zero or more and whose first for a negative one, at the
    // size of the value. A weight outside -1..1 is not applied at all. The morphs come from each head part's chargen
    // morph TRI (its third TRI slot).
    // Regions: the race's table (<race>FacialBoneRegions<Male|Female>.txt) gives each region's bones with a minimum
    // and maximum position, rotation in degrees and scale. Each of the region's seven FMRS floats takes the maximum
    // when positive and the minimum otherwise, times its size and the morph intensity FMIN; the one scale float serves
    // all three axes; a bone in several regions gets the sum. The result is applied to the bone's original local
    // transform: the position is turned by the bone's rotation and added, and the rotation (Euler angles, the game's
    // FromEulerAnglesZXY) with the scale goes onto the bone's rotation. The table names a bone without the "skin_" its
    // node carries.
    // Measured here against baked heads (Fo4NpcFace): the bones must be posed through the hierarchy of
    // skeleton_faceBones.nif, where master bones carry others, and the angles turn the other way from
    // System.Numerics' rotations. With both, built heads sit 0.002 to 0.007 units from the baked ones on average.
    // With Use Traits, FMIN and the five MRSV values are not copied from the template; MWGT is.
}
