using System.Text;

namespace FO4Preview;

// Typed views of the Fallout 4 records that decide what an object instance is made of: OMOD (object modification),
// the object template of WEAP / ARMO / NPC_ (OBTE..STOP), MSWP (material swap) and KYWD. Layouts follow the xEdit
// definitions mirrored in engine\FO4_Base_Library\ESP\Canon\Generated\WbSchemaGen_FO4.vb and were checked byte by
// byte against Fallout4.esm (10mm, mod_10mm_Receiver_Standard). Every form reference is stored as a Records key
// ("plugin.esm|00ABCD"), so nothing here depends on load order indices.

/// <summary>OMOD / OBTS property value type (xEdit: Int, Float, Bool, String, "FormID,Int", Enum, "FormID,Float").</summary>
public enum Fo4ValueType:byte{Int=0,Float=1,Bool=2,String=3,FormInt=4,Enum=5,FormFloat=6}

/// <summary>One property of an OMOD or of a template combination: 24 bytes.
/// <c>u8 valueType, 3 unused, u8 function, 3 unused, u16 target, 2 unused, 4 value1, 4 value2, float step</c>.
/// Function is SET 0 / MUL+ADD 1 / ADD 2 for numbers and FormID,Float, SET / AND / OR for bools, SET / REM / ADD for FormID,Int.</summary>
public sealed record Fo4Property(Fo4ValueType ValueType,byte Function,ushort Target,uint Raw1,uint Raw2,float Step,string? FormKey)
{
    public float Float1=>BitConverter.UInt32BitsToSingle(Raw1);
    public float Float2=>BitConverter.UInt32BitsToSingle(Raw2);
    public bool IsForm=>ValueType is Fo4ValueType.FormInt or Fo4ValueType.FormFloat;
    public string FunctionName=>ValueType switch{
        Fo4ValueType.Bool=>Function switch{0=>"SET",1=>"AND",2=>"OR",_=>Function.ToString()},
        Fo4ValueType.FormInt=>Function switch{0=>"SET",1=>"REM",2=>"ADD",_=>Function.ToString()},
        Fo4ValueType.FormFloat=>Function switch{0=>"SET",1=>"MUL+ADD",2=>"ADD",_=>Function.ToString()},
        Fo4ValueType.Enum=>Function==0?"SET":Function.ToString(),
        _=>Function switch{0=>"SET",1=>"MUL+ADD",2=>"ADD",_=>Function.ToString()}};
}

/// <summary>Property target numbers that change what is drawn or which animations play. The number space depends on the
/// form type the OMOD targets. Armor and actor numbers are the engine's own formatter table; the weapon numbers were
/// confirmed by the kind of record their values point at across the whole load order (see --weapon-inspect "stats").</summary>
public static class Fo4PropertyTarget
{
    public const ushort WeaponKeywords=31,WeaponZoomData=67,WeaponColorRemappingIndex=88,WeaponMaterialSwaps=89;
    public const ushort ArmorKeywords=3,ArmorColorRemappingIndex=12,ArmorMaterialSwaps=13;
    public const ushort ActorKeywords=0,ActorColorRemappingIndex=4,ActorMaterialSwaps=5;
    public static ushort? Keywords(string formType)=>formType switch{"WEAP"=>WeaponKeywords,"ARMO"=>ArmorKeywords,"NPC_"=>ActorKeywords,_=>null};
    public static ushort? MaterialSwaps(string formType)=>formType switch{"WEAP"=>WeaponMaterialSwaps,"ARMO"=>ArmorMaterialSwaps,"NPC_"=>ActorMaterialSwaps,_=>null};
    public static ushort? ColorRemappingIndex(string formType)=>formType switch{"WEAP"=>WeaponColorRemappingIndex,"ARMO"=>ArmorColorRemappingIndex,"NPC_"=>ActorColorRemappingIndex,_=>null};
}

