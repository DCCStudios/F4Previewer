using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FO4Preview;

// GUN_STATE (commonlibf4 include\RE\G\GUN_STATE.h:5-16). IsReloading tests 4, IsFiring 7 or 8, IsADS 6 or 8.
public enum OarGunState{Drawn=0,Relaxed=1,Blocked=2,Alert=3,Reloading=4,Throwing=5,Sighted=6,Fire=7,FireSighted=8}
// Actor::flyState as the conditions read it: IsInAir is any value but 0, IsSwimming is 2 (Conditions.cpp:252,1991).
public enum OarMedium{OnGround=0,InAir=1,Swimming=2}
public enum OarDirection{Forward,Right,Back,Left}
// F4Parkour sets one of these while a move runs (F4Parkour\src\OARConditions.h:130-142, AnimHijack.cpp:257-270).
public enum OarParkourMove{None,VaultLow,VaultMid,VaultHigh,MantleLow,MantleMid,MantleHigh}
public enum OarHostLoop{Auto,OneShot,Looping}

/// <summary>What the previewer cannot read from the scene and so asks the user: the parts of an actor's state that only
/// exist while the game runs. Every value has a default; Reset puts them all back. Saved as oar-state.json beside the
/// viewer settings and inside a saved scene.</summary>
public sealed class OarActorState
{
    const string Stance="1. Stance and movement",Combat="2. Weapon and combat",Actor="3. Actor",World="4. World",Lists="5. Forms, keywords and tables",Plugins="6. Other plugins",Resolve="7. Matching and random";

    [Category(Stance),DisplayName("Sneaking"),Description("IsSneaking: the sneak bits of the actor's move mode, or forced sneak."),DefaultValue(false)]public bool Sneaking{get;set;}
    [Category(Stance),DisplayName("Sprinting"),Description("IsSprinting: the player's sprint toggle, or the sprint bit of an NPC's move mode."),DefaultValue(false)]public bool Sprinting{get;set;}
    [Category(Stance),DisplayName("Running"),Description("IsRunning: move mode 5 or 6."),DefaultValue(false)]public bool Running{get;set;}
    [Category(Stance),DisplayName("On ground, in air or swimming"),Description("The actor's fly state. IsInAir is true for anything but On ground, so it is true while swimming too; IsSwimming is true for Swimming."),DefaultValue(OarMedium.OnGround)]public OarMedium Medium{get;set;}
    [Category(Stance),DisplayName("Movement speed"),Description("MovementSpeed, in game units per second. 0 is standing still."),DefaultValue(0f)]public float MovementSpeed{get;set;}
    [Category(Stance),DisplayName("Movement direction"),Description("IsMovementDirection reads the graph variable Direction: forward is 0, right 0.5, back 1, left -0.5."),DefaultValue(OarDirection.Forward)]public OarDirection Direction{get;set;}
    [Category(Stance),DisplayName("Fall distance"),Description("FallDistance reads the graph variable fFallDistance."),DefaultValue(0f)]public float FallDistance{get;set;}
    [Category(Stance),DisplayName("Blocking"),Description("IsBlocking."),DefaultValue(false)]public bool Blocking{get;set;}

    [Category(Combat),DisplayName("Weapon drawn"),Description("IsWeaponDrawn."),DefaultValue(true)]public bool WeaponDrawn{get;set;}=true;
    [Category(Combat),DisplayName("Gun state"),Description("One engine value: Sighted and FireSighted make IsADS true, Reloading makes IsReloading true, Fire and FireSighted make IsFiring and IsAttacking true."),DefaultValue(OarGunState.Drawn)]public OarGunState GunState{get;set;}
    [Category(Combat),DisplayName("Melee attack running"),Description("IsAttacking is also true while a melee attack runs."),DefaultValue(false)]public bool MeleeAttacking{get;set;}
    [Category(Combat),DisplayName("Rounds in the magazine"),Description("CurrentMagazineAmmo. 0 is an empty magazine."),DefaultValue(10)]public int MagazineAmmo{get;set;}=10;
    [Category(Combat),DisplayName("In combat"),Description("IsInCombat. IsCombatState compares 1 when this is on and 0 when off."),DefaultValue(false)]public bool InCombat{get;set;}
    [Category(Combat),DisplayName("Has a combat target"),Description("HasTarget. CurrentTargetDistance, CurrentTargetAngle and TARGET are false without one."),DefaultValue(false)]public bool HasTarget{get;set;}
    [Category(Combat),DisplayName("Target distance"),Description("CurrentTargetDistance, in game units."),DefaultValue(500f)]public float TargetDistance{get;set;}=500;
    [Category(Combat),DisplayName("Target angle"),Description("CurrentTargetAngle, in degrees. 0 is straight ahead."),DefaultValue(0f)]public float TargetAngle{get;set;}
    [Category(Combat),DisplayName("Dry firing"),Description("IsDryFiring: fire was pressed with an empty magazine and the condition's time window is still open."),DefaultValue(false)]public bool DryFiring{get;set;}
    [Category(Combat),DisplayName("Buttons held"),Description("IsButtonHeld: user event names held down, separated by commas (Attack, Sprint, Activate, Jump, Reload)."),DefaultValue("")]public string ButtonsHeld{get;set;}="";

