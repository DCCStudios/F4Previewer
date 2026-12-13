using System.Buffers.Binary;
using FO4_Base_Library;

namespace FO4Preview;

// Game lighting: the light a Fallout 4 weather gives at an hour of the day, and the tone curve of its imagespace,
// handed to the engine's GameLighting so the mesh shader lights and tonemaps as the game's shaders do.
//
// Record layouts, read from Fallout4.esm:
//   WTHR NAM0  608 bytes = 19 colour types x 8 times x RGBA bytes
//   WTHR DALC  8 subrecords of 32 bytes: six RGBA colours, an RGBA specular colour, a float fresnel power
//   WTHR IMSP  8 IMGS FormIDs, one per time
//   CLMT TNAM  sunrise begin, sunrise end, sunset begin, sunset end in units of 10 minutes; WLST lists its weathers
//   IMGS HNAM  9 floats: eye adapt speed, tonemap E, bloom threshold, bloom scale, auto exposure max, auto exposure
//              min, sunlight scale, sky scale, middle gray
//   IMGS CNAM  saturation, brightness, contrast; TNAM tint amount, r, g, b; TX00 the colour table texture
// The 8 times are sunrise, day, sunset, night, early sunrise, late sunrise, early sunset, late sunset.

/// <summary>An IMGS record's tone values.</summary>
public sealed record Fo4ImageSpace(string EditorId,float TonemapE,float ExposureMax,float ExposureMin,float SunlightScale,float SkyScale,float MiddleGray,float Saturation,float Brightness,float Contrast,float TintAmount,float TintR,float TintG,float TintB,string? Lut)
{
    public static readonly Fo4ImageSpace Neutral=new("(no imagespace)",.02f,1,1,1,1,.18f,1,1,1,0,1,1,1,null);
    public static Fo4ImageSpace Read(GameRecord r)
    {
        var n=Neutral;var h=r.First("HNAM");var c=r.First("CNAM");var t=r.First("TNAM");
        return new(r.EditorId,
            h?.Bytes.Length>=36?h.Float(4):n.TonemapE,h?.Bytes.Length>=36?h.Float(16):n.ExposureMax,h?.Bytes.Length>=36?h.Float(20):n.ExposureMin,
            h?.Bytes.Length>=36?h.Float(24):n.SunlightScale,h?.Bytes.Length>=36?h.Float(28):n.SkyScale,h?.Bytes.Length>=36?h.Float(32):n.MiddleGray,
            c?.Bytes.Length>=12?c.Float(0):1,c?.Bytes.Length>=12?c.Float(4):1,c?.Bytes.Length>=12?c.Float(8):1,
            t?.Bytes.Length>=16?t.Float(0):0,t?.Bytes.Length>=16?t.Float(4):1,t?.Bytes.Length>=16?t.Float(8):1,t?.Bytes.Length>=16?t.Float(12):1,
            r.First("TX00")?.Text is {Length:>0} lut?PluginReader.GamePath(lut,"textures"):null);
    }
}

/// <summary>The parts of a WTHR record that light a model.</summary>
public sealed class Fo4Weather
{
    public const int Times=8,ColorTypes=19,Sunlight=4;
    public static readonly string[] TimeNames=["sunrise","day","sunset","night","early sunrise","late sunrise","early sunset","late sunset"];
    public required GameRecord Record;
    public string EditorId=>Record.EditorId;
    /// <summary>NAM0 [type, time], sRGB 0..1.</summary>
    public readonly (float R,float G,float B)[,] Colors=new (float,float,float)[ColorTypes,Times];
    /// <summary>DALC per time: the six colours in file order, sRGB 0..1; null when the weather has fewer.</summary>
    public readonly (float R,float G,float B)[]?[] Ambient=new (float,float,float)[]?[Times];
    public readonly Fo4ImageSpace?[] ImageSpaces=new Fo4ImageSpace?[Times];
    /// <summary>Sunrise begin and end, sunset begin and end, in hours.</summary>
    public double[] Hours=[5,9,17,21];
    public string Climate="(no climate lists it; 5:00, 9:00, 17:00, 21:00)";
    public override string ToString()=>$"{EditorId}  [{Record.Plugin}]";

