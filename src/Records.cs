using System.IO.Compression;
using System.Text;

namespace FO4Preview;

public sealed record Field(string Tag, byte[] Bytes)
{
    public string Text => Encoding.UTF8.GetString(Bytes).TrimEnd('\0');
    public uint UInt(int offset=0) => Bytes.Length>=offset+4 ? BitConverter.ToUInt32(Bytes,offset) : 0;
    public float Float(int offset=0) => Bytes.Length>=offset+4 ? BitConverter.ToSingle(Bytes,offset) : 0;
}
public sealed class GameRecord
{
    public string Kind="", Plugin="", Key="";
    public uint Id, Flags;
    public List<string> Masters=[];
    // Subrecords are split out the first time they are asked for. A 1,000 plugin load order keeps a quarter of a
    // million records and reads the fields of a few thousand, so splitting (and inflating) all of them up front
    // was most of the load's memory.
    volatile List<Field>? fields;
    ReadOnlyMemory<byte> raw;
    public List<Field> Fields
    {
        get{
            var known=fields;if(known!=null)return known;
            // Builds run on several threads and share records, so the first split is done under a lock.
            lock(this){if(fields==null){var list=Records.Decode(this,raw);raw=default;fields=list;}return fields;}
        }
        set{lock(this){fields=value;raw=default;}}
    }
    /// <summary>Why the subrecords of a compressed record could not be read, or null.</summary>
    public string? DecodeError {get;internal set;}
    internal void Defer(ReadOnlyMemory<byte> payload){lock(this){raw=payload;fields=null;}}
    internal void Decoded(List<Field> list){lock(this){fields=list;raw=default;}}
    public string EditorId => First("EDID")?.Text ?? Key;
    public Field? First(string tag) => Fields.FirstOrDefault(x=>x.Tag==tag);
    public IEnumerable<Field> All(string tag) => Fields.Where(x=>x.Tag==tag);
    public uint Slots => First("BOD2")?.UInt() ?? First("BODT")?.UInt() ?? 0;
    public string Reference(uint id) => $"{((id>>24)<Masters.Count?Masters[(int)(id>>24)]:Plugin).ToLowerInvariant()}|{id & 0xFFFFFF:X6}";
    public override string ToString() => $"{EditorId}  [{Plugin}]";
}
public sealed class Records
{
    public Dictionary<string,GameRecord> All {get;}=new(StringComparer.OrdinalIgnoreCase);
    public List<string> Diagnostics {get;}=[];
    // Bumped by every Load, so caches built from the records know when to rebuild.
    public long Revision {get;private set;}
    /// <summary>The plugins of the last load in load order, lowest priority first, with the file each was read from
    /// (empty for a plugin read out of an archive). The NPC look resolver gives these to the engine's plugin reader.</summary>
    public List<(string Name,string Path)> LoadedPlugins {get;}=[];
    public IEnumerable<GameRecord> Of(string kind) => All.Values.Where(x=>x.Kind==kind).OrderBy(x=>x.EditorId);
    public GameRecord? Resolve(GameRecord owner,uint id) => id==0?null:All.GetValueOrDefault(owner.Reference(id));
    public GameRecord? Resolve(string plugin,uint id) => All.GetValueOrDefault($"{plugin.ToLowerInvariant()}|{id & 0xffffff:X6}");
    public void Load(Assets assets, string? pluginsFile)
    {
        All.Clear(); Diagnostics.Clear(); Revision++; localized.Clear(); strings.Clear(); stringsAssets=assets;
        LoadedPlugins.Clear();
        var names=assets.Paths.Where(p=>!p.Contains('\\') && Path.GetExtension(p).ToLowerInvariant() is ".esm" or ".esp" or ".esl").ToList();
        var order=new List<string>();
        if(!string.IsNullOrEmpty(pluginsFile) && File.Exists(pluginsFile))
        {
            order.AddRange(new[]{"Fallout4.esm","DLCRobot.esm","DLCworkshop01.esm","DLCCoast.esm","DLCworkshop02.esm","DLCworkshop03.esm","DLCNukaWorld.esm","DLCUltraHighResolution.esm"}.Where(n=>names.Contains(n,StringComparer.OrdinalIgnoreCase)));
            order.AddRange(ImplicitPlugins.Read(assets.Roots));
            order.AddRange(File.ReadLines(pluginsFile).Select(l=>l.Trim()).Where(l=>l.StartsWith('*')).Select(l=>l[1..].Trim()));
        }
        else {
            // A small loose mod fixture has no profile. Dependency ordering is read from TES4.
            var pending=names.ToHashSet(StringComparer.OrdinalIgnoreCase);
            void Visit(string n,HashSet<string> chain) {
                if(!pending.Contains(n))return;
                if(!chain.Add(n))throw new InvalidDataException("Cyclic plugin masters: "+n);
                var data=assets.Read(n);var header=Parse(data,n).FirstOrDefault(r=>r.Kind=="TES4");
                foreach(var m in header?.All("MAST") ?? []) {if(pending.Contains(m.Text))Visit(m.Text,chain);else if(!order.Contains(m.Text,StringComparer.OrdinalIgnoreCase))Diagnostics.Add($"{n}: missing master {m.Text}");}
                chain.Remove(n);pending.Remove(n);order.Add(n);
            }
            foreach(var name in names.OrderBy(n=>n,StringComparer.OrdinalIgnoreCase))Visit(name,new(StringComparer.OrdinalIgnoreCase));
        }
        if(!string.IsNullOrEmpty(pluginsFile)&&File.Exists(pluginsFile))assets.ApplyArchiveLoadOrder(order.Distinct(StringComparer.OrdinalIgnoreCase).Where(assets.Exists),pluginsFile);
        foreach(var name in order.Distinct(StringComparer.OrdinalIgnoreCase)) {
            if(!assets.Exists(name)) {Diagnostics.Add("Active plugin is missing: "+name);continue;}
            // A plugin on disk is streamed so its unused groups are never read. Anything else is read whole.
            string source=assets.Source(name);
            LoadedPlugins.Add((name,Path.IsPathRooted(source)&&File.Exists(source)?source:""));
            try {Merge(Path.IsPathRooted(source)&&File.Exists(source)?ParseFile(source,name):Parse(assets.Read(name),name),name);}
            catch(Exception ex) {Diagnostics.Add(name+": "+ex.Message);}
        }
    }
    /// <summary>Loads plugins from disk in the order given (lowest priority first), with no dependence on what is mounted.
    /// <paramref name="strings"/> is only used to look up localized names. Plugins are parsed in parallel and merged in order.</summary>
    public void LoadPlugins(IReadOnlyList<(string Name,string Path)> plugins,Assets? strings=null)
    {
        All.Clear(); Diagnostics.Clear(); Revision++; localized.Clear(); this.strings.Clear(); stringsAssets=strings;
        LoadedPlugins.Clear();
        var parsed=new List<GameRecord>?[plugins.Count];var errors=new string?[plugins.Count];
        Parallel.For(0,plugins.Count,i=>{
            try{parsed[i]=ParseFile(plugins[i].Path,plugins[i].Name);}catch(Exception ex){errors[i]=plugins[i].Name+": "+ex.Message;}
        });
        for(int i=0;i<plugins.Count;i++){
            if(errors[i]!=null)Diagnostics.Add(errors[i]!);
            if(parsed[i]!=null)LoadedPlugins.Add(plugins[i]);
            if(parsed[i]!=null)Merge(parsed[i]!,plugins[i].Name);
            parsed[i]=null;
        }
    }
    void Merge(List<GameRecord> records,string name)
    {
        foreach(var r in records) {if(r.Kind=="TES4"){if((r.Flags&0x80)!=0)localized.Add(name);continue;} if((r.Flags&0x20)!=0)All.Remove(r.Key); else All[r.Key]=r;}
    }
    readonly HashSet<string> localized=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Dictionary<uint,string>?> strings=new(StringComparer.OrdinalIgnoreCase);
    Assets? stringsAssets;
    /// <summary>The record's FULL name. A localized plugin (TES4 flag 0x80) stores a string ID, looked up in
    /// Strings\&lt;plugin&gt;_english.strings.</summary>
    public string? FullName(GameRecord r)
    {
        if(r.First("FULL") is not {} full)return null;
        if(!localized.Contains(r.Plugin))return full.Text;
        if(full.Bytes.Length!=4)return full.Text;
        var table=StringsFor(r.Plugin);
        return table!=null&&table.TryGetValue(full.UInt(),out var text)?text:null;
    }
    Dictionary<uint,string>? StringsFor(string plugin)
    {
        lock(strings)return StringsLocked(plugin);
    }
    Dictionary<uint,string>? StringsLocked(string plugin)
    {
        if(strings.TryGetValue(plugin,out var known))return known;
        Dictionary<uint,string>? table=null;
        // Fallout 4 names its English tables _en; Skyrim used _english.
        string stem=$@"strings\{Path.GetFileNameWithoutExtension(plugin)}_";
        string path=stringsAssets!=null&&stringsAssets.Exists(stem+"en.strings")?stem+"en.strings":stem+"english.strings";
        try{
            if(stringsAssets!=null&&stringsAssets.Exists(path)){
                var b=stringsAssets.Read(path);int count=BitConverter.ToInt32(b,0),data=8+count*8;table=new(count);
                for(int i=0;i<count;i++){
                    uint id=BitConverter.ToUInt32(b,8+i*8);int at=data+BitConverter.ToInt32(b,12+i*8);
                    if(at<data||at>=b.Length)continue;int end=Array.IndexOf(b,(byte)0,at);if(end<0)end=b.Length;
                    table[id]=Encoding.UTF8.GetString(b,at,end-at);
                }
            }
        }catch(Exception ex){Diagnostics.Add(path+": "+ex.Message);table=null;}
        return strings[plugin]=table;
    }
    // Record kinds kept in memory. Everything else is skipped, and a top-level group of another kind is not even walked.
    static readonly HashSet<string> Kinds=new(StringComparer.Ordinal){"TES4","RACE","HDPT","ARMO","ARMA","WEAP","SPEL","MGEF","PROJ","ARTO","TXST","FLST","EXPL","ADDN","IPCT","IPDS","MATT","HAZD","EFSH","CLFM","RFCT","ACTI","SOUN","SNDR","SNCT","SOPM",
        // Fallout 4: weapon assembly (object mods, attach-point keywords, material swaps), actors and their subgraphs.
        "OMOD","KYWD","MSWP","AMMO","MISC","COBJ","NPC_","OTFT","LVLI","INNR","AACT","TRNS","ZOOM","AMDL","STAG",
        // Game lighting: weathers, the climates that list them and their imagespaces.
        "WTHR","CLMT","IMGS"};
    static readonly Dictionary<uint,string> KindTags=Kinds.ToDictionary(k=>BitConverter.ToUInt32(Encoding.ASCII.GetBytes(k)),k=>k);
    const uint GrupTag=0x50555247;
    // One string per distinct subrecord tag instead of one per field: a full load order holds millions of fields.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<uint,string> fieldTags=new();
    static string FieldTag(uint tag)=>fieldTags.GetOrAdd(tag,static v=>Encoding.ASCII.GetString(BitConverter.GetBytes(v)));
    public static List<GameRecord> Parse(byte[] bytes,string plugin)
    {
        List<GameRecord> records=[];List<string> masters=[];
        Walk(bytes,0,bytes.Length,true,false,plugin,records,ref masters);return records;
    }
    /// <summary>Reads a plugin from disk without loading it whole: a top-level group whose kind is not kept (cells,
    /// worldspaces, dialogue, quests) is seeked past, so Fallout4.esm costs its kept groups, not its 330 MB.</summary>
    public static List<GameRecord> ParseFile(string path,string plugin)
    {
        List<GameRecord> records=[];List<string> masters=[];
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,1<<16,FileOptions.SequentialScan);
        long length=stream.Length;byte[] header=new byte[24];
        while(stream.Position<length){
            long at=stream.Position;
            if(length-at<24)throw new InvalidDataException("Truncated record header");
            stream.ReadExactly(header);
            uint tag=BitConverter.ToUInt32(header,0),size=BitConverter.ToUInt32(header,4);
            long total=tag==GrupTag?size:24L+size;
            if(total<24||at+total>length)throw new InvalidDataException(tag==GrupTag?"Invalid GRUP size":"Invalid record size");
            bool keep=tag==GrupTag?BitConverter.ToInt32(header,12)!=0||KindTags.ContainsKey(BitConverter.ToUInt32(header,8)):KindTags.ContainsKey(tag);
            if(!keep){stream.Position=at+total;continue;}
            if(total>int.MaxValue)throw new InvalidDataException("Group exceeds 2 GB");
            byte[] block=new byte[total];header.CopyTo(block,0);stream.ReadExactly(block,24,(int)total-24);
            Walk(block,0,block.Length,true,true,plugin,records,ref masters);
        }
        return records;
    }
    /// <summary>Walks the subrecords of a record payload, adding them to <paramref name="into"/> when it is given.
    /// Throws on a malformed payload.</summary>
    static void Split(ReadOnlySpan<byte> payload,List<Field>? into)
    {
        int p=0,extended=0;
        while(p<payload.Length) {
            if(payload.Length-p<6)throw new InvalidDataException("Truncated subrecord");
            uint st=BitConverter.ToUInt32(payload[p..]);int len=BitConverter.ToUInt16(payload[(p+4)..]);p+=6;
            if(st==0x58585858) {if(len!=4 || p+4>payload.Length)throw new InvalidDataException("Invalid XXXX");extended=checked((int)BitConverter.ToUInt32(payload[p..]));p+=4;continue;}
            if(extended>0) {len=extended;extended=0;}
            if((long)p+len>payload.Length)throw new InvalidDataException("Invalid subrecord length");
            into?.Add(new(FieldTag(st),payload.Slice(p,len).ToArray()));p+=len;
        }
    }
    /// <summary>Splits a record's bytes into subrecords, inflating a compressed record first. An uncompressed payload
    /// was checked when the plugin was read; a compressed one that is damaged gives no fields and sets DecodeError.</summary>
    internal static List<Field> Decode(GameRecord record,ReadOnlyMemory<byte> raw)
    {
        List<Field> list=[];
        if(raw.IsEmpty)return list;
        try{
            if((record.Flags&0x40000)!=0) {
                uint expanded=BitConverter.ToUInt32(raw.Span);byte[] inflated=new byte[expanded];
                using var source=new MemoryStream(raw[4..].ToArray());using var z=new ZLibStream(source,CompressionMode.Decompress);
                int got=z.ReadAtLeast(inflated,inflated.Length,false);
                if(got!=expanded||z.ReadByte()>=0)throw new InvalidDataException("Compressed record size mismatch");
                Split(inflated,list);
            }
            else Split(raw.Span,list);
        }catch(Exception ex) when(ex is InvalidDataException or OverflowException){record.DecodeError=ex.Message;list.Clear();}
        return list;
    }
    static void Walk(byte[] bytes,int start,int end,bool top,bool share,string plugin,List<GameRecord> records,ref List<string> masters)
    {
        int pos=start;
        while(pos<end) {
            if(end-pos<24)throw new InvalidDataException("Truncated record header");
            uint tagValue=BitConverter.ToUInt32(bytes,pos),size=BitConverter.ToUInt32(bytes,pos+4);
            if(tagValue==GrupTag) {
                if(size<24 || (long)pos+size>end)throw new InvalidDataException("Invalid GRUP size");
                // A top-level group (type 0) is labelled with the one record kind it holds.
                if(!top||BitConverter.ToInt32(bytes,pos+12)!=0||KindTags.ContainsKey(BitConverter.ToUInt32(bytes,pos+8)))Walk(bytes,pos+24,pos+(int)size,false,share,plugin,records,ref masters);
                pos+=(int)size;continue;
            }
            if((long)pos+24+size>end)throw new InvalidDataException("Invalid record size");
            if(!KindTags.TryGetValue(tagValue,out var tag)){pos+=24+(int)size;continue;}
            uint flags=BitConverter.ToUInt32(bytes,pos+8),id=BitConverter.ToUInt32(bytes,pos+12);
            var r=new GameRecord {Kind=tag,Plugin=plugin,Id=id,Flags=flags,Masters=masters};
            // The record keeps a view of its bytes. When the buffer is the whole plugin the bytes are copied, so the
            // skipped groups can be freed; a buffer that is one kept group is shared as it is.
            ReadOnlyMemory<byte> payload=share?bytes.AsMemory(pos+24,(int)size):bytes.AsSpan(pos+24,(int)size).ToArray();
            if((flags&0x40000)!=0) {
                if(size<4)throw new InvalidDataException("Truncated compressed record");
                if(BitConverter.ToUInt32(bytes,pos+24)>256*1024*1024)throw new InvalidDataException("Record exceeds decompression limit");
            }
            else Split(payload.Span,null);
            if(tag=="TES4")r.Decoded(Decode(r,payload));else r.Defer(payload);
            if(tag=="TES4") {masters=r.All("MAST").Select(f=>f.Text).ToList();r.Masters=masters;}
            r.Key=r.Reference(id);records.Add(r);pos+=24+(int)size;
        }
    }
    public IEnumerable<GameRecord> DefaultHeadParts(GameRecord? race,bool female)
    {
        if(race==null)yield break;
        int gender=-1;
        foreach(var field in race.Fields){
            if(field.Tag=="MNAM")gender=0;
            else if(field.Tag=="FNAM")gender=1;
            else if(field.Tag=="HEAD"&&gender==(female?1:0)){
                var part=Resolve(race,field.UInt());if(part?.Kind=="HDPT")yield return part;
            }
        }
    }    public IEnumerable<GameRecord> HeadParts(GameRecord? race,bool female)
    {
        foreach(var hd in Of("HDPT")) {
            var flags=hd.First("DATA")?.Bytes.FirstOrDefault() ?? 0;
            if((flags&8)!=0)continue; // Extra parts are expanded from their owning head part.
            if((flags&6)!=0 && (flags&(female?4:2))==0)continue;
            var valid=Resolve(hd,hd.First("RNAM")?.UInt() ?? 0);
            if(race!=null && valid!=null && !valid.All("LNAM").Any(f=>valid.Reference(f.UInt())==race.Key))continue;
            yield return hd;
        }
    }
    public IEnumerable<GameRecord> ArmorAddons(GameRecord armor,GameRecord? race)
    {
        foreach(var f in armor.All("MODL")) {
            if(f.Bytes.Length!=4)continue;
            var addon=Resolve(armor,f.UInt());if(addon?.Kind!="ARMA")continue;
            var supported=addon.All("MODL").Where(a=>a.Bytes.Length==4).Select(a=>addon.Reference(a.UInt())).Append(addon.Reference(addon.First("RNAM")?.UInt() ?? 0));
            if(race!=null && !supported.Contains(race.Key,StringComparer.OrdinalIgnoreCase)) {
                var parent=Resolve(race,race.First("RNAM")?.UInt() ?? 0);
                if(parent==null || !supported.Contains(parent.Key,StringComparer.OrdinalIgnoreCase))continue;
            }
            yield return addon;
        }
    }
    public IEnumerable<string> ArmorModels(GameRecord armor,GameRecord? race,bool female,uint hiddenSlots=0)
    {
        foreach(var addon in ArmorAddons(armor,race)){
            if((addon.Slots&hiddenSlots)!=0)continue;
            var model=addon.First(female?"MOD3":"MOD2")?.Text;
            if(!string.IsNullOrWhiteSpace(model))yield return ProjectileVisuals.ModelPath(model);
        }
    }
    public IEnumerable<GameRecord> HeadPartRecords(IEnumerable<GameRecord> selected)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<GameRecord> Expand(GameRecord head){
            if(!seen.Add(head.Key))yield break;
            yield return head;
            foreach(var extra in head.All("HNAM")){
                var part=Resolve(head,extra.UInt());if(part?.Kind!="HDPT")continue;
                foreach(var nested in Expand(part))yield return nested;
            }
        }
        foreach(var head in selected)foreach(var part in Expand(head))yield return part;
    }
    public IEnumerable<string> HeadPartModels(IEnumerable<GameRecord> selected)=>HeadPartRecords(selected)
        .Select(h=>h.First("MODL")?.Text).Where(p=>!string.IsNullOrWhiteSpace(p)).Select(p=>@"meshes\"+p);
    public string[]? ArmorSkinTextures(GameRecord addon,bool female) =>
        TexturePaths(Resolve(addon,addon.First(female?"NAM1":"NAM0")?.UInt()??0));
    // Vanilla sheath node per WEAP DNAM animation type. XPMSSE keeps these names as its defaults.
    public static string? WeaponHolsterNode(GameRecord weapon)=>(weapon.First("DNAM")?.Bytes.FirstOrDefault()??0) switch {
        1=>"WeaponSword",2=>"WeaponDagger",3=>"WeaponAxe",4=>"WeaponMace",5 or 6=>"WeaponBack",7=>"WeaponBow",8=>"WeaponStaff",9=>"WeaponCrossBow",_=>null
    };
    public static int WeaponBipedIndex(GameRecord weapon)=>(weapon.First("DNAM")?.Bytes.FirstOrDefault()??0) switch {
        0=>32,1=>33,2=>34,3=>35,4=>36,5 or 6=>37,7=>38,8=>39,9=>40,_=>-1
    };
    // Hair colors the race offers for this sex (AHCM / AHCF), in record order.
    public GameRecord[] RaceHairColors(GameRecord? race,bool female)=>race==null?[]:
        race.All(female?"AHCF":"AHCM").Select(f=>Resolve(race,f.UInt())).Where(c=>c?.Kind=="CLFM").Select(c=>c!).Distinct().ToArray();
    // The color a new actor of this race gets: the race default (HCLF), else the only color the race allows.
    public GameRecord? RaceHairColorRecord(GameRecord? race,bool female)
    {
        if(race==null)return null;
        var color=Resolve(race,race.First("HCLF")?.UInt(female?4:0)??0);
        if(color?.Kind=="CLFM")return color;
        var allowed=RaceHairColors(race,female);
        return allowed.Length==1?allowed[0]:null;
    }
    public Color? RaceHairColor(GameRecord? race,bool female)=>ColorValue(RaceHairColorRecord(race,female));
    public Color? HeadHairColor(GameRecord head,GameRecord? race,bool female)
    {
        var color=Resolve(head,head.First("CNAM")?.UInt()??0);
        return ColorValue(color?.Kind=="CLFM"?color:RaceHairColorRecord(race,female));
    }
    internal static Color? ColorValue(GameRecord? color){
        var bytes=color?.Kind=="CLFM"?color.First("CNAM")?.Bytes:null;
        return bytes is {Length:>=3}?Color.FromArgb(255,bytes[0],bytes[1],bytes[2]):null;
    }
    public Color? RaceSkinColor(GameRecord? race,bool female){
        if(race==null)return null;int gender=-1,type=-1;
        foreach(var field in race.Fields){
            if(field.Tag=="MNAM"){gender=0;type=-1;}else if(field.Tag=="FNAM"){gender=1;type=-1;}
            else if(field.Tag=="TINI")type=-1;
            else if(field.Tag=="TINP"&&field.Bytes.Length>=2)type=BitConverter.ToUInt16(field.Bytes);
            else if(field.Tag=="TIND"&&gender==(female?1:0)&&type==6)return ColorValue(Resolve(race,field.UInt()));
        }
        return null;
    }
    public string[]? TexturePaths(GameRecord? textureSet)
    {
        if(textureSet?.Kind!="TXST")return null;
        // TXST record order differs from BSShaderTextureSet at slots 2..5.
        int[] nifSlots=[0,1,5,2,3,4,6,7];
        string[] textures=new string[8];
        for(int i=0;i<8;i++){
            string value=textureSet.First($"TX{i:00}")?.Text??"";
            textures[nifSlots[i]]=value.Length==0?"":Assets.GamePath(value.StartsWith(@"textures\",StringComparison.OrdinalIgnoreCase)?value:@"textures\"+value);
        }
        return textures;
    }
}