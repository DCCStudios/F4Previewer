using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FO4_Base_Library;

namespace FO4Preview;

// Open Animation Replacer in the window: the "Play what OAR would play" switch, the actor state editor, the list of
// submods that can replace the selected clip with each condition's result, the variant stepper, and --oar-ui-smoke.
//
// The clip picked in the library is the base clip. With the switch on, the scene plays what the plugin would install
// for it under the current state: the winning submod's file (full body), or the base clip with the winner's track
// filter laid over it (partial body). The rules and their source lines are in OarResolver.cs and OarScenePose.cs.
public sealed partial class MainWindow
{
    public static readonly Color OarWinnerRow=Color.FromArgb(36,104,160);
    static readonly Color OarPass=Color.FromArgb(120,214,140),OarFail=Color.FromArgb(240,128,128),OarUnknownColor=Color.FromArgb(245,196,96),OarSkipped=Color.FromArgb(150,156,168);
    OarLibrary? oarLibrary;long oarLibraryRevision=-1;
    HashSet<string>? oarPlugins;long oarPluginsRevision=-1;
    // oarState is what the editor shows. oarAppliedState is the state the playing decision was made under, which lags
    // behind while a submod that is not interruptible holds the clip.
    OarActorState oarState=new(),oarAppliedState=new();
    readonly CheckBox oarPlay=new(){Text="Play what OAR would play",AutoSize=true};
    readonly Label oarHeadline=new(){AutoSize=true,MaximumSize=new Size(310,58),Margin=new Padding(3,2,3,6),Text="Pick a clip in the library to see which submods can replace it."};
    readonly Label oarVariantLabel=new(){AutoSize=true,MaximumSize=new Size(310,20),Text="No variants."};
    readonly ToolTip oarTip=new(){AutoPopDelay=30000};
    readonly PropertyGrid oarGrid=new(){ToolbarVisible=false,PropertySort=PropertySort.Categorized,HelpVisible=true};
    readonly TreeView oarTree=new(){Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,HideSelection=false,ShowNodeToolTips=true,ItemHeight=22};
    readonly RichTextBox oarDetail=TextPanel();
    readonly ComboBox oarBasePicker=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=230,Visible=false,Margin=new Padding(3,6,3,3)};
    Button? oarPrevious,oarNext,oarRoll,oarAuto,oarRestart,oarReset,oarFindings;
    TabPage? oarSideTab,oarTab;
    SplitContainer? oarSplit;
    // The clip the user picked and its decoded form; the clip made for the scene from the resolution; the replacement clip.
    ClipEntry? oarBase;AnimationClip? oarBaseClip,oarAppliedClip,oarDonor,oarAdditiveBase;
    OarResolution? oarResolution,oarApplied;string oarAppliedKey="";
    int? oarVariantStep;int oarLoop;long oarLoopSeen;bool oarPending,oarApplying,oarFilling;string oarPendingWhy="";
    System.Windows.Forms.Timer? oarTimer;
    string OarStatePath=>Path.Combine(Path.GetDirectoryName(settingsPath)??AppContext.BaseDirectory,settingsPath.EndsWith("verification-session.json",StringComparison.Ordinal)?"verification-oar-state.json":"oar-state.json");
    sealed record OarSaved(bool Play,OarActorState State);
    static readonly JsonSerializerOptions OarJsonOptions=new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};

    // THE ONE PLACE the actor's NPC record comes from: the NPC picked on the Character tab, or null for the generic
    // actor. IsActorBase, IsUnique, IsGhost, HasKeyword, IsInFaction and HasPerk read it.
    GameRecord? OarNpcRecord()=>scene.Fo4Npc;

    OarLibrary OarLib()
    {
        if(oarLibrary==null||oarLibraryRevision!=assets.Revision){
            var watch=Stopwatch.StartNew();
            oarLibrary=OarLibrary.Load(assets);oarLibraryRevision=assets.Revision;
            Timings["oarLibraryMs"]=watch.Elapsed.TotalMilliseconds;
        }
        return oarLibrary;
    }
    // What the scene answers by itself. clipPath is the base clip, whose path also says first or third person.
    OarSceneFacts OarFacts(string clipPath,double duration)
    {
        var race=races.SelectedItem as GameRecord;
        var facts=new OarSceneFacts{IsPlayer=weaponActor.SelectedIndex==0,Race=race,Female=sex.SelectedIndex==1,Npc=OarNpcRecord(),FirstPerson=OarPaths.FirstPerson(clipPath),
            PowerArmor=race?.EditorId.Contains("PowerArmor",StringComparison.OrdinalIgnoreCase)==true||clipRig?.Kind.Contains("power armor",StringComparison.OrdinalIgnoreCase)==true,
            Weapon=scene.WeaponRecord,ClipPath=clipPath,ClipTime=clock.Time,ClipDuration=duration};
        facts.Worn.AddRange(scene.Fo4Worn);
        if(scene.WeaponRecord!=null)facts.WeaponKeywords=new(scene.WeaponBuild?.Keywords??(IEnumerable<string>)Fo4Subgraphs.Keywords(scene.WeaponRecord),StringComparer.OrdinalIgnoreCase);
        return facts;
    }
    OarContext OarContextFor(OarActorState state,string clipPath,double duration)
    {
        if(oarPluginsRevision!=records.Revision){oarPlugins=OarCli.Plugins(assets,records);oarPluginsRevision=records.Revision;}
        return new OarContext(state,OarFacts(clipPath,duration),records.All.Count>0?records:null,OarLib()){Plugins=oarPlugins};
    }
    // The animation a library entry stands for: its own path, or for a replacer file the clip it replaces.
    static string OarClipPath(ClipEntry entry)=>entry.Framework=="OAR"&&entry.ReplacementKey.Length>0?entry.ReplacementKey:entry.Path;
    OarResolution? OarResolveWith(OarActorState state)
    {
        if(oarBase==null||oarBaseClip==null)return null;
        string path=OarClipPath(oarBase);
        return OarResolver.Resolve(OarLib(),path,OarContextFor(state,path,oarBaseClip.Duration),oarVariantStep,oarLoop);
    }
    /// <summary>The file the library marks: what would play for the selected clip under the current state.</summary>
    string? OarWinnerFile=>oarResolution?.Winner!=null&&oarBase!=null&&ReferenceEquals(selected,oarBase)?oarResolution.PlayFile:null;
    bool OarReplaced(ClipEntry entry)=>oarBase!=null&&ReferenceEquals(entry,oarBase)&&oarBase.Framework!="OAR"&&oarResolution?.Winner!=null;

    // ---- Controls ----
    void BuildOarUi(TabControl sideTabsControl)
    {
        // The side tab: the switch, the result in one line, the variant stepper, and the state editor filling the rest.
        var page=new TabPage("OAR"){Tag=Color.FromArgb(235,140,90),Padding=new Padding(0)};var body=new Panel{Dock=DockStyle.Fill,Padding=new Padding(12,6,12,10)};page.Controls.Add(body);
        var top=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        FlowLayoutPanel Row(params Control[] controls){var row=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new Padding(0)};row.Controls.AddRange(controls);return row;}
        top.Controls.Add(oarPlay);top.Controls.Add(oarHeadline);
        top.Controls.Add(Row(oarPrevious=Button("<",()=>OarStepVariant(-1)),oarNext=Button(">",()=>OarStepVariant(1)),oarRoll=Button("Roll again",OarRollAgain),oarAuto=Button("Auto",()=>{oarVariantStep=null;OarStateChanged(false,restart:true);})));
        top.Controls.Add(oarVariantLabel);
        top.Controls.Add(new Label{Text="ACTOR STATE · what the scene cannot tell",AutoSize=true,Margin=new Padding(0,10,0,4)});
        top.Controls.Add(Row(oarRestart=Button("Restart clip",OarRestartClip),oarReset=Button("Reset state",OarResetState),oarFindings=Button("Config findings",OarShowFindings)));
        oarGrid.Dock=DockStyle.Fill;body.Controls.Add(oarGrid);body.Controls.Add(top);
        void FitLabels(){int width=Math.Max(120,body.ClientSize.Width-body.Padding.Horizontal-6);oarHeadline.MaximumSize=new Size(width,80);oarVariantLabel.MaximumSize=new Size(width,26);}
        body.Resize+=(_,_)=>FitLabels();Shown+=(_,_)=>FitLabels();
        sideTabsControl.TabPages.Add(page);oarSideTab=page;
        oarGrid.SelectedObject=oarState;
        oarGrid.PropertyValueChanged+=(_,_)=>OarStateChanged();
        // PropertyGrid splits its two columns in half and has no public way to move the split. The names here are longer than the values.
        void FitGrid(){try{var view=oarGrid.Controls.Cast<Control>().FirstOrDefault(c=>c.GetType().Name=="PropertyGridView");view?.GetType().GetMethod("MoveSplitterTo",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic)?.Invoke(view,[oarGrid.Width*62/100]);}catch{}}
        oarGrid.Resize+=(_,_)=>FitGrid();oarGrid.VisibleChanged+=(_,_)=>FitGrid();Shown+=(_,_)=>FitGrid();
        oarPlay.CheckedChanged+=(_,_)=>{if(oarFilling)return;OarStateChanged(restart:true);};
        // The inspector tab: the submods with a result per condition on the left, the explanation on the right.
        if(inspectorTabs!=null){
            oarTab=new TabPage("OAR"){Padding=new Padding(8),Tag=Color.FromArgb(235,140,90)};
            var split=oarSplit=new SplitContainer{Dock=DockStyle.Fill,SplitterWidth=6};
            split.Panel1.Controls.Add(oarTree);split.Panel2.Controls.Add(oarDetail);
            oarTab.Controls.Add(split);inspectorTabs.TabPages.Add(oarTab);
            Shown+=(_,_)=>{try{split.SplitterDistance=Math.Max(200,split.Width*48/100);}catch(Exception ex) when(ex is InvalidOperationException or ArgumentException){}};
            oarTree.AfterSelect+=(_,e)=>OarShowDetail(e.Node);
        }
        oarBasePicker.SelectedIndexChanged+=async(_,_)=>{if(!oarFilling)await OarChooseAdditiveBase();};
        // Who the actor is comes from the Weapon tab and the Character tab; a change there resolves again.
        void SceneChanged(object? sender,EventArgs e){if(!selecting&&!busy&&IsHandleCreated)BeginInvoke(()=>OarStateChanged(false));}
        weaponActor.SelectedIndexChanged+=SceneChanged;sex.SelectedIndexChanged+=SceneChanged;races.SelectedIndexChanged+=SceneChanged;
        Shown+=(_,_)=>{
            // The base clip picker for an additive clip sits beside the note that marks one.
            if(additiveNote.Parent is {} transportRow){transportRow.Controls.Add(oarBasePicker);Theme(oarBasePicker);}
            // PropertyGrid paints itself; give it the window's colours.
            Color back=Color.FromArgb(20,24,31),fore=Color.FromArgb(218,224,235),line=Color.FromArgb(48,59,73);
            oarGrid.ViewBackColor=back;oarGrid.ViewForeColor=fore;oarGrid.LineColor=line;oarGrid.CategoryForeColor=fore;oarGrid.CategorySplitterColor=line;oarGrid.HelpBackColor=Color.FromArgb(28,32,40);oarGrid.HelpForeColor=fore;oarGrid.HelpBorderColor=line;
            oarGrid.ViewBorderColor=line;oarGrid.SelectedItemWithFocusBackColor=Color.FromArgb(48,59,73);oarGrid.SelectedItemWithFocusForeColor=fore;oarGrid.DisabledItemForeColor=Color.Silver;
        };
        OarLoadState();
        oarTimer=new System.Windows.Forms.Timer{Interval=33};oarTimer.Tick+=(_,_)=>OarTick();oarTimer.Start();
        FormClosed+=(_,_)=>{oarTimer?.Stop();oarTimer?.Dispose();};
        OarShow();
    }
    void OarLoadState()
    {
        try{
            if(!verificationMode&&File.Exists(OarStatePath)&&JsonSerializer.Deserialize<OarSaved>(File.ReadAllText(OarStatePath),OarJsonOptions) is {State:not null} saved){
                oarState=saved.State;oarFilling=true;try{oarPlay.Checked=saved.Play;}finally{oarFilling=false;}
            }
        }catch(Exception ex) when(ex is JsonException or IOException or UnauthorizedAccessException){status.Text="Could not read "+OarStatePath+": "+ex.Message;}
        oarGrid.SelectedObject=oarState;
    }
    void OarSaveState()
    {
        try{File.WriteAllText(OarStatePath,JsonSerializer.Serialize(new OarSaved(oarPlay.Checked,oarState),OarJsonOptions));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){status.Text="Could not save "+OarStatePath+": "+ex.Message;}
    }
    /// <summary>The whole Open Animation Replacer state as one string, for a saved scene.</summary>
    string OarSceneJson()=>JsonSerializer.Serialize(new OarSaved(oarPlay.Checked,oarState),OarJsonOptions);
    void OarApplyScene(string? json)
    {
        if(string.IsNullOrWhiteSpace(json))return;
        try{
            if(JsonSerializer.Deserialize<OarSaved>(json,OarJsonOptions) is not {State:not null} saved)return;
            oarState=saved.State;oarFilling=true;try{oarPlay.Checked=saved.Play;oarGrid.SelectedObject=oarState;}finally{oarFilling=false;}
        }catch(JsonException ex){assets.Diagnostics.Add("Scene Open Animation Replacer state could not be read: "+ex.Message);}
    }

    // ---- Selection and playback ----
    // Called at the end of SelectClip: the picked clip becomes the base clip, and with the switch on the scene is
    // changed to what the plugin would play for it.
    async Task OarAfterSelect(ClipEntry entry,AnimationClip decoded)
    {
        oarBase=entry;oarBaseClip=decoded;oarVariantStep=null;oarLoop=0;oarPending=false;oarApplied=null;oarAppliedKey="";oarAppliedClip=null;oarDonor=null;oarAdditiveBase=null;
        OarFillAdditivePicker(entry,decoded);
        oarResolution=OarResolveWith(oarState);
        if(oarPlay.Checked&&entry.Framework!="OAR")await OarApply(oarResolution,restart:true);
        OarShow();
    }
    static void OarSetEvents(AnimationClip target,IEnumerable<Annotation> events)
    {
        target.Events=events.OrderBy(e=>e.Time).ToList();
        target.BoneCulls=[];target.AnimObjects=[];target.Sounds=[];target.WeaponCulls=[];target.WeaponFires=[];target.WeaponAttaches=[];target.ReloadCompletes=[];target.ShellEjects=[];target.CameraEvents=[];
        Fo4Anim.ReadEvents(target);
    }
    // Full body: the replacement plays for its own length. Its root motion is dropped unless preserveExtractedMotion
    // is set (AnimationCache.cpp:808-822). With replaceAnnotations its own annotations fire, minus the suppressed ones;
    // without, the original's do (README, duration and annotations).
    static AnimationClip OarFullBodyClip(AnimationClip donor,AnimationClip original,OarSubMod sub)
    {
        if(!sub.PreserveExtractedMotion){donor.Translation=[];donor.Rotation=[];donor.MotionSource="none: the replacer drops it (preserveExtractedMotion is off)";}
        OarSetEvents(donor,sub.ReplaceAnnotations?donor.Events.Where(e=>!sub.IsAnnotationSuppressed(e.Text.Trim())):original.Events.Where(e=>e.Time<=donor.Duration+1e-6));
        return donor;
    }
    // Partial body: the original stays in the slot, so pose, length and root motion are its own. With replaceAnnotations
    // the replacement's annotations fire in place of the original's (Hooks.cpp:10192-10205); endClipIfShorter ends the
    // clip at a shorter replacement's length.
    static AnimationClip OarHostClip(AnimationClip original,AnimationClip donor,OarSubMod sub)
    {
        var host=AnimationClip.Load(original.Bytes);
        if(sub.EndClipIfShorter&&donor.Duration>0&&donor.Duration<host.Duration)host.Duration=donor.Duration;
        if(sub.ReplaceAnnotations)OarSetEvents(host,donor.Events.Where(e=>!sub.IsAnnotationSuppressed(e.Text.Trim())&&e.Time<=host.Duration+1e-6));
        return host;
    }
    // The previewer does not read the behavior graph, so whether the host clip loops is a setting. Auto treats a
    // loopSourcePrefixes match and the usual cyclic clips as loops.
    bool OarHostLoops(OarSubMod sub)
    {
        if(oarState.HostLoop!=OarHostLoop.Auto)return oarState.HostLoop==OarHostLoop.Looping;
        string leaf=OarPaths.Leaf(OarPaths.Suffix(oarBase==null?"":OarClipPath(oarBase)));
        if(sub.TrackFilter.LoopSourcePrefixes.Any(p=>p.Length>0&&leaf.StartsWith(p,StringComparison.OrdinalIgnoreCase)))return true;
        return new[]{"idle","walk","run","sprint","jog","sneak","swim","turn","loop"}.Any(leaf.Contains);
    }
    // Makes the scene play a resolution (null or no winner: the base clip as it is). restart begins the clip again.
    async Task OarApply(OarResolution? resolution,bool restart)
    {
        if(oarApplying||oarBase==null||oarBaseClip==null||!ReferenceEquals(selected,oarBase)||oarBase.Framework=="OAR")return;
        var winner=resolution?.Winner;var kind=resolution?.Kind??OarPlayKind.Original;
        string file=winner==null?oarBase.Path:resolution!.PlayFile;
        string key=$"{kind}|{file}|{winner?.SubMod.Root}";
        if(!restart&&key==oarAppliedKey){oarApplied=resolution;return;}
        // The scene already plays the picked clip as it is: there is nothing to build again.
        if(winner==null&&oarAppliedClip==null&&oarDonor==null&&ReferenceEquals(clip,oarBaseClip)){
            oarApplied=resolution;oarAppliedKey=key;oarAppliedState=oarState.Clone();
            if(restart){clock.Seek(0);oarLoopSeen=0;scene.SetTime(clock.Time);}
            return;
        }
        oarApplying=true;bool wasBusy=busy;busy=true;bool playing=clock.Playing;clock.Pause();
        try{
            AnimationClip next;AnimationClip? donor=null;
            if(winner==null)next=oarBaseClip;
            else{
                var original=oarBaseClip;var sub=winner.SubMod;
                donor=await Task.Run(()=>AnimationClip.Load(assets.Read(file)));
                next=kind==OarPlayKind.FullBody?OarFullBodyClip(donor,original,sub):await Task.Run(()=>OarHostClip(original,donor,sub));
            }
            oarDonor=donor;oarApplied=resolution;oarAppliedKey=key;oarAppliedClip=winner==null?null:next;oarAppliedState=oarState.Clone();
            double at=restart?0:clock.Time;
            clip=next;clock.Duration=Math.Max(.001,next.Duration);clock.Seek(Math.Min(at,clock.Duration));oarLoopSeen=0;
            soundPlayer.StopAll();lastSoundAbsolute=double.NaN;
            referenceActions.Clear();cues=effects.Build(next,false);
            // RebuildScene binds the clip, and OarBindLayers then lays the track filter or the blend over it.
            RebuildScene();
            OarShowAnnotations(next);
            status.Text=winner==null?$"{oarBase.Name} · no replacement under the current state":$"{oarBase.Name} · OAR plays {winner.SubMod.Label} ({(kind==OarPlayKind.TrackFilter?"partial body":"full body")})";
        }catch(Exception ex){ShowError(ex);}
        finally{busy=wasBusy;oarApplying=false;if(playing)clock.Play();}
    }
    // Called from RebuildScene right after the clip is bound.
    void OarBindLayers()
    {
        if(clip==null)return;
        if(ReferenceEquals(clip,oarAppliedClip)&&oarApplied?.Winner is {} winner&&oarBaseClip!=null){
            var sub=winner.SubMod;
            if(oarApplied.Kind==OarPlayKind.TrackFilter&&oarDonor!=null)
                scene.Diagnostics.Add(scene.BindOarOverlay(new Scene.OarOverlay{Donor=oarDonor,Name=sub.Label,Filter=sub.TrackFilter,Curve=sub.BlendCurve,HostLoops=OarHostLoops(sub),HostDuration=oarBaseClip.Duration}));
            else if(oarApplied.Kind==OarPlayKind.FullBody&&sub.CustomBlendTimeOnInterrupt>0)scene.BindOarBlendIn(oarBaseClip,sub.CustomBlendTimeOnInterrupt,sub.BlendCurve);
        }
        if(clip.Additive&&oarAdditiveBase!=null)scene.BindBaseClip(oarAdditiveBase);
        // A rebuild that came from the scene (a weapon, an armor, the race) may change which submod wins.
        if(!oarApplying&&!busy&&!selecting&&oarBase!=null&&IsHandleCreated)BeginInvoke(()=>OarStateChanged(false));
    }
    // The Annotations tab for the clip that plays (the same rows SelectClip writes for a plain clip).
    void OarShowAnnotations(AnimationClip playing)
    {
        bool reloadRow=playing.ReloadCompletes.Count>0&&!playing.Events.Any(e=>e.Text.Trim().ToLowerInvariant() is "reloadstart" or "reloadstartempty");
        string Line(double time,string text)=>$"{time,8:F4} {text}";
        var rows=new List<AnnotationRow>();
        if(reloadRow)rows.Add(new(0,AnnotationActivity.ReloadRow,true,Line(0,AnnotationActivity.ReloadRow)));
        rows.AddRange(playing.Events.Select(e=>new AnnotationRow(e.Time,e.Text,true,Line(e.Time,e.Text))));
        string source=oarApplied?.Winner is {} w?$"Open Animation Replacer plays {w.SubMod.Label}: {(w.SubMod.ReplaceAnnotations?"the replacement's annotations":"the original clip's annotations (replaceAnnotations is off)")}\n":"";
        events.Text=source+$"{playing.Duration:F4} seconds · {playing.Frames} frames at {playing.Fps:0.##} FPS · {playing.Tracks} tracks · {playing.Events.Count} annotations\n\n"+string.Join("\n",rows.Select(r=>r.Line))
            +ClipEventSummary(playing)+SoundText()+(cues.Count==0?"":"\n\nRESOLVED VISUAL EFFECTS\n"+string.Join("\n",cues.Select(c=>$"{c.Time:F4} {c.Model}\n  {c.Origin}")));
        Highlight.Index(rows);
    }
    // While the clip plays, a change of state waits as it does in game (Hooks.cpp:9606-9684): a playOnceFullBody
    // decision holds until the clip ends, and a submod that is not interruptible is tested again only when the clip
    // loops, and only with replaceOnLoop. A paused or stopped preview takes the change at once.
    bool OarHolds(out string why)
    {
        why="";
        if(!clock.Playing||oarApplied==null)return false;
        var active=oarApplied.Winner?.SubMod;
        bool playOnce=active!=null?active.PlayOnceFullBody:oarApplied.Candidates.Any(c=>c.SubMod.PlayOnceFullBody&&!c.SubMod.Disabled);
        if(playOnce){why="In game this waits: with playOnceFullBody the decision made when the clip started holds until it ends. Press Restart clip.";return true;}
        if(active!=null&&!active.Interruptible){
            why=active.ReplaceOnLoop&&clock.Loop?"In game this waits for the next loop: the playing submod is not interruptible and tests its conditions again when the clip loops (replaceOnLoop).":"In game this waits: the playing submod is not interruptible and replaceOnLoop is off, so it stays until the clip starts again. Press Restart clip.";
            return true;
        }
        return false;
    }
    /// <summary>The state editor, the switch or the scene changed: resolve again and, unless the game would hold the
    /// playing clip, play the new result. This is what the property grid calls on every edit.</summary>
    void OarStateChanged(bool save=true,bool restart=false)
    {
        if(save)OarSaveState();
        if(oarBase!=null&&!ReferenceEquals(selected,oarBase)){oarBase=null;oarBaseClip=null;oarResolution=null;oarApplied=null;oarAppliedClip=null;oarAppliedKey="";}
        oarResolution=OarResolveWith(oarState);
        tree.Invalidate();
        if(oarBase==null||oarBase.Framework=="OAR"||busy){oarPending=false;OarShow();return;}
        var target=oarPlay.Checked?oarResolution:null;
        oarPending=!restart&&oarPlay.Checked&&OarHolds(out oarPendingWhy)&&OarKey(target)!=oarAppliedKey;
        if(oarPending){OarShow();return;}
        _=OarApplyThenShow(target,restart);
    }
    string OarKey(OarResolution? resolution)=>oarBase==null?"":$"{resolution?.Kind??OarPlayKind.Original}|{(resolution?.Winner==null?oarBase.Path:resolution.PlayFile)}|{resolution?.Winner?.SubMod.Root}";
    async Task OarApplyThenShow(OarResolution? target,bool restart){await OarApply(target,restart);OarShow();viewport.InvalidateRender();}
    void OarRestartClip()
    {
        if(oarBase==null||busy)return;
        oarLoop=0;oarPending=false;
        OarStateChanged(false,restart:true);
    }
    void OarResetState()
    {
        oarState=new OarActorState{SkeletonGate=OarLib().Settings.SkeletonCompatibilityGate};oarVariantStep=null;
        oarGrid.SelectedObject=oarState;OarStateChanged(restart:true);
    }
    void OarStepVariant(int by)
    {
        if(oarResolution?.Winner is not {} winner||!winner.Replacement.HasVariants)return;
        int count=winner.Replacement.Variants.Count;
        oarVariantStep=((oarResolution.VariantIndex+by)%count+count)%count;
        OarStateChanged(false,restart:true);
    }
    void OarRollAgain(){oarVariantStep=null;oarState.Play++;oarGrid.Refresh();OarStateChanged(restart:true);}
    // The clip wrapped. A new variant is rolled unless the submod keeps its pick on loop, and a change that waited for
    // the loop takes effect (Hooks.cpp:10651-10668).
    void OarOnLoop()
    {
        if(!oarPlay.Checked||oarBase==null||busy||oarApplying)return;
        oarLoop++;
        var active=oarApplied?.Winner?.SubMod;
        if(oarPending&&active!=null&&!active.PlayOnceFullBody&&active.ReplaceOnLoop)oarPending=false;
        var decided=OarResolveWith(oarPending?oarAppliedState:oarState);
        if(!oarPending)oarResolution=decided;
        _=OarApplyThenShow(decided,false);
    }
    void OarTick()
    {
        if(oarBase!=null&&!ReferenceEquals(selected,oarBase)){oarBase=null;oarBaseClip=null;oarResolution=null;oarApplied=null;oarAppliedClip=null;oarAppliedKey="";oarPending=false;OarShow();}
        if(clip==null||busy){oarLoopSeen=0;return;}
        long passes=(long)Math.Floor(clock.Absolute/Math.Max(1e-6,clock.Duration));
        if(clock.Playing&&clock.Loop&&passes>oarLoopSeen&&oarBase!=null){oarLoopSeen=passes;OarOnLoop();return;}
        oarLoopSeen=passes;
    }

    // ---- What the tab shows ----
    void OarShow()
    {
        var resolution=oarResolution;
        bool anyVariants=resolution?.Winner?.Replacement.HasVariants==true;
        if(oarPrevious!=null)oarPrevious.Enabled=oarNext!.Enabled=oarRoll!.Enabled=anyVariants;
        if(oarAuto!=null)oarAuto.Enabled=oarVariantStep!=null;
        if(oarRestart!=null)oarRestart.Enabled=oarBase!=null;
        var library=oarLibrary;
        if(oarFindings!=null)oarFindings.Text=library==null?"Config findings":$"Config findings ({library.AllProblems().Count(p=>p.Problem.Severity!=OarSeverity.Info)})";
        if(oarBase==null||resolution==null){
            oarHeadline.Text=assets.Clips.Count==0?"Open a Data folder or an MO2 instance, then pick a clip.":"Pick a clip in the library to see which submods can replace it.";
            oarVariantLabel.Text="No variants.";oarTree.Nodes.Clear();oarDetail.Text=library==null?"":library.Summary();if(oarTab!=null)oarTab.Text="OAR";
            if(oarSplit!=null)oarSplit.Panel1Collapsed=false;
            oarTip.SetToolTip(oarHeadline,"");oarTip.SetToolTip(oarVariantLabel,"");
            return;
        }
        // The side tab has room for a few words; the tooltip and the inspector tab hold the full sentence.
        string brief=resolution.Winner is {} top?$"{top.SubMod.Name} wins · priority {top.SubMod.Priority} · {(resolution.Kind==OarPlayKind.TrackFilter?"partial body":"full body")}":resolution.Candidates.Count==0?"No submod replaces this clip.":"No submod wins: the original clip plays.";
        if(resolution.RestsOnUnknown)brief+=" · rests on an unknown condition";
        if(oarBase.Framework=="OAR")brief="For the clip this file replaces: "+brief;else if(!oarPlay.Checked&&resolution.Winner!=null)brief+=" · switch off, original shown";
        oarHeadline.Text=oarPending?oarPendingWhy:brief;oarTip.SetToolTip(oarHeadline,OarHeadlineText(resolution));
        oarVariantLabel.Text=resolution.Winner is {} w&&w.Replacement.HasVariants?$"Variant {resolution.VariantIndex+1} of {w.Replacement.Variants.Count}: {resolution.Variant!.FileName}":"No variants.";
        oarTip.SetToolTip(oarVariantLabel,resolution.VariantWhy);
        if(oarTab!=null)oarTab.Text=resolution.Candidates.Count==0?"OAR":resolution.Winner==null?"OAR · original":"OAR · replaced";
        if(oarSplit!=null)oarSplit.Panel1Collapsed=false;
        oarTree.BeginUpdate();oarTree.Nodes.Clear();
        oarTree.Nodes.Add(new TreeNode("Result: "+resolution.Headline){ToolTipText="Select to read the whole explanation"});
        foreach(var candidate in resolution.Candidates){
            var node=new TreeNode($"{(candidate.Winner?"WINS  ":"")}[{candidate.SubMod.Priority}] {candidate.SubMod.Name}  ·  {candidate.Status}"){Tag=candidate,ToolTipText=candidate.SubMod.Label+"\n"+candidate.Replacement.File,
                ForeColor=candidate.Winner?Color.White:candidate.Disabled||candidate.GateBlocked?OarSkipped:candidate.Result==OarTri.Unknown?OarUnknownColor:candidate.Result==OarTri.False?OarFail:OarPass};
            if(candidate.Winner)node.NodeFont=new Font(oarTree.Font,FontStyle.Bold);
            foreach(var eval in candidate.Evals)node.Nodes.Add(OarNode(eval));
            oarTree.Nodes.Add(node);
            if(candidate.Winner||resolution.Candidates.Count<=6)node.ExpandAll();
        }
        oarTree.EndUpdate();
        OarShowDetail(null);
    }
    // The one line result with what the window itself adds to it: the switch, a file picked from a submod, a held change.
    string OarHeadlineText(OarResolution resolution)
    {
        string headline=resolution.Headline;
        if(oarBase?.Framework=="OAR")headline=$"This file belongs to a submod. For the clip it replaces ({resolution.Suffix}): "+headline+(resolution.Winner!=null&&resolution.PlayFile.Equals(oarBase.Path,StringComparison.OrdinalIgnoreCase)?" This is the file that plays.":"");
        else if(!oarPlay.Checked&&resolution.Winner!=null)headline+=" The switch is off, so the original clip is shown.";
        return oarPending?oarPendingWhy+"\n"+headline:headline;
    }
    static TreeNode OarNode(OarEval eval)
    {
        var node=new TreeNode($"[{eval.Mark}]  {eval.Condition}"){Tag=eval,ToolTipText=eval.Detail,ForeColor=eval.Skipped?OarSkipped:eval.Result==OarTri.True?OarPass:eval.Result==OarTri.False?OarFail:OarUnknownColor};
        foreach(var child in eval.Children)node.Nodes.Add(OarNode(child));
        return node;
    }
    void OarShowDetail(TreeNode? node)
    {
        if(node?.Tag is OarEval eval){
            oarDetail.Text=$"{eval.Condition}\n\nResult: {eval.Mark}\n{eval.Detail}\n\n"+(eval.Condition.Spec is {} spec?$"Reads: {spec.Reads}\nPlugin source: {spec.Cite}\n\n":"")+"As written in the config:\n"+eval.Condition.Raw;
            return;
        }
        if(node?.Tag is OarCandidate candidate){oarDetail.Text=$"{candidate.Status}\n\n{OarCli.Describe(candidate.SubMod)}";return;}
        if(oarResolution==null||oarBase==null){oarDetail.Text="";return;}
        var text=new StringBuilder();
        if(oarPending)text.AppendLine(oarPendingWhy).AppendLine();
        text.AppendLine("Actor, from the scene: "+OarFacts(OarClipPath(oarBase),oarBaseClip?.Duration??0).Describe(records));
        text.AppendLine("Actor, set by hand: "+(oarState.Changed().Any()?string.Join("; ",oarState.Changed()):"every value at its default")).AppendLine();
        text.Append(oarResolution.Explain());
        if(oarResolution.Winner!=null){text.AppendLine().AppendLine("HOW IT PLAYS");foreach(string note in OarPlayback.From(oarResolution).Notes)text.AppendLine("  "+note);}
        if(oarApplied?.Kind==OarPlayKind.TrackFilter&&ReferenceEquals(clip,oarAppliedClip)){
            var bones=scene.OarOverlayBones;
            text.AppendLine().AppendLine($"TRACK FILTER ON THIS SKELETON: {bones.Selected} bone(s) selected, {bones.Driven.Count} driven by the replacement, {bones.Frozen.Count} frozen");
            text.AppendLine("  Driven: "+string.Join(", ",bones.Driven.OrderBy(b=>b,StringComparer.OrdinalIgnoreCase)));
            if(bones.Frozen.Count>0)text.AppendLine("  Frozen: "+string.Join(", ",bones.Frozen.OrderBy(b=>b,StringComparer.OrdinalIgnoreCase)));
            if(bones.Missing.Count>0)text.AppendLine("  Named in the config but not on this skeleton: "+string.Join(", ",bones.Missing));
        }
        var findings=oarResolution.Candidates.Select(c=>c.SubMod).Distinct().SelectMany(s=>s.Problems.Concat(s.Mod.Problems).Select(p=>(s.Label,p))).ToList();
        if(findings.Count>0){text.AppendLine().AppendLine("CONFIG FINDINGS FOR THESE SUBMODS");foreach(var (owner,p) in findings.Distinct())text.AppendLine($"  {owner}: {p}");}
        oarDetail.Text=text.ToString();
    }
    void OarShowFindings()
    {
        var library=OarLib();var text=new StringBuilder();
        text.AppendLine(library.Summary()).AppendLine(OarRegistry.Coverage()).AppendLine($"Plugin settings: bEnabled {library.Settings.Enabled}, bDirectPathMatching {library.Settings.DirectPathMatching}, bSkeletonCompatibilityGate {library.Settings.SkeletonCompatibilityGate} ({library.Settings.Source})").AppendLine();
        foreach(var severity in new[]{OarSeverity.Rejected,OarSeverity.Warning,OarSeverity.Info}){
            var list=library.AllProblems().Where(p=>p.Problem.Severity==severity).ToList();
            text.AppendLine(severity switch{OarSeverity.Rejected=>$"NOT LOADED BY THE GAME ({list.Count})",OarSeverity.Warning=>$"LOADS, BUT NOT AS WRITTEN ({list.Count})",_=>$"NOTES ({list.Count})"});
            foreach(var (owner,problem) in list)text.AppendLine($"  {owner}: {problem.Text} [{problem.Source}]");
            text.AppendLine();
        }
        // The list is long lines of text: it gets the whole tab until the next result is shown.
        if(oarSplit!=null)oarSplit.Panel1Collapsed=true;
        oarTree.SelectedNode=null;oarDetail.Text=text.ToString();if(oarFindings!=null)oarFindings.Text=$"Config findings ({library.AllProblems().Count(p=>p.Problem.Severity!=OarSeverity.Info)})";
        if(inspectorTabs!=null&&oarTab!=null)inspectorTabs.SelectedTab=oarTab;
    }

    // ---- An additive clip over a base clip ----
    sealed record OarBaseChoice(ClipEntry? Entry,string Label){public override string ToString()=>Label;}
    // An additive clip stores offsets. The picker lists the clips of its folder to lay it over.
    void OarFillAdditivePicker(ClipEntry entry,AnimationClip decoded)
    {
        oarFilling=true;
        try{
            oarBasePicker.Items.Clear();oarBasePicker.Visible=decoded.Additive;
            if(!decoded.Additive)return;
            oarBasePicker.Items.Add(new OarBaseChoice(null,"Base clip: none (offsets alone)"));
            string folder=ClipFolder(entry);
            foreach(var other in assets.Clips.Where(c=>!ReferenceEquals(c,entry)&&c.Framework==entry.Framework&&ClipFolder(c).Equals(folder,StringComparison.OrdinalIgnoreCase)).OrderBy(c=>c.Name,StringComparer.OrdinalIgnoreCase).Take(400))
                oarBasePicker.Items.Add(new OarBaseChoice(other,"Base clip: "+other.Name));
            oarBasePicker.SelectedIndex=0;
        }finally{oarFilling=false;}
    }
    async Task OarChooseAdditiveBase()
    {
        if(busy||clip is not {Additive:true}||oarBasePicker.SelectedItem is not OarBaseChoice choice)return;
        try{
            oarAdditiveBase=choice.Entry==null?null:await Task.Run(()=>AnimationClip.Load(assets.Read(choice.Entry.Path)));
            if(oarAdditiveBase is {Additive:true}){status.Text=choice.Entry!.Name+" is additive too; pick a clip that holds a full pose.";oarAdditiveBase=null;}
            scene.BindBaseClip(oarAdditiveBase);
            additiveNote.Text=oarAdditiveBase==null?$"Additive clip (blend hint {clip.BlendHint}): shown alone, not layered over a base pose":$"Additive clip (blend hint {clip.BlendHint}) over {choice.Entry!.Name}";
            scene.SetTime(clock.Time);viewport.InvalidateRender();
        }catch(Exception ex){ShowError(ex);}
    }

    // --oar-ui-smoke <MO2 instance, ModOrganizer.ini or Data folder> [out=<folder>] [weapon=<EditorID>] [add=<mod folder>]...
    // Drives the window through the handlers its controls call: opens the data, picks a weapon, selects base clips that
    // installed packs replace, turns the switch on, changes state values through the same handler the state editor
    // calls, steps a variant, plays a partial body replacement at several times, checks the library mark, saves and
    // loads a scene. Each step writes a picture of the window and one of the viewport to out=, and oar-ui-smoke.json
    // holds the resolution at each step. oar-ui-smoke.txt lists the checks; a failed check gives exit code 1.
    async Task OarUiSmoke(string[] arguments)
    {
        string? Option(string name)=>arguments.LastOrDefault(a=>a.StartsWith(name+"=",StringComparison.OrdinalIgnoreCase))?[(name.Length+1)..];
        string source=arguments.FirstOrDefault(a=>!a.Contains('=')||Directory.Exists(a)||File.Exists(a.Split('|')[0]))??"";
        string output=Path.GetFullPath(Option("out")??Path.Combine(AppContext.BaseDirectory,"oar-ui-smoke"));Directory.CreateDirectory(output);
        string weaponId=Option("weapon")??"10mm";
        var log=new List<string>();var steps=new List<Dictionary<string,object?>>();var result=new Dictionary<string,object?>{["source"]=source,["weapon"]=weaponId,["steps"]=steps};
        bool failed=false;
        void Check(bool ok,string message){log.Add((ok?"PASS ":"FAIL ")+message);if(!ok)failed=true;}
        void Note(string message)=>log.Add("NOTE "+message);
        async Task Settle(double timeout=90){
            var ready=Stopwatch.StartNew();
            do{viewport.UpdateRequired=true;viewport.Invalidate();await Task.Delay(100);}
            while((busy||oarApplying||!(viewport.Model.TexturesReady&&viewport.Model.Can_Render))&&ready.Elapsed.TotalSeconds<timeout);
            await Task.Delay(300);
        }
        async Task<Bitmap> View(){viewport.InvalidateRender();await Task.Delay(250);viewport.InvalidateRender();return viewport.CaptureBitmap();}
        static double Difference(Bitmap a,Bitmap b){if(a.Size!=b.Size)return 1;long sum=0;int n=0;for(int y=0;y<a.Height;y+=4)for(int x=0;x<a.Width;x+=4){var p=a.GetPixel(x,y);var q=b.GetPixel(x,y);sum+=Math.Abs(p.R-q.R)+Math.Abs(p.G-q.G)+Math.Abs(p.B-q.B);n++;}return n==0?0:sum/(n*765.0);}
        // Waits for a state change to finish: the resolution, the clip swap and the scene rebuild behind it.
        async Task Idle(){await Task.Delay(80);var wait=Stopwatch.StartNew();while((busy||oarApplying)&&wait.Elapsed.TotalSeconds<60)await Task.Delay(40);await Task.Delay(150);await Settle(30);}
        void GoTime(double seconds){int value=(int)Math.Clamp(seconds/Math.Max(1e-6,clock.Duration)*10000,0,10000);BeginScrub();timeline.Value=value;ScrubTo(value);EndScrub();clock.Pause();}
        Dictionary<string,object?> State()=>new(){
            ["selectedClip"]=selected?.Path,["clipTitle"]=clipTitle.Text,["status"]=status.Text,["time"]=Math.Round(clock.Time,4),["duration"]=Math.Round(clock.Duration,4),["weapon"]=weaponRecord?.EditorId,["body"]=bodyView.SelectedItem?.ToString(),
            ["switchOn"]=oarPlay.Checked,["headline"]=oarHeadline.Text,["variantLabel"]=oarVariantLabel.Text,["sceneFacts"]=oarBase==null?null:OarFacts(OarClipPath(oarBase),oarBaseClip?.Duration??0).Describe(records),["stateValuesChanged"]=oarState.Changed().ToArray(),["pending"]=oarPending,
            ["playingFile"]=oarApplied?.Winner==null?selected?.Path:oarApplied.PlayFile,["playingKind"]=(oarApplied?.Kind??OarPlayKind.Original).ToString(),["playingSubmod"]=oarApplied?.Winner?.SubMod.Label,
            ["tabTitle"]=oarTab?.Text,["treeRows"]=oarTree.Nodes.Cast<TreeNode>().Select(n=>n.Text).ToArray(),["resolution"]=oarResolution?.ToJson(),
            ["trackFilter"]=oarApplied?.Kind==OarPlayKind.TrackFilter?new Dictionary<string,object?>{["selected"]=scene.OarOverlayBones.Selected,["driven"]=scene.OarOverlayBones.Driven.OrderBy(b=>b).ToArray(),["frozen"]=scene.OarOverlayBones.Frozen.OrderBy(b=>b).ToArray(),["missing"]=scene.OarOverlayBones.Missing.ToArray()}:null,
            ["annotations"]=events.Text.Length>700?events.Text[..700]:events.Text,["detail"]=oarDetail.Text.Length>6000?oarDetail.Text[..6000]:oarDetail.Text};
        async Task<(Dictionary<string,object?> State,Bitmap Picture)> Step(string name,bool window=true){
            await Task.Delay(200);
            var view=await View();string viewFile=Path.Combine(output,name+"-viewport.png");view.Save(viewFile);
            var state=State();state["step"]=name;state["viewport"]=viewFile;
            if(window){
                using var picture=new Bitmap(Width,Height);DrawToBitmap(picture,new Rectangle(Point.Empty,Size));
                var origin=viewport.PointToScreen(Point.Empty);using(var g=Graphics.FromImage(picture))g.DrawImage(view,origin.X-Left,origin.Y-Top,viewport.Width,viewport.Height);
                string windowFile=Path.Combine(output,name+"-window.png");picture.Save(windowFile);state["window"]=windowFile;
            }
            steps.Add(state);log.Add($"step {name}: clip {selected?.Name??"none"}, {state["playingKind"]} {state["playingSubmod"]??"original"}, t={clock.Time:F3} of {clock.Duration:F3} s");
            return (state,view);
        }
        async Task<bool> Select(ClipEntry entry){
            if(!SelectLibraryClip(entry))return false;
            var wait=Stopwatch.StartNew();while((busy||selected!=entry)&&wait.Elapsed.TotalSeconds<60)await Task.Delay(40);
            clock.Pause();await Idle();return selected==entry;
        }
        // An edit in the state editor: the property changes and the grid raises PropertyValueChanged, which calls OarStateChanged.
        async Task Set(Action<OarActorState> change){change(oarState);oarGrid.Refresh();OarStateChanged();await Idle();}
        ClipEntry? Plain(string pathEnd)=>assets.Clips.FirstOrDefault(c=>c.Framework==ClipOverrides.Plain&&c.Path.EndsWith(pathEnd,StringComparison.OrdinalIgnoreCase));
        void Orbit(){cameraSubject.SelectedIndex=1;viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(35,75);scene.Frame();}
        double BoneScale(string bone)=>scene.Skeleton.SkeletonDictionary.Keys.FirstOrDefault(n=>n.Equals(bone,StringComparison.OrdinalIgnoreCase)) is {} name&&scene.BoneWorld(name) is {} world?new System.Numerics.Vector3(world.M11,world.M12,world.M13).Length():double.NaN;
        Dictionary<string,System.Numerics.Vector3> AllBones()=>scene.Skeleton.SkeletonDictionary.Keys.Where(n=>scene.BoneWorld(n)!=null).ToDictionary(n=>n,n=>scene.BoneWorld(n)!.Value.Translation,StringComparer.OrdinalIgnoreCase);
        // The pose and the picture at each time, one step per time.
        async Task<List<(Dictionary<string,System.Numerics.Vector3> Bones,Bitmap Picture)>> Capture(string name,double[] times){
            var list=new List<(Dictionary<string,System.Numerics.Vector3> Bones,Bitmap Picture)>();
            for(int i=0;i<times.Length;i++){GoTime(times[i]);var step=await Step($"{name}-t{times[i]*1000:0000}ms",window:i==1);list.Add((AllBones(),step.Picture));}
            return list;
        }
        // How far each bone sits from where the original clip puts it at the same time: the bones under the bound track
        // filter (driven or frozen, or below such a bone) against the rest of the skeleton.
        (double Moved,double Still,int Touched,int Untouched,double Picture,List<object> Rows) Compare(List<(Dictionary<string,System.Numerics.Vector3> Bones,Bitmap Picture)> before,List<(Dictionary<string,System.Numerics.Vector3> Bones,Bitmap Picture)> after,double[] times){
            var driven=scene.OarOverlayBones.Driven.ToHashSet(StringComparer.OrdinalIgnoreCase);var frozen=scene.OarOverlayBones.Frozen.ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool Under(string bone){for(var b=scene.Skeleton.SkeletonDictionary.GetValueOrDefault(bone);b!=null;b=b.Parent)if(driven.Contains(b.BoneName??"")||frozen.Contains(b.BoneName??""))return true;return false;}
            double moved=0,still=0,picture=0;var under=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var worst=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<times.Length;i++){
                picture=Math.Max(picture,Difference(before[i].Picture,after[i].Picture));
                foreach(var (bone,position) in after[i].Bones){
                    if(!before[i].Bones.TryGetValue(bone,out var was))continue;double d=(position-was).Length();
                    if(Under(bone)){moved=Math.Max(moved,d);under.Add(bone);}else still=Math.Max(still,d);
                    worst[bone]=Math.Max(worst.GetValueOrDefault(bone),d);
                }
            }
            var rows=worst.OrderByDescending(p=>p.Value).Select(p=>(object)new{bone=p.Key,underTheFilter=under.Contains(p.Key),apartByAtMost=Math.Round(p.Value,3)}).ToList();
            return (moved,still,under.Count,worst.Count-under.Count,picture,rows);
        }
        try{
            if(source.Length==0)throw new DirectoryNotFoundException("No Data folder or Mod Organizer 2 instance given.");
            Size=new Size(1720,1060);await Task.Delay(200);
            followCamera.Checked=false;gridFloor.Checked=true;
            var total=Stopwatch.StartNew();
            await Mount(source,false);
            foreach(string add in arguments.Where(a=>a.StartsWith("add=",StringComparison.OrdinalIgnoreCase)))await Mount(add[4..],true);
            await Settle();
            var library=OarLib();
            Check(assets.Clips.Count>0&&library.Mods.Count>0,$"Open: {assets.Clips.Count:N0} clips in {total.Elapsed.TotalSeconds:F1} s; {library.Summary()}");
            result["library"]=library.Summary();result["coverage"]=OarRegistry.Coverage();result["settings"]=$"bDirectPathMatching {library.Settings.DirectPathMatching}, bSkeletonCompatibilityGate {library.Settings.SkeletonCompatibilityGate} ({library.Settings.Source})";
            Check(!library.SubMods.SelectMany(s=>s.Conditions??[]).SelectMany(c=>c.Flatten()).Any(c=>c.Unregistered),"Every condition in the mounted configs is one the previewer knows");
            // Weapon.
            weaponSearch.Text=weaponId;
            var row=weaponList.Items.Cast<RecordRow>().FirstOrDefault(r=>r.Record.EditorId.Equals(weaponId,StringComparison.OrdinalIgnoreCase));
            if(row==null){weaponsWithoutModel.Checked=true;row=weaponList.Items.Cast<RecordRow>().FirstOrDefault(r=>r.Record.EditorId.Equals(weaponId,StringComparison.OrdinalIgnoreCase));}
            Check(row!=null,$"The weapon list finds {weaponId}");
            if(row!=null){weaponList.SelectedItem=row;await Settle();}
            weaponSearch.Text="";
            sideTabs!.SelectedTab=oarSideTab;inspectorTabs!.SelectedTab=oarTab;
            Check(oarSideTab!=null&&oarTab!=null&&oarGrid.SelectedObject==oarState&&!oarState.Changed().Any(),"The OAR tabs are there and the state editor shows the default state");
            await Step("01-open");

            // 1. A full body replacement with conditions and variants: the 10mm pistol's first person reload.
            var reload=Plain(@"_1stPerson\Animations\Pistol\WPNReload.hkx");
            if(reload==null)Note("no first person Pistol\\WPNReload.hkx in the mounted files; the reload case was skipped");
            else{
                oarPlay.Checked=false;
                Check(await Select(reload),"Selecting "+reload.Path+" plays it");
                GoTime(.9);var original=await Step("02-reload-switch-off");
                Check(oarResolution?.Winner!=null&&ReferenceEquals(clip,oarBaseClip)&&oarApplied?.Winner==null,"With the switch off the base clip plays while the OAR tab names the winner under the default state: "+oarResolution?.Headline);
                Check(oarTree.Nodes.Count==oarResolution?.Candidates.Count+1&&oarTree.Nodes.Cast<TreeNode>().Any(n=>n.Text.StartsWith("WINS")&&n.Nodes.Count>0&&n.Nodes.Cast<TreeNode>().All(c=>c.Text.StartsWith("[pass]"))),"The candidate tree lists every submod with a result per condition and marks the winner");
                oarPlay.Checked=true;await Idle();
                GoTime(.9);var replaced=await Step("03-reload-oar-winner");
                Check(oarApplied?.Winner!=null&&ReferenceEquals(clip,oarAppliedClip)&&!ReferenceEquals(clip,oarBaseClip)&&status.Text.Contains("OAR plays"),"With the switch on the scene plays the winner's file: "+oarApplied?.PlayFile);
                Check(oarDonor!=null&&Math.Abs(clock.Duration-oarDonor.Duration)<1e-6&&Math.Abs(clock.Duration-oarBaseClip!.Duration)>1e-4,$"The clip runs for the replacement's length ({clock.Duration:F3} s; the original is {oarBaseClip!.Duration:F3} s)");
                double shown=Difference(original.Picture,replaced.Picture);result["reloadPictureChange"]=shown;
                Check(shown>.002,$"The picture changes when the replacement plays (difference {shown:F4} at 0.9 s)");
                // The variant stepper.
                int index=oarResolution!.VariantIndex,count=oarResolution.Winner!.Replacement.Variants.Count;string fileBefore=oarResolution.PlayFile;
                Check(count>1&&oarNext!.Enabled,$"The winner has {count} variants; the pick under seed {oarState.Seed}, play {oarState.Play} is {index+1}: {oarResolution.VariantWhy}");
                oarNext!.PerformClick();await Idle();GoTime(.9);var stepped=await Step("04-reload-variant-next");
                Check(oarResolution!.VariantIndex==(index+1)%count&&oarResolution.PlayFile!=fileBefore&&oarApplied?.PlayFile==oarResolution.PlayFile&&oarAuto!.Enabled,$"The next button plays variant {oarResolution.VariantIndex+1} of {count}: {Path.GetFileName(oarResolution.PlayFile)} (was {Path.GetFileName(fileBefore)})");
                double variantChange=Difference(replaced.Picture,stepped.Picture);result["variantPictureChange"]=variantChange;
                Check(variantChange>.0005,$"Another variant gives another picture (difference {variantChange:F4})");
                oarAuto!.PerformClick();await Idle();
                Check(oarResolution!.VariantIndex==index&&oarResolution.PlayFile==fileBefore,"Auto goes back to the pick the seed gives, so a preview repeats");
                var picks=new List<int>();for(int i=0;i<6;i++){oarRoll!.PerformClick();await Idle();picks.Add(oarResolution!.VariantIndex);}
                result["rollAgainPicks"]=picks;
                Check(picks.Distinct().Count()>1&&oarState.Play==6,$"Roll again raises the play number and rolls a new pick each time: {string.Join(", ",picks.Select(p=>p+1))}");
                await Set(s=>s.Play=0);
                // One state value flips the winner.
                string winnerBefore=oarResolution!.Winner!.SubMod.Label;
                await Set(s=>s.MagazineAmmo=0);GoTime(.9);var flipped=await Step("05-reload-magazine-empty");
                Check(File.Exists(OarStatePath)&&File.ReadAllText(OarStatePath).Contains("\"MagazineAmmo\": 0"),"The state is saved to its own file as it changes: "+Path.GetFileName(OarStatePath));
                string winnerAfter=oarResolution?.Winner?.SubMod.Label??"none";
                Check(winnerAfter!=winnerBefore,$"Rounds in the magazine set to 0 changes the winner: {winnerBefore} before, {winnerAfter} after");
                double flip=Difference(replaced.Picture,flipped.Picture);result["flipPictureChange"]=flip;
                Check(flip>.002,$"The picture changes with the winner (difference {flip:F4})");
                if(oarResolution?.Winner==null){double back=Difference(original.Picture,flipped.Picture);result["backToOriginal"]=back;Check(back<.0005&&ReferenceEquals(clip,oarBaseClip),$"With no winner the original clip plays again (difference to the first picture {back:F5})");}
                await Set(s=>s.MagazineAmmo=10);
                Check(oarResolution?.Winner?.SubMod.Label==winnerBefore&&oarApplied?.Winner?.SubMod.Label==winnerBefore,"Putting the value back brings the winner back");
                // The library marks the file that wins.
                var winnerEntry=assets.Clips.FirstOrDefault(c=>c.Path.Equals(oarResolution!.PlayFile,StringComparison.OrdinalIgnoreCase));
                var winnerNode=winnerEntry==null?null:LibraryNode(winnerEntry);var baseNode=LibraryNode(reload);
                selecting=true;try{winnerNode?.EnsureVisible();}finally{selecting=false;}
                Check(winnerNode!=null&&LibraryRowColor(winnerNode)==OarWinnerRow&&baseNode!=null&&LibraryRowColor(baseNode)==OverriddenRow,"The library marks the picked clip as replaced and the winning submod's file as the one that plays");
                await Step("06-library-mark");
            }

            // 2. One clip, two submods: a state value picks between them, and one of them is a partial body replacement,
            // measured bone by bone against the original clip at the same times.
            var sprint=Plain(@"_1stperson\Animations\Model680\VerticalGrip\WPNSprint.hkx");
            if(sprint==null)Note("no Model680\\VerticalGrip\\WPNSprint.hkx in the mounted files; the sprint case was skipped");
            else{
                OarResetState();await Idle();
                Check(await Select(sprint),"Selecting "+sprint.Path+" plays it");
                fpCamera.Checked=false;Orbit();
                double[] times=[.3,.9,1.5];
                Check(oarResolution is {Winner:null,Candidates.Count:>=2},"Under the default state no submod wins for the sprint clip: "+oarResolution?.Headline);
                var plain=await Capture("07-sprint-original",times);
                await Set(s=>s.Sprinting=true);GoTime(times[0]);var sprinting=await Step("08-sprint-sprinting-on");
                string? first=oarApplied?.Winner?.SubMod.Label;
                await Set(s=>s.ActorKeywords="AnimSuperSprintKeyword");
                string? second=oarApplied?.Winner?.SubMod.Label;
                Check(first!=null&&second!=null&&first!=second,$"Sprinting makes {first} win; adding the actor keyword makes the higher priority {second} win");
                Check(oarApplied?.Kind==OarPlayKind.TrackFilter&&scene.OarOverlayBones.Driven.Count>0,$"The second winner is a partial body replacement: {scene.OarOverlayBones.Driven.Count} bone(s) driven by its file, the rest by the original clip");
                var filtered=await Capture("09-sprint-track-filter",times);
                var measured=Compare(plain,filtered,times);result["sprintBones"]=measured.Rows;result["sprintPictureChange"]=measured.Picture;
                double a=Difference(plain[0].Picture,sprinting.Picture);
                Check(a>.001&&measured.Picture>.001,$"Each change of winner changes the picture (original to first {a:F4}, original to the partial body winner {measured.Picture:F4})");
                Check(measured.Touched>0&&measured.Untouched>0&&measured.Moved>.5&&measured.Still<.01,$"Partial body: the {measured.Touched} bones under the filter move differently from the original (up to {measured.Moved:F2} units apart) while the {measured.Untouched} bones outside it follow the original (at most {measured.Still:F4} units apart)");
                // modelSpaceAnchor re-expresses the chain roots under the host's parents. Laying a clip over itself that
                // way must give the clip back, which checks the transform arithmetic on a real skeleton.
                await Set(s=>{s.Sprinting=false;s.ActorKeywords="";});
                scene.BindOarOverlay(new Scene.OarOverlay{Donor=oarBaseClip!,Name="the clip itself",Filter=new OarTrackFilter{Enabled=true,Override=true,ModelSpaceAnchor=true,Bones=["LArm_Collarbone","RArm_Collarbone"]},HostLoops=true,HostDuration=oarBaseClip!.Duration});
                GoTime(times[1]);scene.SetTime(clock.Time);var anchored=AllBones();
                double drift=anchored.Where(p=>plain[1].Bones.ContainsKey(p.Key)).Select(p=>(double)(p.Value-plain[1].Bones[p.Key]).Length()).DefaultIfEmpty().Max();result["anchorSelfDrift"]=drift;
                Check(scene.OarOverlayBones.Driven.Count>0&&drift<.05,$"A clip laid over itself with modelSpaceAnchor stays where it was (largest bone drift {drift:F4} units over {scene.OarOverlayBones.Driven.Count} driven bones)");
                scene.OarClear();scene.SetTime(clock.Time);
            }

            // 3. A track filter with frozen bones on a third person clip: the F4Parkour vault.
            var vault=Plain(@"character\animations\F4Parkour\Vault.hkx");
            if(vault==null)Note("no F4Parkour\\Vault.hkx in the mounted files; the vault case was skipped");
            else{
                OarResetState();await Idle();
                Check(await Select(vault),"Selecting "+vault.Path+" plays it");
                Orbit();
                double length=clock.Duration;double[] times=[.2*length,.45*length,.7*length];
                Check(oarResolution is {Winner:null},"Under the default state the vault clip is not replaced: "+oarResolution?.Headline);
                var before=await Capture("10-vault-original",times);
                // What the pictures show of this pack's own clip, measured so nobody reads it as an effect of the replacer.
                if(scene.BoneWorld("HEAD") is {} head&&scene.BoneWorld("Neck") is {} neck&&scene.BoneWorld("WEAPON") is {} gun&&scene.BoneWorld("WeaponBolt") is {} bolt)
                    Note($"vault: with no OAR layer bound, the clip itself puts the HEAD bone {neck.Translation.Z-head.Translation.Z:F1} units below Neck at {clock.Time:F2} s (the head sits inside the chest) and WeaponBolt {(bolt.Translation-gun.Translation).Length():F1} units from WEAPON (the pistol's parts sit apart)");
                await Set(s=>s.ParkourMove=OarParkourMove.VaultLow);
                Check(oarApplied?.Kind==OarPlayKind.TrackFilter&&ReferenceEquals(clip,oarAppliedClip),"With the F4Parkour move set to a low vault a track filter submod wins: "+oarResolution?.Headline);
                var after=await Capture("11-vault-track-filter",times);
                var measured=Compare(before,after,times);result["vaultBones"]=measured.Rows;result["vaultPictureChange"]=measured.Picture;
                Check(measured.Touched>0&&measured.Still<.01,$"The {measured.Untouched} bones outside the filter follow the original (at most {measured.Still:F4} units apart)");
                // This pack plays the same vault on the body and the arms, so its filtered bones may sit where the original puts them.
                Note($"vault: bones under the filter are up to {measured.Moved:F3} units from the original, picture difference {measured.Picture:F4}"+(measured.Moved<.01?" (the pack's replacement holds the same arm motion as the clip it is laid over)":""));
                Check(scene.OarOverlayBones.Frozen.Contains("Weapon",StringComparer.OrdinalIgnoreCase)&&oarDetail.Text.Contains("TRACK FILTER ON THIS SKELETON"),"The frozen Weapon bone and the driven bones are listed in the OAR tab");
            }

            // 4. A third person full body replacement, the weapon drawn value, and a change held while the clip plays.
            var ledge=Plain(@"character\animations\F4Parkour\Ledge.hkx");
            if(ledge==null)Note("no F4Parkour\\Ledge.hkx in the mounted files; the hold case was skipped");
            else{
                OarResetState();await Idle();
                Check(await Select(ledge),"Selecting "+ledge.Path+" plays it");
                Orbit();GoTime(clock.Duration*.4);var on=await Step("12-ledge-oar-winner");var onBones=AllBones();
                Check(oarApplied?.Kind==OarPlayKind.FullBody&&ReferenceEquals(clip,oarAppliedClip),"The ledge clip has a full body winner under the default state: "+oarResolution?.Headline);
                double at=clock.Time;
                await Set(s=>s.WeaponDrawn=false);GoTime(at);var off=await Step("13-ledge-weapon-not-drawn");var offBones=AllBones();
                double change=Difference(on.Picture,off.Picture),apart=onBones.Where(p=>offBones.ContainsKey(p.Key)).Select(p=>(double)(p.Value-offBones[p.Key]).Length()).DefaultIfEmpty().Max();result["ledgePictureChange"]=change;result["ledgeBonesApart"]=apart;
                Check(oarApplied?.Winner==null&&ReferenceEquals(clip,oarBaseClip),"Weapon drawn off: no submod wins and the original clip plays");
                Note($"ledge: with no OAR layer bound, the clip itself gives the HEAD bone a scale of {BoneScale("HEAD"):F2} at {at:F2} s");
                // This pack's replacement and the clip it replaces may hold the same motion; the numbers say whether they do.
                Note($"ledge: the replacement's bones are up to {apart:F3} units from the original clip's at {at:F2} s, picture difference {change:F4}"+(apart<.01?" (the pack's file holds the same motion as the clip it replaces)":""));
                await Set(s=>s.WeaponDrawn=true);
                if(oarApplied?.Winner?.SubMod is {PlayOnceFullBody:true} held){
                    clock.Play();await Task.Delay(200);
                    oarState.WeaponDrawn=false;oarGrid.Refresh();OarStateChanged();await Task.Delay(300);
                    Check(oarPending&&oarApplied?.Winner?.SubMod==held&&oarResolution?.Winner==null&&oarHeadline.Text.Contains("playOnceFullBody"),"While the clip plays, a playOnceFullBody decision holds: the tab shows the new result and says the change waits");
                    clock.Pause();await Step("14-ledge-change-held");
                    oarRestart!.PerformClick();await Idle();clock.Pause();
                    Check(!oarPending&&oarApplied?.Winner==null,"Restart clip makes the decision again and the original clip plays");
                }else Note("the ledge winner is not a playOnceFullBody submod; the hold check was skipped");
            }

            // 5. A saved scene keeps the switch and the state.
            if(reload!=null){
                OarResetState();await Idle();
                Check(await Select(reload),"Selecting the reload clip again");
                await Set(s=>{s.MagazineAmmo=3;s.Sneaking=true;});
                string sceneFilePath=Path.Combine(output,"oar-smoke.fo4scene.json");string headline=oarHeadline.Text;string? playingFile=oarApplied?.PlayFile;
                WriteScene(sceneFilePath);
                ResetPreview();await Task.Delay(300);
                oarFilling=true;try{oarPlay.Checked=false;}finally{oarFilling=false;}oarState=new OarActorState();oarGrid.SelectedObject=oarState;
                await RestoreFile(sceneFilePath);await Idle();
                Check(File.ReadAllText(sceneFilePath).Contains("\"Oar\"")&&oarPlay.Checked&&oarState is {MagazineAmmo:3,Sneaking:true}&&selected?.Path==reload.Path&&oarApplied?.PlayFile==playingFile&&oarHeadline.Text==headline,"A saved scene brings back the switch, the state values and the same winner");
                sideTabs.SelectedTab=oarSideTab;inspectorTabs.SelectedTab=oarTab;GoTime(.9);await Step("15-scene-loaded");
            }

            // 6. An additive clip over a base clip.
            oarPlay.Checked=false;await Idle();
            ClipEntry? additive=null;
            if(reload!=null)foreach(var candidate in assets.Clips.Where(c=>c.Framework==ClipOverrides.Plain&&ClipFolder(c).Equals(ClipFolder(reload),StringComparison.OrdinalIgnoreCase)).Take(300)){try{if(AnimationClip.Load(assets.Read(candidate.Path)).Additive){additive=candidate;break;}}catch(Exception){}}
            if(additive!=null&&await Select(additive)){
                fpCamera.Checked=false;Orbit();
                GoTime(clock.Duration*.5);var alone=await Step("16-additive-alone");
                Check(oarBasePicker.Visible&&oarBasePicker.Items.Count>1,$"An additive clip ({additive.Name}) offers a base clip picker with {oarBasePicker.Items.Count-1} clip(s) of its folder");
                int pick=Enumerable.Range(1,oarBasePicker.Items.Count-1).OrderByDescending(i=>oarBasePicker.Items[i]!.ToString()!.Contains("WPNIdleReady.hkx",StringComparison.OrdinalIgnoreCase)).ThenByDescending(i=>oarBasePicker.Items[i]!.ToString()!.Contains("Idle",StringComparison.OrdinalIgnoreCase)).First();
                oarBasePicker.SelectedIndex=pick;await Task.Delay(400);await Idle();
                if(scene.BaseClip==null&&oarBasePicker.Items.Count>2){oarBasePicker.SelectedIndex=pick==1?2:1;await Task.Delay(400);await Idle();}
                GoTime(clock.Duration*.5);var over=await Step("17-additive-over-base");
                double layered=Difference(alone.Picture,over.Picture);result["additivePictureChange"]=layered;
                Check(scene.BaseClip!=null&&layered>.001,$"Laid over {oarBasePicker.SelectedItem} the additive clip gives another pose (picture difference {layered:F4})");
            }else Note("no additive clip in the reload clip's folder; the base clip picker was not exercised");
            // 7. The config findings.
            sideTabs.SelectedTab=oarSideTab;oarFindings!.PerformClick();await Task.Delay(200);
            Check(inspectorTabs.SelectedTab==oarTab&&oarDetail.Text.Contains("NOT LOADED BY THE GAME")&&oarDetail.Text.Contains("LOADS, BUT NOT AS WRITTEN"),"Config findings lists what the game would reject and what loads differently from how it is written");
            await Step("18-config-findings");
            result["timings"]=new Dictionary<string,double>(Timings);
        }catch(Exception ex){log.Add("FAIL "+ex);result["error"]=ex.ToString();failed=true;}
        finally{
            if(failed)Environment.ExitCode=1;
            try{File.WriteAllLines(Path.Combine(output,"oar-ui-smoke.txt"),log);File.WriteAllText(Path.Combine(output,"oar-ui-smoke.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals}));}
            finally{Close();}
        }
    }
}
