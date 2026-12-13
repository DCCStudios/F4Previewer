using System.Text;

namespace FO4Preview;

// Fo4Records decoders on hand-built subrecords: OMOD DATA, an object template, and MSWP. Layouts are the ones the
// summaries in Fo4Records.cs give. Records are put straight into a Records dictionary, no plugin file.
internal static class Fo4TestsDecoders
{
    static byte[] U(uint v)=>BitConverter.GetBytes(v);
    static byte[] Z(string text)=>[..Encoding.ASCII.GetBytes(text),0];
    static GameRecord Add(Records records,string kind,uint id,params Field[] fields)
    {
        var r=new GameRecord{Kind=kind,Plugin="T.esp",Id=id,Masters=["Fallout4.esm"]};r.Key=r.Reference(id);r.Fields=[..fields];records.All[r.Key]=r;return r;
    }
    static byte[] Include(uint form,byte index,bool optional,bool dontUseAll)=>[..U(form),index,(byte)(optional?1:0),(byte)(dontUseAll?1:0)];
    static byte[] Property(byte type,byte function,ushort target,uint v1,uint v2,float step)=>[type,0,0,0,function,0,0,0,..BitConverter.GetBytes(target),0,0,..U(v1),..U(v2),..BitConverter.GetBytes(step)];

