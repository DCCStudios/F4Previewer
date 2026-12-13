using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using FO4_Base_Library;

namespace FO4Preview;

/// <summary>The face textures of a run-time head: the face texture set with the actor's region swaps and tint layers
/// composited, as BGRA pixels, and the game paths they were registered under for the renderer.</summary>
public sealed class Fo4FaceComposite
{
    public int Width,Height,NormalWidth,NormalHeight,SpecularWidth,SpecularHeight;public byte[]? Diffuse,Normal,Specular;
    public string? DiffusePath,NormalPath,SpecularPath;
    public int Layers,LayersWithOpacity,RegionSwaps;public double Seconds;
    public List<string> Notes=[];
}
/// <summary>A composited face diffuse measured against the baked one of the same actor.</summary>
public sealed class Fo4FaceTextureComparison
{
    public string Baked="";public int Width,Height;public bool Resampled;
    /// <summary>Mean absolute difference per channel, 0..255, over the whole texture and over the pixels the head
    /// mesh uses (the texture's face area, where the base texture is not flat).</summary>
    public double MeanRed,MeanGreen,MeanBlue,MeanAlpha,Max;public double PixelsOver16Percent;
    public string? DifferenceImage,CompositeImage,BakedImage;
}

// Run-time face textures (Fo4NpcRules, run-time head): the engine library's CPU compositor fed by its own tint
// builder. The CPU compositor is used because it touches no GL state; the renderer then loads the result as it
// loads any other texture, from a file registered under a game path.
public static class Fo4NpcFaceTextures
{
    static string CacheFolder=>Path.Combine(Path.GetTempPath(),"FO4AnimationPreviewer","face-textures");
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,FaceTintCpuCompositor.DecodedTex> decodeCache=new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Composites the face textures of a look. Null when the look has no face texture set to start from.</summary>
    public static Fo4FaceComposite? Compose(Fo4NpcLooks looks,Assets assets,Fo4NpcLook look)
    {
        var face=look.FaceTexture;
        if(face==null||face.Diffuse.Length==0||!assets.Exists(face.Diffuse))return null;
        var watch=System.Diagnostics.Stopwatch.StartNew();var result=new Fo4FaceComposite();
        byte[]? Bytes(string path){if(path.Length==0)return null;if(!assets.Exists(path)){result.Notes.Add("face texture missing: "+path);return null;}return assets.Read(path);}
        byte[] diffuse=assets.Read(face.Diffuse);byte[]? normal=Bytes(face.Normal),specular=Bytes(face.Specular);
        var cache=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        var inputs=looks.TintInputs(look,cache);
        var layers=inputs?.Layers??[];var swaps=inputs?.RegionSwaps??[];
        result.Layers=layers.Count;result.LayersWithOpacity=layers.Count(l=>l.Opacity>0);
        // The builder lists every tint option of the race, most at opacity 0. A layer at opacity 0 composes to no
        // change (FaceTintInputBuilder says so where it keeps them), so they are left out here: a modded race with
        // hundreds of options otherwise costs a texture decode and a full pass each.
        layers=layers.Where(l=>l.Opacity>0).ToList();swaps=swaps.Where(w=>w.Intensity>0).ToList();result.RegionSwaps=swaps.Count;
        var composed=FaceTintCpuCompositor.ComposeCpuPipeline(diffuse,normal,specular,layers,swaps,null,face.Diffuse,face.Normal.Length>0?face.Normal:null,face.Specular.Length>0?face.Specular:null,false,decodeCache);
        if(composed.Diffuse?.Bgra==null){result.Notes.Add("the compositor returned no diffuse");return null;}
        result.Width=composed.Diffuse.Width;result.Height=composed.Diffuse.Height;result.Diffuse=composed.Diffuse.Bgra;result.Normal=composed.Normal?.Bgra;result.Specular=composed.Specular?.Bgra;
        result.NormalWidth=composed.Normal?.Width??0;result.NormalHeight=composed.Normal?.Height??0;result.SpecularWidth=composed.Specular?.Width??0;result.SpecularHeight=composed.Specular?.Height??0;
        // Bounded: the decoded tint textures of one face are tens of megabytes.
        if(decodeCache.Count>400)decodeCache.Clear();
        result.Seconds=watch.Elapsed.TotalSeconds;
        return result;
    }
    /// <summary>Writes the composite as DDS files into the temp folder and registers them under game paths of their
    /// own, so the renderer and the mounted file list find them like any texture. The name carries a hash of the
    /// pixels: a changed composite gets a new path and never meets a cached texture of the old one.</summary>
    public static void Register(Assets assets,Fo4NpcLook look,Fo4FaceComposite composite)
    {
        Directory.CreateDirectory(CacheFolder);
        try{foreach(string old in Directory.EnumerateFiles(CacheFolder,"*.dds"))if(File.GetLastWriteTimeUtc(old)<DateTime.UtcNow.AddDays(-2))File.Delete(old);}catch(IOException){}catch(UnauthorizedAccessException){}
        string id=new string(look.TraitsFrom.Where(char.IsLetterOrDigit).Take(40).ToArray());
        string? One(byte[]? pixels,int width,int height,string suffix){
            if(pixels==null||pixels.Length!=width*height*4)return null;
            string hash=Convert.ToHexString(SHA1.HashData(pixels),0,6);
            string name=$"{id}_{hash}{suffix}.dds";string file=Path.Combine(CacheFolder,name);
            if(!File.Exists(file)){
                byte[] dds=DirectXTextureConversionHelper.Bgra32BytesToDdsBytes(width,height,pixels,DirectXTextureConversionHelper.DxgiFormatB8G8R8A8Unorm,generateMipMaps:true);
                File.WriteAllBytes(file,dds);
            }
            string game=$@"textures\actors\character\facecustomization\_preview\{name}";
            assets.External[game]=file;FilesDictionary_class.Dictionary[game]=new(){FullPath=file,BA2File="",Index=-1};
            return game;
        }
        composite.DiffusePath=One(composite.Diffuse,composite.Width,composite.Height,"_d");
        composite.NormalPath=One(composite.Normal,composite.NormalWidth,composite.NormalHeight,"_msn");
        composite.SpecularPath=One(composite.Specular,composite.SpecularWidth,composite.SpecularHeight,"_s");
    }
    /// <summary>Decodes a DDS to BGRA pixels at its full size.</summary>
    public static (byte[] Bgra,int Width,int Height)? Decode(byte[] dds)
    {
        var texture=DirectXTexWrapperCLI.Loader.ConvertForBitmap(dds);
        if(texture==null||!texture.Loaded||texture.Levels==null||texture.Levels.Count==0||texture.Levels[0]?.Data==null)return null;
        var level=texture.Levels[0];return (level.Data,level.Width,level.Height);
    }
    public static void SavePng(string file,byte[] bgra,int width,int height,bool opaque=true)
    {
        using var bitmap=new Bitmap(width,height,PixelFormat.Format32bppArgb);
        var data=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
        try{
            byte[] row=new byte[width*4];
            for(int y=0;y<height;y++){
                Buffer.BlockCopy(bgra,y*width*4,row,0,row.Length);
                if(opaque)for(int x=3;x<row.Length;x+=4)row[x]=255;
                System.Runtime.InteropServices.Marshal.Copy(row,0,data.Scan0+y*data.Stride,row.Length);
            }
        }finally{bitmap.UnlockBits(data);}
        bitmap.Save(file,ImageFormat.Png);
    }
    /// <summary>Per-pixel difference between a composited diffuse and the baked diffuse of the same actor. The baked
    /// texture is block compressed, so a few levels of difference are the compression's.</summary>
    public static Fo4FaceTextureComparison? Compare(Assets assets,Fo4NpcLook look,Fo4FaceComposite composite,string? imageFolder=null,string? stem=null)
    {
        if(composite.Diffuse==null||!look.Baked.DiffuseExists)return null;
        if(Decode(assets.Read(look.Baked.Diffuse)) is not {} baked)return null;
        var comparison=new Fo4FaceTextureComparison{Baked=look.Baked.Diffuse,Width=composite.Width,Height=composite.Height};
        byte[] reference=baked.Bgra;
        if(baked.Width!=composite.Width||baked.Height!=composite.Height){reference=FaceTintCpuCompositor.ResampleBgra(baked.Bgra,baked.Width,baked.Height,composite.Width,composite.Height);comparison.Resampled=true;}
        int pixels=composite.Width*composite.Height;long b=0,g=0,r=0,a=0;int max=0;long over=0;
        byte[] difference=new byte[pixels*4];
        for(int i=0;i<pixels;i++){
            int o=i*4;int db=Math.Abs(composite.Diffuse[o]-reference[o]),dg=Math.Abs(composite.Diffuse[o+1]-reference[o+1]),dr=Math.Abs(composite.Diffuse[o+2]-reference[o+2]),da=Math.Abs(composite.Diffuse[o+3]-reference[o+3]);
            b+=db;g+=dg;r+=dr;a+=da;int m=Math.Max(db,Math.Max(dg,dr));if(m>max)max=m;if(m>40)over++;
            // The difference image shows four times the difference, so 64 levels read as white.
            difference[o]=(byte)Math.Min(255,db*4);difference[o+1]=(byte)Math.Min(255,dg*4);difference[o+2]=(byte)Math.Min(255,dr*4);difference[o+3]=255;
        }
        comparison.MeanBlue=b/(double)pixels;comparison.MeanGreen=g/(double)pixels;comparison.MeanRed=r/(double)pixels;comparison.MeanAlpha=a/(double)pixels;comparison.Max=max;comparison.PixelsOver16Percent=100.0*over/pixels;
        if(imageFolder!=null&&stem!=null){
            Directory.CreateDirectory(imageFolder);
            comparison.DifferenceImage=Path.Combine(imageFolder,stem+"-face-difference-x4.png");SavePng(comparison.DifferenceImage,difference,composite.Width,composite.Height);
            comparison.CompositeImage=Path.Combine(imageFolder,stem+"-face-composited.png");SavePng(comparison.CompositeImage,composite.Diffuse,composite.Width,composite.Height);
            comparison.BakedImage=Path.Combine(imageFolder,stem+"-face-baked.png");SavePng(comparison.BakedImage,reference,composite.Width,composite.Height);
        }
        return comparison;
    }
}