/// <summary>An include: another OMOD pulled in by an OMOD or by a template combination. Seven bytes on disk:
/// <c>formid mod, u8, u8 optional, u8 don't use all</c>. The first byte is the attach point index in a template
/// combination and the minimum level in an OMOD. "Don't use all" is CommonLibF4's childrenExclusive: when the
/// included mod is a collection, exactly one of its own includes is used. The game's instance builder (1.10.163 RVA
/// 0x4BAA0) reads the first byte of a nested include as that mod's attach index too, unless the include was drawn
/// from a pick-one collection, in which case it takes the collection's index.</summary>
public sealed record Fo4Include(string ModKey,byte IndexOrLevel,bool Optional,bool DontUseAll);

/// <summary>One object template combination (FULL? OBTF? OBTS). OBTS:
/// <c>u32 includeCount, u32 propertyCount, u8 levelMin, 1 unused, u8 levelMax, 1 unused, s16 parentCombinationIndex,
/// u8 default, u8 keywordCount, formid[keywordCount], u8 minLevelForRanks, u8 altLevelsPerTier, include[7 bytes], property[24 bytes]</c>.</summary>
public sealed class Fo4Combination
{
    public int Index;
    public bool EditorOnlyName,Default;
    public uint NameId;
    public byte LevelMin,LevelMax,MinLevelForRanks,AltLevelsPerTier;
    public short Parent=-1;
    public string[] Keywords=[];
    public Fo4Include[] Includes=[];
    public Fo4Property[] Properties=[];
}

/// <summary>OMOD. DATA:
/// <c>u32 includeCount, u32 propertyCount, u8 bool, u8 bool, char[4] targetFormType, u8 maxRank, u8 levelTierScaledOffset,
/// formid attachPoint, u32 n + formid[n] attachParentSlots, u32 n + 8 bytes[n] items, include[7 bytes], property[24 bytes]</c>.
/// The two bools become bits 0 and 1 of the mod's own flag byte (1.10.163 RVA 0x2F1AF0 copies them from the parsed
/// data to the mod at +0xC6). Bit 1 is what the instance builder tests beside an include's "don't use all" flag
/// (0x4BCD5), so the second bool is read here as <see cref="ChildrenExclusive"/>. That the first record byte is bit 0
/// and the second bit 1 is inferred from their order, not read from the record parser.</summary>
public sealed class Fo4Omod
{
    public GameRecord Record=null!;
    public string Key=>Record.Key;
    public string EditorId=>Record.EditorId;
    /// <summary>The two bools of DATA: the mod's own "optional" and "use one of my includes, not all".</summary>
    public bool Optional,ChildrenExclusive;
    /// <summary>Record flag 0x80 (xEdit: Mod Collection). Such a mod does not occupy its attach point and index when the
    /// game builds an instance (0x4BB71), so a later mod on the same pair is not skipped.</summary>
    public bool Collection=>(Record.Flags&0x80)!=0;
    /// <summary>Game path of the model ("meshes\weapons\..."), or null when the mod has no geometry.</summary>
    public string? Model;
    public string? MaterialSwapKey;
    public float? ColorIndex;
    /// <summary>"WEAP", "ARMO", "NPC_" or "NONE".</summary>
    public string FormType="NONE";
    public byte MaxRank,LevelTierScaledOffset;
    public sbyte Priority;
    /// <summary>The attach point this mod plugs into (KYWD of type Attach Point), or null for a mod collection.</summary>
    public string? AttachPoint;
    /// <summary>Attach points this mod offers to further mods once it is installed.</summary>
    public string[] AttachParentSlots=[];
    public Fo4Include[] Includes=[];
    public Fo4Property[] Properties=[];
    /// <summary>MNAM: mod association keywords (ma_*). The mod fits an object that carries any of them.</summary>
    public string[] TargetKeywords=[];
    /// <summary>FNAM: instantiation filter keywords.</summary>
    public string[] FilterKeywords=[];
    public string? LooseMod;
    /// <summary>Set when the record could not be read; the mod is then unusable.</summary>
    public string? Error;
    /// <summary>Set when the record was read around a defect in it.</summary>
    public string? Note;
    public override string ToString()=>EditorId;
}

public sealed record Fo4Substitution(string Original,string Replacement,float? ColorIndex);
/// <summary>MSWP: repeated BNAM (original material), SNAM (replacement), optional CNAM (float colour remapping index).
/// Paths are relative to Data\Materials and are kept as written; compare them with <see cref="Fo4Records.MaterialKey"/>.</summary>
public sealed class Fo4MaterialSwap
{
    public GameRecord Record=null!;
    public string Key=>Record.Key;
    public string EditorId=>Record.EditorId;
    public List<Fo4Substitution> Substitutions=[];
}