    public static Fo4Weather Read(GameRecord r,Records records)
    {
        var w=new Fo4Weather{Record=r};
        if(r.First("NAM0") is {} nam0)for(int type=0;type<ColorTypes;type++)for(int time=0;time<Times;time++){int at=(type*Times+time)*4;if(at+3<nam0.Bytes.Length)w.Colors[type,time]=(nam0.Bytes[at]/255f,nam0.Bytes[at+1]/255f,nam0.Bytes[at+2]/255f);}
        int dalc=0;
        foreach(var f in r.All("DALC")){if(dalc<Times&&f.Bytes.Length>=24)w.Ambient[dalc]=Enumerable.Range(0,6).Select(i=>(f.Bytes[i*4]/255f,f.Bytes[i*4+1]/255f,f.Bytes[i*4+2]/255f)).ToArray();dalc++;}
        if(r.First("IMSP") is {} imsp)for(int time=0;time<Times&&time*4+4<=imsp.Bytes.Length;time++)if(records.Resolve(r,imsp.UInt(time*4)) is {Kind:"IMGS"} image)w.ImageSpaces[time]=Fo4ImageSpace.Read(image);
        foreach(var climate in records.Of("CLMT")){
            if(climate.First("WLST") is not {} list||climate.First("TNAM") is not {Bytes.Length:>=4} tnam)continue;
            bool lists=false;for(int at=0;at+12<=list.Bytes.Length&&!lists;at+=12)lists=records.Resolve(climate,list.UInt(at))==r;
            if(!lists)continue;
            w.Hours=[tnam.Bytes[0]/6.0,tnam.Bytes[1]/6.0,tnam.Bytes[2]/6.0,tnam.Bytes[3]/6.0];w.Climate=climate.EditorId;break;
        }
        return w;
    }
}

/// <summary>What the game would light and tonemap with: a weather at an hour.</summary>
public sealed class Fo4GameLight
{
    public float SunAzimuthDeg,SunElevationDeg,Exposure,AverageLuminance;
    public bool Night;
    /// <summary>The character rim light's scale, 3 x 0.02 x (average luminance x 96 + 1.5); 0 when off.</summary>
    public float CharacterLight;
    public OpenTK.Mathematics.Vector3 SunColor;
    public OpenTK.Mathematics.Vector4 AmbientR,AmbientG,AmbientB;
    public Fo4ImageSpace Image=Fo4ImageSpace.Neutral;
    public byte[]? Lut;
    public readonly List<string> Lines=[];
}

public static class Fo4GameLighting
{
    /// <summary>The weathers of the loaded records, by EditorID.</summary>
    public static List<Fo4Weather> Weathers(Records records)=>records.Of("WTHR").Select(r=>Fo4Weather.Read(r,records)).ToList();

    // Sky::... 653280 / 656340 / 658090 / 658210 in the 1.10.163 exe (E:\tmp\fo4prev\re-weather\NOTES.md): the night
    // set holds until sunrise begin minus fDaytimeColorExtension (0.5 h) and from sunset end plus it; each transition
    // is four equal linear segments through early, middle and late; only two sets are ever blended.
    const double DaytimeColorExtension=.5;
    /// <summary>How much of each of the 8 colour sets applies at <paramref name="hour"/>.</summary>
    public static float[] Weights(double hour,double[] hours)
    {
        hour=((hour%24)+24)%24;
        var keys=TimeKeys(hours);var w=new float[Fo4Weather.Times];
        if(hour<=keys[0].Hour||hour>=keys[^1].Hour){w[3]=1;return w;}
        for(int i=0;i+1<keys.Length;i++){
            var a=keys[i];var b=keys[i+1];
            if(hour<a.Hour||hour>b.Hour)continue;
            float t=(float)((hour-a.Hour)/Math.Max(b.Hour-a.Hour,1e-6));
            w[a.Set]+=1-t;w[b.Set]+=t;return w;
        }
        w[3]=1;return w;
    }

    // The hour at which each colour set is at full weight.
    static (double Hour,int Set)[] TimeKeys(double[] h)
    {
        double sb=Math.Max(h[0]-DaytimeColorExtension,0),se=h[1],ss=h[2],sn=Math.Min(h[3]+DaytimeColorExtension,23.99);
        double rise=(se-sb)/4,set=(sn-ss)/4;
        return [(sb,3),(sb+rise,4),(sb+rise*2,0),(sb+rise*3,5),(se,1),(ss,1),(ss+set,6),(ss+set*2,2),(ss+set*3,7),(sn,3)];
    }

