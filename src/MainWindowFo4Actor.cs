using System.Diagnostics;
using FO4_Base_Library;

namespace FO4Preview;

// The Fallout 4 actor in the window: which skeleton and body a clip plays on, the scene rebuild, clip selection,
// armor, skin tone and the first person camera controls.
public sealed partial class MainWindow
{
    const string HumanSkeletonNif=@"meshes\actors\character\characterassets\skeleton.nif";
    static readonly Color DefaultSkinTone=Color.FromArgb(255,233,218,216);
    // The skeleton a clip asked for, as a third person NIF passed to the actor build (null: the race's own), and the
    // skeleton NIF to draw alone when no loaded race uses the clip's rig.
    string? actorSkeleton,bareSkeleton;
    Fo4SkeletonChoice? clipRig;
    Fo4RigIndex? rigIndex;long rigRevision=-1;
    // The last human race picked, so a human clip after a creature clip goes back to it.
    GameRecord? characterRace;
    // What the last actor build used, to tell a rebuild of the same actor from a new one.
    string? builtRace;bool builtFemale,builtFirstPerson,builtHead,actorBuilt;string? builtSkeleton;
    // The first person camera was turned on by a first-person clip, not by hand; a third-person clip turns it off again.
    bool fpCameraAuto;
    readonly Label additiveNote=new(){AutoSize=true,Padding=new Padding(8),ForeColor=Color.FromArgb(255,214,120),Visible=false};
    internal readonly Dictionary<string,double> Timings=new(StringComparer.Ordinal);

