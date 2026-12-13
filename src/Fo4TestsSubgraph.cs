using System.Text;

namespace FO4Preview;

// Fo4Subgraph.cs on hand-built RACE records: entry reading, the template race, SADD additive records, and the match
// rule read from the game (functor at RVA 0x1A1FB0): the actor keyword count ranks first; among entries with the same
// actor keyword set the one with more target keywords wins and a tie keeps the earlier; an entry with no target
// keyword is an ordinary candidate with a target count of zero.
internal static class Fo4TestsSubgraph
{
    static byte[] U(uint v)=>BitConverter.GetBytes(v);
    static byte[] Z(string text)=>[..Encoding.ASCII.GetBytes(text),0];
    static Field Raf(ushort role,ushort perspective)=>new("SRAF",[..BitConverter.GetBytes(role),..BitConverter.GetBytes(perspective)]);
    static GameRecord Add(Records records,uint id,params Field[] fields)
    {
        var r=new GameRecord{Kind="RACE",Plugin="T.esp",Id=id,Masters=[]};r.Key=r.Reference(id);r.Fields=[..fields];records.All[r.Key]=r;return r;
    }
    const uint Player=0x10,Rifle=0x20,Auto=0x21,Scoped=0x22;
    static string K(uint id)=>$"t.esp|{id:X6}";

    public static void Run(Action<bool,string> check)
    {
        var records=new Records();
        var data=Add(records,0x100,new("EDID",Z("HumanRaceSubGraphData")),
            new("SGNM",Z(@"Actors\Character\Behaviors\Unarmed.hkx")),new("SAPT",Z(@"Actors\Character\Animations\Unarmed")),Raf(1,0),
            new("STKD",U(Rifle)),new("SGNM",Z("rifle.hkx")),new("SAPT",Z(@"Rifle\A")),new("SAPT",Z(@"Rifle\B")),Raf(1,0),
            new("STKD",U(Rifle)),new("STKD",U(Auto)),new("SGNM",Z("auto.hkx")),Raf(1,0),
            new("SAKD",U(Player)),new("STKD",U(Rifle)),new("SGNM",Z("player.hkx")),Raf(1,0),
            new("STKD",U(Rifle)),new("SGNM",Z("rifle1st.hkx")),Raf(1,1));
        var human=Add(records,0x200,new("EDID",Z("HumanRace")),new("SRAC",U(0x100)));
        var additive=Add(records,0x300,new("EDID",Z("Additive")),new("SADD",U(0x100)),new("STKD",U(Scoped)),new("SGNM",Z("scoped.hkx")),Raf(1,0));

        var own=Fo4Subgraphs.Own(data);
        check(own.Count==5,$"subgraph: five entries, one per SRAF (got {own.Count})");
        if(own.Count==5){
            check(own[0].NoTargetKeywords&&own[0].Paths.SequenceEqual([@"Actors\Character\Animations\Unarmed"])&&own[0].Role==Fo4Subgraph.RoleWeapon&&!own[0].FirstPerson,"subgraph: entry without target keyword reads as such, weapon role, third person");
            check(own[1].TargetKeywords.SequenceEqual([K(Rifle)])&&own[1].Paths.SequenceEqual([@"Rifle\A",@"Rifle\B"])&&own[1].BehaviorGraph=="rifle.hkx","subgraph: target keyword, graph and paths in record order");
            check(own[2].ActorKeywords.Length==0&&own[3].ActorKeywords.SequenceEqual([K(Player)]),"subgraph: keywords do not leak from one entry into the next");
            check(own[4].FirstPerson&&own[4].Index==4,"subgraph: perspective 1 is first person");
        }
        var all=Fo4Subgraphs.For(records,human);
        check(all.Count==6&&all[^1].BehaviorGraph=="scoped.hkx","subgraph: a race with no entries uses its template race, then the SADD record's entries are added at the end");
        check(Fo4Subgraphs.Additives(records)[data.Key].Single().Key==additive.Key,"subgraph: SADD names the race it adds to");

        var anims=new Fo4WeaponAnimations(records);
        HashSet<string> Set(params uint[] ids)=>ids.Select(K).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string? Graph(HashSet<string> actor,HashSet<string> target,bool first=false)=>anims.MatchFirst(human,Fo4Subgraph.RoleWeapon,first,actor,target,out _)?.BehaviorGraph;
        check(Graph(Set(),Set(Rifle))=="rifle.hkx","subgraph: a rifle keyword picks the rifle entry over the entry with no target keyword");
        check(Graph(Set(),Set(Rifle,Auto))=="auto.hkx","subgraph: with the same actor keyword set the entry naming more target keywords wins");
        check(Graph(Set(Player),Set(Rifle,Auto))=="player.hkx","subgraph: the actor keyword count ranks first, so one actor keyword beats two target keywords");
        check(Graph(Set(Player),Set(Rifle))=="player.hkx","subgraph: an entry whose actor keyword the actor has wins over entries with none");
        check(Graph(Set(),Set(Rifle,Auto,Scoped))=="auto.hkx","subgraph: an entry that is not ahead on target keywords does not displace the earlier candidate");
        check(Graph(Set(),Set(0x99))==@"Actors\Character\Behaviors\Unarmed.hkx","subgraph: a weapon no keyworded entry fits lands on the entry with no target keyword");
        check(Graph(Set(),Set(Scoped))=="scoped.hkx","subgraph: an entry added by SADD is matched");
        check(Graph(Set(),Set(Rifle),true)=="rifle1st.hkx","subgraph: first person matches only first-person entries");
        check(anims.Match(human,Fo4Subgraph.RoleFurniture,false,Set(),Set(Rifle)).Count==0,"subgraph: no entry of the role gives no candidate");
        anims.MatchFirst(human,Fo4Subgraph.RoleWeapon,false,Set(),Set(Rifle),out bool several);
        check(!several,"subgraph: one actor keyword set leaves one candidate");
    }
}