    public static void Run(Action<bool,string> check)
    {
        var records=new Records();
        // OMOD: two includes, two properties, WEAP target, attach point Fallout4.esm 0x1234, two attach parent slots, one item.
        byte[] data=[..U(2),..U(2),1,0,..Encoding.ASCII.GetBytes("WEAP"),3,5,..U(0x00001234),..U(2),..U(0x00002000),..U(0x01000F00),..U(1),..new byte[8],
            ..Include(0x00003000,7,true,false),..Include(0x01000F01,1,false,true),
            ..Property(1,1,24,BitConverter.SingleToUInt32Bits(1.5f),BitConverter.SingleToUInt32Bits(0.25f),0.5f),..Property(4,2,31,0x00004000,9,0)];
        var omodRecord=Add(records,"OMOD",0x01000E00,new("EDID",Z("mod_Test")),new("DATA",data),new("MODL",Z("Weapons/Test/Barrel.nif")));
        var fo4=Fo4Records.For(records);
        var mod=fo4.Omod(omodRecord.Key);
        check(mod!=null&&mod.Error==null&&mod.Note==null,"decoders: OMOD DATA reads with no error or note ("+mod?.Error+mod?.Note+")");
        if(mod!=null&&mod.Error==null){
            check(mod.FormType=="WEAP"&&mod.MaxRank==3&&mod.LevelTierScaledOffset==5,"decoders: OMOD target form type, max rank and level tier offset");
            check(mod.AttachPoint=="fallout4.esm|001234","decoders: OMOD attach point resolves through master 00 (got "+mod.AttachPoint+")");
            check(mod.AttachParentSlots.SequenceEqual(["fallout4.esm|002000","t.esp|000F00"]),"decoders: OMOD attach parent slots, one from the master and one from the plugin");
            check(mod.Includes.Length==2&&mod.Includes[0]==new Fo4Include("fallout4.esm|003000",7,true,false)&&mod.Includes[1]==new Fo4Include("t.esp|000F01",1,false,true),"decoders: OMOD includes are 7 bytes with level, optional and don't-use-all");
            check(mod.Properties.Length==2&&mod.Properties[0] is {ValueType:Fo4ValueType.Float,Function:1,Target:24,Step:0.5f,FormKey:null}&&mod.Properties[0].Float1==1.5f&&mod.Properties[0].Float2==0.25f&&mod.Properties[0].FunctionName=="MUL+ADD","decoders: OMOD float property, 24 bytes, MUL+ADD");
            check(mod.Properties.Length==2&&mod.Properties[1] is {ValueType:Fo4ValueType.FormInt,Function:2,Target:31,Raw2:9,FormKey:"fallout4.esm|004000",IsForm:true}&&mod.Properties[1].FunctionName=="ADD","decoders: OMOD form property resolves its form and names ADD");
            check(mod.Model==@"meshes\weapons\test\barrel.nif","decoders: OMOD model path gains meshes\\ and is lower case with backslashes (got "+mod.Model+")");
        }
        // Object template: OBTE, combination 0 default with one keyword, combination 1 with parent 0 and two keywords
        // and one property, STOP.
        byte[] Combo(bool isDefault,short parent,uint[] keywords,byte[] tail,int includes,int properties)=>[..U((uint)includes),..U((uint)properties),1,0,50,0,..BitConverter.GetBytes(parent),(byte)(isDefault?1:0),(byte)keywords.Length,..keywords.SelectMany(U),2,4,..tail];
        var weapon=Add(records,"WEAP",0x01000A00,new("EDID",Z("TestGun")),new("OBTE",U(2)),new("FULL",U(77)),new("OBTS",Combo(true,-1,[0x00005000],[],0,0)),
            new("OBTF",[]),new("OBTS",Combo(false,0,[0x00005001,0x01000F02],Property(2,2,10,1,0,0),0,1)),new("STOP",[]));
        var moddable=Fo4Records.For(records).Moddable(weapon.Key);
        check(moddable!=null&&moddable.Error==null&&moddable.Combinations.Length==2,"decoders: object template gives two combinations ("+moddable?.Error+")");
        if(moddable!=null&&moddable.Combinations.Length==2){
            var (c0,c1)=(moddable.Combinations[0],moddable.Combinations[1]);
            check(c0.Default&&!c1.Default,"decoders: default flag on the first combination only");
            check(c0.Parent==-1&&c1.Parent==0,"decoders: parent combination index -1 and 0");
            check(c0.Keywords.SequenceEqual(["fallout4.esm|005000"])&&c1.Keywords.SequenceEqual(["fallout4.esm|005001","t.esp|000F02"]),"decoders: combination keywords resolve");
            check(c0.NameId==77&&!c0.EditorOnlyName&&c1.EditorOnlyName&&c1.NameId==0,"decoders: FULL name id and OBTF editor-only flag belong to the combination that follows");
            check(c0.LevelMin==1&&c0.LevelMax==50&&c0.MinLevelForRanks==2&&c0.AltLevelsPerTier==4,"decoders: combination levels");
            check(c1.Properties.Length==1&&c1.Properties[0] is {ValueType:Fo4ValueType.Bool,Function:2,Target:10}&&c1.Properties[0].FunctionName=="OR","decoders: combination bool property names OR");
        }
        // MSWP: FNAM folder first, then a substitution with a colour index and one without.
        var swapRecord=Add(records,"MSWP",0x01000B00,new("EDID",Z("SwapTest")),new("FNAM",Z("Folder")),new("BNAM",Z(@"Weapons\A.BGSM")),new("SNAM",Z(@"Weapons\A_Rust.BGSM")),new("CNAM",BitConverter.GetBytes(0.75f)),
            new("BNAM",Z("weapons/b.bgsm")),new("SNAM",Z("weapons/b_clean.bgsm")));
        var swap=Fo4Records.For(records).MaterialSwap(swapRecord.Key);
        check(swap!=null&&swap.Substitutions.Count==2,"decoders: MSWP gives two substitutions, FNAM before the first BNAM is not one");
        if(swap!=null&&swap.Substitutions.Count==2){
            check(swap.Substitutions[0]==new Fo4Substitution(@"Weapons\A.BGSM",@"Weapons\A_Rust.BGSM",0.75f),"decoders: first substitution keeps paths as written and has colour index 0.75");
            check(swap.Substitutions[1].ColorIndex==null&&swap.Substitutions[1].Replacement=="weapons/b_clean.bgsm","decoders: second substitution has no colour index; the first one's does not carry over");
            check(Fo4Records.MaterialKey(swap.Substitutions[1].Original)==Fo4Records.MaterialKey(@"Materials\Weapons\B.BGSM"),"decoders: an MSWP path and a NIF path compare equal through MaterialKey");
        }
        check(Fo4Records.For(records).MaterialSwap(weapon.Key)==null&&Fo4Records.For(records).Omod("t.esp|FFFFFF")==null,"decoders: a key of the wrong kind or a missing key gives null");
    }
}
