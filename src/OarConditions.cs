using System.Globalization;
using System.Text.Json;

namespace FO4Preview;

// Open Animation Replacer conditions as a typed tree, read the way the plugin's InitializeImpl functions read them
// (OpenAnimationReplacer\src\Conditions.cpp). The registry below lists every name RegisterAllConditions registers
// (Conditions.cpp:3761-3876) with the parameters it reads and where the previewer gets its value.

public enum OarTri{False,True,Unknown}
public enum OarSource
{
    /// <summary>Answered from the scene, the mounted files or the playback clock.</summary>
    Scene,
    /// <summary>Answered from a value the user sets in the state editor.</summary>
    User,
    /// <summary>The plugin's own implementation always returns false (a stub).</summary>
    Constant,
    /// <summary>A group: its result follows from its children.</summary>
    Logic,
    /// <summary>Needs other actors or the detection system; the previewer has no value for it.</summary>
    None,
    /// <summary>Registered by another plugin through the conditions API; evaluated from a value the user sets.</summary>
    Plugin
}
[Flags]public enum OarParams{None=0,Form=1,Keyword=2,EditorId=4,Compare=8,Children=16,Custom=32}
public sealed record OarSpec(string Name,OarParams Params,OarSource Source,int DefaultComparison,string Reads,string Cite);

/// <summary>FormComponent (Conditions.cpp:13-27): "Form":{"pluginName","formID"}. A string formID is read as hex.</summary>
public sealed class OarForm
{
    public bool Present;public string Plugin="";public uint LocalId;
    public static string Key(string plugin,uint id)=>plugin.ToLowerInvariant()+"|"+(id&0xFFFFFF).ToString("X6",CultureInfo.InvariantCulture);
    // Utils::LookupForm (Utils.cpp:46-74): with no plugin name the number is a whole form ID, load order index included.
    public string? Key()=>!Present?null:Plugin.Length>0?Key(Plugin,LocalId):LocalId>>24==0?Key("Fallout4.esm",LocalId):null;
    public override string ToString()=>!Present?"(none)":$"{Plugin}:0x{LocalId:X}";
}
/// <summary>NumericComponent (Conditions.cpp:85-120).</summary>
public sealed class OarNumeric
{
    public string Type="Static";public float Value;public OarForm Form=new();public string ActorValue="";
    public override string ToString()=>Type switch{"GlobalVariable"=>"global "+Form,"ActorValue"=>"actor value "+ActorValue,_=>Value.ToString("0.###",CultureInfo.InvariantCulture)};
}

