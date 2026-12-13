using System.Diagnostics;
using System.Text.Json;
using FO4_Base_Library;

namespace FO4Preview;

// Opening data (a Data folder, a Mod Organizer 2 instance, a mod folder), the record lists that follow from it, the
// saved session and scene files, and the Loaded sources list.
public sealed partial class MainWindow
{
    // The load order was picked by hand with Load order…; an instance's own plugins.txt does not replace it.
    bool pluginsChosen;
    async Task ChooseMount(bool overlay)
    {
        using var d=new FolderBrowserDialog{Description=overlay?"Choose a loose mod folder; later sources win":"Choose the Fallout 4 Data folder, a Mod Organizer 2 instance folder, or a single mod folder",UseDescriptionForTitle=true};
        if(d.ShowDialog(this)==DialogResult.OK)await Mount(d.SelectedPath,overlay);
    }
    async Task ChooseInstanceFile()
    {
        using var d=new OpenFileDialog{Title="Choose the ModOrganizer.ini of an instance",Filter="Mod Organizer 2 instance (ModOrganizer.ini)|ModOrganizer.ini"};
        if(d.ShowDialog(this)==DialogResult.OK)await Mount(d.FileName,false);
    }
    // Mounts a Data folder, a mod folder or a Mod Organizer 2 instance (its folder, its ModOrganizer.ini, or
    // "ini|profile"), loads the plugin records and fills the lists. An instance brings its profile's plugins.txt.
    async Task Mount(string folder,bool overlay,bool keepPlugins=false)
    {
        if(busy)return;busy=true;clock.Pause();UseWaitCursor=true;
        // The lists are rebuilt on pool threads while this runs, so the controls that read them are off until it ends,
        // as they are while a scene loads. Controls that were already off stay off.
        var paused=Controls.Cast<Control>().Where(c=>c!=status&&c.Enabled).ToList();foreach(var control in paused)control.Enabled=false;
        try {
            var watch=Stopwatch.StartNew();
            if(!overlay&&!keepPlugins){pluginsFile=null;pluginsChosen=false;}
            status.Text="Loading "+folder;await assets.MountAny(folder,overlay,new Progress<string>(s=>status.Text=s));
            if(assets.Instance!=null&&!pluginsChosen)pluginsFile=assets.Instance.PluginsFile;
            Timings["mountMs"]=watch.Elapsed.TotalMilliseconds;watch.Restart();
            status.Text="Reading plugin records…";
            await Task.Run(()=>{records.Load(assets,pluginsFile);effects.ReadConfigs();});
            Timings["recordsMs"]=watch.Elapsed.TotalMilliseconds;watch.Restart();
            await FillRecordLists(keep:true);
            Timings["recordListsMs"]=watch.Elapsed.TotalMilliseconds;watch.Restart();
            BuildTree();Timings["libraryPopulateMs"]=watch.Elapsed.TotalMilliseconds;Timings["libraryPopulateGroupMs"]=Timings["libraryFilterMs"];Timings["libraryPopulateNodes"]=Timings["libraryNodesCreated"];watch.Restart();
            RebuildScene();Timings["firstSceneMs"]=watch.Elapsed.TotalMilliseconds;
            status.Text=$"{assets.Clips.Count:N0} animations · {records.All.Count:N0} records · {weaponRows.Length:N0} weapons · "+(assets.Instance is {} instance?$"MO2 profile {instance.Profile}, {instance.ModFolders.Count:N0} mods":$"{assets.Roots.Count} source(s)")+" · render cap 60 FPS";
            SaveSession();
        }catch(Exception ex){ShowError(ex);}finally{foreach(var control in paused)control.Enabled=true;busy=false;UseWaitCursor=false;RefreshSources();}
    }
    // Fills the race, armor and weapon lists from the loaded records. With keep, the current race and weapon stay
    // selected by record key, so adding a mod folder does not change the character.
    async Task FillRecordLists(bool keep)
    {
        string? raceKey=keep?(races.SelectedItem as GameRecord)?.Key:null,weaponKey=keep?weaponRecord?.Key:null;
        var wornKeys=keep?scene.Fo4Worn.Select(w=>w.Key).ToArray():[];var oldSelection=keep?weaponSelection?.Clone():null;
        var rows=await Task.Run(ReadRecordRows);
        weaponRows=rows.Weapons;armorRows=rows.Armors;
        selecting=true;
        try{
            FillWeathers();
            var raceList=records.Of("RACE").ToArray();
            races.Items.Clear();races.Items.AddRange(raceList.Cast<object>().ToArray());
            var keptRace=raceKey==null?null:raceList.FirstOrDefault(r=>r.Key.Equals(raceKey,StringComparison.OrdinalIgnoreCase));
            if(keptRace!=null)races.SelectedItem=keptRace;
            else{var human=raceList.FirstOrDefault(r=>r.EditorId=="HumanRace");if(human!=null)races.SelectedItem=human;else if(races.Items.Count>0)races.SelectedIndex=0;if(raceKey!=null)assets.Diagnostics.Add("Selected race "+raceKey+" is no longer loaded; default race selected.");}
            // Records are new objects after a load: worn armor and the weapon are looked up again by key.
            scene.Fo4Worn.Clear();
            foreach(string key in wornKeys){if(records.All.GetValueOrDefault(key) is {Kind:"ARMO"} item)scene.Fo4Worn.Add(item);else assets.Diagnostics.Add("Worn armor "+key+" is no longer loaded; it was taken off.");}
            var keptWeapon=weaponKey==null?null:records.All.GetValueOrDefault(weaponKey);
            if(weaponKey!=null&&keptWeapon is not {Kind:"WEAP"}){assets.Diagnostics.Add("Selected weapon "+weaponKey+" is no longer loaded; weapon cleared.");keptWeapon=null;}
            // The actor in the scene was built from the old record objects; the next rebuild builds it anew.
            actorBuilt=false;
            if(keptWeapon!=null||weaponKey!=null)try{MountWeapon(keptWeapon,keptWeapon==null?null:oldSelection);}catch(Exception ex){assets.Diagnostics.Add("Weapon could not be assembled again: "+ex.Message);try{MountWeapon(null,null);}catch(Exception){}}
            // Profile picker for an instance with more than one profile.
            profiles.Items.Clear();
            bool several=assets.Instance is {Profiles.Count:>1};
            if(several){profiles.Items.AddRange(assets.Instance!.Profiles.Cast<object>().ToArray());profiles.SelectedItem=assets.Instance.Profiles.FirstOrDefault(p=>p.Equals(assets.Instance.Profile,StringComparison.OrdinalIgnoreCase));}
            profiles.Visible=profileLabel.Visible=several;
        }finally{selecting=false;}
        ApplyGameLighting();
        FillWeaponList();RefreshAttachPoints();PopulateArmor();
        FillNpcList();
    }
    void ChoosePlugins(){if(busy)return;using var d=new OpenFileDialog{Filter="MO2 / game load order (plugins.txt)|plugins.txt|Text files|*.txt"};if(d.ShowDialog()==DialogResult.OK){pluginsFile=d.FileName;pluginsChosen=true;Config_App.Current.Setting_PluginsTxtPath_FO4=pluginsFile;_=ReloadMounted();}}
    async Task ReloadMounted(){var roots=assets.SessionRoots.ToArray();for(int i=0;i<roots.Length;i++)await Mount(roots[i],i>0,keepPlugins:true);}