    [Category(Actor),DisplayName("Level"),Description("Level."),DefaultValue(1)]public int Level{get;set;}=1;
    [Category(Actor),DisplayName("Scale"),Description("Scale. 1 is normal size."),DefaultValue(1f)]public float Scale{get;set;}=1;
    [Category(Actor),DisplayName("Height"),Description("Height, in game units."),DefaultValue(120f)]public float Height{get;set;}=120;
    [Category(Actor),DisplayName("Equipped weight"),Description("Weight and EquippedObjectWeight both read the actor's equipped weight."),DefaultValue(0f)]public float EquippedWeight{get;set;}
    [Category(Actor),DisplayName("Inventory weight"),Description("InventoryWeight. IsOverEncumbered is true when this is above the CarryWeight actor value."),DefaultValue(0f)]public float InventoryWeight{get;set;}
    [Category(Actor),DisplayName("Life state"),Description("LifeState: 0 alive, 1 dying, 2 dead, 3 unconscious, 4 reanimate, 5 recycle, 6 restrained, 7 essential down, 8 bleedout."),DefaultValue(0)]public int LifeState{get;set;}
    [Category(Actor),DisplayName("Sit or sleep state"),Description("SitSleepState: 0 normal, 3 sitting, 4 wants to sleep, 6 sleeping."),DefaultValue(0)]public int SitSleepState{get;set;}
    [Category(Actor),DisplayName("Idle time"),Description("IdleTime, in seconds."),DefaultValue(0f)]public float IdleTime{get;set;}
    [Category(Actor),DisplayName("Submerge level"),Description("SubmergeLevel: water height minus the actor's height in game units, never below 0."),DefaultValue(0f)]public float SubmergeLevel{get;set;}
    [Category(Actor),DisplayName("Child"),Description("IsChild."),DefaultValue(false)]public bool Child{get;set;}
    [Category(Actor),DisplayName("Summoned"),Description("IsSummoned."),DefaultValue(false)]public bool Summoned{get;set;}
    [Category(Actor),DisplayName("Guard"),Description("IsGuard."),DefaultValue(false)]public bool Guard{get;set;}
    [Category(Actor),DisplayName("Player teammate"),Description("IsPlayerTeammate."),DefaultValue(false)]public bool Teammate{get;set;}
    [Category(Actor),DisplayName("Trespassing"),Description("IsTrespassing."),DefaultValue(false)]public bool Trespassing{get;set;}
    [Category(Actor),DisplayName("Talking"),Description("IsTalking."),DefaultValue(false)]public bool Talking{get;set;}
    [Category(Actor),DisplayName("In a scene"),Description("IsInScene."),DefaultValue(false)]public bool InScene{get;set;}
    [Category(Actor),DisplayName("An NPC is greeting the player"),Description("IsGreetingPlayer reads one flag on the player, whoever the actor is."),DefaultValue(false)]public bool GreetingPlayer{get;set;}
    [Category(Actor),DisplayName("Doing a favor"),Description("IsDoingFavor."),DefaultValue(false)]public bool DoingFavor{get;set;}
    [Category(Actor),DisplayName("Using furniture"),Description("CurrentFurniture without a form is true while the actor uses any furniture. With a form it is always false in this version of the plugin."),DefaultValue(false)]public bool UsingFurniture{get;set;}
    [Category(Actor),DisplayName("An idle form is playing"),Description("IsPlayingAnyIdleAnimation: an idle played through the AI process that is not a flavor idle."),DefaultValue(false)]public bool AnyIdlePlaying{get;set;}
    [Category(Actor),DisplayName("Seamless inspect playing"),Description("IsSeamlessInspectPlaying."),DefaultValue(false)]public bool SeamlessInspect{get;set;}
    [Category(Actor),DisplayName("NPC reference form"),Description("IsForm compares the reference's form ID. The player is Fallout4.esm|14. For an NPC give its placed reference as Plugin|hex ID; left empty, IsForm against anything but the player is unknown."),DefaultValue("")]public string ReferenceForm{get;set;}="";
    [Category(Actor),DisplayName("NPC base form"),Description("IsActorBase compares the NPC_ record. The player's is Fallout4.esm|7. Used for an NPC when no NPC record is chosen in the scene. Plugin|hex ID."),DefaultValue("")]public string ActorBaseForm{get;set;}="";

