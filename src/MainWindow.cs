using System.Diagnostics;
using System.Text.Json;
using FO4_Base_Library;

using V3d=OpenTK.Mathematics.Vector3d;
using V3=OpenTK.Mathematics.Vector3;

namespace FO4Preview;
public sealed partial class MainWindow : Form
{
    readonly Assets assets=new();readonly Records records=new();readonly PlaybackClock clock=new();
    readonly Viewport viewport=new(){Dock=DockStyle.Fill};
    readonly TreeView tree=new ResponsiveTreeView(){Dock=DockStyle.Fill,HideSelection=false,BorderStyle=BorderStyle.None,FullRowSelect=true,ItemHeight=26,ShowLines=false};
    readonly TextBox search=new(){PlaceholderText="Search animations, mods, folders…",Dock=DockStyle.Top};
    readonly RichTextBox detail=TextPanel(),events=TextPanel(),diagnostics=TextPanel(),warnings=TextPanel();
    // Annotation sounds: SoundPlay.<EditorID> resolved through the loaded plugins and played as playback crosses them.
    readonly CheckBox playSounds=new(){Text="Sounds",Checked=false,AutoSize=true};
    readonly SoundPlayer soundPlayer=new();SoundLibrary? soundLibrary;
    double lastSoundAbsolute=double.NaN;CancellationTokenSource? soundSearch;
    // Results of the search through mod folders that are not loaded, by editor ID.
    Dictionary<string,List<string>> soundsElsewhere=new(StringComparer.OrdinalIgnoreCase);
    readonly ComboBox races=Combo(),sex=Combo(),slot=Combo(),armor=Combo(),effectSequence=Combo(),cameraSubject=Combo();
    readonly ListBox equipped=new WrappedListBox(){Height=120,Width=310,BorderStyle=BorderStyle.None};
    readonly Label status=new(){Dock=DockStyle.Bottom,Height=30,Padding=new Padding(12,5,0,0),Text="Open a Fallout 4 Data folder, a Mod Organizer 2 instance or a mod folder to begin."};
    readonly Label clipTitle=new(){AutoSize=true,Text="No animation selected",Padding=new Padding(8)};
    // Not AutoSize: an auto-sized label lays out its whole toolbar on every text change, 3.5 ms a frame during
    // playback. SetTimeText widens it when the text needs more room.
    readonly Label timeLabel=new(){AutoSize=false,Padding=new Padding(8),TextAlign=ContentAlignment.MiddleLeft};
    readonly CheckBox snapFrames=new(){Text="Snap to frame",AutoSize=true,Padding=new Padding(0,6,0,0)};
    // Animation queue: clips played one after another with a blend between them and their root motion carried through.
    readonly List<ClipEntry> queue=[];
    // Owner drawn so a drag can outline the clip being moved and mark where it will land.
    readonly ListBox queueList=new(){Dock=DockStyle.Fill,IntegralHeight=false,BorderStyle=BorderStyle.None,AllowDrop=true,HorizontalScrollbar=true,DrawMode=DrawMode.OwnerDrawFixed};
    readonly Panel queueBody=new(){Dock=DockStyle.Fill};
    Form? queueWindow;
    int queueDragFrom=-1;Point queueDragStart;
    // During a drag: the queued clip being moved (-1 for clips dragged in from the library) and the index the drop
    // inserts before (-1 when the pointer is outside the list).
    int queueDragging=-1,queueDropLine=-1;
    readonly NumericUpDown queueBlend=new(){Minimum=0,Maximum=2,Value=.3m,Increment=.05m,DecimalPlaces=2,Width=62};
    readonly Label queueNote=new(){AutoSize=true,Padding=new Padding(4,8,0,0)};
    TabControl? inspectorTabs;TabPage? queueTab,diagnosticsTab,warningsTab;
    bool QueuePlaying=>clip is {Segments:not null,Queued:true};
    readonly TimelineBar timeline=new(){Dock=DockStyle.Fill,Minimum=0,Maximum=10000,Margin=new Padding(4,2,4,2)};
    readonly NumericUpDown particleLod=new(){Minimum=0,Maximum=10,DecimalPlaces=3,Increment=.01m,Value=0,Width=100};
    readonly NumericUpDown particleBudget=new(){Minimum=0,Maximum=65535,Increment=500,Value=2000,Width=100};
    readonly NumericUpDown fps=new(){Minimum=1,Maximum=240,Value=30,Width=55};
    readonly NumericUpDown speed=new(){Minimum=.05m,Maximum=4,Value=1,Increment=.05m,DecimalPlaces=2,Width=62};
    readonly CheckBox loop=new(){Text="Loop",Checked=true,AutoSize=true},rootMotion=new(){Text="Root motion",Checked=true,AutoSize=true},effectToggle=new(){Text="Effects",Checked=true,AutoSize=true};
    readonly CheckBox followCamera=new(){Text="Follow scene",Checked=true,AutoSize=true};
    readonly CheckBox requireAlt=new(){Text="Require Alt for camera controls",Checked=true,AutoSize=true};
    readonly Label cameraHint=new(){Dock=DockStyle.Bottom,Height=26,TextAlign=ContentAlignment.MiddleCenter};
    readonly ViewerPreferences preferences;
    readonly bool verificationMode;
    readonly CheckBox gridFloor=new(){Text="Grid floor at origin",Checked=true,AutoSize=true};
    readonly CheckBox showWeapon=new(){Text="Show weapon",Checked=true,AutoSize=true};
    // Skeleton overlay: the tick box above the character drop-down, and a Bones window for names and the bone filter.
    readonly CheckBox showSkeleton=new(){Text="Show skeleton",AutoSize=true,Padding=new Padding(0,6,0,0)};
    readonly CheckBox showBoneNames=new(){Text="Show bone names",AutoSize=true};
    readonly TextBox boneSearch=new(){Width=300,PlaceholderText="Filter the list (all words must match)"};
    readonly CheckedListBox boneList=new(){Width=300,Height=360,CheckOnClick=true,IntegralHeight=false};
    readonly Label boneFilterNote=new(){AutoSize=true,MaximumSize=new Size(300,0)};
    Form? bonesWindow;bool fillingBones;Button? bonesButton;
    // Highlights the annotations that are active at the playback time in the Annotations tab.
    AnnotationHighlighter? annotationHighlight;AnnotationHighlighter Highlight=>annotationHighlight??=new(events);
    readonly ListBox sources=new WrappedListBox(){Dock=DockStyle.Bottom,Height=118,BorderStyle=BorderStyle.None,IntegralHeight=false};
    ContextMenuStrip? sceneMenu;ToolStripMenuItem? recentMenu;readonly RecentScenes recentScenes;
    readonly ToolTip sourceTip=new();string sourceTipText="";
    // Drives playback at 60 FPS. See FramePacer for why a WinForms timer could not.
    readonly FramePacer timer;
    readonly Stopwatch frameClock=Stopwatch.StartNew();
    double lastSample=-100;bool busyNow,selecting,scrubbing,previewingEffect,resumeAfterScrub;
    // True while a mount, a restore or a decode runs. Work the user asked for meanwhile (a library click, a queue
    // change) is remembered and run when it turns false, so the click is not lost.
    bool busy{get=>busyNow;set{busyNow=value;if(!value&&(queuePending||pendingClip!=null)&&IsHandleCreated&&!IsDisposed)BeginInvoke(RunPending);}}
    ClipEntry? pendingClip;
    void RunPending()
    {
        if(busy)return;
        // The clip clicked last, if its row is still the selected one.
        if(pendingClip is {} next){pendingClip=null;if(Equals(tree.SelectedNode?.Tag,next)&&!Equals(selected,next)){_=SelectClip(next);return;}}
        if(queuePending){queuePending=false;QueueChanged();}
    }
    readonly Scene scene;readonly Effects effects;
    ClipEntry? selected;AnimationClip? clip;string? pluginsFile;string? sceneFile;
    List<EffectCue> cues=[];readonly List<TimedReferenceEffect> referenceActions=[];int referenceTarget=1;readonly Dictionary<int,(System.Numerics.Vector3 Position,float Heading,bool Follow)> referenceTargets=[];readonly List<string> customModels=[];readonly List<string> effectOverlays=[];string? customSkeleton;
    readonly string settingsPath=Path.Combine(AppContext.BaseDirectory,"session.json");
    // Smoke and tool switches in dispatch order: the local data each needs, how many arguments must follow it, and its log beside the exe.
    // S a saved tool session, A the archive fixtures.
    static (string Switch,string Needs,int Arguments,string? Log)[] SmokeModes()=>[
        ("--dump-annotations","",0,null),("--track-bone","S",2,"track-bone.txt"),("--frames-capture","",3,null),("--clip-profile","S",2,null),("--view-capture","",3,null),("--playback-probe","S",1,null),("--mod-sweep","S",1,null),
        ("--sources-recent-smoke","",0,null),("--scene-save-smoke","",0,null),("--scene-dialog-smoke","",0,null),("--refraction-smoke","",0,null),("--archive-order-smoke",Environment.GetEnvironmentVariable("SSE_ARCHIVE_TEST_ROOT")==null?"A":"",0,"archive-order-render.txt"),
        ("--remote-cast-smoke","",0,null),("--camera-smoke","",0,null),("--fo4-character-smoke","",1,null),("--fo4-ui-smoke","",1,null),("--particle-smoke","",0,null)];
    // True when the requested mode cannot start. Missing data is a skip (exit code 0), too few arguments an error (exit code 2).
    // The reason goes to the mode's log, or to skipped.txt beside the exe when the mode has no fixed log.
    static bool SmokeBlocked(string[] args)
    {
        var mode=SmokeModes().FirstOrDefault(m=>args.Contains(m.Switch));if(mode.Switch==null)return false;
        int given=args.Skip(Array.IndexOf(args,mode.Switch)+1).Count(a=>!a.StartsWith("--"));
        string verification=Path.Combine(SelfTest.RepoRoot,"verification");
        var missing=mode.Needs.Select(need=>need switch{
            'S' when !File.Exists(ToolSessionPath())=>"a saved session at "+ToolSessionPath()+" (FO4_PREVIEW_SESSION_FILE names another)",
            'A' when !Directory.Exists(Path.Combine(verification,"archive-fixtures"))=>"the archive fixtures in "+Path.Combine(verification,"archive-fixtures"),
            _=>null}).Where(reason=>reason!=null).ToArray();
        string? message=given<mode.Arguments?$"FAILED: {mode.Switch} needs {mode.Arguments} argument{(mode.Arguments==1?"":"s")} after it and got {given}":missing.Length>0?$"SKIPPED: {mode.Switch} needs "+string.Join(" and ",missing):null;
        if(message==null)return false;
        string file=Path.Combine(AppContext.BaseDirectory,mode.Log??"skipped.txt");Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.WriteAllText(file,message+Environment.NewLine);
        Console.Error.WriteLine(message);Environment.ExitCode=message.StartsWith("SKIPPED")?0:2;return true;
    }
    static RichTextBox TextPanel()=>new(){Dock=DockStyle.Fill,ReadOnly=true,BorderStyle=BorderStyle.None,WordWrap=true,Font=new Font("Consolas",10)};
    // --background or FO4_PREVIEW_BACKGROUND=1. Set by Program before the window exists.
    // Background: off-screen, out of the taskbar, never activated. NoActivate: shown without taking the focus, which
    // every background run is, and an on-screen window can be.
    internal static bool Background,NoActivate;
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
    // The window that had the focus when the program started. The program that launches a process can make its first
    // window activate whatever the window asks for, so a no-activate start that ends up in front hands the focus back
    // here. It does so for the first activations only: after that the user has chosen the window.
    internal static IntPtr FocusBefore;int handBacks=3;readonly System.Diagnostics.Stopwatch sinceStart=System.Diagnostics.Stopwatch.StartNew();
    internal static IntPtr ForegroundNow()=>GetForegroundWindow();
    void HandFocusBack(){if(NoActivate&&handBacks>0&&sinceStart.ElapsedMilliseconds<4000&&FocusBefore!=IntPtr.Zero&&FocusBefore!=Handle&&IsWindow(FocusBefore)&&GetForegroundWindow()==Handle){handBacks--;SetForegroundWindow(FocusBefore);}}
    protected override void OnShown(EventArgs e){base.OnShown(e);LogFocus("shown");ActivationGuard.Release("when the window was shown");HandFocusBack();}
    // FO4_PREVIEW_FOCUS_LOG=<file> records when the window is shown and each time it is activated, so a test can tell
    // that a start left the focus alone without watching the desktop.
    bool firstPaintLogged;
    void LogFocus(string what){if(Environment.GetEnvironmentVariable("FO4_PREVIEW_FOCUS_LOG") is {Length:>0} file)try{File.AppendAllText(file,$"{sinceStart.ElapsedMilliseconds} ms {what}; background={Background}; no-activate={NoActivate}; active form={ReferenceEquals(ActiveForm,this)}; owned={Owner!=null}{Environment.NewLine}"+(what=="activated"&&Environment.GetEnvironmentVariable("FO4_PREVIEW_FOCUS_TRACE")=="1"?string.Join(Environment.NewLine,Environment.StackTrace.Split((char)10).Where(l=>l.Contains("FO4Preview")||l.Contains("FO4_Base")||l.Contains("System.Windows.Forms.Form.")||l.Contains("NativeWindow.Callback")).Take(14).Select(l=>"        "+l.Trim()))+Environment.NewLine:""));}catch(IOException){}catch(UnauthorizedAccessException){}}
    protected override bool ShowWithoutActivation=>NoActivate;
    // Background mode: WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, so the window can never come to the front.
    protected override CreateParams CreateParams{get{var p=base.CreateParams;if(Background)p.ExStyle|=0x08000000|0x00000080;return p;}}
    static ComboBox Combo()=>new SearchableComboBox{Width=310,DropDownHeight=330,IntegralHeight=false};
    public MainWindow(string[] args)
    {
        verificationMode=args.Any(a=>a.EndsWith("-smoke",StringComparison.Ordinal));
        try{preferences=verificationMode?new():ViewerPreferences.Load(ViewerPreferences.FilePath);}
        catch(Exception ex){preferences=new();if(!Background)MessageBox.Show("Could not restore viewer settings: "+ex.Message,"Viewer settings");}
        requireAlt.Checked=preferences.RequireAlt;viewport.RequireAlt=preferences.RequireAlt;
        recentScenes=new(Path.Combine(AppContext.BaseDirectory,args.Any(a=>a.EndsWith("-smoke",StringComparison.Ordinal))?"verification-recent-scenes.json":"recent-scenes.json"));
        if(args.Any(a=>a.StartsWith("--")&&a is not ("--data" or "--background" or "--no-activate" or "--show")))settingsPath=Path.Combine(AppContext.BaseDirectory,"verification-session.json");
        // Regression renders measure effect pixels against the bare background.
        if(settingsPath.EndsWith("verification-session.json"))gridFloor.Checked=false;
        if(Background){
            // Background mode: a real window with a live GL surface, parked off-screen, absent from the taskbar and
            // never activated, so test and tool runs do not cover or steal focus from whatever the user is doing.
            ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new(-32000,-32000);
        }
        // An on-screen start that must not take the focus: the window is owned by a form that is never shown. The
        // program that launches a process can make its first unowned window open activated whatever that window asks
        // for (the start-up show command), and an owned window is not subject to that. It keeps its taskbar button.
        if(NoActivate&&!Background)Owner=new Form{ShowInTaskbar=false};
        // The window and taskbar show the exe's own icon (app.ico, set as ApplicationIcon in the project file).
        try{if(Environment.ProcessPath is {} self)Icon=System.Drawing.Icon.ExtractAssociatedIcon(self);}catch(Exception){}
        Text="FO4 Animation Previewer "+Application.ProductVersion;Size=new(1580,1000);MinimumSize=new(1150,750);StartPosition=Background?FormStartPosition.Manual:FormStartPosition.CenterScreen;KeyPreview=true;
        scene=new(assets,viewport,records);viewport.FrameRequested=scene.Frame;effects=new(assets,records);BuildUi();SetTimeText("0.000 s");Theme(this);viewport.MaximumPresentationFps=120;
        scene.FollowScene=followCamera.Checked;scene.FramingSubject=(Scene.FrameSubject)cameraSubject.SelectedIndex;scene.ShowFloor=gridFloor.Checked;
        UpdateCameraHint();
        requireAlt.CheckedChanged+=(_,_)=>{viewport.RequireAlt=requireAlt.Checked;preferences.RequireAlt=requireAlt.Checked;UpdateCameraHint();SavePreferences();};
        FormClosing+=(_,_)=>SavePreferences();
        // Windows activates a window once while WinForms destroys its child windows one by one. A background run has
        // written its results by the time it closes, so it ends the process there and leaves the windows to the system,
        // which destroys them without activating any.
        FormClosed+=(_,_)=>{if(Background)Environment.Exit(Environment.ExitCode);};
        gridFloor.CheckedChanged+=(_,_)=>{scene.ShowFloor=gridFloor.Checked;if(!busy&&!selecting)SaveSession();};
        showWeapon.CheckedChanged+=(_,_)=>{scene.ShowWeapon=showWeapon.Checked;if(!busy&&!selecting)SaveSession();};
        showSkeleton.CheckedChanged+=(_,_)=>{scene.ShowSkeleton=showSkeleton.Checked;if(!busy&&!selecting)SaveSession();};
        showBoneNames.CheckedChanged+=(_,_)=>{scene.ShowBoneNames=showBoneNames.Checked;if(!busy&&!selecting)SaveSession();};
        boneSearch.TextChanged+=(_,_)=>FillBoneList();
        boneList.ItemCheck+=(_,e)=>{
            if(fillingBones||e.Index<0)return;string name=(string)boneList.Items[e.Index];
            if(e.NewValue==CheckState.Checked)scene.BoneFilter.Add(name);else scene.BoneFilter.Remove(name);
            BeginInvoke(()=>{UpdateBoneNote();scene.BoneFilterChanged();if(!busy&&!selecting)SaveSession();});
        };
        sources.DoubleClick+=(_,_)=>OpenSource();sources.ContextMenuStrip=SourcesMenu();
        sources.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Right){int i=sources.IndexFromPoint(e.Location);if(i>=0)sources.SelectedIndex=i;}};
        sources.MouseMove+=(_,e)=>{int i=sources.IndexFromPoint(e.Location);string text=i>=0&&sources.Items[i] is SourceEntry entry?entry.Path:"";if(text!=sourceTipText){sourceTipText=text;sourceTip.SetToolTip(sources,text);}};
        cameraSubject.SelectedIndexChanged+=(_,_)=>{scene.FramingSubject=(Scene.FrameSubject)Math.Max(0,cameraSubject.SelectedIndex);scene.Frame();if(!busy&&!selecting)SaveSession();};
        followCamera.CheckedChanged+=(_,_)=>{scene.FollowScene=followCamera.Checked;if(followCamera.Checked)scene.Frame();if(!busy&&!selecting)SaveSession();};
        // Orbiting, panning or zooming by hand leaves Follow camera ticked. With a clip the camera keeps travelling
        // with the actor root from the new view; an effect preview stops re-fitting until the scene is framed again.
        viewport.ManualCameraRequested=()=>scene.HoldFraming=true;
        effectSequence.SelectedIndexChanged+=(_,_)=>{if(!selecting)scene.SelectSequence(effectSequence.SelectedIndex<=0?null:effectSequence.SelectedItem?.ToString());};
        search.TextChanged+=(_,_)=>BuildTree();
        var treeMenu=new ContextMenuStrip();TreeNode? menuNode=null;
        treeMenu.Items.Add("Add to queue",null,(_,_)=>{if(menuNode!=null)AddToQueue(LibraryClips(menuNode));});
        tree.NodeMouseClick+=(_,e)=>{if(e.Button==MouseButtons.Right&&LibraryClips(e.Node).Length>0){menuNode=e.Node;var count=LibraryClips(e.Node).Length;treeMenu.Items[0].Text=count==1?"Add to queue":$"Add {count} clips to queue";treeMenu.Show(tree,e.Location);}};
        queueBlend.ValueChanged+=(_,_)=>{if(QueuePlaying){clip!.BlendTime=(double)queueBlend.Value;scene.SetTime(scene.Time);viewport.InvalidateRender();}if(!busy&&!selecting)SaveSession();};
        tree.AfterSelect+=async(_,e)=>{if(e.Node?.Tag is LibraryGroup group){if(group.Info.Length>0)detail.Text=group.Info;}else if(e.Node?.Tag is ClipEntry entry){if(busy)pendingClip=entry;else{pendingClip=null;await SelectClip(entry);}}};
        tree.AllowDrop=true;tree.DragEnter+=(_,e)=>e.Effect=e.Data?.GetDataPresent(DataFormats.FileDrop)==true?DragDropEffects.Copy:DragDropEffects.None;
        tree.DragDrop+=(_,e)=>{if(!busy && e.Data?.GetData(DataFormats.FileDrop) is string[] files)DropFiles(files);};
        races.SelectedIndexChanged+=(_,_)=>{if(!selecting){actorSkeleton=null;bareSkeleton=null;RebuildScene();}};
        sex.SelectedIndexChanged+=(_,_)=>{if(!selecting)RebuildScene();};
        slot.SelectedIndexChanged+=(_,_)=>PopulateArmor();
        loop.CheckedChanged+=(_,_)=>clock.Loop=loop.Checked;
        playSounds.CheckedChanged+=(_,_)=>{if(!playSounds.Checked)soundPlayer.StopAll();lastSoundAbsolute=double.NaN;if(!busy&&!selecting)SaveSession();};
        rootMotion.CheckedChanged+=(_,_)=>{scene.RootMotion=rootMotion.Checked;scene.ResetParticles();scene.SetTime(clock.Time);};
        effectToggle.CheckedChanged+=(_,_)=>{scene.ShowEffects=effectToggle.Checked;scene.SetTime(clock.Time);};
        speed.ValueChanged+=(_,_)=>clock.Speed=(double)speed.Value;
        timeline.MouseDown+=(_,_)=>BeginScrub();timeline.MouseUp+=(_,_)=>EndScrub();
        timeline.MouseCaptureChanged+=(_,_)=>{if(!timeline.Capture)EndScrub();};
        timeline.Scroll+=(_,_)=>ScrubTo(timeline.Value);
        fps.ValueChanged+=(_,_)=>{clock.SourceFps=(double)fps.Value;if(snapFrames.Checked&&!clock.Playing)SeekFrame(0);UpdateTimeLabel(scene.Time);};
        pairedPartner.CheckedChanged+=(_,_)=>{if(!busy&&!selecting&&selected!=null&&Fo4Paired.LooksPaired(Fo4Anim.GamePath(selected.Path)))_=SelectClip(selected,false);};
        snapFrames.CheckedChanged+=(_,_)=>{if(snapFrames.Checked&&!clock.Playing&&(clip!=null||previewingEffect))SeekFrame(0);UpdateTimeLabel(scene.Time);if(!busy&&!selecting)SaveSession();};
        timer=new(this,60);timer.Tick+=(_,_)=>TickPlayback();timer.Start();
        KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Space && ActiveControl is not TextBox and not RichTextBox and not ComboBox){TogglePlay();e.Handled=true;}};
        FormClosed+=(_,_)=>{timer.Stop();timer.Dispose();sceneMenu?.Dispose();scene.Dispose();viewport.Clean();};
        // Startup phases for FO4_PREVIEW_FOCUS_LOG traces (no cost without it).
        LogFocus("constructed");HandleCreated+=(_,_)=>LogFocus("form handle created");Load+=(_,_)=>LogFocus("load event");viewport.HandleCreated+=(_,_)=>LogFocus("viewport handle created");viewport.Paint+=(_,_)=>{if(!firstPaintLogged){firstPaintLogged=true;LogFocus("first viewport paint");}};
        Shown+=async(_,_)=>{
            try{await StartUp(args);}
            catch(Exception ex){
                ShowError(ex);
                // A tool run has nobody to read the status line. Without this the hidden window stays open for good.
                if(args.Any(a=>Program.Switches.Contains(a)&&a is not("--no-activate" or "--show" or "--background" or "--data"))){Console.Error.WriteLine(ex.Message);Environment.ExitCode=2;Close();}
            }
        };
    }
    static Button Button(string label,Action click){var b=new Button{Text=label,AutoSize=true,Height=32,FlatStyle=FlatStyle.Flat,Margin=new Padding(3),Padding=new Padding(8,2,8,2)};b.FlatAppearance.BorderSize=0;b.Click+=(_,_)=>click();return b;}
    static TabPage Tab(TabControl tabs,string label,Control body){
        var p=new TabPage(label){Padding=new Padding(8)};p.Controls.Add(body);
        var expand=Button("Expand / search…",()=>{var reader=CreateInspector(label,body.Text);reader.Show(tabs.FindForm());});
        expand.Dock=DockStyle.Top;expand.Height=30;p.Controls.Add(expand);tabs.TabPages.Add(p);return p;
    }
    static Form CreateInspector(string title,string text)
    {
        var reader=new Form{Text=title,Size=new(1100,780),MinimumSize=new(650,400),StartPosition=FormStartPosition.CenterParent};
        var content=TextPanel();content.Text=text;content.HideSelection=false;
        var bar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=46,Padding=new Padding(6),WrapContents=false};
        var query=new TextBox{Width=320,PlaceholderText="Find in this configuration…"};
        var result=new Label{AutoSize=true,Padding=new Padding(6)};
        void FindNext(){
            if(query.Text.Length==0)return;
            int start=content.SelectionStart+content.SelectionLength;
            int found=content.Find(query.Text,Math.Min(start,content.TextLength),RichTextBoxFinds.None);
            if(found<0)found=content.Find(query.Text,0,RichTextBoxFinds.None);
            result.Text=found<0?"No match":"";
            if(found>=0){content.Select(found,query.Text.Length);content.ScrollToCaret();}
        }
        query.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){FindNext();e.SuppressKeyPress=true;}};
        var wrap=new CheckBox{Text="Wrap lines",AutoSize=true,Checked=true};wrap.CheckedChanged+=(_,_)=>content.WordWrap=wrap.Checked;
        bar.Controls.AddRange([query,Button("Find next",FindNext),wrap,result]);reader.Controls.Add(content);reader.Controls.Add(bar);
        Theme(reader);return reader;
    }
    static void Theme(Control c){c.BackColor=Color.FromArgb(28,32,40);c.ForeColor=Color.FromArgb(218,224,235);if(c is Button)c.BackColor=Color.FromArgb(48,59,73);if(c is TextBox or RichTextBox or ComboBox or ListBox or TreeView)c.BackColor=Color.FromArgb(20,24,31);if(c is not RichTextBox)c.Font=new Font("Segoe UI",9);foreach(Control child in c.Controls)Theme(child);}
    void PresetMenu(){
        if(busy)return;
        if(sceneMenu==null){
            sceneMenu=new ContextMenuStrip();
            sceneMenu.Items.Add("Save scene...",null,(_,_)=>SavePreset());
            sceneMenu.Items.Add("Load scene...",null,async(_,_)=>await LoadPreset());
            recentMenu=new ToolStripMenuItem("Recent");sceneMenu.Items.Add(recentMenu);
        }
        RefreshRecentMenu();
        // Closed runs before the item's Click. Keep handlers alive until the window closes.
        sceneMenu.Show(Cursor.Position);
    }
    void RefreshRecentMenu(){
        if(recentMenu==null)return;
        foreach(ToolStripItem old in recentMenu.DropDownItems.Cast<ToolStripItem>().ToArray())old.Dispose();recentMenu.DropDownItems.Clear();
        if(recentScenes.Entries.Count==0){recentMenu.DropDownItems.Add(new ToolStripMenuItem("No recent scenes"){Enabled=false});return;}
        foreach(string path in recentScenes.Entries){
            string label=Path.GetFileName(path)+" · "+Path.GetDirectoryName(path)+(File.Exists(path)?"":" (missing)");
            var item=new ToolStripMenuItem(label){ToolTipText=path,Tag=path};
            item.Click+=async(_,_)=>{string? file=File.Exists(path)?path:QueryMissingScenePath(path,false);if(!string.IsNullOrEmpty(file))await RestoreFile(file);};
            recentMenu.DropDownItems.Add(item);
        }
    }
    void RememberScene(string path){try{recentScenes.Remember(path);}catch(Exception ex){assets.Diagnostics.Add("Could not save recent scenes: "+ex.Message);UpdateDiagnostics();}}
    async Task SourcesRecentSmoke(){
        var log=new List<string>();string folder=Path.Combine(AppContext.BaseDirectory,"recent-source-tests",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        void Check(bool ok,string text){log.Add((ok?"PASS ":"FAIL ")+text);if(!ok)throw new InvalidDataException(text);}
        try{
            var history=new RecentScenes(Path.Combine(folder,"history.json"));
            for(int i=0;i<15;i++)history.Remember(Path.Combine(folder,$"Scene {i}.fo4scene.json"));
            Check(history.Entries.Count==12&&history.Entries[0].EndsWith("Scene 14.fo4scene.json"),"Recent scenes are newest-first and capped at twelve");
            history.Remember(history.Entries[4].ToUpperInvariant());
            var restoredHistory=new RecentScenes(Path.Combine(folder,"history.json"));
            Check(restoredHistory.Entries.Count==12&&restoredHistory.Entries[0].EndsWith("SCENE 10.FO4SCENE.JSON"),"Reopening moves an existing scene to the top without case-sensitive duplicates; history survives restart");
            string first=Path.Combine(folder,"First.fo4scene.json"),second=Path.Combine(folder,"Second.fo4scene.json");
            speed.Value=.65m;WriteScene(first);speed.Value=1.25m;WriteScene(second);
            PresetMenu();Check(recentMenu!.DropDownItems.Count>=2,"Scenes menu contains the Recent submenu");
            var entry=recentMenu.DropDownItems.Cast<ToolStripMenuItem>().Single(item=>(string?)item.Tag==first);
            entry.PerformClick();for(int i=0;i<100&&(busy||sceneFile!=first);i++)await Task.Delay(50);
            Check(sceneFile==first&&speed.Value==.65m&&!busy,"Clicking a recent scene loads it through the normal scene loader");
            Check(recentScenes.Entries[0]==first,"A successfully loaded recent scene moves to the top");
            sources.Items.Clear();
            for(int i=0;i<24;i++)sources.Items.Add(new SourceEntry($"{i+1} · Mod folder · Long mod name with armor, animation and particle assets number {i+1} · 1,234 loose files · 2 BA2",Path.Combine(folder,$"Mod {i}"),true));
            var outer=(SplitContainer)sources.Parent!.Parent!.Parent!.Parent!;
            foreach(int width in new[]{330,560,330}){
                outer.SplitterDistance=width;await Task.Delay(100);((WrappedListBox)sources).Reflow();
                Check(Enumerable.Range(0,sources.Items.Count).All(i=>sources.GetItemHeight(i)>=((WrappedListBox)sources).RequiredHeight(i)),"All source rows fit wrapped text at panel width "+width);
                Check(sources.GetItemHeight(0)>sources.Font.Height+8,"Long source rows receive multiple lines at panel width "+width);
            }
            sources.TopIndex=sources.Items.Count-1;await Task.Delay(100);
            Check(sources.GetItemRectangle(sources.Items.Count-1).IntersectsWith(sources.ClientRectangle),"Scrolling can reach the final source without compressing earlier rows");
            tree.Nodes.Clear();var dar=tree.Nodes.Add("OAR · 75");dar.Nodes.Add("Example animation pack");dar.Expand();var vanilla=tree.Nodes.Add("Vanilla / loose · 5,938");vanilla.Nodes.Add("Mounted Data");vanilla.Expand();tree.Nodes.Add("A deliberately long folder name that should remain on a single compact row and end with an ellipsis");
            foreach(int width in new[]{330,560,330}){outer.SplitterDistance=width;await Task.Delay(80);Check(tree.ItemHeight<=tree.Font.Height+6,"Animation folders stay single-line at panel width "+width);}
            using(var libraryImage=new Bitmap(tree.Width,tree.Height)){tree.DrawToBitmap(libraryImage,tree.ClientRectangle);libraryImage.Save(Path.Combine(AppContext.BaseDirectory,"compact-animation-library.png"));}
            sources.TopIndex=0;
            using(var image=new Bitmap(sources.Width,sources.Height)){sources.DrawToBitmap(image,sources.ClientRectangle);image.Save(Path.Combine(AppContext.BaseDirectory,"loaded-sources-wrapped.png"));}
            var splitter=(SplitContainer)sources.Parent!.Parent!;int before=sources.Height;splitter.SplitterDistance-=90;await Task.Delay(100);
            Check(sources.Height>before,"Dragging the library/source divider makes the source area taller");
            using(var image=new Bitmap(sources.Width,sources.Height)){sources.DrawToBitmap(image,sources.ClientRectangle);image.Save(Path.Combine(AppContext.BaseDirectory,"loaded-sources-expanded.png"));}
        }catch(Exception ex){log.Add("FAILED: "+ex);Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"sources-recent-tests.txt"),log);}finally{Close();}}
    }
    async Task SceneSaveSmoke(){
        var log=new List<string>();string folder=Path.Combine(AppContext.BaseDirectory,"scene-save-verification",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        void Check(bool passed,string message){log.Add((passed?"PASS ":"FAIL ")+message);if(!passed)throw new InvalidDataException(message);}
        try{
            string file=Path.Combine(folder,"Scène d'essai ü.fo4scene.json");
            speed.Value=.75m;fps.Value=24;WriteScene(file);
            var first=JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(file))!;
            Check(first.Speed==.75&&first.Fps==24,"New scene saves current settings to a path containing spaces and Unicode");
            string original=File.ReadAllText(file);
            using(var dialog=CreateSceneSaveDialog())Check(dialog.FileName==file&&dialog.OverwritePrompt&&dialog.AddExtension&&dialog.DefaultExt=="fo4scene.json","Save browser remembers current scene, adds the scene extension and requires overwrite confirmation");
            PresetMenu();await Task.Delay(100);
            Check(SceneDialogProbe.ClickAndCancel(this,sceneMenu!.Items[0],"Save preview scene")&&File.ReadAllText(file)==original,"Cancelling the real Save browser leaves the existing scene byte-for-byte unchanged");
            speed.Value=1.5m;fps.Value=60;loop.Checked=false;
            PresetMenu();await Task.Delay(100);
            Check(SceneDialogProbe.SaveAndAnswerOverwrite(this,sceneMenu!.Items[0],false)&&File.ReadAllText(file)==original,"Declining the actual overwrite confirmation preserves the existing scene");
            PresetMenu();await Task.Delay(100);
            Check(SceneDialogProbe.SaveAndAnswerOverwrite(this,sceneMenu!.Items[0],true),"Accepting the actual overwrite confirmation completes Save");
            var second=JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(file))!;
            Check(second.Speed==1.5&&second.Fps==60&&!second.Loop&&File.ReadAllText(file)!=original,"Overwrite replaces the complete scene with edited settings");
            string overwritten=File.ReadAllText(file);
            bool rejected=false;using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                try{SceneFile.Save(file,"replacement that must not be committed");}catch(IOException){rejected=true;}
            }
            Check(rejected&&File.ReadAllText(file)==overwritten,"Failed overwrite of a locked file preserves the previous scene");
            Check(!Directory.EnumerateFiles(folder,"*.tmp").Any(),"Failed and successful saves leave no temporary files");
            ResetPreview(false);await RestoreFile(file);
            Check(speed.Value==1.5m&&fps.Value==60&&!loop.Checked&&sceneFile==file,"Overwritten scene reloads edited settings and keeps its save destination");
            string secondFile=Path.Combine(folder,"copy.fo4scene.json");sceneFile=secondFile;
            PresetMenu();await Task.Delay(100);
            Check(!SceneDialogProbe.SaveAndAnswerOverwrite(this,sceneMenu!.Items[0],true),"New-file Save completes through the actual browser without an overwrite prompt");
            Check(File.Exists(secondFile)&&File.ReadAllText(file)==overwritten&&sceneFile==secondFile,"Saving to a new filename preserves the original scene");
        }catch(Exception ex){log.Add("FAILED: "+ex);Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"scene-save-tests.txt"),log);}finally{Close();}}
    }
    async Task SceneDialogSmoke(){
        var results=new List<string>();
        try{
            for(int i=0;i<4;i++){
                PresetMenu();await Task.Delay(100);
                bool closed=false;ToolStripDropDownClosedEventHandler handler=(_,_)=>closed=true;sceneMenu!.Closed+=handler;
                bool opened=SceneDialogProbe.ClickAndCancel(this,sceneMenu.Items[i%2],i%2==0?"Save preview scene":"Load preview scene");
                sceneMenu.Closed-=handler;
                if(!opened||!closed||sceneMenu.IsDisposed)throw new InvalidOperationException($"Dialog {i}: opened={opened}, menu closed={closed}, disposed={sceneMenu.IsDisposed}");
                results.Add("PASS "+(i%2==0?"Save":"Load")+" scene opens its owned file browser and cancels; menu remains reusable");
            }
        }catch(Exception ex){results.Add("FAILED: "+ex);Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"scene-dialog-tests.txt"),results);}finally{Close();}}
    }
    SaveFileDialog CreateSceneSaveDialog(string? suggestion=null)=>new(){Title="Save preview scene",Filter="Preview scene (*.fo4scene.json)|*.fo4scene.json",FileName=suggestion??sceneFile??"Scene.fo4scene.json",DefaultExt="fo4scene.json",AddExtension=true,OverwritePrompt=true,CheckPathExists=true,RestoreDirectory=true};
    void SavePreset(){
        if(busy)return;
        using var dialog=CreateSceneSaveDialog();
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        try{WriteScene(dialog.FileName);status.Text="Scene saved: "+Path.GetFileName(dialog.FileName);}catch(Exception ex){ShowError(ex);}
    }
    void WriteScene(string path){
        SceneFile.Save(path,JsonSerializer.Serialize(CaptureSettings(),new JsonSerializerOptions{WriteIndented=true}));
        sceneFile=Path.GetFullPath(path);RememberScene(sceneFile);
    }
    async Task LoadPreset(){
        if(busy)return;using var dialog=new OpenFileDialog{Title="Load preview scene",InitialDirectory=Path.Combine(AppContext.BaseDirectory,"Scenes"),Filter="Preview scenes (*.json)|*.json"};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;await RestoreFile(dialog.FileName);
    }
    async Task Restore()=>await RestoreFile(settingsPath);
    async Task RestoreFile(string path){
        if(busy||!File.Exists(path))return;
        try{var settings=JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(path));if(settings?.Roots==null)throw new InvalidDataException("Scene has no source folder list.");var repaired=RepairScenePaths(settings,QueryMissingScenePath);if(repaired!=null){await ApplySettings(repaired);sceneFile=Path.GetFullPath(path).Equals(Path.GetFullPath(settingsPath),StringComparison.OrdinalIgnoreCase)?null:Path.GetFullPath(path);if(sceneFile!=null)RememberScene(sceneFile);}}
        catch(Exception ex){ShowError(ex);}
    }
    // null means cancel the whole load; an empty replacement explicitly skips this reference.
    string? QueryMissingScenePath(string path,bool folder){
        // A background run has nobody to answer, and a dialog would take the focus: skip the reference and say so.
        if(Background){string note=$"Scene references a missing {(folder?"folder":"file")}, skipped: {path}";assets.Diagnostics.Add(note);Console.Error.WriteLine(note);File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"previewer.log"),DateTime.Now+" "+note+"\n");return "";}
        var choice=MessageBox.Show(this,$"This scene references a missing {(folder?"folder":"file")}:\n\n{path}\n\nYes: locate a replacement\nNo: skip this reference\nCancel: keep the current scene", "Missing scene path",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
        if(choice==DialogResult.Cancel)return null;if(choice==DialogResult.No)return "";
        if(folder){using var picker=new FolderBrowserDialog{Description="Locate replacement for "+path};return picker.ShowDialog(this)==DialogResult.OK?picker.SelectedPath:null;}
        using var file=new OpenFileDialog{Title="Locate replacement for "+Path.GetFileName(path),Filter="All files|*.*"};return file.ShowDialog(this)==DialogResult.OK?file.FileName:null;
    }
    static SessionSettings? RepairScenePaths(SessionSettings settings,Func<string,bool,string?> query){
        var replacements=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);bool cancelled=false;
        string? Resolve(string? path,bool folder=false){
            if(string.IsNullOrWhiteSpace(path))return path;
            if(replacements.TryGetValue(path,out var cached))return cached.Length==0?null:cached;
            string candidate=path;
            foreach(var pair in replacements.OrderByDescending(p=>p.Key.Length)){
                string prefix=pair.Key.TrimEnd('\\','/')+Path.DirectorySeparatorChar;
                if(path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&pair.Value.Length>0){candidate=Path.Combine(pair.Value,path[prefix.Length..]);break;}
            }
            if(folder?Directory.Exists(candidate):File.Exists(candidate)){replacements[path]=candidate;return candidate;}
            string? answer=query(candidate,folder);if(answer==null){cancelled=true;return null;}
            replacements[path]=answer;return answer.Length==0?null:answer;
        }
        var roots=new List<string>();foreach(string root in settings.Roots){var value=Mo2Instance.IsInstance(root.Split('|')[0])?root:Resolve(root,true);if(cancelled)return null;if(value!=null&&!roots.Contains(value,StringComparer.OrdinalIgnoreCase))roots.Add(value);}
        string? plugins=Resolve(settings.Plugins);if(cancelled)return null;
        var dropped=new List<string>();foreach(string path in settings.Dropped??[]){var value=Resolve(path);if(cancelled)return null;if(value!=null)dropped.Add(value);}
        var models=new List<string>();foreach(string path in settings.Models??[]){var value=Path.IsPathRooted(path)?Resolve(path):path;if(cancelled)return null;if(value!=null)models.Add(value);}
        var overlays=new List<string>();foreach(string path in settings.EffectOverlays??[]){var value=Path.IsPathRooted(path)?Resolve(path):path;if(cancelled)return null;if(value!=null)overlays.Add(value);}
        string? skeleton=settings.Skeleton;if(skeleton!=null&&Path.IsPathRooted(skeleton))skeleton=Resolve(skeleton);if(cancelled)return null;
        string? animation=settings.Clip;if(animation!=null&&Path.IsPathRooted(animation))animation=Resolve(animation);if(cancelled)return null;
        if(animation!=null&&Path.IsPathRooted(animation)&&!dropped.Contains(animation,StringComparer.OrdinalIgnoreCase))dropped.Add(animation);
        var queued=new List<string>();foreach(string path in settings.Queue??[]){var value=Path.IsPathRooted(path)?Resolve(path):path;if(cancelled)return null;if(value==null)continue;queued.Add(value);if(Path.IsPathRooted(value)&&!dropped.Contains(value,StringComparer.OrdinalIgnoreCase))dropped.Add(value);}
        return settings with {Roots=roots.ToArray(),Plugins=plugins,Dropped=dropped.ToArray(),Models=models.ToArray(),EffectOverlays=overlays.ToArray(),Skeleton=skeleton,Clip=animation,Queue=queued.ToArray()};
    }
    void RefreshQueue()
    {
        int index=queueList.SelectedIndex;queueList.Items.Clear();
        var segments=clip?.Segments;bool live=segments!=null&&segments.Count==queue.Count;
        string Line(int i){
            if(!live)return $"{i+1} · {queue[i].Name}";
            var seg=segments![i];var travel=seg.Clip.Motion(seg.HandOver);
            string motion=seg.Clip.Translation.Count+seg.Clip.Rotation.Count==0?"no root motion":$"moves {travel.Position.Length():0} units"+(Math.Abs(travel.Yaw)>.001?$", turns {travel.Yaw*180/Math.PI:0}°":"");
            return $"{i+1} · {queue[i].Name} · {seg.Start:0.000} to {seg.Start+seg.Length:0.000} s · {motion}";
        }
        for(int i=0;i<queue.Count;i++)queueList.Items.Add(Line(i));
        // An owner-drawn list does not measure its items, so the horizontal scroll range is set here.
        queueList.ItemHeight=queueList.Font.Height+8;
        queueList.HorizontalExtent=queueList.Items.Cast<string>().Select((t,i)=>TextRenderer.MeasureText(t,queueList.Font).Width+16).DefaultIfEmpty(0).Max();
        if(queue.Count>0)queueList.SelectedIndex=Math.Clamp(index,0,queue.Count-1);
        if(queueTab!=null)queueTab.Text=queue.Count==0?"Queue":$"Queue · {queue.Count}";
        queueNote.Text=queue.Count==0?"Drag clips here from the library (Ctrl or Shift+click to pick several, or drag a folder), right-click them, or select and press Add.":(QueuePlaying?$"Playing {queue.Count} clip(s) in this order. Double-click one to jump to it.":$"{queue.Count} clip(s) queued, top plays first.")+" Drag to reorder.";
    }
    sealed record QueueDrag(int From);
    // Coming back to the window (after a re-export) redraws the queue, so changed window annotations show at once.
    protected override void OnActivated(EventArgs e){base.OnActivated(e);queueList.Invalidate();LogFocus("activated");HandFocusBack();}
    void SetQueueDragState(int dragging,int dropLine)
    {
        if(dragging==queueDragging&&dropLine==queueDropLine)return;
        queueDragging=dragging;queueDropLine=dropLine;queueList.Invalidate();
    }
    // One queue row: the normal text and selection, a white outline on the clip being dragged, and a white insertion
    // line on the boundary the drop will insert at (drawn half in the row above and half in the row below).
    void DrawQueueItem(Graphics g,Rectangle bounds,int index,bool selected)
    {
        var back=selected?SystemColors.Highlight:queueList.BackColor;
        using(var fill=new SolidBrush(back))g.FillRectangle(fill,bounds);
        var text=new Rectangle(bounds.Left+6,bounds.Top,Math.Max(bounds.Width,queueList.HorizontalExtent)-6,bounds.Height);
        TextRenderer.DrawText(g,queueList.Items[index] as string??"",queueList.Font,text,selected?SystemColors.HighlightText:queueList.ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);
        int right=Math.Max(bounds.Right,queueList.ClientSize.Width);
        if(index==queueDragging)using(var outline=new Pen(Color.White,1)){g.DrawRectangle(outline,bounds.Left+1,bounds.Top+1,right-bounds.Left-3,bounds.Height-3);}
        if(queueDropLine<0)return;
        int count=queueList.Items.Count;
        bool above=index==queueDropLine,below=index==queueDropLine-1;
        if(!above&&!below)return;
        using var line=new SolidBrush(Color.White);
        if(above){g.FillRectangle(line,bounds.Left,bounds.Top,right-bounds.Left,2);g.FillRectangle(line,bounds.Left,bounds.Top,3,6);}
        if(below){int y=bounds.Bottom-(index==count-1?3:2);g.FillRectangle(line,bounds.Left,y,right-bounds.Left,index==count-1?3:2);g.FillRectangle(line,bounds.Left,bounds.Bottom-6,3,6);}
    }
    // Index a drop at this screen point inserts before; below the last item appends.
    int QueueDropIndex(int screenX,int screenY)
    {
        var point=queueList.PointToClient(new Point(screenX,screenY));int index=queueList.IndexFromPoint(point);
        if(index<0)return queue.Count;
        var bounds=queueList.GetItemRectangle(index);return point.Y>bounds.Top+bounds.Height/2?index+1:index;
    }
    // Moves a queued clip so it plays before whatever is at `before` now (queue.Count moves it to the end).
    void MoveQueueItem(int from,int before)
    {
        if(from<0||from>=queue.Count)return;
        before=Math.Clamp(before,0,queue.Count);var item=queue[from];queue.RemoveAt(from);if(before>from)before--;
        queue.Insert(before,item);RefreshQueue();queueList.SelectedIndex=before;QueueChanged();
    }
    void InsertIntoQueue(IReadOnlyList<ClipEntry> entries,int before)
    {
        if(entries.Count==0)return;
        before=Math.Clamp(before,0,queue.Count);queue.InsertRange(before,entries.Select(e=>e with{}));RefreshQueue();queueList.SelectedIndex=before+entries.Count-1;QueueChanged();
    }
    // The queue in its own window, beside the viewport; closing it returns the list to the Queue tab.
    void ToggleQueueWindow()
    {
        if(queueWindow!=null){queueWindow.Close();return;}
        queueWindow=new Form{Text="Animation queue",Size=new Size(760,520),MinimumSize=new Size(460,300),StartPosition=FormStartPosition.Manual,ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.SizableToolWindow,BackColor=BackColor,ForeColor=ForeColor,Padding=new Padding(8)};
        var screen=Screen.FromControl(this).WorkingArea;
        queueWindow.Location=new Point(Math.Clamp(Right-queueWindow.Width-40,screen.Left,screen.Right-queueWindow.Width),Math.Clamp(Top+120,screen.Top,screen.Bottom-queueWindow.Height));
        queueTab!.Controls.Remove(queueBody);queueWindow.Controls.Add(queueBody);
        queueTab.Controls.Add(queueBackLabel??=new Label{Text="The queue is open in its own window. Close that window to bring it back here.",AutoSize=true,Padding=new Padding(6)});
        queueWindowButton!.Text="Dock back in tab";
        queueWindow.FormClosed+=(_,_)=>{queueWindow=null;queueWindowButton.Text="Open in window";queueTab.Controls.Remove(queueBackLabel);queueTab.Controls.Add(queueBody);};
        queueWindow.Show(this);
    }
    Label? queueBackLabel;Button? queueWindowButton;
    void AddToQueue(ClipEntry entry)=>AddToQueue([entry]);
    void AddToQueue(IReadOnlyList<ClipEntry> entries)
    {
        if(entries.Count==0)return;
        queue.AddRange(entries.Select(e=>e with{}));RefreshQueue();queueList.SelectedIndex=queue.Count-1;
        if(queueWindow==null&&inspectorTabs!=null&&queueTab!=null)inspectorTabs.SelectedTab=queueTab;
        QueueChanged();
    }
    void EditQueue(Action<int> edit,int move)
    {
        int index=queueList.SelectedIndex;if(index<0||index>=queue.Count)return;
        edit(index);RefreshQueue();if(queue.Count>0)queueList.SelectedIndex=Math.Clamp(index+move,0,queue.Count-1);
        QueueChanged();
    }
    // A change to a queue that is playing rebuilds it and keeps the playhead where it was.
    // Set when the queue changes during a rebuild; the rebuild then runs once more with the latest list.
    bool queuePending;
    async void QueueChanged()
    {
        queueList.Invalidate();
        if(selecting)return;
        if(busy){queuePending=true;return;}
        if(QueuePlaying&&queue.Count>0){double at=clock.Time;bool playing=clock.Playing;await PlayQueue();clock.Seek(Math.Min(at,clock.Duration));scene.SetTime(clock.Time);if(!playing)clock.Pause();}
        SaveSession();
    }
    // The skeleton NIF the race record names for that sex: the ANAM after the MNAM (male) or FNAM (female) marker at the
    // top of the record, before the NAM1 body and NAM0 head blocks reuse those markers. A race without a female
    // skeleton uses the male one, as the game does. Null when the record names none.
    internal static string? DeclaredSkeleton(GameRecord? race,bool female)
    {
        if(race==null)return null;
        string? male=null,femaleSkeleton=null;int gender=-1;
        foreach(var f in race.Fields){
            if(f.Tag is "NAM0" or "NAM1")break;
            if(f.Tag=="MNAM")gender=0;else if(f.Tag=="FNAM")gender=1;
            else if(f.Tag=="ANAM"&&f.Text.EndsWith(".nif",StringComparison.OrdinalIgnoreCase)){string path=@"meshes\"+Assets.Normalize(f.Text);if(gender==0)male??=path;else if(gender==1)femaleSkeleton??=path;}
        }
        return female?femaleSkeleton??male:male;
    }
    // The actor project a race animates in: the folder of its behavior graph (the MODL after MNAM or FNAM in the
    // NAM3 block), meshes\actors\character\ for DefaultMale.hkx, meshes\actors\werewolfbeast\ for
    // WerewolfBeastProject.hkx. This, not where the skeleton NIF sits, decides which clips the race plays: a
    // follower race with its own skeleton under meshes\SC\... still runs the character behavior and its clips.
    internal static string? RaceBehaviorProject(GameRecord? race,bool female)
    {
        if(race==null)return null;
        string? male=null,femaleGraph=null;int gender=-1;bool behavior=false;
        foreach(var f in race.Fields){
            if(f.Tag=="NAM3"){behavior=true;gender=-1;continue;}
            if(!behavior)continue;
            if(f.Tag is "NAM4" or "NAM5" or "NAM0" or "NAM1")break;
            if(f.Tag=="MNAM")gender=0;else if(f.Tag=="FNAM")gender=1;
            else if(f.Tag=="MODL"&&f.Text.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)){
                string folder=Path.GetDirectoryName(@"meshes\"+Assets.Normalize(f.Text))!+@"\";
                if(gender==0)male??=folder;else if(gender==1)femaleGraph??=folder;
            }
        }
        return female?femaleGraph??male:male;
    }
    // The actor project a clip belongs to, the folder before its "animations" folder: meshes\actors\werewolfbeast\
    // for a deathclaw clip, OAR folders included. Null for clips outside meshes\actors.
    internal static string? ClipProject(string path)
    {
        path=Assets.Normalize(path);int i=path.IndexOf(@"\animations\",StringComparison.OrdinalIgnoreCase);
        return i>0&&path.StartsWith(@"meshes\actors\",StringComparison.OrdinalIgnoreCase)?path[..(i+1)]:null;
    }
    void ChooseAnimation(){if(busy)return;using var d=new OpenFileDialog{Filter="Havok animations|*.hkx",Multiselect=true};if(d.ShowDialog()==DialogResult.OK)DropFiles(d.FileNames);}
    void DropFiles(string[] files){if(busy)return;ClipEntry? last=null;foreach(var file in files)try{if(Directory.Exists(file))foreach(var f in Directory.EnumerateFiles(file,"*",SearchOption.AllDirectories).Where(f=>f.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)))last=assets.Drop(f);else last=assets.Drop(file);}catch(Exception ex){ShowError(ex);}BuildTree();try{SaveSession();}catch(Exception ex){ShowError(ex);}if(last!=null)_=SelectClip(last);}
    void ChooseMesh(){using var d=new OpenFileDialog{Filter="NIF meshes|*.nif",Multiselect=true};if(d.ShowDialog()==DialogResult.OK){customModels.AddRange(d.FileNames);RebuildScene();}}
    void ChooseEffectOverlay(){using var d=new OpenFileDialog{Filter="Effect NIF meshes|*.nif",Multiselect=true};if(d.ShowDialog()==DialogResult.OK){foreach(var path in d.FileNames)if(!effectOverlays.Contains(path,StringComparer.OrdinalIgnoreCase))effectOverlays.Add(path);RebuildScene();}}
    static string? EffectDataRoot(string path)
    {
        for(var directory=Directory.GetParent(Path.GetFullPath(path));directory!=null;directory=directory.Parent)
            if(Directory.Exists(Path.Combine(directory.FullName,"meshes"))&&Directory.Exists(Path.Combine(directory.FullName,"textures")))return directory.FullName;
        return null;
    }
    async Task EnsureEffectDataRoot(string path)
    {
        var root=EffectDataRoot(path);
        if(root!=null&&!assets.Folders.Any(x=>Path.GetFullPath(x).Equals(root,StringComparison.OrdinalIgnoreCase)))await Mount(root,assets.Roots.Count>0);
    }
    async Task ChooseParticle()
    {
        using var d=new OpenFileDialog{Filter="Effect NIF|*.nif"};
        if(d.ShowDialog()!=DialogResult.OK)return;
        await EnsureEffectDataRoot(d.FileName);
        // No time limit of its own: the NIF's controllers decide when its meshes and emitters stop.
        PreviewParticle(d.FileName,double.PositiveInfinity);
    }
    void ChooseImpactEffect()
    {
        var entries=ImpactEffects.Catalog(records,assets);
        if(entries.Length==0){status.Text="No impact or explosion records loaded.";return;}
        bool playing=clock.Playing;clock.Pause();ImpactEffectEntry? chosen=null;
        using var dialog=new Form{Text="Impacts and explosions",Size=new(900,680),MinimumSize=new(650,480),StartPosition=FormStartPosition.CenterParent};
        var search=new TextBox{Dock=DockStyle.Top,PlaceholderText="Search effect, plugin, material or projectile..."};
        var list=new ListBox{Dock=DockStyle.Top,Height=220};
        var info=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both};
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=48};
        var preview=Button("Preview mesh",()=>{chosen=list.SelectedItem as ImpactEffectEntry;dialog.Close();});
        void Select(){var entry=list.SelectedItem as ImpactEffectEntry;info.Text=entry?.Details??"No matches.";preview.Enabled=entry!=null&&entry.Model.Length>0&&assets.Exists(entry.Model);}
        void Filter(){list.Items.Clear();list.Items.AddRange(entries.Where(e=>e.Details.Contains(search.Text,StringComparison.OrdinalIgnoreCase)).Cast<object>().ToArray());if(list.Items.Count>0)list.SelectedIndex=0;Select();}
        list.SelectedIndexChanged+=(_,_)=>Select();search.TextChanged+=(_,_)=>Filter();
        buttons.Controls.Add(preview);buttons.Controls.Add(Button("Close",()=>dialog.Close()));
        dialog.Controls.Add(info);dialog.Controls.Add(list);dialog.Controls.Add(search);dialog.Controls.Add(buttons);Filter();Theme(dialog);dialog.ShowDialog(this);
        if(chosen!=null){PreviewParticle(chosen.Model,chosen.Duration);detail.Text=chosen.Details;status.Text="Impact/explosion mesh: "+chosen.Record.EditorId;}
        else if(playing)clock.Play();
    }
    void ChooseReferenceEffect()
    {
        var entries=ReferenceEffects.Catalog(records,assets);
        if(entries.Length==0){status.Text="No reference-effect records are loaded. Load a plugin containing visual effects.";return;}
        bool wasPlaying=clock.Playing;clock.Pause();ReferenceEffectEntry? chosen=null;int action=0;
        using var dialog=new Form{Text="Plugin visual effects",Size=new(900,720),MinimumSize=new(820,650),StartPosition=FormStartPosition.CenterParent};
        var search=new TextBox{Dock=DockStyle.Top,PlaceholderText="Search effect, plugin, form ID or mesh…"};
        var list=new ListBox{Dock=DockStyle.Fill};
        var info=new TextBox{Dock=DockStyle.Bottom,Height=220,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical};
        var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=48};
        var targetPanel=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=92,Padding=new(6),AutoScroll=true};
        var target=new NumericUpDown{Minimum=1,Maximum=8,Value=referenceTarget,Width=48};
        NumericUpDown Coordinate()=>new(){Minimum=-100000,Maximum=100000,DecimalPlaces=1,Increment=10,Width=86};
        var px=Coordinate();var py=Coordinate();var pz=Coordinate();
        var heading=new NumericUpDown{Minimum=-360,Maximum=360,DecimalPlaces=1,Increment=15,Width=70};
        var follow=new CheckBox{Text="Follow character root motion",AutoSize=true};
        void LoadTarget(){var value=referenceTargets.GetValueOrDefault((int)target.Value);follow.Checked=value.Follow;px.Value=(decimal)value.Position.X;py.Value=(decimal)value.Position.Y;pz.Value=(decimal)value.Position.Z;heading.Value=Math.Clamp((decimal)(value.Heading*180/MathF.PI),heading.Minimum,heading.Maximum);}
        void SaveTarget(){referenceTargets[referenceTarget]=(new((float)px.Value,(float)py.Value,(float)pz.Value),(float)heading.Value*MathF.PI/180,follow.Checked);}
        target.ValueChanged+=(_,_)=>{SaveTarget();referenceTarget=(int)target.Value;LoadTarget();};LoadTarget();
        foreach(var pair in new (string Name,Control Control)[]{("Target",target),("X",px),("Y",py),("Z (up)",pz),("Yaw °",heading)}){
            targetPanel.Controls.Add(new Label{Text=pair.Name,AutoSize=true,Margin=new(6,6,3,0)});targetPanel.Controls.Add(pair.Control);
        }
        targetPanel.Controls.Add(follow);
        targetPanel.Controls.Add(new Label{Text="Game units; Z is up. Following uses character-relative offsets. Edits affect new plays.",AutoSize=true,Margin=new(6,6,3,0)});
        var preview=Button("Preview art",()=>{chosen=list.SelectedItem as ReferenceEffectEntry;dialog.Close();});
        var play=Button("Play here",()=>{chosen=list.SelectedItem as ReferenceEffectEntry;action=1;dialog.Close();});
        var stop=Button("Stop here",()=>{chosen=list.SelectedItem as ReferenceEffectEntry;action=2;dialog.Close();});
        void Select(){var entry=list.SelectedItem as ReferenceEffectEntry;info.Text=entry?.Details??"No matching effects.";preview.Enabled=entry!=null&&entry.Model.Length>0&&assets.Exists(entry.Model);play.Enabled=preview.Enabled;stop.Enabled=entry!=null;}
        void Filter(){list.BeginUpdate();list.Items.Clear();foreach(var entry in entries.Where(e=>(e.Name+" "+e.Record.Key+" "+e.Model).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)))list.Items.Add(entry);if(list.Items.Count>0)list.SelectedIndex=0;list.EndUpdate();Select();}
        search.TextChanged+=(_,_)=>Filter();list.SelectedIndexChanged+=(_,_)=>Select();
        list.DoubleClick+=(_,_)=>{if(preview.Enabled)preview.PerformClick();};
        actions.Controls.Add(preview);actions.Controls.Add(play);actions.Controls.Add(stop);actions.Controls.Add(Button("Close",()=>dialog.Close()));
        dialog.Controls.Add(list);dialog.Controls.Add(info);dialog.Controls.Add(targetPanel);dialog.Controls.Add(actions);dialog.Controls.Add(search);Theme(dialog);Filter();dialog.ShowDialog(this);SaveTarget();
        if(chosen!=null){if(action==0)PreviewReferenceEffect(chosen);else {var placement=referenceTargets[referenceTarget];QueueReferenceEffect(chosen,action==2,referenceTarget,placement.Position,placement.Heading,placement.Follow);}}else if(wasPlaying)clock.Play();
    }
    void QueueReferenceEffect(ReferenceEffectEntry entry,bool stop,int target=1,System.Numerics.Vector3 position=default,float heading=0,bool followCharacter=false)
    {
        referenceActions.Add(new(entry.Record.Key,clock.Time,stop,target,position,heading,followCharacter));
        cues=effects.Build(clip??new AnimationClip(),false,null,referenceActions);
        if(clip==null){previewingEffect=true;clock.Duration=Math.Max(clock.Duration,clock.Time+10);}
        RebuildScene();
        detail.Text=entry.Details+"\n\nMANUAL REFERENCE-EFFECT TIMELINE\n"+string.Join("\n",referenceActions.OrderBy(a=>a.Time).Select(a=>$"{a.Time:F3}s · {(a.Stop?"Stop":"Play")} · Target {a.Target} · {a.Key} · {a.Position}"));
        status.Text=$"{(stop?"Stop":"Play")} queued at {clock.Time:F3}s · {entry.Record.EditorId}";
        clock.Play();
    }
    void PreviewReferenceEffect(ReferenceEffectEntry entry)
    {
        PreviewParticle(entry.Model);detail.Text=entry.Details;
        if(entry.Issues.Length>0)diagnostics.AppendText(Environment.NewLine+string.Join(Environment.NewLine,entry.Issues));
        status.Text="Reference-effect art: "+entry.Record.EditorId;
    }
    void ChooseEmitterSources()
    {
        var emitters=scene.MeshEmitters;
        if(emitters.Length==0){status.Text="The current scene has no mesh particle emitters.";return;}
        bool playing=clock.Playing;clock.Pause();
        using var dialog=new Form{Text="Particle emitter sources",Size=new(640,540),MinimumSize=new(480,400),StartPosition=FormStartPosition.CenterParent};
        var systems=new SearchableComboBox{Name="EmitterSourceList",Dock=DockStyle.Top};
        var meshes=new CheckedListBox{Name="EmitterSourceMeshes",Dock=DockStyle.Fill,CheckOnClick=true};
        var explanation=new Label{Dock=DockStyle.Top,AutoSize=true,MaximumSize=new(dialog.ClientSize.Width,0),Padding=new(8),Text="Choose source meshes for this emitter. Changes are temporary: they do not modify the NIF or establish the game's runtime bindings."};
        dialog.SizeChanged+=(_,_)=>explanation.MaximumSize=new(dialog.ClientSize.Width,0);
        var feedback=new TextBox{Dock=DockStyle.Bottom,Height=100,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical};
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=48};
        NiflySharp.Blocks.NiAVObject[] options=[];
        void RefreshMeshes(){
            var system=emitters[systems.SelectedIndex];options=system.AvailableEmitterMeshes;meshes.Items.Clear();
            foreach(var node in options)meshes.Items.Add($"{system.Nif.Blocks.IndexOf(node)} · {node.Name}",system.BoundEmitterMeshes.Contains(node));
            feedback.Text=system.EmitterSourceDetails;
        }
        void Apply(bool restore){
            var system=emitters[systems.SelectedIndex];
            system.BindEmitterMeshes(restore?null:meshes.CheckedIndices.Cast<int>().Select(i=>options[i]));
            scene.RefreshEmitterDiagnostics();
            scene.ResetParticles();scene.SetTime(clock.Time);RefreshMeshes();UpdateDiagnostics();
            status.Text=restore?"Restored authored emitter sources.":"Emitter source override applied for preview only.";
        }
        for(int i=0;i<emitters.Length;i++)systems.Items.Add($"{i+1} · {emitters[i].Name}");
        systems.SelectedIndexChanged+=(_,_)=>RefreshMeshes();systems.SelectedIndex=0;
        buttons.Controls.AddRange([Button("Apply preview binding",()=>Apply(false)),Button("Restore authored",()=>Apply(true)),Button("Close",()=>dialog.Close())]);
        dialog.Controls.Add(meshes);dialog.Controls.Add(feedback);dialog.Controls.Add(buttons);dialog.Controls.Add(systems);dialog.Controls.Add(explanation);
        Theme(dialog);dialog.ShowDialog(this);if(playing)clock.Play();
    }
    void RefreshEffectSequences()
    {
        bool previous=selecting;selecting=true;
        effectSequence.Items.Clear();effectSequence.Items.Add("Automatic");effectSequence.Items.AddRange(scene.SequenceNames);
        effectSequence.SelectedIndex=0;effectSequence.Enabled=scene.SequenceNames.Length>0;selecting=previous;
    }
    // extras: more effect NIFs spawned with the first, each at its own start offset in seconds (a spell's impact, extra
    // explosion and tell are separate NIFs in game).
    void PreviewParticle(string path,double emissionDuration=10,IReadOnlyList<(string Path,double Offset)>? extras=null)
    {
        clock.Pause();clip=null;selected=null;referenceActions.Clear();cues.Clear();previewingEffect=true;scene.Clip=null;scene.Clear();scene.AddModel(path,cue:new EffectCue(0,path,0,0,emissionDuration,1,System.Numerics.Vector3.Zero,"Direct NIF preview"));
        foreach(var (extraPath,offset) in extras??[])scene.AddModel(extraPath,cue:new EffectCue(Math.Max(0,offset),extraPath,0,0,emissionDuration,1,System.Numerics.Vector3.Zero,"Direct NIF preview (extra)"));
        scene.Commit();
        RefreshEffectSequences();
        double latest=(extras??[]).Select(e=>Math.Max(0,e.Offset)).DefaultIfEmpty(0).Max();
        clock.Duration=scene.EffectDuration>.1?scene.EffectDuration+latest:double.IsFinite(emissionDuration)?Math.Max(1,emissionDuration):10;clock.Seek(0);clipTitle.Text=Path.GetFileName(path);additiveNote.Visible=false;
        viewport.camera=new OrbitCamera();viewport.camera.MaxDistance=100000;viewport.camera.Rotate(45,65);scene.SetTime(.2);scene.Frame();
        scene.SetTime(0);UpdateFirstPersonCamera();UpdateDiagnostics();clock.Play();
    }
    void ChooseSkeleton(){using var d=new OpenFileDialog{Filter="Skeleton NIF|*.nif"};if(d.ShowDialog()==DialogResult.OK){customSkeleton=d.FileName;var hkx=Path.ChangeExtension(d.FileName,"hkx");if(File.Exists(hkx))scene.SkeletonHkx=hkx;RebuildScene();}}
    void UpdateCameraHint(){string prefix=requireAlt.Checked?"Alt + ":"";cameraHint.Text=$"{prefix}left: orbit     {prefix}middle: pan     {prefix}right / wheel: dolly     F: frame";}
    void SavePreferences(){if(verificationMode)return;try{preferences.Save(ViewerPreferences.FilePath);}catch(Exception ex){status.Text="Could not save viewer settings: "+ex.Message;}}
    void Lighting(){using var d=new LightRigForm();d.LightsChanged+=()=>{viewport.ApplyRenderSettingsFromConfig();viewport.InvalidateRender();};d.RenderSettingsChanged+=()=>viewport.InvalidateRender();d.ShowDialog(this);SavePreferences();}
    void TogglePlay(){if(clip==null&&!previewingEffect)return;if(clock.Playing)clock.Pause();else clock.Play();}
    void BeginScrub(){if(busy)return;resumeAfterScrub=clock.Playing;scrubbing=true;clock.Pause();viewport.PlayingAnimation=false;}
    void EndScrub(){if(!scrubbing)return;scrubbing=false;if(resumeAfterScrub)clock.Play();resumeAfterScrub=false;}
    void ScrubTo(int value){
        if(busy||(clip==null&&!previewingEffect))return;
        double target=clock.Duration*Math.Clamp(value,0,10000)/10000d;
        if(snapFrames.Checked)target=FrameTime(Math.Round(target*clock.SourceFps));
        clock.Seek(target);scene.SetTime(target);viewport.InvalidateRender();
        UpdateTimeLabel(target);
    }
    // Frames count at the Step FPS rate from the start of the clip; frame 0 is the first pose.
    double FrameTime(double frame)=>Math.Clamp(frame/clock.SourceFps,0,clock.Duration);
    int FrameAt(double time)=>(int)Math.Floor(time*clock.SourceFps+1e-6);
    void UpdateTimeLabel(double time)
    {
        string text=$"{time:F3} / {clock.Duration:F3} s · frame {FrameAt(time)} / {FrameAt(clock.Duration)}";
        if(clip?.Segments is {Count:>0} segments){
            int index=clip.SegmentIndex(time);var segment=segments[index];
            text+=clip.Queued?$" · clip {index+1}/{segments.Count} {segment.Name}":$" · clip time {segment.Local(time):F3} s at {segment.Speed.SpeedAt(segment.Local(time)):0.00}x";
        }
        SetTimeText(text);
        Highlight.Update(time,follow:clock.Playing);
    }
    void SetTimeText(string text)
    {
        if(timeLabel.Text==text)return;
        var size=TextRenderer.MeasureText(text,timeLabel.Font);
        int width=size.Width+timeLabel.Padding.Horizontal+4,height=size.Height+timeLabel.Padding.Vertical;
        // Grows at once, shrinks only by a clear margin, so the buttons after it do not shift every frame.
        if(width>timeLabel.Width||width<timeLabel.Width-60||height!=timeLabel.Height)timeLabel.Size=new Size(width,height);
        timeLabel.Text=text;
    }
    // Steps whole frames from the current one; 0 moves to the nearest frame. Pauses playback like the old step buttons.
    void SeekFrame(int frames)
    {
        if(busy||(clip==null&&!previewingEffect))return;
        clock.Pause();
        double target=FrameTime(Math.Round(clock.Time*clock.SourceFps)+frames);
        clock.Seek(target);scene.SetTime(target);viewport.InvalidateRender();
        timeline.Value=(int)Math.Clamp(target/clock.Duration*10000,0,10000);UpdateTimeLabel(target);
    }
    void TickPlayback()
    {
        if(busy)return;
        double now=frameClock.Elapsed.TotalSeconds;if(now-lastSample<.5/60)return;lastSample=now;
        // Physics runs on wall-clock time: with no clip, while scrubbing and while paused, as in game.
        if((clip==null&&!previewingEffect)||scrubbing)return;
        if(!clock.Loop&&clock.Absolute>=clock.Duration)clock.Pause();
        double time=clock.Time;
        // Snapped playback holds each frame's pose until the clock reaches the next frame.
        if(snapFrames.Checked)time=FrameTime(FrameAt(time));
        List<(string,double)>? parts=ticksOn?[]:null;var part=parts==null?null:Stopwatch.StartNew();
        void Mark(string name){if(parts!=null){parts.Add((name,part!.Elapsed.TotalMilliseconds));part.Restart();}}
        if(clock.Playing||time!=scene.Time)scene.SetTime(time);
        Mark("pose");
        FireSounds();
        Mark("sounds");
        viewport.PlayingAnimation=clock.Playing;
        // PlayingAnimation stops the shared viewport's idle pipeline timer.
        // The playback host must consume dirty poses and upload skinning here.
        if(clock.Playing)viewport.InvalidateRender();
        Mark("pipeline");
        timeline.Value=(int)Math.Clamp(time/clock.Duration*10000,0,10000);Mark("timeline");
        UpdateTimeLabel(time);
        if(scene.ParticleSystems>0)status.Text=$"{scene.ParticleSystems} particle systems · {scene.ParticleCount} live particles · {scene.DrawnParticles} drawn"+(scene.BudgetDrops>0?$" · {scene.BudgetDrops:N0} births over budget":"");
        Mark("ui");if(parts!=null)ticks.Add(parts);
    }

    SoundLibrary Sounds()
    {
        if(soundLibrary==null||soundLibrary.RecordsRevision!=records.Revision||soundLibrary.AssetsRevision!=assets.Revision){soundLibrary=new SoundLibrary(records,assets);soundsElsewhere.Clear();}
        return soundLibrary;
    }
    // Plays every SoundPlay annotation the playback clock passed since the last tick. The clock's absolute time keeps
    // growing across loop wraps, so each pass through the clip triggers its sounds once. Paused, scrubbing or seeking
    // only moves the cursor: the next tick of playback starts from where the clock stands, so a sound placed exactly
    // at the starting point still plays. Sounds that are already playing finish, as they would in game.
    //
    // Sound reaches the speaker later than a frame reaches the screen: the device buffers what the mixer gives it. So
    // sounds are handed over ahead of the clock by the output latency plus two ticks, each with the exact wait until
    // its own time, and the mixer starts it on that sample. The files of a clip are decoded when the clip starts
    // playing, not when the first of its sounds is due.
    AnimationClip? soundsPreparedFor;
    void FireSounds()
    {
        double now=clock.Absolute,lead=(soundPlayer.OutputLatency+.035)*clock.Speed;
        if(!playSounds.Checked||clip==null||!clock.Playing||scrubbing){
            // A pause inside the window that was already handed over keeps the cursor, so resuming does not repeat it.
            if(double.IsNaN(lastSoundAbsolute)||now>lastSoundAbsolute||now<lastSoundAbsolute-lead-1e-3)lastSoundAbsolute=now-1e-6;
            if(!playSounds.Checked)soundsPreparedFor=null;
            return;
        }
        var library=Sounds();
        if(!ReferenceEquals(soundsPreparedFor,clip)){
            soundsPreparedFor=clip;
            soundPlayer.Prepare(SoundLibrary.Events(clip.Events).SelectMany(e=>library.Resolve(e.EditorId).AllFiles).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),assets);
            lead=(soundPlayer.OutputLatency+.035)*clock.Speed;
        }
        double to=now+lead,from=double.IsNaN(lastSoundAbsolute)?now-1e-6:lastSoundAbsolute;lastSoundAbsolute=Math.Max(from,to);
        if(!(to>from)||to-from>1+lead)return;
        double duration=Math.Max(1e-6,clock.Duration);
        foreach(var e in SoundLibrary.Events(clip.Events)){
            if(clock.Loop){
                for(double k=Math.Floor(from/duration);k<=Math.Floor(to/duration);k++){double at=k*duration+e.Time;if(at>from&&at<=to)PlaySound(library,e,(at-now)/clock.Speed);}
            }else if(e.Time>from&&e.Time<=to)PlaySound(library,e,(e.Time-now)/clock.Speed);
        }
    }
    void PlaySound(SoundLibrary library,SoundEvent e,double due)
    {
        var info=library.Resolve(e.EditorId);if(!info.Playable)return;
        int before=soundPlayer.Problems.Count;soundPlayer.Play(info,assets,e.Time,Math.Max(0,due));
        if(soundPlayer.Problems.Count!=before)UpdateSoundWarnings();
    }
    string SoundText()
    {
        if(clip==null)return "";
        var list=SoundLibrary.Events(clip.Events);if(list.Count==0)return "";
        var library=Sounds();
        var lines=new List<string>{"","","SOUNDS"+(playSounds.Checked?"":" · tick Sounds under the timeline to hear them")};
        foreach(var e in list)lines.Add($"{e.Time,8:F4} {e.EditorId}: {library.Resolve(e.EditorId).Summary()}");
        return string.Join("\n",lines);
    }
    // The Warnings tab: sounds the annotations name that the loaded plugins cannot play. Editor IDs that no loaded
    // plugin defines are looked up in the other mod folders next to the mounted ones, in the background.
    void UpdateSoundWarnings()
    {
        var lines=new List<string>();
        if(clip!=null){
            var library=Sounds();var missing=new List<string>();
            foreach(var group in SoundLibrary.Events(clip.Events).GroupBy(e=>e.EditorId,StringComparer.OrdinalIgnoreCase)){
                var info=library.Resolve(group.Key);if(info.Problems.Count==0)continue;
                string times=string.Join(", ",group.Select(e=>e.Time.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture)+" s"));
                lines.Add($"SoundPlay.{group.Key} at {times} cannot play.");
                foreach(string problem in info.Problems)lines.Add("   "+problem);
                if(info.Descriptor==null&&info.Marker==null){
                    if(soundsElsewhere.TryGetValue(group.Key,out var places))
                        lines.Add(places.Count>0?"   It is defined in "+string.Join("; ",places)+", which is not loaded. Add that mod folder to hear it.":"   No plugin in the mod folders next to the loaded ones defines it either.");
                    else{lines.Add("   Searching the other mod folders for the plugin that defines it…");missing.Add(group.Key);}
                }
            }
            foreach(string problem in soundPlayer.Problems)lines.Add(problem);
            if(missing.Count>0)SearchUnloadedPlugins(library,missing);
        }
        warnings.Text=lines.Count==0?"No warnings.":string.Join("\n",lines);
        if(warningsTab!=null)warningsTab.Text=lines.Count==0?"Warnings":$"Warnings · {lines.Count(l=>!l.StartsWith(' '))}";
    }
    void SearchUnloadedPlugins(SoundLibrary library,List<string> ids)
    {
        soundSearch?.Cancel();var cancel=soundSearch=new CancellationTokenSource();
        _=Task.Run(()=>library.FindInUnloadedPlugins(ids,cancel.Token),cancel.Token).ContinueWith(task=>{
            if(cancel.IsCancellationRequested||task.Status!=TaskStatus.RanToCompletion||library!=soundLibrary)return;
            foreach(var (id,places) in task.Result)soundsElsewhere[id]=places;
            UpdateSoundWarnings();
        },TaskScheduler.FromCurrentSynchronizationContext());
    }
    // Plugins a profile lists but does not have (Creation Club entries of Fallout4.ccc that are not installed are the
    // usual case) are one line, not one each.
    static List<string> FoldMissingPlugins(IEnumerable<string> lines)
    {
        const string prefix="Active plugin is missing: ";var list=lines.ToList();
        var missing=list.Where(l=>l.StartsWith(prefix,StringComparison.Ordinal)).Select(l=>l[prefix.Length..]).ToList();
        if(missing.Count<4)return list;
        list.RemoveAll(l=>l.StartsWith(prefix,StringComparison.Ordinal));
        list.Add($"{missing.Count} plugins the load order lists are not in the loaded folders (Creation Club entries that are not installed are normal): {string.Join(", ",missing.Take(6))}"+(missing.Count>6?$" and {missing.Count-6} more":""));
        return list;
    }
    void UpdateDiagnostics(){var lines=FoldMissingPlugins(assets.Diagnostics.Concat(records.Diagnostics).Concat(effects.Diagnostics).Concat(scene.Diagnostics).Concat(scene.BudgetDiagnostics).Distinct());diagnostics.Text=string.Join("\n",lines);if(diagnosticsTab!=null)diagnosticsTab.Text=lines.Count==0?"Diagnostics":$"Diagnostics · {lines.Count}";if(diagnostics.Text.Length==0)diagnostics.Text="No loader errors.";}
    void ShowError(Exception ex){status.Text=ex.Message;diagnostics.AppendText("\n"+ex);File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"previewer.log"),DateTime.Now+" "+ex+"\n");}
    // The Bones window: names on or off, and which bones to show. With none ticked every bone is shown; ticking any
    // limits the overlay to those and adds their local axes. The filter box only narrows the list.
    void OpenBonesWindow()
    {
        if(bonesWindow!=null){bonesWindow.Activate();return;}
        if(!showSkeleton.Checked)showSkeleton.Checked=true;
        // Rows: names, heading, search, the list (takes the spare height), buttons (wrap when narrow), note.
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(10)};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(var style in new[]{SizeType.AutoSize,SizeType.AutoSize,SizeType.AutoSize,SizeType.Percent,SizeType.AutoSize,SizeType.AutoSize})layout.RowStyles.Add(new RowStyle(style,100));
        var buttons=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Dock=DockStyle.Fill,Margin=new Padding(0,4,0,0)};
        buttons.Controls.Add(Button("Tick listed",()=>SetListedBones(true)));buttons.Controls.Add(Button("Untick listed",()=>SetListedBones(false)));buttons.Controls.Add(Button("Show all",()=>{scene.BoneFilter.Clear();FillBoneList();scene.BoneFilterChanged();SaveSession();}));
        boneSearch.Dock=DockStyle.Fill;boneList.Dock=DockStyle.Fill;boneFilterNote.MaximumSize=new Size(0,0);boneFilterNote.Dock=DockStyle.Fill;
        layout.Controls.Add(showBoneNames,0,0);layout.Controls.Add(new Label{Text="BONES · none ticked shows them all",AutoSize=true,Margin=new Padding(0,10,0,4)},0,1);
        layout.Controls.Add(boneSearch,0,2);layout.Controls.Add(boneList,0,3);layout.Controls.Add(buttons,0,4);layout.Controls.Add(boneFilterNote,0,5);
        // A pop-up tool window that opens beside the Bones… button, kept on screen.
        var size=new Size(380,640);var anchor=bonesButton!=null?bonesButton.PointToScreen(new Point(0,bonesButton.Height+2)):new Point(Right-size.Width-20,Top+120);
        var area=Screen.FromPoint(anchor).WorkingArea;var location=new Point(Math.Clamp(anchor.X-size.Width+(bonesButton?.Width??0),area.Left,area.Right-size.Width),Math.Clamp(anchor.Y,area.Top,area.Bottom-size.Height));
        bonesWindow=new Form{Text="Skeleton bones",Size=size,MinimumSize=new Size(340,420),StartPosition=FormStartPosition.Manual,Location=location,FormBorderStyle=FormBorderStyle.SizableToolWindow,ShowInTaskbar=false,Owner=this,BackColor=BackColor,ForeColor=ForeColor,Font=Font,KeyPreview=true};
        bonesWindow.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Escape)bonesWindow?.Close();};
        bonesWindow.Controls.Add(layout);
        bonesWindow.FormClosed+=(_,_)=>{layout.Controls.Clear();bonesWindow=null;};
        FillBoneList();bonesWindow.Show(this);
    }
    void FillBoneList()
    {
        string[] words=boneSearch.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        fillingBones=true;boneList.BeginUpdate();boneList.Items.Clear();
        foreach(string name in scene.BoneNames.Where(n=>words.All(w=>n.Contains(w,StringComparison.OrdinalIgnoreCase))))boneList.Items.Add(name,scene.BoneFilter.Contains(name));
        boneList.EndUpdate();fillingBones=false;UpdateBoneNote();
    }
    void SetListedBones(bool on)
    {
        foreach(string name in boneList.Items.Cast<string>()){if(on)scene.BoneFilter.Add(name);else scene.BoneFilter.Remove(name);}
        FillBoneList();scene.BoneFilterChanged();SaveSession();
    }
    void UpdateBoneNote()
    {
        int total=scene.BoneNames.Count();int chosen=scene.BoneFilter.Count(b=>scene.Skeleton.SkeletonDictionary.ContainsKey(b));
        boneFilterNote.Text=(chosen==0?$"Showing all {total} bones.":$"Showing {chosen} of {total} bones, with their local axes (X red, Y green, Z blue).")+(scene.BoneFilter.Count>chosen?$" {scene.BoneFilter.Count-chosen} ticked bone(s) are not in this skeleton.":"");
    }
    sealed record SourceEntry(string Label,string Path,bool Folder){public override string ToString()=>Label;}
    ContextMenuStrip SourcesMenu()
    {
        var menu=new ContextMenuStrip();
        var open=menu.Items.Add("Open in Explorer",null,(_,_)=>OpenSource());
        var copy=menu.Items.Add("Copy path",null,(_,_)=>{if(sources.SelectedItem is SourceEntry e&&e.Path.Length>0)Clipboard.SetText(e.Path);});
        var remove=menu.Items.Add("Remove this folder and reload the rest",null,(_,_)=>_=RemoveSource());
        menu.Opening+=(_,_)=>{var e=sources.SelectedItem as SourceEntry;open.Enabled=copy.Enabled=e?.Path.Length>0;remove.Enabled=e?.Folder==true&&!busy;};
        return menu;
    }
    void OpenSource()
    {
        if(sources.SelectedItem is not SourceEntry e||e.Path.Length==0)return;
        try{Process.Start(new ProcessStartInfo("explorer.exe",e.Folder?"\""+e.Path+"\"":"/select,\""+e.Path+"\""){UseShellExecute=false});}catch(Exception ex){ShowError(ex);}
    }
    async Task RefractionSmoke()
    {
        var log=new List<string>();
        try{
            string root=Path.Combine(AppContext.BaseDirectory,"refraction-fixture");RefractionFixture.Create(root);await Mount(root,false);
            PreviewParticle(@"meshes\previewer\refraction.nif");clock.Pause();clock.Seek(0);scene.SetTime(0);scene.FollowScene=false;
            viewport.camera=new OrbitCamera{distance=250,MaxDistance=1000};await Task.Delay(300);
            var shader=viewport.Model.meshes.Select(m=>m.MeshData.Shape.NifShader).OfType<NiflySharp.Blocks.BSLightingShaderProperty>().Single();
            Bitmap Capture(string name){var b=viewport.CaptureBitmap();b.Save(Path.Combine(AppContext.BaseDirectory,"refraction-"+name+".png"));return b;}
            scene.RefractionEnabled=false;using var baseline=Capture("baseline");
            scene.RefractionEnabled=true;shader.RefractionStrength=0;using var zero=Capture("zero");
            shader.RefractionStrength=1;using var displaced=Capture("displaced");
            int changed=0,neutralChanged=0;for(int y=0;y<baseline.Height;y++)for(int x=0;x<baseline.Width;x++){
                var a=baseline.GetPixel(x,y);var b=zero.GetPixel(x,y);var c=displaced.GetPixel(x,y);
                if(Math.Abs(a.R-b.R)>1||Math.Abs(a.G-b.G)>1||Math.Abs(a.B-b.B)>1)neutralChanged++;
                if(Math.Abs(a.R-c.R)>8||Math.Abs(a.G-c.G)>8||Math.Abs(a.B-c.B)>8)changed++;
            }
            var glError=OpenTK.Graphics.OpenGL4.GL.GetError();
            log.Add($"Neutral changed pixels {neutralChanged}; displaced changed pixels {changed}; drawn layers {scene.DrawnRefractionLayers}; GL {glError}");
            if(glError!=OpenTK.Graphics.OpenGL4.ErrorCode.NoError)throw new InvalidDataException("Distortion produced a graphics error: "+glError);
            if(neutralChanged!=0||changed<100||scene.DrawnRefractionLayers!=1)throw new InvalidDataException("Distortion failed neutral/displacement conformance");
            log.Add("PASS Zero strength preserves the original scene; authored diffuse-slot vectors displace the checker backdrop.");
            using var replay=Capture("replay");if(!File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-displaced.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-replay.png"))))throw new InvalidDataException("Refraction replay changed");
            log.Add("PASS Identical inputs reproduce the same rendered image.");
            int occludedChanges=0;for(int y=baseline.Height/2-10;y<baseline.Height/2+10;y++)for(int x=baseline.Width/2-10;x<baseline.Width/2+10;x++)if(baseline.GetPixel(x,y)!=displaced.GetPixel(x,y))occludedChanges++;
            if(occludedChanges!=0)throw new InvalidDataException("Distortion changed pixels behind the foreground occluder");
            log.Add("PASS Opaque foreground depth prevents distortion across the occluder.");
            shader.RefractionStrength=-1;using var negative=Capture("negative");
            if(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-negative.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-displaced.png"))))throw new InvalidDataException("Signed strength failed to reverse displacement");
            log.Add("PASS Positive and negative authored strength produce distinct rendered displacement.");
            RefractionFade.Tests((ok,message)=>{log.Add((ok?"PASS ":"FAIL ")+message);if(!ok)throw new InvalidDataException(message);});
            shader.ShaderFlags_SSPF2=(NiflySharp.Enums.SkyrimShaderPropertyFlags2)((uint)shader.ShaderFlags_SSPF2&~8u);shader.RefractionStrength=1;
            viewport.camera.distance=1200;scene.RefractionEnabled=false;using var farPlain=Capture("far-baseline");scene.RefractionEnabled=true;using var far=Capture("far-faded");
            if(scene.DrawnRefractionLayers!=0||!File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-far-baseline.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-far-faded.png"))))throw new InvalidDataException("Distant refraction did not fade out");
            log.Add("PASS Default native fade category removes distant distortion and preserves the scene exactly.");
            shader.ShaderFlags_SSPF2=(NiflySharp.Enums.SkyrimShaderPropertyFlags2)((uint)shader.ShaderFlags_SSPF2|8u);using var farNoFade=Capture("far-no-fade");
            if(scene.DrawnRefractionLayers!=1||File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-far-no-fade.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-far-baseline.png"))))throw new InvalidDataException("NoFade did not bypass distance attenuation");
            log.Add("PASS Authored NoFade preserves distant distortion.");
            viewport.camera.distance=1000;using var middleFull=Capture("middle-full");shader.ShaderFlags_SSPF2=(NiflySharp.Enums.SkyrimShaderPropertyFlags2)((uint)shader.ShaderFlags_SSPF2&~8u);using var middleFade=Capture("middle-faded");
            if(scene.DrawnRefractionLayers!=1||File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-middle-full.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-middle-faded.png"))))throw new InvalidDataException("Intermediate distance did not attenuate refraction");
            log.Add("PASS Intermediate camera distance changes distortion strength while retaining the layer.");
            viewport.camera.distance=250;using var near=Capture("near-restored");if(scene.DrawnRefractionLayers!=1||!File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-near-restored.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"refraction-displaced.png"))))throw new InvalidDataException("Returning camera did not restore the same refraction image");
            log.Add("PASS Returning the camera restores refraction deterministically.");
        }catch(Exception ex){log.Add("FAILED: "+ex);Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"refraction-tests.txt"),log);}finally{Close();}}
    }
    async Task ArchiveOrderSmoke()
    {
        var log=new List<string>();
        try{
            string root=Environment.GetEnvironmentVariable("SSE_ARCHIVE_TEST_ROOT")??Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,@"..\..\..\..\verification\archive-fixtures"));
            await Mount(Path.Combine(root,"empty"),false);await Mount(Path.Combine(root,"archive-order-render"),true);
            foreach(string stage in new[]{"black","white","black-replay"}){
                string profile=Path.Combine(root,"archive-order-render",stage.StartsWith("black")?"black.txt":"white.txt");
                records.Load(assets,profile);PreviewParticle(@"meshes\previewer\billboards.nif");clock.Pause();clock.Seek(.5);scene.SetTime(.5);scene.Frame();await Task.Delay(500);
                using var bitmap=viewport.CaptureBitmap();bitmap.Save(Path.Combine(AppContext.BaseDirectory,"archive-order-"+stage+".png"));
                log.Add(stage+": "+assets.Source(@"textures\previewer\particle.dds")+"; revision "+assets.Revision);
            }
            byte[] Read(string name)=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"archive-order-"+name+".png"));
            if(Read("black").SequenceEqual(Read("white")))throw new InvalidDataException("Archive texture change was not reflected in the viewport");
            if(!Read("black").SequenceEqual(Read("black-replay")))throw new InvalidDataException("Restoring the prior archive did not reproduce its render");
            log.Add("PASS Changed archive texture renders differently; restoring the original order reproduces the original image exactly.");
        }catch(Exception ex){log.Add("FAILED: "+ex);Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"archive-order-render.txt"),log);}finally{Close();}}
    }
    async Task RemoteCastSmoke()
    {
        var log=new List<string>();
        try{
            string root=Environment.GetEnvironmentVariable("FO4_PREVIEW_REMOTE_TEST_ROOT")??Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,@"..\..\..\..\particle-fixtures"));
            await Mount(root,false);clock.Pause();clip=null;scene.Clear();scene.Clip=null;previewingEffect=true;clock.Duration=3;
            var frames=ScriptedCasts.FenrirFrames();
            foreach(var frame in frames){
                var cue=new EffectCue(0,@"meshes\previewer\fountain.nif",100,0,3,1,frame.Start,"Remote-cast placement fixture",ProjectileType:1,Elevation:frame.Elevation,Heading:frame.Heading);
                scene.AddModel(cue.Model,cue:cue);
                log.Add($"Start {frame.Start}; target {frame.Target}; heading {frame.Heading}; elevation {frame.Elevation}");
            }
            scene.Commit();scene.SetTime(1);viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(20,65);scene.Frame();
            foreach(double time in new[]{.5,1d}){
                clock.Seek(time);scene.SetTime(time);await Task.Delay(250);
                using var bitmap=viewport.CaptureBitmap();bitmap.Save(Path.Combine(AppContext.BaseDirectory,$"remote-casts-{time:0.0}.png"));
                if(scene.ParticleCount==0||scene.DrawnParticles==0)throw new InvalidDataException("Remote-cast fixture particles were not rendered");
                log.Add($"{time:F2}s: live={scene.ParticleCount}, drawn={scene.DrawnParticles}");
            }
            scene.SetTime(.2);scene.SetTime(1);await Task.Delay(250);
            using(var replay=viewport.CaptureBitmap())replay.Save(Path.Combine(AppContext.BaseDirectory,"remote-casts-replay.png"));
            log.Add("Original fountain fixtures visualize trajectories; these are not Blade Beam art or native collision validation.");
        }catch(Exception ex){log.Add("FAILED: "+ex);Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"remote-casts.txt"),log);}finally{Close();}}
    }
    async Task CameraSmoke()
    {
        var log=new List<string>();
        void Check(bool ok,string message){log.Add((ok?"PASS ":"FAIL ")+message);File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"camera-tests.txt"),log);if(!ok)throw new InvalidDataException(message);}
        async Task Capture(double time,string name){
            clock.Seek(time);scene.SetTime(time);await Task.Delay(200);
            // The background may be a user-configured gradient, so the effect footprint is the difference
            // against the same frame rendered with effects hidden rather than against one corner pixel.
            scene.ShowEffects=false;scene.SetTime(time);using var plain=viewport.CaptureBitmap();scene.ShowEffects=true;scene.SetTime(time);
            using var bitmap=viewport.CaptureBitmap();
            bitmap.Save(Path.Combine(AppContext.BaseDirectory,"camera-"+name+".png"));
            int minX=bitmap.Width,minY=bitmap.Height,maxX=-1,maxY=-1,count=0;
            for(int y=0;y<bitmap.Height;y+=2)for(int x=0;x<bitmap.Width;x+=2){
                var c=bitmap.GetPixel(x,y);var background=plain.GetPixel(x,y);
                if(Math.Abs(c.R-background.R)+Math.Abs(c.G-background.G)+Math.Abs(c.B-background.B)<25)continue;
                minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);count++;
            }
            Check(count>10&&minX>2&&minY>2&&maxX<bitmap.Width-3&&maxY<bitmap.Height-3,
                $"{name}: rendered effect is visible and contained inside the viewport");
            log.Add($"{name}: focus={viewport.camera.FocusPosition}; distance={viewport.camera.distance}; pixels={count}; bounds={minX},{minY}..{maxX},{maxY}");
        }
        try{
            string root=Environment.GetEnvironmentVariable("FO4_PREVIEW_CAMERA_TEST_ROOT")??Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,@"..\..\..\..\particle-fixtures"));
            await Mount(root,false);PreviewParticle(Path.Combine(root,@"meshes\previewer\inherit-motion.nif"));clock.Pause();
            await Capture(.2,"early");var early=viewport.camera.FocusPosition;
            await Capture(.5,"middle");await Capture(1,"late");
            Check((viewport.camera.FocusPosition-early).Length>10,"Camera follows the moving effect rather than keeping the startup focus");
            float heldDistance=viewport.camera.distance;await Capture(.2,"rewind");
            Check(viewport.camera.distance>=heldDistance,"Following does not repeatedly zoom inward when an effect shrinks or rewinds");
            viewport.ManualCameraRequested?.Invoke();var heldFocus=viewport.camera.FocusPosition;
            clock.Seek(1);scene.SetTime(1);await Task.Delay(200);using(var ignored=viewport.CaptureBitmap()){}
            Check(followCamera.Checked&&scene.FollowScene&&viewport.camera.FocusPosition==heldFocus,"Manual camera input leaves Follow camera ticked and preserves the chosen focus");
            viewport.Zoom(1000);Check(viewport.camera.distance<=Viewport.ClosestZoom+.001f,$"The camera zooms in to {Viewport.ClosestZoom} units from its focus (it stopped at {viewport.camera.distance:F2})");
            Check(Math.Abs(scene.FloorSize-6144)<.01f,"The grid floor is 6144 units across");
            followCamera.Checked=true;
            Size=new(1150,1000);await Task.Delay(200);scene.Frame();
            await Capture(1,"narrow");
            Check(scene.ParticleCount==90,"Camera following and framing leave particle playback time and count unchanged");
            cameraSubject.SelectedIndex=0;scene.Frame();float allDistance=viewport.camera.distance;
            cameraSubject.SelectedIndex=1;
            Check(Math.Abs(viewport.camera.distance-allDistance)<.01,"Character framing falls back to the complete scene when no character is loaded");
            cameraSubject.SelectedIndex=2;
            Check(scene.FramingSubject==Scene.FrameSubject.Effects&&scene.ParticleCount==90,"Effect framing selects the effect subject without changing playback");
            log.Add($"window: background={Background}; no-activate={NoActivate}; visible={Visible}; location={Location}; in taskbar={ShowInTaskbar}; foreground={GetForegroundWindow()==Handle}");
            if(Background)Check(Visible&&!ShowInTaskbar&&Location.X<-10000&&GetForegroundWindow()!=Handle,"A run started with a tool switch is off-screen, out of the taskbar and not the foreground window");
            else if(NoActivate)Check(Visible&&Location.X>-10000&&GetForegroundWindow()!=Handle,"With --no-activate the window is on screen and did not take the focus");
        }catch(Exception ex){ShowError(ex);Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"camera-tests.txt"),log);}finally{Close();}}
    }
    // Renders a NIF, or a manifest of placed NIFs, from a free camera at an eye position, in the game's units and axes
    // (Z up, yaw as the game's angle z: 0 north, 90 east; pitch as its angle x: positive looks down; fov horizontal).
    // For seeing textures and materials from where a player stands. The PNG is written only when every texture has
    // loaded; exit code 0 means a complete render. Writes <out>.txt beside the PNG.
    async Task ViewCapture(string[] arguments)
    {
        var invariant=System.Globalization.CultureInfo.InvariantCulture;
        string root=Path.GetFullPath(arguments[0]),output=Path.GetFullPath(arguments[1]),source=arguments[2];
        string? Option(string name)=>arguments.Skip(3).FirstOrDefault(a=>a.StartsWith(name+"=",StringComparison.OrdinalIgnoreCase))?[(name.Length+1)..];
        double Number(string name,double fallback)=>Option(name) is {} text?double.Parse(text,invariant):fallback;
        var log=new List<string>();string logPath=Path.ChangeExtension(output,".txt");
        // base: a game Data folder whose .ba2 archives fill in files the mounted folder lacks (vanilla textures).
        string? basePath=Option("base") is {Length:>0} baseText?Path.GetFullPath(baseText):null;
        // weather= swaps the viewer's light rig for the weather's light; the capture saves viewer preferences when it closes,
        // so the rig and the follow-camera setting are put back before then.
        PreviewLightRig? savedRig=null;bool savedFollow=Config_App.Current.Setting_LightsFollowCamera;
        try{
            var eyeValues=(Option("eye")??"0,0,0").Split(',').Select(v=>double.Parse(v,invariant)).ToArray();
            if(eyeValues.Length!=3)throw new ArgumentException("eye= takes x,y,z");
            double yaw=Number("yaw",0),pitch=Math.Clamp(Number("pitch",0),-89,89),fovH=Math.Clamp(Number("fov",75),5,170),timeout=Number("timeout",300);
            var sizeText=(Option("size")??"1600x900").Split('x');int width=int.Parse(sizeText[0],invariant),height=int.Parse(sizeText[1],invariant);
            string? colorsPath=Option("colors") is {} c?Path.GetFullPath(c):null;
            // maxtex: textures are uploaded no larger than this (top mip levels skipped); 0 = full size.
            // maxmem: GB of private memory this run may use before it stops with FAIL; 0 = no limit.
            int maxTexture=(int)Number("maxtex",1024);double maxMemoryGb=Number("maxmem",16);
            DirectXDDSLoader.MaxUploadTextureSize=Math.Max(0,maxTexture);
            var self=Process.GetCurrentProcess();
            void CheckMemory(string stage){
                if(maxMemoryGb<=0)return;self.Refresh();double used=self.PrivateMemorySize64/1073741824.0;
                // Garbage left from parsing large NIFs counts as private memory until a full collection, and the
                // workstation GC rarely compacts the large-object heap: collect before deciding the limit is reached.
                if(used>maxMemoryGb){System.Runtime.GCSettings.LargeObjectHeapCompactionMode=System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;GC.Collect(2,GCCollectionMode.Forced,true,true);GC.WaitForPendingFinalizers();self.Refresh();used=self.PrivateMemorySize64/1073741824.0;}
                if(used>maxMemoryGb)throw new InsufficientMemoryException(FormattableString.Invariant($"Stopped {stage}: {used:F1} GB of private memory (managed heap {GC.GetGCMemoryInfo().HeapSizeBytes/1073741824.0:F1} GB, working set {self.WorkingSet64/1073741824.0:F1} GB) is over maxmem={maxMemoryGb:0.#} GB. Lower maxtex=, draw fewer placements, or raise maxmem=."));
            }
            if(!Directory.Exists(root))throw new DirectoryNotFoundException("Data folder not found: "+root);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);

            // The viewport, not the window, has to be width x height: grow the window by the difference until it is.
            for(int i=0;i<4&&(viewport.Width!=width||viewport.Height!=height);i++){Size=new Size(Size.Width+width-viewport.Width,Size.Height+height-viewport.Height);await Task.Delay(50);}
            if(viewport.Width!=width||viewport.Height!=height)throw new InvalidOperationException($"The viewport is {viewport.Width}x{viewport.Height}, not {width}x{height}; the screen may be too small for that size.");

            await Mount(root,false);
            if(basePath!=null){
                if(!Directory.Exists(basePath))throw new DirectoryNotFoundException("base= folder not found: "+basePath);
                var (archives,files)=await Task.Run(()=>assets.AddFallbackArchives(basePath));
                if(archives==0)throw new FileNotFoundException("base= folder has no .ba2 archives: "+basePath);
                log.Add($"base: {files:N0} files from {archives} archive(s) in {basePath} (files in {root} win)");
            }
            Config_App.Current.Game=Config_App.Game_Enum.Fallout4;
            if(viewport.SharedSSEShader==null)throw new InvalidOperationException("The mesh shader did not initialize.");
            viewport.TruePbr=true;gridFloor.Checked=false;scene.ShowFloor=false;followCamera.Checked=false;scene.FollowScene=false;scene.ShowSkeleton=false;
            // A still capture never re-poses: let the engine keep unskinned geometry on the GPU only.
            viewport.StaticGeometryMode=Number("static",1)!=0;

            // What to draw: one NIF at the origin, or a manifest {"meshes":[{"nif","position":[x,y,z],"angles":[x,y,z] radians,"scale"}]}
            // whose angles are a reference's (NiMatrix3::SetEulerAnglesXYZ, world = Rx Ry Rz local).
            // A placement's optional "water" names the WATR (EditorID) its water surfaces use; the top-level "flowmaps"
            // names the folder under textures\water with the worldspace's flowmaps ("skyrim.esm" for Tamriel).
            var placed=new List<(string Path,System.Numerics.Matrix4x4 Placement,string? Water)>();string? flowmaps=null;
            if(source.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
                using var manifest=JsonDocument.Parse(File.ReadAllText(source));
                if(manifest.RootElement.TryGetProperty("flowmaps",out var fm)&&fm.ValueKind==JsonValueKind.String)flowmaps=fm.GetString();
                foreach(var item in manifest.RootElement.GetProperty("meshes").EnumerateArray()){
                    double[] Vector(string name,double fallback)=>item.TryGetProperty(name,out var v)?v.EnumerateArray().Select(x=>x.GetDouble()).ToArray():[fallback,fallback,fallback];
                    var p=Vector("position",0);var a=Vector("angles",0);double s=item.TryGetProperty("scale",out var sv)?sv.GetDouble():1;
                    string? water=item.TryGetProperty("water",out var wv)&&wv.ValueKind==JsonValueKind.String?wv.GetString():null;
                    placed.Add((item.GetProperty("nif").GetString()!,ReferencePlacement(p,a,s),water));
                }
            }else placed.Add((source,System.Numerics.Matrix4x4.Identity,null));
            if(placed.Count==0)throw new InvalidDataException("Nothing to draw.");

            clock.Pause();clip=null;referenceActions.Clear();cues.Clear();previewingEffect=true;scene.Clip=null;scene.Clear();
            // Water types come from the base folder's masters, then the mounted folder's plugins (later ones win).
            scene.WaterTypes=new();scene.WaterTypes.Load((basePath!=null?WaterTypes.PluginsIn(basePath):[]).Concat(WaterTypes.PluginsIn(root)));
            scene.FlowmapFolder=flowmaps;scene.SkipShaderlessShapes=true;

            // weather: a WTHR EditorID. Its sky colours, TNAM sky statics (centred on the eye), fog and light are drawn as they
            // stand at hour= (0-24, default 12), blended between its sunrise, day, sunset and night sets by the climate's
            // sunrise and sunset times (climate=<CLMT EditorID>, or SkyrimClimate's). Read like water types: base= masters, then
            // the mounted folder's plugins.
            var skyFailures=new List<string>();var skyStaticModels=new List<(string Id,string Model)>();
            if(Option("weather") is {Length:>0} weatherId){
                var weathers=new Weathers();weathers.Load((basePath!=null?WaterTypes.PluginsIn(basePath):[]).Concat(WaterTypes.PluginsIn(root)));
                foreach(var d in weathers.Diagnostics)log.Add("scene: "+d);
                string pluginsRead=string.Join(", ",weathers.PluginsRead);
                var weather=weathers.FindWeather(weatherId)??throw new KeyNotFoundException($"weather={weatherId} was not found in {pluginsRead}"+(basePath==null?"; a weather from a master needs base=<game Data folder>":""));
                var climate=Option("climate") is {Length:>0} climateId?weathers.FindClimate(climateId)??throw new KeyNotFoundException($"climate={climateId} was not found in {pluginsRead}"):Climate.Default;
                double hour=Number("hour",12);if(hour<0||hour>24)throw new ArgumentException("hour= takes 0 to 24");
                var weights=climate.Weights(hour);
                OpenTK.Mathematics.Vector3 Rgb((float R,float G,float B) c)=>new(c.R,c.G,c.B);
                float night=weights[3];float Night(float day,float atNight)=>day+(atNight-day)*night;
                var sky=new SkyState{
                    Upper=Rgb(weather.Color(Weather.SkyUpper,weights)),Lower=Rgb(weather.Color(Weather.SkyLower,weights)),Horizon=Rgb(weather.Color(Weather.Horizon,weights)),
                    Statics=Rgb(weather.Color(Weather.SkyStatics,weights)),FogNearColor=Rgb(weather.Color(Weather.FogNear,weights)),FogFarColor=Rgb(weather.Color(Weather.FogFar,weights)),
                    FogNear=Night(weather.Fog[0],weather.Fog[2]),FogFar=Night(weather.Fog[1],weather.Fog[3]),FogPower=Night(weather.Fog[4],weather.Fog[5]),FogMax=Night(weather.Fog[6],weather.Fog[7]),
                    Fog=Number("fog",1)!=0};
                scene.Sky=sky;
                string Byte(OpenTK.Mathematics.Vector3 c)=>FormattableString.Invariant($"{c.X*255:F0},{c.Y*255:F0},{c.Z*255:F0}");
                string Clock(double h)=>$"{(int)h}:{(int)Math.Round((h-(int)h)*60):00}";
                string mix=string.Join(", ",Enumerable.Range(0,4).Where(t=>weights[t]>0).Select(t=>FormattableString.Invariant($"{Weather.TimeNames[t]} {weights[t]*100:F0}%")));
                log.Add(FormattableString.Invariant($"weather: {weather.EditorId} from {weather.Plugin} ({weathers.WeatherCount} weathers read from {pluginsRead}); climate {climate.EditorId} ({climate.Plugin}), sunrise {Clock(climate.SunriseBegin)}-{Clock(climate.SunriseEnd)}, sunset {Clock(climate.SunsetBegin)}-{Clock(climate.SunsetEnd)}; hour {hour:0.##} = {mix}"));
                log.Add($"sky colours (0-255): upper {Byte(sky.Upper)}; horizon {Byte(sky.Horizon)}; lower {Byte(sky.Lower)}; sky statics {Byte(sky.Statics)}; fog near {Byte(sky.FogNearColor)}; fog far {Byte(sky.FogFarColor)}");
                log.Add(FormattableString.Invariant($"fog: near {sky.FogNear:0.#}, far {sky.FogFar:0.#}, power {sky.FogPower:0.###}, max {sky.FogMax:0.###}{(sky.Fog?"":" (off: fog=0)")}"));

                // The weather's light replaces the viewer's rig: the sunlight colour as the key light from the sun's (or by
                // night the moon's) position, no fill or back light, and the DALC up and down colours as the ambient.
                var sunlight=Rgb(weather.Color(Weather.Sunlight,weights));
                var (azimuth,elevation,byNight)=climate.LightPosition(hour);
                OpenTK.Mathematics.Vector3 up,down;string ambientSource;
                if(weather.DirectionalAmbient.All(a=>a!=null)){
                    up=down=OpenTK.Mathematics.Vector3.Zero;
                    for(int t=0;t<4;t++){up+=Rgb(weather.DirectionalAmbient[t]!.Value.Up)*weights[t];down+=Rgb(weather.DirectionalAmbient[t]!.Value.Down)*weights[t];}
                    ambientSource="DALC +Z/-Z";
                }else{up=down=Rgb(weather.Color(Weather.Ambient,weights));ambientSource="NAM0 ambient (no DALC)";}
                // weatherlight=0 keeps the viewer's rig (the weather's light reads darker than in game, where its imagespace
                // brightens it) while the sky and fog still come from the weather.
                string lightText=FormattableString.Invariant($"{(byNight?"moon":"sun")} from azimuth {azimuth:F0}, elevation {elevation:F0}, colour {Byte(sunlight)}; ambient up {Byte(up)}, down {Byte(down)} ({ambientSource})");
                if(Number("weatherlight",1)!=0){
                    savedRig=Config_App.Current.ActiveLights();
                    var rig=savedRig.Value;var off=new PreviewLight(0,0,0,new RigColor(0,0,0),false);
                    rig.KeyLight=new PreviewLight(1,azimuth,elevation,new RigColor(sunlight.X,sunlight.Y,sunlight.Z),true);
                    rig.FillLeft=off;rig.FillRight=off;rig.BackLight=off;
                    rig.AmbientIntensity=1;rig.AmbientGroundLevel=1;rig.AmbientSkyColor=new RigColor(up.X,up.Y,up.Z);rig.AmbientGroundColor=new RigColor(down.X,down.Y,down.Z);
                    Config_App.Current.SetActiveLights(rig);Config_App.Current.Setting_LightsFollowCamera=false;
                    log.Add($"light: {lightText}; fill and back lights off");
                }else log.Add($"light: the viewer's rig (weatherlight=0); the weather's would be {lightText}");

                // skystatics=0 leaves them out: a vanilla weather's TNAM lists cloud meshes whose in-game placement this does
                // not reproduce (centred on the eye they surround the camera).
                List<(string Id,string? Model,string Note)> statics=Number("skystatics",1)!=0?weathers.ResolveSkyStatics(weather):[];
                if(Number("skystatics",1)==0)log.Add($"sky statics: {weather.SkyStaticIds.Count} listed in TNAM, left out (skystatics=0)");
                foreach(var d in weathers.Diagnostics)if(!log.Contains("scene: "+d))log.Add("scene: "+d);
                var skyEye=System.Numerics.Matrix4x4.CreateTranslation((float)eyeValues[0],(float)eyeValues[1],(float)eyeValues[2]);
                foreach(var (id,model,note) in statics){
                    if(model==null){skyFailures.Add($"sky static {id}: {note}");continue;}
                    if(!assets.Exists(model)){skyFailures.Add($"sky static {id}: {model} not found under the data folder");continue;}
                    scene.AddModel(model,cue:new EffectCue(0,model,0,0,1e9,1,System.Numerics.Vector3.Zero,"Sky static"),placementOverride:_=>skyEye,sky:true);
                    skyStaticModels.Add((id,model));
                }
                if(statics.Count>0)log.Add($"sky statics: {statics.Count} listed in TNAM, {skyStaticModels.Count} loaded");log.AddRange(skyStaticModels.Select(s=>$"  {s.Id} -> {s.Model}"));
            }
            foreach(var (nif,placement,water) in placed){
                string path=Assets.Normalize(nif);if(!path.StartsWith(@"meshes\",StringComparison.OrdinalIgnoreCase))path=@"meshes\"+path;
                if(!assets.Exists(path))throw new FileNotFoundException("NIF not found under the data folder",path);
                var fixedPlacement=placement;
                scene.AddModel(path,cue:new EffectCue(0,path,0,0,1e9,1,System.Numerics.Vector3.Zero,"View capture"),placementOverride:_=>fixedPlacement,waterType:water);
                CheckMemory("while loading meshes");
            }
            string Memory(){self.Refresh();long live=GC.GetTotalMemory(true);return FormattableString.Invariant($"private {self.PrivateMemorySize64/1073741824.0:F2} GB, managed live {live/1073741824.0:F2} GB, managed committed {GC.GetGCMemoryInfo().TotalCommittedBytes/1073741824.0:F2} GB");}
            log.Add("memory after loading NIFs: "+Memory());
            // time: the moment in seconds the still is taken, for looping controllers (waterfalls, scrolling water).
            double captureTime=Math.Max(0,Number("time",0));
            scene.Commit();RefreshEffectSequences();clock.Duration=captureTime+1;clock.Seek(captureTime);scene.SetTime(captureTime);
            viewport.InvalidateRender();log.Add("memory after building GPU meshes: "+Memory());
            var missingModels=scene.Diagnostics.Where(d=>d.StartsWith("Missing model",StringComparison.Ordinal)).ToArray();
            if(missingModels.Length>0)throw new FileNotFoundException(string.Join("; ",missingModels));

            // Free camera. The orbit camera looks from FocusPosition + Forward * distance at FocusPosition, so the eye is
            // that point and Forward is the reverse of the view direction.
            double yawRad=yaw*Math.PI/180,pitchRad=pitch*Math.PI/180;
            var direction=new V3((float)(Math.Sin(yawRad)*Math.Cos(pitchRad)),(float)(Math.Cos(yawRad)*Math.Cos(pitchRad)),(float)-Math.Sin(pitchRad));
            var eye=new V3((float)eyeValues[0],(float)eyeValues[1],(float)eyeValues[2]);
            var camera=new OrbitCamera{MinDistance=.01f,MaxDistance=1e7f};camera.distance=1;camera.Forward=-direction;
            camera.right=V3.Normalize(V3.Cross(camera.Forward,V3.UnitZ));camera.upPlane=V3.Normalize(V3.Cross(camera.right,camera.Forward));
            camera.FocusPosition=eye+direction;viewport.camera=camera;
            double aspect=width/(double)height,fovV=2*Math.Atan(Math.Tan(fovH*Math.PI/360)/aspect)*180/Math.PI;
            viewport.FieldOfViewYDegrees=(float)fovV;
            if(viewport.Model.meshes.Count==0)throw new InvalidDataException("Nothing drawable loaded: every NIF failed or has no visible shapes (see the scene lines).");

            // Wait until every texture has been uploaded, so no "Texturing..." frame is captured.
            var watch=Stopwatch.StartNew();
            // Only a repaint per pass: textures upload on render ticks. Re-posing every pass (SetTime + InvalidateRender) re-skinned
            // and re-uploaded every vertex each time, and the driver kept the orphaned buffers: gigabytes on a large level.
            int pass=0;
            do{viewport.UpdateRequired=true;viewport.Invalidate();await Task.Delay(100);CheckMemory("while loading textures");if(Environment.GetEnvironmentVariable("FO4_PREVIEW_VIEW_TRACE")=="1"&&pass++<30)log.Add($"  pass {pass}: textures ready {viewport.Model.TexturesReady}, {Memory()}");}
            while(!(viewport.Model.TexturesReady&&viewport.Model.Can_Render)&&watch.Elapsed.TotalSeconds<timeout);
            if(!viewport.Model.TexturesReady)throw new TimeoutException($"Textures were still loading after {timeout:0} s.");
            if(!viewport.Model.Can_Render)throw new InvalidOperationException("The scene did not become renderable.");
            await Task.Delay(200);
            // Far plane: the farthest corner of the scene from the eye. Measured after frames have run: a frame applies each
            // placement to its meshes and their bounds, so before it the bounds are the NIFs' own, near the origin.
            // The engine's GetSceneBounds reads each mesh's own geometry bounds without its placement, so take every
            // mesh's bounds through its current transform (hidden ones too: water is hidden from the engine pass).
            V3 low=new(float.MaxValue),high=new(float.MinValue);
            foreach(var m in viewport.Model.meshes){
                // Sky statics draw at the far plane whatever their size: they do not extend it.
                if(scene.IsSkyMesh(m))continue;
                var lo=m.MeshData.Meshgeometry.Minv;var hi=m.MeshData.Meshgeometry.Maxv;if(lo.X>hi.X)continue;
                for(int corner=0;corner<8;corner++){
                    var w=V3.TransformPosition(new V3((float)((corner&1)==0?lo.X:hi.X),(float)((corner&2)==0?lo.Y:hi.Y),(float)((corner&4)==0?lo.Z:hi.Z)),m.MeshData.Transform);
                    if(float.IsFinite(w.X)&&float.IsFinite(w.Y)&&float.IsFinite(w.Z)){low=V3.ComponentMin(low,w);high=V3.ComponentMax(high,w);}
                }
            }
            if(low.X>high.X){low=eye-new V3(1000);high=eye+new V3(1000);}
            float far=new[]{low.X,high.X}.SelectMany(x=>new[]{low.Y,high.Y}.SelectMany(y=>new[]{low.Z,high.Z}.Select(z=>(new V3(x,y,z)-eye).Length))).Max()*1.05f+10;
            scene.MinimumFarPlane=far;viewport.FarPlaneExtension=far;viewport.UpdateProjection(true);
            viewport.UpdateRequired=true;viewport.Invalidate();await Task.Delay(150);
            log.Add("memory after textures: "+Memory());

            var meshes=viewport.Model.meshes;
            long vertexCount=meshes.Sum(m=>(long)m.VertexCount),triangleCount=meshes.Sum(m=>(long)(m.MeshData.Meshgeometry.Indices?.Length??0)/3);
            log.Add($"geometry: {vertexCount:N0} vertices, {triangleCount:N0} triangles");
            // Water planes (BSWaterShaderProperty) draw through WaterRenderer, the game's water shader.
            log.Add($"water shapes drawn: {scene.DrawnWaterSurfaces}");
            if(scene.Sky!=null){
                log.Add($"sky: gradient drawn, sky static shapes drawn: {scene.DrawnSkyStatics}, fog drawn: {(scene.FogDrawn?"yes":"no")}");
                if(scene.SkyTexturesUsed.Count>0)log.Add("sky static textures (full size): "+string.Join(", ",scene.SkyTexturesUsed));
                skyFailures.AddRange(scene.SkyTexturesMissing.Select(t=>"sky static texture did not load: "+t));
                // Single-sided statics lose their back faces as in game: a dome wound to face outward shows nothing from inside.
                foreach(var (shape,f) in scene.SkyFacing){
                    log.Add($"sky static {shape}: {f.Facing:N0} of {f.Total:N0} triangles face the eye ({(f.DoubleSided?"double-sided, all drawn":"single-sided, the rest culled as in game")})");
                    if(!f.DoubleSided&&f.Total>0&&f.Facing==0)skyFailures.Add($"sky static {shape}: no triangle faces the eye, so the game culls the whole shape (its winding faces outward; flip it or set SLSF2 Double_Sided)");
                }
            }
            {
                // Where the water surfaces lie, for checking placements (Water2048.nif is not centred on its origin).
                V3 wl=new(float.MaxValue),wh=new(float.MinValue);
                foreach(var m in meshes.Where(m=>m.MeshData.Shape?.NifShader is NiflySharp.Blocks.BSWaterShaderProperty&&m.MeshData.Meshgeometry.Vertices!=null))
                    foreach(var v in m.MeshData.Meshgeometry.Vertices){var w=V3.TransformPosition(new V3((float)v.X,(float)v.Y,(float)v.Z),m.MeshData.Transform);wl=V3.ComponentMin(wl,w);wh=V3.ComponentMax(wh,w);}
                if(wl.X<=wh.X)log.Add(FormattableString.Invariant($"water extent: x {wl.X:F0}..{wh.X:F0}, y {wl.Y:F0}..{wh.Y:F0}, z {wl.Z:F0}..{wh.Z:F0}"));
            }
            if(scene.ShaderlessShapesSkipped>0)log.Add($"shapes without a shader property left out (the game draws none): {scene.ShaderlessShapesSkipped}");
            if(scene.EditorMarkersSkipped>0)log.Add($"EditorMarker shapes left out (the game never draws them): {scene.EditorMarkersSkipped}");
            if(scene.WaterTypesDrawn.Count>0)log.Add("water types: "+string.Join(", ",scene.WaterTypesDrawn.OrderBy(t=>t.Key,StringComparer.OrdinalIgnoreCase).Select(t=>$"{t.Key} ({t.Value})"))+$"; {scene.WaterTypes?.Count??0} types read from {string.Join(", ",scene.WaterTypes?.PluginsRead??[])}");
            if(scene.WaterShaderFlagSets.Count>0)log.Add("water shader flags: "+string.Join("; ",scene.WaterShaderFlagSets.Select(f=>$"{f.Key} ({f.Value})")));
            if(scene.WaterFlowmapsUsed.Count>0)log.Add("water flowmaps: "+string.Join(", ",scene.WaterFlowmapsUsed));
            var noDiffuse=meshes.Where(m=>!scene.IsSkyMesh(m)&&m.MeshData.Material.MaterialBase is {} b&&!b.IsBGEM()&&b.Diffuse_or_Base_Texture is {Length:>0}&&m.MeshData.Material.DiffuseTexture_ID==0)
                .Select(m=>$"{m.MeshData.Shape.ShapeName}: {m.MeshData.Material.MaterialBase.Diffuse_or_Base_Texture}").Distinct().ToArray();
            // An effect shader with no base texture draws its BaseColor as a solid sheet, and one with no palette loses
            // its recolour: either makes the picture wrong, so a missing effect texture fails the capture.
            // Sky statics are drawn by the sky pass, which loads their textures itself (sky failures below).
            var noEffectTexture=meshes.Where(m=>!scene.IsSkyMesh(m)&&m.MeshData.Material.MaterialBase is {} b&&b.IsBGEM()).SelectMany(m=>{
                var material=m.MeshData.Material;var b=material.MaterialBase;var missing=new List<string>();
                if(b.Diffuse_or_Base_Texture is {Length:>0}&&material.DiffuseTexture_ID==0)missing.Add($"{m.MeshData.Shape.ShapeName}: base {b.Diffuse_or_Base_Texture}");
                if(b.GreyscaleTexture is {Length:>0}&&material.GreyscaleTexture_ID==0)missing.Add($"{m.MeshData.Shape.ShapeName}: palette {b.GreyscaleTexture}");
                return missing;
            }).Distinct().ToArray();
            using(var image=viewport.CaptureBitmap()){
                if(image==null||image.Width!=width||image.Height!=height)throw new InvalidOperationException("The capture did not come back at the requested size.");
                image.Save(output,System.Drawing.Imaging.ImageFormat.Png);
            }
            if(colorsPath!=null){
                viewport.FlatShapeColors=true;
                try{using var flat=viewport.CaptureBitmap();flat.Save(colorsPath,System.Drawing.Imaging.ImageFormat.Png);}
                finally{viewport.FlatShapeColors=false;}
            }
            log.Add(FormattableString.Invariant($"eye {eye.X:F1},{eye.Y:F1},{eye.Z:F1}; yaw {yaw:F1}; pitch {pitch:F1}; fov {fovH:F1} horizontal ({fovV:F2} vertical); size {width}x{height}; far plane {far:F0}"));
            self.Refresh();
            log.Add($"{placed.Count} NIF(s), {meshes.Count} shapes, {scene.TruePbrShapes()} True PBR shapes; textures ready after {watch.Elapsed.TotalSeconds:F1} s");
            log.Add(FormattableString.Invariant($"textures capped at {(maxTexture>0?maxTexture.ToString():"full size")}; peak committed memory {self.PeakPagedMemorySize64/1073741824.0:F1} GB, private now {self.PrivateMemorySize64/1073741824.0:F1} GB, managed heap {GC.GetGCMemoryInfo().HeapSizeBytes/1073741824.0:F1} GB, live managed {GC.GetTotalMemory(true)/1073741824.0:F1} GB (maxmem {(maxMemoryGb>0?maxMemoryGb.ToString("0.#",invariant)+" GB":"off")})"));
            log.Add($"shapes whose diffuse did not load: {noDiffuse.Length}");log.AddRange(noDiffuse.Select(n=>"  "+n));
            log.Add($"effect-shader textures that did not load: {noEffectTexture.Length}");log.AddRange(noEffectTexture.Select(n=>"  "+n));
            log.AddRange(scene.Diagnostics.Distinct().Select(d=>"scene: "+d));
            if(Environment.GetEnvironmentVariable("FO4_PREVIEW_VIEW_TRACE")=="1"){
                log.AddRange(scene.FramingDiagnostics().Select(d=>"trace: "+d));
                foreach(var m in meshes){
                    var b=m.MeshData.Material.MaterialBase;var colors=m.MeshData.Meshgeometry.VertexColors;
                    string vc=colors is {Length:>0}?FormattableString.Invariant($"vertex alpha {colors.Min(c=>c.W):F2}..{colors.Max(c=>c.W):F2}"):"no vertex colours";
                    log.Add(FormattableString.Invariant($"trace: {m.MeshData.Shape?.ShapeName}: blend {b?.AlphaBlendMode}, test {b?.AlphaTest} ref {b?.AlphaTestRef}, {vc}, det {m.MeshData.Transform.Determinant:G4}, skinned {m.MeshData.Shape?.IsSkinned}, shader flags {(m.MeshData.Shape?.NifShader as NiflySharp.Blocks.BSLightingShaderProperty)?.ShaderFlags_SSPF1} / {(m.MeshData.Shape?.NifShader as NiflySharp.Blocks.BSLightingShaderProperty)?.ShaderFlags_SSPF2}"));
                }
            }
            if(skyFailures.Count>0){log.Add($"sky failures: {skyFailures.Count}");log.AddRange(skyFailures.Select(f=>"  "+f));}
            if(noEffectTexture.Length>0||skyFailures.Count>0){
                var reasons=new List<string>();
                if(noEffectTexture.Length>0)reasons.Add($"{noEffectTexture.Length} effect-shader texture(s) did not load"+(basePath==null?"; vanilla effect textures need base=<game Data folder>":""));
                if(skyFailures.Count>0)reasons.Add($"{skyFailures.Count} sky static(s) or sky texture(s) missing");
                string reason=string.Join("; ",reasons);
                log.Add("FAIL "+reason);Console.Error.WriteLine("FAIL "+reason);Environment.ExitCode=1;
            }
            else log.Add("PASS "+output+(colorsPath!=null?" and "+colorsPath:""));
        }catch(Exception ex){log.Add("FAIL "+ex.Message);log.Add(ex.ToString());Console.Error.WriteLine("FAIL "+ex.Message);Environment.ExitCode=1;}
        finally{try{
            if(savedRig is {} rigBefore){Config_App.Current.SetActiveLights(rigBefore);Config_App.Current.Setting_LightsFollowCamera=savedFollow;}
            File.WriteAllLines(logPath,log);
            // FO4_PREVIEW_VIEW_HOLD_SECONDS keeps the finished run alive, for attaching a memory snapshot tool.
            if(double.TryParse(Environment.GetEnvironmentVariable("FO4_PREVIEW_VIEW_HOLD_SECONDS"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double hold))await Task.Delay(TimeSpan.FromSeconds(hold));}finally{Close();}}
    }
    // A reference's placement as a row-vector matrix: scale, then rotation Rx Ry Rz (NiMatrix3::SetEulerAnglesXYZ,
    // world = R local), then the position.
    static System.Numerics.Matrix4x4 ReferencePlacement(double[] position,double[] angles,double scale)
    {
        double cx=Math.Cos(angles[0]),sx=Math.Sin(angles[0]),cy=Math.Cos(angles[1]),sy=Math.Sin(angles[1]),cz=Math.Cos(angles[2]),sz=Math.Sin(angles[2]);
        double[,] rx={{1,0,0},{0,cx,sx},{0,-sx,cx}},ry={{cy,0,-sy},{0,1,0},{sy,0,cy}},rz={{cz,sz,0},{-sz,cz,0},{0,0,1}};
        double[,] Multiply(double[,] a,double[,] b){var r=new double[3,3];for(int i=0;i<3;i++)for(int j=0;j<3;j++)for(int k=0;k<3;k++)r[i,j]+=a[i,k]*b[k,j];return r;}
        var m=Multiply(Multiply(rx,ry),rz);
        // Column-vector R becomes its transpose for System.Numerics' row vectors.
        return new System.Numerics.Matrix4x4(
            (float)(m[0,0]*scale),(float)(m[1,0]*scale),(float)(m[2,0]*scale),0,
            (float)(m[0,1]*scale),(float)(m[1,1]*scale),(float)(m[2,1]*scale),0,
            (float)(m[0,2]*scale),(float)(m[1,2]*scale),(float)(m[2,2]*scale),0,
            (float)position[0],(float)position[1],(float)position[2],1);
    }
    // Renders two effect NIFs for other projects' preview sheets. Arguments: an output folder, the two NIFs (the same
    // file twice is fine) and a Data folder holding their textures. It writes original_sample.png, original_wrapped.png,
    // corrected_sample.png, corrected_wrapped.png and validation.txt, and exits 1 when an effect does not show or its
    // clock does not loop. Environment: FO4_PREVIEW_EFFECT_CAPTURE_TIME (seconds, default 0.934), FO4_PREVIEW_EFFECT_CAPTURE_DISTANCE
    // (camera distance, default 350), FO4_PREVIEW_EFFECT_CAPTURE_FOCUS_ORIGIN=1 (look at 0, 0, 100) and
    // FO4_PREVIEW_EFFECT_CAPTURE_AUTOMOUNT=1 (mount the folder above the NIF's meshes folder, not the Data argument). The
    // older FO4_PREVIEW_CLOUD_SMOKE_* names and the switch --cloud-effect-alpha-smoke still work.
    // More settings (2026-11-08): PBR=1 (True PBR shading), BUDGET=<particles> (preview particle budget), ENVMAP=<cubemap
    // game path> and ENV_INTENSITY (what True PBR surfaces reflect), BACKGROUND=<colour name> (flat background),
    // YAW and PITCH (degrees, the orbit camera's; default 45 and 65), EXTRA=<nif>@<seconds>;... (more NIFs spawned with
    // the first at their own offsets) and BLOOM=<strength> (an LDR bloom over the saved images).
    static string? CaptureSetting(string name)=>Environment.GetEnvironmentVariable("FO4_PREVIEW_EFFECT_CAPTURE_"+name) is {Length:>0} value?value:Environment.GetEnvironmentVariable("FO4_PREVIEW_CLOUD_SMOKE_"+name);
    static float? CaptureNumber(string name)=>float.TryParse(CaptureSetting(name),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var value)?value:null;
    async Task EffectCapture(string folder,string original,string corrected,string dataRoot)
    {
        Directory.CreateDirectory(folder);var log=new List<string>();
        double sampleTime=double.TryParse(CaptureSetting("TIME"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var requestedTime)?requestedTime:.934;
        // Effect captures with True PBR shading and a larger particle budget (the session file is not read in this mode).
        if(CaptureSetting("PBR")=="1")viewport.TruePbr=true;
        if(int.TryParse(CaptureSetting("BUDGET"),out int captureBudget)&&captureBudget>0){particleBudget.Value=Math.Clamp(captureBudget,0,65535);ParticleNif.PreviewBudget=(int)particleBudget.Value;}
        float cameraDistance=float.TryParse(CaptureSetting("DISTANCE"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var requestedDistance)?requestedDistance:350;
        // The environment True PBR shapes reflect: set before the NIF loads, its path joins each PBR material's textures.
        if(CaptureSetting("ENVMAP") is {} envmap){viewport.PbrEnvironmentCubemap=Assets.Normalize(envmap);log.Add("PBR environment cubemap "+viewport.PbrEnvironmentCubemap);}
        if(CaptureNumber("ENV_INTENSITY") is float envIntensity)viewport.PbrEnvironmentIntensity=envIntensity;
        var extras=(CaptureSetting("EXTRA")??"").Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(entry=>{
            int at=entry.LastIndexOf('@');
            return at>0&&double.TryParse(entry[(at+1)..],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double offset)?(entry[..at],offset):(entry,0.0);
        }).ToList();
        float? bloom=CaptureNumber("BLOOM");
        // The capture saves viewer preferences when it closes: the background is put back afterwards.
        string backgroundBefore=Config_App.Current.Setting_BackColorName;int fadeBefore=Config_App.Current.Setting_BackFade;
        if(CaptureSetting("BACKGROUND") is {} background){
            if(!Color.FromName(background).IsKnownColor)log.Add("BACKGROUND "+background+" is not a known colour name; kept "+backgroundBefore);
            else{Config_App.Current.Setting_BackColorName=background;Config_App.Current.Setting_BackFade=0;viewport.InvalidateRender();log.Add("background "+background);}
        }
        void Aim(){
            if(CaptureNumber("YAW") is null&&CaptureNumber("PITCH") is null)return;
            var focus=viewport.camera.FocusPosition;
            viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(CaptureNumber("YAW")??45,CaptureNumber("PITCH")??65);viewport.camera.FocusPosition=focus;
        }
        void Save(Bitmap image,string file){if(bloom is float strength&&strength>0)ImageBloom.Apply(image,strength);image.Save(file);}
        try{
            Size=new Size(1500,950);
            if(CaptureSetting("AUTOMOUNT")=="1"){
                await EnsureEffectDataRoot(original);
                log.Add("Direct NIF auto-mounted "+string.Join(";",assets.Roots));
            }else await Mount(dataRoot,false);
            // BASE=<game Data folder>: its .ba2 archives fill in what the mounted folder lacks (vanilla cubemaps for
            // ENVMAP, vanilla effect textures); files in the mounted folder win.
            if(CaptureSetting("BASE") is {} baseFolder){
                if(!Directory.Exists(baseFolder))throw new DirectoryNotFoundException("BASE folder not found: "+baseFolder);
                var (archives,files)=await Task.Run(()=>assets.AddFallbackArchives(baseFolder));
                log.Add($"base: {files:N0} files from {archives} archive(s) in {baseFolder}");
            }
            if(viewport.PbrEnvironmentCubemap.Length>0&&!assets.Exists(viewport.PbrEnvironmentCubemap))log.Add("WARNING ENVMAP "+viewport.PbrEnvironmentCubemap+" was not found (a vanilla cubemap needs BASE=<game Data folder>)");
            foreach(var (label,path) in new[]{("original",original),("corrected",corrected)}){
                PreviewParticle(path,double.PositiveInfinity,extras);clock.Pause();followCamera.Checked=false;scene.FollowScene=false;
                log.Add(label+": duration "+clock.Duration.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+"; loop "+clock.Loop+(extras.Count>0?"; extra NIFs "+string.Join(", ",extras.Select(e=>FormattableString.Invariant($"{Path.GetFileName(e.Item1)} at {e.Item2:0.###} s"))):""));
                // A clock outside 0.1-60 s means the authored duration was not read. (It was 1-4 s, which made callers
                // squeeze longer spells into 3.9 s copies.)
                if(clock.Duration<.1||clock.Duration>60)throw new InvalidDataException("Effect clock did not match the authored duration.");
                clock.Seek(sampleTime);scene.SetTime(sampleTime);scene.Frame();Aim();log.Add(label+": camera "+viewport.camera.FocusPosition+" distance "+viewport.camera.distance);if(CaptureSetting("FOCUS_ORIGIN")=="1")viewport.camera.FocusPosition=new OpenTK.Mathematics.Vector3(0,0,100);viewport.camera.distance=cameraDistance;viewport.UpdateProjection(true);await Task.Delay(250);
                // Ready or fail: a frame taken while the NIF or its textures load is the "Loading..." card (exit code 3).
                await WaitRenderReady(CaptureNumber("READY_TIMEOUT")??180,label);
                using(var image=viewport.CaptureBitmap()){if(!viewport.Model.TexturesReady)throw new NotReadyException(label+": textures were still loading at the sample frame");Save(image,Path.Combine(folder,label+"_sample.png"));}
                log.AddRange(scene.Diagnostics.Take(10));
                log.Add(label+": visible meshes "+scene.VisibleEffectMeshes);
                log.AddRange(viewport.Model.meshes.Where(m=>!m.MeshData.Shape.RenderHide).Take(30).Select(m=>label+": visible "+m.MeshData.Shape.ShapeName+" textures "+string.Join(";",m.MeshData.Material.Textures_Path_List.Where(t=>t.Length>0).Distinct())));
                // True PBR shapes: the features each asks for, read the way Community Shaders reads them.
                log.AddRange(viewport.Model.meshes.Where(m=>m.MeshData.Material.MaterialBase?.IsTruePbr()==true).Select(m=>(m.MeshData.Shape.ShapeName,m.MeshData.Material.MaterialBase.TruePbrSummary())).Distinct().Take(40).Select(p=>label+": True PBR "+p.Item1+": "+p.Item2));
                if(scene.VisibleEffectMeshes==0)throw new InvalidDataException(label+": no visible effect shapes.");
                double wrapped=PlaybackClock.Normalize(clock.Duration+sampleTime,clock.Duration,true);
                if(Math.Abs(wrapped-sampleTime)>1e-6)throw new InvalidDataException("Clock failed to wrap at effect duration.");
                clock.Seek(wrapped);scene.SetTime(wrapped);scene.Frame();if(CaptureSetting("FOCUS_ORIGIN")=="1")viewport.camera.FocusPosition=new OpenTK.Mathematics.Vector3(0,0,100);viewport.camera.distance=cameraDistance;viewport.UpdateProjection(true);await Task.Delay(150);
                await WaitRenderReady(CaptureNumber("READY_TIMEOUT")??180,label+" wrapped");
                using(var image=viewport.CaptureBitmap())Save(image,Path.Combine(folder,label+"_wrapped.png"));
                clock.Seek(clock.Duration-.04);clock.Play();await Task.Delay(110);TickPlayback();clock.Pause();
                log.Add(label+": live rollover time "+clock.Time.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
                // The live-loop check was written for 1-4 s test NIFs; outside that it is reported, not failed, since the
                // sample images above are already complete.
                // Looping means the clock came back round instead of stopping at the end. How far past 0 it got depends on how
                // long the 110 ms wait really took, which stretches on a loaded machine, so only "stopped at the end" fails.
                if(clock.Time>=clock.Duration-.05){if(extras.Count==0&&clock.Duration>=1&&clock.Duration<=4)throw new InvalidDataException("Live effect preview did not loop.");log.Add("WARNING live effect preview did not roll over within 110 ms (duration "+clock.Duration.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" s)");}
            }
        }catch(NotReadyException ex){log.Add("NOT READY "+ex.Message);Environment.ExitCode=3;}
        catch(Exception ex){log.Add("FAIL "+ex);Environment.ExitCode=1;}
        finally{
            Config_App.Current.Setting_BackColorName=backgroundBefore;Config_App.Current.Setting_BackFade=fadeBefore;
            try{File.WriteAllLines(Path.Combine(folder,"validation.txt"),log);}finally{Close();}
        }
    }
    // Follows one bone through clips on the live session: its transform relative to a reference bone at every frame,
    // whether the animation's pose has an entry for it, and how much that relative transform changes.
    // Arguments: bone, reference bone, then HKX paths (or library path suffixes). Writes track-bone.txt.
    async Task TrackBone(string[] arguments)
    {
        var log=new List<string>();
        try{
            string boneName=arguments[0],referenceName=arguments[1];
            var state=JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(ToolSessionPath()))!;
            await ApplySettings(state with {FollowCamera=false,QueuePlaying=false,Clip=null});
            timer.Stop();clock.Pause();
            log.Add($"skeleton: {scene.Skeleton.SkeletonDictionary.Count} bones, skeleton HKX {scene.SkeletonHkx}");
            if(scene.Skeleton.SkeletonDictionary.TryGetValue(boneName,out var b0))log.Add($"{boneName} parent chain: "+string.Join(" <- ",Enumerable.Range(0,6).Select(i=>{var x=b0;for(int k=0;k<i&&x!=null;k++)x=x.Parent;return x?.BoneName;}).TakeWhile(n=>n!=null)));
            foreach(string target in arguments.Skip(2)){
                var entry=assets.Clips.FirstOrDefault(c=>c.Path.EndsWith(Path.GetFileName(target),StringComparison.OrdinalIgnoreCase)&&(File.Exists(target)?assets.Source(c.Path).Equals(Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase):true))??assets.Clips.FirstOrDefault(c=>c.Path.EndsWith(Path.GetFileName(target),StringComparison.OrdinalIgnoreCase));
                if(entry==null&&File.Exists(target))entry=assets.Drop(target);
                if(entry==null){log.Add("== not in the library: "+target);continue;}
                await SelectClip(entry);clock.Pause();timer.Stop();
                log.Add($"== {entry.Path} ({clip!.Duration:F3} s, {clip.Frames} frames, {clip.Tracks} tracks)");
                var pose=scene.PoseAt(0,"track");
                try{
                    var anim=HkxObjectGraphParser_Class.BuildGraph(HkxPackfileParser_Class.Parse(clip.Segments?[0].Clip.Bytes??clip.Bytes)).Animaciones().First();
                    var skeletonGraph=HkxObjectGraphParser_Class.BuildGraph(HkxPackfileParser_Class.Parse(HkxTagfile.EnsurePackfile(assets.Read(scene.SkeletonHkx))));
                    var embedded=HkxObjectGraphParser_Class.BuildGraph(HkxPackfileParser_Class.Parse(clip.Segments?[0].Clip.Bytes??clip.Bytes)).EsqueletoDeAnimacion();if(embedded!=null)log.Add($"   the clip embeds its own skeleton: {embedded.Name}, {embedded.Bones.Count} bones");var skeletonBones=(embedded??skeletonGraph.EsqueletoDeAnimacion())?.Bones.Select(x=>x.Name).ToList()??[];
                    var bindingList=anim.Binding?.TransformTrackToBoneIndices??[];var names=anim.TrackNames;int tracks=anim.Animacion.NumberOfTransformTracks;
                    log.Add($"   raw: {tracks} tracks, binding {(bindingList.Count==0?"none (track i = bone i)":bindingList.Count+" entries")}, {names.Count} annotation-track names, skeleton.hkx {skeletonBones.Count} bones");
                    int mismatches=0;for(int i=0;i<Math.Min(names.Count,tracks);i++){int boneIndex=bindingList.Count>i?bindingList[i]:i;string bn=boneIndex>=0&&boneIndex<skeletonBones.Count?skeletonBones[boneIndex]:"?";if(names[i].Length>0&&!names[i].Equals(bn,StringComparison.OrdinalIgnoreCase)){mismatches++;if(mismatches<=6)log.Add($"   track {i}: named {names[i]} but bound to skeleton bone {bn}");}}
                    log.Add($"   track-name / bone mismatches: {mismatches}");
                    for(int i=0;i<tracks;i++){
                        int boneIndex=bindingList.Count>i?bindingList[i]:i;string bn=boneIndex>=0&&boneIndex<skeletonBones.Count?skeletonBones[boneIndex]:"?";string tn=i<names.Count?names[i]:"";
                        if(!bn.Contains("weapon",StringComparison.OrdinalIgnoreCase)&&!tn.Contains("weapon",StringComparison.OrdinalIgnoreCase)&&!bn.Contains("R Hand",StringComparison.OrdinalIgnoreCase))continue;
                        var frames0=Enumerable.Range(0,anim.NumFrames).Select(f=>anim.GetTransform(f,i)).Where(v=>v!=null).ToList();
                        double R(int k)=>frames0.Max(v=>v![k])-frames0.Min(v=>v![k]);
                        log.Add(FormattableString.Invariant($"   track {i} -> bone {bn} (named {tn}): T range {R(0):F4}/{R(1):F4}/{R(2):F4}, quat range {R(4):F4}/{R(5):F4}/{R(6):F4}/{R(7):F4}; frame0 T ({frames0[0]![0]:F3},{frames0[0]![1]:F3},{frames0[0]![2]:F3}) q ({frames0[0]![4]:F3},{frames0[0]![5]:F3},{frames0[0]![6]:F3},{frames0[0]![7]:F3}); mask {anim.GetMask(0,i)}"));
                    }
                }catch(Exception ex){log.Add("   raw read failed: "+ex.Message);}
                log.Add($"   pose entries: {pose?.Transforms.Count}; has {boneName}: {pose?.Transforms.ContainsKey(boneName)}; has {referenceName}: {pose?.Transforms.ContainsKey(referenceName)}");
                if(!scene.Skeleton.SkeletonDictionary.TryGetValue(boneName,out var bone)||!scene.Skeleton.SkeletonDictionary.TryGetValue(referenceName,out var reference)){log.Add("   bone missing from the skeleton");continue;}
                var rows=new List<(double T,OpenTK.Mathematics.Vector3d Offset,OpenTK.Mathematics.Vector3d Euler,OpenTK.Mathematics.Vector3d LocalT,OpenTK.Mathematics.Vector3d LocalE)>();
                int frames=Math.Max(2,(int)Math.Round(clip.Duration*30));
                for(int f=0;f<=frames;f++){
                    double t=clip.Duration*f/frames;scene.SetTime(t);
                    var relative=bone.GetGlobalTransform.ToMatrix4d()*reference.GetGlobalTransform.ToMatrix4d().Inverted();
                    var local=bone.LocaLTransform.ToMatrix4d();
                    static OpenTK.Mathematics.Vector3d Euler(OpenTK.Mathematics.Matrix4d m){var q=m.ExtractRotation();var e=q.ToEulerAngles();return e*(180/Math.PI);}
                    rows.Add((t,relative.ExtractTranslation(),Euler(relative),local.ExtractTranslation(),Euler(local)));
                }
                double Range(Func<OpenTK.Mathematics.Vector3d,double> pick,IEnumerable<OpenTK.Mathematics.Vector3d> values){var v=values.Select(pick).ToList();return v.Max()-v.Min();}
                var offsets=rows.Select(r=>r.Offset).ToList();var eulers=rows.Select(r=>r.Euler).ToList();
                log.Add($"   {boneName} relative to {referenceName} over {rows.Count} frames: offset range X {Range(v=>v.X,offsets):F3} Y {Range(v=>v.Y,offsets):F3} Z {Range(v=>v.Z,offsets):F3} units; rotation range {Range(v=>v.X,eulers):F2} / {Range(v=>v.Y,eulers):F2} / {Range(v=>v.Z,eulers):F2} degrees");
                foreach(var r in rows.Where((_,i)=>i%Math.Max(1,rows.Count/8)==0))log.Add(FormattableString.Invariant($"   t {r.T:F3}: offset ({r.Offset.X:F2}, {r.Offset.Y:F2}, {r.Offset.Z:F2}) rot ({r.Euler.X:F1}, {r.Euler.Y:F1}, {r.Euler.Z:F1}) | local T ({r.LocalT.X:F2}, {r.LocalT.Y:F2}, {r.LocalT.Z:F2}) rot ({r.LocalE.X:F1}, {r.LocalE.Y:F1}, {r.LocalE.Z:F1})"));
                if(pose!=null&&pose.Transforms.TryGetValue(boneName,out var raw0)){
                    var samples=Enumerable.Range(0,frames+1).Select(f=>scene.PoseAt(clip.Duration*f/frames,"track")!.Transforms[boneName]).ToList();
                    log.Add(FormattableString.Invariant($"   raw pose {boneName}: X {samples.Min(p=>p.X):F3}..{samples.Max(p=>p.X):F3} Y {samples.Min(p=>p.Y):F3}..{samples.Max(p=>p.Y):F3} Z {samples.Min(p=>p.Z):F3}..{samples.Max(p=>p.Z):F3} yaw {samples.Min(p=>p.Yaw):F2}..{samples.Max(p=>p.Yaw):F2} pitch {samples.Min(p=>p.Pitch):F2}..{samples.Max(p=>p.Pitch):F2} roll {samples.Min(p=>p.Roll):F2}..{samples.Max(p=>p.Roll):F2}"));
                }
            }
        }catch(Exception ex){log.Add("FAILED: "+ex);Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"track-bone.txt"),log);}finally{Close();}}
    }
    // Frames for an animated picture, played in real time so effects run as they do on screen.
    // Arguments: a scene file, an output folder, seconds to record, then options: fps=15, warm=1.5 (seconds played
    // before recording), clip=<part of a clip path>, queue=<part>|<part>|..., precision, skeleton, smp, colliders, bones, window (the
    // whole window, not the viewport alone), tab=<index>, follow, subject=<0..2>, rotate=<dx>,<dy>, zoom=<steps>,
    // speed=<rate>, size=<width>x<height>, camera=game|look (animated camera from the Camera3rd [Cam3] bone: the game's
    // offset on the normal camera, or looking through the bone) and cameraevents (gate it by the clip's camera annotations).
    // restart replays the clip from 0 after the warm-up; sky=day and nogrid give a bright backdrop.
    // Frames are frame_0000.png and up; frames.txt holds the real frame rate.
    async Task FramesCapture(string[] arguments)
    {
        string output=Path.GetFullPath(arguments[1]);Directory.CreateDirectory(output);var log=new List<string>();
        var invariant=System.Globalization.CultureInfo.InvariantCulture;
        string? Option(string name)=>arguments.Skip(3).FirstOrDefault(a=>a.StartsWith(name+"=",StringComparison.OrdinalIgnoreCase))?[(name.Length+1)..];
        bool Flag(string name)=>arguments.Skip(3).Any(a=>a.Equals(name,StringComparison.OrdinalIgnoreCase));
        double Number(string name,double fallback)=>double.TryParse(Option(name),System.Globalization.NumberStyles.Float,invariant,out double value)?value:fallback;
        try{
            foreach(string old in Directory.GetFiles(output,"frame_*.png"))File.Delete(old);
            var size=(Option("size")??"1600x1000").Split('x');Size=new Size(int.Parse(size[0],invariant),int.Parse(size[1],invariant));
            await RestoreFile(Path.GetFullPath(arguments[0]));
            ClipEntry Find(string part)=>assets.Clips.First(c=>c.Path.Contains(part,StringComparison.OrdinalIgnoreCase));
            if(Option("clip") is {} wanted)await SelectClip(Find(wanted));
            if(Option("queue") is {} parts){foreach(string part in parts.Split('|'))AddToQueue(Find(part));inspectorTabs!.SelectedTab=queueTab;await PlayQueue();}
            if(Option("tab") is {} tab)inspectorTabs!.SelectedIndex=int.Parse(tab,invariant);
            showSkeleton.Checked=Flag("skeleton");
            // A recording never plays the clip's sounds out loud.
            playSounds.Checked=false;soundPlayer.StopAll();
            if(Option("speed")!=null)speed.Value=(decimal)Number("speed",1);
            if(Option("subject")!=null)cameraSubject.SelectedIndex=(int)Number("subject",1);
            followCamera.Checked=Flag("follow");scene.FollowScene=Flag("follow");
            // sky=day: a clear daylight gradient behind the scene (blue overhead, pale horizon, sand below), no fog, for judging
            // translucent effects against a bright background. nogrid hides the floor for this capture only (not saved).
            if(Option("sky") is {} skyName){
                if(!skyName.Equals("day",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("sky= takes day");
                scene.Sky=new SkyState{Upper=new(.36f,.62f,.90f),Horizon=new(.86f,.92f,.97f),Lower=new(.80f,.74f,.60f),Fog=false};
            }
            if(Flag("nogrid"))scene.ShowFloor=false;
            
            clock.Seek(0);scene.SetTime(0);scene.Frame();
            if(Option("rotate") is {} turn){var t=turn.Split(',');viewport.camera.Rotate(float.Parse(t[0],invariant),float.Parse(t[1],invariant));}
            if(Option("zoom")!=null)viewport.Zoom((float)Number("zoom",0));
            double fps=Number("fps",15),seconds=double.Parse(arguments[2],invariant);bool window=Flag("window");
            clock.Seek(0);clock.Play();await Task.Delay((int)(Number("warm",1.5)*1000));
            if(Flag("restart")){clock.Seek(0);clock.Play();scene.SetTime(clock.Time);viewport.InvalidateRender();await Task.Yield();}
            var watch=System.Diagnostics.Stopwatch.StartNew();int frames=(int)Math.Round(seconds*fps);
            var trailLog=new List<string>();var frameStates=new List<(double Time,bool Busy,bool Playing)>();
            for(int i=0;i<frames;i++){
                double due=i/fps*1000;if(watch.Elapsed.TotalMilliseconds<due)await Task.Delay(Math.Max(1,(int)(due-watch.Elapsed.TotalMilliseconds)));else await Task.Yield();
                // Bring the scene to the clock before each frame instead of relying on the pacer alone.
                TickPlayback();
                Bitmap frame;
                if(window){
                    frame=new Bitmap(Width,Height);DrawToBitmap(frame,new Rectangle(Point.Empty,Size));
                    using var view=viewport.CaptureBitmap();var origin=viewport.PointToScreen(Point.Empty);
                    using var g=Graphics.FromImage(frame);g.DrawImage(view,origin.X-Left,origin.Y-Top,viewport.Width,viewport.Height);
                }else frame=viewport.CaptureBitmap();
                using(frame)frame.Save(Path.Combine(output,$"frame_{i:0000}.png"));
                foreach(string line in scene.TrailStatus)trailLog.Add($"frame {i:0000} at {clock.Time:0.000} s: {line}");
                frameStates.Add((scene.Time,busy,clock.Playing));
            }
            double real=frames/watch.Elapsed.TotalSeconds;
            log.Add(real.ToString("F3",invariant));log.Add($"{frames} frames in {watch.Elapsed.TotalSeconds:F2} s, asked {fps} fps; clip {clipTitle.Text}, duration {clock.Duration:F2} s, {scene.ParticleSystems} particle systems");
            foreach(string d in scene.Diagnostics.Where(d=>d.StartsWith("Missing")).Take(8))log.Add(d);
            if(scene.AnimatedCamera!=AnimatedCameraMode.Off)log.Add(scene.AnimatedCameraStatus);
            // A capture whose scene never advanced shows one pose in every frame; say so instead of passing silently.
            if(frameStates.Count>1){
                var first=frameStates[0];var lastState=frameStates[^1];int stuck=frameStates.Count(f=>f.Busy);
                log.Add(FormattableString.Invariant($"clip time {first.Time:0.000} s at the first frame, {lastState.Time:0.000} s at the last; {stuck} frame(s) taken while the window was busy, playing at the first frame {first.Playing}"));
                if(frameStates.Max(f=>f.Time)-frameStates.Min(f=>f.Time)<1e-6&&clock.Duration>seconds*.1)log.Add("WARNING: the clip time never changed during the capture, so every frame shows the same pose");
            }
            foreach(string line in trailLog)log.Add(line);
        }catch(Exception ex){log.Add("FAILED: "+ex);Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(output,"frames.txt"),log);}finally{Close();}}
    }
    // Writes every annotation of each HKX (time, track, text) to annotations.txt beside the exe.
    void DumpAnnotations(string[] files)
    {
        var lines=new List<string>();
        foreach(string file in files){
            try{var c=AnimationClip.Load(File.ReadAllBytes(file));lines.Add($"== {file} ({c.Duration:F4} s, {c.Events.Count} annotations)");lines.AddRange(c.Events.Select(e=>$"{e.Time,9:F4}  track {e.Track}  {e.Text}"));}
            catch(Exception ex){lines.Add($"== {file}: {ex.Message}");}
        }
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"annotations.txt"),lines);
    }
    static string ToolSessionPath()
    {
        string? chosen=Environment.GetEnvironmentVariable("FO4_PREVIEW_SESSION_FILE");if(!string.IsNullOrWhiteSpace(chosen))return chosen;
        // A build inside the source tree (bin or Portable) reads the tree's Portable session; a copied Portable folder reads its own.
        try{return Path.Combine(ParticleTests.VerificationProjectRoot(),"Portable","session.json");}
        catch(InvalidOperationException){return Path.Combine(AppContext.BaseDirectory,"session.json");}
    }
    async Task ModSweep(string sourceSubstring){
        string output=Path.Combine(AppContext.BaseDirectory,"mod-sweep");Directory.CreateDirectory(output);
        var rows=new List<string>{"clip,duration,presented,distinct_times,worst_gap_ms,max_particles,max_drawn,max_radius,max_seek_ms,effects,texture_failures,note"};
        try{
            var state=JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(ToolSessionPath()))!;
            await ApplySettings(state with {Clip=null,Effects=true,Speed=1,FollowCamera=false,GridFloor=true});
            var entries=assets.Clips.Where(c=>assets.Source(c.Path).Contains(sourceSubstring,StringComparison.OrdinalIgnoreCase)).OrderBy(c=>c.Path,StringComparer.OrdinalIgnoreCase).ToArray();
            int limit=int.TryParse(Environment.GetEnvironmentVariable("FO4_PREVIEW_SWEEP_LIMIT"),out int l)?l:int.MaxValue;
            double seconds=double.TryParse(Environment.GetEnvironmentVariable("FO4_PREVIEW_SWEEP_SECONDS"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double s)?s:1.5;
            foreach(var entry in entries.Take(limit)){
                string note="";int presented=0;var times=new HashSet<double>();double worstGap=0,lastPresent=-1;int maxParticles=0,maxDrawn=0;double maxRadius=0,maxSeek=0;
                var watch=Stopwatch.StartNew();
                void Observe(){presented++;times.Add(Math.Round(scene.Time,4));double now=watch.Elapsed.TotalMilliseconds;if(lastPresent>=0)worstGap=Math.Max(worstGap,now-lastPresent);lastPresent=now;
                    maxParticles=Math.Max(maxParticles,scene.ParticleCount);maxDrawn=Math.Max(maxDrawn,scene.DrawnParticles);
                    foreach(var system in scene.ParticleInstances){maxSeek=Math.Max(maxSeek,system.LastSeekMs);foreach(var p in system.Simulation.Particles)maxRadius=Math.Max(maxRadius,p.Radius);}}
                try{
                    // FO4_PREVIEW_SWEEP_NOFRAME=1 keeps whatever camera a plain library selection produces, to check the automatic framing.
                    int subject=int.TryParse(Environment.GetEnvironmentVariable("FO4_PREVIEW_SWEEP_SUBJECT"),out int chosen)?Math.Clamp(chosen,0,2):1;
                    followCamera.Checked=false;scene.FollowScene=false;if(cameraSubject.SelectedIndex!=subject)cameraSubject.SelectedIndex=subject;
                    await SelectClip(entry);clock.Pause();clock.Seek(0);scene.SetTime(0);if(Environment.GetEnvironmentVariable("FO4_PREVIEW_SWEEP_NOFRAME")!="1")scene.Frame();
                    note=FormattableString.Invariant($"camera distance {viewport.camera.distance:F0}; meshes {viewport.Model.meshes.Count}; pooled {scene.PooledEffectCues} cues in {scene.PooledEffectInstances} instances; oversized {scene.OversizedEffectMeshes}");
                    viewport.BeforeSceneFrame+=Observe;watch.Restart();clock.Play();timer.Start();
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(seconds,clip!.Duration+.2)));
                    clock.Pause();viewport.BeforeSceneFrame-=Observe;
                    double mid=Math.Min(clip.Duration*.55,clip.Duration);scene.SetTime(mid);if(subject!=1){scene.Frame();note+=FormattableString.Invariant($"; mid-clip framing distance {viewport.camera.distance:F0}, oversized excluded {scene.OversizedEffectMeshes}");}
                    using(var shot=viewport.CaptureBitmap())shot.Save(Path.Combine(output,Path.GetFileNameWithoutExtension(entry.Path)+"-"+Path.GetFileName(Path.GetDirectoryName(entry.Path))+".png"));
                    if(presented<5||times.Count<3)note="PLAYBACK STALLED "+note;
                }catch(Exception ex){note="ERROR "+ex.Message.Replace(',',';').Replace('\n',' ');}
                int textureFailures=scene.Diagnostics.Count(d=>d.StartsWith("Particle texture "));
                rows.Add(FormattableString.Invariant($"{entry.Path.Replace(',',';')},{clip?.Duration??0:F3},{presented},{times.Count},{worstGap:F1},{maxParticles},{maxDrawn},{maxRadius:F1},{maxSeek:F2},{cues.Count},{textureFailures},{note}"));
                File.WriteAllLines(Path.Combine(output,"sweep.csv"),rows);
                File.AppendAllText(Path.Combine(output,"diagnostics.txt"),"=== "+entry.Path+"\n"+string.Join("\n",scene.Diagnostics.Where(d=>d.StartsWith("Particle texture ")||d.Contains("no alpha property")||d.Contains("Missing")))+"\n");
            }
        }catch(Exception ex){File.WriteAllText(Path.Combine(output,"failure.txt"),ex.ToString());Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(output,"sweep.csv"),rows);}finally{Close();}}
    }
    async Task ClipProfile(string clipSuffix,string outputName){
        var rows=new List<string>{"time,pose_ms,frame_ms,update_ms,simulation_ms,effect_draw_ms,particles,drawn"};
        string output=Path.Combine(AppContext.BaseDirectory,"clip-profile",outputName);Directory.CreateDirectory(output);
        try{
            var state=JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(ToolSessionPath()))!;
            await ApplySettings(state with {Clip=null,Effects=true,Speed=1,FollowCamera=false,GridFloor=true});
            var entry=assets.Clips.First(c=>c.Path.EndsWith(clipSuffix,StringComparison.OrdinalIgnoreCase));
            await SelectClip(entry);clock.Pause();viewport.PlayingAnimation=false;timer.Stop();followCamera.Checked=false;scene.FollowScene=false;
            scene.SetTime(0);cameraSubject.SelectedIndex=1;scene.Frame();viewport.camera.distance*=1.6f;
            File.WriteAllText(Path.Combine(output,"effects.txt"),detail.Text+"\n\n"+events.Text+"\n\n"+diagnostics.Text);
            var systems=new List<string>();
            foreach(string name in (Environment.GetEnvironmentVariable("FO4_PREVIEW_PROFILE_HIDE")??"").Split(';',StringSplitOptions.RemoveEmptyEntries))scene.HiddenSystems.Add(name.Trim());
            if(Environment.GetEnvironmentVariable("FO4_PREVIEW_PROFILE_NOEFFECTS")=="1"){effectToggle.Checked=false;scene.ShowEffects=false;}
            var extraTimes=(Environment.GetEnvironmentVariable("FO4_PREVIEW_PROFILE_TIMES")??"").Split(';',StringSplitOptions.RemoveEmptyEntries).Select(v=>double.Parse(v,System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            foreach(double at in extraTimes){scene.SetTime(at);using var shot=viewport.CaptureBitmap();shot.Save(Path.Combine(output,FormattableString.Invariant($"at-{at:0.000}.png")));systems.Add($"--- at {at:F3}");systems.AddRange(scene.FramingDiagnostics());}
            int frames=(int)Math.Ceiling(clip!.Duration*30);
            for(int i=0;i<=frames;i++){
                // InvalidateRender runs the engine pose pipeline as live playback does, so captured poses are current.
                double t=i/30d;var watch=Stopwatch.StartNew();scene.SetTime(t);viewport.InvalidateRender();double pose=watch.Elapsed.TotalMilliseconds;watch.Restart();
                using(var rendered=viewport.CaptureBitmap()){if(i%10==0)rendered.Save(Path.Combine(output,$"frame-{i:000}.png"));}
                rows.Add(FormattableString.Invariant($"{t:F6},{pose:F4},{watch.Elapsed.TotalMilliseconds:F4},{scene.LastUpdateMs:F4},{scene.LastSimulationMs:F4},{scene.LastEffectDrawMs:F4},{scene.ParticleCount},{scene.DrawnParticles}"));
                if(i%10==0){systems.Add($"--- t={t:F3}");systems.AddRange(scene.FramingDiagnostics());File.WriteAllLines(Path.Combine(output,"frames.csv"),rows);await Task.Delay(1);}
            }
            File.WriteAllLines(Path.Combine(output,"systems.txt"),systems);
            File.WriteAllLines(Path.Combine(output,"profile-buckets.txt"),ParticleSimulation.Profile.OrderByDescending(p=>p.Value).Select(p=>$"{p.Value*1000.0/Stopwatch.Frequency,10:F1} ms  {p.Key}"));
        }catch(Exception ex){File.WriteAllText(Path.Combine(output,"failure.txt"),ex.ToString());Environment.ExitCode=1;}
        finally{try{File.WriteAllLines(Path.Combine(output,"frames.csv"),rows);}finally{Close();}}
    }
    // Plays a clip from the saved session for a few seconds the way the window does and writes what was presented:
    // frames per second, the gaps between them, the time each part of a tick took, and how the clip bound.
    async Task PlaybackProbe(string clipSuffix,double seconds){
        var log=new List<string>();string output=Path.Combine(AppContext.BaseDirectory,"playback-probe");Directory.CreateDirectory(output);
        var presents=new List<double>();var renders=new List<double>();var watch=new Stopwatch();var renderWatch=new Stopwatch();
        void Before(){presents.Add(watch.Elapsed.TotalMilliseconds);renderWatch.Restart();}
        void After(OpenTK.Mathematics.Matrix4 _){renders.Add(renderWatch.Elapsed.TotalMilliseconds);}
        try{
            var state=JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(ToolSessionPath()))!;
            await ApplySettings(state with {Clip=null,FollowCamera=false});
            var entry=assets.Clips.FirstOrDefault(c=>c.Path.EndsWith(clipSuffix.Replace('/','\\'),StringComparison.OrdinalIgnoreCase));
            if(entry==null){File.WriteAllLines(Path.Combine(output,"clips.txt"),assets.Clips.Select(c=>c.Path));throw new InvalidDataException($"No clip ends with {clipSuffix}; clips.txt lists all {assets.Clips.Count}");}
            await SelectClip(entry);
            // FO4_PREVIEW_PROBE_RACE picks a race by editor ID after the clip, as a user choosing one from the list does.
            if(Environment.GetEnvironmentVariable("FO4_PREVIEW_PROBE_RACE") is {Length:>0} raceId){races.SelectedItem=races.Items.Cast<GameRecord>().First(r=>r.EditorId.Equals(raceId,StringComparison.OrdinalIgnoreCase));log.Add("status after race change: "+status.Text);}
            // FO4_PREVIEW_PROBE_PBR=1 ticks the True PBR box; FO4_PREVIEW_PROBE_CLOSE=<factor> moves the camera closer for after.png.
            if(double.TryParse(Environment.GetEnvironmentVariable("FO4_PREVIEW_PROBE_CLOSE"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double close)){followCamera.Checked=false;scene.FollowScene=false;cameraSubject.SelectedIndex=1;scene.Frame();viewport.camera.distance*=(float)close;}
            log.Add($"clip: {entry.Path}");log.Add($"race: {races.SelectedItem}");log.Add($"skeleton HKX: {scene.SkeletonHkx}; {scene.Skeleton.SkeletonDictionary.Count} NIF bones");
            log.Add($"bound: {(scene.Session==null?"no":$"yes, {scene.Session.TrackCount} tracks, mapping {scene.Session.Diagnostics.MappingStrategy}")}");
            log.AddRange(scene.Diagnostics.Select(d=>"scene: "+d));
            clock.Pause();clock.Seek(0);await Task.Delay(300);
            ticks.Clear();ticksOn=true;viewport.BeforeSceneFrame+=Before;viewport.AfterSceneFrame+=After;watch.Restart();clock.Play();
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            clock.Pause();viewport.BeforeSceneFrame-=Before;viewport.AfterSceneFrame-=After;
            double elapsed=watch.Elapsed.TotalMilliseconds;
            using(var shot=viewport.CaptureBitmap())shot?.Save(Path.Combine(output,"after.png"));
            var gaps=presents.Zip(presents.Skip(1),(a,b)=>b-a).OrderBy(g=>g).ToArray();
            double Pct(double[] v,double p)=>v.Length==0?0:v[Math.Min(v.Length-1,(int)(p*v.Length))];
            log.Add(FormattableString.Invariant($"presented {presents.Count} frames in {elapsed/1000:F2} s = {presents.Count*1000/elapsed:F1} FPS"));
            log.Add(FormattableString.Invariant($"gap ms: median {Pct(gaps,.5):F1}, p90 {Pct(gaps,.9):F1}, max {(gaps.Length>0?gaps[^1]:0):F1}"));
            var render=renders.OrderBy(r=>r).ToArray();log.Add(FormattableString.Invariant($"scene draw ms: median {Pct(render,.5):F2}, p90 {Pct(render,.9):F2}"));
            log.Add(FormattableString.Invariant($"ticks that did work: {ticks.Count}"));
            foreach(var part in ticks.SelectMany(t=>t).GroupBy(p=>p.Part)){var v=part.Select(p=>p.Ms).OrderBy(x=>x).ToArray();log.Add(FormattableString.Invariant($"  {part.Key,-10} median {Pct(v,.5):F3} ms, p90 {Pct(v,.9):F3} ms"));}
        }catch(Exception ex){log.Add("FAILED: "+ex);Environment.ExitCode=1;}
        finally{ticks.Clear();ticksOn=false;File.WriteAllLines(Path.Combine(output,"playback-probe.txt"),log);Close();}
    }
    // Per-tick cost of each part of TickPlayback, collected only by the playback probe.
    readonly List<List<(string Part,double Ms)>> ticks=[];bool ticksOn;
    async Task ParticleSmoke()
    {
        try{
            string root=Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_ROOT")??Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,@"..\..\..\..\particle-fixtures"));
            string model=Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_NIF")??Path.Combine(root,@"meshes\previewer\fountain.nif");
            await Mount(root,false);
            string? overlay=Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_OVERLAY");if(overlay!=null)await Mount(overlay,true);
            PreviewParticle(model);clock.Pause();
            if(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_BIND_SOURCES")=="1"){
                foreach(var item in scene.MeshEmitters.Where(p=>p.BoundEmitterMeshes.Length==0)){
                    var source=scene.MeshEmitters.Where(p=>ReferenceEquals(p.Nif,item.Nif)).SelectMany(p=>p.BoundEmitterMeshes).FirstOrDefault();
                    if(source!=null)item.BindEmitterMeshes([source]);
                }
                scene.RefreshEmitterDiagnostics();scene.ResetParticles();
            }
            if(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_SIDE_VIEW")=="1"){
                clock.Seek(.5);scene.SetTime(.5);await Task.Delay(250);
                viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(45,15);scene.Frame();followCamera.Checked=false;scene.FollowScene=false;
            }
            if(float.TryParse(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_LOD"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var lodDistance))scene.SetParticleLodDistance(lodDistance);
            if(float.TryParse(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_CAMERA_DISTANCE"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var cameraDistance)&&float.IsFinite(cameraDistance)&&cameraDistance>0){followCamera.Checked=false;scene.FollowScene=false;viewport.camera.distance=cameraDistance;}
            var log=new List<string>{$"camera focus={viewport.camera.FocusPosition} distance={viewport.camera.distance}",
                "Explicit test binding: "+(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_BIND_SOURCES")=="1")};
            var smokeTimes=(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_TIMES")??"").Split(';',StringSplitOptions.RemoveEmptyEntries).Select(v=>double.Parse(v,System.Globalization.CultureInfo.InvariantCulture)).DefaultIfEmpty(double.NaN).ToArray();
            foreach(double time in double.IsNaN(smokeTimes[0])?new[]{.2,.5,1d,2d,4d}:smokeTimes){
                clock.Seek(time);scene.SetTime(time);await Task.Delay(250);
                using var bitmap=viewport.CaptureBitmap();
                bitmap.Save(Path.Combine(AppContext.BaseDirectory,$"particles-{time:0.0}.png"));
                if(time==.2)File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"particle-meshes.txt"),viewport.Model.meshes.Select(m=>$"{m.MeshData.Shape.NifShape.Name}: hidden={m.MeshData.Shape.RenderHide}; flags={m.MeshData.Shape.NifShape.Flags_ui}; alpha={m.MeshData.Material.MaterialBase.Alpha}; threshold={m.MeshData.Material.MaterialBase.AlphaTestRef}; min={m.BoundsMin}; max={m.BoundsMax}; transform={m.MeshData.Transform}; textures={string.Join(";",m.MeshData.Material.Textures_Path_List)}"));
                log.Add($"{time:F2}s systems={scene.ParticleSystems} live={scene.ParticleCount} drawn={scene.DrawnParticles}");
                if(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_TIMES")!=null)log.AddRange(scene.FramingDiagnostics().Where(l=>l.StartsWith("Particles")).Select(l=>"    "+l));
                if(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_EXPECT_LIGHTING_UV")=="1"){
                    var litMeshes=viewport.Model.meshes.Where(m=>m.MeshData.Shape.NifShader is NiflySharp.Blocks.BSLightingShaderProperty).ToArray();
                    if(litMeshes.Length==0)throw new InvalidDataException("Expected lighting-shader meshes");
                    int validatedLighting=0;
                    foreach(var mesh in litMeshes.Where(scene.SubmittedForDrawing)){
                        var shader=(NiflySharp.Blocks.BSLightingShaderProperty)mesh.MeshData.Shape.NifShader;var material=mesh.MeshData.Material.MaterialBase;
                        if(Math.Abs(material.VOffset-shader.UVOffset.V)>1e-6||Math.Abs(material.UOffset-shader.UVOffset.U)>1e-6||Math.Abs(material.Alpha-shader.Alpha)>1e-6)
                            throw new InvalidDataException($"Lighting material at {time}: {mesh.MeshData.Shape.NifShape.Name}: UV {material.UOffset},{material.VOffset} vs {shader.UVOffset.U},{shader.UVOffset.V}; alpha {material.Alpha} vs {shader.Alpha}; hidden={mesh.MeshData.Shape.RenderHide}");
                        validatedLighting++;
                        log.Add($"PASS Lighting material upload: {mesh.MeshData.Shape.NifShape.Name}; VOffset={material.VOffset}; alpha={material.Alpha}");
                    }
                    if(time==.2&&validatedLighting==0)throw new InvalidDataException("No visible or refractive lighting material was validated");
                }
                if(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_EXPECT_MESH_VISIBILITY")=="1"){
                    if(scene.ParticleCount==0||viewport.Model.meshes.Count!=0||
                        (time==.2?scene.DrawnParticles!=0:scene.DrawnParticles<=0||scene.DrawnParticles>=scene.ParticleCount))
                        throw new InvalidDataException("Visibility fixture must hide young instances and draw only the authored age window");
                    log.Add("PASS Mesh visibility draws only the authored particle-age window without standalone template geometry.");
                }
                if(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_EXPECT_MESH")=="1"){
                    if(scene.ParticleCount==0||scene.DrawnParticles!=scene.ParticleCount||viewport.Model.meshes.Count!=0)throw new InvalidDataException("Mesh fixture must draw one geometry instance per live particle and no standalone template");
                    log.Add("PASS Mesh instance count equals live particle count; no standalone template mesh is drawn.");
                }

            }
            if(Environment.GetEnvironmentVariable("FO4_PREVIEW_PARTICLE_TEST_REPLAY")=="1"){
                followCamera.Checked=false;scene.FollowScene=false;
                clock.Seek(.5);scene.SetTime(.5);await Task.Delay(250);using(var first=viewport.CaptureBitmap())first.Save(Path.Combine(AppContext.BaseDirectory,"particles-replay-a.png"));
                clock.Seek(.1);scene.SetTime(.1);await Task.Delay(50);clock.Seek(.5);scene.SetTime(.5);await Task.Delay(250);using(var replay=viewport.CaptureBitmap())replay.Save(Path.Combine(AppContext.BaseDirectory,"particles-replay-b.png"));
                if(!File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"particles-replay-a.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"particles-replay-b.png"))))throw new InvalidDataException("Fixed-camera particle rewind did not reproduce the rendered image");
                log.Add("PASS Fixed-camera backward seek reproduces the particle render byte for byte.");
            }
            UpdateDiagnostics();log.Add(diagnostics.Text);log.Add(scene.ParticleDebug);
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"particle-render.txt"),log);
        }catch(Exception ex){ShowError(ex);File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"particle-render.txt"),"FAILED: "+ex);Environment.ExitCode=1;}
        finally{Close();}
    }
}





