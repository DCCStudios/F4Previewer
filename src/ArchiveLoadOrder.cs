namespace FO4Preview;
// Which Fallout 4 archives load, and in what order. A later archive wins a path conflict.
//
// 1. The archives the ini files name, in the key order xEdit reads them (wbImplementation.pas, FindBSAs):
//    sResourceIndexFileList, sResourceStartUpArchiveList, sResourceArchiveList, sResourceArchiveList2.
// 2. For each active plugin in load order, with its extension taken off, exactly three names: "<base> - Main.ba2",
//    "<base> - Textures.ba2" and "<base> - Voices_<sLanguage>.ba2", the voice archive falling back to
//    "<base> - Voices_<sDLCDefaultVoiceSuffix>.ba2" (default "en") when the language one is absent. That is the rule
//    Fallout4.exe follows (RVA 0x11D180 of 1.10.163; the exe holds the strings " - Main.ba2", " - Textures.ba2",
//    " - Voices_", "sLanguage:General" and "sDLCDefaultVoiceSuffix:Archive"). Any other name, a bare "<base>.ba2"
//    included, loads only when an ini list names it. So "Fallout4 - Meshes.ba2" loads because the ini lists name it,
//    not because Fallout4.esm is active.
internal static class ArchiveLoadOrder
{
    internal static readonly string[] IniKeys=["sResourceIndexFileList","sResourceStartUpArchiveList","sResourceArchiveList","sResourceArchiveList2"];
    // Fallout4_Default.ini as shipped, for a mount that has no ini at all.
    static readonly Dictionary<string,string> Shipped=new(StringComparer.OrdinalIgnoreCase){
        ["sResourceIndexFileList"]="Fallout4 - Textures1.ba2, Fallout4 - Textures2.ba2, Fallout4 - Textures3.ba2, Fallout4 - Textures4.ba2, Fallout4 - Textures5.ba2, Fallout4 - Textures6.ba2, Fallout4 - Textures7.ba2, Fallout4 - Textures8.ba2, Fallout4 - Textures9.ba2",
        ["sResourceStartUpArchiveList"]="Fallout4 - Startup.ba2, Fallout4 - Shaders.ba2, Fallout4 - Interface.ba2",
        ["sResourceArchiveList"]="Fallout4 - Voices.ba2, Fallout4 - Meshes.ba2, Fallout4 - MeshesExtra.ba2, Fallout4 - Misc.ba2, Fallout4 - Sounds.ba2, Fallout4 - Materials.ba2",
        ["sResourceArchiveList2"]="Fallout4 - Animations.ba2"};
    /// <summary>The ini file a game folder ships with, when it is there. <paramref name="dataFolder"/> is the Data folder.</summary>
    internal static string[] DefaultIniFiles(string dataFolder)
    {
        string? game=Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dataFolder));
        string file=game==null?"":Path.Combine(game,"Fallout4_Default.ini");
        return File.Exists(file)?[file]:[];
    }
    /// <summary>The ini files that apply to a profile, lowest priority first: the game's default ini, then Fallout4.ini
    /// and Fallout4Custom.ini beside the profile's plugins file.</summary>
    internal static string[] IniFilesBeside(string profileFile,string? dataFolder)
    {
        string folder=Path.GetDirectoryName(Path.GetFullPath(profileFile))!;
        return (dataFolder==null?[]:DefaultIniFiles(dataFolder)).Concat(new[]{"Fallout4.ini","Fallout4Custom.ini"}.Select(n=>Path.Combine(folder,n)).Where(File.Exists)).ToArray();
    }
    /// <summary>The values of <paramref name="keys"/> in <paramref name="section"/>, read across <paramref name="iniFiles"/>
    /// in order. A later file replaces a key an earlier file set. Inside one file a repeated key keeps its last value
    /// (Windows' GetPrivateProfileString would keep the first; which one the game's reader keeps is not established).</summary>
    static Dictionary<string,string> IniValues(IEnumerable<string> iniFiles,string section,IReadOnlyCollection<string> keys)
    {
        var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string ini in iniFiles){
            if(!File.Exists(ini))continue;
            string current="";
            foreach(string raw in File.ReadLines(ini)){
                string line=raw.Split(';',2)[0].Trim();
                if(line.StartsWith('[')){current=line.Trim('[',']').Trim();continue;}
                int equal=line.IndexOf('=');if(equal<0||!current.Equals(section,StringComparison.OrdinalIgnoreCase))continue;
                string key=line[..equal].Trim();
                if(keys.Contains(key,StringComparer.OrdinalIgnoreCase))values[key]=line[(equal+1)..].Trim();
            }
        }
        return values;
    }
    /// <summary>The archive names the ini files list. A later file replaces a key an earlier file set; a key no file
    /// sets takes the shipped value, and a key set to nothing stays empty. <paramref name="usedIni"/> is false when no
    /// file set any of the keys.</summary>
    internal static List<string> IniArchives(IEnumerable<string> iniFiles,out bool usedIni)
    {
        var lists=IniValues(iniFiles,"Archive",IniKeys);
        usedIni=lists.Count>0;
        var names=new List<string>();
        foreach(string key in IniKeys)
            foreach(string name in (lists.TryGetValue(key,out var value)?value:Shipped[key]).Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
                string file=Path.GetFileName(name);
                if(file.EndsWith(".ba2",StringComparison.OrdinalIgnoreCase)&&!names.Contains(file,StringComparer.OrdinalIgnoreCase))names.Add(file);
            }
        return names;
    }
    /// <summary>The voice suffixes the game tries for a plugin's voice archive: sLanguage from [General] (default "en"),
    /// then sDLCDefaultVoiceSuffix from [Archive] (default "en") when the first is absent.</summary>
    internal static (string Language,string Fallback) VoiceLanguages(IEnumerable<string> iniFiles)
    {
        var files=iniFiles as IReadOnlyCollection<string>??iniFiles.ToArray();
        string language=IniValues(files,"General",["sLanguage"]).GetValueOrDefault("sLanguage","").Trim();
        string fallback=IniValues(files,"Archive",["sDLCDefaultVoiceSuffix"]).GetValueOrDefault("sDLCDefaultVoiceSuffix","").Trim();
        return (language.Length>0?language:"en",fallback.Length>0?fallback:"en");
    }
    /// <summary>The archives the game loads for one plugin, in load order, out of the names <paramref name="present"/>
    /// says exist: "<base> - Main.ba2", "<base> - Textures.ba2", then one voice archive.</summary>
    internal static IEnumerable<string> PluginArchives(string plugin,Func<string,bool> present,(string Language,string Fallback) voices)
    {
        string stem=Path.GetFileNameWithoutExtension(plugin);
        foreach(string component in new[]{"Main","Textures"}){string name=$"{stem} - {component}.ba2";if(present(name))yield return name;}
        string voice=$"{stem} - Voices_{voices.Language}.ba2";
        if(present(voice))yield return voice;
        else{voice=$"{stem} - Voices_{voices.Fallback}.ba2";if(present(voice))yield return voice;}
    }
    /// <summary>The plugin an archive name looks like it belongs to: the file name up to its last " - ", or the whole
    /// name without one. Only for ordering the archives of a mount without a profile, where every archive loads; it
    /// does not decide what loads.</summary>
    internal static string Owner(string archive)
    {
        string stem=Path.GetFileNameWithoutExtension(archive);int at=stem.LastIndexOf(" - ",StringComparison.Ordinal);
        return at>0?stem[..at]:stem;
    }
    // Within one plugin of a mount without a profile: Main first, then the rest by name.
    internal static int ComponentRank(string archive)=>Path.GetFileNameWithoutExtension(archive).EndsWith(" - Main",StringComparison.OrdinalIgnoreCase)?0:1;
    /// <summary>The archives of <paramref name="available"/> that load, first to last. <paramref name="available"/> is
    /// in mount order. With <paramref name="includeUnowned"/> the archives that neither an ini list nor a plugin
    /// claims load last, in mount order; that is the rule for a mount without a profile.</summary>
    internal static List<string> Build(IReadOnlyList<string> available,IEnumerable<string> plugins,IEnumerable<string> iniFiles,bool includeUnowned,out bool usedIni)
    {
        var inis=iniFiles as IReadOnlyCollection<string>??iniFiles.ToArray();
        var present=new HashSet<string>(available,StringComparer.OrdinalIgnoreCase);
        var taken=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var order=new List<string>();
        void Add(string name){if(present.TryGetValue(name,out var actual)&&taken.Add(actual))order.Add(actual);}
        foreach(string name in IniArchives(inis,out usedIni))Add(name);
        var voices=VoiceLanguages(inis);
        foreach(string plugin in plugins)foreach(string name in PluginArchives(plugin,present.Contains,voices))Add(name);
        if(includeUnowned)foreach(string name in available)Add(name);
        return order;
    }
}
