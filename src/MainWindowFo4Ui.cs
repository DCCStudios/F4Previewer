using FO4_Base_Library;

namespace FO4Preview;

// The window's controls: toolbar, animation library, viewport with transport, inspector tabs and the side panel
// (camera, character, armor, weapon, extra meshes and effects).
public sealed partial class MainWindow
{
    // Mod Organizer 2 profile picker, shown in the toolbar when the opened instance has more than one profile.
    readonly ComboBox profiles=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=230,Visible=false,Margin=new Padding(3,7,3,3)};
    readonly Label profileLabel=new(){Text="MO2 profile",AutoSize=true,Padding=new Padding(10,10,0,0),Visible=false};
    // Third person body, or the first person arms on the _1stPerson skeleton.
    readonly ComboBox bodyView=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=310};
    readonly CheckBox headParts=new(){Text="Head parts (race defaults)",Checked=true,AutoSize=true};
    readonly Panel skinSwatch=new(){Width=28,Height=22,BorderStyle=BorderStyle.FixedSingle,Margin=new Padding(3,8,3,3)};
    Color? skinTone;
    readonly CheckBox fpCamera=new(){Text="First person camera",AutoSize=true,Enabled=false};
    readonly TrackBar viewmodelFov=new(){Minimum=30,Maximum=140,Value=80,TickFrequency=10,SmallChange=1,LargeChange=5,Width=310,AutoSize=false,Height=32};
    readonly Label viewmodelFovLabel=new(){AutoSize=true,Text="Viewmodel FOV 80"};
    readonly NumericUpDown worldFov=new(){Minimum=30,Maximum=140,Value=80,Width=62};
    readonly CheckBox autoFpCamera=new(){Text="Use first person camera\nfor first-person clips",Checked=true,AutoSize=true};
    readonly CheckBox cameraShake=new(){Text="Camera shake (CameraShake annotations)",Checked=true,AutoSize=true};
    readonly Label cameraNote=new(){AutoSize=true,MaximumSize=new Size(330,0)};
    // Shown above the library while "Clips for this weapon" limits it.
    readonly Label libraryFilterNote=new(){Dock=DockStyle.Fill,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    readonly Panel libraryFilterBar=new(){Dock=DockStyle.Top,Height=32,Visible=false};
    int sideWidth=310;

    void BuildUi()
    {
        var toolbar=new FlowLayoutPanel(){Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(8),WrapContents=true};
        var openMenu=new ContextMenuStrip();
        openMenu.Items.Add("Data folder, MO2 instance folder or mod folder…",null,async(_,_)=>await ChooseMount(false));
        openMenu.Items.Add("ModOrganizer.ini…",null,async(_,_)=>await ChooseInstanceFile());
        Button? open=null;open=Button("Open Data…",()=>openMenu.Show(open!,new Point(0,open!.Height)));
        toolbar.Controls.AddRange([open,Button("Add mod folder…",async()=>await ChooseMount(true)),Button("Load order…",ChoosePlugins),profileLabel,profiles,Button("Restore session",async()=>await Restore()),Button("Scenes...",PresetMenu),Button("Reset",()=>ResetPreview()),Button("Add HKX…",ChooseAnimation),Button("Lighting…",Lighting),Button("Frame  F",scene.Frame)]);
        profiles.SelectedIndexChanged+=async(_,_)=>{if(!selecting&&!busy&&assets.Instance is {} instance&&profiles.SelectedItem is string name&&!name.Equals(instance.Profile,StringComparison.OrdinalIgnoreCase))await Mount(instance.IniPath+"|"+name,false);};
        var outer=new SplitContainer(){Dock=DockStyle.Fill,FixedPanel=FixedPanel.Panel1,SplitterWidth=6};
        outer.Panel1.Padding=new Padding(10);
        var library=new SplitContainer{Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,FixedPanel=FixedPanel.Panel2,SplitterWidth=7};outer.Panel1.Controls.Add(library);
        var showAll=Button("Show all",ClearLibraryFilter);showAll.Dock=DockStyle.Right;showAll.Margin=new Padding(0);
        libraryFilterBar.Controls.Add(libraryFilterNote);libraryFilterBar.Controls.Add(showAll);
        library.Panel1.Controls.Add(tree);library.Panel1.Controls.Add(libraryFilterBar);library.Panel1.Controls.Add(search);
        library.Panel1.Controls.Add(new Label {Text="ANIMATION LIBRARY · drop HKX files here",Dock=DockStyle.Top,Height=34});
        sources.Dock=DockStyle.Fill;library.Panel2.Controls.Add(sources);
        library.Panel2.Controls.Add(new Label{Text="LOADED SOURCES · later folders win",Dock=DockStyle.Top,Height=30,TextAlign=ContentAlignment.BottomLeft});
        var workspace=new SplitContainer(){Dock=DockStyle.Fill,FixedPanel=FixedPanel.Panel2,SplitterWidth=6};outer.Panel2.Controls.Add(workspace);
        var center=new SplitContainer(){Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,FixedPanel=FixedPanel.Panel2,SplitterWidth=6};
        workspace.Panel1.Controls.Add(center);center.Panel1.Controls.Add(viewport);
        center.Panel1.Controls.Add(cameraHint);
        var tabs=new ThemedTabControl(){Dock=DockStyle.Fill};
        Tab(tabs,"Clip & source",detail).Tag=Color.FromArgb(64,156,255);
        Tab(tabs,"Annotations",events).Tag=Color.FromArgb(72,201,140);
        diagnosticsTab=Tab(tabs,"Diagnostics",diagnostics);diagnosticsTab.Tag=Color.FromArgb(245,176,65);
        warningsTab=Tab(tabs,"Warnings",warnings);warningsTab.Tag=Color.FromArgb(235,96,96);warnings.Text="No warnings.";
        center.Panel2.Controls.Add(tabs);
        Control QueueSetting(string label,Control input){var group=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=new Padding(2)};group.Controls.Add(new Label{Text=label,AutoSize=true,Padding=new Padding(2,7,0,0)});group.Controls.Add(input);return group;}
        var queueButtons=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true};
        queueButtons.Controls.AddRange([Button("Add selected clips",()=>{var picked=tree.SelectedNode!=null?LibraryClips(tree.SelectedNode):[];if(picked.Length>0)AddToQueue(picked);else if(selected!=null)AddToQueue([selected]);}),Button("Remove",()=>EditQueue(i=>queue.RemoveAt(i),0)),Button("Up",()=>EditQueue(i=>{if(i>0)(queue[i-1],queue[i])=(queue[i],queue[i-1]);},-1)),Button("Down",()=>EditQueue(i=>{if(i<queue.Count-1)(queue[i+1],queue[i])=(queue[i],queue[i+1]);},1)),Button("Clear",()=>{queue.Clear();RefreshQueue();QueueChanged();}),Button("▶ Play queue",async()=>await PlayQueue()),QueueSetting("Blend (s)",queueBlend),(queueWindowButton=Button("Open in window",ToggleQueueWindow)),queueNote]);
        queueBody.Controls.Add(queueList);queueBody.Controls.Add(queueButtons);
        queueTab=new TabPage("Queue"){Padding=new Padding(8),Tag=Color.FromArgb(178,132,255)};queueTab.Controls.Add(queueBody);tabs.TabPages.Add(queueTab);inspectorTabs=tabs;RefreshQueue();
        // Drag a queued clip to reorder it, or drag a clip in from the library to insert it at that place.
        tree.ItemDrag+=(_,e)=>{if(e.Item is TreeNode node&&LibraryClips(node) is {Length:>0} picked)tree.DoDragDrop(picked,DragDropEffects.Copy);};
        queueList.MouseDown+=(_,e)=>{queueDragFrom=e.Button==MouseButtons.Left?queueList.IndexFromPoint(e.Location):-1;queueDragStart=e.Location;};
        queueList.MouseMove+=(_,e)=>{
            if(queueDragFrom<0||e.Button!=MouseButtons.Left)return;
            var size=SystemInformation.DragSize;
            if(Math.Abs(e.X-queueDragStart.X)<size.Width&&Math.Abs(e.Y-queueDragStart.Y)<size.Height)return;
            int from=queueDragFrom;queueDragFrom=-1;
            SetQueueDragState(from,-1);
            try{queueList.DoDragDrop(new QueueDrag(from),DragDropEffects.Move);}finally{SetQueueDragState(-1,-1);}
        };
        queueList.DragOver+=(_,e)=>{
            e.Effect=e.Data?.GetDataPresent(typeof(QueueDrag))==true?DragDropEffects.Move:e.Data?.GetDataPresent(typeof(ClipEntry[]))==true?DragDropEffects.Copy:DragDropEffects.None;
            SetQueueDragState(queueDragging,e.Effect==DragDropEffects.None?-1:QueueDropIndex(e.X,e.Y));
        };
        queueList.DragLeave+=(_,_)=>SetQueueDragState(queueDragging,-1);
        queueList.DrawItem+=(_,e)=>{if(e.Index>=0)DrawQueueItem(e.Graphics,e.Bounds,e.Index,(e.State&DrawItemState.Selected)!=0);};
        queueList.DragDrop+=(_,e)=>{
            SetQueueDragState(queueDragging,-1);
            int target=QueueDropIndex(e.X,e.Y);
            if(e.Data?.GetData(typeof(QueueDrag)) is QueueDrag drag)MoveQueueItem(drag.From,target);
            else if(e.Data?.GetData(typeof(ClipEntry[])) is ClipEntry[] picked)InsertIntoQueue(picked,target);
        };
        queueList.DoubleClick+=(_,_)=>{if(QueuePlaying&&queueList.SelectedIndex>=0&&queueList.SelectedIndex<clip!.Segments!.Count){double at=clip.Segments[queueList.SelectedIndex].Start;clock.Seek(at);scene.SetTime(at);viewport.InvalidateRender();}};

        // The side panel: one tab per subject, each a scrolling column of controls that follows the panel's width.
        var sideTabsControl=new ThemedTabControl(){Dock=DockStyle.Fill,Padding=new Point(16,8)};workspace.Panel2.Controls.Add(sideTabsControl);sideTabs=sideTabsControl;
        var stacks=new List<(Panel Side,FlowLayoutPanel Stack)>();
        FlowLayoutPanel stack=null!;
        void Page(string title,Color accent){
            var page=new TabPage(title){Tag=accent,Padding=new Padding(0)};var side=new Panel(){Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(12,4,12,12)};page.Controls.Add(side);
            stack=new FlowLayoutPanel(){Dock=DockStyle.Top,AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};side.Controls.Add(stack);
            stacks.Add((side,stack));sideTabsControl.TabPages.Add(page);
        }
        void FitSide(){
            var shown=sideTabsControl.SelectedTab?.Controls.OfType<Panel>().FirstOrDefault();if(shown==null||shown.ClientSize.Width<60)return;
            sideWidth=Math.Max(100,shown.ClientSize.Width-shown.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth);
            foreach(var (_,column) in stacks)ResponsiveLayout.Fit(column,sideWidth);FitAttachRows();
        }
        sideTabsControl.SizeChanged+=(_,_)=>FitSide();sideTabsControl.SelectedIndexChanged+=(_,_)=>FitSide();Shown+=(_,_)=>FitSide();
        void Labelled(string label,Control control) {stack.Controls.Add(new Label{Text=label,AutoSize=true,Margin=new Padding(0,13,0,6)});stack.Controls.Add(control);}
        FlowLayoutPanel Row(params Control[] controls){var row=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new Padding(0)};row.Controls.AddRange(controls);return row;}
        Label Note(string text)=>new(){Text=text,AutoSize=true,MaximumSize=new Size(310,0)};

        Page("Weapon",Color.FromArgb(245,176,65));
        Labelled("WEAPON · pick one to assemble it with its default mods",weaponSearch);
        BuildWeaponControls(stack,Row,Note);

        Page("Character",Color.FromArgb(64,156,255));
        var skeletonRow=Row(showSkeleton,bonesButton=Button("Bones…",OpenBonesWindow));
        BuildNpcControls(stack,Labelled,Row,Note);
        Labelled("CHARACTER",skeletonRow);stack.Controls.Add(races);sex.Items.AddRange(["Male","Female"]);sex.SelectedIndex=0;stack.Controls.Add(sex);
        bodyView.Items.AddRange(["Third person body","First person arms"]);bodyView.SelectedIndex=0;stack.Controls.Add(bodyView);stack.Controls.Add(headParts);
        stack.Controls.Add(Row(Button("Skin tone…",ChooseSkinTone),skinSwatch,Button("Default tone",()=>SetSkinTone(null))));
        BuildCharacterControls();
        Labelled("ARMOR · Fallout 4 biped slots",slot);slot.Items.Add(new SlotChoice(null,"All slots"));for(int i=0;i<32;i++)slot.Items.Add(new SlotChoice(i,Fo4Character.SlotNames[i].Length>2?Fo4Character.SlotNames[i]:Fo4Character.SlotNames[i]+" (unnamed)"));slot.SelectedIndex=0;((SearchableComboBox)armor).KeepFilter=true;
        stack.Controls.Add(armor);stack.Controls.Add(Button("Equip armor",Equip));
        Labelled("WORN ITEMS",equipped);stack.Controls.Add(Button("Remove selected",()=>{if(equipped.SelectedItem is GameRecord r){scene.UnequipFo4Armor(r);RebuildScene();}}));
        BuildClothControls(stack);
        Labelled("EXTRA MESHES",Row(Button("Add mesh…",ChooseMesh),Button("Skeleton NIF…",ChooseSkeleton)));

        Page("Camera",Color.FromArgb(72,201,140));
        Labelled("FIRST PERSON VIEW",fpCamera);stack.Controls.Add(viewmodelFovLabel);stack.Controls.Add(viewmodelFov);
        stack.Controls.Add(cameraShake);
        stack.Controls.Add(Row(new Label{Text="World FOV (floor and sky)",AutoSize=true,Padding=new Padding(0,7,0,0)},worldFov));stack.Controls.Add(autoFpCamera);stack.Controls.Add(cameraNote);
        stack.Controls.Add(Note("World FOV starts at 80 because in first person the game draws the world with the first-person FOV setting too. 70 (fDefaultWorldFOV) is the third-person default."));
        BuildCameraControls();
        Labelled("ORBIT CAMERA",followCamera);stack.Controls.Add(requireAlt);stack.Controls.Add(gridFloor);cameraSubject.Items.AddRange(["Frame whole scene","Frame character","Frame effects"]);cameraSubject.SelectedIndex=1;stack.Controls.Add(cameraSubject);

        Page("Lighting",Color.FromArgb(240,214,96));
        BuildLightingControls(stack,Labelled,Note);

        Page("Effects",Color.FromArgb(178,132,255));
        Labelled("EFFECT MESHES",Row(Button("Preview effect NIF…",async()=>await ChooseParticle()),Button("Emitter sources…",ChooseEmitterSources)));
        stack.Controls.Add(Row(Button("Add effect overlay…",ChooseEffectOverlay),Button("Clear effect overlays",()=>{effectOverlays.Clear();RebuildScene();})));
        stack.Controls.Add(Row(Button("Plugin visual effects…",ChooseReferenceEffect),Button("Impacts / explosions...",ChooseImpactEffect),Button("Clear played effects",ClearPlayedEffects)));
        Labelled("EFFECT SEQUENCE",effectSequence);effectSequence.Items.Add("Automatic");effectSequence.SelectedIndex=0;
        Labelled("PARTICLE BUDGET · live particles per system",particleBudget);
        particleBudget.ValueChanged+=(_,_)=>{ParticleNif.PreviewBudget=(int)particleBudget.Value;scene.ResetParticles();scene.SetTime(clock.Time);if(!busy&&!selecting)SaveSession();};
        stack.Controls.Add(Note("0 = the limit stored in the NIF only. Dropped births are listed in Diagnostics."));
        Labelled("PARTICLE LOD · normalized test distance",particleLod);
        particleLod.ValueChanged+=(_,_)=>scene.SetParticleLodDistance((float)particleLod.Value);
        stack.Controls.Add(Note("0 = full detail. Fixed test value; camera distance is not mapped automatically."));
        BuildOarUi(sideTabsControl);

        var transport=new TableLayoutPanel(){Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,RowCount=2,ColumnCount=1};
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));transport.RowStyles.Add(new RowStyle(SizeType.Absolute,64));transport.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var buttons=new FlowLayoutPanel(){Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(4),WrapContents=true};
        Control Setting(string label,Control input){var group=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=new Padding(2)};group.Controls.Add(new Label{Text=label,AutoSize=true,Padding=new Padding(2,7,0,0)});group.Controls.Add(input);return group;}
        buttons.Controls.AddRange([Button("▶ / Ⅱ",TogglePlay),Button("■",()=>{clock.Pause();clock.Seek(0);scene.SetTime(0);}),Button("‹",()=>SeekFrame(-1)),Button("›",()=>SeekFrame(1)),loop,rootMotion,effectToggle,playSounds,snapFrames,pairedPartner,Setting("Step FPS",fps),Setting("Speed",speed),timeLabel,clipTitle,additiveNote]);
        transport.Controls.Add(timeline,0,0);transport.Controls.Add(buttons,0,1);
        center.Panel1.Controls.Add(transport);
        Controls.Add(outer);Controls.Add(status);Controls.Add(toolbar);
        // The theme pass paints every control; the swatch shows the skin tone instead.
        Shown+=(_,_)=>skinSwatch.BackColor=skinTone??DefaultSkinTone;
        // A window that starts minimized or very small has no room for these positions and the setters throw. The
        // panels then keep their default split, and the handlers after this one (the start-up among them) still run.
        Shown+=(_,_)=>{try{library.Panel1MinSize=120;library.Panel2MinSize=110;library.SplitterDistance=Math.Max(120,library.Height-210);outer.SplitterDistance=380;workspace.SplitterDistance=Math.Max(450,workspace.Width-432);center.SplitterDistance=Math.Max(300,center.Height-235);}catch(Exception ex) when(ex is InvalidOperationException or ArgumentException){}};
    }
    TabControl? sideTabs;
    // One entry of the armor slot list; Bit is null for the All entry.
    sealed record SlotChoice(int? Bit,string Label){public override string ToString()=>Label;}
}