    // Sun::Update 65AD1D..65B1DE: the sun runs a tent shaped path from east (+X) to west between R0 and S1, tilted
    // toward +Y by fSunYExtreme, and the same light runs it again over the night. The light's direction is that of
    // the sun with its up component held at fSunShadowMinAngle or more, so the light never comes from lower than
    // 27.6 degrees. The settings are the game's defaults; an INI can change them.
    const double SunAlphaTransTime=2,SunXExtreme=400,SunYExtreme=25,SunShadowMinAngle=30*.0174533;
    /// <summary>The directional light's direction at <paramref name="hour"/> as rig angles (azimuth 0 = north, +Y, growing
    /// toward east, +X; elevation above the horizon), and whether it is the night pass.</summary>
    public static (float AzimuthDeg,float ElevationDeg,bool Night) SunPosition(double hour,double[] hours)
    {
        hour=((hour%24)+24)%24;
        double r0=(hours[0]+hours[1])/2-SunAlphaTransTime/2,s1=(hours[2]+hours[3])/2+SunAlphaTransTime/2;
        bool day=hour>r0&&hour<s1;
        double x=day?(1-2*(hour-r0)/(s1-r0))*SunXExtreme:(2*((hour>=s1?hour-s1:24-s1+hour)/(24-(s1-r0)))-1)*SunXExtreme;
        double y=SunYExtreme,z=SunXExtreme-Math.Abs(x),length=Math.Sqrt(x*x+y*y+z*z);
        double dx=x/length,dy=y/length,dz=Math.Max(z/length,SunShadowMinAngle);
        double norm=Math.Sqrt(dx*dx+dy*dy+dz*dz);dx/=norm;dy/=norm;dz/=norm;
        double azimuth=Math.Atan2(dx,dy)*180/Math.PI;if(azimuth<0)azimuth+=360;
        return((float)azimuth,(float)(Math.Asin(Math.Clamp(dz,-1,1))*180/Math.PI),!day);
    }

    // 657AD0 and 657890: the exe mixes NAM0 colours in CIE Lab (D65), not on the bytes.
    static (double L,double A,double B) ToLab((float R,float G,float B) c)
    {
        static double Lin(double v)=>(v>.04045?Math.Pow((v+.055)*.947867,2.4):v*.0773994)*100;
        static double F(double t)=>t>.008856?Math.Cbrt(t):7.787*t+.137931;
        double r=Lin(c.R),g=Lin(c.G),b=Lin(c.B);
        double x=(.4124*r+.3576*g+.1805*b)*.0105211,y=(.2126*r+.7152*g+.0722*b)*.01,z=(.0193*r+.1192*g+.9505*b)*.00918417;
        return(116*F(y)-16,500*(F(x)-F(y)),200*(F(y)-F(z)));
    }
    static (float R,float G,float B) FromLab((double L,double A,double B) lab)
    {
        static double G(double t)=>t*t*t>.008856?t*t*t:(t-.137931)*.128419;
        static float Enc(double v)=>(float)Math.Clamp(v>.0031308?1.055*Math.Pow(v,.416667)-.055:12.92*v,0,1);
        double fy=(lab.L+16)*.00862069,fx=fy+lab.A*.002,fz=fy-lab.B*.005;
        double x=G(fx)*.95047,y=G(fy),z=G(fz)*1.08883;
        return(Enc(3.2406*x-1.5372*y-.4986*z),Enc(-.9689*x+1.8758*y+.0415*z),Enc(.0557*x-.2040*y+1.0570*z));
    }
    /// <summary>A NAM0 colour type at these weights, mixed the way the game does: in Lab, returned sRGB encoded.</summary>
    public static (float R,float G,float B) SkyColor(Fo4Weather weather,int type,float[] w)
    {
        double l=0,a=0,b=0;
        for(int t=0;t<Fo4Weather.Times;t++)if(w[t]>0){var lab=ToLab(weather.Colors[type,t]);l+=lab.L*w[t];a+=lab.A*w[t];b+=lab.B*w[t];}
        return FromLab((l,a,b));
    }

    const float CharacterRimStrength=.02f;
    static float Linear(float v)=>MathF.Pow(Math.Max(v,0),2.2f);