public sealed class OarCondition
{
    public string Name="";
    public bool Negated,Disabled;
    public OarSpec? Spec;
    /// <summary>Set when the game leaves this condition out of its set: Initialize threw (Conditions.cpp:3893-3898) or the
    /// entry has no "condition" key (Conditions.cpp:3880-3883). The rest of the set still applies.</summary>
    public string? Dropped;
    /// <summary>The name is not one the plugin registers and not one of a plugin the previewer knows. The game drops it
    /// (Conditions.cpp:3888-3891) unless some plugin registers that name.</summary>
    public bool Unregistered;
    public OarForm Form=new();
    public string EditorId="";public bool HasEditorId;
    public int Comparison;public OarNumeric Numeric=new();
    public List<OarCondition> Children=[];
    public string Text="",Text2="",VarType="Float";
    public int Int;public float Float;
    public bool Flag,Flag2,Flag3,Flag4,Flag5;
    public List<(string Name,OarNumeric Value)> Variables=[];
    public string Raw="";
    public static string Op(int comparison)=>comparison switch{0=>"==",1=>"!=",2=>">",3=>">=",4=>"<",5=>"<=",_=>"?"};
    /// <summary>The parameters as text, for the tree and the reports.</summary>
    public string Parameters()
    {
        if(Spec==null)return Raw;
        var parts=new List<string>();
        if(Spec.Params.HasFlag(OarParams.Keyword)||Spec.Params.HasFlag(OarParams.EditorId))parts.Add(HasEditorId?EditorId:Spec.Params.HasFlag(OarParams.Keyword)?Form.ToString():"(no editorID)");
        else if(Spec.Params.HasFlag(OarParams.Form))parts.Add(Form.ToString());
        switch(Name){
            case "Random":parts.Add($"{Float*100:0.#}%");break;
            case "IsWeaponType":parts.Add(Int>=0&&Int<OarRegistry.WeaponTypes.Length?OarRegistry.WeaponTypes[Int].EditorId:"(none)");break;
            case "IsADS":if(Int>0)parts.Add($"grace {Int} ms");break;
            case "CompareActorValue":parts.Add(Text);break;
            case "IsDryFiring":parts.Add($"{Int} ms"+(Flag?" retriggerable":""));break;
            case "IsButtonHeld":parts.Add("'"+Text+"'");break;
            case "IsMovementDirection":parts.Add(Int is >=0 and <=3?((OarDirection)Int).ToString():"direction "+Int);break;
            case "HasGraphVariable":parts.Add(VarType=="Bool"?$"{Text} == {(Flag?"true":"false")}":VarType=="Int"?$"{Text} {Op(Comparison)} {Int}":$"{Text} {Op(Comparison)} {Float.ToString("0.###",CultureInfo.InvariantCulture)}");break;
            case "IsReplacerEnabled":parts.Add($"mod '{Text}' submod '{Text2}'");break;
            case "IsQuestStageDone":parts.Add("stage "+Int);break;
            case "DetectionAngle":if(Flag)parts.Add("swapped");if(Flag2)parts.Add("right only");if(Flag3)parts.Add("left only");break;
            case "Dialogue":parts.Add(string.Join(" ",new[]{Flag?"active":"",Flag2?"started":"",Flag3?"choosing":"",Flag4?"chose":"",Flag5?"ended":""}.Where(s=>s.Length>0)));break;
            case "MathStatement":parts.Add(Text+(Variables.Count>0?" where "+string.Join(", ",Variables.Select(v=>v.Name+" = "+v.Value)):""));break;
        }
        if(Spec.Params.HasFlag(OarParams.Compare)&&Name!="HasGraphVariable")parts.Add($"{Op(Comparison)} {Numeric}");
        return string.Join(" ",parts.Where(p=>p.Length>0));
    }
    public string Label=>(Disabled?"[disabled] ":"")+(Negated?"NOT ":"")+Name;
    public override string ToString()=>(Label+" "+Parameters()).TrimEnd();
    public IEnumerable<OarCondition> Flatten(){yield return this;foreach(var child in Children)foreach(var c in child.Flatten())yield return c;}
}

public static class OarRegistry
{
    // kVanillaWeaponTypes (Conditions.cpp:476-523), in the plugin's order: IsWeaponType stores an index into it.
    public static readonly (uint FormId,string EditorId)[] WeaponTypes=[(0x0016968B,"WeaponTypeAlienBlaster"),(0x00226455,"WeaponTypeAssaultRifle"),(0x0004A0A2,"WeaponTypeAutomatic"),(0x00092A86,"WeaponTypeBallistic"),(0x0021968A,"WeaponTypeBottlecapMine"),(0x00225766,"WeaponTypeBroadsider"),(0x0021968B,"WeaponTypeCryoGrenade"),(0x0022575F,"WeaponTypeCryolater"),(0x00219686,"WeaponTypeCryoMine"),(0x0004C922,"WeaponTypeExplosive"),(0x0022575C,"WeaponTypeFatman"),(0x00225760,"WeaponTypeFlamer"),(0x00225761,"WeaponTypeFlareGun"),(0x00225762,"WeaponTypeGammaGun"),(0x0022575E,"WeaponTypeGatlingLaser"),(0x00226456,"WeaponTypeGaussRifle"),(0x0010C415,"WeaponTypeGrenade"),(0x00226453,"WeaponTypeHandToHand"),(0x0004A0A3,"WeaponTypeHeavyGun"),(0x00225763,"WeaponTypeJunkJet"),(0x00092A84,"WeaponTypeLaser"),(0x00226452,"WeaponTypeLaserMusket"),(0x0004A0A4,"WeaponTypeMelee1H"),(0x0004A0A5,"WeaponTypeMelee2H"),(0x0010C414,"WeaponTypeMine"),(0x0022575D,"WeaponTypeMinigun"),(0x0022575B,"WeaponTypeMissileLauncher"),(0x0021A29F,"WeaponTypeMolotov"),(0x0021968C,"WeaponTypeNukaGrenade"),(0x00219688,"WeaponTypeNukaMine"),(0x0004A0A0,"WeaponTypePistol"),(0x00092A85,"WeaponTypePlasma"),(0x0021968D,"WeaponTypePlasmaGrenade"),(0x00219689,"WeaponTypePlasmaMine"),(0x00249FD5,"WeaponTypePossiblyVerySmallClipSize"),(0x0021968E,"WeaponTypePulseGrenade"),(0x00219687,"WeaponTypePulseMine"),(0x00225764,"WeaponTypeRailwayRifle"),(0x0004A0A1,"WeaponTypeRifle"),(0x00225767,"WeaponTypeRipper"),(0x00225768,"WeaponTypeShishkebab"),(0x00226454,"WeaponTypeShotgun"),(0x001E325D,"WeaponTypeSniper"),(0x00225765,"WeaponTypeSyringer"),(0x0004A0A6,"WeaponTypeThrown"),(0x0005240E,"WeaponTypeUnarmed")];
    const OarParams F=OarParams.Form,K=OarParams.Keyword,E=OarParams.EditorId,C=OarParams.Compare,G=OarParams.Children,X=OarParams.Custom,N=OarParams.None;
    const OarSource S=OarSource.Scene,U=OarSource.User,Z=OarSource.Constant,L=OarSource.Logic,O=OarSource.None;
    // Line 0 marks the six stubs whose whole body sits in the header (Conditions.h:924-1000).
    static OarSpec Spec(string name,OarParams p,OarSource s,string reads,int line,int comparison=0)=>new(name,p,s,comparison,reads,line==0?"Conditions.h:924-1000":"Conditions.cpp:"+line);
    /// <summary>Every built-in condition, in registration order.</summary>
    public static readonly OarSpec[] BuiltIn=[
        Spec("IsForm",F,S,"the actor's reference: the player from the Player or NPC choice, an NPC from the NPC reference form",142),
        Spec("IsActorBase",F,S,"the actor's NPC record: the player's own, the NPC record chosen in the scene, or the NPC base form",156),
        Spec("IsRace",F,S,"the race chosen for the character",171),
        Spec("IsFemale",N,S,"the graph variable bIsFemale, taken from the character's sex",187),
        Spec("IsWeaponDrawn",N,U,"Weapon drawn",211),
        Spec("IsInCombat",N,U,"In combat",219),
        Spec("IsSprinting",N,U,"Sprinting",227),
        Spec("IsFirstPerson",N,S,"the base clip's path: any 1stPerson folder marks first person",237),
        Spec("IsThirdPerson",N,S,"the base clip's path",242),
        Spec("IsInAir",N,U,"On ground, in air or swimming",247),
        Spec("HasKeyword",K,S,"keywords of the race and the NPC record, plus Actor keywords",277),
        Spec("IsInFaction",F,U,"factions of the NPC record, plus Factions",326),
        Spec("Random",X,U,"Random seed and Play number",344),
        Spec("Level",C,U,"Level",369),
        Spec("OR",G,L,"its children: any one passes; an empty group passes",412),
        Spec("AND",G,L,"its children: all pass",439),
        Spec("IsEquippedType",F,S,"keywords of the equipped weapon, installed object mods included",546),
        Spec("IsWeaponType",X,S,"keywords of the equipped weapon against the vanilla WeaponType list",608),
        Spec("IsInPowerArmor",N,S,"the character's race (power armor rig)",671),
        Spec("IsSneaking",N,U,"Sneaking",680),
        Spec("CurrentWeather",F,Z,"nothing: the plugin's implementation returns false",690),
        Spec("IsADS",X,U,"Gun state",740),
        Spec("CompareActorValue",C|X,U,"Actor values",830),
        Spec("CurrentMagazineAmmo",C,U,"Rounds in the magazine",888),
        Spec("IsEquippedHasKeyword",K,S,"keywords of the equipped weapon, installed object mods included",977),
        Spec("IsEquipped",F,S,"the equipped weapon record",1022),
        Spec("XOR",G,L,"its children: exactly one passes",1050),
        Spec("IsChild",N,U,"Child",1083),
        Spec("IsPlayerTeammate",N,U,"Player teammate",1089),
        Spec("IsTalking",N,U,"Talking",1098),
        Spec("IsAttacking",N,U,"Melee attack running, Gun state",1104),
        Spec("IsReloading",N,U,"Gun state",1115),
        Spec("IsFiring",N,U,"Gun state",1125),
        Spec("IsDryFiring",X,U,"Dry firing",1137),
        Spec("IsButtonHeld",X,U,"Buttons held",1288),
        Spec("IsBlocking",N,U,"Blocking",1339),
        Spec("IsRunning",N,U,"Running",1348),
        Spec("IsInInterior",N,U,"In an interior",1358),
        Spec("IsWorldSpace",F,U,"Worldspace, In an interior",1366),
        Spec("IsParentCell",F,U,"Cell",1381),
        Spec("IsInLocation",F,U,"Location (player only)",1392),
        Spec("HasPerk",F,U,"perks of the NPC record, plus Perks",1406),
        Spec("HasSpell",F,U,"Added spells",1443),
        Spec("Scale",C,U,"Scale",1476),
        Spec("CurrentGameTime",C,U,"Hour of day",1512),
        Spec("FactionRank",F|C,U,"faction membership; the plugin compares rank 0 for any member",1551,3),
        Spec("CrimeGold",F|C,U,"Crime gold",1600,3),
        Spec("LifeState",C,U,"Life state",1643),
        Spec("SitSleepState",C,U,"Sit or sleep state",1681),
        Spec("HasTarget",N,U,"Has a combat target",1703),
        Spec("CurrentTargetDistance",C,U,"Target distance",1728,4),
        Spec("IsMovementDirection",X,U,"Movement direction",1770),
        Spec("IsCombatState",C,U,"In combat (1 or 0)",1817),
        Spec("HasGraphVariable",X,U,"Graph variables",1862),
        Spec("IsReplacerEnabled",X,S,"the replacer mods and submods found in the mounted files",1918),
        Spec("MovementSpeed",C,U,"Movement speed",1961,2),
        Spec("IsSwimming",N,U,"On ground, in air or swimming",1985),
        Spec("IsOverEncumbered",N,U,"Inventory weight against the CarryWeight actor value",1995),
        Spec("LocationHasKeyword",E,U,"Location keywords (player only)",2022),
        Spec("LocationCleared",N,U,"Location cleared (player only)",2044),
        Spec("LightLevel",N,Z,"nothing: the plugin's implementation returns false",0),
        Spec("SurfaceMaterial",N,Z,"nothing: the plugin's implementation returns false",0),
        Spec("MovementSurfaceAngle",N,Z,"nothing: the plugin's implementation returns false",0),
        Spec("IsOnStairs",N,Z,"nothing: the plugin's implementation returns false",0),
        Spec("WindSpeed",N,Z,"nothing: the plugin's implementation returns false",0),
        Spec("WindAngleDifference",N,Z,"nothing: the plugin's implementation returns false",0),
        Spec("IsTrespassing",N,U,"Trespassing",2058),
        Spec("IsCurrentPackage",F,U,"Current package",2066),
        Spec("IsInScene",N,U,"In a scene",2079),
        Spec("CurrentFurniture",F,U,"Using furniture; false whenever a form is given",2086),
        Spec("TARGET",G,L,"its children, against the combat target: false without a target, unknown with one",2110),
        Spec("PLAYER",G,L,"its children, against the player: evaluated when the actor is the player, unknown for an NPC",2143),
        Spec("IsUnique",N,S,"the Unique flag of the NPC record",2175),
        Spec("IsSummoned",N,U,"Summoned",2189),
        Spec("IsGhost",N,S,"the Ghost flag of the NPC record",2200),
        Spec("IsGreetingPlayer",N,U,"An NPC is greeting the player",2212),
        Spec("IsGuard",N,U,"Guard",2220),
        Spec("Height",C,U,"Height",2247),
        Spec("Weight",C,U,"Equipped weight",2283),
        Spec("InventoryCount",F|C,U,"Inventory counts",2322,3),
        Spec("EquippedObjectWeight",C,U,"Equipped weight",2369,2),
        Spec("InventoryWeight",C,U,"Inventory weight",2406,2),
        Spec("SubmergeLevel",C,U,"Submerge level",2445,2),
        Spec("HasMagicEffect",F,U,"Active magic effects",2472),
        Spec("IsWorn",F,S,"the worn armor records and the equipped weapon",2504),
        Spec("IsWornHasKeyword",E,S,"keywords of the worn armor and weapon records (base records only)",2529),
        Spec("IsDoingFavor",N,U,"Doing a favor",2564),
        Spec("IdleTime",C,U,"Idle time",2591,2),
        Spec("CurrentTargetAngle",C,U,"Target angle",2629,4),
        Spec("FallDistance",C,U,"Fall distance",2678,2),
        Spec("IsQuestStageDone",F|X,U,"Quest stages",2712),
        Spec("AnimTimeRemaining",C,S,"the base clip's length minus the playback time",2746,3),
        Spec("AnimTimeElapsed",C,S,"the playback time",2785,3),
        Spec("AnimProgress",C,S,"the playback time over the base clip's length",2821,4),
        Spec("IsPlayingIdleAnimation",F,U,"Current idle form",2861),
        Spec("IsPlayingAnyIdleAnimation",N,U,"An idle form is playing",2918),
        Spec("IsSeamlessInspectPlaying",N,U,"Seamless inspect playing",3004),
        Spec("DetectedBy",G,O,"the detection system and the actors around; no value in a previewer",3123),
        Spec("Detects",G,O,"the detection system and the actors around; no value in a previewer",3152),
        Spec("DetectionDistance",C,O,"the other actor of a DetectedBy or Detects group; false outside one",3181,4),
        Spec("DetectionRelationship",C,O,"the other actor of a DetectedBy or Detects group; false outside one",3224),
        Spec("DetectionAngle",C|X,O,"the other actor of a DetectedBy or Detects group; false outside one",3268,4),
        Spec("Dialogue",X,U,"Dialogue menu open and the other dialogue values",3354),
        Spec("MathStatement",X,U,"its own expression over numeric values",3659)];
    // Conditions F4Parkour registers through the conditions API (F4Parkour\src\OARConditions.h:64-73): true for the player
    // while the move they name runs.
    public static readonly OarSpec[] Plugin=new[]{"Parkour_IsAnyMove","Parkour_IsVault","Parkour_IsMantle","Parkour_IsVaultLow","Parkour_IsVaultMid","Parkour_IsVaultHigh","Parkour_IsMantleLow","Parkour_IsMantleMid","Parkour_IsMantleHigh"}
        .Select(n=>new OarSpec(n,N,OarSource.Plugin,0,"F4Parkour move (player only)",@"F4Parkour\src\OARConditions.h:46-73")).ToArray();
    // Names are matched exactly, case included (std::unordered_map of std::string, BaseConditions.h:160-168).
    public static readonly Dictionary<string,OarSpec> ByName=BuiltIn.Concat(Plugin).ToDictionary(s=>s.Name,StringComparer.Ordinal);
    public static bool ParkourCondition(string name,OarParkourMove move)=>move!=OarParkourMove.None&&name switch{
        "Parkour_IsAnyMove"=>true,"Parkour_IsVault"=>move<=OarParkourMove.VaultHigh,"Parkour_IsMantle"=>move>=OarParkourMove.MantleLow,
        _=>name.Equals("Parkour_Is"+move,StringComparison.Ordinal)};
    // Keywords F4Parkour creates at run time and puts on the player during a move (AnimHijack.cpp:143-151,262-264).
    public static bool? ParkourKeyword(string editorId,OarParkourMove move)
    {
        if(!editorId.StartsWith("AnimsParkour",StringComparison.OrdinalIgnoreCase)||!editorId.EndsWith("Keyword",StringComparison.OrdinalIgnoreCase))return null;
        string middle=editorId[12..^7];
        if(middle.Length==0)return move!=OarParkourMove.None;
        if(middle.Equals("Vault",StringComparison.OrdinalIgnoreCase))return move is >=OarParkourMove.VaultLow and <=OarParkourMove.VaultHigh;
        if(middle.Equals("Mantle",StringComparison.OrdinalIgnoreCase))return move>=OarParkourMove.MantleLow;
        return Enum.TryParse<OarParkourMove>(middle,true,out var named)&&named!=OarParkourMove.None?move==named:null;
    }

