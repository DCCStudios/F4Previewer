using System.Globalization;
using System.Text.Json;

namespace FO4Preview;

// Open Animation Replacer (Fallout 4 port) as data: replacer mods, submods, their replacements and variants, read the
// way the plugin reads them. File and line numbers in comments point into the plugin's source tree
// (OpenAnimationReplacer\src). Nothing in this file touches the scene.

public enum OarSeverity{Info,Warning,Rejected}
/// <summary>Something the game does with a config that its author may not expect. Rejected means the game does not load
/// the mod or submod at all. Source names the plugin code that causes it.</summary>
public sealed record OarProblem(OarSeverity Severity,string Code,string Text,string Source)
{
    public override string ToString()=>$"{Severity}: {Text} [{Source}]";
}
public enum OarBlendCurve{Linear,Quadratic,Cubic,HermiteCubic,Sinusoidal,Exponential}

// ReplacerMods.h:192-267. Mode defaults to additive: only the exact string "override" selects override (Parsing.cpp:860-866).
public sealed class OarTrackFilter
{
    public bool Present,Enabled,Override;
    public float Weight=1,BlendInTime,BlendOutTime,SampleFrame=-1;
    public bool BlendOutAtEnd,SyncToSourceCycle,ModelSpaceAnchor,NativeIdlePlayback,TriggerOnlySpecialIdle;
    public bool SkipAdditiveNonSourceFirstPerson=true,SkipAdditiveNonSourceThirdPerson=true,IncludeChildren=true,ExcludeChildren=true;
    public List<string> Bones=[],ExcludeBones=[],FreezeBones=[],LoopSourcePrefixes=[];
    public string ModeName=>Override?"override":"additive";
}

public sealed class OarVariant
{
    /// <summary>Game path of the .hkx, as mounted.</summary>
    public string File="";
    public string FileName="";
    /// <summary>The cache key the plugin gives this file: the replacement's suffix for the base, suffix + "__v" + N for a variant (Parsing.cpp:674-687).</summary>
    public string CacheSuffix="";
    /// <summary>The number after the underscore; -1 for a file without one (the base or a lone file).</summary>
    public int Number=-1;
    public float Weight=1;
    public bool FromArchive;
}

/// <summary>One animation a submod replaces: the path it registers under, its match key and its file or variant files.</summary>
public sealed class OarReplacement
{
    public OarSubMod SubMod=null!;
    /// <summary>meshesPrefix\relative path, lower case (Parsing.cpp:615-616): the animation file this stands in for.</summary>
    public string OriginalPath="";
    /// <summary>The match key: OriginalPath after "animations\", no extension (Hooks.cpp:4603-4626).</summary>
    public string Suffix="";
    public string Leaf=>OarPaths.Leaf(Suffix);
    /// <summary>Folders between "actors\" and "\animations\" of the replacement file, lower case (Hooks.cpp:6582-6594). Empty when the path has no such part.</summary>
    public string RootSignature="";
    public bool FirstPerson;
    /// <summary>Entry 0 is the base file; the rest are its variants in number order. One entry when there are no variants.</summary>
    public List<OarVariant> Variants=[];
    public bool HasVariants=>Variants.Count>1;
    public string File=>Variants[0].File;
}