    /// <summary>Resolves the weather at an hour. <paramref name="exposure"/> null lets the scene estimate pick it inside
    /// the imagespace's range; <paramref name="assets"/> reads the colour table textures.</summary>
    public static Fo4GameLight Resolve(Fo4Weather weather,double hour,double? exposure,bool useLut,Assets? assets,double facing=0,bool characterLight=true)
    {
        var light=new Fo4GameLight();var w=Weights(hour,weather.Hours);
        string mix=string.Join(", ",Enumerable.Range(0,Fo4Weather.Times).Where(t=>w[t]>0).Select(t=>FormattableString.Invariant($"{Fo4Weather.TimeNames[t]} {w[t]*100:F0}%")));
        light.Lines.Add(FormattableString.Invariant($"weather {weather.EditorId} [{weather.Record.Plugin}], climate {weather.Climate}, hour {hour:0.##} = {mix}"));

        // Imagespace: the numeric values blend by the same weights.
        float Blend(Func<Fo4ImageSpace,float> pick){float sum=0;for(int t=0;t<Fo4Weather.Times;t++)if(w[t]>0)sum+=w[t]*pick(weather.ImageSpaces[t]??Fo4ImageSpace.Neutral);return sum;}
        var names=Enumerable.Range(0,Fo4Weather.Times).Where(t=>w[t]>0).Select(t=>(weather.ImageSpaces[t]??Fo4ImageSpace.Neutral).EditorId).Distinct().ToArray();
        // ImageSpaceEffectHDR::UpdateParams (2869A60) uses 0.02 for a tonemap E above 1.
        float tonemapE=Blend(i=>i.TonemapE);if(tonemapE>1)tonemapE=.02f;
        var image=light.Image=new Fo4ImageSpace(string.Join(" + ",names),tonemapE,Blend(i=>i.ExposureMax),Blend(i=>i.ExposureMin),Blend(i=>i.SunlightScale),Blend(i=>i.SkyScale),Blend(i=>i.MiddleGray),
            Blend(i=>i.Saturation),Blend(i=>i.Brightness),Blend(i=>i.Contrast),Blend(i=>i.TintAmount),Blend(i=>i.TintR),Blend(i=>i.TintG),Blend(i=>i.TintB),null);

        // Sun: NAM0 type 4, pow 2.2, times the imagespace's sunlight scale (BSDFLightShader::SetupGeometry 28C1330..28C13E8).
        var (r,g,b)=SkyColor(weather,Fo4Weather.Sunlight,w);
        light.SunColor=new OpenTK.Mathematics.Vector3(Linear(r),Linear(g),Linear(b))*image.SunlightScale;
        (light.SunAzimuthDeg,light.SunElevationDeg,light.Night)=SunPosition(hour,weather.Hours);
        // The scene's +Y is the way the character faces. Facing another compass direction turns the world's light
        // around the character the other way: the sun here, the ambient rows below.
        facing=((facing%360)+360)%360;light.SunAzimuthDeg=(float)(((light.SunAzimuthDeg-facing)%360+360)%360);

        // Ambient: the six DALC colours as the 3 x 4 matrix the sun shader multiplies with (N, 1).
        var six=new (float R,float G,float B)[6];bool anyAmbient=false;
        for(int t=0;t<Fo4Weather.Times;t++)if(w[t]>0&&weather.Ambient[t] is {} a){anyAmbient=true;for(int i=0;i<6;i++)six[i]=(six[i].R+a[i].R*w[t],six[i].G+a[i].G*w[t],six[i].B+a[i].B*w[t]);}
        if(!anyAmbient){var flat=SkyColor(weather,3,w);for(int i=0;i<6;i++)six[i]=flat;light.Lines.Add("ambient: the weather has no DALC for this time; its NAM0 ambient colour is used flat");}
        (light.AmbientR,light.AmbientG,light.AmbientB)=AmbientRows(six);
        if(facing!=0){
            float cos=MathF.Cos((float)(facing*Math.PI/180)),sin=MathF.Sin((float)(facing*Math.PI/180));
            OpenTK.Mathematics.Vector4 Turn(OpenTK.Mathematics.Vector4 row)=>new(row.X*cos-row.Y*sin,row.X*sin+row.Y*cos,row.Z,row.W);
            light.AmbientR=Turn(light.AmbientR);light.AmbientG=Turn(light.AmbientG);light.AmbientB=Turn(light.AmbientB);
            light.Lines.Add(FormattableString.Invariant($"character faces {facing:F0} degrees from north; the light is turned to match"));
        }

        // Exposure: clamp(middle gray / (average luminance + 0.001), min, max). The game measures the frame; here the
        // average is that of a 20% grey ground under this light.
        var up=new OpenTK.Mathematics.Vector3(Channel(light.AmbientR,0,0,1),Channel(light.AmbientG,0,0,1),Channel(light.AmbientB,0,0,1));
        var ground=(light.SunColor*MathF.Max(MathF.Sin(light.SunElevationDeg*MathF.PI/180),0)+up)*.2f;
        light.AverageLuminance=ground.X*.2125f+ground.Y*.7154f+ground.Z*.0721f;
        float low=Math.Min(image.ExposureMin,image.ExposureMax),high=Math.Max(image.ExposureMin,image.ExposureMax);
        float auto=Math.Clamp(image.MiddleGray/(light.AverageLuminance+.001f),low,high);
        light.Exposure=exposure is {} chosen?(float)chosen:auto;
        // Character light (shader blob 3235): rim strength 0.02 is the State constructor's default (27D605F).
        light.CharacterLight=characterLight?3*CharacterRimStrength*(light.AverageLuminance*96+1.5f):0;
        light.Lines.Add(characterLight?FormattableString.Invariant($"character rim light: scale {light.CharacterLight:0.###} (rim strength {CharacterRimStrength}, average luminance {light.AverageLuminance:0.###})"):"character rim light: off");

        // Colour table: the tables of the blended times, mixed by weight (the game's pass sums up to four by weight).
        if(useLut&&assets!=null){
            var sum=new float[256*16*4];float total=0;var used=new List<string>();
            for(int t=0;t<Fo4Weather.Times;t++){
                if(w[t]<=0||weather.ImageSpaces[t]?.Lut is not {} path)continue;
                try{var pixels=ReadLut(assets.Read(path));for(int i=0;i<sum.Length;i++)sum[i]+=pixels[i]*w[t];total+=w[t];if(!used.Contains(path))used.Add(path);}
                catch(Exception ex){light.Lines.Add($"colour table {path}: {ex.Message}; left out");}
            }
            if(total>0){light.Lut=new byte[sum.Length];for(int i=0;i<sum.Length;i++)light.Lut[i]=(byte)Math.Clamp(MathF.Round(sum[i]/total),0,255);light.Lines.Add("colour table: "+string.Join(" + ",used));}
            else light.Lines.Add("colour table: none");
        }else light.Lines.Add("colour table: off");

        string Rgb(OpenTK.Mathematics.Vector3 c)=>FormattableString.Invariant($"{c.X:0.###}, {c.Y:0.###}, {c.Z:0.###}");
        light.Lines.Add(FormattableString.Invariant($"{(light.Night?"moon":"sun")} azimuth {light.SunAzimuthDeg:F0}, elevation {light.SunElevationDeg:F0}, linear colour {Rgb(light.SunColor)} (sunlight scale {image.SunlightScale:0.##})"));
        var down=new OpenTK.Mathematics.Vector3(Channel(light.AmbientR,0,0,-1),Channel(light.AmbientG,0,0,-1),Channel(light.AmbientB,0,0,-1));
        light.Lines.Add($"ambient linear: up {Rgb(up)}, down {Rgb(down)}");
        light.Lines.Add(FormattableString.Invariant($"imagespace {image.EditorId}: exposure {light.Exposure:0.###} ({(exposure==null?"estimated":"set")}; range {low:0.##} to {high:0.##}, middle gray {image.MiddleGray:0.###}, ground luminance {light.AverageLuminance:0.###}), tonemap E {image.TonemapE:0.###}, saturation {image.Saturation:0.##}, brightness {image.Brightness:0.##}, contrast {image.Contrast:0.##}, tint {image.TintAmount:0.##} of {image.TintR:0.##}, {image.TintG:0.##}, {image.TintB:0.##}"));
        return light;
    }