    sealed record SessionSettings(string[] Roots,string? Plugins,string[]? Dropped=null,int CameraSubject=1,bool FollowCamera=true,bool GridFloor=true,string? Race=null,int Sex=0,string[]? Armor=null,string? Weapon=null,string? Clip=null,double Time=0,double Fps=30,double Speed=1,bool Loop=true,bool RootMotion=true,bool Effects=true,float ParticleLod=0,string[]? Models=null,string? Skeleton=null,int Version=3,bool ShowWeapon=true,int ParticleBudget=2000,string[]? EffectOverlays=null,bool SnapFrames=false,string[]? Queue=null,bool QueuePlaying=false,double QueueBlend=.3,bool PlaySounds=false,bool ShowSkeleton=false,bool ShowBoneNames=false,string[]? BoneFilter=null,
        bool SimulateCloth=true,
        string? Npc=null,int NpcHead=0,bool NpcOutfit=false,
        bool CameraShake=true,
        bool PluginsChosen=false,bool FirstPersonBody=false,bool HeadParts=true,string? SkinTone=null,string[]? WeaponMods=null,int WeaponCombination=-1,bool WeaponAsPlayer=true,bool WeaponClipFilter=false,bool FirstPersonCamera=false,float ViewmodelFov=80,float WorldFov=80,string Game="Fallout4",string? Oar=null,
        bool GameLighting=false,string? Weather=null,double Hour=12,double GameExposure=-1,bool GameLut=true,double GameFacing=0,bool GameCharacterLight=true,bool AmbientOcclusion=true,bool ContactShadows=true);
    SessionSettings CaptureSettings()=>new(assets.SessionRoots.ToArray(),pluginsFile,assets.DroppedPaths.ToArray(),cameraSubject.SelectedIndex,followCamera.Checked,gridFloor.Checked,
        (races.SelectedItem as GameRecord)?.Key,sex.SelectedIndex,scene.Fo4Worn.Select(w=>w.Key).ToArray(),weaponRecord?.Key,selected?.Path,clock.Time,(double)fps.Value,(double)speed.Value,loop.Checked,rootMotion.Checked,effectToggle.Checked,(float)particleLod.Value,customModels.ToArray(),customSkeleton,ShowWeapon:showWeapon.Checked,ParticleBudget:(int)particleBudget.Value,EffectOverlays:effectOverlays.ToArray(),SnapFrames:snapFrames.Checked,Queue:queue.Select(q=>q.Path).ToArray(),QueuePlaying:QueuePlaying,QueueBlend:(double)queueBlend.Value,PlaySounds:playSounds.Checked,ShowSkeleton:showSkeleton.Checked,ShowBoneNames:showBoneNames.Checked,BoneFilter:scene.BoneFilter.OrderBy(b=>b,StringComparer.OrdinalIgnoreCase).ToArray(),
        SimulateCloth:simulateCloth.Checked,
        Npc:npcKey,NpcHead:npcHead.SelectedIndex,NpcOutfit:npcOutfit.Checked,
        CameraShake:cameraShake.Checked,
        PluginsChosen:pluginsChosen,FirstPersonBody:bodyView.SelectedIndex==1,HeadParts:headParts.Checked,SkinTone:ToneText(skinTone),WeaponMods:weaponSelection?.Mods.Select(m=>m.OmodKey+"#"+m.Index).ToArray(),WeaponCombination:weaponSelection?.Combination??-1,WeaponAsPlayer:weaponActor.SelectedIndex==0,WeaponClipFilter:libraryFolders!=null,FirstPersonCamera:fpCamera.Checked,ViewmodelFov:viewmodelFov.Value,WorldFov:(float)worldFov.Value,Oar:OarSceneJson(),
        GameLighting:gameLighting.Checked,Weather:(weatherPick.SelectedItem as Fo4Weather)?.EditorId,Hour:hourBar.Value/4.0,GameExposure:autoExposure.Checked?-1:exposureBar.Value,GameLut:gameLut.Checked,GameFacing:facingBar.Value*5,GameCharacterLight:characterLight.Checked,AmbientOcclusion:ambientOcclusion.Checked,ContactShadows:contactShadows.Checked);
    // Written to a temporary file and moved into place, so a crash or a full disk in the middle of the write cannot
    // leave half a settings file. A failure goes to the status line and does not throw: most callers are control
    // handlers with nothing to catch it.
    void SaveSession()
    {
        try{
            string text=JsonSerializer.Serialize(CaptureSettings(),new JsonSerializerOptions{WriteIndented=true});
            string temporary=settingsPath+".tmp";File.WriteAllText(temporary,text);File.Move(temporary,settingsPath,true);
        }catch(Exception ex){status.Text="Could not save the session: "+ex.Message;}
    }