    /// <summary>CreateConditionFromJson (Conditions.cpp:3878-3901). A "condition" value that is not a string throws; the
    /// caller decides what that costs (the whole submod at the top level, the parent group inside one).</summary>
    public static OarCondition Parse(JsonElement json)
    {
        var c=new OarCondition{Raw=OarJson.Compact(json)};
        if(!json.Has("condition")){c.Name="(no condition key)";c.Dropped="the entry has no \"condition\" key";return c;}
        c.Name=OarJson.Str(json.GetProperty("condition"),"condition");
        if(!ByName.TryGetValue(c.Name,out var spec)){
            c.Unregistered=true;
            // Shown for inspection only: the game never initializes a condition it has no factory for.
            if(json.Get("negated") is {ValueKind:JsonValueKind.True})c.Negated=true;
            if(json.Get("disabled") is {ValueKind:JsonValueKind.True})c.Disabled=true;
            if(json.Get("conditions") is {ValueKind:JsonValueKind.Array} kids)foreach(var kid in kids.EnumerateArray()){try{c.Children.Add(Parse(kid));}catch(OarTypeError){}}
            return c;
        }
        c.Spec=spec;c.Comparison=spec.DefaultComparison;
        if(c.Name=="Random")c.Float=.5f;if(c.Name=="IsDryFiring")c.Int=1000;if(c.Name=="IsWeaponType")c.Int=-1;
        try{
            // ConditionBase::Initialize (BaseConditions.h:87-92).
            if(json.Get("negated") is {} negated)c.Negated=OarJson.Bool(negated,"negated");
            if(json.Get("disabled") is {} disabled)c.Disabled=OarJson.Bool(disabled,"disabled");
            Initialize(c,json);
        }catch(OarTypeError ex){c.Dropped="Initialize threw: "+ex.Message;}
        return c;
    }
    static void ReadForm(OarForm form,JsonElement owner)
    {
        if(owner.Get("Form") is not {} json)return;
        form.Present=true;
        if(json.Get("pluginName") is {} plugin)form.Plugin=OarJson.Str(plugin,"Form.pluginName");
        if(json.Get("formID") is {} id)form.LocalId=id.ValueKind==JsonValueKind.String?OarPaths.Stoul(id.GetString()??"",16):OarJson.UInt(id,"Form.formID");
    }
    static void ReadNumeric(OarNumeric numeric,JsonElement owner)
    {
        if(owner.Get("numericValue") is not {} json)return;
        if(json.Get("type") is {} type){
            string name=OarJson.Str(type,"numericValue.type");
            if(name=="GlobalVariable"){numeric.Type=name;ReadForm(numeric.Form,json);}
            else if(name=="ActorValue"){numeric.Type=name;if(json.Get("actorValue") is {} av)numeric.ActorValue=OarJson.Str(av,"numericValue.actorValue");}
        }
        if(json.Get("value") is {} value)numeric.Value=OarJson.Float(value,"numericValue.value");
    }
    static void ReadCompare(OarCondition c,JsonElement json)
    {
        if(json.Get("comparison") is {} comparison)c.Comparison=OarJson.Int(comparison,"comparison");
        ReadNumeric(c.Numeric,json);
    }
    static void Initialize(OarCondition c,JsonElement json)
    {
        var p=c.Spec!.Params;
        if(p.HasFlag(OarParams.Keyword)){
            // HasKeyword, IsEquippedHasKeyword: an editorID wins over a Form (Conditions.cpp:302-315,998-1011).
            if(json.Get("editorID") is {} id){c.EditorId=OarJson.Str(id,"editorID");c.HasEditorId=true;}else ReadForm(c.Form,json);
        }
        if(p.HasFlag(OarParams.EditorId)&&json.Get("editorID") is {} editor){c.EditorId=OarJson.Str(editor,"editorID");c.HasEditorId=true;}
        if(p.HasFlag(OarParams.Form))ReadForm(c.Form,json);
        switch(c.Name){
            case "Random":if(json.Get("threshold") is {} threshold)c.Float=OarJson.Float(threshold,"threshold");break;
            case "IsWeaponType":
                if(json.Get("weaponType") is {ValueKind:JsonValueKind.String} weaponType)c.Int=Array.FindIndex(WeaponTypes,w=>w.EditorId==weaponType.GetString());
                if(c.Int<0&&json.Get("formID") is {} formId){
                    // The plugin swallows a bad formID here (Conditions.cpp:636-646).
                    try{uint wanted=formId.ValueKind==JsonValueKind.String?OarPaths.Stoul(formId.GetString()??"",0):OarJson.UInt(formId,"formID");c.Int=Array.FindIndex(WeaponTypes,w=>w.FormId==wanted);}catch(OarTypeError){}
                }
                break;
            case "IsADS":if(json.Get("graceMs") is {} grace)c.Int=OarJson.Int(grace,"graceMs");break;
            case "CompareActorValue":if(json.Get("actorValue") is {} av)c.Text=OarJson.Str(av,"actorValue");break;
            case "IsDryFiring":
                if(json.Get("durationMs") is {} duration)c.Int=OarJson.Int(duration,"durationMs");
                if(json.Get("retriggerable") is {} again)c.Flag=OarJson.Bool(again,"retriggerable");
                break;
            case "IsButtonHeld":if(json.Get("userEvent") is {} userEvent)c.Text=OarJson.Str(userEvent,"userEvent");break;
            case "IsMovementDirection":if(json.Get("direction") is {} direction)c.Int=OarJson.Int(direction,"direction");break;
            case "HasGraphVariable":
                if(json.Get("variableName") is {} variable)c.Text=OarJson.Str(variable,"variableName");
                if(json.Get("comparison") is {} comparison)c.Comparison=OarJson.Int(comparison,"comparison");
                if(json.Get("type") is {} type){string t=OarJson.Str(type,"type");c.VarType=t is "Bool" or "Int"?t:"Float";}
                if(json.Get("value") is {} value){if(c.VarType=="Bool")c.Flag=OarJson.Bool(value,"value");else if(c.VarType=="Int")c.Int=OarJson.Int(value,"value");else c.Float=OarJson.Float(value,"value");}
                break;
            case "IsReplacerEnabled":
                if(json.Get("modName") is {} mod)c.Text=OarJson.Str(mod,"modName");
                if(json.Get("subModName") is {} sub)c.Text2=OarJson.Str(sub,"subModName");
                break;
            case "IsQuestStageDone":if(json.Get("stage") is {} stage)c.Int=OarJson.Int(stage,"stage");break;
            case "DetectionAngle":
                if(json.Get("swapActors") is {} swap)c.Flag=OarJson.Bool(swap,"swapActors");
                if(json.Get("limitRight") is {} right)c.Flag2=OarJson.Bool(right,"limitRight");
                if(json.Get("limitLeft") is {} left)c.Flag3=OarJson.Bool(left,"limitLeft");
                break;
            case "Dialogue":
                if(json.Get("dialogueActive") is {} a)c.Flag=OarJson.Bool(a,"dialogueActive");
                if(json.Get("dialogueStarted") is {} b)c.Flag2=OarJson.Bool(b,"dialogueStarted");
                if(json.Get("playerChoosing") is {} d)c.Flag3=OarJson.Bool(d,"playerChoosing");
                if(json.Get("playerChose") is {} e)c.Flag4=OarJson.Bool(e,"playerChose");
                if(json.Get("dialogueEnded") is {} f)c.Flag5=OarJson.Bool(f,"dialogueEnded");
                break;
            case "MathStatement":
                if(json.Get("expression") is {} expression)c.Text=OarJson.Str(expression,"expression");
                if(json.Get("variables") is {ValueKind:JsonValueKind.Array} variables)foreach(var v in variables.EnumerateArray()){
                    var numeric=new OarNumeric();string name=v.Get("name") is {} n?OarJson.Str(n,"variables[].name"):"";
                    ReadNumeric(numeric,v);c.Variables.Add((name,numeric));
                }
                break;
        }
        if(p.HasFlag(OarParams.Compare)&&c.Name!="HasGraphVariable")ReadCompare(c,json);
        // A group reads its children the same way; one that throws takes the whole group with it.
        if(p.HasFlag(OarParams.Children)&&json.Get("conditions") is {ValueKind:JsonValueKind.Array} children)foreach(var child in children.EnumerateArray())c.Children.Add(Parse(child));
    }
    /// <summary>The "conditions" array of a submod config (Parsing.cpp:847-854). Throws when a top level entry's
    /// "condition" is not a string, which costs the game the whole submod.</summary>
    public static List<OarCondition> ParseSet(JsonElement array){var list=new List<OarCondition>();foreach(var item in array.EnumerateArray())list.Add(Parse(item));return list;}
    public static string Coverage()
    {
        string Count(OarSource s)=>BuiltIn.Count(b=>b.Source==s).ToString(CultureInfo.InvariantCulture);
        return $"{BuiltIn.Length} built-in condition types: {Count(S)} answered from the scene, {Count(U)} from values set by hand, {Count(L)} groups, {Count(Z)} that the plugin itself always answers false, {Count(O)} that cannot be evaluated; plus {Plugin.Length} F4Parkour conditions set by hand";
    }
}

/// <summary>Everything one evaluation reads.</summary>
public sealed class OarContext(OarActorState state,OarSceneFacts facts,Records? records,OarLibrary? library)
{
    public readonly OarActorState State=state;public readonly OarSceneFacts Facts=facts;public readonly Records? Records=records;public readonly OarLibrary? Library=library;
    /// <summary>Lower case file names of the active plugins, or null when the load order is not known (every plugin then counts as loaded).</summary>
    public HashSet<string>? Plugins;
    public int DetectionDepth;
    public const string PlayerRef="fallout4.esm|000014",PlayerBase="fallout4.esm|000007";
    public bool PluginLoaded(string name)=>Plugins==null||Plugins.Contains(name);
    Dictionary<string,string>? keywordIds;
    public string? KeywordKey(string editorId)
    {
        if(Records==null)return null;
        if(keywordIds==null){keywordIds=new(StringComparer.OrdinalIgnoreCase);foreach(var k in Records.All.Values)if(k.Kind=="KYWD")keywordIds.TryAdd(k.EditorId,k.Key);}
        return keywordIds.GetValueOrDefault(editorId);
    }
    public string KeywordName(string key)=>Records?.All.GetValueOrDefault(key)?.EditorId??key;
    /// <summary>The NPC_ record the actor is built from: the one chosen in the scene, or the player's own for the player.</summary>
    public GameRecord? ActorRecord=>Facts.Npc??(Facts.IsPlayer?Records?.All.GetValueOrDefault(PlayerBase):null);
    HashSet<string>? actorKeywords;
    public HashSet<string> ActorKeywords
    {
        get{
            if(actorKeywords!=null)return actorKeywords;
            var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(Facts.Race!=null)set.UnionWith(Fo4Subgraphs.Keywords(Facts.Race));
            if(ActorRecord is {} npc)set.UnionWith(Fo4Subgraphs.Keywords(npc));
            foreach(string name in OarActorState.Items(State.ActorKeywords))if(KeywordKey(name) is {} key)set.Add(key);
            return actorKeywords=set;
        }
    }
    public HashSet<string> RecordForms(string tag)
    {
        var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(ActorRecord is {} npc)foreach(var field in npc.All(tag))if(field.Bytes.Length>=4)set.Add(npc.Reference(field.UInt()));
        return set;
    }
    Dictionary<string,string>? graph;
    /// <summary>A graph variable as text: one the user listed, else one the other state values imply. Null when neither.</summary>
    public string? GraphVariable(string name)
    {
        graph??=OarActorState.Pairs(State.GraphVariables);
        if(graph.TryGetValue(name,out var listed))return listed;
        string F(float v)=>v.ToString(CultureInfo.InvariantCulture);
        return name.ToLowerInvariant() switch{
            "bisfemale"=>Facts.Female?"true":"false","ilevel"=>State.Level.ToString(CultureInfo.InvariantCulture),"direction"=>F(State.DirectionValue),"ffalldistance"=>F(State.FallDistance),
            "loadedammocount"=>State.MagazineAmmo.ToString(CultureInfo.InvariantCulture),
            "f4parkour_type"=>Facts.IsPlayer?(State.ParkourMove==OarParkourMove.None?"-1":State.ParkourMove<=OarParkourMove.VaultHigh?"0":"1"):null,
            "f4parkour_height"=>Facts.IsPlayer?F(State.ParkourHeight):null,_=>null};
    }
    public static bool Truthy(string text)=>text.Equals("true",StringComparison.OrdinalIgnoreCase)||OarActorState.Number(text) is {} n&&n!=0;
    /// <summary>A repeatable number in [0,1) for one condition or variant roll of the current play.</summary>
    public float Roll(string what)
    {
        ulong h=1469598103934665603UL;
        foreach(char ch in $"{State.Seed}|{State.Play}|{what}"){h^=ch;h*=1099511628211UL;}
        h^=h>>33;h*=0xff51afd7ed558ccdUL;h^=h>>33;h*=0xc4ceb9fe1a85ec53UL;h^=h>>33;
        return (h>>40)/(float)(1<<24);
    }
}

public sealed class OarEval
{
    public OarCondition Condition=null!;
    public OarTri Result;
    public string Detail="";
    public List<OarEval> Children=[];
    /// <summary>The game's set does not hold this condition, so it took no part in the result.</summary>
    public bool Skipped;
    public string Mark=>Skipped?"skipped":Result switch{OarTri.True=>"pass",OarTri.False=>"fail",_=>"unknown"};
    public IEnumerable<OarEval> Flatten(){yield return this;foreach(var child in Children)foreach(var e in child.Flatten())yield return e;}
}

public static class OarEvaluator
{
    static bool Cmp(float a,int op,float b)=>op switch{0=>MathF.Abs(a-b)<.0001f,1=>MathF.Abs(a-b)>=.0001f,2=>a>b,3=>a>=b,4=>a<b,5=>a<=b,_=>false};
    static OarTri Not(OarTri t)=>t==OarTri.Unknown?t:t==OarTri.True?OarTri.False:OarTri.True;
    static OarTri Of(bool value)=>value?OarTri.True:OarTri.False;
    /// <summary>ConditionSet::EvaluateAll (BaseConditions.h:111-118): false when any is false, else unknown when any is unknown.</summary>
    public static OarTri All(IEnumerable<OarEval> items){var result=OarTri.True;foreach(var e in items){if(e.Skipped)continue;if(e.Result==OarTri.False)return OarTri.False;if(e.Result==OarTri.Unknown)result=OarTri.Unknown;}return result;}
    /// <summary>ConditionSet::EvaluateAny (BaseConditions.h:120-128): an empty set passes.</summary>
    public static OarTri Any(IEnumerable<OarEval> items){var list=items.Where(e=>!e.Skipped).ToList();if(list.Count==0||list.Any(e=>e.Result==OarTri.True))return OarTri.True;return list.Any(e=>e.Result==OarTri.Unknown)?OarTri.Unknown:OarTri.False;}
    // XORCondition (Conditions.cpp:1050-1058): exactly one child passes.
    static OarTri One(IEnumerable<OarEval> items){var list=items.Where(e=>!e.Skipped).ToList();int yes=list.Count(e=>e.Result==OarTri.True),maybe=list.Count(e=>e.Result==OarTri.Unknown);return yes>1?OarTri.False:maybe==0?Of(yes==1):OarTri.Unknown;}
    public static List<OarEval> EvaluateSet(List<OarCondition>? set,OarContext ctx,string path)=>set==null?[]:set.Select((c,i)=>Evaluate(c,ctx,path+"/"+i)).ToList();
    /// <summary>ConditionBase::Evaluate (BaseConditions.h:74-85): a disabled condition passes, a negated one is inverted.</summary>
    public static OarEval Evaluate(OarCondition c,OarContext ctx,string path)
    {
        var eval=new OarEval{Condition=c};
        if(c.Dropped!=null){eval.Skipped=true;eval.Result=OarTri.True;eval.Detail="left out of the set by the game: "+c.Dropped;return eval;}
        bool detection=c.Name is "DetectedBy" or "Detects";
        if(detection)ctx.DetectionDepth++;
        // Children are evaluated for the tree even when the group's own result does not need them.
        eval.Children=c.Children.Select((child,i)=>Evaluate(child,ctx,path+"/"+i)).ToList();
        if(detection)ctx.DetectionDepth--;
        if(c.Disabled){eval.Result=OarTri.True;eval.Detail="disabled, so it passes";return eval;}
        if(c.Unregistered){eval.Result=OarTri.Unknown;eval.Detail="not a condition this plugin registers; the game drops it unless another plugin registers the name, and the previewer cannot run that plugin's test";return eval;}
        var (result,detail)=Core(c,ctx,path,eval.Children);
        eval.Result=c.Negated?Not(result):result;eval.Detail=detail+(c.Negated&&result!=OarTri.Unknown?" (then negated)":"");
        return eval;
    }
    enum FormState{Missing,PluginNotLoaded,Resolved}
    static (FormState State,string Key,string Text) Resolve(OarForm form,OarContext ctx)
    {
        if(!form.Present||form.LocalId==0&&form.Plugin.Length==0)return (FormState.Missing,"","no Form is given, so the plugin has no form to compare and answers false");
        if(form.Plugin.Length>0&&!ctx.PluginLoaded(form.Plugin))return (FormState.PluginNotLoaded,"",$"{form.Plugin} is not in the load order, so the form does not resolve and the plugin answers false");
        if(form.Key() is not {} key)return (FormState.Missing,"",$"form ID 0x{form.LocalId:X} without a plugin name depends on the load order");
        return (FormState.Resolved,key,"");
    }
    static string Name(string key,OarContext ctx)=>ctx.Records?.All.GetValueOrDefault(key) is {} r?r.EditorId:key;
    static (OarTri,string) Bool(bool value,string what)=>(Of(value),what+(value?" is on":" is off"));
    static (float? Value,string Text) Number(OarNumeric n,OarContext ctx)
    {
        switch(n.Type){
            case "GlobalVariable":
                var (state,key,_)=Resolve(n.Form,ctx);
                // An unresolved global reads 0 (Conditions.cpp:90-96).
                if(state!=FormState.Resolved)return (0,"0 (global not resolved)");
                return ctx.State.FormTable(ctx.State.Globals).TryGetValue(key,out float value)?(value,$"{value} (global {Name(key,ctx)})"):(null,$"global {Name(key,ctx)} has no value under Global variables");
            // The ActorValue kind is not implemented in the plugin: it reads 0 (Conditions.cpp:97-98).
            case "ActorValue":return (0,$"0 (actor value {n.ActorValue}: this numeric kind always reads 0 in the plugin)");
            default:return (n.Value,n.Value.ToString("0.###",CultureInfo.InvariantCulture));
        }
    }
    static (OarTri,string) Compare(float left,string what,OarCondition c,OarContext ctx,float scale=1)
    {
        var (right,text)=Number(c.Numeric,ctx);
        if(right is not {} value)return (OarTri.Unknown,text);
        bool ok=Cmp(left,c.Comparison,value*scale);
        return (Of(ok),$"{what} is {left.ToString("0.###",CultureInfo.InvariantCulture)}; {OarCondition.Op(c.Comparison)} {text} is {(ok?"true":"false")}");
    }
    static (string? Key,OarTri? Fixed,string Text) Keyword(OarCondition c,OarContext ctx)
    {
        if(c.HasEditorId){
            if(c.EditorId.Length==0)return (null,OarTri.False,"the editorID is empty");
            if(ctx.KeywordKey(c.EditorId) is {} key)return (key,null,"");
            return (null,null,$"no keyword record named {c.EditorId} in the loaded plugins");
        }
        var (state,formKey,text)=Resolve(c.Form,ctx);
        return state==FormState.Resolved?(formKey,null,""):(null,OarTri.False,text);
    }
    static (OarTri,string) Core(OarCondition c,OarContext ctx,string path,List<OarEval> children)
    {
        var s=ctx.State;var f=ctx.Facts;
        (OarTri,string) WithForm(Func<string,(OarTri,string)> test){var (state,key,text)=Resolve(c.Form,ctx);return state==FormState.Resolved?test(key):(OarTri.False,text);}
        (OarTri,string) InSet(HashSet<string> set,string label)=>WithForm(key=>(Of(set.Contains(key)),$"{Name(key,ctx)} is {(set.Contains(key)?"":"not ")}among the {label}"));
        if(c.Spec!.Source==OarSource.Plugin){bool on=f.IsPlayer&&OarRegistry.ParkourCondition(c.Name,s.ParkourMove);return (Of(on),f.IsPlayer?$"F4Parkour move is {s.ParkourMove}":"F4Parkour conditions are true for the player only");}
        switch(c.Name){
            case "OR":return (Any(children),children.Count==0?"an empty OR passes":"any child passes");
            case "AND":return (All(children),"every child passes");
            case "XOR":return (One(children),"exactly one child passes");
            case "PLAYER":return f.IsPlayer?(All(children),"the actor is the player, so the children are tested on it"):(OarTri.Unknown,"the children are tested on the player, and the actor here is an NPC; the previewer holds one actor's state");
            case "TARGET":return s.HasTarget?(OarTri.Unknown,"the children are tested on the combat target, which the previewer has no state for"):(OarTri.False,"no combat target");
            case "DetectedBy":case "Detects":return (OarTri.Unknown,"needs the actors around and the game's detection system");
            case "DetectionDistance":case "DetectionRelationship":case "DetectionAngle":
                return ctx.DetectionDepth>0?(OarTri.Unknown,"needs the other actor of the detection group"):(OarTri.False,"outside a DetectedBy or Detects group this is false");
            case "CurrentWeather":case "LightLevel":case "SurfaceMaterial":case "MovementSurfaceAngle":case "IsOnStairs":case "WindSpeed":case "WindAngleDifference":
                return (OarTri.False,"not implemented in the plugin: it always answers false");
            case "IsForm":return WithForm(key=>{
                string? self=f.IsPlayer?OarContext.PlayerRef:OarActorState.FormKey(s.ReferenceForm);
                if(self!=null)return (Of(self.Equals(key,StringComparison.OrdinalIgnoreCase)),$"the actor's reference is {self}, the form is {key}");
                return key==OarContext.PlayerRef?(OarTri.False,"the actor is an NPC, not the player reference"):(OarTri.Unknown,"the NPC's reference form is not set");});
            case "IsActorBase":return WithForm(key=>{
                string? self=f.Npc?.Key??(f.IsPlayer?OarContext.PlayerBase:OarActorState.FormKey(s.ActorBaseForm));
                if(self!=null)return (Of(self.Equals(key,StringComparison.OrdinalIgnoreCase)),$"the actor's base record is {Name(self,ctx)}, the form is {Name(key,ctx)}");
                return key==OarContext.PlayerBase?(OarTri.False,"the actor is an NPC, not the player's record"):(OarTri.Unknown,"no NPC record is chosen and the NPC base form is not set");});
            case "IsRace":return WithForm(key=>f.Race==null?(OarTri.Unknown,"no race is chosen"):(Of(f.Race.Key.Equals(key,StringComparison.OrdinalIgnoreCase)),$"race is {f.Race.EditorId}, the form is {Name(key,ctx)}"));
            case "IsFemale":{bool female=OarContext.Truthy(ctx.GraphVariable("bIsFemale")??"false");return (Of(female),"graph variable bIsFemale is "+(female?"true":"false"));}
            case "IsWeaponDrawn":return Bool(s.WeaponDrawn,"Weapon drawn");
            case "IsInCombat":return Bool(s.InCombat,"In combat");
            case "IsSprinting":return Bool(s.Sprinting,"Sprinting");
            case "IsSneaking":return Bool(s.Sneaking,"Sneaking");
            case "IsFirstPerson":return (Of(f.FirstPerson),"the base clip is a "+(f.FirstPerson?"first":"third")+" person clip");
            case "IsThirdPerson":return (Of(!f.FirstPerson),"the base clip is a "+(f.FirstPerson?"first":"third")+" person clip");
            case "IsInAir":return (Of(s.Medium!=OarMedium.OnGround),"fly state is "+s.Medium);
            case "IsSwimming":return (Of(s.Medium==OarMedium.Swimming),"fly state is "+s.Medium);
            case "IsInPowerArmor":return (Of(f.PowerArmor),f.PowerArmor?"the character is on the power armor rig":"the character is not on the power armor rig");
            case "HasKeyword":case "IsEquippedHasKeyword":case "IsEquippedType":{
                bool onActor=c.Name=="HasKeyword";
                var (key,fixedResult,text)=c.Name=="IsEquippedType"?WithKey(c.Form,ctx):Keyword(c,ctx);
                if(fixedResult is {} known)return (known,text);
                if(!onActor&&f.Weapon==null)return (OarTri.False,"no weapon is equipped");
                if(key==null){
                    // A keyword with no record: one a DLL creates at run time (F4Parkour's), or one the user lists.
                    if(onActor&&OarRegistry.ParkourKeyword(c.EditorId,s.ParkourMove) is {} parkour)return (Of(f.IsPlayer&&parkour),$"F4Parkour adds {c.EditorId} to the player while that move runs; the move is {s.ParkourMove}");
                    if(onActor&&OarActorState.Items(s.ActorKeywords).Contains(c.EditorId,StringComparer.OrdinalIgnoreCase))return (OarTri.True,c.EditorId+" is listed under Actor keywords");
                    return (OarTri.False,text+"; false in game unless a plugin creates the keyword at run time"+(onActor?" (list it under Actor keywords to test that case)":""));
                }
                bool has=(onActor?ctx.ActorKeywords:f.WeaponKeywords).Contains(key);
                return (Of(has),onActor?$"the actor {(has?"has":"does not have")} {ctx.KeywordName(key)} (race, NPC record and Actor keywords)":$"{f.Weapon!.EditorId} {(has?"has":"does not have")} {ctx.KeywordName(key)}");}
            case "IsWeaponType":{
                if(c.Int<0||c.Int>=OarRegistry.WeaponTypes.Length)return (OarTri.False,"no weapon type is selected");
                if(f.Weapon==null)return (OarTri.False,"no weapon is equipped");
                var type=OarRegistry.WeaponTypes[c.Int];bool has=f.WeaponKeywords.Contains(OarForm.Key("Fallout4.esm",type.FormId));
                return (Of(has),$"{f.Weapon.EditorId} {(has?"has":"does not have")} {type.EditorId}");}
            case "IsEquipped":return WithForm(key=>f.Weapon==null?(OarTri.False,"no weapon is equipped"):(Of(f.Weapon.Key.Equals(key,StringComparison.OrdinalIgnoreCase)),$"the equipped weapon is {f.Weapon.EditorId}, the form is {Name(key,ctx)}"));
            case "IsWorn":{var worn=f.Worn.Select(w=>w.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);if(f.Weapon!=null)worn.Add(f.Weapon.Key);return InSet(worn,"worn items and the equipped weapon");}
            case "IsWornHasKeyword":{
                if(c.EditorId.Length==0)return (OarTri.False,"the editorID is empty");
                if(ctx.KeywordKey(c.EditorId) is not {} key)return (OarTri.False,$"no keyword record named {c.EditorId} in the loaded plugins");
                var holder=f.Worn.Concat(f.Weapon==null?[]:[f.Weapon]).FirstOrDefault(r=>Fo4Subgraphs.Keywords(r).Contains(key));
                return (Of(holder!=null),holder!=null?$"{holder.EditorId} has {c.EditorId}":$"none of the {f.Worn.Count} worn item(s) or the weapon has {c.EditorId} on its base record");}
            case "IsInFaction":return InSet(Union(ctx.RecordForms("SNAM"),s.FormSet(s.Factions)),"factions of the NPC record and Factions");
            case "FactionRank":return WithForm(key=>Union(ctx.RecordForms("SNAM"),s.FormSet(s.Factions)).Contains(key)?Compare(0,"rank (always 0 for a member in the plugin)",c,ctx):(OarTri.False,$"not a member of {Name(key,ctx)}"));
            case "HasPerk":return InSet(Union(ctx.RecordForms("PRKR"),s.FormSet(s.Perks)),"perks of the NPC record and Perks");
            case "HasSpell":return InSet(s.FormSet(s.Spells),"Added spells");
            case "HasMagicEffect":return InSet(s.FormSet(s.MagicEffects),"Active magic effects");
            case "CrimeGold":return WithForm(key=>Compare(s.FormTable(s.CrimeGold).GetValueOrDefault(key),"crime gold",c,ctx));
            case "InventoryCount":return WithForm(key=>Compare(s.FormTable(s.Inventory).GetValueOrDefault(key),"count of "+Name(key,ctx),c,ctx));
            case "IsQuestStageDone":return WithForm(key=>s.FormTable(s.QuestStages).TryGetValue(key,out float stage)?(Of((ushort)stage>=unchecked((ushort)c.Int)),$"quest stage {stage} against {c.Int}"):(OarTri.Unknown,$"quest {key} has no stage under Quest stages"));
            case "IsWorldSpace":return WithForm(key=>s.Interior?(OarTri.False,"the actor is in an interior"):(Of(key.Equals(OarActorState.FormKey(s.Worldspace),StringComparison.OrdinalIgnoreCase)),$"worldspace is {s.Worldspace}"));
            case "IsParentCell":return WithForm(key=>(Of(key.Equals(OarActorState.FormKey(s.Cell),StringComparison.OrdinalIgnoreCase)),s.Cell.Length==0?"no cell is set":$"cell is {s.Cell}"));
            case "IsInLocation":return WithForm(key=>!f.IsPlayer?(OarTri.False,"only the player's location is tested"):(Of(key.Equals(OarActorState.FormKey(s.Location),StringComparison.OrdinalIgnoreCase)),s.Location.Length==0?"no location is set":$"location is {s.Location}"));
            case "IsCurrentPackage":return WithForm(key=>(Of(key.Equals(OarActorState.FormKey(s.CurrentPackage),StringComparison.OrdinalIgnoreCase)),s.CurrentPackage.Length==0?"no package is set":$"package is {s.CurrentPackage}"));
            case "IsPlayingIdleAnimation":return WithForm(key=>(Of(key.Equals(OarActorState.FormKey(s.CurrentIdle),StringComparison.OrdinalIgnoreCase)),s.CurrentIdle.Length==0?"no idle form is set":$"idle form is {s.CurrentIdle}"));
            case "CurrentFurniture":return Resolve(c.Form,ctx).State==FormState.Resolved?(OarTri.False,"with a form given the plugin answers false"):Bool(s.UsingFurniture,"Using furniture");
            case "LocationHasKeyword":{
                if(!f.IsPlayer)return (OarTri.False,"only the player's location is tested");
                if(c.EditorId.Length==0)return (OarTri.False,"the editorID is empty");
                bool has=OarActorState.Items(s.LocationKeywords).Contains(c.EditorId,StringComparer.OrdinalIgnoreCase);
                return (Of(has),$"{c.EditorId} is {(has?"":"not ")}listed under Location keywords");}
            case "LocationCleared":return f.IsPlayer?Bool(s.LocationCleared,"Location cleared"):(OarTri.False,"only the player's location is tested");
            case "Random":{float roll=ctx.Roll("random"+path);return (Of(roll<c.Float),$"roll {roll:0.000} against {c.Float:0.###} (seed {s.Seed}, play {s.Play}; the game rolls afresh on every evaluation)");}
            case "Level":return Compare(OarActorState.Number(ctx.GraphVariable("iLevel"))??s.Level,"level",c,ctx);
            case "IsADS":{bool sighted=s.GunState is OarGunState.Sighted or OarGunState.FireSighted;return (Of(sighted),"gun state is "+s.GunState+(c.Int>0&&!sighted?$"; the {c.Int} ms grace window after leaving sights is not modelled":""));}
            case "IsReloading":return (Of(s.GunState==OarGunState.Reloading),"gun state is "+s.GunState);
            case "IsFiring":return (Of(s.GunState is OarGunState.Fire or OarGunState.FireSighted),"gun state is "+s.GunState);
            case "IsAttacking":return (Of(s.MeleeAttacking||s.GunState is OarGunState.Fire or OarGunState.FireSighted),$"gun state is {s.GunState}, melee attack {(s.MeleeAttacking?"running":"not running")}");
            case "CompareActorValue":{
                if(c.Text.Length==0)return (OarTri.False,"no actor value is named");
                return OarActorState.Pairs(s.ActorValues).TryGetValue(c.Text,out var text)&&OarActorState.Number(text) is {} value?Compare(value,c.Text,c,ctx):(OarTri.Unknown,$"actor value {c.Text} has no value under Actor values");}
            case "CurrentMagazineAmmo":return Compare(OarActorState.Number(ctx.GraphVariable("LoadedAmmoCount"))??s.MagazineAmmo,"rounds in the magazine",c,ctx);
            case "IsChild":return Bool(s.Child,"Child");
            case "IsPlayerTeammate":return Bool(s.Teammate,"Player teammate");
            case "IsTalking":return Bool(s.Talking,"Talking");
            case "IsDryFiring":return Bool(s.DryFiring,"Dry firing");
            case "IsButtonHeld":{if(c.Text.Length==0)return (OarTri.False,"no user event is named");bool held=OarActorState.Items(s.ButtonsHeld).Contains(c.Text,StringComparer.OrdinalIgnoreCase);return (Of(held),$"{c.Text} is {(held?"":"not ")}listed under Buttons held");}
            case "IsBlocking":return Bool(s.Blocking,"Blocking");
            case "IsRunning":return Bool(s.Running,"Running");
            case "IsInInterior":return Bool(s.Interior,"In an interior");
            case "Scale":return Compare(s.Scale,"scale",c,ctx);
            case "CurrentGameTime":return Compare(s.GameHour%24,"hour",c,ctx);
            case "LifeState":return Compare(s.LifeState,"life state",c,ctx);
            case "SitSleepState":return Compare(s.SitSleepState,"sit or sleep state",c,ctx);
            case "HasTarget":return Bool(s.HasTarget,"Has a combat target");
            case "CurrentTargetDistance":return s.HasTarget?Compare(s.TargetDistance,"target distance",c,ctx):(OarTri.False,"no combat target");
            case "CurrentTargetAngle":return s.HasTarget?Compare(MathF.Abs(s.TargetAngle),"target angle",c,ctx):(OarTri.False,"no combat target");
            case "IsMovementDirection":{
                float d=OarActorState.Number(ctx.GraphVariable("Direction"))??0;
                bool ok=c.Int switch{0=>d>-.25f&&d<.25f,1=>d>=.25f&&d<.75f,2=>d>=.75f||d<=-.75f,3=>d<=-.25f&&d>-.75f,_=>false};
                return (Of(ok),$"graph variable Direction is {d.ToString("0.##",CultureInfo.InvariantCulture)}");}
            case "IsCombatState":return Compare(s.InCombat?1:0,"combat state",c,ctx);
            case "HasGraphVariable":{
                if(c.Text.Length==0)return (OarTri.False,"no variable is named");
                if(ctx.GraphVariable(c.Text) is not {} text)return (OarTri.Unknown,$"graph variable {c.Text} has no value under Graph variables (false in game when the graph has no such variable)");
                if(c.VarType=="Bool")return (Of(OarContext.Truthy(text)==c.Flag),$"{c.Text} is {text}");
                float value=OarActorState.Number(text)??(OarContext.Truthy(text)?1:0);
                return (Of(Cmp(c.VarType=="Int"?(int)value:value,c.Comparison,c.VarType=="Int"?c.Int:c.Float)),$"{c.Text} is {text}");}
            case "IsReplacerEnabled":{
                // Conditions.cpp:1918-1930, names compared exactly.
                if(ctx.Library==null)return (OarTri.Unknown,"no replacer library is loaded");
                foreach(var mod in ctx.Library.Mods.Where(m=>!m.Rejected)){
                    if(c.Text.Length>0&&mod.Name!=c.Text)continue;
                    if(c.Text2.Length==0)return (OarTri.True,$"mod {mod.Name} is loaded");
                    foreach(var sub in mod.SubMods.Where(x=>!x.Rejected))if(sub.Name==c.Text2)return (Of(!sub.Disabled),$"submod {sub.Label} is {(sub.Disabled?"disabled":"enabled")}");
                }
                return (OarTri.False,"no loaded mod or submod has that name");}
            case "MovementSpeed":return Compare(s.MovementSpeed,"movement speed",c,ctx);
            case "IsOverEncumbered":return OarActorState.Pairs(s.ActorValues).TryGetValue("CarryWeight",out var carry)&&OarActorState.Number(carry) is {} limit?(Of(s.InventoryWeight>limit),$"inventory weight {s.InventoryWeight} against carry weight {limit}"):(OarTri.Unknown,"actor value CarryWeight has no value under Actor values");
            case "IsTrespassing":return Bool(s.Trespassing,"Trespassing");
            case "IsInScene":return Bool(s.InScene,"In a scene");
            case "IsUnique":case "IsGhost":{
                if(ctx.ActorRecord is not {} npc)return (OarTri.Unknown,"no NPC record is chosen, so its flags are not known");
                uint flags=npc.First("ACBS")?.UInt()??0;bool on=(flags&(c.Name=="IsUnique"?0x20u:0x20000000u))!=0;
                return (Of(on),$"{npc.EditorId} {(on?"has":"does not have")} the {(c.Name=="IsUnique"?"Unique":"Ghost")} flag");}
            case "IsSummoned":return Bool(s.Summoned,"Summoned");
            case "IsGreetingPlayer":return Bool(s.GreetingPlayer,"An NPC is greeting the player");
            case "IsGuard":return Bool(s.Guard,"Guard");
            case "Height":return Compare(s.Height,"height",c,ctx);
            case "Weight":case "EquippedObjectWeight":return Compare(s.EquippedWeight,"equipped weight",c,ctx);
            case "InventoryWeight":return Compare(s.InventoryWeight,"inventory weight",c,ctx);
            case "SubmergeLevel":return Compare(s.SubmergeLevel,"submerge level",c,ctx);
            case "IsDoingFavor":return Bool(s.DoingFavor,"Doing a favor");
            case "IdleTime":return Compare(s.IdleTime,"idle time",c,ctx);
            case "FallDistance":return Compare(OarActorState.Number(ctx.GraphVariable("fFallDistance"))??0,"fall distance",c,ctx);
            case "AnimTimeElapsed":return Compare((float)f.ClipTime,"clip time",c,ctx);
            case "AnimTimeRemaining":return f.ClipDuration<=0?(OarTri.False,"the clip has no length"):Compare((float)(f.ClipDuration-f.ClipTime),"time remaining",c,ctx);
            case "AnimProgress":return f.ClipDuration<=0?(OarTri.False,"the clip has no length"):Compare((float)(f.ClipTime/f.ClipDuration),"progress",c,ctx);
            case "IsPlayingAnyIdleAnimation":return Bool(s.AnyIdlePlaying,"An idle form is playing");
            case "IsSeamlessInspectPlaying":return Bool(s.SeamlessInspect,"Seamless inspect playing");
            case "Dialogue":{
                // Conditions.cpp:3354-3396. playerChose is tested against a flag the plugin never sets.
                if(c.Flag&&!s.DialogueOpen)return (OarTri.False,"the dialogue menu is not open");
                if(c.Flag2&&!s.DialogueStarted)return (OarTri.False,"dialogue did not just start");
                if(c.Flag3&&!s.DialogueChoosing)return (OarTri.False,"the player is not choosing a line");
                if(c.Flag4)return (OarTri.False,"playerChose is checked against a flag the plugin never sets");
                if(c.Flag5&&!s.DialogueEnded)return (OarTri.False,"dialogue did not just end");
                bool any=c.Flag||c.Flag2||c.Flag3||c.Flag5;return (Of(any),any?"every enabled dialogue check matches":"no dialogue check is enabled");}
            case "MathStatement":{
                if(c.Text.Length==0)return (OarTri.False,"the expression is empty");
                var values=new Dictionary<string,double>(StringComparer.Ordinal);
                foreach(var (name,numeric) in c.Variables){var (value,text)=Number(numeric,ctx);if(value is not {} number)return (OarTri.Unknown,text);values[name]=number;}
                double result=OarMath.Evaluate(c.Text,values);
                return (Of(result!=0),$"{c.Text} gives {result.ToString("0.####",CultureInfo.InvariantCulture)}");}
        }
        return (OarTri.Unknown,"no evaluation is written for this condition");
    }
    static (string? Key,OarTri? Fixed,string Text) WithKey(OarForm form,OarContext ctx){var (state,key,text)=Resolve(form,ctx);return state==FormState.Resolved?(key,null,""):(null,OarTri.False,text);}
    static HashSet<string> Union(HashSet<string> a,HashSet<string> b){a.UnionWith(b);return a;}
}

/// <summary>The MathStatement expression evaluator (Conditions.cpp:3444-3657): numbers, variables, + - * /, the six
/// comparisons, and, or, not, parentheses. An unknown variable is 0, a division by 0 gives 0, an unknown character is skipped.</summary>
public static class OarMath
{
    enum Kind{Number,Variable,Op,Open,Close,End}
    readonly record struct Token(Kind Kind,double Value=0,string Name="",char Op='\0');
    sealed class Reader(string source,Dictionary<string,double> variables)
    {
        int at;Token current;
        static bool Digit(char c)=>c is >='0' and <='9';static bool Letter(char c)=>c is >='a' and <='z' or >='A' and <='Z';
        Token Next()
        {
            while(true){
                while(at<source.Length&&source[at] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')at++;
                if(at>=source.Length)return new(Kind.End);
                char c=source[at];
                if(Digit(c)||c=='.'&&at+1<source.Length&&Digit(source[at+1])){
                    int start=at;while(at<source.Length&&(Digit(source[at])||source[at]=='.'))at++;
                    // std::stod reads the longest number at the front of the text.
                    string text=source[start..at];int second=text.IndexOf('.',text.IndexOf('.')+1);if(text.IndexOf('.')>=0&&second>=0)text=text[..second];
                    return new(Kind.Number,double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double value)?value:0);
                }
                if(Letter(c)||c=='_'){
                    int start=at;while(at<source.Length&&(Letter(source[at])||Digit(source[at])||source[at]=='_'))at++;
                    string id=source[start..at];
                    return id switch{"and"=>new(Kind.Op,Op:'&'),"or"=>new(Kind.Op,Op:'|'),"not"=>new(Kind.Op,Op:'!'),_=>new(Kind.Variable,Name:id)};
                }
                if(at+1<source.Length){string two=source.Substring(at,2);if(two is ">=" or "<=" or "==" or "!="){at+=2;return new(Kind.Op,Op:two[0] switch{'>'=>'G','<'=>'L','='=>'E',_=>'N'});}}
                if(c is '+' or '-' or '*' or '/' or '>' or '<'){at++;return new(Kind.Op,Op:c);}
                at++;
                if(c=='(')return new(Kind.Open);
                if(c==')')return new(Kind.Close);
            }
        }
        void Advance()=>current=Next();
        bool Is(char op)=>current.Kind==Kind.Op&&current.Op==op;
        public double Parse(){Advance();return Or();}
        double Or(){double left=And();while(Is('|')){Advance();double right=And();left=left!=0||right!=0?1:0;}return left;}
        double And(){double left=Comparison();while(Is('&')){Advance();double right=Comparison();left=left!=0&&right!=0?1:0;}return left;}
        double Comparison()
        {
            double left=Sum();
            while(current.Kind==Kind.Op&&current.Op is '>' or '<' or 'G' or 'L' or 'E' or 'N'&&current.Kind==Kind.Op){
                char op=current.Op;Advance();double right=Sum();
                left=op switch{'>'=>left>right,'<'=>left<right,'G'=>left>=right,'L'=>left<=right,'E'=>Math.Abs(left-right)<.0001,_=>Math.Abs(left-right)>=.0001}?1:0;
            }
            return left;
        }
        double Sum(){double left=Product();while(Is('+')||Is('-')){char op=current.Op;Advance();double right=Product();left=op=='+'?left+right:left-right;}return left;}
        double Product(){double left=Unary();while(Is('*')||Is('/')){char op=current.Op;Advance();double right=Unary();left=op=='*'?left*right:right!=0?left/right:0;}return left;}
        double Unary(){if(Is('-')){Advance();return -Unary();}if(Is('!')){Advance();return Unary()==0?1:0;}return Primary();}
        double Primary()
        {
            if(current.Kind==Kind.Number){double value=current.Value;Advance();return value;}
            if(current.Kind==Kind.Variable){string name=current.Name;Advance();return variables.GetValueOrDefault(name);}
            if(current.Kind==Kind.Open){Advance();double value=Or();if(current.Kind==Kind.Close)Advance();return value;}
            return 0;
        }
    }
    public static double Evaluate(string expression,Dictionary<string,double> variables)=>new Reader(expression,variables).Parse();
}