    static float Channel(OpenTK.Mathematics.Vector4 row,float x,float y,float z)=>Linear(row.X*x+row.Y*y+row.Z*z+row.W);

    /// <summary>The six DALC colours as matrix rows for a world space normal, one row per channel.</summary>
    public static (OpenTK.Mathematics.Vector4 R,OpenTK.Mathematics.Vector4 G,OpenTK.Mathematics.Vector4 B) AmbientRows((float R,float G,float B)[] six)
    {
        OpenTK.Mathematics.Vector4 Row(Func<(float R,float G,float B),float> c)=>new((c(six[AxisXPositive])-c(six[AxisXNegative]))*.5f,(c(six[AxisYPositive])-c(six[AxisYNegative]))*.5f,(c(six[AxisZPositive])-c(six[AxisZNegative]))*.5f,(c(six[0])+c(six[1])+c(six[2])+c(six[3])+c(six[4])+c(six[5]))/6);
        return(Row(c=>c.R),Row(c=>c.G),Row(c=>c.B));
    }
    // Which DALC entry lights a normal pointing along each axis: the second of each pair (27D64E0 builds each matrix
    // row as (second - first) / 2 and the constant as the mean of the six). The sixth colour is the sky's.
    const int AxisXPositive=1,AxisXNegative=0,AxisYPositive=3,AxisYNegative=2,AxisZPositive=5,AxisZNegative=4;

