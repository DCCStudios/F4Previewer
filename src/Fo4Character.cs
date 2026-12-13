namespace FO4Preview;

// Fallout 4 actor records, read over Records / GameRecord. Field layouts were checked against Fallout4.esm
// (HumanRace, SkinNaked, NakedTorso, NakedHands, AAVault111Suit, MaleHeadHuman) on 2026-11-14.
public static class Fo4Character
{
    // RACE "NAME" list order for HumanRace: BOD2 bit n is biped slot 30+n.
    public static readonly string[] SlotNames=["30 Hair Top","31 Hair Long","32 FaceGen Head","33 Body","34 L Hand","35 R Hand","36 [U] Torso","37 [U] L Arm","38 [U] R Arm","39 [U] L Leg","40 [U] R Leg","41 [A] Torso","42 [A] L Arm","43 [A] R Arm","44 [A] L Leg","45 [A] R Leg","46 Headband","47 Eyes","48 Beard","49 Mouth","50 Neck","51 Ring","52 Scalp","53 Decapitation","54","55","56","57","58","59 Shield","60 Pipboy","61 FX"];
    public const uint HairTop=1u<<0,HairLong=1u<<1,Head=1u<<2,Body=1u<<3,LeftHand=1u<<4,RightHand=1u<<5,Beard=1u<<18;
    public static string DescribeSlots(uint mask)=>string.Join(", ",Enumerable.Range(0,32).Where(i=>(mask&(1u<<i))!=0).Select(i=>SlotNames[i]));