// ReplacerMods.h:36-275 with the defaults stated there.
public sealed class OarSubMod
{
    public OarMod Mod=null!;
    /// <summary>Folder name on disk, and the game path of the folder.</summary>
    public string Folder="",Root="";
    public string Name="",Description="";
    public int Priority;
    /// <summary>Where Priority came from: "folder name", "config.json" or "user.json".</summary>
    public string PrioritySource="folder name";
    public bool Disabled,Interruptible,ReplaceOnLoop=true,ReplaceOnEcho=true,KeepRandomResultsOnLoop,ShareRandomResults,ReplaceAnnotations=true,PreserveExtractedMotion;
    public bool SuppressAllAnnotations;public List<string> SuppressedAnnotations=[];
    public float CustomBlendTimeOnInterrupt=-1,CustomBlendTimeOnLoop=-1,CustomBlendTimeOnEcho=-1,CustomBlendOutTime=-1,DeactivationDelay;
    public OarBlendCurve BlendCurve=OarBlendCurve.Quadratic;
    public bool PlayOnceFullBody,EndClipIfShorter,DisableIdleStop,SuppressIdleStopSounds=true,LeafMatching;
    public string RequiredProjectName="",OverrideAnimationsFolder="";
    public List<string> EventsOnStart=[],EventsOnEnd=[];
    public bool VariantsEnabled=true,VariantSequential,RerollWhileActive;
    /// <summary>File name to weight, matched with exact case (Parsing.cpp:706-712).</summary>
    public Dictionary<string,float> VariantWeights=new(StringComparer.Ordinal);
    /// <summary>The condition set, or null when no config gave one (the submod then always matches).</summary>
    public List<OarCondition>? Conditions;
    /// <summary>"config.json" or "user.json": the file whose conditions array is in force.</summary>
    public string ConditionsFrom="";
    public OarTrackFilter TrackFilter=new();
    public bool HasConfig,HasUserConfig;
    public string ConfigPath="",UserPath="";
    public List<OarReplacement> Replacements=[];
    public List<OarProblem> Problems=[];
    /// <summary>The game does not load this submod (a thrown parse error, or it is never discovered).</summary>
    public bool Rejected=>Problems.Any(p=>p.Severity==OarSeverity.Rejected)||Mod.Rejected;
    /// <summary>Position in the order the plugin registers submods: scan order of the replacer folders, then mods, then submod folders.</summary>
    public int Order;
    public bool IsAnnotationSuppressed(string text)=>SuppressAllAnnotations||SuppressedAnnotations.Any(s=>s.Equals(text,StringComparison.OrdinalIgnoreCase));
    public string Label=>$"{Mod.Name} / {Name}";
    public override string ToString()=>$"[{Priority}] {Label}";
}

public sealed class OarMod
{
    public string Folder="",Root="",Name="",Author="",Description="";
    /// <summary>The folder that holds the OpenAnimationReplacer folder, from "meshes" down.</summary>
    public string Parent="";
    public bool HasConfig;
    public string ConfigPath="";
    public List<OarSubMod> SubMods=[];
    public List<OarProblem> Problems=[];
    public bool Rejected=>Problems.Any(p=>p.Severity==OarSeverity.Rejected);
    /// <summary>Every file of the mod sits in an archive (Parsing.cpp:257-311).</summary>
    public bool ArchiveOnly;
    public string SourceLabel="";
    public override string ToString()=>Name;
}

/// <summary>The plugin's own switches that change matching (Settings.h:32,38), read from OpenAnimationReplacer.ini and the
/// user file beside it when they are mounted.</summary>
public sealed record OarSettings(bool Enabled=true,bool DirectPathMatching=true,bool SkeletonCompatibilityGate=false,string Source="defaults (no OpenAnimationReplacer.ini mounted)")
{
    public static OarSettings Read(Assets assets)
    {
        var settings=new OarSettings();var used=new List<string>();
        foreach(string file in new[]{@"f4se\plugins\OpenAnimationReplacer.ini",@"f4se\plugins\OpenAnimationReplacer.user.ini"}){
            if(!assets.Exists(file))continue;
            string section="";bool any=false;
            foreach(string raw in assets.Text(file).Split('\n')){
                string line=raw.Trim();if(line.Length==0||line[0] is ';' or '#')continue;
                if(line[0]=='['){section=line.Trim('[',']').Trim();continue;}
                int eq=line.IndexOf('=');if(eq<=0||!section.Equals("General",StringComparison.OrdinalIgnoreCase))continue;
                string key=line[..eq].Trim(),value=line[(eq+1)..].Split(';')[0].Trim();
                // SimpleIni's GetBoolValue: t, y, on or 1 at the start mean true; f, n, of or 0 mean false.
                bool? flag=value.Length==0?null:char.ToLowerInvariant(value[0]) is 't' or 'y' or '1'||value.StartsWith("on",StringComparison.OrdinalIgnoreCase)?true:char.ToLowerInvariant(value[0]) is 'f' or 'n' or '0'||value.StartsWith("of",StringComparison.OrdinalIgnoreCase)?false:null;
                if(flag is not {} on)continue;
                if(key.Equals("bEnabled",StringComparison.OrdinalIgnoreCase)){settings=settings with{Enabled=on};any=true;}
                else if(key.Equals("bDirectPathMatching",StringComparison.OrdinalIgnoreCase)){settings=settings with{DirectPathMatching=on};any=true;}
                else if(key.Equals("bSkeletonCompatibilityGate",StringComparison.OrdinalIgnoreCase)){settings=settings with{SkeletonCompatibilityGate=on};any=true;}
            }
            if(any)used.Add(Path.GetFileName(file));
        }
        return used.Count==0?settings:settings with{Source=string.Join(" + ",used)};
    }
}

