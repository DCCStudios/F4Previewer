using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FO4Preview;

// The animation library: every clip in the mounted files, loose or inside a BA2, described from its path alone.
// No animation file is opened here.
//
// A clip is an .hkx under an "Animations" folder, which leaves out the skeleton, behavior and character files that
// sit beside it (Behaviors, Characters, CharacterAssets); Classify has the one exception the game ships. The gesture
// files under Sound\Voice are not listed. Open Animation Replacer folders follow the Fallout 4 port's
// own parser (OpenAnimationReplacer\src\Parsing.cpp):
//   <any folder under meshes\actors\<race>>\OpenAnimationReplacer\<mod>\<submod>\<path mirrored from that folder>
// The mod's config.json gives name, author and description. The submod's config.json gives priority, disabled,
// conditions and playback options; a user.json beside it overrides the fields it sets. A submod without a config
// still loads, with the priority its folder name starts with (or 0) and no conditions. "name_3.hkx" beside
// "name.hkx" in the same submod folder is a variant of it. This file lists the clips and shows each config as text.
// OarLibrary.cs parses the configs field by field as the plugin does, and OarConditions.cs and OarResolver.cs evaluate
// the conditions and pick the submod that wins.
public sealed partial class ClipCatalog(Assets assets)
{
    public const string ThirdPersonLabel="3rd person",FirstPersonLabel="1st person";
    const string OarFolder="OpenAnimationReplacer";
    readonly Dictionary<string,(JsonElement? Json,string Body)> configs=new(StringComparer.OrdinalIgnoreCase);
    static readonly JsonSerializerOptions Indented=new(){WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    static string Join(IEnumerable<string> parts)=>string.Join("\\",parts);
    static string Text(JsonElement? json,string key)=>json is {} j&&j.ValueKind==JsonValueKind.Object&&j.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??"":"";
    static JsonElement? Property(JsonElement? json,string key)=>json is {} j&&j.ValueKind==JsonValueKind.Object&&j.TryGetProperty(key,out var value)?value:null;
    static bool? Flag(JsonElement? json,string key)=>Property(json,key) is {} p?p.ValueKind==JsonValueKind.True?true:p.ValueKind==JsonValueKind.False?false:null:null;
    static int? Integer(JsonElement? json,string key)=>Property(json,key) is {ValueKind:JsonValueKind.Number} p&&p.TryGetInt32(out int value)?value:null;
    [GeneratedRegex(@"^\s*[+-]?\d+")]private static partial Regex LeadingInteger();
    // The priority a submod gets from its folder name alone, as std::stoi reads it: a leading integer, else 0.
    internal static int FolderPriority(string folder)=>LeadingInteger().Match(folder) is {Success:true} m&&int.TryParse(m.Value.Trim(),out int value)?value:0;
    (JsonElement? Json,string Body) Read(string path)
    {
        if(configs.TryGetValue(path,out var found))return found;
        if(!assets.Exists(path))return configs[path]=(null,"");
        string body=assets.Text(path);
        try{
            using var doc=JsonDocument.Parse(body,new JsonDocumentOptions{CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true});
            return configs[path]=(doc.RootElement.Clone(),JsonSerializer.Serialize(doc.RootElement,Indented));
        }catch(JsonException ex){
            string warning=$"Config {path}: {ex.Message}";if(!assets.Diagnostics.Contains(warning))assets.Diagnostics.Add(warning);
            return configs[path]=(null,body+"\n\nPARSE ERROR: "+ex.Message);
        }
    }
    /// <summary>Where a clip sits, read from the path of the animation it is (or replaces): the actor folder under
    /// meshes\actors, first or third person, and the folders below Animations. Null when the path is not under an
    /// Animations folder, which is how skeleton, behavior and character files are told apart from clips.</summary>
    public static (string Actor,string Perspective,string Category)? Classify(string path)
    {
        var parts=Assets.Normalize(path).Split('\\');
        int meshes=Array.FindLastIndex(parts,p=>p.Equals("meshes",StringComparison.OrdinalIgnoreCase));
        int animations=Array.FindIndex(parts,meshes+1,p=>p.Equals("animations",StringComparison.OrdinalIgnoreCase));
        int start=meshes+1;
        bool actors=start<parts.Length-1&&parts[start].Equals("actors",StringComparison.OrdinalIgnoreCase);
        if(actors)start++;
        if(animations<0){
            // A few shipped folders hold clips without an Animations folder (Actors\DLC03\PowerArmor\Weapon\LeverAction,
            // Actors\DLC03\PowerArmor\1stPerson\LeverRifle). Under meshes\actors, a file at least one folder below the
            // actor folder counts as a clip unless a folder on the way holds project data.
            if(!actors||meshes<0)return null;
            int actorEnd=start+(DlcFolder().IsMatch(parts[start])?2:1);
            if(parts.Length-1<=actorEnd||parts.Skip(start).SkipLast(1).Any(NotClipFolder))return null;
            var below=parts.Skip(actorEnd).SkipLast(1).ToArray();
            return (Join(parts.Skip(start).Take(actorEnd-start)),below.Any(FirstPersonMarked)?FirstPersonLabel:ThirdPersonLabel,Join(below.Where(p=>!FirstPersonFolder(p))));
        }
        if(animations==parts.Length-1)return null;
        int end=animations>start&&FirstPersonFolder(parts[animations-1])?animations-1:animations;
        return (Join(parts.Skip(start).Take(end-start)),parts.Skip(start).SkipLast(1).Any(FirstPersonMarked)?FirstPersonLabel:ThirdPersonLabel,Join(parts.Skip(animations+1).SkipLast(1)));
    }
    // Open Animation Replacer's own test (Hooks.cpp): first person character clips sit under _1stPerson, first person
    // weapon clips under folders named 1stPerson<Weapon>, so any folder with "1stperson" in its name marks first person.
    static bool FirstPersonMarked(string name)=>name.Contains("1stperson",StringComparison.OrdinalIgnoreCase);
    [GeneratedRegex(@"^DLC\d+$",RegexOptions.IgnoreCase)]private static partial Regex DlcFolder();
    // The base game writes _1stPerson; Nuka-World and Far Harbor power armor folders drop the underscore.
    static bool FirstPersonFolder(string name)=>name.Equals("_1stperson",StringComparison.OrdinalIgnoreCase)||name.Equals("1stperson",StringComparison.OrdinalIgnoreCase);
    static bool NotClipFolder(string name)=>name.Equals("behaviors",StringComparison.OrdinalIgnoreCase)||name.Equals("characters",StringComparison.OrdinalIgnoreCase)||
        name.Equals("characterassets",StringComparison.OrdinalIgnoreCase)||name.Equals("character assets",StringComparison.OrdinalIgnoreCase);
    // The replacer folders of a path: the index of OpenAnimationReplacer when a mod, a submod and a file follow it.
    static int OarIndex(string[] parts)
    {
        int index=Array.FindIndex(parts,p=>p.Equals(OarFolder,StringComparison.OrdinalIgnoreCase));
        return index>=0&&parts.Length>index+3?index:-1;
    }
    /// <summary>True for an .hkx that is an animation clip: one under an Animations folder, or one inside an Open
    /// Animation Replacer submod.</summary>
    public static bool IsClip(string path)=>path.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)&&(Classify(path)!=null||OarIndex(Assets.Normalize(path).Split('\\'))>=0);
    // Mods spell folders in their own case ("character", "Character"). The library groups by these names, so every
    // clip gets the spelling the first clip in path order uses; ordinal order puts the capitalised game spelling first.
    readonly Dictionary<string,string> spellings=new(StringComparer.OrdinalIgnoreCase);
    string Spelling(string name)=>name.Length==0?name:spellings.TryGetValue(name,out var known)?known:spellings[name]=name;
    // The plugin's own reading of every pack (OarLibrary), by submod folder: its priority and disabled flag as the game
    // reads them, and what the game would reject. Loaded once per Build; a lone Describe goes without it.
    Dictionary<string,OarSubMod>? oarSubMods;
    public IEnumerable<ClipEntry> Build()
    {
        try{oarSubMods=OarLibrary.Load(OarFiles.From(assets)).SubMods.GroupBy(s=>s.Root,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);}
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){oarSubMods=null;assets.Diagnostics.Add("Open Animation Replacer packs could not be read: "+ex.Message);}
        foreach(string path in assets.Paths.Where(IsClip).OrderBy(p=>p,StringComparer.Ordinal)){
            var clip=Describe(path);
            yield return clip with{Actor=Spelling(clip.Actor),Category=Spelling(clip.Category)};
        }
    }
    public ClipEntry Describe(string path)
    {
        var parts=Assets.Normalize(path).Split('\\');
        int oar=OarIndex(parts);
        string source=assets.SourceLabel(path),framework=ClipOverrides.Plain,mod=source,group="",configPath="",variantGroup="",variantDetails="";
        int? priority=null;bool disabled=false;string replacementKey=ClipOverrides.FromMeshes(parts);
        var body=new StringBuilder();
        JsonElement? conditions=null;
        void Section(string heading,string config){
            if(!assets.Exists(config))return;
            body.AppendLine(heading).AppendLine(config).AppendLine("Source: "+assets.Source(config)).AppendLine(Read(config).Body).AppendLine();
        }
        if(oar>=0){
            framework="OAR";
            string modRoot=Join(parts.Take(oar+2)),subRoot=Join(parts.Take(oar+3));
            var info=Read(modRoot+"\\config.json").Json;
            mod=Text(info,"name");if(mod.Length==0)mod=parts[oar+1];
            Section("MOD · CONFIGURATION (name, author and description only)",modRoot+"\\config.json");
            string author=subRoot+"\\config.json",user=subRoot+"\\user.json";
            bool hasAuthor=assets.Exists(author),hasUser=assets.Exists(user);
            var authorData=hasAuthor?Read(author).Json:null;var userData=hasUser?Read(user).Json:null;
            configPath=hasAuthor?author:hasUser?user:"";
            group=Text(authorData,"name");if(group.Length==0)group=parts[oar+2];
            if(!hasAuthor)group+=" (no config)";
            priority=Integer(userData,"priority")??Integer(authorData,"priority")??FolderPriority(parts[oar+2]);
            disabled=Flag(userData,"disabled")??Flag(authorData,"disabled")??false;
            conditions=Property(userData,"conditions")!=null?userData:authorData;
            Section("SUBMOD · CONFIGURATION",author);
            Section("SUBMOD · USER OVERRIDES (each field set here replaces the author's)",user);
            if(!hasAuthor)body.AppendLine("This submod has no config.json. Open Animation Replacer still loads it: no conditions, priority "+priority+" from the folder name.");
            else if(authorData==null)body.AppendLine("The submod's config.json could not be parsed; Open Animation Replacer loads the folder with default settings.");
            string project=Text(authorData,"requiredProjectName");
            if(project.Length>0)body.AppendLine("Applies only to the behavior project: "+project);
            // A file named like "reload_2.hkx" is a variant when "reload.hkx" sits beside it in the same submod folder.
            string stem=System.IO.Path.GetFileNameWithoutExtension(parts[^1]);int underscore=stem.LastIndexOf('_');
            var relative=parts.Skip(oar+3).ToArray();
            if(underscore>0&&underscore<stem.Length-1&&stem.AsSpan(underscore+1).IndexOfAnyExceptInRange('0','9')<0){
                string baseName=stem[..underscore]+".hkx";
                if(assets.Exists(Join(parts.SkipLast(1).Append(baseName)))){
                    variantGroup=baseName;relative[^1]=baseName;
                    var variants=Property(userData,"variants")??Property(authorData,"variants");
                    string mode=Text(variants,"mode");
                    variantDetails="variant "+stem[(underscore+1)..];
                    if(Property(Property(variants,"weights"),parts[^1]) is {ValueKind:JsonValueKind.Number} weight)variantDetails+=" · weight "+weight;
                    if(mode.Length>0)variantDetails+=" · "+mode;
                    body.AppendLine("Variant of: "+Join(relative));
                }
            }
            // The plugin matches a replacement by the path after "Animations\". A replacer folder placed straight under
            // the race or _1stPerson folder has no Animations folder in its path, so one is put back to line the key
            // up with the clip it replaces.
            bool anchored=parts.Take(oar).Concat(relative.SkipLast(1)).Any(p=>p.Equals("animations",StringComparison.OrdinalIgnoreCase));
            replacementKey=ClipOverrides.FromMeshes(parts.Take(oar).Concat(anchored?[]:["Animations"]).Concat(relative));
            body.AppendLine("Replaces: "+replacementKey);
            if(oarSubMods!=null&&oarSubMods.TryGetValue(subRoot,out var parsed)){
                priority=parsed.Priority;disabled=parsed.Disabled;
                if(parsed.Rejected)group+=" (not loaded by the game)";
                var findings=parsed.Problems.Concat(parsed.Mod.Problems).ToList();
                if(findings.Count>0){body.AppendLine().AppendLine("WHAT THE GAME DOES WITH THIS CONFIG");foreach(var finding in findings)body.AppendLine("  "+finding);}
            }
            group+=" · priority "+priority;
            if(disabled)body.AppendLine("Disabled in the submod's configuration. Manual preview remains available.");
            body.AppendLine("This is the config as written. The OAR tab evaluates its conditions against the actor state and says which submod wins.");
        }
        var place=Classify(replacementKey);
        string actor=place?.Actor??"",perspective=place?.Perspective??"",category=place?.Category??"";
        if(oar<0)group=place==null?System.IO.Path.GetDirectoryName(path)??"":string.Join(" · ",new[]{actor,perspective,category.Length>0?category:"(Animations)"}.Where(p=>p.Length>0));
        // A mod's plain file either takes the place of a base game file or adds one the game does not have.
        string origin=oar>=0||!assets.FromMod(path)?"":assets.InBaseGame(path)?ClipOverrides.Replacer:ClipOverrides.ModOwn;
        string summary=$"{framework} / {mod} / {group}\nSource mod: {source}\n";
        if(origin==ClipOverrides.Replacer)summary+="Replaces the base game's file of the same path.\n";
        if(place!=null||oar>=0)summary+=$"Actor: {actor} · {perspective}{(category.Length>0?" · "+category:"")}\n";
        if(priority.HasValue)summary+="Active priority: "+priority+"\n";
        if(variantGroup.Length>0)summary+=$"Replaces: {variantGroup} · {variantDetails}\n";
        if(disabled)summary+="Disabled in OAR; manual preview is available.\n";
        return new(path,framework,mod,group,configPath,summary+"\n"+ConditionOutline.Render(conditions)+"\n"+body){
            SourceName=source,VariantGroup=variantGroup,VariantDetails=variantDetails,Priority=priority,Disabled=disabled,ReplacementKey=replacementKey,
            Actor=actor,Perspective=perspective,Category=category,Origin=origin
        };
    }
}

