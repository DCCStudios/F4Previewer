using FO4_Base_Library;
using NiflySharp.Blocks;

namespace FO4Preview;

/// <summary>One shape of a baked FaceGeom NIF as the file describes it.</summary>
public sealed class Fo4FaceGeomShape
{
    public string Name="",Block="",Shader="",Material="";public int Vertices,Triangles;public bool Skinned;public string[] Bones=[];
    public string ShaderType="";public uint Flags1,Flags2;public string[] Textures=[];public float[]? SkinTint,HairTint;public float Alpha=1;public string? AlphaProperty;
}

// Reads what a baked FaceGeom NIF holds. Established on Fallout4.esm\00002F1E.NIF (Piper) and 00019FDA.NIF: a root
// NiNode with one NiNode per skin bone as a direct child (each at its bind position in actor space), and a node
// "BSFaceGenNiNodeSkinned" holding one BSSubIndexTriShape per head part, named after the HDPT EditorID and skinned
// to those bone nodes. No shape names a material file; each shader carries its own texture set and values.
public static class Fo4FaceGeom
{
    public static List<Fo4FaceGeomShape> Describe(Assets assets,string path)
    {
        var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(assets.Read(path));return Describe(nif);
    }
    public static List<Fo4FaceGeomShape> Describe(Nifcontent_Class_Manolo nif)
    {
        var list=new List<Fo4FaceGeomShape>();
        foreach(var block in nif.Blocks){
            if(block is not NiflySharp.INiShape shape)continue;
            var row=new Fo4FaceGeomShape{Name=(block as NiObjectNET)?.Name?.String??"",Block=block.GetType().Name,Vertices=shape.VertexCount,Triangles=shape.TriangleCount,Skinned=shape.SkinInstanceRef!=null&&shape.SkinInstanceRef.Index>=0};
            if(nif.GetBlock(shape.SkinInstanceRef) is BSSkin_Instance skin)row.Bones=skin.Bones.Indices.Select(i=>i>=0&&i<nif.Blocks.Count?(nif.Blocks[i] as NiAVObject)?.Name?.String??"":"").ToArray();
            var shader=nif.GetBlock(shape.ShaderPropertyRef);
            row.Shader=shader?.GetType().Name??"";row.Material=(shader as NiObjectNET)?.Name?.String??"";
            if(shader is BSLightingShaderProperty lit){
                row.ShaderType=lit.ShaderType_SK_FO4.ToString();row.Flags1=(uint)lit.ShaderFlags_F4SPF1;row.Flags2=(uint)lit.ShaderFlags_F4SPF2;row.Alpha=lit.Alpha;
                if(nif.GetBlock(lit.TextureSetRef) is BSShaderTextureSet set)row.Textures=set.Textures.Select(t=>t.Content??"").ToArray();
                if(lit.IsTypeSkinTint)row.SkinTint=[lit.SkinTintColor.R,lit.SkinTintColor.G,lit.SkinTintColor.B];
                if(lit.IsTypeHairTint)row.HairTint=[lit.HairTintColor.R,lit.HairTintColor.G,lit.HairTintColor.B];
            }else if(shader is BSEffectShaderProperty effect){
                row.Flags1=(uint)effect.ShaderFlags_F4SPF1;row.Flags2=(uint)effect.ShaderFlags_F4SPF2;row.Textures=[effect.SourceTexture?.Content??""];
            }
            if(nif.GetBlock(shape.AlphaPropertyRef) is NiAlphaProperty alpha)row.AlphaProperty=$"flags 0x{alpha.Flags.Value:X} threshold {alpha.Threshold}";
            list.Add(row);
        }
        return list;
    }
}
