using FO4_Base_Library;
using NiflySharp.Blocks;

namespace FO4Preview;

public static class MaterialOverrides
{
    public static int Apply(Nifcontent_Class_Manolo nif,string[]? allTextures=null,string[]? skinTextures=null)
    {
        int changed=0;
        foreach(var shader in nif.Blocks.OfType<BSLightingShaderProperty>().ToArray()){
            var textures=allTextures??(shader.IsTypeSkinTint?skinTextures:null);
            if(textures==null)continue;
            // Detach the texture set: an untouched armor shader may share the original block.
            var replacement=new BSShaderTextureSet {
                Textures=textures.Select(t=>new NiflySharp.NiString4(t)).ToList()
            };
            shader.TextureSetRef=new(nif.AddBlock(replacement));
            changed++;
        }
        return changed;
    }
    // A material path as the game compares them: backslashes, lower case, without a leading data\ or materials\.
    public static string MaterialKey(string? path)
    {
        string key=Assets.Normalize(path??"").Trim().ToLowerInvariant();
        if(key.StartsWith(@"data\"))key=key[5..];
        int at=key.IndexOf(@"materials\",StringComparison.Ordinal);
        return at>=0?key[(at+10)..]:key;
    }
    // Fallout 4 material swap: every shader whose BGSM / BGEM name is a key of the map gets the replacement path, before
    // the shape resolves its material. Returns how many shaders changed.
    public static int SwapMaterials(Nifcontent_Class_Manolo nif,IReadOnlyDictionary<string,string> swaps)
    {
        var byKey=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var (from,to) in swaps)byKey[MaterialKey(from)]=to;
        int changed=0;
        foreach(var shader in nif.Blocks.OfType<NiflySharp.Blocks.BSShaderProperty>()){
            string name=shader.Name?.String??"";
            if(name.Length==0||!byKey.TryGetValue(MaterialKey(name),out var replacement))continue;
            string path=Assets.Normalize(replacement);
            shader.Name=new NiflySharp.NiStringRef(path.StartsWith(@"materials\",StringComparison.OrdinalIgnoreCase)?path:@"materials\"+path);changed++;
        }
        return changed;
    }
}