using System.Text.Json;

namespace FO4Preview;

/// <summary>Where the replacer files come from: the mounted files (loose and archived, loose winning), or a folder on
/// disk read as it is. Paths are game paths from "meshes" down.</summary>
public sealed class OarFiles
{
    public IEnumerable<string> Paths=[];
    public Func<string,bool> Exists=_=>false;
    public Func<string,byte[]> Read=_=>[];
    public Func<string,bool> FromArchive=_=>false;
    public Func<string,string> SourceLabel=_=>"";
    /// <summary>True when the paths are the whole mounted file set, so "no clip of that path exists" can be checked.</summary>
    public bool Whole;
    public static OarFiles From(Assets assets)=>new(){Paths=assets.Paths,Exists=assets.Exists,Read=assets.Read,FromArchive=assets.FromArchive,SourceLabel=assets.SourceLabel,Whole=true};
    /// <summary>Every replacer file under a folder, wherever the folder sits. A "Meshes.mohidden" folder (a folder Mod
    /// Organizer hides from the game) is read as Meshes, so a hidden pack can still be inspected.</summary>
    public static OarFiles FromFolder(string folder,bool whole=false)
    {
        var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in Directory.EnumerateFiles(folder,"*",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true})){
            if(!whole&&file.IndexOf("\\"+OarPaths.Folder+"\\",StringComparison.OrdinalIgnoreCase)<0)continue;
            string extension=Path.GetExtension(file);if(!extension.Equals(".hkx",StringComparison.OrdinalIgnoreCase)&&!extension.Equals(".json",StringComparison.OrdinalIgnoreCase))continue;
            var parts=file.Split('\\').ToList();
            int meshes=parts.FindLastIndex(p=>p.Equals("meshes",StringComparison.OrdinalIgnoreCase)||p.Equals("meshes.mohidden",StringComparison.OrdinalIgnoreCase));
            if(meshes>=0)parts[meshes]="meshes";
            map[string.Join("\\",meshes>=0?parts.Skip(meshes):Path.GetRelativePath(folder,file).Split('\\'))]=file;
        }
        return new(){Paths=map.Keys.ToArray(),Exists=map.ContainsKey,Read=p=>File.ReadAllBytes(map[p]),SourceLabel=_=>Path.GetFileName(folder.TrimEnd('\\')),Whole=whole};
    }
}

/// <summary>Every replacer mod and submod in a file set, parsed as the plugin's ParseAllMods does (Parsing.cpp:194-328),
/// with the lookup tables its hooks build from them (Hooks.cpp:4698-4815).</summary>
public sealed class OarLibrary
{
    public List<OarMod> Mods=[];
    public OarSettings Settings=new();
    public IEnumerable<OarSubMod> SubMods=>Mods.SelectMany(m=>m.SubMods);
    /// <summary>Suffix to the replacements registered under it, highest priority first (Hooks.cpp:4797-4802).</summary>
    public Dictionary<string,List<OarReplacement>> BySuffix=new(StringComparer.Ordinal);
    /// <summary>File name to the suffixes that end in it (Hooks.cpp:4711-4745).</summary>
    public Dictionary<string,List<string>> LeafToSuffixes=new(StringComparer.Ordinal);
    /// <summary>File name to the suffixes a Leaf Matching submod registers (Hooks.cpp:4760-4776).</summary>
    public Dictionary<string,List<string>> LeafOverride=new(StringComparer.Ordinal);
    /// <summary>Suffixes of the ordinary clips in the file set, to tell a replacement that matches nothing.</summary>
    public HashSet<string> ClipSuffixes=new(StringComparer.Ordinal);
    public double ParseMs;
    public int ConfigFiles;

    static readonly string[] ModKeys=["name","author","description"];
    static readonly string[] SubKeys=["name","description","priority","disabled","interruptible","replaceOnLoop","replaceOnEcho","keepRandomResultsOnLoop","shareRandomResults","replaceAnnotations","preserveExtractedMotion","suppressAnnotations","customBlendTimeOnInterrupt","customBlendOutTime","blendCurve","customBlendTimeOnLoop","customBlendTimeOnEcho","deactivationDelay","playOnceFullBody","endClipIfShorter","disableIdleStop","suppressIdleStopSounds","leafMatching","eventsOnStart","eventsOnEnd","requiredProjectName","overrideAnimationsFolder","variants","conditions","trackFilter"];
    static readonly string[] UserKeys=["priority","disabled","interruptible","replaceOnLoop","replaceOnEcho","replaceAnnotations","preserveExtractedMotion","suppressAnnotations","deactivationDelay","playOnceFullBody","endClipIfShorter","disableIdleStop","suppressIdleStopSounds","leafMatching","blendCurve","eventsOnStart","eventsOnEnd","variants","conditions"];
    static readonly string[] FilterKeys=["enabled","mode","weight","blendInTime","blendOutTime","blendOutAtEnd","sampleFrame","syncToSourceCycle","loopSourcePrefixes","modelSpaceAnchor","nativeIdlePlayback","triggerOnlySpecialIdle","skipAdditiveNonSourceFirstPerson","skipAdditiveNonSourceThirdPerson","includeChildren","bones","excludeChildren","excludeBones","freezeBones"];

