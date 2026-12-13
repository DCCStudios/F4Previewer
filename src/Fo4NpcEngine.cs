using System.Diagnostics;
using FO4_Base_Library;
using Canon=FO4_Base_Library.Canon;

namespace FO4Preview;

// The engine's own record model (PluginManager and the xEdit-derived Canon views), loaded beside the app's Records
// for what an NPC's look needs. The engine's face code (FaceTintInputBuilder, FaceTintPaletteResolver,
// LmHairColorLutLoader, OutfitResolver, CanonInterpretacion's head part rule) takes this model and nothing else, and
// its record layouts are generated from xEdit's definitions, so the look resolver reads records through it instead of
// decoding NPC_ and RACE a second time by hand. The app's Records stays the source for lists and pickers.
//
// Cost on the 1,095 plugin MagnumOpus order: see --npc-inspect, which prints the load time. The load is lazy (the first
// NPC resolved pays it) and kept until the app's Records loads again.
public sealed class Fo4NpcEngine
{
    /// <summary>Record kinds the look resolver reads. NPC_ and LVLN for the template chain, RACE, HDPT, TXST and CLFM
    /// for the head, OTFT, LVLI, ARMO, ARMA and FLST for skin and outfit, KYWD and MSWP because the engine's outfit and
    /// equipment resolvers look them up.</summary>
    public static readonly HashSet<string> Signatures=new(StringComparer.Ordinal){"NPC_","LVLN","RACE","HDPT","TXST","CLFM","OTFT","LVLI","ARMO","ARMA","FLST","KYWD","MSWP","OMOD"};
    public PluginManager Plugins{get;}=new();
    public double LoadSeconds{get;private set;}
    public int PluginCount=>Plugins.LoadedPluginCount;
    public List<string> Notes{get;}=[];
    public long RecordsRevision{get;private set;}

    /// <summary>Loads the plugins in the order given (lowest priority first). Paths may sit in different folders, as
    /// under Mod Organizer 2. A plugin with no file (read from an archive by the app) is left out and noted.</summary>
    public static Fo4NpcEngine Load(IReadOnlyList<(string Name,string Path)> plugins,long recordsRevision=0)
    {
        var engine=new Fo4NpcEngine{RecordsRevision=recordsRevision};var watch=Stopwatch.StartNew();
        var paths=new List<string>();
        foreach(var (name,path) in plugins){
            if(path.Length>0&&File.Exists(path))paths.Add(Path.GetFullPath(path));else engine.Notes.Add($"{name} has no file on disk and is not read by the look resolver.");
        }
        // LoadAllPlugins joins each name to the Data path; a rooted name comes through Path.Combine unchanged, which is
        // how plugins from many mod folders load in one order.
        engine.Plugins.LoadAllPlugins("",paths,null,Signatures);
        foreach(string excluded in engine.Plugins.LastExcludedForMissingMasters)engine.Notes.Add($"{excluded} is not loaded: a master it needs is missing (the game would not load it either).");
        engine.LoadSeconds=watch.Elapsed.TotalSeconds;
        return engine;
    }
    /// <summary>The engine's load order FormID of an app record, or 0 when its plugin did not load here.</summary>
    public uint FormId(GameRecord record)=>FormId(record.Key);
    public uint FormId(string key)
    {
        int bar=key.IndexOf('|');if(bar<=0)return 0;
        return uint.TryParse(key.AsSpan(bar+1),System.Globalization.NumberStyles.HexNumber,null,out uint id)?Plugins.GlobalFormIDFromObjectID(PluginName(key[..bar]),id):0;
    }
    // Records keys carry the plugin name in lower case; the engine indexes by file name without regard to case.
    static string PluginName(string lower)=>lower;
    /// <summary>The app's key ("plugin.esm|00ABCD") of an engine FormID: the plugin that owns the slot and the object id.</summary>
    public string Key(uint formId)
    {
        if(formId==0)return "";
        string owner=Plugins.GetOriginatingPluginName(formId);
        uint local=(formId>>24)==0xFE?formId&0xFFF:formId&0xFFFFFF;
        return owner.Length==0?$"?|{formId:X8}":$"{owner.ToLowerInvariant()}|{local:X6}";
    }
    public PluginRecord? Record(uint formId)=>formId==0?null:Plugins.GetRecord(formId);
    public PluginRecord? Record(uint formId,string signature)=>Record(formId) is {} r&&r.Header.Signature==signature?r:null;
    public string EditorId(uint formId)=>Record(formId)?.EditorID is {Length:>0} id?id:formId==0?"":$"{formId:X8}";
    public Canon.INpc? Npc(uint formId)=>Record(formId,"NPC_") is {} r?Canon.CanonRecords.Npc(r,Plugins):null;
    public Canon.RaceFO4? Race(uint formId)=>Record(formId,"RACE") is {} r?Canon.CanonRecords.Race(r,Plugins) as Canon.RaceFO4:null;
    public Canon.IHdpt? HeadPart(uint formId)=>Record(formId,"HDPT") is {} r?Canon.CanonRecords.Hdpt(r,Plugins):null;
    public Canon.ITxst? TextureSet(uint formId)=>Record(formId,"TXST") is {} r?Canon.CanonRecords.Txst(r,Plugins):null;
    public Canon.IClfm? Color(uint formId)=>Record(formId,"CLFM") is {} r?Canon.CanonRecords.Clfm(r,Plugins):null;
    public Canon.IArmo? Armor(uint formId)=>Record(formId,"ARMO") is {} r?Canon.CanonRecords.Armo(r,Plugins):null;
}