    [Category(World),DisplayName("Hour of day"),Description("CurrentGameTime: 0 to 23.99."),DefaultValue(12f)]public float GameHour{get;set;}=12;
    [Category(World),DisplayName("In an interior"),Description("IsInInterior. IsWorldSpace is false in an interior."),DefaultValue(false)]public bool Interior{get;set;}
    [Category(World),DisplayName("Worldspace"),Description("IsWorldSpace. Plugin|hex ID. The Commonwealth is Fallout4.esm|3C."),DefaultValue("Fallout4.esm|3C")]public string Worldspace{get;set;}="Fallout4.esm|3C";
    [Category(World),DisplayName("Cell"),Description("IsParentCell. Plugin|hex ID, or empty for none."),DefaultValue("")]public string Cell{get;set;}="";
    [Category(World),DisplayName("Location"),Description("IsInLocation compares the player's current location only, with no parent locations. Plugin|hex ID, or empty for none."),DefaultValue("")]public string Location{get;set;}="";
    [Category(World),DisplayName("Location keywords"),Description("LocationHasKeyword: keyword EditorIDs of the player's location, separated by commas."),DefaultValue("")]public string LocationKeywords{get;set;}="";
    [Category(World),DisplayName("Location cleared"),Description("LocationCleared."),DefaultValue(false)]public bool LocationCleared{get;set;}
    [Category(World),DisplayName("Dialogue menu open"),Description("Dialogue: dialogueActive."),DefaultValue(false)]public bool DialogueOpen{get;set;}
    [Category(World),DisplayName("Dialogue just started"),Description("Dialogue: dialogueStarted, true for one evaluation in game."),DefaultValue(false)]public bool DialogueStarted{get;set;}
    [Category(World),DisplayName("Player choosing a line"),Description("Dialogue: playerChoosing."),DefaultValue(false)]public bool DialogueChoosing{get;set;}
    [Category(World),DisplayName("Dialogue just ended"),Description("Dialogue: dialogueEnded, true for one evaluation in game."),DefaultValue(false)]public bool DialogueEnded{get;set;}