    sealed class Found{public string Parent="",OarName="",Folder="";public List<(string[] Tail,string Path)> Files=[];}

    public static OarLibrary Load(Assets assets){var library=Load(OarFiles.From(assets));library.Settings=OarSettings.Read(assets);return library;}
    public static OarLibrary Load(OarFiles files)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var library=new OarLibrary();var found=new Dictionary<string,Found>(StringComparer.OrdinalIgnoreCase);
        foreach(string raw in files.Paths){
            string path=Assets.Normalize(raw);
            bool hkx=path.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase);
            int at=path.IndexOf("\\"+OarPaths.Folder+"\\",StringComparison.OrdinalIgnoreCase);
            if(at<0){if(hkx&&files.Whole&&path.Contains(@"\animations\",StringComparison.OrdinalIgnoreCase))library.ClipSuffixes.Add(OarPaths.Suffix(path));continue;}
            if(!hkx&&!path.EndsWith(".json",StringComparison.OrdinalIgnoreCase))continue;
            // The plugin looks under Data\Meshes only (Parsing.cpp:205). Its own F4SE\Plugins\OpenAnimationReplacer folder
            // and a copy outside Data are not replacer packs.
            if(!path.StartsWith(@"meshes\",StringComparison.OrdinalIgnoreCase))continue;
            var parts=path.Split('\\');int index=Array.FindIndex(parts,p=>p.Equals(OarPaths.Folder,StringComparison.OrdinalIgnoreCase));
            if(index<0||parts.Length<index+3)continue;
            string key=string.Join("\\",parts.Take(index+2));
            if(!found.TryGetValue(key,out var mod))found[key]=mod=new Found{Parent=string.Join("\\",parts.Take(index)),OarName=parts[index],Folder=parts[index+1]};
            mod.Files.Add((parts[(index+2)..],path));
        }
        // The plugin walks meshes\actors\<race> in directory order (Parsing.cpp:232-250); NTFS lists names in upper case
        // order, so "Animations" comes before "_1stPerson". Under Mod Organizer's virtual folders the order can differ.
        static int Compare(string a,string b){var x=a.Split('\\');var y=b.Split('\\');for(int i=0;i<Math.Min(x.Length,y.Length);i++){int c=string.Compare(x[i].ToUpperInvariant(),y[i].ToUpperInvariant(),StringComparison.Ordinal);if(c!=0)return c;}return x.Length-y.Length;}
        var ordered=found.Values.OrderBy(m=>m.Parent,Comparer<string>.Create(Compare)).ThenBy(m=>m.Folder.ToUpperInvariant(),StringComparer.Ordinal).ToList();
        static bool UnderActors(string parent){var p=parent.Split('\\');int meshes=Array.FindLastIndex(p,s=>s.Equals("meshes",StringComparison.OrdinalIgnoreCase));return meshes>=0&&p.Length>meshes+2&&p[meshes+1].Equals("actors",StringComparison.OrdinalIgnoreCase);}
        bool anyUnderActors=ordered.Any(m=>UnderActors(m.Parent));
        int order=0;
        foreach(var entry in ordered){
            var mod=library.ParseMod(entry,files,ref order);
            if(!UnderActors(entry.Parent))mod.Problems.Add(anyUnderActors
                ?new(OarSeverity.Rejected,"outside-actors",$"The replacer folder is not under meshes\\actors\\<race>. The plugin searches there first and looks at the rest of meshes only when that search finds no mod at all, so this mod is never loaded.","Parsing.cpp:232-255")
                :new(OarSeverity.Warning,"outside-actors","The replacer folder is not under meshes\\actors\\<race>. It loads only because no mod was found there (the fallback scan of all of meshes).","Parsing.cpp:252-255"));
            library.Mods.Add(mod);
        }
        library.BuildTables();
        library.ParseMs=watch.Elapsed.TotalMilliseconds;
        return library;
    }

    OarMod ParseMod(Found entry,OarFiles files,ref int order)
    {
        string root=entry.Parent+"\\"+entry.OarName+"\\"+entry.Folder;
        var mod=new OarMod{Folder=entry.Folder,Root=root,Name=entry.Folder,Parent=entry.Parent,SourceLabel=files.SourceLabel(entry.Files[0].Path)};
        mod.ArchiveOnly=entry.Files.All(f=>files.FromArchive(f.Path));
        bool anyLoose=!mod.ArchiveOnly;
        // The loose scan compares the folder name exactly (Parsing.cpp:119); archive paths are matched in lower case.
        if(anyLoose&&entry.OarName!=OarPaths.Folder)mod.Problems.Add(new(OarSeverity.Warning,"folder-case",$"The replacer folder is spelled \"{entry.OarName}\". The plugin's scan of loose files only accepts \"{OarPaths.Folder}\" with exactly that letter case.","Parsing.cpp:119"));
        // Mod config: name, author and description, nothing else (Parsing.cpp:736-743).
        var config=entry.Files.FirstOrDefault(f=>f.Tail.Length==1&&f.Tail[0].Equals("config.json",StringComparison.OrdinalIgnoreCase));
        if(config.Path!=null){
            mod.HasConfig=true;mod.ConfigPath=config.Path;ConfigFiles++;
            var json=OarJson.Parse(files.Read(config.Path),out string? error);
            if(json==null)mod.Problems.Add(new(OarSeverity.Warning,"mod-config-invalid",$"The mod's config.json is not valid JSON ({error}). The plugin ignores it without a message; the mod shows under its folder name.","Parsing.cpp:736-738,999-1012"));
            else if(json.Value.ValueKind!=JsonValueKind.Object)mod.Problems.Add(new(OarSeverity.Warning,"mod-config-invalid","The mod's config.json is not a JSON object, so the plugin ignores it.","Parsing.cpp:738"));
            else{
                try{
                    if(json.Value.Get("name") is {} name)mod.Name=OarJson.Str(name,"name");
                    if(json.Value.Get("author") is {} author)mod.Author=OarJson.Str(author,"author");
                    if(json.Value.Get("description") is {} description)mod.Description=OarJson.Str(description,"description");
                }catch(OarTypeError ex){mod.Problems.Add(new(OarSeverity.Rejected,"mod-config-type",$"The mod's config.json: {ex.Message}. The read throws, and the plugin then skips the whole mod with every submod in it.","Parsing.cpp:740-742,138-140"));}
                var behaviour=json.Value.EnumerateObject().Select(p=>p.Name).Where(n=>!ModKeys.Contains(n)&&(SubKeys.Contains(n)||n=="trackFilter")).ToList();
                if(behaviour.Count>0)mod.Problems.Add(new(OarSeverity.Warning,"mod-level-behaviour",$"The mod's config.json sets {string.Join(", ",behaviour)}. Only name, author and description are read from the mod folder; these settings are dropped without a message. They belong in a submod's config.json, one folder further down.","Parsing.cpp:736-743"));
            }
        }
        int stray=entry.Files.Count(f=>f.Tail.Length==1&&f.Tail[0].EndsWith(".hkx",StringComparison.OrdinalIgnoreCase));
        if(stray>0)mod.Problems.Add(new(OarSeverity.Warning,"stray-hkx",$"{stray} .hkx file(s) sit directly in the mod folder. Only the folders inside a mod are read as submods, so these are never loaded. The layout is OpenAnimationReplacer\\<mod>\\<submod>\\<mirrored path>.","Parsing.cpp:368-386"));
        foreach(var group in entry.Files.Where(f=>f.Tail.Length>=2).GroupBy(f=>f.Tail[0],StringComparer.OrdinalIgnoreCase).OrderBy(g=>g.Key.ToUpperInvariant(),StringComparer.Ordinal)){
            var sub=ParseSubMod(mod,group.First().Tail[0],group.Select(f=>(f.Tail[1..],f.Path)).ToList(),files,anyLoose);
            sub.Order=order++;mod.SubMods.Add(sub);
        }
        return mod;
    }

    OarSubMod ParseSubMod(OarMod mod,string folder,List<(string[] Relative,string Path)> list,OarFiles files,bool modLoose)
    {
        var sub=new OarSubMod{Mod=mod,Folder=folder,Root=mod.Root+"\\"+folder,Name=folder,Priority=OarPaths.FolderPriority(folder)};
        string? Config(string name)=>list.FirstOrDefault(f=>f.Relative.Length==1&&f.Relative[0].Equals(name,StringComparison.OrdinalIgnoreCase)).Path;
        string? configPath=Config("config.json"),userPath=Config("user.json");
        bool looseFolder=list.Any(f=>!files.FromArchive(f.Path));
        // A submod with no loose folder is found through its archived config.json only (Parsing.cpp:388-415).
        if(!looseFolder&&configPath==null)sub.Problems.Add(new(OarSeverity.Rejected,"archive-no-config","Every file of this submod sits in an archive and it has no config.json. The plugin finds archived submods by their config.json, so it never sees this one.","Parsing.cpp:388-415"));
        try{
            if(configPath!=null){
                sub.HasConfig=true;sub.ConfigPath=configPath;ConfigFiles++;
                var json=OarJson.Parse(files.Read(configPath),out string? error);
                if(json==null)sub.Problems.Add(new(OarSeverity.Warning,"config-invalid",$"config.json is not valid JSON ({error}). The plugin ignores the whole file without a message: the submod loads with default settings and no conditions, so it replaces its animations all the time.","Parsing.cpp:750-752,999-1012"));
                else if(json.Value.ValueKind!=JsonValueKind.Object)sub.Problems.Add(new(OarSeverity.Warning,"config-invalid","config.json is not a JSON object. The plugin ignores it: default settings, no conditions.","Parsing.cpp:752"));
                else ApplyConfig(sub,json.Value,false);
            }else sub.Problems.Add(new(OarSeverity.Info,"no-config",$"No config.json. The submod still loads: no conditions (it always matches), priority {sub.Priority} from the folder name.","Parsing.cpp:427-460"));
            if(userPath!=null){
                sub.HasUserConfig=true;sub.UserPath=userPath;ConfigFiles++;
                var json=OarJson.Parse(files.Read(userPath),out string? error);
                if(json==null)sub.Problems.Add(new(OarSeverity.Info,"user-invalid",$"user.json is not valid JSON ({error}); the plugin ignores it.","Parsing.cpp:920-922"));
                else if(json.Value.ValueKind==JsonValueKind.Object)ApplyConfig(sub,json.Value,true);
            }
            RegisterFiles(sub,list.Where(f=>f.Relative[^1].EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)).ToList(),files);
        }catch(OarTypeError ex){
            // Any throw while a submod is read is caught one level up and the submod is not added (Parsing.cpp:373-384).
            sub.Replacements.Clear();
            sub.Problems.Add(new(OarSeverity.Rejected,"type-error",$"{ex.Message}. That read throws, and the plugin then skips the whole submod (it logs \"Error parsing submod\" and loads nothing from this folder).","Parsing.cpp:373-384"));
        }
        if(sub.Replacements.Count==0&&!sub.Rejected)sub.Problems.Add(new(OarSeverity.Info,"no-animations","No .hkx files, so the submod replaces nothing.","Parsing.cpp:552-571"));
        // The two structure mistakes the plugin loads without a message.
        if(files.Whole&&!sub.Rejected){
            var unmatched=sub.Replacements.Where(r=>!ClipSuffixes.Contains(r.Suffix)).ToList();
            if(unmatched.Count>0&&!sub.LeafMatching){
                var deeper=unmatched.Where(r=>ClipSuffixes.Contains(folder.ToLowerInvariant()+"\\"+r.Suffix)).ToList();
                if(deeper.Count>0)sub.Problems.Add(new(OarSeverity.Warning,"too-shallow",$"One level too shallow: {deeper.Count} file(s) register as \"{deeper[0].Suffix}\", which no animation has, while \"{folder.ToLowerInvariant()}\\{deeper[0].Suffix}\" exists. The folder \"{folder}\" is read as the submod, not as part of the mirrored path. Put the files one folder deeper: <mod>\\<submod>\\{folder}\\...","Parsing.cpp:615-616; README, the two silent structure mistakes"));
                else sub.Problems.Add(new(OarSeverity.Warning,"matches-nothing",$"{unmatched.Count} of {sub.Replacements.Count} replacement(s) register under a path no mounted animation has (first: \"{unmatched[0].Suffix}\"). With direct path matching they apply only through the file name fallback, when the game cannot resolve a clip's real path.","Hooks.cpp:6721-6729"));
            }
        }
        return sub;
    }

    static OarBlendCurve Curve(JsonElement value)
    {
        // ParseBlendCurve (Parsing.cpp:70-89): an unknown or non-string value falls back to quadratic.
        if(value.ValueKind!=JsonValueKind.String)return OarBlendCurve.Quadratic;
        return (value.GetString()??"").ToLowerInvariant() switch{"linear"=>OarBlendCurve.Linear,"cubic"=>OarBlendCurve.Cubic,"hermitecubic" or "hermite" or "smoothstep"=>OarBlendCurve.HermiteCubic,"sinusoidal" or "sine" or "sin"=>OarBlendCurve.Sinusoidal,"exponential" or "expo" or "exp"=>OarBlendCurve.Exponential,_=>OarBlendCurve.Quadratic};
    }
    // ParseSubModConfigFromJson (Parsing.cpp:750-913) and ParseUserConfigFromJson (Parsing.cpp:920-997), in their order.
    static void ApplyConfig(OarSubMod sub,JsonElement json,bool user)
    {
        string file=user?"user.json":"config.json";
        bool? Flag(string key)=>json.Get(key) is {} v?OarJson.Bool(v,file+": "+key):null;
        float? Num(string key)=>json.Get(key) is {} v?OarJson.Float(v,file+": "+key):null;
        if(!user){
            if(json.Get("name") is {} name)sub.Name=OarJson.Str(name,file+": name");
            if(json.Get("description") is {} description)sub.Description=OarJson.Str(description,file+": description");
        }
        if(json.Get("priority") is {} priority){sub.Priority=OarJson.Int(priority,file+": priority");sub.PrioritySource=file;}
        sub.Disabled=Flag("disabled")??sub.Disabled;sub.Interruptible=Flag("interruptible")??sub.Interruptible;
        sub.ReplaceOnLoop=Flag("replaceOnLoop")??sub.ReplaceOnLoop;sub.ReplaceOnEcho=Flag("replaceOnEcho")??sub.ReplaceOnEcho;
        if(!user){sub.KeepRandomResultsOnLoop=Flag("keepRandomResultsOnLoop")??sub.KeepRandomResultsOnLoop;sub.ShareRandomResults=Flag("shareRandomResults")??sub.ShareRandomResults;}
        sub.ReplaceAnnotations=Flag("replaceAnnotations")??sub.ReplaceAnnotations;sub.PreserveExtractedMotion=Flag("preserveExtractedMotion")??sub.PreserveExtractedMotion;
        if(json.Get("suppressAnnotations") is {} suppress){
            if(suppress.ValueKind is JsonValueKind.True or JsonValueKind.False)sub.SuppressAllAnnotations=suppress.ValueKind==JsonValueKind.True;
            else if(suppress.ValueKind==JsonValueKind.Array){sub.SuppressAllAnnotations=false;sub.SuppressedAnnotations=suppress.EnumerateArray().Where(e=>e.ValueKind==JsonValueKind.String).Select(e=>e.GetString()??"").ToList();}
        }
        if(!user){
            sub.CustomBlendTimeOnInterrupt=Num("customBlendTimeOnInterrupt")??sub.CustomBlendTimeOnInterrupt;sub.CustomBlendOutTime=Num("customBlendOutTime")??sub.CustomBlendOutTime;
            if(json.Get("blendCurve") is {} curve)sub.BlendCurve=Curve(curve);
            sub.CustomBlendTimeOnLoop=Num("customBlendTimeOnLoop")??sub.CustomBlendTimeOnLoop;sub.CustomBlendTimeOnEcho=Num("customBlendTimeOnEcho")??sub.CustomBlendTimeOnEcho;
        }
        sub.DeactivationDelay=Num("deactivationDelay")??sub.DeactivationDelay;sub.PlayOnceFullBody=Flag("playOnceFullBody")??sub.PlayOnceFullBody;sub.EndClipIfShorter=Flag("endClipIfShorter")??sub.EndClipIfShorter;
        sub.DisableIdleStop=Flag("disableIdleStop")??sub.DisableIdleStop;sub.SuppressIdleStopSounds=Flag("suppressIdleStopSounds")??sub.SuppressIdleStopSounds;sub.LeafMatching=Flag("leafMatching")??sub.LeafMatching;
        if(user&&json.Get("blendCurve") is {} userCurve)sub.BlendCurve=Curve(userCurve);
        if(json.Get("eventsOnStart") is {ValueKind:JsonValueKind.Array} onStart)sub.EventsOnStart=OarJson.Strings(onStart,file+": eventsOnStart");
        if(json.Get("eventsOnEnd") is {ValueKind:JsonValueKind.Array} onEnd)sub.EventsOnEnd=OarJson.Strings(onEnd,file+": eventsOnEnd");
        if(!user){
            if(json.Get("requiredProjectName") is {} project)sub.RequiredProjectName=OarJson.Str(project,file+": requiredProjectName");
            if(json.Get("overrideAnimationsFolder") is {} overrideFolder)sub.OverrideAnimationsFolder=OarJson.Str(overrideFolder,file+": overrideAnimationsFolder");
        }
        if(json.Get("variants") is {ValueKind:JsonValueKind.Object} variants){
            if(variants.Get("enabled") is {} enabled)sub.VariantsEnabled=OarJson.Bool(enabled,file+": variants.enabled");
            // Only the exact words "sequential" and "whileActive" select those; anything else is random and onEachPlay.
            if(variants.Get("mode") is {} mode)sub.VariantSequential=OarJson.Str(mode,file+": variants.mode")=="sequential";
            if(variants.Get("rerollPolicy") is {} policy)sub.RerollWhileActive=OarJson.Str(policy,file+": variants.rerollPolicy")=="whileActive";
            if(variants.Get("weights") is {ValueKind:JsonValueKind.Object} weights)foreach(var weight in weights.EnumerateObject())if(weight.Value.ValueKind==JsonValueKind.Number)sub.VariantWeights[weight.Name]=(float)weight.Value.GetDouble();
        }
        if(json.Get("conditions") is {} conditions){
            if(conditions.ValueKind==JsonValueKind.Array){
                try{sub.Conditions=OarRegistry.ParseSet(conditions);sub.ConditionsFrom=file;}
                catch(OarTypeError ex){throw new OarTypeError($"{file}: a top level condition's {ex.Message}");}
                if(user)sub.Problems.Add(new(OarSeverity.Info,"user-conditions","user.json has a conditions array: it replaces the author's whole condition set.","Parsing.cpp:989-996"));
                foreach(var c in sub.Conditions.SelectMany(c=>c.Flatten())){
                    if(c.Dropped!=null)sub.Problems.Add(new(OarSeverity.Warning,"condition-dropped",$"Condition {c.Name} is left out of the set ({c.Dropped}). The plugin only logs it; the submod then matches as if the condition were not there.","Conditions.cpp:3878-3898"));
                    else if(c.Unregistered)sub.Problems.Add(new(OarSeverity.Warning,"condition-unknown",$"Condition \"{c.Name}\" is not one the plugin registers. Unless another plugin registers that name, the game drops it and the submod matches as if it were not there.","Conditions.cpp:3886-3891"));
                    else if(c.Spec!.Params.HasFlag(OarParams.Form)&&!c.Spec.Params.HasFlag(OarParams.Keyword)&&!c.Form.Present&&c.Name!="CurrentFurniture")sub.Problems.Add(new(OarSeverity.Warning,"condition-no-form",$"Condition {c.Name} has no \"Form\" object (the key is spelled with a capital F), so it is always false{(c.Negated?", and always true once negated":"")}.","Conditions.cpp:13-27"));
                }
            }else sub.Problems.Add(new(OarSeverity.Warning,"conditions-not-array",$"{file}: \"conditions\" is not an array, so the plugin skips it and the submod has no conditions from this file.",user?"Parsing.cpp:989":"Parsing.cpp:847"));
        }
        if(!user&&json.Get("trackFilter") is {ValueKind:JsonValueKind.Object} tf){
            var filter=sub.TrackFilter;filter.Present=true;
            bool TfFlag(string key,bool fallback)=>tf.Get(key) is {} v?OarJson.Bool(v,"trackFilter."+key):fallback;
            float TfNum(string key,float fallback)=>tf.Get(key) is {} v?OarJson.Float(v,"trackFilter."+key):fallback;
            filter.Enabled=TfFlag("enabled",false);
            if(tf.Get("mode") is {} mode)filter.Override=OarJson.Str(mode,"trackFilter.mode")=="override";
            filter.Weight=TfNum("weight",1);filter.BlendInTime=TfNum("blendInTime",0);filter.BlendOutTime=TfNum("blendOutTime",0);filter.BlendOutAtEnd=TfFlag("blendOutAtEnd",false);
            filter.SampleFrame=TfNum("sampleFrame",-1);filter.SyncToSourceCycle=TfFlag("syncToSourceCycle",false);
            if(tf.Get("loopSourcePrefixes") is {ValueKind:JsonValueKind.Array} prefixes)filter.LoopSourcePrefixes.AddRange(prefixes.EnumerateArray().Where(e=>e.ValueKind==JsonValueKind.String).Select(e=>e.GetString()??""));
            filter.ModelSpaceAnchor=TfFlag("modelSpaceAnchor",false);filter.NativeIdlePlayback=TfFlag("nativeIdlePlayback",false);filter.TriggerOnlySpecialIdle=TfFlag("triggerOnlySpecialIdle",false);
            filter.SkipAdditiveNonSourceFirstPerson=TfFlag("skipAdditiveNonSourceFirstPerson",true);filter.SkipAdditiveNonSourceThirdPerson=TfFlag("skipAdditiveNonSourceThirdPerson",true);
            filter.IncludeChildren=TfFlag("includeChildren",true);
            if(tf.Get("bones") is {ValueKind:JsonValueKind.Array} bones)filter.Bones.AddRange(OarJson.Strings(bones,"trackFilter.bones"));
            filter.ExcludeChildren=TfFlag("excludeChildren",true);
            if(tf.Get("excludeBones") is {ValueKind:JsonValueKind.Array} exclude)filter.ExcludeBones.AddRange(OarJson.Strings(exclude,"trackFilter.excludeBones"));
            if(tf.Get("freezeBones") is {ValueKind:JsonValueKind.Array} freeze)filter.FreezeBones.AddRange(OarJson.Strings(freeze,"trackFilter.freezeBones"));
            var unread=tf.EnumerateObject().Select(p=>p.Name).Where(n=>!FilterKeys.Contains(n)).ToList();
            if(unread.Count>0)sub.Problems.Add(new(OarSeverity.Info,"unread-keys",$"trackFilter keys the plugin does not read: {string.Join(", ",unread)}.","Parsing.cpp:857-902"));
        }
        var known=user?UserKeys:SubKeys;
        var extra=json.EnumerateObject().Select(p=>p.Name).Where(n=>!known.Contains(n)).ToList();
        if(extra.Count>0)sub.Problems.Add(new(OarSeverity.Info,"unread-keys",$"{file} keys the plugin does not read{(user?" from a user.json":"")}: {string.Join(", ",extra)}.",user?"Parsing.cpp:920-997":"Parsing.cpp:750-913"));
        if(!user&&sub.RequiredProjectName.Length+sub.OverrideAnimationsFolder.Length>0)sub.Problems.Add(new(OarSeverity.Info,"no-effect","requiredProjectName and overrideAnimationsFolder are read but nothing in the plugin acts on them.","ReplacerMods.cpp:8-12"));
        if(!user&&(sub.CustomBlendTimeOnLoop>=0||sub.CustomBlendTimeOnEcho>=0))sub.Problems.Add(new(OarSeverity.Info,"no-effect","customBlendTimeOnLoop and customBlendTimeOnEcho are read but nothing in the plugin acts on them; only customBlendTimeOnInterrupt and customBlendOutTime blend.","Hooks.cpp:10327-10331"));
    }

    // The file pass of ParseSubMod (Parsing.cpp:478-726): "name_N.hkx" is a variant of "name.hkx" when that base file is in
    // the same folder of the same submod; without a base it is a replacement of its own.
    static void RegisterFiles(OarSubMod sub,List<(string[] Relative,string Path)> list,OarFiles files)
    {
        string prefix=OarPaths.AfterMeshes(sub.Mod.Parent+"\\x");prefix=prefix.Length>2?prefix[..^2]:"";
        var entries=new List<(string[] Relative,string Path,string BaseKey,int Number,bool IsBase)>();var baseKeys=new HashSet<string>(StringComparer.Ordinal);
        foreach(var (relative,path) in list.OrderBy(f=>string.Join("\\",f.Relative).ToUpperInvariant(),StringComparer.Ordinal)){
            string stem=Path.GetFileNameWithoutExtension(relative[^1]),baseStem=stem;int number=-1;bool isBase=true;
            int underscore=stem.LastIndexOf('_');
            if(underscore>=0&&underscore+1<stem.Length&&stem.AsSpan(underscore+1).IndexOfAnyExceptInRange('0','9')<0){
                // std::stoi of the digits; a number too large for an int throws and costs the submod (Parsing.cpp:520).
                if(!int.TryParse(stem.AsSpan(underscore+1),out number))throw new OarTypeError($"the variant number of {relative[^1]} does not fit an int (std::stoi throws)");
                baseStem=stem[..underscore];isBase=false;
            }
            string baseKey=string.Join("\\",relative[..^1].Append(baseStem)).ToLowerInvariant();
            if(isBase)baseKeys.Add(baseKey);
            entries.Add((relative,path,baseKey,number,isBase));
        }
        OarReplacement Make((string[] Relative,string Path,string BaseKey,int Number,bool IsBase) file)
        {
            string original=((prefix.Length>0?prefix+"\\":"")+string.Join("\\",file.Relative)).ToLowerInvariant();
            return new OarReplacement{SubMod=sub,OriginalPath=original,Suffix=OarPaths.Suffix(original),RootSignature=OarPaths.RootSignature(file.Path),FirstPerson=OarPaths.FirstPerson(file.Path)};
        }
        OarVariant Variant((string[] Relative,string Path,string BaseKey,int Number,bool IsBase) file,string suffix)=>new(){File=file.Path,FileName=file.Relative[^1],Number=file.IsBase?-1:file.Number,CacheSuffix=suffix,FromArchive=files.FromArchive(file.Path),
            Weight=sub.VariantWeights.TryGetValue(file.Relative[^1],out float weight)?weight:1};
        foreach(var group in entries.GroupBy(e=>e.IsBase||baseKeys.Contains(e.BaseKey)?e.BaseKey:"\u0001"+string.Join("\\",e.Relative).ToLowerInvariant(),StringComparer.Ordinal)){
            var ordered=group.OrderBy(e=>e.IsBase?0:1).ThenBy(e=>e.Number).ToList();
            var replacement=Make(ordered[0]);
            replacement.Variants.Add(Variant(ordered[0],replacement.Suffix));
            foreach(var extra in ordered.Skip(1))replacement.Variants.Add(Variant(extra,replacement.Suffix+"__v"+extra.Number));
            sub.Replacements.Add(replacement);
            var clash=replacement.Variants.GroupBy(v=>v.CacheSuffix).FirstOrDefault(g=>g.Count()>1);
            if(clash!=null)sub.Problems.Add(new(OarSeverity.Warning,"variant-clash",$"{string.Join(" and ",clash.Select(v=>v.FileName))} have the same variant number, so they share one cache key ({clash.Key}) and one of the files is never played.","Parsing.cpp:674-683"));
        }
        if(sub.VariantWeights.Count>0){
            var names=sub.Replacements.Where(r=>r.HasVariants).SelectMany(r=>r.Variants).Select(v=>v.FileName).ToHashSet(StringComparer.Ordinal);
            var unused=sub.VariantWeights.Keys.Where(k=>!names.Contains(k)).ToList();
            if(unused.Count>0)sub.Problems.Add(new(OarSeverity.Warning,"weight-unused",$"variants.weights names no variant file of this submod: {string.Join(", ",unused)}. Names are matched with exact letter case against the file name.","Parsing.cpp:706-712"));
        }
        if(sub.VariantSequential&&sub.Replacements.Any(r=>r.HasVariants))sub.Problems.Add(new(OarSeverity.Info,"sequential",sub.RerollWhileActive
            ?"variants.mode is sequential with rerollPolicy whileActive: in this version of the plugin the sequence position is read back without advancing, so the base file plays every time."
            :"variants.mode is sequential, but with rerollPolicy onEachPlay (the default) the plugin always takes a weighted random pick; the mode is not consulted.","Hooks.cpp:9886-9919; Variants.cpp:42-53"));
    }

    void BuildTables()
    {
        foreach(var replacement in SubMods.Where(s=>!s.Rejected).SelectMany(s=>s.Replacements)){
            if(!BySuffix.TryGetValue(replacement.Suffix,out var list))BySuffix[replacement.Suffix]=list=[];
            list.Add(replacement);
        }
        // std::ranges::sort by priority, highest first (Hooks.cpp:4798-4802). Equal priorities keep registration order for the
        // list sizes seen in practice (the standard library sorts short ranges by insertion), which is not a promise.
        foreach(var key in BySuffix.Keys.ToList())BySuffix[key]=BySuffix[key].OrderByDescending(r=>r.SubMod.Priority).ThenBy(r=>r.SubMod.Order).ToList();
        foreach(var (suffix,list) in BySuffix){
            string leaf=OarPaths.Leaf(suffix);
            if(!LeafToSuffixes.TryGetValue(leaf,out var all))LeafToSuffixes[leaf]=all=[];
            all.Add(suffix);
            if(list.Any(r=>r.SubMod.LeafMatching)){if(!LeafOverride.TryGetValue(leaf,out var flagged))LeafOverride[leaf]=flagged=[];flagged.Add(suffix);}
        }
        foreach(var (leaf,suffixes) in LeafToSuffixes){
            var flagged=LeafOverride.GetValueOrDefault(leaf)??[];
            suffixes.Sort((a,b)=>{bool x=flagged.Contains(a),y=flagged.Contains(b);if(x!=y)return x?-1:1;if(a.Length!=b.Length)return b.Length.CompareTo(a.Length);return string.CompareOrdinal(a,b);});
        }
        foreach(var suffixes in LeafOverride.Values)
            suffixes.Sort((a,b)=>{int p=BySuffix[b].Max(r=>r.SubMod.Priority).CompareTo(BySuffix[a].Max(r=>r.SubMod.Priority));if(p!=0)return p;if(a.Length!=b.Length)return a.Length.CompareTo(b.Length);return string.CompareOrdinal(a,b);});
    }

    public IEnumerable<(string Owner,OarProblem Problem)> AllProblems()
    {
        foreach(var mod in Mods){
            foreach(var p in mod.Problems)yield return (mod.Name,p);
            foreach(var sub in mod.SubMods)foreach(var p in sub.Problems)yield return (sub.Label,p);
        }
    }
    public string Summary()=>$"{Mods.Count} mod(s), {SubMods.Count()} submod(s), {SubMods.Sum(s=>s.Replacements.Count)} replacement(s), {SubMods.Sum(s=>s.Replacements.Sum(r=>r.Variants.Count))} .hkx file(s), {ConfigFiles} config file(s) read, {SubMods.Count(s=>s.Rejected)} submod(s) the game would not load, parsed in {ParseMs:0} ms";
}