    /// <summary>A colour table texture as 256 x 16 RGBA bytes. Reads uncompressed DDS files, which is what the game ships.</summary>
    public static byte[] ReadLut(byte[] dds)
    {
        if(dds.Length<128||dds[0]!='D'||dds[1]!='D'||dds[2]!='S')throw new InvalidDataException("not a DDS file");
        int height=BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(12)),width=BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(16));
        if(width!=256||height!=16)throw new InvalidDataException($"{width} x {height}, expected 256 x 16");
        uint fourCc=BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(84));int bits=BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(88));
        uint rMask=BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(92)),gMask=BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(96)),bMask=BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(100));
        int offset=128;
        if(fourCc==0x30315844){   // "DX10"
            uint format=BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(128));offset=148;bits=32;
            if(format is 28 or 29){rMask=0xFF;gMask=0xFF00;bMask=0xFF0000;}
            else if(format is 87 or 88 or 91 or 93){rMask=0xFF0000;gMask=0xFF00;bMask=0xFF;}
            else throw new InvalidDataException($"DXGI format {format} is not an uncompressed 8 bit format");
        }else if(fourCc!=0)throw new InvalidDataException("compressed DDS");
        if(bits is not(24 or 32)||rMask==0||gMask==0||bMask==0)throw new InvalidDataException($"{bits} bit pixels with masks {rMask:X}, {gMask:X}, {bMask:X}");
        int step=bits/8;if(dds.Length<offset+width*height*step)throw new InvalidDataException("file is shorter than its first image");
        int Shift(uint mask){int s=0;while((mask&1)==0){mask>>=1;s++;}return s;}
        int rs=Shift(rMask),gs=Shift(gMask),bs=Shift(bMask);
        var rgba=new byte[width*height*4];
        for(int i=0;i<width*height;i++){
            uint v=0;for(int k=0;k<step;k++)v|=(uint)dds[offset+i*step+k]<<(8*k);
            rgba[i*4]=(byte)(v>>rs);rgba[i*4+1]=(byte)(v>>gs);rgba[i*4+2]=(byte)(v>>bs);rgba[i*4+3]=255;
        }
        return rgba;
    }

    /// <summary>Hands the light to the engine, or turns game lighting off with null.</summary>
    public static void Apply(Fo4GameLight? light)
    {
        GameLighting.Enabled=light!=null;
        if(light==null){GameLighting.SetLut(null);return;}
        GameLighting.SunAzimuthDeg=light.SunAzimuthDeg;GameLighting.SunElevationDeg=light.SunElevationDeg;GameLighting.SunColor=light.SunColor;
        GameLighting.AmbientR=light.AmbientR;GameLighting.AmbientG=light.AmbientG;GameLighting.AmbientB=light.AmbientB;
        GameLighting.Exposure=light.Exposure;GameLighting.TonemapE=light.Image.TonemapE;GameLighting.Saturation=light.Image.Saturation;GameLighting.Contrast=light.Image.Contrast;GameLighting.Brightness=light.Image.Brightness;
        GameLighting.Tint=new OpenTK.Mathematics.Vector4(light.Image.TintR,light.Image.TintG,light.Image.TintB,light.Image.TintAmount);
        GameLighting.AverageLuminance=light.AverageLuminance;GameLighting.CharacterLight=light.CharacterLight;
        GameLighting.SetLut(light.Lut);
    }

    internal static void Test(Action<bool,string> check)
    {
        double[] hours=[5,9,17,21];
        bool Only(float[] w,int set)=>Enumerable.Range(0,8).All(t=>MathF.Abs(w[t]-(t==set?1:0))<1e-4f);
        check(Only(Weights(0,hours),3)&&Only(Weights(24,hours),3)&&Only(Weights(13,hours),1),"Game lighting: midnight is the night set and early afternoon the day set");
        check(Only(Weights(4.5,hours),3)&&Only(Weights(5.625,hours),4)&&Only(Weights(6.75,hours),0)&&Only(Weights(7.875,hours),5)&&Only(Weights(9,hours),1)&&Only(Weights(18.125,hours),6)&&Only(Weights(19.25,hours),2)&&Only(Weights(20.375,hours),7)&&Only(Weights(21.5,hours),3),"Game lighting: each colour set is alone at the hour the game gives it");
        var noon=SunPosition(13,hours);var dawn=SunPosition(6.5,hours);var night=SunPosition(1,hours);
        check(!noon.Night&&noon.ElevationDeg>80&&dawn.AzimuthDeg>60&&dawn.AzimuthDeg<100&&MathF.Abs(dawn.ElevationDeg-27.6f)<.3f&&night.Night&&night.ElevationDeg>80,"Game lighting: the sun peaks at 13:00, rises in the east no lower than 27.6 degrees, and the night pass peaks at 1:00");
        var grey=FromLab(ToLab((.5f,.25f,.75f)));
        check(MathF.Abs(grey.R-.5f)<.003f&&MathF.Abs(grey.G-.25f)<.003f&&MathF.Abs(grey.B-.75f)<.003f,"Game lighting: a colour survives the trip through Lab");
        var weatherRecord=new GameRecord{Kind="WTHR",Key="t|000001",Plugin="t"};weatherRecord.Fields=[];
        var testWeather=new Fo4Weather{Record=weatherRecord};for(int t=0;t<8;t++)testWeather.Ambient[t]=[(0,0,0),(1,1,1),(0,0,0),(0,0,0),(0,0,0),(0,0,0)];
        var north=Resolve(testWeather,13,null,false,null);var east=Resolve(testWeather,13,null,false,null,90);
        check(north.AmbientR.X==.5f&&MathF.Abs(east.AmbientR.X)<1e-6f&&MathF.Abs(east.AmbientR.Y-.5f)<1e-6f&&MathF.Abs(((north.SunAzimuthDeg-east.SunAzimuthDeg)%360+360)%360-90)<1e-3f,"Game lighting: a character facing east sees the eastern light ahead and the sun 90 degrees further left");
        var skyUp=AmbientRows([(0,0,0),(0,0,0),(0,0,0),(0,0,0),(0,0,0),(1,1,1)]);
        check(skyUp.R.Z==.5f&&MathF.Abs(skyUp.R.W-1f/6)<1e-6f,"Game lighting: the sixth ambient colour lights upward normals");
        check(Enumerable.Range(0,97).All(i=>MathF.Abs(Weights(i/4.0,hours).Sum()-1)<1e-4f),"Game lighting: the colour set weights sum to 1 at every hour");
        var flat=Enumerable.Repeat((.5f,.25f,1f),6).ToArray();var rows=AmbientRows(flat);
        check(rows.R==new OpenTK.Mathematics.Vector4(0,0,0,.5f)&&rows.G.W==.25f&&rows.B.W==1,"Game lighting: six equal ambient colours give a flat ambient of that colour");
        var dds=new byte[128+256*16*3];dds[0]=(byte)'D';dds[1]=(byte)'D';dds[2]=(byte)'S';BinaryPrimitives.WriteInt32LittleEndian(dds.AsSpan(12),16);BinaryPrimitives.WriteInt32LittleEndian(dds.AsSpan(16),256);
        BinaryPrimitives.WriteInt32LittleEndian(dds.AsSpan(88),24);BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(92),0xFF0000);BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(96),0xFF00);BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(100),0xFF);
        dds[128]=10;dds[129]=20;dds[130]=30;
        var lut=ReadLut(dds);
        check(lut.Length==256*16*4&&lut[0]==30&&lut[1]==20&&lut[2]==10&&lut[3]==255,"Game lighting: a 24 bit BGR colour table reads as RGBA");
    }
}
