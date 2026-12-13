using System.Text;
using FO4_Base_Library;
using BSA_BA2_Library_DLL.BethesdaArchive.Core;

namespace FO4Preview;
// Archive mounting and load order on fixtures this test writes itself: BA2 archives, plugins, ini files and a small
// Mod Organizer 2 instance. Runs without a window (--archive-test) and before the render check of --archive-order-smoke.
public static class ArchiveTests
{
    public static async Task Run()
    {
        var log=new List<string>();
        void Check(bool ok,string message){log.Add((ok?"PASS ":"FAIL ")+message);File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"archive-tests.txt"),log);if(!ok)throw new InvalidDataException(message);}
        string root=Environment.GetEnvironmentVariable("SSE_ARCHIVE_TEST_ROOT")??Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,@"..\..\..\..\verification\archive-fixtures"));
        string Folder(string name){string p=Path.Combine(root,name);Directory.CreateDirectory(p);return p;}
        const string shared=@"meshes\archive-test\shared.nif",loose=@"meshes\archive-test\loose.nif",old=@"meshes\archive-test\old.nif";
        void Archive(string folder,string name,params (string Path,byte[] Bytes)[] files){
            string destination=Path.Combine(folder,name),temporary=destination+".new";
            using(var stream=new FileStream(temporary,FileMode.Create,FileAccess.Write,FileShare.ReadWrite))
            Ba2WriterGNRL.Write(stream,files.Select(f=>new VirtualEntry{Directory=Path.GetDirectoryName(f.Path)!,FileName=Path.GetFileName(f.Path),Data=f.Bytes}),new Ba2WriterGNRL.Options{Version=1});
            File.Move(temporary,destination,true);
        }
        void Plugin(string folder,string name){var header=new byte[24];Bytes("TES4").CopyTo(header,0);File.WriteAllBytes(Path.Combine(folder,name),header);}
        void Loose(string folder,string path,string text){string file=Path.Combine(folder,path);Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.WriteAllText(file,text);}
        byte[] Bytes(string text)=>Encoding.UTF8.GetBytes(text);
        string baseRoot=Folder("base"),first=Folder("first"),second=Folder("second"),third=Folder("third"),fourth=Folder("fourth"),bad=Folder("bad");
        Archive(baseRoot,"Fallback - Main.ba2",(shared,Bytes("base")));
        Loose(baseRoot,loose,"loose");
        Archive(first,"Effects - Main.ba2",(shared,Bytes("first")),(old,Bytes("old")),(loose,Bytes("archive")));
        Archive(second,"Effects - Main.ba2",(shared,Bytes("second")),(@"meshes\archive-test\compressed.nif",Bytes(new string('X',16384))));
        Archive(third,"Other - Main.ba2",(shared,Bytes("third")));
        Archive(fourth,"Other - Main.ba2",(@"meshes\archive-test\unrelated.nif",Bytes("unrelated")));
        File.WriteAllText(Path.Combine(bad,"Effects - Main.ba2"),"invalid archive");
        var assets=new Assets();var progress=new Progress<string>();
        await assets.Mount(baseRoot,false,progress);
        await assets.Mount(first,true,progress);
        Check(assets.Text(shared)=="first","Mod archive overrides a base archive asset");
        Check(assets.Text(loose)=="loose","Base loose file wins over an added mod archive");
        Check(Encoding.UTF8.GetString(FilesDictionary_class.GetBytes(shared))=="first","Renderer asset bridge reads the mod archive using its full physical path");
        Check(Encoding.UTF8.GetString(FilesDictionary_class.GetBytes(loose))=="loose"&&assets.Source(loose)==Path.Combine(baseRoot,loose),"Renderer asset bridge reads a loose file through its mounted folder");
        await assets.Mount(second,true,progress);
        Check(assets.Text(shared)=="second"&&assets.Source(shared)==Path.Combine(second,"Effects - Main.ba2"),"Same-named archive in a later mod resolves to the correct physical source");
        Check(!assets.Exists(old),"Replacing a virtual archive removes entries absent from its replacement");
        Check(assets.Read(@"meshes\archive-test\compressed.nif").Length==16384,"Compressed BA2 payload extracts through the bundled reader");
        await assets.Mount(third,true,progress);Check(assets.Text(shared)=="third","Later distinct mod archive wins an asset conflict");
        await assets.Mount(fourth,true,progress);Check(assets.Text(shared)=="second","Replacing a later archive restores the earlier winning asset");
        await assets.Mount(bad,true,progress);
        Check(assets.Text(shared)=="second"&&assets.Diagnostics.Any(d=>d.Contains("Could not mount archive")),"Invalid replacement archive reports failure and preserves the previous valid data");
        var staleLocation=FilesDictionary_class.Dictionary[shared];
        FilesDictionary_class.ReleaseExternalArchiveReaders(Path.Combine(second,"Effects - Main.ba2"));
        Archive(second,"Effects - Main.ba2",(shared,Bytes("updated")));
        await assets.Mount(second,true,progress);
        Check(assets.Text(shared)=="updated"&&Encoding.UTF8.GetString(FilesDictionary_class.GetBytes(shared))=="updated"&&Encoding.UTF8.GetString(staleLocation.GetBytes())=="updated",
            "Reindexing after releasing archive handles refreshes reads and rejects stale entry indices");
        string empty=Folder("empty");await assets.Mount(empty,false,progress);
        Check(!assets.Exists(shared),"Opening a new base clears previous archive overlays");
        await assets.Mount(first,true,progress);Check(assets.Text(shared)=="first","A previously indexed archive can mount after a full asset reset");

        string ordered=Folder("ordered"),profile=Folder("profile");
        const string archiveClip=@"meshes\actors\character\animations\ordered.hkx";
        Archive(ordered,"Foo - Main.ba2",(shared,Bytes("foo")),(archiveClip,Bytes("foo-animation")));
        Archive(ordered,"Bar - Main.ba2",(shared,Bytes("bar")),(archiveClip,Bytes("bar-animation")));
        Archive(ordered,"Unlisted.ba2",(@"meshes\archive-test\unlisted.nif",Bytes("unlisted")));
        Plugin(ordered,"Foo.esp");Plugin(ordered,"Bar.esp");
        await assets.Mount(ordered,true,progress);
        Check(assets.Text(shared)=="foo","Without a profile the folder mounted last wins, and inside it archives follow plugin name order");
        string plugins=Path.Combine(profile,"plugins.txt"),ini=Path.Combine(profile,"Fallout4.ini"),custom=Path.Combine(profile,"Fallout4Custom.ini");
        File.Delete(custom);
        File.WriteAllText(ini,"[Archive]\nsResourceArchiveList=Unlisted.ba2\nsResourceArchiveList2=\n");
        File.WriteAllText(plugins,"*Foo.esp\n*Bar.esp\n");var records=new Records();records.Load(assets,plugins);
        Check(assets.Text(shared)=="bar"&&assets.Text(archiveClip)=="bar-animation","Active plugin order overrides archive filename and mount order for models and animations");
        Check(assets.Exists(@"meshes\archive-test\unlisted.nif"),"Archives named by the profile ini stay active without a matching plugin");
        Check(!assets.Exists(old)&&assets.Archives.Any(a=>!a.Active&&a.File.EndsWith("Effects - Main.ba2")),"An archive no ini list and no active plugin names stops contributing once a profile applies");
        File.WriteAllText(plugins,"*Bar.esp\n*Foo.esp\n");records.Load(assets,plugins);
        Check(assets.Text(shared)=="foo"&&Encoding.UTF8.GetString(FilesDictionary_class.GetBytes(shared))=="foo","Reversing active plugin order updates both public reads and the renderer bridge");
        File.WriteAllText(plugins,"*Bar.esp\nFoo.esp\n");records.Load(assets,plugins);
        Check(assets.Text(shared)=="bar","An inactive plugin archive cannot override an active plugin archive");
        File.WriteAllText(plugins,"Foo.esp\nBar.esp\n");records.Load(assets,plugins);
        Check(!assets.Exists(shared)&&!assets.Clips.Any(c=>c.Path==archiveClip),"Inactive archive assets disappear from the mounted paths and animation catalog");
        File.WriteAllText(plugins,"*Foo.esp\n");records.Load(assets,plugins);
        Check(assets.Text(shared)=="foo"&&assets.Clips.Any(c=>c.Path==archiveClip),"Reactivating an indexed archive restores its assets and animation catalog without stale winners");
        string overrideRoot=Folder("ordered-loose");Loose(overrideRoot,shared,"loose-order");await assets.Mount(overrideRoot,true,progress);records.Load(assets,plugins);
        Check(assets.Text(shared)=="loose-order","Loose assets still override archives after applying an explicit profile");
        string[] available=["Bar - Main.ba2","Foo - Textures.ba2","Foo - Main.ba2","Foo - Voices_en.ba2","Foobar - Main.ba2","Unlisted.ba2","Orphan.ba2","My - Mod - Main.ba2"];
        var order=ArchiveLoadOrder.Build(available,["Foo.esp","My - Mod.esl","Bar.esp"],[ini],false,out bool usedIni);
        Check(usedIni&&order.SequenceEqual(["Unlisted.ba2","Foo - Main.ba2","Foo - Textures.ba2","Foo - Voices_en.ba2","My - Mod - Main.ba2","Bar - Main.ba2"]),
            "Ini archives load first, then each active plugin's \"<plugin> - <component>.ba2\" archives in plugin order; a name that only starts like a plugin, and an unowned archive, do not load: "+string.Join(", ",order));
        Check(ArchiveLoadOrder.Build(available,[],[ini],true,out _).Count==available.Length,"Without a profile every indexed archive is active");
        await assets.Mount(empty,false,progress);
        File.WriteAllText(ini,"[Archive]\nsResourceArchiveList2=Custom.ba2\n");
        var partial=ArchiveLoadOrder.IniArchives([ini],out _);
        Check(partial.Contains("Fallout4 - Meshes.ba2")&&partial.Contains("Custom.ba2")&&partial.Contains("Fallout4 - Textures1.ba2")&&!partial.Contains("Fallout4 - Animations.ba2"),"A profile ini that sets one archive list replaces only that list; the others keep the shipped Fallout 4 values");
        File.WriteAllText(custom,"[Archive]\nsResourceArchiveList2=FromCustom.ba2\n");
        Check(ArchiveLoadOrder.IniArchives(ArchiveLoadOrder.IniFilesBeside(plugins,null),out _) is var layered&&layered.Contains("FromCustom.ba2")&&!layered.Contains("Custom.ba2"),"Fallout4Custom.ini overrides Fallout4.ini key by key");
        File.Delete(custom);
        string ccGame=Folder("cc-game"),ccData=Folder("cc-game/Data");
        File.WriteAllText(Path.Combine(ccGame,"Fallout4.ccc"),"# comment\n; comment\n Foo.esp \nfoo.ESP\nMissing.esl\n../Other.esp\n");
        Check(ImplicitPlugins.Read(new[]{ccData,ordered}).SequenceEqual(new[]{"Foo.esp","Missing.esl"}),"Creation Club list ignores comments, duplicate names and paths while retaining missing plugin diagnostics");
        Check(!ImplicitPlugins.Read(new[]{empty,ccData}).Any(),"An overlay Data directory cannot select a different game's Creation Club list");
        foreach(string name in new[]{"Foo.esp","Bar.esp"})File.Copy(Path.Combine(ordered,name),Path.Combine(ccData,name),true);
        var artRecord=new byte[24];Bytes("ARTO").CopyTo(artRecord,0);BitConverter.GetBytes((uint)0x800).CopyTo(artRecord,12);
        using(var plugin=new FileStream(Path.Combine(ccData,"Foo.esp"),FileMode.Append))plugin.Write(artRecord);
        Archive(ccData,"Foo - Main.ba2",(shared,Bytes("cc")),(archiveClip,Bytes("cc-animation")));
        Archive(ccData,"Bar - Main.ba2",(shared,Bytes("regular")));
        await assets.Mount(ccData,false,progress);
        // Mounting the same folder again must leave one copy of it.
        await assets.Mount(ccData,true,progress);
        Check(assets.Roots.Count==1&&assets.Folders.Count()==1,"Mounting a folder twice lists it once");
        File.WriteAllText(plugins,"Foo.esp\nBar.esp\n");records.Load(assets,plugins);
        Check(assets.Text(shared)=="cc"&&assets.Clips.Any(c=>c.Path==archiveClip),"Unstarred Creation Club plugin keeps its model and animation archive active");
        Check(records.Resolve("Foo.esp",0x800)?.Kind=="ARTO","Unstarred Creation Club visual-effect records load alongside their archives");
        Check(records.Diagnostics.Contains("Active plugin is missing: Missing.esl"),"Missing forced Creation Club plugin is reported");
        File.WriteAllText(plugins,"*Bar.esp\n*Foo.esp\n");records.Load(assets,plugins);
        Check(assets.Text(shared)=="regular","Creation Club archives precede regular plugins even when duplicated later in plugins.txt");
        File.WriteAllText(Path.Combine(ccGame,"Fallout4.ccc"),"# empty\n");records.Load(assets,plugins);
        Check(assets.Text(shared)=="cc","Reloading a changed Creation Club list restores ordinary explicit plugin ordering");

        // A single mod folder opened by itself, with the base game's archives filling in underneath.
        await assets.Mount(overrideRoot,false,progress);
        var (fallbackArchives,fallbackFiles)=assets.AddFallbackArchives(ccData);
        Check(fallbackArchives==2&&fallbackFiles==1&&assets.Text(shared)=="loose-order"&&assets.Exists(archiveClip)&&!assets.Exists("Foo.esp"),"Fallback archives add what the mounted folder lacks, below its loose files, without mounting the base folder's loose files");

        // The game loads exactly "<base> - Main.ba2", "<base> - Textures.ba2" and one voice archive per plugin.
        string exactIni=Path.Combine(profile,"exact.ini");
        string[] exactAvailable=["Foo.ba2","Foo - Extra.ba2","Foo - Main.ba2","Foo - Textures.ba2","Foo - Voices_en.ba2","Foo - Voices_de.ba2","Fallout4 - Meshes.ba2","Fallout4 - Nvflex.ba2","Fallout4 - Main.ba2"];
        File.WriteAllText(exactIni,"[Archive]\nsResourceArchiveList=Fallout4 - Meshes.ba2\n");
        var exact=ArchiveLoadOrder.Build(exactAvailable,["Fallout4.esm","Foo.esp"],[exactIni],false,out _);
        Check(exact.SequenceEqual(["Fallout4 - Meshes.ba2","Fallout4 - Main.ba2","Foo - Main.ba2","Foo - Textures.ba2","Foo - Voices_en.ba2"]),
            "A bare <plugin>.ba2, an odd suffix and an official archive no ini list names do not load; the plugin's Main, Textures and one voice archive do: "+string.Join(", ",exact));
        File.WriteAllText(exactIni,"[General]\nsLanguage = de\n[Archive]\nsResourceArchiveList=\n");
        Check(ArchiveLoadOrder.Build(exactAvailable,["Foo.esp"],[exactIni],false,out _) is var german&&german.Contains("Foo - Voices_de.ba2")&&!german.Contains("Foo - Voices_en.ba2"),"sLanguage picks the voice archive of that language and only that one");
        File.WriteAllText(exactIni,"[General]\nsLanguage=fr\n");
        Check(ArchiveLoadOrder.Build(exactAvailable,["Foo.esp"],[exactIni],false,out _) is var french&&french.Contains("Foo - Voices_en.ba2")&&!french.Contains("Foo - Voices_de.ba2"),"A language with no voice archive falls back to Voices_en");
        File.WriteAllText(exactIni,"[General]\nsLanguage=fr\n[Archive]\nsDLCDefaultVoiceSuffix=de\n");
        Check(ArchiveLoadOrder.Build(exactAvailable,["Foo.esp"],[exactIni],false,out _) is var fallback&&fallback.Contains("Foo - Voices_de.ba2")&&!fallback.Contains("Foo - Voices_en.ba2"),"The voice fallback follows sDLCDefaultVoiceSuffix");

        // An entry whose bytes cannot be extracted is reported, not read as an empty file. An entry stored empty reads empty.
        string broken=Folder("broken-entry");const string brokenPath=@"meshes\archive-test\broken.nif",emptyPath=@"meshes\archive-test\empty.nif";
        Archive(broken,"Broken - Main.ba2",(brokenPath,Bytes(new string('Y',16384))),(emptyPath,[]));
        {
            string file=Path.Combine(broken,"Broken - Main.ba2");var raw=File.ReadAllBytes(file);int recordCount=BitConverter.ToInt32(raw,12);bool damaged=false;
            // GNRL records follow the 24 byte header, 36 bytes each: hashes and flags (16), offset (8), packed size (4), size (4), align (4).
            for(int r=0;r<recordCount;r++){int at=24+r*36;long offset=BitConverter.ToInt64(raw,at+16);int packedSize=BitConverter.ToInt32(raw,at+24),size=BitConverter.ToInt32(raw,at+28);
                if(size==16384&&packedSize>0){for(long i=offset;i<offset+packedSize;i++)raw[i]=0xFF;damaged=true;}}
            Check(damaged,"The broken-entry fixture has a compressed entry to damage");
            File.WriteAllBytes(file,raw);
        }
        await assets.Mount(broken,false,progress);
        int reported=0;for(int i=0;i<2;i++)try{assets.Read(brokenPath);}catch(InvalidDataException ex)when(ex.Message.Contains(brokenPath)){reported++;}
        Check(reported==2&&assets.Diagnostics.Count(d=>d.Contains(brokenPath)&&d.Contains("Broken - Main.ba2"))==1,"A damaged archive entry throws on every read and is named once in the diagnostics");
        Check(assets.Read(emptyPath).Length==0,"An entry the archive stores as empty still reads as empty");

        // Decoded sounds belong to one mount: the same game path in another mount decodes again.
        byte[] Wave(int samples){var data=new byte[samples*2];for(int i=0;i<samples;i++)BitConverter.GetBytes((short)(i%100*100)).CopyTo(data,i*2);
            using var memory=new MemoryStream();using var writer=new BinaryWriter(memory);
            writer.Write("RIFF"u8);writer.Write(36+data.Length);writer.Write("WAVE"u8);writer.Write("fmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);
            writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(data.Length);writer.Write(data);writer.Flush();return memory.ToArray();}
        const string soundPath=@"sound\archive-test\cue.wav";
        string soundA=Folder("sound-a"),soundB=Folder("sound-b");
        Directory.CreateDirectory(Path.Combine(soundA,@"sound\archive-test"));Directory.CreateDirectory(Path.Combine(soundB,@"sound\archive-test"));
        File.WriteAllBytes(Path.Combine(soundA,soundPath),Wave(4410));File.WriteAllBytes(Path.Combine(soundB,soundPath),Wave(8820));
        using(var player=new SoundPlayer{Offline=true}){
            await assets.Mount(soundA,false,progress);int firstLength=player.Decode(assets,soundPath).Samples.Length;
            await assets.Mount(soundB,false,progress);int secondLength=player.Decode(assets,soundPath).Samples.Length;
            Check(firstLength==4410&&secondLength==8820,$"Another mount decodes a sound path again instead of playing the old mount's audio ({firstLength} then {secondLength} samples)");
        }

        // A Mod Organizer 2 instance: Data, three mods (one disabled), a separator and the overwrite folder.
        string mo=Folder("mo2"),moData=Folder(@"mo2\Game\Data"),moProfile=Folder(@"mo2\profiles\Test"),low=Folder(@"mo2\mods\Low"),high=Folder(@"mo2\mods\High"),off=Folder(@"mo2\mods\Off"),overwrite=Folder(@"mo2\overwrite");
        Folder(@"mo2\mods\Weapons_separator");
        File.WriteAllText(Path.Combine(mo,"ModOrganizer.ini"),"[General]\ngameName=Fallout 4\ngamePath=@ByteArray("+Path.Combine(mo,"Game").Replace(@"\",@"\\")+")\nselected_profile=@ByteArray(Test)\n");
        File.WriteAllText(Path.Combine(moProfile,"modlist.txt"),"# This file was automatically generated by Mod Organizer.\n-Off\n+High\n-Weapons_separator\n+Low\n*DLC: Automatron\n+Missing\n");
        File.WriteAllText(Path.Combine(moProfile,"plugins.txt"),"# comment\n*Low.esp\n*High.esp\nOff.esp\n");
        File.WriteAllText(Path.Combine(moProfile,"Fallout4.ini"),"[Archive]\nsResourceArchiveList=Base - Main.ba2\n");
        File.WriteAllText(Path.Combine(moProfile,"settings.ini"),"[General]\nLocalSettings=true\n");
        Plugin(moData,"Fallout4.esm");Archive(moData,"Base - Main.ba2",(shared,Bytes("data-archive")),(@"meshes\archive-test\base-only.nif",Bytes("base-only")));
        Loose(moData,@"meshes\archive-test\data-loose.nif","data");
        Plugin(low,"Low.esp");Archive(low,"Low - Main.ba2",(shared,Bytes("low-archive")),(@"meshes\archive-test\both-archives.nif",Bytes("low")),(@"meshes\archive-test\archive-vs-loose.nif",Bytes("low-archive")));
        Loose(low,@"meshes\archive-test\loose-conflict.nif","low");Loose(low,@"meshes\archive-test\data-loose.nif","low");
        Plugin(high,"High.esp");Archive(high,"High - Main.ba2",(@"meshes\archive-test\both-archives.nif",Bytes("high")),(@"meshes\archive-test\overwritten.nif",Bytes("high-archive")));
        Loose(high,@"meshes\archive-test\loose-conflict.nif","high");
        // A copy of Low's archive in a mod with higher priority replaces the whole file, as Mod Organizer's file system would.
        Archive(high,"Low - Main.ba2",(shared,Bytes("low-archive-from-high")),(@"meshes\archive-test\archive-vs-loose.nif",Bytes("high-copy")));
        Loose(low,@"meshes\archive-test\archive-vs-loose.nif","low-loose");
        Plugin(off,"Off.esp");Archive(off,"Off - Main.ba2",(shared,Bytes("off")));Loose(off,@"meshes\archive-test\loose-conflict.nif","off");
        Loose(overwrite,@"meshes\archive-test\overwritten.nif","overwrite");
        // A run that stopped early can leave the remount check's loose file behind.
        File.Delete(Path.Combine(overwrite,shared));
        // Archives the game does not load although their names start with an active plugin's name, and an official
        // archive that no ini list names; next to them an official archive the shipped list names, and two voice archives.
        Archive(low,"Low.ba2",(@"meshes\archive-test\bare.nif",Bytes("bare")));
        Archive(low,"Low - Extra.ba2",(@"meshes\archive-test\odd-suffix.nif",Bytes("odd")));
        Archive(moData,"Fallout4 - Extra.ba2",(@"meshes\archive-test\official-unlisted.nif",Bytes("unlisted")));
        Archive(moData,"Fallout4 - Animations.ba2",(@"meshes\archive-test\official-listed.nif",Bytes("listed")));
        Archive(low,"Low - Voices_en.ba2",(@"sound\voice\low.esp\line.fuz",Bytes("en")));
        Archive(low,"Low - Voices_de.ba2",(@"sound\voice\low.esp\line.fuz",Bytes("de")));
        // LocalSettings missing from the profile: Mod Organizer then follows profile_local_inis of the instance (default true).
        string moIni=File.ReadAllText(Path.Combine(mo,"ModOrganizer.ini"));
        File.WriteAllText(Path.Combine(moProfile,"settings.ini"),"[General]\nLocalSaves=true\n");
        bool localByDefault=Mo2Instance.Load(mo).IniFiles.Contains(Path.Combine(moProfile,"Fallout4.ini"));
        File.WriteAllText(Path.Combine(mo,"ModOrganizer.ini"),moIni+"[Settings]\nprofile_local_inis=false\n");
        bool globalOff=!Mo2Instance.Load(mo).IniFiles.Contains(Path.Combine(moProfile,"Fallout4.ini"));
        File.WriteAllText(Path.Combine(mo,"ModOrganizer.ini"),moIni);File.WriteAllText(Path.Combine(moProfile,"settings.ini"),"[General]\nLocalSettings=true\n");
        Check(localByDefault&&globalOff,"Without LocalSettings a profile uses its own ini files unless the instance sets profile_local_inis=false");
        var instance=Mo2Instance.Load(mo);
        Check(instance.Profile=="Test"&&instance.DataFolder==moData&&instance.ModFolders.SequenceEqual([low,high])&&instance.DisabledMods==1&&instance.OverwriteFolder==overwrite,
            "Instance import reads the game path and selected profile and orders enabled mods from lowest to highest priority, skipping disabled mods and separators");
        Check(instance.Diagnostics.Any(d=>d.Contains("Missing"))&&instance.ActivePlugins.SequenceEqual(ImplicitPlugins.Official.Concat(["Low.esp","High.esp"]))&&instance.IniFiles.SequenceEqual([Path.Combine(moProfile,"Fallout4.ini")]),
            "Instance import reports an enabled mod without a folder, lists starred plugins after the official masters, and takes the profile's own ini");
        await assets.MountInstance(instance,progress);
        Check(assets.Text(@"meshes\archive-test\loose-conflict.nif")=="high"&&assets.Text(@"meshes\archive-test\data-loose.nif")=="low","Among loose files the enabled mod with the highest priority wins, and any mod beats the Data folder");
        Check(assets.Text(@"meshes\archive-test\both-archives.nif")=="high"&&assets.Text(@"meshes\archive-test\base-only.nif")=="base-only","Among archives the later plugin wins, and ini archives sit underneath");
        Check(assets.Text(shared)=="low-archive-from-high"&&assets.Source(shared)==Path.Combine(high,"Low - Main.ba2"),"An archive file provided by two mods is taken from the one with the highest priority: "+assets.Text(shared)+" from "+assets.Source(shared));
        Check(assets.Text(@"meshes\archive-test\archive-vs-loose.nif")=="low-loose","A loose file in a low-priority mod beats an archive in a high-priority mod");
        Check(assets.Text(@"meshes\archive-test\overwritten.nif")=="overwrite","The overwrite folder wins over every mod");
        Check(!assets.Exists(@"meshes\archive-test\bare.nif")&&!assets.Exists(@"meshes\archive-test\odd-suffix.nif")&&!assets.Exists(@"meshes\archive-test\official-unlisted.nif")&&assets.Text(@"meshes\archive-test\official-listed.nif")=="listed",
            "An instance mounts neither a bare <plugin>.ba2, nor an odd suffix, nor an official archive the ini lists leave out; an official archive the shipped list names loads");
        Check(assets.Text(@"sound\voice\low.esp\line.fuz")=="en"&&!assets.Archives.Any(a=>a.File.EndsWith("Low - Voices_de.ba2")),"Without sLanguage only the Voices_en archive is mounted");
        Check(!assets.Paths.Any(p=>assets.Source(p).StartsWith(off,StringComparison.OrdinalIgnoreCase))&&!assets.Exists("Off.esp"),"A disabled mod contributes nothing");
        Check(assets.Roots.SequenceEqual([moData])&&assets.Folders.SequenceEqual([moData,low,high,overwrite])&&assets.SourceLabel(@"meshes\archive-test\loose-conflict.nif")=="High"&&assets.SourceLabel(@"meshes\archive-test\base-only.nif")=="Base - Main.ba2",
            "An instance lists the Data folder as the one mounted source and labels each file with its mod or base archive");
        records.Load(assets,instance.PluginsFile);
        Check(assets.Text(shared)=="low-archive-from-high"&&assets.Text(@"meshes\archive-test\both-archives.nif")=="high","Loading records for the instance's own plugins file keeps the archive order");
        // Reads keep returning real bytes while the instance remounts, because its unchanged archives keep their index.
        const string archived=@"meshes\archive-test\both-archives.nif";
        var archivedBefore=FilesDictionary_class.Dictionary[archived];
        int remountReads=0,remountFailures=0;var remounting=new CancellationTokenSource();
        var reader=Task.Run(()=>{while(!remounting.IsCancellationRequested){try{if(Encoding.UTF8.GetString(assets.Read(archived))!="high")remountFailures++;}catch(Exception){remountFailures++;}remountReads++;}});
        Loose(overwrite,shared,"later-overwrite");await assets.Remount(progress);
        remounting.Cancel();await reader;
        Check(assets.Instance!=null&&assets.Text(shared)=="later-overwrite","Remounting an instance reads the profile again and picks up new files");
        Check(remountFailures==0&&remountReads>0&&ReferenceEquals(FilesDictionary_class.Dictionary[archived],archivedBefore)&&Encoding.UTF8.GetString(archivedBefore.GetBytes())=="high",
            $"A remount keeps the index of an unchanged archive, so reads during it return real bytes ({remountReads} reads, {remountFailures} failed)");
        File.Delete(Path.Combine(overwrite,shared));
        Check(assets.SessionRoots.SequenceEqual([Path.Combine(mo,"ModOrganizer.ini")+"|Test"]),"An instance mount is saved as its ModOrganizer.ini and profile");
        await assets.Mount(empty,false,progress);await assets.MountAny(assets.Roots[0],false,progress);
        Check(assets.Instance==null,"A plain folder still mounts as a plain folder");
        await assets.MountAny(mo,false,progress);await assets.MountAny(overrideRoot,true,progress);
        Check(assets.Instance?.Profile=="Test"&&assets.Text(shared)=="loose-order"&&assets.SessionRoots.Count==2&&assets.Folders.Last()==overrideRoot,"An instance folder mounts as an instance through the common entry point, and a folder added afterwards goes on top");
        var saved=assets.SessionRoots.ToArray();await assets.Mount(empty,false,progress);
        for(int i=0;i<saved.Length;i++)await assets.MountAny(saved[i],i>0,progress);
        Check(assets.Instance?.Profile=="Test"&&assets.Text(shared)=="loose-order"&&assets.Text(@"meshes\archive-test\both-archives.nif")=="high","A saved session mounts the instance and its extra folder again");

        await assets.Mount(empty,false,progress);
        string archiveRender=Folder("render-mod");
        string fixtures=Path.GetFullPath(Path.Combine(SelfTest.RepoRoot,"particle-fixtures"));
        var fixture=ParticleFixture.Create(fixtures);
        Archive(archiveRender,"PreviewerEffects - Main.ba2",(@"meshes\previewer\fountain.nif",File.ReadAllBytes(fixture)),
            (@"textures\previewer\particle.dds",File.ReadAllBytes(Path.Combine(fixtures,@"textures\previewer\particle.dds"))),
            (@"meshes\actors\character\animations\archive-test.hkx",new byte[]{0}),
            (@"meshes\actors\character\animations\OpenAnimationReplacer\Packed\Sub\config.json",Bytes("{\"name\":\"Packed sub\",\"priority\":77}")),
            (@"meshes\actors\character\animations\OpenAnimationReplacer\Packed\Sub\archive-test.hkx",new byte[]{0}));
        await assets.Mount(archiveRender,true,progress);
        Check(assets.Clips.Any(c=>c.Name=="archive-test.hkx"&&c.Framework==ClipOverrides.Plain&&c.Actor=="character"),"Archived animations appear in the animation library");
        Check(assets.Clips.Single(c=>c.Framework=="OAR") is {Priority:77,Mod:"Packed"} packed&&packed.Group.StartsWith("Packed sub")&&assets.FromArchive(packed.Path)&&packed.ReplacementKey==@"meshes\actors\character\animations\archive-test.hkx",
            "A replacer submod packed whole into an archive, config included, is catalogued like a loose one");
        Check(assets.Source(@"textures\previewer\particle.dds").EndsWith("PreviewerEffects - Main.ba2")&&assets.Read(@"meshes\previewer\fountain.nif").Length>100,
            "Render fixture mesh and texture are both supplied exclusively by the mod archive");
        string orderRender=Folder("archive-order-render");string cards=BillboardTests.Fixture(fixtures);
        var white=File.ReadAllBytes(Path.Combine(fixtures,@"textures\previewer\particle.dds"));var black=(byte[])white.Clone();
        for(int i=128;i<black.Length;i+=4){black[i]=0;black[i+1]=0;black[i+2]=0;}
        Archive(orderRender,"White - Main.ba2",(@"meshes\previewer\billboards.nif",File.ReadAllBytes(cards)),(@"textures\previewer\particle.dds",white));
        Archive(orderRender,"Black - Main.ba2",(@"meshes\previewer\billboards.nif",File.ReadAllBytes(cards)),(@"textures\previewer\particle.dds",black));
        Plugin(orderRender,"White.esp");Plugin(orderRender,"Black.esp");
        File.WriteAllText(Path.Combine(orderRender,"Fallout4.ini"),"[Archive]\nsResourceArchiveList=\nsResourceArchiveList2=\n");
        File.WriteAllText(Path.Combine(orderRender,"white.txt"),"*Black.esp\n*White.esp\n");File.WriteAllText(Path.Combine(orderRender,"black.txt"),"*White.esp\n*Black.esp\n");
        log.Add("Render base: "+empty);log.Add("Render overlay: "+archiveRender);File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"archive-tests.txt"),log);
    }
}
