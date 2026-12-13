namespace FO4Preview;

// Checks of the subgraph load and match rules (Fallout4.exe 1.10.163, see Fo4Subgraph.cs) on small made-up records.
// Writes fo4-subgraph-tests.txt beside the exe in the PASS / FAIL form the --ci-test summary reads.
public static class Fo4SubgraphTests
{
    public static void Run()
    {
        List<string> log=[];string file=Path.Combine(AppContext.BaseDirectory,"fo4-subgraph-tests.txt");
        void Check(bool ok,string message){log.Add((ok?"PASS ":"FAIL ")+message);File.WriteAllLines(file,log);if(!ok)throw new InvalidDataException(message);}
        static Fo4Subgraph E(int index,string[] actor,string[] target,int role=Fo4Subgraph.RoleWeapon,bool first=false)=>new("test.esm|000100",index,actor,target,"g.hkx",["F"+index],role,first);
        static HashSet<string> Set(params string[] keys)=>keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string Ids(IEnumerable<Fo4Subgraph> list)=>string.Join(",",list.Select(s=>s.Index));

        // The actor keyword count ranks first: more target keywords do not beat more actor keywords.
        var entries=new[]{E(0,[],["Rifle","VRP"]),E(1,["Player"],["Rifle"]),E(2,[],[])};
        Check(Ids(Fo4WeaponAnimations.MatchOrdered(entries,Set("Player"),Set("Rifle","VRP")))=="1","An entry with more actor keywords wins over one with more target keywords");
        Check(Ids(Fo4WeaponAnimations.MatchOrdered(entries,Set(),Set("Rifle","VRP")))=="0","Without the actor keyword the entry with more target keywords wins");
        // Within the same actor keyword set the target keyword count decides, ties keep the earlier entry.
        entries=[E(0,[],["A"]),E(1,[],["A","B"]),E(2,[],["B","A"]),E(3,[],["C"])];
        Check(Ids(Fo4WeaponAnimations.MatchOrdered(entries,Set(),Set("A","B","C")))=="1","Same actor set: more target keywords replace the candidate, an equal count keeps the earlier");
        // No special fallback: a no-target entry is a candidate with zero target keywords, and loses to any fitting keyworded entry with the same actor set.
        entries=[E(0,[],[]),E(1,[],["A"])];
        Check(Ids(Fo4WeaponAnimations.MatchOrdered(entries,Set(),Set("A")))=="1"&&Ids(Fo4WeaponAnimations.MatchOrdered(entries,Set(),Set("Z")))=="0","An entry without target keywords is an ordinary candidate");
        // An entry with actor keywords and no target keywords beats a keyworded entry with fewer actor keywords.
        entries=[E(0,[],["A"]),E(1,["Player"],[])];
        Check(Ids(Fo4WeaponAnimations.MatchOrdered(entries,Set("Player"),Set("A")))=="1","A no-target entry with an actor keyword outranks a keyworded entry without one");
        // Distinct actor sets of the same count are all returned, in candidate order.
        entries=[E(0,["X"],["A"]),E(1,["Y"],[]),E(2,["X"],["A","B"])];
        Check(Ids(Fo4WeaponAnimations.MatchOrdered(entries,Set("X","Y"),Set("A","B")))=="1,2","Tied actor keyword counts with different sets give several results; a replaced candidate moves to the end");
        // A higher count clears the candidates found so far; a lower count after that is skipped.
        entries=[E(0,["X"],[]),E(1,["X","Y"],[]),E(2,["Y"],["A"])];
        Check(Ids(Fo4WeaponAnimations.MatchOrdered(entries,Set("X","Y"),Set("A")))=="1","A higher actor keyword count clears earlier candidates and lower counts are skipped");
        Check(Fo4WeaponAnimations.MatchOrdered(entries,Set(),Set("A")).Count==0,"Nothing fits: no result");
        Check(Ids(Fo4WeaponAnimations.MatchOrdered([E(0,["X","X"],[]),E(1,["X"],["A"])],Set("X"),Set("A")))=="0","The actor keyword count is the number listed, as the game counts its array");

        // Load rules: same role and perspective with equal keyword sets (as sets) drop the later entry; Furniture without targets is dropped.
        var dropped=new List<Fo4DroppedSubgraph>();
        var kept=Fo4Subgraphs.Store([E(0,["P"],["A","B"]),E(1,["P"],["B","A"]),E(2,["P"],["A","B"],Fo4Subgraph.RoleWeapon,true),E(3,[],[],Fo4Subgraph.RoleFurniture),E(4,[],["Chair"],Fo4Subgraph.RoleFurniture),E(5,[],["A","B"])],dropped);
        Check(Ids(kept)=="0,2,4,5"&&dropped.Count==2&&dropped[0].DuplicateOf?.Index==0&&dropped[1].Reason.StartsWith("furniture"),"Duplicate keyword sets and target-less Furniture entries are dropped at load, other perspectives and actor sets kept");

        // End to end on made-up plugins: a race with a template uses only the template's list, additive records append in load order.
        static Field U32(string tag,uint value)=>new(tag,BitConverter.GetBytes(value));
        static Field Text(string tag,string text)=>new(tag,System.Text.Encoding.UTF8.GetBytes(text+"\0"));
        static Field Raf(int role,int perspective)=>new("SRAF",[(byte)role,0,(byte)perspective,0]);
        static GameRecord Record(string plugin,uint id,string kind,string editorId,List<string> masters,params Field[] fields)
            =>new(){Kind=kind,Plugin=plugin,Id=id,Key=$"{plugin.ToLowerInvariant()}|{id&0xFFFFFF:X6}",Masters=masters,Fields=[Text("EDID",editorId),..fields]};
        var records=new Records();
        void Add(GameRecord r)=>records.All[r.Key]=r;
        List<string> none=[],baseMaster=["Base.esm"];
        Add(Record("Base.esm",0x10,"KYWD","AnimsRifle",none));
        Add(Record("Base.esm",0x11,"KYWD","AnimArchetypePlayer",none));
        Add(Record("Base.esm",0x12,"KYWD","ActorTypeTest",none));
        // The template: one generic rifle entry and one target-less entry.
        Add(Record("Base.esm",0x20,"RACE","TestSubgraphData",none,U32("STKD",0x10),Text("SAPT","Rifle"),Raf(1,0),Text("SAPT","Unarmed"),Raf(1,0)));
        // The race: a template plus an inline entry that the template rule ignores.
        Add(Record("Base.esm",0x21,"RACE","TestRace",none,U32("KWDA",0x12),U32("SRAC",0x20),U32("STKD",0x10),Text("SAPT","Ignored"),Raf(1,0)));
        // Two mods add to the template. The later one in load order duplicates the earlier one's keyword sets and is dropped.
        Add(Record("B.esp",0x800,"RACE","AddB",baseMaster,U32("SADD",0x20),U32("SAKD",0x11),U32("STKD",0x10),Text("SAPT","RifleB"),Raf(1,0)));
        Add(Record("A.esp",0x800,"RACE","AddA",baseMaster,U32("SADD",0x20),U32("SAKD",0x11),U32("STKD",0x10),Text("SAPT","RifleA"),Raf(1,0)));
        // A weapon with the keyword on the record.
        Add(Record("Base.esm",0x30,"WEAP","TestRifle",none,U32("KWDA",0x10)));
        var race=records.All["base.esm|000021"];var weapon=records.All["base.esm|000030"];
        var map=new Fo4WeaponAnimations(records,["Base.esm","A.esp","B.esp"]);
        var store=map.Store(race);
        Check(store.Source.EditorId=="TestSubgraphData"&&store.Entries.Count==3&&store.Dropped.Count==1&&store.Dropped[0].Entry.Race=="b.esp|000800","A templated race uses the template's list; additives append in load order (A.esp before B.esp) and B's duplicate is dropped");
        var npc=map.Folders(race,weapon,false);var player=map.Folders(race,weapon,false,null,null,["AnimArchetypePlayer"]);
        Check(npc.Folders.SequenceEqual(["meshes\\Rifle"])&&player.Folders.SequenceEqual(["meshes\\RifleA"])&&!player.Several,"An NPC gets the generic entry, the player the entry that asks for the player keyword");
        Check(map.Folders(race,["base.esm|000012"],false).Folders.SequenceEqual(["meshes\\Unarmed"]),"A weapon no keyworded entry fits gets the target-less entry by the ordinary rule");
        var swapped=new Fo4WeaponAnimations(records,["Base.esm","B.esp","A.esp"]);
        Check(swapped.Folders(race,weapon,false,null,null,["AnimArchetypePlayer"]).Folders.SequenceEqual(["meshes\\RifleB"]),"Swapping the load order of the two additive plugins swaps which duplicate survives");
        Fo4Subgraphs.TemplateReplacesOwnEntries=false;
        try{Check(new Fo4WeaponAnimations(records,["Base.esm","A.esp","B.esp"]).Folders(race,weapon,false).Folders.SequenceEqual(["meshes\\Ignored"]),"With the template switch off, a race with inline entries uses its own");}
        finally{Fo4Subgraphs.TemplateReplacesOwnEntries=true;}
        Check(map.KeywordKey("AnimArchetypePlayer")=="base.esm|000011","An editor ID resolves to its KYWD when no pinned base game form exists");
    }
}
