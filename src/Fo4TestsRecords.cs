using System.IO.Compression;
using System.Text;

namespace FO4Preview;

// Records.cs on hand-built plugins written to a temp folder: groups, a compressed record, an XXXX subrecord, master
// remapping of form IDs, a deleted record, and override order. Results go through Fo4Tests' log.
internal static class Fo4TestsRecords
{
    static byte[] Sub(string tag,byte[] data)=>[..Encoding.ASCII.GetBytes(tag),..BitConverter.GetBytes((ushort)data.Length),..data];
    static byte[] Z(string text)=>[..Encoding.ASCII.GetBytes(text),0];
    static byte[] U(uint v)=>BitConverter.GetBytes(v);
    static byte[] Rec(string tag,uint id,uint flags,params byte[][] subs)
    {
        byte[] payload=subs.SelectMany(s=>s).ToArray();
        if((flags&0x40000)!=0){
            using var ms=new MemoryStream();using(var z=new ZLibStream(ms,CompressionLevel.Optimal,true))z.Write(payload);
            payload=[..U((uint)payload.Length),..ms.ToArray()];
        }
        return [..Encoding.ASCII.GetBytes(tag),..U((uint)payload.Length),..U(flags),..U(id),..new byte[8],..payload];
    }
    static byte[] Grup(string label,int type,params byte[][] content)
    {
        byte[] body=content.SelectMany(c=>c).ToArray();byte[] lab=type==0?Encoding.ASCII.GetBytes(label):U(uint.Parse(label));
        return [..Encoding.ASCII.GetBytes("GRUP"),..U((uint)(24+body.Length)),..lab,..BitConverter.GetBytes(type),..new byte[8],..body];
    }
    static byte[] Header(params string[] masters)=>Rec("TES4",0,0,[Sub("HEDR",new byte[12]),..masters.SelectMany(m=>new[]{Sub("MAST",Z(m)),Sub("DATA",new byte[8])})]);

    public static void Run(Action<bool,string> check)
    {
        string dir=Path.Combine(Path.GetTempPath(),"fo4prev-records-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            byte[] big=Enumerable.Range(0,70000).Select(i=>(byte)(i*7)).ToArray();
            byte[] xxxx=[..Encoding.ASCII.GetBytes("XXXX"),..BitConverter.GetBytes((ushort)4),..U((uint)big.Length),..Encoding.ASCII.GetBytes("DATA"),0,0,..big];
            byte[] a=[..Header(),
                ..Grup("WEAP",0,Rec("WEAP",0x800,0,Sub("EDID",Z("GunA")),Sub("FULL",Z("Gun A"))),Rec("WEAP",0x801,0x40000,Sub("EDID",Z("Packed")),Sub("DNAM",U(42))),Rec("WEAP",0x802,0,Sub("EDID",Z("Doomed"))),Rec("WEAP",0x803,0,Sub("EDID",Z("Huge")),xxxx)),
                ..Grup("KYWD",0,Grup("2048",1,Rec("KYWD",0x810,0,Sub("EDID",Z("Nested"))))),
                ..Grup("CELL",0,Rec("WEAP",0x820,0,Sub("EDID",Z("InCell"))))];
            byte[] b=[..Header("A.esm"),
                ..Grup("WEAP",0,Rec("WEAP",0x00000800,0,Sub("EDID",Z("GunB"))),Rec("WEAP",0x00000802,0x20),Rec("WEAP",0x01000900,0,Sub("EDID",Z("NewB")),Sub("CNAM",U(0x00000801))))];
            byte[] c=[..Header("A.esm","B.esp"),
                ..Grup("WEAP",0,Rec("WEAP",0x00000800,0,Sub("EDID",Z("GunC")),Sub("CNAM",U(0x01000900)),Sub("INAM",U(0x02000950)))),..Grup("MISC",0,Rec("MISC",0x02000950,0,Sub("EDID",Z("OwnC"))))];
            File.WriteAllBytes(Path.Combine(dir,"A.esm"),a);File.WriteAllBytes(Path.Combine(dir,"B.esp"),b);File.WriteAllBytes(Path.Combine(dir,"C.esp"),c);

            var parsed=Records.Parse(a,"A.esm");
            check(parsed.Any(r=>r.Kind=="KYWD"&&r.EditorId=="Nested"),"records: a record inside a nested group is read");
            check(!parsed.Any(r=>r.EditorId=="InCell"),"records: a top-level group of a kind not kept is skipped (Parse)");
            check(!Records.ParseFile(Path.Combine(dir,"A.esm"),"A.esm").Any(r=>r.EditorId=="InCell"),"records: a top-level group of a kind not kept is skipped (ParseFile)");
            var packed=parsed.First(r=>r.Id==0x801);
            check(packed.EditorId=="Packed"&&packed.First("DNAM")?.UInt()==42&&packed.DecodeError==null,"records: a zlib-compressed record inflates to its subrecords");
            var huge=parsed.First(r=>r.Id==0x803).First("DATA");
            check(huge!=null&&huge.Bytes.Length==big.Length&&huge.Bytes.AsSpan().SequenceEqual(big),"records: XXXX gives the next subrecord its 32-bit length");
            check(parsed.First(r=>r.Id==0x803).All("XXXX").Count()==0,"records: the XXXX subrecord itself is not kept as a field");

            var records=new Records();
            records.LoadPlugins([("A.esm",Path.Combine(dir,"A.esm")),("B.esp",Path.Combine(dir,"B.esp")),("C.esp",Path.Combine(dir,"C.esp"))]);
            check(records.Diagnostics.Count==0,"records: three plugins load without diagnostics ("+string.Join("; ",records.Diagnostics)+")");
            var gun=records.All.GetValueOrDefault("a.esm|000800");
            check(gun!=null&&gun.EditorId=="GunC"&&gun.Plugin=="C.esp","records: the last plugin's override wins (got "+gun?.EditorId+")");
            check(!records.All.ContainsKey("a.esm|000802"),"records: a record deleted by a later plugin is removed");
            var newB=records.All.GetValueOrDefault("b.esp|000900");
            check(newB!=null&&newB.EditorId=="NewB","records: a new record in B with index 01 keys to B itself");
            check(newB!=null&&records.Resolve(newB,newB.First("CNAM")!.UInt())?.EditorId=="Packed","records: master index 00 in B resolves into A");
            check(gun!=null&&records.Resolve(gun,gun.First("CNAM")!.UInt())?.EditorId=="NewB","records: master index 01 in C resolves into B");
            check(gun!=null&&records.Resolve(gun,gun.First("INAM")!.UInt())?.EditorId=="OwnC"&&records.All.ContainsKey("c.esp|000950"),"records: index 02 in C, past its masters, is C itself");
            check(records.All.GetValueOrDefault("a.esm|000801")?.EditorId=="Packed","records: an untouched master record stays");
            check(records.FullName(records.All["a.esm|000803"])==null&&records.FullName(records.Resolve("A.esm",0x800)!)==null,"records: a record without FULL has no name");
            var merged=new Records();merged.LoadPlugins([("A.esm",Path.Combine(dir,"A.esm"))]);
            check(merged.FullName(merged.All["a.esm|000800"])=="Gun A","records: FULL in a plugin that is not localized is the text itself");
        }
        finally{try{Directory.Delete(dir,true);}catch(IOException){}}
    }
}
