using System.Text;

namespace FO4Preview;

/// <summary>One entry of a RACE record's subgraph data: when an actor of the race has every actor keyword and the
/// thing it holds or uses (a weapon, a piece of furniture) has every target keyword, the game adds this behavior
/// graph and searches these folders for its animations. <paramref name="Race"/> is the record that holds the entry
/// (the race itself, its template, or a record that adds to it) and <paramref name="Index"/> its place in that record.</summary>
public sealed record Fo4Subgraph(string Race,int Index,string[] ActorKeywords,string[] TargetKeywords,string BehaviorGraph,string[] Paths,int Role,bool FirstPerson)
{
    public const int RoleMovement=0,RoleWeapon=1,RoleFurniture=2,RoleIdle=3,RolePipboy=4;
    /// <summary>True for an entry that asks for no target keyword. The game gives it no special treatment: it is a
    /// candidate like any other, with zero target keywords.</summary>
    public bool NoTargetKeywords=>TargetKeywords.Length==0;
    public string RoleName=>Role switch{RoleMovement=>"MT",RoleWeapon=>"Weapon",RoleFurniture=>"Furniture",RoleIdle=>"Idle",RolePipboy=>"Pipboy",_=>"Role "+Role};
}

/// <summary>An entry the game drops while it loads a race's subgraph data, and why.</summary>
public sealed record Fo4DroppedSubgraph(Fo4Subgraph Entry,string Reason,Fo4Subgraph? DuplicateOf);

/// <summary>The entries a race uses, after the load rules: <see cref="Entries"/> in the order the game stores them,
/// <see cref="Dropped"/> the ones it threw away. <see cref="Source"/> is the race whose list this is (the template
/// when the race names one).</summary>
public sealed record Fo4SubgraphStore(GameRecord Source,IReadOnlyList<Fo4Subgraph> Entries,IReadOnlyList<Fo4DroppedSubgraph> Dropped);

/// <summary>The folders a weapon's animations come from, for one perspective, in the order the game searches them.
/// <see cref="Subgraphs"/> holds every entry that survived the match, in the game's candidate order; the folders are
/// the first one's. <see cref="Several"/> is true when distinct actor keyword sets tied, so the game returned more
/// than one entry and the folders shown are only the first entry's.</summary>
public sealed record Fo4WeaponFolders(bool FirstPerson,IReadOnlyList<string> Folders,IReadOnlyList<Fo4Subgraph> Subgraphs)
{
    public Fo4Subgraph? Entry=>Subgraphs.Count>0?Subgraphs[0]:null;
    public bool Several=>Subgraphs.Count>1;
}

// Reads RACE subgraph data and matches it against weapon keywords.
//
// Record layout (xEdit's Fallout 4 definition, wbDefinitionsFO4 RACE, checked against HumanRace in Fallout4.esm):
//   SRAC  form id  subgraph template race (HumanRace has no entries and names HumanRaceSubGraphData)
//   SADD  form id  subgraph additive race: this record's entries are added to the race named here. Weapon mods use
//                  it: ak74m.esp ships a RACE "HumanRaceSubgraphDataAdditive_AK74M" that holds the AnimsAK74M entries
//                  and names HumanRaceSubGraphData, so the direction is "add mine to that race"
//   then, repeated once per entry and ended by SRAF:
//     SAKD  form id, zero or more   actor keywords
//     SGNM  string                  behavior graph, relative to meshes
//     SAPT  string, zero or more    animation path folders, relative to meshes
//     STKD  form id, zero or more   target keywords
//     SRAF  u16 role (0 MT, 1 Weapon, 2 Furniture, 3 Idle, 4 Pipboy), u16 perspective (0 third, 1 first)
//
// Load and match rules come from Fallout4.exe 1.10.163 (load at RVA 0x31900, query 0x199140, match functor 0x1A1FB0):
// a race stores its own entries, then those of each record that adds to it, in plugin load order. An entry is dropped
// when an earlier entry of the same role and perspective has the same actor keyword set and the same target keyword
// set, and a Furniture entry with no target keyword is dropped. See Fo4WeaponAnimations.MatchOrdered for the match.
public static class Fo4Subgraphs
{
    /// <summary>A race that names a template (SRAC) uses only the template's entries, even when it holds entries of its
    /// own. Inferred from the load code, not observed in a record that has both. Off: a race uses its own entries
    /// when it has any, else its template's.</summary>
    public static bool TemplateReplacesOwnEntries=true;