/// <summary>Path rules copied from the plugin.</summary>
public static class OarPaths
{
    public const string Folder="OpenAnimationReplacer";
    /// <summary>ExtractAnimSuffix (Hooks.cpp:4603-4626, the same code as Parsing.cpp:42-65): lower case, back slashes, the part
    /// after the first "animations\" without its extension. A path with no Animations folder gives its last two parts.</summary>
    public static string Suffix(string path)
    {
        string lower=path.ToLowerInvariant().Replace('/','\\');
        int at=lower.IndexOf(@"animations\",StringComparison.Ordinal);
        if(at>=0){string suffix=lower[(at+11)..];int dot=suffix.LastIndexOf('.');return dot>=0?suffix[..dot]:suffix;}
        int ext=lower.LastIndexOf('.');if(ext>=0)lower=lower[..ext];
        int last=lower.LastIndexOf('\\');
        if(last>0){int previous=lower.LastIndexOf('\\',last-1);if(previous>=0)return lower[(previous+1)..];}
        return lower;
    }
    public static string Leaf(string suffix){int slash=suffix.LastIndexOf('\\');return slash>=0?suffix[(slash+1)..]:suffix;}
    /// <summary>AnimRootSignature (Hooks.cpp:6582-6594): the folders between "actors\" and "\animations\", lower case.</summary>
    public static string RootSignature(string path)
    {
        string lower=path.ToLowerInvariant().Replace('/','\\');
        int actors=lower.IndexOf(@"actors\",StringComparison.Ordinal);if(actors<0)return "";
        int animations=lower.IndexOf(@"\animations\",actors,StringComparison.Ordinal);
        return animations<0||animations<=actors+7?"":lower[(actors+7)..animations];
    }
    /// <summary>ClassifyPerspectiveFromPath (Hooks.cpp:4380-4393): any "1stperson" in the path marks first person.</summary>
    public static bool FirstPerson(string path)=>path.Contains("1stperson",StringComparison.OrdinalIgnoreCase);
    /// <summary>ExtractPathAfterMeshes (Parsing.cpp:91-106): the part after the last "meshes\".</summary>
    public static string AfterMeshes(string path)
    {
        string normal=path.Replace('/','\\');int at=normal.LastIndexOf(@"meshes\",StringComparison.OrdinalIgnoreCase);
        return at>=0&&at+7<normal.Length?normal[(at+7)..]:Path.GetFileName(normal);
    }
    /// <summary>std::stoi on a folder name (Parsing.cpp:427-430): leading white space, an optional sign, digits. No digits or
    /// a value outside int gives 0.</summary>
    public static int FolderPriority(string name)
    {
        int i=0;while(i<name.Length&&name[i] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')i++;
        int start=i;if(i<name.Length&&name[i] is '+' or '-')i++;
        int digits=i;while(i<name.Length&&name[i] is >='0' and <='9')i++;
        if(i==digits)return 0;
        return int.TryParse(name.AsSpan(start,i-start),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out int value)?value:0;
    }
    /// <summary>std::stoul with base 16 or base 0 (Conditions.cpp:21,640). Throws like the C++ call on text with no number
    /// or a value above 32 bits (unsigned long is 32 bits on Windows).</summary>
    public static uint Stoul(string text,int numberBase)
    {
        int i=0;while(i<text.Length&&text[i] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')i++;
        bool negative=false;if(i<text.Length&&text[i] is '+' or '-'){negative=text[i]=='-';i++;}
        if(i+1<text.Length&&text[i]=='0'&&text[i+1] is 'x' or 'X'&&(numberBase is 16 or 0)&&i+2<text.Length&&Uri.IsHexDigit(text[i+2])){i+=2;numberBase=16;}
        else if(numberBase==0)numberBase=i<text.Length&&text[i]=='0'?8:10;
        ulong value=0;int digits=0;bool overflow=false;
        for(;i<text.Length;i++,digits++){
            int d=text[i] is >='0' and <='9'?text[i]-'0':text[i] is >='a' and <='f'?text[i]-'a'+10:text[i] is >='A' and <='F'?text[i]-'A'+10:99;
            if(d>=numberBase)break;
            value=value*(ulong)numberBase+(ulong)d;if(value>uint.MaxValue)overflow=true;
        }
        if(digits==0)throw new OarTypeError("invalid stoul argument");
        if(overflow)throw new OarTypeError("stoul argument out of range");
        return negative?unchecked((uint)-(long)value):(uint)value;
    }
}

/// <summary>A value of the wrong JSON type where the plugin calls get&lt;T&gt;(): nlohmann throws type_error 302 there.</summary>
public sealed class OarTypeError(string message):Exception(message);

/// <summary>Reads JSON the way the plugin does: nlohmann::json::parse(file, nullptr, false, true), which allows comments,
/// rejects trailing commas and returns a discarded value instead of throwing (Parsing.cpp:999-1012), and get&lt;T&gt;(), which
/// throws on a value of another type.</summary>
public static class OarJson
{
    public static JsonElement? Parse(byte[] bytes,out string? error)
    {
        ReadOnlyMemory<byte> data=bytes;
        if(bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF)data=data[3..];
        try{using var doc=JsonDocument.Parse(data,new JsonDocumentOptions{CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=false,MaxDepth=256});error=null;return doc.RootElement.Clone();}
        catch(JsonException ex){error=ex.Message;return null;}
    }
    public static bool Has(this JsonElement json,string key)=>json.ValueKind==JsonValueKind.Object&&json.TryGetProperty(key,out _);
    public static JsonElement? Get(this JsonElement json,string key)=>json.ValueKind==JsonValueKind.Object&&json.TryGetProperty(key,out var value)?value:null;
    static string TypeName(JsonElement v)=>v.ValueKind switch{JsonValueKind.Object=>"object",JsonValueKind.Array=>"array",JsonValueKind.String=>"string",JsonValueKind.Number=>"number",JsonValueKind.True or JsonValueKind.False=>"boolean",_=>"null"};
    public static string Str(JsonElement v,string key)=>v.ValueKind==JsonValueKind.String?v.GetString()??"":throw new OarTypeError($"\"{key}\" must be a string, but is {TypeName(v)}");
    public static bool Bool(JsonElement v,string key)=>v.ValueKind==JsonValueKind.True||(v.ValueKind==JsonValueKind.False?false:throw new OarTypeError($"\"{key}\" must be true or false, but is {TypeName(v)}"));
    // get<int32_t>(), get<uint32_t>() and get<float>() take any number and also a boolean (nlohmann's arithmetic from_json).
    public static double Number(JsonElement v,string key)=>v.ValueKind switch{JsonValueKind.Number=>v.GetDouble(),JsonValueKind.True=>1,JsonValueKind.False=>0,_=>throw new OarTypeError($"\"{key}\" must be a number, but is {TypeName(v)}")};
    public static int Int(JsonElement v,string key){double d=Number(v,key);return v.ValueKind==JsonValueKind.Number&&v.TryGetInt64(out long whole)?unchecked((int)whole):(int)Math.Clamp(Math.Truncate(d),int.MinValue,int.MaxValue);}
    public static uint UInt(JsonElement v,string key){double d=Number(v,key);return v.ValueKind==JsonValueKind.Number&&v.TryGetInt64(out long whole)?unchecked((uint)whole):(uint)Math.Clamp(Math.Truncate(d),0,uint.MaxValue);}
    public static float Float(JsonElement v,string key)=>(float)Number(v,key);
    public static List<string> Strings(JsonElement v,string key){var list=new List<string>();foreach(var item in v.EnumerateArray())list.Add(Str(item,key+"[]"));return list;}
    public static string Compact(JsonElement v)=>JsonSerializer.Serialize(v,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
}
