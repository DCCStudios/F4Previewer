namespace FO4Preview;

/// <summary>One profile of a Mod Organizer 2 instance, read from disk: where the game is, which mod folders are
/// enabled and in what order, and which plugins and ini files the profile uses. Nothing is written.</summary>
public sealed class Mo2Instance
{
    /// <summary>ModOrganizer.ini of the instance.</summary>
    public string IniPath {get;private set;}="";
    public string InstanceFolder {get;private set;}="";
    public string GameName {get;private set;}="";
    public string GameFolder {get;private set;}="";
    /// <summary>The game's Data folder, the bottom of the virtual file system.</summary>
    public string DataFolder {get;private set;}="";
    public string Profile {get;private set;}="";
    public string ProfileFolder {get;private set;}="";
    public string ModsFolder {get;private set;}="";
    /// <summary>Files written by tools while the game ran. Its files win over every mod.</summary>
    public string OverwriteFolder {get;private set;}="";
    /// <summary>The enabled mod folders, lowest priority first, so a later folder wins a file conflict.</summary>
    public IReadOnlyList<string> ModFolders {get;private set;}=[];
    public int DisabledMods {get;private set;}
    /// <summary>The profile's plugins.txt. A leading * marks an active plugin.</summary>
    public string PluginsFile {get;private set;}="";
    public string LoadOrderFile {get;private set;}="";
    /// <summary>The ini files that apply, lowest priority first: the game's Fallout4_Default.ini, then Fallout4.ini and
    /// Fallout4Custom.ini from the profile (or from Documents\My Games\Fallout4 when the profile does not keep its own).</summary>
    public IReadOnlyList<string> IniFiles {get;private set;}=[];
    /// <summary>Plugins the game loads for this profile, in load order: the official masters, the Creation Club list
    /// from Fallout4.ccc, then the starred lines of plugins.txt. Names whose file is absent are still listed.</summary>
    public IReadOnlyList<string> ActivePlugins {get;private set;}=[];
    /// <summary>The profiles this instance has.</summary>
    public IReadOnlyList<string> Profiles {get;private set;}=[];
    public List<string> Diagnostics {get;}=[];