/// <summary>What an object with an object template offers: WEAP, ARMO or NPC_.</summary>
public sealed class Fo4Moddable
{
    public GameRecord Record=null!;
    public string Key=>Record.Key;
    public string EditorId=>Record.EditorId;
    public string FormType=>Record.Kind;
    /// <summary>World model (WEAP MODL; ARMO has none of its own, its geometry comes from ARMA).</summary>
    public string? Model;
    public string? MaterialSwapKey;
    public float? ColorIndex;
    /// <summary>WEAP MOD4: a separate first person model. Vanilla only sets it on a few weapons; when absent the
    /// first person view draws the same assembled weapon.</summary>
    public string? FirstPersonModel;
    public string? FirstPersonMaterialSwapKey;
    public float? FirstPersonColorIndex;
    public string[] AttachParentSlots=[];
    public string[] Keywords=[];
    public string? InstanceNaming,EmbeddedMod,Zoom,Ammo,EquipType;
    public Fo4Combination[] Combinations=[];
    // WEAP DNAM.
    public byte AnimationType;
    public uint WeaponFlags;
    public ushort Capacity;
    public string? Error,Note;
    public Fo4Combination? DefaultCombination=>Combinations.FirstOrDefault(c=>c.Default)??Combinations.FirstOrDefault();
    public override string ToString()=>EditorId;
}

/// <summary>Decoders with a per-load cache. Create one per <see cref="Records"/> revision, or call <see cref="For"/>.</summary>
public sealed class Fo4Records
{
    public Records Records {get;}
    readonly long revision;
    readonly Dictionary<string,Fo4Omod?> omods=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Fo4MaterialSwap?> swaps=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Fo4Moddable?> moddables=new(StringComparer.OrdinalIgnoreCase);
    List<Fo4Omod>? allOmods;
    Dictionary<string,List<Fo4Omod>>? omodsByAttachPoint;
    HashSet<string>? craftable;
    public Fo4Records(Records records){Records=records;revision=records.Revision;}
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Records,Fo4Records> cache=new();
    /// <summary>The decoder for the records as they are now. A reload of the records gives a new one.</summary>
    public static Fo4Records For(Records records)
    {
        lock(cache){
            if(cache.TryGetValue(records,out var known)&&known.revision==records.Revision)return known;
            var fresh=new Fo4Records(records);cache.AddOrUpdate(records,fresh);return fresh;
        }
    }

    public GameRecord? Get(string? key)=>key==null?null:Records.All.GetValueOrDefault(key);
    public string EditorId(string? key)=>Get(key)?.EditorId??key??"";
    static string? Ref(GameRecord owner,uint id)=>id==0?null:owner.Reference(id);
    static string? Ref(GameRecord owner,string tag)=>owner.First(tag) is {Bytes.Length:>=4} f?Ref(owner,f.UInt()):null;
    static string[] Refs(GameRecord owner,string tag)=>owner.All(tag).SelectMany(f=>Enumerable.Range(0,f.Bytes.Length/4).Select(i=>Ref(owner,f.UInt(i*4)))).Where(k=>k!=null).Select(k=>k!).ToArray();