    /// <summary>The third-person skeleton NIF the race names for a sex (ANAM after the first MNAM / FNAM), with the
    /// meshes\ prefix. Null when the record names none.</summary>
    public static string? SkeletonNif(GameRecord? race,bool female)=>MainWindow.DeclaredSkeleton(race,female);
    /// <summary>The first-person skeleton that goes with a third-person one: the same actor folder with _1stPerson in
    /// front of CharacterAssets (meshes\actors\character\_1stperson\characterassets\skeleton.nif). The race record does
    /// not name it.</summary>
    public static string FirstPersonSkeleton(string thirdPerson)
    {
        string path=Assets.Normalize(thirdPerson);string folder=Path.GetDirectoryName(path)??"";string actor=Path.GetDirectoryName(folder)??"";
        return Path.Combine(actor,"_1stPerson",Path.GetFileName(folder),Path.GetFileName(path));
    }
    /// <summary>The actor folder (meshes\actors\character) a skeleton NIF belongs to.</summary>
    public static string ActorFolder(string skeletonNif)
    {
        string folder=Path.GetDirectoryName(Path.GetDirectoryName(Assets.Normalize(skeletonNif))??"")??"";
        return Path.GetFileName(folder).Equals("_1stPerson",StringComparison.OrdinalIgnoreCase)?Path.GetDirectoryName(folder)??folder:folder;
    }
    public static GameRecord? Skin(Records records,GameRecord? race)=>race==null?null:records.Resolve(race,race.First("WNAM")?.UInt()??0) is {Kind:"ARMO"} skin?skin:null;
    /// <summary>ARMA model for a sex and view: MOD2 male, MOD3 female, MOD4 male first person, MOD5 female first person.
    /// A missing female model falls back to the male one. Returns the path with the meshes\ prefix, or null.</summary>
    public static string? AddonModel(GameRecord addon,bool female,bool firstPerson)
    {
        string? text=addon.First(firstPerson?(female?"MOD5":"MOD4"):(female?"MOD3":"MOD2"))?.Text;
        if(string.IsNullOrWhiteSpace(text)&&female)text=addon.First(firstPerson?"MOD4":"MOD2")?.Text;
        return string.IsNullOrWhiteSpace(text)?null:MeshPath(text);
    }
    /// <summary>The material swap an ARMA names for that model (MO2S, MO3S, MO4S, MO5S), as original to replacement
    /// material paths from the MSWP record's BNAM / SNAM pairs.</summary>
    public static IReadOnlyDictionary<string,string>? AddonMaterialSwaps(Records records,GameRecord addon,bool female,bool firstPerson)
        =>MaterialSwaps(records.Resolve(addon,addon.First(firstPerson?(female?"MO5S":"MO4S"):(female?"MO3S":"MO2S"))?.UInt()??0));
    public static IReadOnlyDictionary<string,string>? MaterialSwaps(GameRecord? swap)
    {
        if(swap?.Kind!="MSWP")return null;
        var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);string? original=null;
        foreach(var field in swap.Fields){
            if(field.Tag=="BNAM")original=field.Text;
            else if(field.Tag=="SNAM"&&original!=null){map[original]=field.Text;original=null;}
        }
        return map.Count==0?null:map;
    }
    public static string MeshPath(string text){string path=Assets.Normalize(text);return path.StartsWith(@"meshes\",StringComparison.OrdinalIgnoreCase)?path:@"meshes\"+path;}
    /// <summary>The race's default head parts for a sex with their extra parts (HNAM) expanded.</summary>
    public static IEnumerable<GameRecord> DefaultHeadParts(Records records,GameRecord? race,bool female)=>records.HeadPartRecords(records.DefaultHeadParts(race,female));
    /// <summary>HDPT PNAM: 0 misc, 1 face, 2 eyes, 3 hair, 4 facial hair, 5 scar, 6 eyebrows, 7 meatcaps, 8 teeth, 9 head rear.</summary>
    public static uint HeadPartType(GameRecord part)=>part.First("PNAM")?.UInt()??0;
    public static GameRecord? Armor(Records records,string editorId)=>records.Of("ARMO").FirstOrDefault(a=>a.EditorId.Equals(editorId,StringComparison.OrdinalIgnoreCase));
    public static GameRecord? Race(Records records,string editorId)=>records.Of("RACE").FirstOrDefault(a=>a.EditorId.Equals(editorId,StringComparison.OrdinalIgnoreCase));
    /// <summary>Biped slots the addons of the worn armors occupy for this race.</summary>
    public static uint CoveredSlots(Records records,IEnumerable<GameRecord> worn,GameRecord? race,IReadOnlyDictionary<string,int>? addonIndex=null)=>worn.SelectMany(item=>Addons(records,item,race,addonIndex!=null&&addonIndex.TryGetValue(item.Key,out int index)?index:null)).Aggregate(0u,(mask,addon)=>mask|addon.Slots);
    /// <summary>The addon indices an ARMO lists (INDX before each MODL). Index 0 is always worn; of the others the game
    /// wears the one the item's object mods select (combat armor: 1 light, 2 medium, 3 heavy).</summary>
    public static int[] AddonIndices(GameRecord armor)=>armor.All("INDX").Where(f=>f.Bytes.Length>=2).Select(f=>(int)BitConverter.ToUInt16(f.Bytes)).Distinct().OrderBy(i=>i).ToArray();
    /// <summary>Every ARMA an armor lists, whatever race it is for.</summary>
    public static IEnumerable<GameRecord> AllAddons(Records records,GameRecord armor)
    {
        foreach(var field in armor.Fields)if(field.Tag=="MODL"&&field.Bytes.Length==4&&records.Resolve(armor,field.UInt()) is {Kind:"ARMA"} addon)yield return addon;
    }
    /// <summary>The addons of a skin armor. A skin is the actor's body whatever race its addons name: the skin of
    /// SynthGen2RaceValentine lists addons for SynthGen2Race only. So the race does not filter them, except where two
    /// addons claim the same slots and only some of them list the race.</summary>
    public static IEnumerable<GameRecord> SkinAddons(Records records,GameRecord skin,GameRecord? race,int? addonIndex=null)
    {
        var fitting=records.ArmorAddons(skin,race).Select(a=>a.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var listed=Addons(records,skin,race,addonIndex,anyRace:true).ToList();
        foreach(var addon in listed)if(fitting.Contains(addon.Key)||!listed.Any(other=>other.Slots==addon.Slots&&fitting.Contains(other.Key)))yield return addon;
    }
    /// <summary>A texture set record as the game applies it to a material: its diffuse, normal and specular textures
    /// (TX00, TX01, TX07), or the material file it names in their place (MNAM).</summary>
    public static Fo4NpcTextureSet? TextureSet(GameRecord? set,string source)
    {
        if(set?.Kind!="TXST")return null;
        static string Texture(string? path){if(string.IsNullOrWhiteSpace(path))return "";string p=Assets.Normalize(path);return p.StartsWith(@"textures\",StringComparison.OrdinalIgnoreCase)?p:@"textures\"+p;}
        var result=new Fo4NpcTextureSet{EditorId=set.EditorId,Key=set.Key,Source=source,Diffuse=Texture(set.First("TX00")?.Text),Normal=Texture(set.First("TX01")?.Text),Specular=Texture(set.First("TX07")?.Text),Material=set.First("MNAM")?.Text};
        return result.Diffuse.Length==0&&string.IsNullOrWhiteSpace(result.Material)?null:result;
    }
    /// <summary>The race's default face texture set for a sex (RACE DFTM male, DFTF female).</summary>
    public static Fo4NpcTextureSet? DefaultFaceTextures(Records records,GameRecord race,bool female)=>TextureSet(records.Resolve(race,race.First(female?"DFTF":"DFTM")?.UInt()??0),"race default");
    /// <summary>The race's height for a sex: the first two floats of RACE DATA (male, female). HumanRace has 1 and
    /// 0.98, HumanChildRace 0.825 for both. 1 when the record has no plausible value there.</summary>
    public static float RaceHeight(GameRecord race,bool female)
    {
        var data=race.First("DATA");if(data==null||data.Bytes.Length<8)return 1;
        float height=data.Float(female?4:0);
        return float.IsFinite(height)&&height>=0.2f&&height<=3f?height:1;
    }
    /// <summary>The skin texture set of an addon for a sex (ARMA NAM0 male, NAM1 female): its diffuse, normal and
    /// specular textures, read from the set's material file when it names one in place of textures. Null when the
    /// addon has none.</summary>
    public static Fo4NpcTextureSet? AddonSkinTextures(Records records,GameRecord addon,bool female)=>TextureSet(records.Resolve(addon,addon.First(female?"NAM1":"NAM0")?.UInt()??0),"addon");
    /// <summary>The ARMA records of an armor that fit the race and the addon index: every index-0 addon plus the addons of
    /// <paramref name="addonIndex"/>, or of the lowest other index when none is given.</summary>
    public static IEnumerable<GameRecord> Addons(Records records,GameRecord armor,GameRecord? race,int? addonIndex=null,bool anyRace=false)
    {
        var fitting=records.ArmorAddons(armor,race).Select(a=>a.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int chosen=addonIndex??AddonIndices(armor).Where(i=>i!=0).DefaultIfEmpty(0).Min();int current=0;
        foreach(var field in armor.Fields){
            if(field.Tag=="INDX"&&field.Bytes.Length>=2)current=BitConverter.ToUInt16(field.Bytes);
            else if(field.Tag=="MODL"&&field.Bytes.Length==4){
                var addon=records.Resolve(armor,field.UInt());
                if(addon?.Kind=="ARMA"&&(anyRace||fitting.Contains(addon.Key))&&(current==0||current==chosen))yield return addon;
            }
        }
    }
}