    /// <summary>The entries a race record holds itself, in record order.</summary>
    public static List<Fo4Subgraph> Own(GameRecord race)
    {
        var list=new List<Fo4Subgraph>();
        List<string> actor=[],target=[],paths=[];string graph="";
        foreach(var field in race.Fields){
            switch(field.Tag){
                case "SAKD":actor.Add(race.Reference(field.UInt()));break;
                case "STKD":target.Add(race.Reference(field.UInt()));break;
                case "SGNM":graph=field.Text;break;
                case "SAPT":paths.Add(field.Text);break;
                case "SRAF":
                    int role=field.Bytes.Length>=2?BitConverter.ToUInt16(field.Bytes,0):0,perspective=field.Bytes.Length>=4?BitConverter.ToUInt16(field.Bytes,2):0;
                    list.Add(new(race.Key,list.Count,actor.ToArray(),target.ToArray(),graph,paths.ToArray(),role,perspective==1));
                    actor=[];target=[];paths=[];graph="";break;
            }
        }
        return list;
    }
    /// <summary>The plugin a record key comes from: "fallout4.esm" for "fallout4.esm|04F46A".</summary>
    public static string PluginOf(string key){int at=key.IndexOf('|');return at<0?key:key[..at];}
    /// <summary>A plugin's place in the load order, lower loads first. With <paramref name="loadOrder"/> null the place
    /// is where the plugin's first own record sits in <see cref="Records.All"/>: records are added plugin by plugin, so
    /// that is load order unless a deleted record freed a slot that a later plugin's record took over (approximate).</summary>
    public static Func<string,int> PluginRank(Records records,IReadOnlyList<string>? loadOrder=null)
    {
        var rank=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        if(loadOrder!=null){foreach(string name in loadOrder)rank.TryAdd(name,rank.Count);}
        else{int i=0;foreach(string key in records.All.Keys){rank.TryAdd(PluginOf(key),i);i++;}}
        return plugin=>rank.TryGetValue(plugin,out int r)?r:int.MaxValue;
    }
    /// <summary>The RACE records that add their entries to another race, by the key of the race they add to. Within a
    /// key they come in load order of the plugin that defines them (inferred: the game appends while it loads the
    /// record, and a record first loads with the plugin that creates it), then in record order.</summary>
    public static ILookup<string,GameRecord> Additives(Records records,Func<string,int>? pluginRank=null)
    {
        pluginRank??=PluginRank(records);
        return records.All.Values.Select((r,i)=>(r,i)).Where(x=>x.r.Kind=="RACE"&&(x.r.First("SADD")?.UInt()??0)!=0)
            .OrderBy(x=>pluginRank(PluginOf(x.r.Key))).ThenBy(x=>x.i)
            .ToLookup(x=>x.r.Reference(x.r.First("SADD")!.UInt()),x=>x.r,StringComparer.OrdinalIgnoreCase);
    }
    static string SetKey(string[] keys)=>string.Join("\n",keys.Select(k=>k.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal));
    /// <summary>The load rules applied to entries in append order: an entry whose actor and target keyword sets both
    /// equal those of an earlier kept entry of the same role and perspective is dropped, and so is a Furniture entry
    /// without target keywords.</summary>
    public static List<Fo4Subgraph> Store(IEnumerable<Fo4Subgraph> appended,List<Fo4DroppedSubgraph>? dropped=null)
    {
        var kept=new List<Fo4Subgraph>();var seen=new Dictionary<(int,bool,string,string),Fo4Subgraph>();
        foreach(var s in appended){
            if(s.Role==Fo4Subgraph.RoleFurniture&&s.TargetKeywords.Length==0){dropped?.Add(new(s,"furniture without target keywords",null));continue;}
            var key=(s.Role,s.FirstPerson,SetKey(s.ActorKeywords),SetKey(s.TargetKeywords));
            if(seen.TryGetValue(key,out var earlier)){dropped?.Add(new(s,"same keyword sets as an earlier entry",earlier));continue;}
            seen[key]=s;kept.Add(s);
        }
        return kept;
    }
    /// <summary>The entries a race uses: its template's when it names one (see <see cref="TemplateReplacesOwnEntries"/>),
    /// else its own followed by those of every record that adds to it, after the load rules. Pass the result of
    /// <see cref="Additives"/> when asking for many races.</summary>
    public static Fo4SubgraphStore Load(Records records,GameRecord race,ILookup<string,GameRecord>? additives=null)
    {
        additives??=Additives(records);
        List<Fo4Subgraph> Appended(GameRecord r){var list=Own(r);foreach(var additive in additives[r.Key])if(additive.Key!=r.Key)list.AddRange(Own(additive));return list;}
        var source=race;var appended=Appended(race);var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase){race.Key};
        while(records.Resolve(source,source.First("SRAC")?.UInt()??0) is {Kind:"RACE"} template&&visited.Add(template.Key)&&(TemplateReplacesOwnEntries||appended.Count==0)){source=template;appended=Appended(template);}
        var dropped=new List<Fo4DroppedSubgraph>();
        return new(source,Store(appended,dropped),dropped);
    }
    /// <summary>The entries that apply to a race, in the order the game stores them. See <see cref="Load"/>.</summary>
    public static List<Fo4Subgraph> For(Records records,GameRecord race,ILookup<string,GameRecord>? additives=null)=>[..Load(records,race,additives).Entries];
    /// <summary>The keywords a record carries (KWDA), as record keys.</summary>
    public static HashSet<string> Keywords(GameRecord record)
    {
        var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var field in record.All("KWDA"))for(int i=0;i+4<=field.Bytes.Length;i+=4)set.Add(record.Reference(field.UInt(i)));
        return set;
    }
    internal static string Dump(Records records,GameRecord race)
    {
        string Name(string key)=>records.All.GetValueOrDefault(key)?.EditorId??key;
        var text=new StringBuilder($"{race.EditorId} [{race.Key}] keywords: {string.Join(", ",Keywords(race).Select(Name))}\n");
        text.AppendLine($"  SRAC {Name(race.Reference(race.First("SRAC")?.UInt()??0))}  SADD {Name(race.Reference(race.First("SADD")?.UInt()??0))}  own entries {Own(race).Count}");
        foreach(var s in Own(race))
            text.AppendLine($"  #{s.Index,4} {s.RoleName,-9} {(s.FirstPerson?"1st":"3rd")} actor[{string.Join(", ",s.ActorKeywords.Select(Name))}] target[{string.Join(", ",s.TargetKeywords.Select(Name))}] graph {s.BehaviorGraph} paths {string.Join(" | ",s.Paths)}");
        return text.ToString();
    }
}