    public const string DefaultActorValues="Health=100, ActionPoints=100, CarryWeight=250, Rads=0, Strength=5, Perception=5, Endurance=5, Charisma=5, Intelligence=5, Agility=5, Luck=5";
    [Category(Lists),DisplayName("Actor values"),Description("CompareActorValue: Name=value pairs separated by commas. The name is the actor value's EditorID. A name that is not listed is unknown."),DefaultValue(DefaultActorValues)]public string ActorValues{get;set;}=DefaultActorValues;
    [Category(Lists),DisplayName("Graph variables"),Description("HasGraphVariable: Name=value pairs separated by commas (true or false for a bool). A name that is not listed is unknown. bIsFemale, iLevel, Direction, fFallDistance, LoadedAmmoCount and the F4Parkour variables are supplied from the other values unless listed here."),DefaultValue("")]public string GraphVariables{get;set;}="";
    [Category(Lists),DisplayName("Actor keywords"),Description("HasKeyword: keyword EditorIDs the actor has on top of those of its race and NPC record, separated by commas."),DefaultValue("")]public string ActorKeywords{get;set;}="";
    [Category(Lists),DisplayName("Factions"),Description("IsInFaction, FactionRank: factions on top of those of the NPC record. Plugin|hex ID, separated by commas."),DefaultValue("")]public string Factions{get;set;}="";
    [Category(Lists),DisplayName("Perks"),Description("HasPerk: perks on top of those of the NPC record. Plugin|hex ID, separated by commas."),DefaultValue("")]public string Perks{get;set;}="";
    [Category(Lists),DisplayName("Added spells"),Description("HasSpell reads the spells added at run time only. Plugin|hex ID, separated by commas."),DefaultValue("")]public string Spells{get;set;}="";
    [Category(Lists),DisplayName("Active magic effects"),Description("HasMagicEffect. Plugin|hex ID, separated by commas."),DefaultValue("")]public string MagicEffects{get;set;}="";
    [Category(Lists),DisplayName("Inventory counts"),Description("InventoryCount: Plugin|hex ID=count pairs separated by commas. An item that is not listed counts 0."),DefaultValue("")]public string Inventory{get;set;}="";
    [Category(Lists),DisplayName("Crime gold"),Description("CrimeGold: Plugin|hex ID=gold pairs, one per faction. A faction that is not listed counts 0."),DefaultValue("")]public string CrimeGold{get;set;}="";
    [Category(Lists),DisplayName("Quest stages"),Description("IsQuestStageDone: Plugin|hex ID=current stage pairs. A quest that is not listed is unknown."),DefaultValue("")]public string QuestStages{get;set;}="";
    [Category(Lists),DisplayName("Global variables"),Description("Numeric values of type GlobalVariable: Plugin|hex ID=value pairs. A global that is not listed is unknown."),DefaultValue("")]public string Globals{get;set;}="";
    [Category(Lists),DisplayName("Current package"),Description("IsCurrentPackage. Plugin|hex ID, or empty for none."),DefaultValue("")]public string CurrentPackage{get;set;}="";
    [Category(Lists),DisplayName("Current idle form"),Description("IsPlayingIdleAnimation. Plugin|hex ID, or empty for none."),DefaultValue("")]public string CurrentIdle{get;set;}="";

    [Category(Plugins),DisplayName("F4Parkour move"),Description("While a vault or mantle runs F4Parkour makes its Parkour_Is... conditions true for the player, adds the AnimsParkour... keywords and sets the graph variable F4Parkour_Type (0 vault, 1 mantle, -1 none)."),DefaultValue(OarParkourMove.None)]public OarParkourMove ParkourMove{get;set;}
    [Category(Plugins),DisplayName("F4Parkour height"),Description("The graph variable F4Parkour_Height."),DefaultValue(0f)]public float ParkourHeight{get;set;}

    [Category(Resolve),DisplayName("Unknown conditions pass"),Description("A condition the previewer has no value for is unknown. Off (the default): a submod that rests on an unknown does not win. On: it does. Either way the result says that it rests on an unknown."),DefaultValue(false)]public bool UnknownPasses{get;set;}
    [Category(Resolve),DisplayName("Random seed"),Description("Seeds the Random condition and the variant roll, so a preview repeats."),DefaultValue(1)]public int Seed{get;set;}=1;
    [Category(Resolve),DisplayName("Play number"),Description("Each new play of the clip rolls again. The variant stepper's Roll again button raises this."),DefaultValue(0)]public int Play{get;set;}
    [Category(Resolve),DisplayName("Skeleton compatibility gate"),Description("The plugin's bSkeletonCompatibilityGate setting. Off (the plugin's default): a replacement matches by the path after Animations\\ alone, so a third person file also claims the first person clip of the same name. On: the folders between Actors\\ and \\Animations\\ must be the same."),DefaultValue(false)]public bool SkeletonGate{get;set;}
    [Category(Resolve),DisplayName("Clip path unresolved"),Description("Off: the game knows the clip's real file, so only replacements registered for exactly that path apply (direct path matching). On: resolve as the game does when it cannot find the real path, by file name alone (leaf fallback)."),DefaultValue(false)]public bool PathUnresolved{get;set;}
    [Category(Resolve),DisplayName("Host clip loops"),Description("A track filter follows a looping host clip's time and wraps; on a one shot clip it plays once and holds its last frame. The previewer does not read the behavior graph: Auto treats idle and movement clips as loops."),DefaultValue(OarHostLoop.Auto)]public OarHostLoop HostLoop{get;set;}