    Fo4RigIndex RigIndex()
    {
        if(rigIndex==null||rigRevision!=assets.Revision){rigIndex=new Fo4RigIndex(assets.Paths,assets.Read);rigRevision=assets.Revision;}
        return rigIndex;
    }
    void BuildCharacterControls()
    {
        skinSwatch.BackColor=DefaultSkinTone;
        bodyView.SelectedIndexChanged+=(_,_)=>{if(!selecting)RebuildScene();};
        headParts.CheckedChanged+=(_,_)=>{if(!selecting)RebuildScene();};
        slot.SelectedIndexChanged+=(_,_)=>PopulateArmor();
    }
    void BuildCameraControls()
    {
        viewmodelFov.Value=(int)Math.Clamp(Math.Round(preferences.ViewmodelFov),30,140);worldFov.Value=(decimal)Math.Clamp(preferences.WorldFov,30,140);
        autoFpCamera.Checked=preferences.AutoFirstPersonCamera;fpCamera.Checked=preferences.FirstPersonCamera;
        scene.ViewmodelFov=viewmodelFov.Value;scene.WorldFov=(float)worldFov.Value;viewmodelFovLabel.Text=$"Viewmodel FOV {viewmodelFov.Value}";
        cameraShake.Checked=preferences.CameraShake;scene.CameraShakeEnabled=cameraShake.Checked;scene.ClipLoops=loop.Checked;
        // ValueChanged fires for every step of a drag, so the picture follows the slider.
        // The value is saved a moment after the last change, so the arrow keys and the wheel save it as a drag does,
        // and a drag writes the file once and not for every step.
        var fovSave=new System.Windows.Forms.Timer{Interval=400};Disposed+=(_,_)=>fovSave.Dispose();
        fovSave.Tick+=(_,_)=>{fovSave.Stop();SavePreferences();if(!busy&&!selecting)try{SaveSession();}catch(Exception ex){status.Text="Could not save the session: "+ex.Message;}};
        viewmodelFov.ValueChanged+=(_,_)=>{scene.ViewmodelFov=viewmodelFov.Value;viewmodelFovLabel.Text=$"Viewmodel FOV {viewmodelFov.Value}";preferences.ViewmodelFov=viewmodelFov.Value;UpdateFirstPersonCamera();viewport.InvalidateRender();if(!busy&&!selecting){fovSave.Stop();fovSave.Start();}};
        // The wheel moves the slider only when the slider has the focus; scrolling the tab with the pointer over it does not.
        viewmodelFov.MouseWheel+=(_,e)=>{if(!viewmodelFov.Focused&&e is HandledMouseEventArgs wheel)wheel.Handled=true;};
        worldFov.ValueChanged+=(_,_)=>{scene.WorldFov=(float)worldFov.Value;preferences.WorldFov=(float)worldFov.Value;viewport.InvalidateRender();if(!busy&&!selecting)SaveSession();};
        fpCamera.CheckedChanged+=(_,_)=>{if(selecting)return;fpCameraAuto=false;preferences.FirstPersonCamera=fpCamera.Checked;UpdateFirstPersonCamera();if(!busy)SaveSession();};
        autoFpCamera.CheckedChanged+=(_,_)=>{preferences.AutoFirstPersonCamera=autoFpCamera.Checked;SavePreferences();};
        cameraShake.CheckedChanged+=(_,_)=>{scene.CameraShakeEnabled=cameraShake.Checked;preferences.CameraShake=cameraShake.Checked;SavePreferences();viewport.InvalidateRender();if(!busy&&!selecting)SaveSession();};
        loop.CheckedChanged+=(_,_)=>scene.ClipLoops=loop.Checked;
        scene.CameraEventNoteChanged+=()=>{if(IsHandleCreated&&!IsDisposed&&actorBuilt)BeginInvoke(UpdateFirstPersonCamera);};
        UpdateFirstPersonCamera();
    }
    // The camera option only applies to a first-person build. Turning it off, or leaving first person, shows the orbit
    // view again; the scene keeps the orbit state while the first person camera is on.
    void UpdateFirstPersonCamera()
    {
        bool firstPerson=scene.FirstPerson&&actorBuilt&&!previewingEffect;
        fpCamera.Enabled=viewmodelFov.Enabled=worldFov.Enabled=firstPerson;
        bool on=firstPerson&&fpCamera.Checked;
        if(scene.FirstPersonCamera!=on)scene.FirstPersonCamera=on;
        cameraNote.Text=!firstPerson?"The first person camera needs the first person arms: pick a first-person clip, or First person arms under Character."
            :on?$"Looking through the skeleton's Camera node. Viewmodel FOV {viewmodelFov.Value} is {Scene.HorizontalFov(viewmodelFov.Value,Math.Max(.1f,(float)viewport.Width/Math.Max(1,viewport.Height))):0} degrees across in this viewport."
            :"Orbit camera. Tick First person camera to see the arms as the player does.";
        if(firstPerson&&scene.CameraEventNote.Length>0)cameraNote.Text+="\n"+scene.CameraEventNote;
        UpdateCameraHint();
    }
    void ChooseSkinTone()
    {
        using var dialog=new ColorDialog{FullOpen=true,Color=skinTone??DefaultSkinTone};
        if(dialog.ShowDialog(this)==DialogResult.OK)SetSkinTone(dialog.Color);
    }
    void SetSkinTone(Color? tone){skinTone=tone;skinSwatch.BackColor=tone??DefaultSkinTone;RebuildScene();}
    static string? ToneText(Color? c)=>c is {} v?$"#{v.R:X2}{v.G:X2}{v.B:X2}":null;
    static Color? ParseTone(string? value)=>value is {Length:7}&&value[0]=='#'&&int.TryParse(value.AsSpan(1),System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out int rgb)?Color.FromArgb(255,rgb>>16&255,rgb>>8&255,rgb&255):null;
    // Armor for the chosen slot, or every armor for All. A filter typed in the armor list stays across slot changes,
    // and the first armor it matches is picked.
    void PopulateArmor()
    {
        if(slot.SelectedItem is not SlotChoice choice)return;
        armor.Items.Clear();
        armor.Items.AddRange(armorRows.Where(r=>choice.Bit is not int bit||(r.Record.Slots&(1u<<bit))!=0).Cast<object>().ToArray());
        if(armor.Items.Count==0)return;
        var list=(SearchableComboBox)armor;int first=armor.Items.Cast<object>().ToList().FindIndex(list.Matches);
        armor.SelectedIndex=Math.Max(0,first);
    }
    // An armor in the list: the name the game shows, then the EditorID and plugin.
    sealed record RecordRow(GameRecord Record,string Label,string Key,bool HasModel){public override string ToString()=>Label;}
    RecordRow[] armorRows=[];
    void Equip(){if(armor.SelectedItem is RecordRow row&&scene.EquipFo4Armor(row.Record))RebuildScene();}
    void RefreshWorn()
    {
        equipped.Items.Clear();equipped.Items.AddRange(scene.Fo4Worn.Cast<object>().ToArray());((WrappedListBox)equipped).Reflow();
    }
    Dictionary<string,string?>? raceSkeletons;long raceSkeletonsRevision=-1;
    string RaceSkeleton(GameRecord race,bool female)
    {
        if(raceSkeletons==null||raceSkeletonsRevision!=records.Revision){raceSkeletons=new(StringComparer.OrdinalIgnoreCase);raceSkeletonsRevision=records.Revision;}
        string key=race.Key+(female?"|f":"|m");
        if(!raceSkeletons.TryGetValue(key,out var nif))raceSkeletons[key]=nif=Fo4Character.SkeletonNif(race,female) is {} declared?Assets.Normalize(declared):null;
        return nif??HumanSkeletonNif;
    }
    static bool SamePath(string? a,string? b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    // Picks the body a clip plays on. The rig index gives the skeleton the clip was made for; a clip under a
    // _1stPerson folder switches the build to the first person arms; and the race changes to one whose skeleton is
    // the clip's (PowerArmorRace for power armor clips, DeathclawRace for a deathclaw clip), going back to the last
    // human race for human clips. When no loaded race uses the rig, its skeleton NIF is drawn alone. A skeleton the
    // user chose by hand is left alone. Returns a line for the status bar and Diagnostics when something changed.
    string? ApplyClipRig(ClipEntry entry,AnimationClip decoded)
    {
        actorSkeleton=null;bareSkeleton=null;clipRig=null;
        if(customSkeleton!=null)return null;
        Fo4SkeletonChoice choice;
        try{choice=RigIndex().Resolve(Fo4Anim.GamePath(entry.Path),decoded);}catch(Exception ex){return "The skeleton for this clip could not be worked out: "+ex.Message;}
        clipRig=choice;
        string nif=Assets.Normalize(choice.Nif);
        bool firstPerson=entry.FirstPerson||nif.Contains(@"\_1stperson\",StringComparison.OrdinalIgnoreCase)||nif.Contains(@"\1stperson\",StringComparison.OrdinalIgnoreCase);
        string third=nif.Replace(@"\_1stperson\",@"\",StringComparison.OrdinalIgnoreCase).Replace(@"\1stperson\",@"\",StringComparison.OrdinalIgnoreCase);
        var notes=new List<string>();
        bool was=selecting;selecting=true;
        try{
            if((bodyView.SelectedIndex==1)!=firstPerson){bodyView.SelectedIndex=firstPerson?1:0;notes.Add(firstPerson?"First person arms: the clip is a first-person one.":"Third person body: the clip is a third-person one.");}
            bool female=sex.SelectedIndex==1;
            bool Fits(GameRecord race)=>SamePath(RaceSkeleton(race,female),third);
            var current=races.SelectedItem as GameRecord;bool human=SamePath(third,HumanSkeletonNif);
            if(current!=null&&Fits(current)){if(human)characterRace=current;}
            else{
                if(current!=null&&SamePath(RaceSkeleton(current,female),HumanSkeletonNif))characterRace=current;
                string file=Path.GetFileNameWithoutExtension(entry.Path),folder=Fo4Character.ActorFolder(third);string actor=Path.GetFileName(folder.TrimEnd('\\'));
                var candidates=races.Items.Cast<GameRecord>().Where(Fits)
                    .OrderByDescending(r=>r.EditorId.Equals(actor+"Race",StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(r=>file.Contains(r.EditorId.Replace("Race",""),StringComparison.OrdinalIgnoreCase))
                    .ThenBy(r=>r.EditorId.Length).ToList();
                var pick=human&&characterRace!=null&&Fits(characterRace)?characterRace:candidates.FirstOrDefault(r=>human&&r.EditorId=="HumanRace")??candidates.FirstOrDefault();
                if(pick!=null){races.SelectedItem=pick;notes.Add($"Race switched to {pick.EditorId}: the clip plays on {third}.");}
                else if(assets.Exists(nif)){bareSkeleton=nif;notes.Add($"No loaded race uses {third}, so the clip plays on that skeleton with the bones drawn and no body.");}
                else notes.Add($"The clip's skeleton {nif} is not in the loaded files; it plays on the {current?.EditorId??"default"} skeleton and its tracks may drive the wrong bones.");
            }
        }finally{selecting=was;}
        return notes.Count==0?null:string.Join(" ",notes);
    }
    // Rebuilds the scene from the controls: the actor (race, sex, view, worn armor, weapon parts), then extra meshes
    // and effects, then the clip. Called after any change to those.
    void RebuildScene()
    {
        if(selecting)return;bool playing=clock.Playing;clock.Pause();
        var watch=Stopwatch.StartNew();
        var race=races.SelectedItem as GameRecord;bool female=sex.SelectedIndex==1,firstPerson=bodyView.SelectedIndex==1;
        scene.Clip=null;scene.FirstPerson=firstPerson;scene.Fo4SkinTone=skinTone??DefaultSkinTone;
        var notes=new List<string>();Fo4ActorReport? report=null;
        try{
            string? skeleton=customSkeleton??actorSkeleton;
            if(race==null||bareSkeleton!=null){
                // Bones only: no race to build, or the clip's rig has no race in the loaded plugins.
                scene.Clear();scene.ForgetFo4Actor();actorBuilt=false;actorFresh=false;
                if(bareSkeleton!=null)scene.LoadSkeleton(bareSkeleton,Path.ChangeExtension(bareSkeleton,"hkx"));
                AddExtras();scene.Commit();
            }else{
                bool same=actorBuilt&&builtRace==race.Key&&builtFemale==female&&builtHead==headParts.Checked&&SamePath(builtSkeleton,skeleton);
                bool resetCamera=!same||builtFirstPerson!=firstPerson;
                // Setting the weapon rebuilds an actor that is already loaded, with the race and sex of its last build.
                // That is the build wanted here when nothing else about the actor changed. A build for another view
                // assembles the weapon again with that view's model files.
                if(actorFresh&&same&&skeleton==null&&!resetCamera)report=scene.Fo4Actor;
                report??=scene.BuildFo4Actor(race,female,headParts.Checked,resetCamera,skeleton);actorFresh=false;
                actorBuilt=true;builtRace=race.Key;builtFemale=female;builtFirstPerson=firstPerson;builtHead=headParts.Checked;builtSkeleton=skeleton;
                if(AddExtras())scene.Commit(false);
                notes.AddRange(report.Notes);notes.AddRange(report.MissingModels.Select(m=>"Missing model: "+m));
            }
        }catch(Exception ex){notes.Add("Scene build failed: "+ex.Message);File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"previewer.log"),DateTime.Now+" "+ex+"\n");}
        scene.ShowSkeleton=showSkeleton.Checked||bareSkeleton!=null;
        foreach(string note in notes.Distinct())if(!scene.Diagnostics.Contains(note))scene.Diagnostics.Add(note);
        if(weaponBuild!=null&&weaponRecord!=null)foreach(var issue in weaponBuild.Issues)scene.Diagnostics.Add($"Weapon {weaponRecord.EditorId}, {issue.Severity.ToLowerInvariant()}: {issue.Class}: {issue.Detail}");
        RefreshEffectSequences();
        if(clip!=null){
            // The clip binds against the rig it was made for when that differs from the skeleton file beside the NIF.
            if(clipRig is {Found:true} rig&&customSkeleton==null&&!SamePath(scene.SkeletonHkx,rig.Hkx)&&assets.Exists(rig.Hkx)&&clip.Segments==null){scene.Diagnostics.Add($"Clip bound against {rig.Hkx} ({rig.Kind}); the loaded skeleton's own file is {scene.SkeletonHkx}.");scene.SkeletonHkx=rig.Hkx;}
            scene.BindClip(clip);
            OarBindLayers();
            if(scene.Fo4PoseCounts() is {} pose&&pose.Tracks>0&&pose.Applied==0)scene.Diagnostics.Add($"None of the clip's {pose.Tracks} tracks drives a bone of this skeleton, so the pose does not change.");
        }
        UpdateSoundWarnings();if(bonesWindow!=null)FillBoneList();RefreshWorn();
        scene.SetTime(clock.Time);scene.FrameAfterRebuild();UpdateFirstPersonCamera();UpdateWeaponInfo();UpdateDiagnostics();
        Timings["lastRebuildMs"]=watch.Elapsed.TotalMilliseconds;
        if(playing)clock.Play();if(!busy&&!selecting)SaveSession();
    }
    // Meshes added by hand, resolved effect cues and saved effect overlays. True when anything was added.
    bool AddExtras()
    {
        if(customModels.Count+cues.Count+effectOverlays.Count==0)return false;
        foreach(var m in customModels)scene.AddModel(m);scene.AddEffects(cues);
        foreach(var path in effectOverlays)scene.AddModel(path,false,new EffectCue(0,path,1,0,Math.Max(10,clip?.Duration??0),1,System.Numerics.Vector3.Zero,"Saved effect overlay",WorldSpace:true));
        return true;
    }
    void ClearPlayedEffects(){referenceActions.Clear();cues=effects.Build(clip??new AnimationClip(),false);RebuildScene();}
    // Loads a clip, puts it on the body it was made for and plays it.
    async Task SelectClip(ClipEntry entry,bool resetSpeed=true)
    {
        soundPlayer.StopAll();lastSoundAbsolute=double.NaN;
        busy=true;clock.Pause();status.Text="Decoding "+entry.Name;
        var watch=Stopwatch.StartNew();
        try {var decoded=await Task.Run(()=>AnimationClip.Load(assets.Read(entry.Path)));selected=entry;
            clip=decoded;clock.Duration=Math.Max(.001,decoded.Duration);clock.Seek(0);if(resetSpeed)speed.Value=1;
            // Frame stepping follows the clip's own sample rate (30 for most clips, up to 240 in some mods).
            double rate=decoded.Fps;if(rate>=1){selecting=true;try{fps.Value=(decimal)Math.Clamp(Math.Round(rate),1,240);}finally{selecting=false;}clock.SourceFps=(double)fps.Value;}
            string? pairNote=await PairUp(entry,decoded);
            string? rigNote=ApplyClipRig(entry,decoded);
            // The camera option follows the clip's view when the preference asks for it.
            bool firstPerson=bodyView.SelectedIndex==1;
            if(firstPerson&&!fpCamera.Checked&&autoFpCamera.Checked){selecting=true;try{fpCamera.Checked=true;}finally{selecting=false;}fpCameraAuto=true;}
            else if(!firstPerson&&fpCamera.Checked&&fpCameraAuto){selecting=true;try{fpCamera.Checked=false;}finally{selecting=false;}fpCameraAuto=false;}
            referenceActions.Clear();cues=effects.Build(decoded,false);RebuildScene();clipTitle.Text=entry.Name;RefreshQueue();
            if(rigNote!=null){scene.Diagnostics.Add(rigNote);UpdateDiagnostics();}
            additiveNote.Visible=decoded.Additive;additiveNote.Text=decoded.Additive?$"Additive clip (blend hint {decoded.BlendHint}): shown alone, not layered over a base pose":"";
            string overridden=ClipOverrides.Describe(entry,Overriders(entry));tree.Invalidate();
            var pose=scene.Fo4PoseCounts();
            detail.Text=$"{entry.Framework} / {entry.Mod} / {entry.Group}\n{entry.Actor} · {entry.Perspective} · {entry.Category}\n\n{entry.Path}\nSource: {assets.SourceLabel(entry.Path)}\n\n"
                +$"Skeleton: {(clipRig==null?scene.SkeletonHkx:clipRig.Hkx+" ("+clipRig.Kind+(clipRig.Found?")":", not found in the loaded files)"))}\n"
                +$"Body: {(bareSkeleton!=null?"bones only":(races.SelectedItem as GameRecord)?.EditorId+", "+(sex.SelectedIndex==1?"female":"male")+", "+(firstPerson?"first person arms":"third person body"))}\n"
                +(pose is {} p?$"Tracks: {p.Tracks}, {p.Applied} drive a bone of this skeleton, {p.Unmatched} have none ({p.Mapping})\n":"")
                +$"Clip: {decoded.AnimationClass}, {decoded.Frames} frames at {decoded.Fps:0.##} FPS, rig name \"{decoded.SkeletonName}\", root motion from {decoded.MotionSource}\n"
                +(decoded.Additive?$"\nADDITIVE CLIP (blend hint {decoded.BlendHint}). The game adds this clip's pose to a base clip (an aim or idle pose). Alone it shows only its offsets against the bind pose. Pick a base clip in the list beside the clip name to lay it over one.\n":"")
                +(pairNote!=null?"\n"+pairNote+"\n":"")
                +(overridden.Length>0?"\n"+overridden+"\n":"")+(entry.ConfigPath.Length>0?$"\n{entry.ConfigPath}\n{entry.Config}":"");
            // A reload clip is in the reload state from its first frame; the row added here gives that state a line to light.
            bool reloadRow=decoded.ReloadCompletes.Count>0&&!decoded.Events.Any(e=>e.Text.Trim().ToLowerInvariant() is "reloadstart" or "reloadstartempty");
            string Line(double time,string text)=>$"{time,8:F4} {text}";
            var rows=new List<AnnotationRow>();
            if(reloadRow)rows.Add(new(0,AnnotationActivity.ReloadRow,true,Line(0,AnnotationActivity.ReloadRow)));
            rows.AddRange(decoded.Events.Select(e=>new AnnotationRow(e.Time,e.Text,true,Line(e.Time,e.Text))));
            events.Text=$"{decoded.Duration:F4} seconds · {decoded.Frames} frames at {decoded.Fps:0.##} FPS · {decoded.Tracks} tracks · {decoded.Events.Count} annotations\n\n"+string.Join("\n",rows.Select(r=>r.Line))
                +ClipEventSummary(decoded)+SoundText()+(cues.Count==0?"":"\n\nRESOLVED VISUAL EFFECTS\n"+string.Join("\n",cues.Select(c=>$"{c.Time:F4} {c.Model}\n  {c.Origin}")));
            Highlight.Index(rows);
            status.Text=$"{entry.Name} · {decoded.Duration:F3} s · {decoded.Fps:0.##} FPS"+(decoded.Additive?" · additive":"")+(rigNote==null?"":" · "+rigNote);clock.Play();
            Timings["lastClipSelectMs"]=watch.Elapsed.TotalMilliseconds;
            SuggestWeapons(entry);
            await OarAfterSelect(entry,decoded);
        }catch(Exception ex){ShowError(ex);}finally{busy=false;}
    }
    // Paired animations: with Partner ticked, a clip named as one half of a pair (<pair>_attackerlead, _lead or
    // _victim) brings the other half along, played by a second actor. Returns the lines for the Clip & source tab,
    // or null for a clip that is not half of a pair.
    readonly CheckBox pairedPartner=new(){Text="Partner",Checked=true,AutoSize=true};
    ClipEntry? pairedWith;
    async Task<string?> PairUp(ClipEntry entry,AnimationClip decoded)
    {
        scene.SetPartner(null,default,default);pairedWith=null;
        var candidates=Fo4Paired.PartnerPaths(Fo4Anim.GamePath(entry.Path));
        if(candidates.Count==0)return null;
        if(!pairedPartner.Checked)return "PAIRED ANIMATION. Tick Partner under the timeline to show the other actor.";
        var byPath=new Dictionary<string,ClipEntry>(StringComparer.OrdinalIgnoreCase);
        foreach(var c in assets.Clips)if(c.Path.Contains("paired",StringComparison.OrdinalIgnoreCase))byPath.TryAdd(Fo4Anim.GamePath(c.Path),c);
        var other=candidates.Select(p=>byPath.GetValueOrDefault(p)).FirstOrDefault(c=>c!=null);
        if(other==null)return "PAIRED ANIMATION. No partner clip found; looked for "+string.Join(", ",candidates.Select(Path.GetFileName).Distinct())+". A pair with a creature has its other half under that creature's folder and is not paired up here.";
        try{
            var partner=await Task.Run(()=>AnimationClip.Load(assets.Read(other.Path)));
            var own=Fo4Paired.SyncOffset(decoded.Bytes);var theirs=Fo4Paired.SyncOffset(partner.Bytes);string ownFrom="this clip";
            // The first-person arms clips carry no offset of their own in some pairs; the third-person clip of the same name does.
            if(own==null&&entry.FirstPerson){
                string third=Fo4Anim.GamePath(entry.Path).Replace(@"\_1stperson\",@"\",StringComparison.OrdinalIgnoreCase);
                if(byPath.GetValueOrDefault(third) is {} thirdEntry){own=await Task.Run(()=>Fo4Paired.SyncOffset(AnimationClip.Load(assets.Read(thirdEntry.Path)).Bytes));ownFrom="the third-person clip "+thirdEntry.Path;}
            }
            scene.SetPartner(partner,own??System.Numerics.Matrix4x4.Identity,theirs??System.Numerics.Matrix4x4.Identity);pairedWith=other;
            string Describe(System.Numerics.Matrix4x4? m)=>m is {} v?FormattableString.Invariant($"({v.Translation.X:0.###}, {v.Translation.Y:0.###}, {v.Translation.Z:0.###}), turned {Math.Atan2(v.M12,v.M11)*180/Math.PI:0.#} degrees"):"none in the clip, taken as zero";
            return $"PAIRED ANIMATION. Partner: {other.Path}\n  {partner.Duration:0.###} s, {partner.Frames} frames; a generic actor of the chosen race and sex plays it.\n"
                +$"  SyncAnimOffset of this clip (from {ownFrom}): {Describe(own)}\n  SyncAnimOffset of the partner: {Describe(theirs)}\n"
                +"  Placement is the game's: partner = inverse(own offset x own root motion) x (partner offset x partner root motion).";
        }catch(Exception ex){scene.SetPartner(null,default,default);return $"PAIRED ANIMATION. The partner clip {other.Path} could not be read: {ex.Message}";}
    }
    // What the clip's annotations do to the weapon and to objects in the hands, read by the animation lane.
    static string ClipEventSummary(AnimationClip decoded)
    {
        var lines=new List<string>();
        if(decoded.BoneCulls.Count>0){lines.Add("");lines.Add("WEAPON BONES HIDDEN AND SHOWN (applied to the mounted weapon)");lines.AddRange(decoded.BoneCulls.Select(c=>$"{c.Time,8:F4} {(c.Culled?"hides":"shows")} {c.Bone}"));}
        if(decoded.AnimObjects.Count>0){lines.Add("");lines.Add("ANIMATION OBJECTS (listed only, the objects are not drawn)");lines.AddRange(decoded.AnimObjects.Select(c=>$"{c.Time,8:F4} {c.Kind} {c.Argument}".TrimEnd()));}
        if(decoded.WeaponFires.Count+decoded.ReloadCompletes.Count+decoded.ShellEjects.Count>0){
            lines.Add("");lines.Add("WEAPON EVENTS");
            lines.AddRange(decoded.WeaponFires.Select(f=>(f.Time,Text:"fires"+(f.Slot!=0?" (slot "+f.Slot+")":""))).Concat(decoded.ReloadCompletes.Select(t=>(Time:t,Text:"reload complete: the magazine counts as full from here"))).Concat(decoded.ShellEjects.Select(t=>(Time:t,Text:"ejects a shell casing"))).OrderBy(e=>e.Time).Select(e=>$"{e.Time,8:F4} {e.Text}"));
        }
        if(decoded.CameraEvents.Count>0){lines.Add("");lines.Add("CAMERA EVENTS (listed only)");lines.AddRange(decoded.CameraEvents.Select(c=>$"{c.Time,8:F4} {c.Kind} {c.Argument}".TrimEnd()));}
        return lines.Count==0?"":"\n"+string.Join("\n",lines);
    }
    // Decodes every queued clip and plays them as one timeline, each blending into the next over the blend time. Root
    // motion carries from clip to clip and annotations keep their place in their clip.
    async Task PlayQueue()
    {
        if(busy||queue.Count==0)return;
        soundPlayer.StopAll();lastSoundAbsolute=double.NaN;
        scene.SetPartner(null,default,default);pairedWith=null;
        busy=true;clock.Pause();status.Text=$"Decoding {queue.Count} queued clip(s)";
        try{
            var entries=queue.ToArray();
            var decoded=await Task.Run(()=>entries.Select(e=>(e.Name,Clip:AnimationClip.Load(assets.Read(e.Path)))).ToList());
            var combined=AnimationClip.Queue(decoded,(double)queueBlend.Value);
            selected=null;clip=combined;clock.Duration=Math.Max(.001,combined.Duration);clock.Seek(0);speed.Value=1;additiveNote.Visible=false;
            // The queue plays on the body of its first clip.
            string? rigNote=ApplyClipRig(entries[0],decoded[0].Clip);
            referenceActions.Clear();cues=effects.Build(combined,false);RebuildScene();
            if(rigNote!=null){scene.Diagnostics.Add(rigNote);UpdateDiagnostics();}
            clipTitle.Text=$"Queue · {entries.Length} clips";
            var end=combined.Motion(combined.Duration);
            detail.Text=$"Animation queue · {entries.Length} clips · {combined.Duration:F3} s · blend {combined.BlendTime:0.00} s\n\n"+string.Join("\n\n",combined.Segments!.Select((s,i)=>{
                var travel=s.Clip.Motion(s.HandOver);
                return $"{i+1}. {s.Name}\n   {entries[i].Path}\n   starts {s.Start:F4} s · plays {s.Length:F4} s\n   root motion in this clip: {travel.Position.Length():F1} units, {travel.Yaw*180/Math.PI:F1}° turn · starts at ({s.BasePosition.X:F1}, {s.BasePosition.Y:F1}, {s.BasePosition.Z:F1}) facing {s.BaseYaw*180/Math.PI:F1}°";}))
                +$"\n\nEnd of queue: ({end.Position.X:F1}, {end.Position.Y:F1}, {end.Position.Z:F1}) facing {end.Yaw*180/Math.PI:F1}°";
            events.Text=$"{combined.Duration:F4} seconds · {entries.Length} queued clips · times are queue times\n\n"+string.Join("\n",combined.Segments!.Select((s,i)=>$"{s.Start,8:F4} clip {i+1}: {s.Name}\n"+string.Join("\n",s.Clip.Events.Select(e=>$"{s.Global(e.Time),8:F4} {e.Text}"))))+SoundText();
            Highlight.Index(combined.Segments!.SelectMany((s,k)=>s.Clip.Events.Select(e=>new AnnotationRow(s.Global(e.Time),e.Text,true,$"{s.Global(e.Time),8:F4} {e.Text}",k==combined.Segments!.Count-1?double.PositiveInfinity:s.Start+s.Length))));
            status.Text=$"Queue · {entries.Length} clips · {combined.Duration:F3} s";
            RefreshQueue();clock.Play();
        }catch(Exception ex){ShowError(ex);}
        finally{busy=false;if(queuePending){queuePending=false;BeginInvoke(QueueChanged);}}
    }
}
