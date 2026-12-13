using System.Numerics;
using FO4_Base_Library;

namespace FO4Preview;

// Body weight. Binary (0x5B1900, 0x5C24F0): the three MWGT weights (thin, muscular, fat) are not morphs. They scale
// the "_skin" bones of the skeleton, each by a blend of three scales the race lists for that bone. The race record
// holds, per sex, BSMP (sex) followed by pairs of BSMB (bone name) and BSMS (36 bytes: the bone's scale when thin,
// when muscular and when fat). A second list, BMMP with BSMB and a 16 byte BSMS (minimum Y, minimum Z, maximum Y,
// maximum Z), holds modifiers that the five MRSV region values of the NPC add to a bone's Y and Z scale.
public static class Fo4NpcBody
{
    /// <summary>The race's bone scales for a sex: bone name to its thin, muscular and fat scale.</summary>
    public static Dictionary<string,(Vector3 Thin,Vector3 Muscular,Vector3 Fat)> BoneScales(GameRecord race,bool female)
    {
        var map=new Dictionary<string,(Vector3,Vector3,Vector3)>(StringComparer.OrdinalIgnoreCase);
        int list=-1;string? bone=null;
        foreach(var field in race.Fields){
            // BSMP opens a scale list and BMMP a modifier list, each for the sex in its four bytes (0 male, 1 female).
            if(field.Tag=="BSMP"){list=field.UInt()==(female?1u:0u)?0:-1;bone=null;}
            else if(field.Tag=="BMMP"){list=-1;bone=null;}
            else if(field.Tag=="BSMB"&&list==0)bone=field.Text;
            else if(field.Tag=="BSMS"&&list==0&&bone!=null&&field.Bytes.Length>=36){
                Vector3 V(int at)=>new(field.Float(at),field.Float(at+4),field.Float(at+8));
                map[bone]=(V(0),V(12),V(24));bone=null;
            }
        }
        return map;
    }
    /// <summary>The race's bone modifiers for a sex: bone name to minimum Y, minimum Z, maximum Y, maximum Z.</summary>
    public static Dictionary<string,(float MinY,float MinZ,float MaxY,float MaxZ)> BoneModifiers(GameRecord race,bool female)
    {
        var map=new Dictionary<string,(float,float,float,float)>(StringComparer.OrdinalIgnoreCase);
        int list=-1;string? bone=null;
        foreach(var field in race.Fields){
            if(field.Tag=="BMMP"){list=field.UInt()==(female?1u:0u)?0:-1;bone=null;}
            else if(field.Tag=="BSMP"){list=-1;bone=null;}
            else if(field.Tag=="BSMB"&&list==0)bone=field.Text;
            else if(field.Tag=="BSMS"&&list==0&&bone!=null&&field.Bytes.Length>=16){map[bone]=(field.Float(0),field.Float(4),field.Float(8),field.Float(12));bone=null;}
        }
        return map;
    }
    /// <summary>The scale of one bone for the weights. With P the weights' point in the triangle whose corners are
    /// thin (0, 0.866), muscular (0.5, 0) and fat (1, 0.866), and m how close P is to the centre (1 at the centre, 0
    /// at 0.866 away): scale = thin*S0 + muscular*S1 + fat*S2 - m*((S0+S1+S2)/3 - 1). So equal weights give exactly 1.</summary>
    public static Vector3 Scale((Vector3 Thin,Vector3 Muscular,Vector3 Fat) s,float thin,float muscular,float fat)
    {
        const float H=0.8660254f;
        var p=thin*new Vector2(0,H)+muscular*new Vector2(0.5f,0)+fat*new Vector2(1,H);
        float m=(H-(p-new Vector2(0.5f,0.5773503f)).Length())/H;
        return thin*s.Thin+muscular*s.Muscular+fat*s.Fat-m*((s.Thin+s.Muscular+s.Fat)*0.333333f-Vector3.One);
    }
    /// <summary>The three weights the game uses for a record's MWGT values, where null is "not set" (FLT_MAX in the
    /// record): one missing weight is 1 minus the other two. With all three missing the game picks a random point per
    /// placed actor, so there is no single answer for the base NPC; one third each is used and
    /// <paramref name="note"/> says so.</summary>
    public static float[] Weights(float?[] record,out string note)
    {
        note="";int missing=record.Count(w=>w==null);
        if(missing==0)return [record[0]!.Value,record[1]!.Value,record[2]!.Value];
        if(missing==3){note="The record sets no body weights: the game rolls a random build for each placed actor. The preview uses one third thin, muscular and fat, which leaves the body at its authored shape.";return [1/3f,1/3f,1/3f];}
        float known=record.Sum(w=>w??0);float rest=Math.Clamp(1-known,0,1)/missing;
        note=missing==1?"One body weight is not set in the record; it is 1 minus the other two.":"Two body weights are not set in the record; they share what the third leaves (assumed).";
        return record.Select(w=>w??rest).ToArray();
    }
    /// <summary>The scale of every "_skin" bone the race lists, for the weights. Bones whose scale comes out as 1 are
    /// left out, as the game skips them.</summary>
    public static Dictionary<string,Vector3> Pose(GameRecord race,bool female,float[] weights)
    {
        var result=new Dictionary<string,Vector3>(StringComparer.OrdinalIgnoreCase);
        foreach(var (bone,scales) in BoneScales(race,female)){
            if(bone.Length<=5||!bone.EndsWith("_skin",StringComparison.OrdinalIgnoreCase))continue;
            var scale=Scale(scales,weights[0],weights[1],weights[2]);
            if((scale-Vector3.One).Length()<1e-5f)continue;
            result[bone]=scale;
        }
        return result;
    }
    /// <summary>Writes the bone scales into the skeleton's appearance layer, which stays under whatever clip plays.
    /// Returns how many of the bones the skeleton has.</summary>
    public static int Apply(SkeletonInstance skeleton,IReadOnlyDictionary<string,Vector3> scales,float height=1)
    {
        var pose=new Poses_class{Name="Actor height and body weights",Source=Poses_class.Pose_Source_Enum.None,Transforms=new(StringComparer.OrdinalIgnoreCase)};int applied=0;
        foreach(var (bone,scale) in scales){
            if(!skeleton.SkeletonDictionary.ContainsKey(bone))continue;
            pose.Transforms[bone]=new PoseTransformData{ScaleX=scale.X,ScaleY=scale.Y,ScaleZ=scale.Z};applied++;
        }
        // The actor's height is a uniform scale of the skeleton's root, which every bone under it follows.
        if(MathF.Abs(height-1)>1e-4f&&skeleton.SkeletonStructure.FirstOrDefault(b=>b.Parent==null) is {} root)pose.Transforms[root.BoneName]=new PoseTransformData{Scale=height};
        skeleton.ApplyBoneMorphPose(pose.Transforms.Count>0?pose:null);
        return applied;
    }
}