    async Task ApplySettings(SessionSettings settings){
        ResetPreview(false);busy=true;UseWaitCursor=true;
        foreach(Control control in Controls)if(control!=status)control.Enabled=false;
        try{
        pluginsFile=settings.Plugins;pluginsChosen=settings.PluginsChosen;Config_App.Current.Setting_PluginsTxtPath_FO4=pluginsFile??"";
        var progress=new Progress<string>(message=>status.Text=message);
        await Task.Run(async()=>{
            foreach(string root in settings.Roots){
                if(Directory.Exists(root)||Mo2Instance.IsInstance(root.Split('|')[0])){((IProgress<string>)progress).Report("Loading scene source: "+root);await assets.MountAny(root,assets.Roots.Count>0,progress,false);}
                else assets.Diagnostics.Add("Scene source unavailable: "+root);
            }
            if(assets.Instance!=null&&!pluginsChosen)pluginsFile=assets.Instance.PluginsFile;
            ((IProgress<string>)progress).Report("Loading plugin records and animation library...");
            records.Load(assets,pluginsFile);effects.ReadConfigs();assets.RestoreDroppedPaths(settings.Dropped??[]);
        });
        await FillRecordLists(keep:false);
        customModels.AddRange(settings.Models??[]);effectOverlays.AddRange(settings.EffectOverlays??[]);customSkeleton=settings.Skeleton;
        selecting=true;
        try{
            sex.SelectedIndex=Math.Clamp(settings.Sex,0,1);bodyView.SelectedIndex=settings.FirstPersonBody?1:0;headParts.Checked=settings.HeadParts;
            skinTone=ParseTone(settings.SkinTone);skinSwatch.BackColor=skinTone??DefaultSkinTone;
            if(settings.Race!=null){var race=records.All.GetValueOrDefault(settings.Race);if(race?.Kind=="RACE")races.SelectedItem=race;else assets.Diagnostics.Add("Scene race unavailable: "+settings.Race);}
            ApplyNpcSettings(settings.Npc,settings.NpcHead,settings.NpcOutfit);
            scene.Fo4Worn.Clear();foreach(string key in settings.Armor??[]){if(records.All.GetValueOrDefault(key) is {Kind:"ARMO"} item)scene.Fo4Worn.Add(item);else assets.Diagnostics.Add("Scene armor unavailable: "+key);}
            weaponActor.SelectedIndex=settings.WeaponAsPlayer?0:1;
            if(settings.Weapon!=null){
                if(records.All.GetValueOrDefault(settings.Weapon) is {Kind:"WEAP"} weapon){
                    // The saved object mods, each as "record key#index". A mod that is no longer loaded is left out.
                    Fo4Selection? selection=null;
                    if(settings.WeaponMods!=null){
                        selection=new Fo4Selection{Combination=settings.WeaponCombination};
                        foreach(string text in settings.WeaponMods){int hash=text.LastIndexOf('#');string key=hash>0?text[..hash]:text;byte index=hash>0&&byte.TryParse(text[(hash+1)..],out byte parsed)?parsed:(byte)0;
                            if(records.All.ContainsKey(key))selection.Mods.Add(new Fo4InstalledMod(key,index));else assets.Diagnostics.Add("Scene weapon mod unavailable: "+key);}
                    }
                    scene.FirstPerson=settings.FirstPersonBody;MountWeapon(weapon,selection);
                }else assets.Diagnostics.Add("Scene weapon unavailable: "+settings.Weapon);
            }
            cameraSubject.SelectedIndex=Math.Clamp(settings.CameraSubject,0,2);followCamera.Checked=settings.FollowCamera;gridFloor.Checked=settings.GridFloor;showWeapon.Checked=settings.ShowWeapon;playSounds.Checked=settings.PlaySounds;showSkeleton.Checked=settings.ShowSkeleton;showBoneNames.Checked=settings.ShowBoneNames;scene.BoneFilter.Clear();foreach(string bone in settings.BoneFilter??[])scene.BoneFilter.Add(bone);snapFrames.Checked=settings.SnapFrames;particleBudget.Value=Math.Clamp(settings.ParticleBudget,0,65535);ParticleNif.PreviewBudget=(int)particleBudget.Value;
            viewmodelFov.Value=(int)Math.Clamp(Math.Round(float.IsFinite(settings.ViewmodelFov)?settings.ViewmodelFov:80),30,140);worldFov.Value=(decimal)Math.Clamp(float.IsFinite(settings.WorldFov)?settings.WorldFov:80,30,140);
            fpCamera.Checked=settings.FirstPersonCamera;fpCameraAuto=false;
            cameraShake.Checked=settings.CameraShake;
            queueBlend.Value=(decimal)Math.Clamp(double.IsFinite(settings.QueueBlend)?settings.QueueBlend:.3,0,2);
            simulateCloth.Checked=settings.SimulateCloth;scene.SimulateCloth=settings.SimulateCloth;
            ambientOcclusion.Checked=settings.AmbientOcclusion;contactShadows.Checked=settings.ContactShadows;scene.ScreenShadows.AmbientOcclusion=settings.AmbientOcclusion;scene.ScreenShadows.ContactShadows=settings.ContactShadows;
            RestoreGameLighting(settings.GameLighting,settings.Weather,settings.Hour,settings.GameExposure,settings.GameLut,settings.GameFacing,settings.GameCharacterLight);
        }finally{selecting=false;}
        ApplyGameLighting();
        loop.Checked=settings.Loop;rootMotion.Checked=settings.RootMotion;effectToggle.Checked=settings.Effects;
        fps.Value=(decimal)Math.Clamp(double.IsFinite(settings.Fps)?settings.Fps:30,1,240);speed.Value=(decimal)Math.Clamp(double.IsFinite(settings.Speed)?settings.Speed:1,.05,4);
        particleLod.Value=(decimal)Math.Clamp(float.IsFinite(settings.ParticleLod)?settings.ParticleLod:0,0,10);
        FillWeaponList();RefreshAttachPoints();
        if(settings.WeaponClipFilter&&weaponRecord!=null)ShowWeaponClips();else BuildTree();
        OarApplyScene(settings.Oar);
        status.Text="Preparing character meshes...";
        // A scene keeps the camera choice it was saved with; the clip's view does not change it on load.
        bool auto=autoFpCamera.Checked;
        if(settings.Clip!=null){var entry=assets.Clips.FirstOrDefault(c=>c.Path.Equals(settings.Clip,StringComparison.OrdinalIgnoreCase));
            if(entry!=null){selecting=true;try{autoFpCamera.Checked=false;}finally{selecting=false;}
                try{await SelectClip(entry,resetSpeed:false);}finally{selecting=true;try{autoFpCamera.Checked=auto;}finally{selecting=false;}preferences.AutoFirstPersonCamera=auto;}
                busy=true;clock.Pause();fps.Value=(decimal)Math.Clamp(double.IsFinite(settings.Fps)?settings.Fps:30,1,240);
                if(tree.Nodes.Count>0&&LibraryNode(entry) is {} node){selecting=true;try{node.EnsureVisible();}finally{selecting=false;}}
            }else assets.Diagnostics.Add("Scene animation unavailable: "+settings.Clip);}
        queue.Clear();
        foreach(string path in settings.Queue??[]){
            var entry=assets.Clips.FirstOrDefault(c=>c.Path.Equals(path,StringComparison.OrdinalIgnoreCase));
            if(entry==null){assets.Diagnostics.Add("Queued animation unavailable: "+path);continue;}
            queue.Add(entry with{});
        }
        RefreshQueue();
        // PlayQueue sets the speed back to 1; the saved speed is put back after it.
        if(settings.QueuePlaying&&queue.Count>0){busy=false;await PlayQueue();busy=true;clock.Pause();speed.Value=(decimal)Math.Clamp(double.IsFinite(settings.Speed)?settings.Speed:1,.05,4);}
        if(clip==null)RebuildScene();
        clock.Pause();clock.Seek(double.IsFinite(settings.Time)?settings.Time:0);scene.SetTime(clock.Time);
        UpdateFirstPersonCamera();UpdateDiagnostics();RefreshSources();SaveSession();status.Text="Scene loaded; playback paused.";
        }finally{busy=false;selecting=false;UseWaitCursor=false;foreach(Control control in Controls)control.Enabled=true;}
    }
    void ResetPreview(bool save=true){
        if(busy)return;sceneFile=null;clock.Pause();selecting=true;
        try{
            // The weapon comes out of the scene while the files it was built from are still mounted.
            try{if(scene.WeaponRecord!=null||scene.WeaponParts.Count>0)MountWeapon(null,null);}catch(Exception ex){File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"previewer.log"),DateTime.Now+" "+ex+"\n");}
            actorFresh=false;weaponAnimations=null;rigIndex=null;HideSuggestions();
            clip=null;selected=null;scene.Clip=null;previewingEffect=false;clock.Duration=1;clock.Seek(0);scene.Fo4Worn.Clear();scene.Fo4AddonIndex.Clear();queue.Clear();RefreshQueue();cues.Clear();customModels.Clear();effectOverlays.Clear();
            customSkeleton=null;actorSkeleton=null;bareSkeleton=null;clipRig=null;characterRace=null;actorBuilt=false;skinTone=null;skinSwatch.BackColor=DefaultSkinTone;libraryFolders=null;libraryFilterBar.Visible=false;
            gameLighting.Checked=false;ApplyGameLighting();
            gridFloor.Checked=true;loop.Checked=true;rootMotion.Checked=true;effectToggle.Checked=true;fps.Value=30;speed.Value=1;particleLod.Value=0;search.Clear();headParts.Checked=true;bodyView.SelectedIndex=0;additiveNote.Visible=false;
            referenceActions.Clear();referenceTargets.Clear();
            ResetNpc();
            assets.Reset();records.All.Clear();records.Diagnostics.Clear();effects.ReadConfigs();
            weaponRows=[];armorRows=[];weaponSearch.Clear();weaponList.Items.Clear();
            races.Items.Clear();armor.Items.Clear();equipped.Items.Clear();tree.Nodes.Clear();libraryRoot=new();effectSequence.Items.Clear();sex.SelectedIndex=0;profiles.Items.Clear();profiles.Visible=profileLabel.Visible=false;
            pluginsFile=null;pluginsChosen=false;Config_App.Current.Setting_PluginsTxtPath_FO4="";
            scene.FirstPerson=false;scene.Clear();scene.Commit();scene.SetTime(0);detail.Clear();events.Clear();Highlight.Clear();diagnostics.Clear();clipTitle.Text="No animation selected";SetTimeText("0.000 s · frame 0");timeline.Value=0;
        }finally{selecting=false;}
        RefreshAttachPoints();UpdateWeaponInfo();UpdateFirstPersonCamera();
        RefreshSources();if(save)SaveSession();status.Text="Preview reset. Load a scene or open a Data folder or MO2 instance.";
    }

    // What is mounted, in precedence order: the Mod Organizer 2 profile when there is one, then the Data folder and the
    // folders added by hand, each with the loose files and archives it contributed.
    void RefreshSources()
    {
        sources.BeginUpdate();sources.Items.Clear();
        if(assets.Instance is {} instance)
            sources.Items.Add(new SourceEntry($"MO2 instance · {Path.GetFileName(instance.InstanceFolder.TrimEnd('\\'))} · profile {instance.Profile} · {instance.ModFolders.Count:N0} mods enabled, {instance.DisabledMods:N0} disabled · {instance.ActivePlugins.Count:N0} plugins · {assets.Archives.Count(a=>a.Active):N0} BA2",instance.InstanceFolder,false));
        for(int i=0;i<assets.Roots.Count;i++){
            string root=assets.Roots[i];
            int loose=assets.LooseCount(root);
            int packed=assets.Archives.Count(a=>a.Active&&string.Equals((Path.GetDirectoryName(a.File)??"").TrimEnd('\\'),root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase));
            sources.Items.Add(new SourceEntry($"{i+1} · {(i==0?(assets.Instance!=null?"Game Data":"Base"):"Mod folder")} · {Path.GetFileName(root.TrimEnd('\\'))}   {loose:N0} loose · {packed} BA2",root,i>0||assets.Instance==null));
        }
        sources.Items.Add(new SourceEntry(pluginsFile==null?"Load order: none selected · every plugin found is loaded, archives in folder order":"Load order: "+Path.GetFileName(pluginsFile)+" · "+Path.GetDirectoryName(pluginsFile),pluginsFile??"",false));
        if(assets.DroppedPaths.Count>0)sources.Items.Add(new SourceEntry($"Dropped animations: {assets.DroppedPaths.Count:N0} file(s) kept in the library","",false));
        if(assets.Roots.Count==0)sources.Items.Add(new SourceEntry("Nothing mounted yet. Use Open Data, then Add mod folder.","",false));
        sources.EndUpdate();((WrappedListBox)sources).Reflow();
    }
    async Task RemoveSource()
    {
        if(busy||sources.SelectedItem is not SourceEntry{Folder:true} e)return;
        // The first session root stands for the instance or the base folder; the rest are the folders added on top.
        var session=assets.SessionRoots.ToArray();var mounted=assets.Roots.ToArray();
        var roots=session.Where((_,i)=>!(i<mounted.Length&&mounted[i].Equals(e.Path,StringComparison.OrdinalIgnoreCase)&&(i>0||assets.Instance==null))).ToArray();
        if(roots.Length==0){status.Text="The only mounted folder cannot be removed; open a different Data folder instead.";return;}
        for(int i=0;i<roots.Length;i++)await Mount(roots[i],i>0,keepPlugins:true);
        status.Text="Removed "+e.Path+" and reloaded "+roots.Length+" source(s).";
    }
}