    public OarActorState Clone()=>(OarActorState)MemberwiseClone();
    public static string DefaultOf(string property)=>typeof(OarActorState).GetProperty(property)?.GetValue(new OarActorState()) switch{null=>"",float f=>f.ToString(CultureInfo.InvariantCulture),var v=>v.ToString()??""};
    /// <summary>The properties whose value differs from the default, as "Name = value".</summary>
    public IEnumerable<string> Changed()
    {
        var fresh=new OarActorState();
        foreach(var property in typeof(OarActorState).GetProperties()){
            if(!property.CanWrite||property.GetIndexParameters().Length>0)continue;
            object? now=property.GetValue(this),initial=property.GetValue(fresh);
            if(!Equals(now,initial))yield return $"{property.Name} = {Convert.ToString(now,CultureInfo.InvariantCulture)}";
        }
    }
    static readonly JsonSerializerOptions Options=new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};
    public string ToJson()=>JsonSerializer.Serialize(this,Options);
    public static OarActorState FromJson(string? json)
    {
        if(string.IsNullOrWhiteSpace(json))return new();
        try{return JsonSerializer.Deserialize<OarActorState>(json,Options)??new();}catch(JsonException){return new();}
    }

    // ---- The text lists, parsed on demand ----
    public static IEnumerable<string> Items(string list)=>list.Split([',',';','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
    public static Dictionary<string,string> Pairs(string list)
    {
        var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string item in Items(list)){int eq=item.LastIndexOf('=');if(eq>0)map[item[..eq].Trim()]=item[(eq+1)..].Trim();}
        return map;
    }
    public static float? Number(string? text)=>text!=null&&float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out float value)?value:null;
    /// <summary>"Plugin.esp|0x1F" (or with a colon) as the key records use: lower case plugin, six hex digits.</summary>
    public static string? FormKey(string text)
    {
        text=text.Trim();int bar=text.LastIndexOfAny(['|',':']);if(bar<=0||bar==text.Length-1)return null;
        string id=text[(bar+1)..].Trim();if(id.StartsWith("0x",StringComparison.OrdinalIgnoreCase))id=id[2..];
        return uint.TryParse(id,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out uint value)?OarForm.Key(text[..bar].Trim(),value):null;
    }
    public HashSet<string> FormSet(string list)=>Items(list).Select(FormKey).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,float> FormTable(string list)
    {
        var map=new Dictionary<string,float>(StringComparer.OrdinalIgnoreCase);
        foreach(var (key,value) in Pairs(list))if(FormKey(key) is {} form&&Number(value) is {} number)map[form]=number;
        return map;
    }
    public float DirectionValue=>Direction switch{OarDirection.Right=>.5f,OarDirection.Back=>1,OarDirection.Left=>-.5f,_=>0};
}

/// <summary>What the scene itself answers: who the actor is and what it holds and wears. Built fresh for every evaluation.</summary>
public sealed class OarSceneFacts
{
    public bool IsPlayer=true,Female,FirstPerson,PowerArmor;
    public GameRecord? Race,Npc,Weapon;
    /// <summary>Keyword record keys of the equipped weapon, those its installed object mods add included.</summary>
    public HashSet<string> WeaponKeywords=new(StringComparer.OrdinalIgnoreCase);
    public List<GameRecord> Worn=[];
    /// <summary>The base clip: its game path, the time it is at and its length in seconds.</summary>
    public string ClipPath="";
    public double ClipTime,ClipDuration;
    public string Describe(Records? records)=>$"{(IsPlayer?"player":"NPC")}, {Race?.EditorId??"no race"}, {(Female?"female":"male")}, {(FirstPerson?"first person":"third person")}{(PowerArmor?", power armor":"")}, weapon {Weapon?.EditorId??"none"} ({WeaponKeywords.Count} keywords), {Worn.Count} worn item(s)"+(Npc!=null?", NPC record "+Npc.EditorId:"");
}