// Which other clips would replace a clip in game. OAR picks, for one animation file, the enabled submod with the
// highest priority whose conditions pass; conditions are not evaluated here, so these are the submods that can win.
public static class ClipOverrides
{
    public const string Plain="Vanilla / loose";
    // Library subgroups, under the mod's own folder name, for plain clips that a mod supplies (ClipEntry.Origin).
    public const string Replacer="Replaces vanilla",ModOwn="New animations";
    public static string FromMeshes(IEnumerable<string> parts)
    {
        var list=parts.SelectMany(p=>p.Split('\\',StringSplitOptions.RemoveEmptyEntries)).ToList();
        int meshes=list.FindLastIndex(p=>p.Equals("meshes",StringComparison.OrdinalIgnoreCase));
        return string.Join("\\",meshes>=0?list.Skip(meshes):list);
    }
    public static ILookup<string,ClipEntry> Index(IEnumerable<ClipEntry> clips)=>clips.Where(c=>c.ReplacementKey.Length>0).ToLookup(c=>c.ReplacementKey,StringComparer.OrdinalIgnoreCase);
    // Enabled OAR submods, other than the clip's own, that hold the same animation with a higher priority (any
    // priority when the clip is a plain file). One clip per submod, highest priority first.
    public static List<ClipEntry> For(ClipEntry entry,ILookup<string,ClipEntry> index)
    {
        if(entry.ReplacementKey.Length==0)return [];
        long own=entry.Framework==Plain?long.MinValue:entry.Priority??long.MinValue;
        // A clip dropped in from outside the mounted folders (a rooted path) is not part of the load, so it overrides nothing.
        return index[entry.ReplacementKey].Where(o=>o.Framework!=Plain&&!o.Disabled&&!System.IO.Path.IsPathRooted(o.Path)&&o.Priority is int p&&p>own
                &&!(o.ConfigPath.Length>0&&o.ConfigPath.Equals(entry.ConfigPath,StringComparison.OrdinalIgnoreCase)))
            .GroupBy(o=>o.ConfigPath.Length>0?o.ConfigPath:o.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First())
            .OrderByDescending(o=>o.Priority).ThenBy(o=>o.Path,StringComparer.OrdinalIgnoreCase).ToList();
    }
    public static string Describe(ClipEntry entry,List<ClipEntry> overriders,int limit=int.MaxValue)
    {
        if(overriders.Count==0)return "";
        var text=new StringBuilder($"Overridden by {overriders.Count} higher-priority {(overriders.Count==1?"folder":"folders")} holding {System.IO.Path.GetFileName(entry.ReplacementKey)} (conditions are not evaluated):");
        foreach(var o in overriders.Take(limit))text.Append($"\n  {o.Framework} · {o.LibraryMod} / {o.Group}\n      {System.IO.Path.GetDirectoryName(o.Path)}");
        if(overriders.Count>limit)text.Append($"\n  and {overriders.Count-limit} more (see Configuration & source)");
        return text.ToString();
    }
}