    /// <summary>"meshes\" + the record's model path, lower case with backslashes. Record model paths are relative to
    /// Data\Meshes; a few mods write the "meshes\" prefix anyway, which the game tolerates.</summary>
    public static string? ModelPath(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        string path=value.Trim().Replace('/','\\').TrimStart('\\').ToLowerInvariant();
        while(path.Contains(@"\\"))path=path.Replace(@"\\",@"\");
        return path.StartsWith(@"meshes\",StringComparison.Ordinal)?path:@"meshes\"+path;
    }
    /// <summary>The form the game compares material paths in: lower case, backslashes, no leading "data\" and no
    /// "materials\" prefix. A NIF shader names "Materials\Weapons\X.BGSM" or "weapons/x.bgsm"; an MSWP names
    /// "Weapons\X.BGSM". All three give "weapons\x.bgsm".</summary>
    public static string MaterialKey(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return "";
        string path=value.Trim().Replace('/','\\').ToLowerInvariant();
        while(path.Contains(@"\\"))path=path.Replace(@"\\",@"\");
        path=path.TrimStart('\\');
        int at=path.IndexOf(@"materials\",StringComparison.Ordinal);
        if(at==0||at>0&&path[at-1]=='\\')path=path[(at+10)..];
        return path;
    }
    /// <summary>Game path of a material named by an MSWP or a NIF: "materials\weapons\x.bgsm".</summary>
    public static string MaterialPath(string? value){string key=MaterialKey(value);return key.Length==0?"":@"materials\"+key;}

    public string? Name(GameRecord? record)
    {
        if(record==null)return null;
        try{return Records.FullName(record);}catch(Exception){return null;}
    }
    public string? Name(string? key)=>Name(Get(key));
    /// <summary>KYWD TNAM: 2 is Attach Point, 5 Mod Association, 4 Instantiation Filter, 7 Anim Archetype, 13 Anim Flavor.</summary>
    public int KeywordType(string? key)=>Get(key) is {Kind:"KYWD"} k&&k.First("TNAM") is {Bytes.Length:>=4} f?(int)f.UInt():-1;

    static Fo4Property[] ReadProperties(GameRecord owner,byte[] b,ref int p,int count)
    {
        var result=new Fo4Property[count];
        for(int i=0;i<count;i++,p+=24){
            if(p+24>b.Length)throw new InvalidDataException("Property array runs past the end of the subrecord");
            var type=(Fo4ValueType)b[p];uint v1=BitConverter.ToUInt32(b,p+12);
            result[i]=new(type,b[p+4],BitConverter.ToUInt16(b,p+8),v1,BitConverter.ToUInt32(b,p+16),BitConverter.ToSingle(b,p+20),
                type is Fo4ValueType.FormInt or Fo4ValueType.FormFloat?Ref(owner,v1):null);
        }
        return result;
    }
    /// <summary>A few mod-made records declare one include or property more or fewer than their bytes hold (M14.esp's
    /// m14AssaultRifle says 7 includes and stores 6). When the declared counts do not fill the rest of the subrecord
    /// exactly and another split does, the split that fits is used and the mismatch is returned as a note.</summary>
    static string? FitCounts(int remaining,ref int includes,ref int properties)
    {
        if(includes<0||properties<0)throw new InvalidDataException("Negative count");
        if((long)includes*7+(long)properties*24==remaining)return null;
        string declared=$"declares {includes} includes and {properties} properties, which is not the {remaining} bytes stored";
        int fitIncludes=remaining-properties*24;
        if(fitIncludes>=0&&fitIncludes%7==0){includes=fitIncludes/7;return declared;}
        int fitProperties=remaining-includes*7;
        if(fitProperties>=0&&fitProperties%24==0){properties=fitProperties/24;return declared;}
        throw new InvalidDataException(declared);
    }
    static Fo4Include[] ReadIncludes(GameRecord owner,byte[] b,ref int p,int count)
    {
        var result=new List<Fo4Include>(count);
        for(int i=0;i<count;i++,p+=7){
            if(p+7>b.Length)throw new InvalidDataException("Include array runs past the end of the subrecord");
            if(Ref(owner,BitConverter.ToUInt32(b,p)) is {} key)result.Add(new(key,b[p+4],b[p+5]!=0,b[p+6]!=0));
        }
        return result.ToArray();
    }

    public Fo4Omod? Omod(string? key)
    {
        if(key==null)return null;
        lock(omods){
            if(omods.TryGetValue(key,out var known))return known;
            return omods[key]=Get(key) is {Kind:"OMOD"} record?ParseOmod(record):null;
        }
    }
    Fo4Omod ParseOmod(GameRecord r)
    {
        var mod=new Fo4Omod{Record=r,Model=ModelPath(r.First("MODL")?.Text),MaterialSwapKey=Ref(r,"MODS"),
            ColorIndex=r.First("MODC") is {Bytes.Length:>=4} c?c.Float():null,TargetKeywords=Refs(r,"MNAM"),FilterKeywords=Refs(r,"FNAM"),LooseMod=Ref(r,"LNAM"),
            Priority=r.First("NAM1") is {Bytes.Length:>=1} n?(sbyte)n.Bytes[0]:(sbyte)0};
        var data=r.First("DATA")?.Bytes;
        if(data==null){mod.Error="no DATA";return mod;}
        try{
            if(data.Length<24)throw new InvalidDataException("DATA is shorter than its fixed part");
            int includes=BitConverter.ToInt32(data,0),properties=BitConverter.ToInt32(data,4),p=10;
            mod.Optional=data[8]!=0;mod.ChildrenExclusive=data[9]!=0;
            mod.FormType=BitConverter.ToUInt32(data,p)==0?"NONE":Encoding.ASCII.GetString(data,p,4);p+=4;
            mod.MaxRank=data[p++];mod.LevelTierScaledOffset=data[p++];
            mod.AttachPoint=Ref(r,BitConverter.ToUInt32(data,p));p+=4;
            int slots=BitConverter.ToInt32(data,p);p+=4;
            if(slots<0||p+(long)slots*4>data.Length)throw new InvalidDataException("Attach parent slot count is out of range");
            mod.AttachParentSlots=Enumerable.Range(0,slots).Select(i=>Ref(r,BitConverter.ToUInt32(data,p+i*4))).Where(k=>k!=null).Select(k=>k!).ToArray();p+=slots*4;
            int items=BitConverter.ToInt32(data,p);p+=4;
            if(items<0||p+(long)items*8>data.Length)throw new InvalidDataException("Item count is out of range");
            p+=items*8;
            mod.Note=FitCounts(data.Length-p,ref includes,ref properties);
            mod.Includes=ReadIncludes(r,data,ref p,includes);
            mod.Properties=ReadProperties(r,data,ref p,properties);
        }catch(Exception ex) when(ex is InvalidDataException or ArgumentException or IndexOutOfRangeException){mod.Error=ex.Message;}
        return mod;
    }

    public Fo4MaterialSwap? MaterialSwap(string? key)
    {
        if(key==null)return null;
        lock(swaps){
            if(swaps.TryGetValue(key,out var known))return known;
            if(Get(key) is not {Kind:"MSWP"} r)return swaps[key]=null;
            var swap=new Fo4MaterialSwap{Record=r};string? original=null,replacement=null;float? color=null;bool open=false;
            void Close(){if(open&&original!=null)swap.Substitutions.Add(new(original,replacement??"",color));original=replacement=null;color=null;open=false;}
            foreach(var f in r.Fields){
                // A substitution starts at BNAM. The record-level FNAM (tree folder) comes before the first one.
                if(f.Tag=="BNAM"){Close();original=f.Text;open=true;}
                else if(f.Tag=="SNAM"&&open)replacement=f.Text;
                else if(f.Tag=="CNAM"&&open&&f.Bytes.Length>=4)color=f.Float();
            }
            Close();
            return swaps[key]=swap;
        }
    }

    /// <summary>The moddable view of a WEAP, ARMO or NPC_ record.</summary>
    public Fo4Moddable? Moddable(string? key)
    {
        if(key==null)return null;
        lock(moddables){
            if(moddables.TryGetValue(key,out var known))return known;
            return moddables[key]=Get(key) is {Kind:"WEAP" or "ARMO" or "NPC_"} record?ParseModdable(record):null;
        }
    }
    public Fo4Moddable? Moddable(GameRecord record)=>Moddable(record.Key);
    Fo4Moddable ParseModdable(GameRecord r)
    {
        var m=new Fo4Moddable{Record=r,AttachParentSlots=Refs(r,"APPR"),Keywords=Refs(r,"KWDA"),InstanceNaming=Ref(r,"INRD")};
        var combos=new List<Fo4Combination>();bool inside=false,editorOnly=false;uint name=0;
        try{
            foreach(var f in r.Fields){
                if(f.Tag=="OBTE"){inside=true;continue;}
                if(f.Tag=="STOP"){inside=false;continue;}
                if(!inside)continue;
                if(f.Tag=="OBTF")editorOnly=true;
                else if(f.Tag=="FULL")name=f.UInt();
                else if(f.Tag=="OBTS"){
                    var b=f.Bytes;if(b.Length<18)throw new InvalidDataException("OBTS is shorter than its fixed part");
                    var c=new Fo4Combination{Index=combos.Count,EditorOnlyName=editorOnly,NameId=name,LevelMin=b[8],LevelMax=b[10],Parent=BitConverter.ToInt16(b,12),Default=b[14]!=0};
                    int includes=BitConverter.ToInt32(b,0),properties=BitConverter.ToInt32(b,4),keywords=b[15],p=16;
                    if(p+keywords*4+2>b.Length)throw new InvalidDataException("OBTS counts are out of range");
                    c.Keywords=Enumerable.Range(0,keywords).Select(i=>Ref(r,BitConverter.ToUInt32(b,p+i*4))).Where(k=>k!=null).Select(k=>k!).ToArray();p+=keywords*4;
                    c.MinLevelForRanks=b[p++];c.AltLevelsPerTier=b[p++];
                    if(FitCounts(b.Length-p,ref includes,ref properties) is {} note)m.Note=$"combination {combos.Count} {note}";
                    c.Includes=ReadIncludes(r,b,ref p,includes);c.Properties=ReadProperties(r,b,ref p,properties);
                    combos.Add(c);editorOnly=false;name=0;
                }
            }
        }catch(Exception ex) when(ex is InvalidDataException or ArgumentException or IndexOutOfRangeException){m.Error=ex.Message;}
        m.Combinations=combos.ToArray();
        if(r.Kind=="WEAP"){
            // The first MODL of a WEAP is its world model. MOD4 is the optional first person model.
            m.Model=ModelPath(r.First("MODL")?.Text);m.MaterialSwapKey=Ref(r,"MODS");m.ColorIndex=r.First("MODC") is {Bytes.Length:>=4} c?c.Float():null;
            m.FirstPersonModel=ModelPath(r.First("MOD4")?.Text);m.FirstPersonMaterialSwapKey=Ref(r,"MO4S");m.FirstPersonColorIndex=r.First("MO4C") is {Bytes.Length:>=4} c4?c4.Float():null;
            m.EmbeddedMod=Ref(r,"NNAM");m.Zoom=Ref(r,"WZMD");m.EquipType=Ref(r,"ETYP");
            if(r.First("DNAM") is {Bytes.Length:>=55} d){m.Ammo=Ref(r,d.UInt(0));m.WeaponFlags=d.UInt(48);m.Capacity=BitConverter.ToUInt16(d.Bytes,52);m.AnimationType=d.Bytes[54];}
        }
        return m;
    }

    public IReadOnlyList<Fo4Omod> AllOmods
    {
        get{
            lock(omods){
                return allOmods??=Records.All.Values.Where(r=>r.Kind=="OMOD").Select(r=>Omod(r.Key)!).OrderBy(o=>o.EditorId,StringComparer.OrdinalIgnoreCase).ToList();
            }
        }
    }
    /// <summary>Every OMOD that plugs into the attach point, in EditorID order.</summary>
    public IReadOnlyList<Fo4Omod> OmodsFor(string attachPoint)
    {
        var all=AllOmods;
        lock(omods){
            omodsByAttachPoint??=all.Where(o=>o.AttachPoint!=null).GroupBy(o=>o.AttachPoint!,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.ToList(),StringComparer.OrdinalIgnoreCase);
            return omodsByAttachPoint.TryGetValue(attachPoint,out var list)?list:[];
        }
    }
    /// <summary>True when a COBJ creates the mod (CNAM), so it can be built at a workbench.</summary>
    public bool Craftable(string omodKey)
    {
        lock(omods){
            craftable??=Records.All.Values.Where(r=>r.Kind=="COBJ").Select(r=>Ref(r,"CNAM")).Where(k=>k!=null).Select(k=>k!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return craftable.Contains(omodKey);
        }
    }
    /// <summary>Weapon animation type names by DNAM value (xEdit).</summary>
    public static string AnimationTypeName(byte type)=>type switch{0=>"HandToHandMelee",1=>"OneHandSword",2=>"OneHandDagger",3=>"OneHandAxe",4=>"OneHandMace",5=>"TwoHandSword",6=>"TwoHandAxe",7=>"Bow",8=>"Staff",9=>"Gun",10=>"Grenade",11=>"Mine",_=>type.ToString()};
}