/// <summary>Weapon to animation folders, and back, for the loaded records. Subgraph lists are cached per race; make a
/// new instance after records load again (compare <see cref="RecordsRevision"/>). Pass the plugin load order when it
/// is known; without it the order is read from how the records were added (see <see cref="Fo4Subgraphs.PluginRank"/>).</summary>
public sealed class Fo4WeaponAnimations(Records records,IReadOnlyList<string>? loadOrder=null)
{
    public long RecordsRevision {get;}=records.Revision;
    readonly Func<string,int> pluginRank=Fo4Subgraphs.PluginRank(records,loadOrder);
    /// <summary>The match from Fallout4.exe 1.10.163 (functor RVA 0x1A1FB0), over entries of one role and perspective
    /// in stored order. With best = 0 and no candidates, for each entry: skip unless the actor has all its actor
    /// keywords; skip if its actor keyword count is below best; skip unless the target has all its target keywords;
    /// clear the candidates if its actor keyword count is above best; if a candidate has the same actor keyword set,
    /// skip this entry when that candidate has at least as many target keywords (ties keep the earlier), else remove
    /// that candidate; then append this entry and set best to its actor keyword count. Every candidate left is a result.</summary>
    public static List<Fo4Subgraph> MatchOrdered(IEnumerable<Fo4Subgraph> entries,ISet<string> actorKeywords,ISet<string> targetKeywords)
    {
        var candidates=new List<(Fo4Subgraph Entry,HashSet<string> Actor)>();int best=0;
        foreach(var s in entries){
            if(!s.ActorKeywords.All(actorKeywords.Contains))continue;
            int count=s.ActorKeywords.Length;
            if(count<best)continue;
            if(!s.TargetKeywords.All(targetKeywords.Contains))continue;
            if(count>best)candidates.Clear();
            var actor=s.ActorKeywords.ToHashSet(StringComparer.OrdinalIgnoreCase);
            int same=candidates.FindIndex(c=>c.Actor.SetEquals(actor));
            if(same>=0){
                if(candidates[same].Entry.TargetKeywords.Length>=s.TargetKeywords.Length)continue;
                candidates.RemoveAt(same);
            }
            candidates.Add((s,actor));best=count;
        }
        return candidates.Select(c=>c.Entry).ToList();
    }
    // A race's entries, grouped so a match looks only at entries that can fit: by role and perspective, then by the
    // first target keyword (every target keyword must be on the target, so the first one is). The entries that fit
    // are put back in stored order before MatchOrdered runs, so the result is the same as a scan of every entry.
    sealed class RaceIndex
    {
        public readonly Fo4SubgraphStore Store;
        readonly Dictionary<(int Role,bool FirstPerson),(Dictionary<string,List<(int Order,Fo4Subgraph Entry)>> ByTarget,List<(int Order,Fo4Subgraph Entry)> NoTarget,List<Fo4Subgraph> All)> groups=new();
        public RaceIndex(Fo4SubgraphStore store)
        {
            Store=store;var all=store.Entries;
            for(int i=0;i<all.Count;i++){
                var s=all[i];
                if(!groups.TryGetValue((s.Role,s.FirstPerson),out var group))groups[(s.Role,s.FirstPerson)]=group=(new(StringComparer.OrdinalIgnoreCase),[],[]);
                group.All.Add(s);
                if(s.TargetKeywords.Length==0)group.NoTarget.Add((i,s));
                else{
                    if(!group.ByTarget.TryGetValue(s.TargetKeywords[0],out var list))group.ByTarget[s.TargetKeywords[0]]=list=[];
                    list.Add((i,s));
                }
            }
        }
        public IReadOnlyList<Fo4Subgraph> Entries(int role,bool firstPerson)=>groups.TryGetValue((role,firstPerson),out var group)?group.All:[];
        public List<Fo4Subgraph> Match(int role,bool firstPerson,ISet<string> actorKeywords,ISet<string> targetKeywords)
        {
            if(!groups.TryGetValue((role,firstPerson),out var group))return [];
            var fit=new List<(int Order,Fo4Subgraph Entry)>();
            void Consider((int Order,Fo4Subgraph Entry) candidate){
                foreach(string k in candidate.Entry.TargetKeywords)if(!targetKeywords.Contains(k))return;
                foreach(string k in candidate.Entry.ActorKeywords)if(!actorKeywords.Contains(k))return;
                fit.Add(candidate);
            }
            foreach(string keyword in targetKeywords)if(group.ByTarget.TryGetValue(keyword,out var list))foreach(var candidate in list)Consider(candidate);
            foreach(var candidate in group.NoTarget)Consider(candidate);
            fit.Sort((a,b)=>a.Order.CompareTo(b.Order));
            return MatchOrdered(fit.Select(f=>f.Entry),actorKeywords,targetKeywords);
        }
    }
    readonly Dictionary<string,RaceIndex> byRace=new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string,string>? keywordIds;
    ILookup<string,GameRecord>? additives;
    Fo4WeaponAssembler? assembler;
    // An assembler that reads no files: keywords only need its record side.
    Fo4WeaponAssembler Assembler=>assembler??=Fo4ObjectMods.RecordAssembler(records);
    RaceIndex Index(GameRecord race)=>byRace.TryGetValue(race.Key,out var index)?index:byRace[race.Key]=new(Fo4Subgraphs.Load(records,race,additives??=Fo4Subgraphs.Additives(records,pluginRank)));
    /// <summary>Every subgraph entry a race uses, in stored order, after the load rules.</summary>
    public IReadOnlyList<Fo4Subgraph> Subgraphs(GameRecord race)=>Index(race).Store.Entries;
    /// <summary>The entries the load rules dropped for a race, and the template or race whose list it uses.</summary>
    public Fo4SubgraphStore Store(GameRecord race)=>Index(race).Store;
    /// <summary>The stored entries of one role and perspective, in the order the match visits them.</summary>
    public IReadOnlyList<Fo4Subgraph> Entries(GameRecord race,int role,bool firstPerson)=>Index(race).Entries(role,firstPerson);
    // Actor state keywords the tool passes by editor ID, pinned to their base game form so a mod's keyword of the same
    // name cannot take over.
    static readonly Dictionary<string,string> KnownKeywords=new(StringComparer.OrdinalIgnoreCase){["AnimArchetypePlayer"]="fallout4.esm|06B508"};
    /// <summary>The record key of a keyword given as a record key or as an editor ID; null when no KYWD has that name.
    /// When several KYWD records share an editor ID, the one from the plugin that loads last wins.</summary>
    public string? KeywordKey(string keyword)
    {
        if(keyword.Contains('|'))return keyword;
        if(KnownKeywords.TryGetValue(keyword,out string? known)&&records.All.GetValueOrDefault(known) is {Kind:"KYWD"} pinned&&pinned.EditorId.Equals(keyword,StringComparison.OrdinalIgnoreCase))return known;
        keywordIds??=records.All.Values.Where(r=>r.Kind=="KYWD").GroupBy(r=>r.EditorId,StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>g.OrderBy(r=>pluginRank(Fo4Subgraphs.PluginOf(r.Key))).ThenBy(r=>r.Key,StringComparer.OrdinalIgnoreCase).Last().Key,StringComparer.OrdinalIgnoreCase);
        return keywordIds.GetValueOrDefault(keyword);
    }
    public string KeywordName(string key)=>records.All.GetValueOrDefault(key)?.EditorId??key;
    readonly Dictionary<string,HashSet<string>> defaultKeywords=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>A weapon's keywords as it comes: what the assembler's default build gives (the WEAP record's own, then
    /// the default combination's properties, then its default mods'). Cached.</summary>
    public HashSet<string> DefaultKeywords(GameRecord weapon)=>defaultKeywords.TryGetValue(weapon.Key,out var set)?set:defaultKeywords[weapon.Key]=Fo4ObjectMods.Keywords(records,weapon,null,Assembler);
    HashSet<string> Keys(IEnumerable<string>? keywords)=>(keywords??[]).Select(KeywordKey).Where(k=>k!=null).Cast<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
    /// <summary>The keywords that pick a weapon's subgraph. With <paramref name="mods"/> null the weapon's default
    /// build applies; otherwise the given mods are installed as the assembler would install them (an empty list gives
    /// the bare WEAP record's keywords). <paramref name="extraKeywords"/>, record keys or editor IDs, are added on top.</summary>
    public HashSet<string> WeaponKeywords(GameRecord weapon,IEnumerable<GameRecord>? mods=null,IEnumerable<string>? extraKeywords=null)
    {
        var set=mods==null?new HashSet<string>(DefaultKeywords(weapon),StringComparer.OrdinalIgnoreCase):Fo4ObjectMods.Keywords(records,weapon,mods,Assembler);
        set.UnionWith(Keys(extraKeywords));return set;
    }
    /// <summary>The actor keywords the game collects for a match: the race's, the NPC's (KWDA of the record given), plus
    /// the caller's as record keys or editor IDs (alias and script keywords, or state such as AnimArchetypePlayer).
    /// Worn items do not count. The NPC's template is not followed.</summary>
    public HashSet<string> ActorKeywords(GameRecord race,IEnumerable<string>? actorKeywords=null,GameRecord? npc=null)
    {
        var set=Fo4Subgraphs.Keywords(race);if(npc!=null)set.UnionWith(Fo4Subgraphs.Keywords(npc));set.UnionWith(Keys(actorKeywords));return set;
    }
    /// <summary>Every entry the game's match returns, in candidate order (see <see cref="MatchOrdered"/>). The first key
    /// is the actor keyword count; the target keyword count only decides between entries with the same actor keyword
    /// set. More than one result means distinct actor keyword sets tied. Empty when nothing matches.</summary>
    public List<Fo4Subgraph> Match(GameRecord race,int role,bool firstPerson,ISet<string> actorKeywords,ISet<string> targetKeywords)=>Index(race).Match(role,firstPerson,actorKeywords,targetKeywords);
    /// <summary>The first entry of <see cref="Match"/>, or null.</summary>
    public Fo4Subgraph? MatchFirst(GameRecord race,int role,bool firstPerson,ISet<string> actorKeywords,ISet<string> targetKeywords,out bool several)
    {
        var all=Match(race,role,firstPerson,actorKeywords,targetKeywords);several=all.Count>1;return all.Count>0?all[0]:null;
    }
    /// <summary>The folders, as game paths from "meshes" down, that hold a weapon's animations for one perspective,
    /// in the order the game searches them. <paramref name="mods"/> are the object mods attached (null for the
    /// weapon's defaults), <paramref name="extraKeywords"/> further weapon keywords, <paramref name="actorKeywords"/>
    /// the actor's state and <paramref name="npc"/> the actor's NPC record. Empty when no entry matches.</summary>
    public Fo4WeaponFolders Folders(GameRecord race,GameRecord weapon,bool firstPerson,IEnumerable<GameRecord>? mods=null,IEnumerable<string>? extraKeywords=null,IEnumerable<string>? actorKeywords=null,GameRecord? npc=null)
        =>Folders(race,WeaponKeywords(weapon,mods,extraKeywords),firstPerson,actorKeywords,npc);
    /// <summary>The same for a weapon keyword set the caller already has, such as <see cref="WeaponBuild.Keywords"/>.</summary>
    public Fo4WeaponFolders Folders(GameRecord race,IEnumerable<string> weaponKeywords,bool firstPerson,IEnumerable<string>? actorKeywords=null,GameRecord? npc=null)
    {
        var matches=Match(race,Fo4Subgraph.RoleWeapon,firstPerson,ActorKeywords(race,actorKeywords,npc),Keys(weaponKeywords));
        // All of the winner's folders, in record order, and nothing from lower ranked entries.
        return new(firstPerson,matches.Count==0?[]:FolderPaths(matches[0]),matches);
    }
    public static string[] FolderPaths(Fo4Subgraph subgraph)=>subgraph.Paths.Select(GameFolder).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    static string GameFolder(string path)
    {
        path=Assets.Normalize(path).TrimEnd('\\');
        return path.StartsWith("meshes\\",StringComparison.OrdinalIgnoreCase)?path:"meshes\\"+path;
    }
    /// <summary>The file a weapon plays for an animation file name such as "WPNReload.hkx": the first of its folders
    /// that has the file. Null when none has it. "The first folder that has the file wins" is inferred from how the
    /// folders are listed, not read from the game.</summary>
    public static string? Resolve(Assets assets,Fo4WeaponFolders folders,string fileName)
    {
        foreach(string folder in folders.Folders){string path=folder+"\\"+fileName;if(assets.Exists(path))return path;}
        return null;
    }
    /// <summary>The stored weapon entries of a race that search a folder, for one perspective.</summary>
    public List<Fo4Subgraph> EntriesSearching(GameRecord race,string folder,bool firstPerson)
    {
        folder=GameFolder(folder);
        return Entries(race,Fo4Subgraph.RoleWeapon,firstPerson).Where(s=>s.Paths.Any(p=>GameFolder(p).Equals(folder,StringComparison.OrdinalIgnoreCase))).ToList();
    }
    /// <summary>The weapons that would play this clip: those whose folder search, for the clip's file name, stops at
    /// the clip's folder. The clip's perspective comes from its path. <paramref name="actorKeywordSets"/> lists the
    /// actor states to try; by default an ordinary actor and the player. Weapons are taken with their default build.
    /// When the match returns several entries, a weapon counts if any of them leads to the clip. For a replacer clip
    /// pass its ReplacementKey.</summary>
    public List<GameRecord> WeaponsUsing(Assets assets,GameRecord race,string clipPath,IEnumerable<IEnumerable<string>>? actorKeywordSets=null)
    {
        string key=Assets.Normalize(clipPath);string folder=System.IO.Path.GetDirectoryName(key)??"",file=System.IO.Path.GetFileName(key);
        bool firstPerson=ClipCatalog.Classify(key)?.Perspective==ClipCatalog.FirstPersonLabel;
        // Only entries that list the clip's folder can lead to it.
        var searching=EntriesSearching(race,folder,firstPerson).ToHashSet();
        if(searching.Count==0)return [];
        var states=(actorKeywordSets??[[],["AnimArchetypePlayer"]]).Select(s=>ActorKeywords(race,s)).ToList();
        var index=Index(race);
        var plays=new Dictionary<Fo4Subgraph,bool>();
        var result=new List<GameRecord>();
        foreach(var weapon in records.All.Values.Where(r=>r.Kind=="WEAP")){
            var keywords=DefaultKeywords(weapon);bool hit=false;
            foreach(var actor in states){
                foreach(var match in index.Match(Fo4Subgraph.RoleWeapon,firstPerson,actor,keywords)){
                    if(!searching.Contains(match))continue;
                    if(!plays.TryGetValue(match,out hit))plays[match]=hit=FolderPaths(match).Select(f=>f+"\\"+file).FirstOrDefault(assets.Exists) is {} played&&played.Equals(key,StringComparison.OrdinalIgnoreCase);
                    if(hit)break;
                }
                if(hit)break;
            }
            if(hit)result.Add(weapon);
        }
        return result.OrderBy(w=>w.EditorId,StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>Object template and object mod views for subgraph matching, built on <see cref="Fo4Records"/> and the
/// assembler's record side so a weapon's keywords here are the ones its build gets. Many weapons (laser, plasma and
/// pipe guns among them) carry no animation keyword on the WEAP record and get it from a grip or stock mod.</summary>
public static class Fo4ObjectMods
{
    /// <summary>The weapon property an object mod changes to add or remove keywords (xEdit's weapon property 31).</summary>
    public const int WeaponPropertyKeywords=Fo4PropertyTarget.WeaponKeywords;
    /// <summary>An assembler that reads no files. Its record side (default selection, attach point resolution,
    /// keyword properties) is all a keyword lookup needs; its builds report every model as missing.</summary>
    public static Fo4WeaponAssembler RecordAssembler(Records records)=>new(records,_=>null);
    /// <summary>The object template combinations of a WEAP, ARMO or NPC_ record, in record order, as
    /// <see cref="Fo4Records.Moddable(GameRecord)"/> decodes them (it repairs records whose counts do not fit).</summary>
    public static IReadOnlyList<Fo4Combination> Templates(Records records,GameRecord item)=>Fo4Records.For(records).Moddable(item)?.Combinations??[];
    /// <summary>An OMOD record as <see cref="Fo4Records.Omod"/> decodes it; null for a record that is not an OMOD.</summary>
    public static Fo4Omod? Read(Records records,GameRecord mod)=>Fo4Records.For(records).Omod(mod.Key);
    /// <summary>The object mods a weapon comes with when nothing else is chosen, as the assembler installs them: the
    /// default combination and its parents, collections expanded, one pick for "don't use all", one mod per attach point.</summary>
    public static List<GameRecord> DefaultMods(Records records,GameRecord weapon,Fo4WeaponAssembler? assembler=null)=>
        (assembler??RecordAssembler(records)).DefaultSelection(weapon).Mods.Select(m=>records.All.GetValueOrDefault(m.OmodKey)).OfType<GameRecord>().Distinct().ToList();
    /// <summary>An item's instance keywords as the assembler computes them: with <paramref name="mods"/> null its
    /// default build, otherwise those mods installed in the order given. A record the assembler cannot mod gives its
    /// own KWDA.</summary>
    public static HashSet<string> Keywords(Records records,GameRecord item,IEnumerable<GameRecord>? mods=null,Fo4WeaponAssembler? assembler=null)
    {
        assembler??=RecordAssembler(records);
        if(assembler.Data.Moddable(item)==null)return Fo4Subgraphs.Keywords(item);
        Fo4Selection? selection=null;
        if(mods!=null){selection=new Fo4Selection();foreach(var mod in mods)selection.Mods.Add(new(mod.Key));}
        return assembler.Build(item,selection).Keywords.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