    // Qt writes paths as @ByteArray(F:\\Games\\Fallout 4) or as plain text with forward slashes.
    static string Value(string raw)
    {
        raw=raw.Trim();
        if(raw.StartsWith("@ByteArray(",StringComparison.Ordinal)&&raw.EndsWith(')'))raw=raw["@ByteArray(".Length..^1];
        if(raw.Length>=2&&raw[0]=='"'&&raw[^1]=='"')raw=raw[1..^1];
        return raw.Replace(@"\\",@"\").Replace('/','\\');
    }
    static Dictionary<string,string> ReadIni(string file)
    {
        var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);string section="";
        foreach(string raw in File.ReadLines(file)){
            string line=raw.Trim();
            if(line.Length==0||line[0] is ';' or '#')continue;
            if(line[0]=='['){section=line.Trim('[',']');continue;}
            int equal=line.IndexOf('=');if(equal>0)values[section+"/"+line[..equal].Trim()]=line[(equal+1)..];
        }
        return values;
    }
    /// <summary>True when a path is a ModOrganizer.ini file or a folder that holds one.</summary>
    public static bool IsInstance(string path)=>Path.GetFileName(path).Equals("ModOrganizer.ini",StringComparison.OrdinalIgnoreCase)?File.Exists(path):File.Exists(Path.Combine(path,"ModOrganizer.ini"));
    /// <summary>Reads an instance. <paramref name="path"/> is ModOrganizer.ini or the folder that holds it;
    /// <paramref name="profile"/> is a profile name, or null for the one selected in Mod Organizer.</summary>
    public static Mo2Instance Load(string path,string? profile=null)
    {
        string ini=Directory.Exists(path)?Path.Combine(path,"ModOrganizer.ini"):path;
        ini=Path.GetFullPath(ini);
        if(!File.Exists(ini))throw new FileNotFoundException("ModOrganizer.ini was not found. Pick the file, or the folder of a Mod Organizer 2 instance.",ini);
        var values=ReadIni(ini);
        string Setting(string key,string fallback)=>values.TryGetValue(key,out var v)&&Value(v).Length>0?Value(v):fallback;
        var instance=new Mo2Instance{IniPath=ini,InstanceFolder=Path.GetDirectoryName(ini)!};
        string baseFolder=Setting("Settings/base_directory",instance.InstanceFolder);
        string Folder(string key,string name){
            string value=Setting("Settings/"+key,Path.Combine(baseFolder,name)).Replace("%BASE_DIR%",baseFolder,StringComparison.OrdinalIgnoreCase);
            return Path.GetFullPath(Path.IsPathRooted(value)?value:Path.Combine(baseFolder,value));
        }
        instance.GameName=Setting("General/gameName","");
        instance.GameFolder=Setting("General/gamePath","");
        if(instance.GameFolder.Length==0)throw new InvalidDataException(ini+" has no gamePath.");
        if(instance.GameName.Length>0&&!instance.GameName.Contains("Fallout 4",StringComparison.OrdinalIgnoreCase))
            instance.Diagnostics.Add($"Mod Organizer instance manages \"{instance.GameName}\", not Fallout 4.");
        instance.DataFolder=Path.Combine(instance.GameFolder,"Data");
        instance.ModsFolder=Folder("mod_directory","mods");
        instance.OverwriteFolder=Folder("overwrite_directory","overwrite");
        string profiles=Folder("profiles_directory","profiles");
        instance.Profiles=Directory.Exists(profiles)?Directory.GetDirectories(profiles).Select(Path.GetFileName).Cast<string>().OrderBy(n=>n,StringComparer.OrdinalIgnoreCase).ToArray():[];
        instance.Profile=profile??Setting("General/selected_profile","");
        if(instance.Profile.Length==0)instance.Profile=instance.Profiles.FirstOrDefault()??throw new InvalidDataException(ini+" names no profile and the profiles folder is empty.");
        instance.ProfileFolder=Path.Combine(profiles,instance.Profile);
        string modlist=Path.Combine(instance.ProfileFolder,"modlist.txt");
        if(!File.Exists(modlist))throw new FileNotFoundException($"Profile \"{instance.Profile}\" has no modlist.txt. Profiles found: {string.Join(", ",instance.Profiles)}",modlist);
        // modlist.txt runs from the highest priority down. + is enabled, - disabled, * a game or Creation Club file
        // set that lives in Data and has no mod folder. Separators are entries whose name ends in _separator.
        var enabled=new List<string>();int disabled=0;
        foreach(string raw in File.ReadLines(modlist)){
            string line=raw.TrimEnd();
            if(line.Length<2||line[0]=='#')continue;
            string name=line[1..];
            if(name.EndsWith("_separator",StringComparison.OrdinalIgnoreCase))continue;
            if(line[0]=='-'){disabled++;continue;}
            if(line[0]!='+')continue;
            string folder=Path.Combine(instance.ModsFolder,name);
            if(Directory.Exists(folder))enabled.Add(folder);else instance.Diagnostics.Add("Enabled mod has no folder: "+name);
        }
        enabled.Reverse();
        instance.ModFolders=enabled;instance.DisabledMods=disabled;
        instance.PluginsFile=Path.Combine(instance.ProfileFolder,"plugins.txt");
        instance.LoadOrderFile=Path.Combine(instance.ProfileFolder,"loadorder.txt");
        // A profile keeps its own ini files when LocalSettings is on; otherwise the game's Documents folder is used.
        // Without the key Mod Organizer decides as Profile::findProfileSettings does (modorganizer src/profile.cpp):
        // on when the profile holds a backup "fallout4.ini_", otherwise the instance's [Settings] profile_local_inis,
        // which defaults to true (settings.cpp, profileLocalInis).
        static bool On(string value)=>value.Trim().ToLowerInvariant() is not ("false" or "0" or "");
        string profileSettings=Path.Combine(instance.ProfileFolder,"settings.ini");
        bool local=File.Exists(profileSettings)&&ReadIni(profileSettings).TryGetValue("General/LocalSettings",out var localValue)?On(localValue)
            :File.Exists(Path.Combine(instance.ProfileFolder,"fallout4.ini_"))||!values.TryGetValue("Settings/profile_local_inis",out var globalValue)||On(globalValue);
        string iniFolder=local?instance.ProfileFolder:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"My Games","Fallout4");
        instance.IniFiles=ArchiveLoadOrder.DefaultIniFiles(instance.DataFolder).Concat(new[]{"Fallout4.ini","Fallout4Custom.ini"}.Select(n=>Path.Combine(iniFolder,n)).Where(File.Exists)).ToArray();
        var plugins=new List<string>(ImplicitPlugins.Official);
        plugins.AddRange(ImplicitPlugins.Read([instance.DataFolder]));
        if(File.Exists(instance.PluginsFile))plugins.AddRange(File.ReadLines(instance.PluginsFile).Select(l=>l.Trim()).Where(l=>l.StartsWith('*')).Select(l=>l[1..].Trim()));
        else instance.Diagnostics.Add("Profile has no plugins.txt; only the official and Creation Club plugins count as active.");
        instance.ActivePlugins=plugins.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return instance;
    }
    public override string ToString()=>$"{Profile} ({ModFolders.Count:N0} mods enabled, {DisabledMods:N0} disabled, {ActivePlugins.Count:N0} plugins)";
}
