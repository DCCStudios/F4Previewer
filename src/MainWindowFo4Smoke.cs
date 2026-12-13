using System.Diagnostics;
using System.Text.Json;
using FO4_Base_Library;

namespace FO4Preview;

// Start-up dispatch for the tool switches, and --fo4-ui-smoke.
//
// --fo4-ui-smoke <MO2 instance, ModOrganizer.ini or Data folder> [out=<folder>] [weapon=<EditorID>] [clip=<file name>]
// Drives the window through the handlers its controls call: opens the data, searches the library, picks the weapon,
// changes one attach point, limits the library to the weapon's clips, plays a third-person and a first-person
// reload, turns the first person camera on and moves the viewmodel FOV slider, saves a scene, resets and loads it
// back. Each step writes a picture of the whole window and one of the viewport to out=, and fo4-ui-smoke.json
// records what the controls showed. fo4-ui-smoke.txt lists the checks; a failed check gives exit code 1.
public sealed partial class MainWindow
{
    async Task StartUp(string[] args)
    {
        string[] After(string name)=>args.Skip(Array.IndexOf(args,name)+1).Where(a=>!a.StartsWith("--")).ToArray();
        // A switch with too few arguments ends the run with exit code 2 and a line on stderr.
        bool Has(string name,int count){if(After(name).Length>=count)return true;Console.Error.WriteLine($"{name} needs {count} argument(s) after it.");Environment.ExitCode=2;Close();return false;}
        if(args.Contains("--effect-frames")){int k=Array.IndexOf(args,"--effect-frames");if(args.Length<k+2||args[k+1].StartsWith("--")){Console.Error.WriteLine("--effect-frames needs a jobs file after it.");Environment.ExitCode=2;Close();return;}await EffectFrames(args[k+1]);return;}
        if(args.FirstOrDefault(a=>a is "--effect-capture" or "--cloud-effect-alpha-smoke") is {} capture){int j=Array.IndexOf(args,capture);if(args.Length<j+5){Console.Error.WriteLine(capture+" needs an output folder, two NIFs and a Data folder after it.");Environment.ExitCode=2;Close();return;}await EffectCapture(args[j+1],args[j+2],args[j+3],args[j+4]);return;}
        bool blocked;try{blocked=SmokeBlocked(args);}catch(Exception ex){ShowError(ex);Environment.ExitCode=2;blocked=true;}
        if(blocked){Close();return;}
        if(args.Contains("--fo4-ui-smoke")){await Fo4UiSmoke(After("--fo4-ui-smoke"));return;}
        if(args.Contains("--oar-ui-smoke")){await OarUiSmoke(After("--oar-ui-smoke"));return;}
        if(args.Contains("--fo4-character-smoke")){await Fo4CharacterSmoke(After("--fo4-character-smoke"));return;}
        if(args.Contains("--view-capture")){await ViewCapture(After("--view-capture"));return;}
        if(args.Contains("--dump-annotations")){DumpAnnotations(After("--dump-annotations"));Close();return;}
        if(args.Contains("--track-bone")){await TrackBone(After("--track-bone"));return;}
        if(args.Contains("--frames-capture")){await FramesCapture(After("--frames-capture"));return;}
        if(args.Contains("--playback-probe")){if(!Has("--playback-probe",1))return;int j=Array.IndexOf(args,"--playback-probe");await PlaybackProbe(args[j+1],args.Length>j+2&&double.TryParse(args[j+2],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double probeSeconds)?probeSeconds:4);return;}
        if(args.Contains("--clip-profile")){if(!Has("--clip-profile",2))return;var a=After("--clip-profile");await ClipProfile(a[0],a[1]);return;}
        if(args.Contains("--mod-sweep")){if(!Has("--mod-sweep",1))return;await ModSweep(After("--mod-sweep")[0]);return;}
        if(args.Contains("--sources-recent-smoke")){await SourcesRecentSmoke();return;}
        if(args.Contains("--scene-save-smoke")){await SceneSaveSmoke();return;}
        if(args.Contains("--scene-dialog-smoke")){await SceneDialogSmoke();return;}
        if(args.Contains("--refraction-smoke")){await RefractionSmoke();return;}
        if(args.Contains("--archive-order-smoke")){await ArchiveOrderSmoke();return;}
        if(args.Contains("--remote-cast-smoke")){await RemoteCastSmoke();return;}
        if(args.Contains("--camera-smoke")){await CameraSmoke();return;}
        if(args.Contains("--particle-smoke")){await ParticleSmoke();return;}
        int i=Array.IndexOf(args,"--data");if(i>=0 && args.Length>i+1)await Mount(args[i+1],false);
    }

    async Task Fo4UiSmoke(string[] arguments)
    {
        var invariant=System.Globalization.CultureInfo.InvariantCulture;
        string? Option(string name)=>arguments.LastOrDefault(a=>a.StartsWith(name+"=",StringComparison.OrdinalIgnoreCase))?[(name.Length+1)..];
        string source=arguments.FirstOrDefault(a=>!a.Contains('=')||Directory.Exists(a)||File.Exists(a.Split('|')[0]))??"";
        string output=Path.GetFullPath(Option("out")??Path.Combine(AppContext.BaseDirectory,"fo4-ui-smoke"));Directory.CreateDirectory(output);
        string weaponId=Option("weapon")??"HuntingRifle";string clipName=Option("clip")??"WPNReload.hkx";
        var log=new List<string>();var steps=new List<Dictionary<string,object?>>();var result=new Dictionary<string,object?>{["source"]=source,["weapon"]=weaponId,["clip"]=clipName,["steps"]=steps};
        bool failed=false;
        void Check(bool ok,string message){log.Add((ok?"PASS ":"FAIL ")+message);if(!ok)failed=true;}
        // The textures of a new scene load in the background; a picture taken before they are in shows grey meshes.
        async Task Settle(double timeout=90){
            var ready=Stopwatch.StartNew();
            do{viewport.UpdateRequired=true;viewport.Invalidate();await Task.Delay(100);}
            while((busy||!(viewport.Model.TexturesReady&&viewport.Model.Can_Render))&&ready.Elapsed.TotalSeconds<timeout);
            await Task.Delay(300);
        }
        async Task<Bitmap> View(){viewport.InvalidateRender();await Task.Delay(250);viewport.InvalidateRender();return viewport.CaptureBitmap();}
        // Share of the picture's pixels that differ from its top-left pixel: 0 for an empty viewport.
        static double Filled(Bitmap b){var back=b.GetPixel(2,2);int n=0,hit=0;for(int y=0;y<b.Height;y+=5)for(int x=0;x<b.Width;x+=5){var p=b.GetPixel(x,y);n++;if(Math.Abs(p.R-back.R)+Math.Abs(p.G-back.G)+Math.Abs(p.B-back.B)>24)hit++;}return n==0?0:(double)hit/n;}
        static double Difference(Bitmap a,Bitmap b){if(a.Size!=b.Size)return 1;long sum=0;int n=0;for(int y=0;y<a.Height;y+=5)for(int x=0;x<a.Width;x+=5){var p=a.GetPixel(x,y);var q=b.GetPixel(x,y);sum+=Math.Abs(p.R-q.R)+Math.Abs(p.G-q.G)+Math.Abs(p.B-q.B);n++;}return n==0?0:sum/(n*765.0);}
        object AttachRows()=>attachPanel.Controls.OfType<ComboBox>().Select(c=>new Dictionary<string,object?>{["point"]=(c.Tag as Fo4AttachPointInfo)?.EditorId,["name"]=(c.Tag as Fo4AttachPointInfo)?.Name,["selected"]=c.SelectedItem?.ToString(),["options"]=c.Items.Cast<object>().Select(o=>o.ToString()).ToArray()}).ToArray();
        Dictionary<string,object?> State()=>new(){
            ["title"]=Text,["status"]=status.Text,["selectedClip"]=selected?.Path,["clipTitle"]=clipTitle.Text,["time"]=Math.Round(clock.Time,4),["duration"]=Math.Round(clock.Duration,4),["stepFps"]=(double)fps.Value,["clipFps"]=clip?.Fps,["additive"]=clip?.Additive,["additiveNoteShown"]=additiveNote.Visible,
            ["skeletonHkx"]=scene.SkeletonHkx,["skeletonBones"]=scene.Skeleton.SkeletonDictionary.Count,["rig"]=clipRig==null?null:new Dictionary<string,object?>{["hkx"]=clipRig.Hkx,["nif"]=clipRig.Nif,["kind"]=clipRig.Kind,["found"]=clipRig.Found},
            ["race"]=(races.SelectedItem as GameRecord)?.EditorId,["sex"]=sex.SelectedItem?.ToString(),["perspective"]=bodyView.SelectedItem?.ToString(),["sceneFirstPerson"]=scene.FirstPerson,["actorModels"]=scene.Fo4Actor?.Models.ToArray(),
            ["worn"]=scene.Fo4Worn.Select(w=>w.EditorId).ToArray(),["weapon"]=weaponRecord?.EditorId,["weaponInfo"]=weaponInfo.Text,["weaponMods"]=weaponSelection?.Mods.Select(m=>records.All.GetValueOrDefault(m.OmodKey)?.EditorId??m.OmodKey).ToArray(),
            ["partsMounted"]=scene.WeaponParts.Select(p=>p.Model+(p.ParentNode==null?"":" on "+p.ParentNode)).ToArray(),["weaponIssues"]=weaponBuild?.Issues.Select(i=>i.Severity+": "+i.Class+": "+i.Detail).ToArray(),["attachRows"]=AttachRows(),
            ["weaponListShown"]=weaponList.Items.Count,["weaponRecords"]=weaponRows.Length,["weaponsWithoutModel"]=weaponRows.Count(r=>!r.HasModel),
            ["firstPersonCameraTicked"]=fpCamera.Checked,["firstPersonCameraEnabled"]=fpCamera.Enabled,["sceneFirstPersonCamera"]=scene.FirstPersonCamera,["firstPersonCameraStatus"]=scene.FirstPersonCameraStatus,["viewmodelFovSlider"]=viewmodelFov.Value,["viewmodelFovLabel"]=viewmodelFovLabel.Text,["sceneViewmodelFov"]=scene.ViewmodelFov,["worldFovBox"]=(double)worldFov.Value,["sceneWorldFov"]=scene.WorldFov,["cameraNote"]=cameraNote.Text,
            ["library"]=new Dictionary<string,object?>{["search"]=search.Text,["weaponFilter"]=libraryFolders?.ToArray(),["filterNote"]=libraryFilterBar.Visible?libraryFilterNote.Text:null,["clipsInLibrary"]=assets.Clips.Count,["clipsShown"]=libraryCount,["topNodes"]=tree.Nodes.Cast<TreeNode>().Select(n=>n.Text).ToArray(),["nodesCreated"]=CountNodes(tree.Nodes)},
            ["sources"]=sources.Items.Cast<object>().Select(o=>o.ToString()).ToArray(),["profilesShown"]=profiles.Visible,["profiles"]=profiles.Items.Cast<object>().Select(o=>o.ToString()).ToArray(),
            ["timings"]=new Dictionary<string,double>(Timings),["detail"]=detail.Text,["annotations"]=events.Text.Length>4000?events.Text[..4000]:events.Text,["activeAnnotations"]=Highlight.Active.OrderBy(k=>k).Select(k=>Highlight.Rows[k].Text).ToArray(),
            ["diagnostics"]=diagnostics.Text,["warnings"]=warnings.Text};
        async Task<Dictionary<string,object?>> Step(string name,bool window=true){
            await Task.Delay(200);
            using var view=await View();string viewFile=Path.Combine(output,name+"-viewport.png");view.Save(viewFile);
            var state=State();state["step"]=name;state["viewport"]=viewFile;state["viewportFilled"]=Math.Round(Filled(view),4);
            if(window){
                using var picture=new Bitmap(Width,Height);DrawToBitmap(picture,new Rectangle(Point.Empty,Size));
                var origin=viewport.PointToScreen(Point.Empty);using(var g=Graphics.FromImage(picture))g.DrawImage(view,origin.X-Left,origin.Y-Top,viewport.Width,viewport.Height);
                string windowFile=Path.Combine(output,name+"-window.png");picture.Save(windowFile);state["window"]=windowFile;
            }
            steps.Add(state);log.Add($"step {name}: clip {selected?.Name??"none"}, weapon {weaponRecord?.EditorId??"none"}, {scene.WeaponParts.Count} part(s), viewport filled {Filled(view):P1}");
            return state;
        }
        // How far each group of weapon shapes under a bone-named node travels over the clip, measured as the scene
        // smoke does: the group's centre in the space of the WEAPON bone at 0, 25, 50 and 75 percent of the clip.
        async Task<object> MovingParts(){
            var seen=new Dictionary<(int Part,string Node),(Scene.WeaponMovingGroup First,List<System.Numerics.Vector3> InWeapon)>();
            foreach(double fraction in new[]{0,.25,.5,.75}){
                double time=fraction*clock.Duration;clock.Seek(time);scene.SetTime(time);using(await View()){}
                if(scene.BoneWorld("WEAPON") is not {} weapon||!System.Numerics.Matrix4x4.Invert(weapon,out var inverse))continue;
                foreach(var g in scene.WeaponMovingGroups()){
                    if(!seen.TryGetValue((g.Part,g.Node),out var m))seen[(g.Part,g.Node)]=m=(g,[]);
                    m.InWeapon.Add(System.Numerics.Vector3.Transform(g.Center,inverse));
                }
            }
            return seen.OrderBy(m=>m.Key.Part).ThenBy(m=>m.Key.Node,StringComparer.OrdinalIgnoreCase).Select(m=>new Dictionary<string,object?>{["part"]=m.Key.Part,["partModel"]=m.Key.Part<scene.WeaponParts.Count?scene.WeaponParts[m.Key.Part].Model:null,["node"]=m.Key.Node,["drivenByClip"]=m.Value.First.Driven,["shapes"]=m.Value.First.Shapes,
                ["maxTravelInWeaponSpace"]=m.Value.InWeapon.Count<2?0f:MathF.Round(m.Value.InWeapon.Max(a=>m.Value.InWeapon.Max(b=>(a-b).Length())),2)}).ToArray();
        }
        void Go(double fraction){int value=(int)Math.Clamp(fraction*10000,0,10000);BeginScrub();timeline.Value=value;ScrubTo(value);EndScrub();clock.Pause();}
        async Task<bool> Select(ClipEntry entry){
            if(!SelectLibraryClip(entry))return false;
            var wait=Stopwatch.StartNew();while((busy||selected!=entry)&&wait.Elapsed.TotalSeconds<60)await Task.Delay(40);
            clock.Pause();await Settle();return selected==entry;
        }
        try{
            if(source.Length==0)throw new DirectoryNotFoundException("No Data folder or Mod Organizer 2 instance given.");
            Size=new Size(1720,1060);await Task.Delay(200);
            followCamera.Checked=false;gridFloor.Checked=true;

            // 1. Open.
            var total=Stopwatch.StartNew();
            await Mount(source,false);await Settle();
            Check(assets.Clips.Count>0&&records.All.Count>0,$"Open: {assets.Clips.Count:N0} clips, {records.All.Count:N0} records in {total.Elapsed.TotalSeconds:F1} s"+(assets.Instance is {} opened?$" (MO2 profile {opened.Profile}, {opened.ModFolders.Count:N0} mods)":""));
            Check(Mo2Instance.IsInstance(source.Split('|')[0])==(assets.Instance!=null)&&(assets.Instance==null||pluginsFile==assets.Instance.PluginsFile),"An MO2 instance brings its profile's plugins.txt as the load order");
            Check((races.SelectedItem as GameRecord)?.EditorId=="HumanRace","The default race is HumanRace");
            var openState=await Step("01-open");
            Check((double)openState["viewportFilled"]!>.01,"The viewport shows the default character after opening");

            // 2. Library search.
            var watch=Stopwatch.StartNew();search.Text="reload";double typed=watch.Elapsed.TotalMilliseconds;
            Timings["searchReloadMs"]=typed;int reloads=libraryCount;
            await Step("02-search-reload");
            watch.Restart();search.Text="";Timings["searchClearMs"]=watch.Elapsed.TotalMilliseconds;
            Check(reloads>0&&reloads<assets.Clips.Count,$"Searching the library for \"reload\" leaves {reloads:N0} of {assets.Clips.Count:N0} clips, in {typed:F0} ms");
            // Opening the largest plain folder creates its rows on demand.
            var plain=tree.Nodes.Cast<TreeNode>().FirstOrDefault(n=>n.Tag is LibraryGroup g&&g.Name==ClipOverrides.Plain);
            if(plain!=null){watch.Restart();plain.Expand();foreach(TreeNode actorNode in plain.Nodes)if(actorNode.Tag is LibraryGroup g&&g.Name.Equals("Character",StringComparison.OrdinalIgnoreCase)){actorNode.Expand();foreach(TreeNode viewNode in actorNode.Nodes)viewNode.Expand();}Timings["expandCharacterMs"]=watch.Elapsed.TotalMilliseconds;}
            Check(tree.Nodes.Count>0&&plain!=null&&plain.Nodes.Cast<TreeNode>().All(n=>n.Tag is LibraryGroup),"Plain clips are grouped by actor at the top of the library");

            // 3. Weapon.
            weaponSearch.Text=weaponId;
            var row=weaponList.Items.Cast<RecordRow>().FirstOrDefault(r=>r.Record.EditorId.Equals(weaponId,StringComparison.OrdinalIgnoreCase));
            if(row==null){weaponsWithoutModel.Checked=true;row=weaponList.Items.Cast<RecordRow>().FirstOrDefault(r=>r.Record.EditorId.Equals(weaponId,StringComparison.OrdinalIgnoreCase));}
            Check(row!=null,$"The weapon list finds {weaponId} ({weaponList.Items.Count} row(s) for that search)");
            if(row==null)throw new InvalidDataException("Weapon not found: "+weaponId);
            sideTabs!.SelectedIndex=0;
            weaponList.SelectedItem=row;await Settle();
            // The weapon steps look at the weapon from close by; the full body comes back for the clips.
            void CloseUp(){if(scene.BoneWorld("WEAPON") is {} hand){viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(60,80);viewport.camera.FocusPosition=new OpenTK.Mathematics.Vector3(hand.M41,hand.M42,hand.M43);viewport.camera.distance=75;viewport.camera.Optimaldistance=75;viewport.UpdateProjection(true);scene.HoldFraming=true;}}
            CloseUp();
            Check(weaponRecord==row.Record&&weaponBuild!=null&&scene.WeaponParts.Count>0,$"Picking it mounts {scene.WeaponParts.Count} part(s) of {weaponBuild?.Parts.Count} assembled");
            Check(attachPanel.Controls.OfType<ComboBox>().Any(),"The weapon has attach point rows");
            weaponSearch.Text="";
            using(var before=await View()){
                var weaponState=await Step("03-weapon");
                // 4. One attach point: the first row with a mod that has a model and is not installed.
                var change=attachPanel.Controls.OfType<ComboBox>().Select(c=>(Box:c,Index:c.Items.Cast<AttachChoice>().ToList().FindIndex(o=>o.Option is {Installed:false,Model:not null}))).Where(c=>c.Index>=0)
                    .OrderByDescending(c=>{string id=(c.Box.Tag as Fo4AttachPointInfo)?.EditorId??"";return id.Contains("Barrel",StringComparison.OrdinalIgnoreCase)?4:id.Contains("Grip",StringComparison.OrdinalIgnoreCase)||id.Contains("Stock",StringComparison.OrdinalIgnoreCase)?3:id.Contains("Muzzle",StringComparison.OrdinalIgnoreCase)?2:id.Contains("Scope",StringComparison.OrdinalIgnoreCase)||id.Contains("Sight",StringComparison.OrdinalIgnoreCase)?1:0;}).FirstOrDefault();
                if(change.Box!=null){
                    string point=(change.Box.Tag as Fo4AttachPointInfo)!.EditorId,was=change.Box.SelectedItem!.ToString()!,chosen=change.Box.Items[change.Index]!.ToString()!;var oldBuild=weaponBuild;string partsBefore=string.Join("|",scene.WeaponParts.Select(p=>p.Model));
                    change.Box.SelectedIndex=change.Index;
                    var wait=Stopwatch.StartNew();while(ReferenceEquals(weaponBuild,oldBuild)&&wait.Elapsed.TotalSeconds<20)await Task.Delay(40);
                    await Settle();CloseUp();
                    var now=attachPanel.Controls.OfType<ComboBox>().FirstOrDefault(c=>(c.Tag as Fo4AttachPointInfo)?.EditorId==point);
                    result["attachmentChange"]=new Dictionary<string,object?>{["point"]=point,["from"]=was,["to"]=chosen,["shownAfter"]=now?.SelectedItem?.ToString()};
                    Check(!ReferenceEquals(weaponBuild,oldBuild)&&now?.SelectedItem?.ToString()==chosen,$"Attach point {point}: {was} changed to {chosen}, and the row shows it after the points were read again");
                    using var after=await View();double moved=Difference(before,after);result["attachmentPictureChange"]=moved;
                    Check(partsBefore!=string.Join("|",scene.WeaponParts.Select(p=>p.Model)),"The parts mounted in the scene changed with the attachment");
                    Check(moved>.0002,$"The picture changes with the attachment (difference {moved:F5})");
                    await Step("04-attachment");
                }else Check(false,"No attach point of this weapon has another mod with a model to switch to");
            }

            // 5. Clips for this weapon.
            clipsForWeapon!.PerformClick();await Task.Delay(100);
            Check(libraryFolders!=null&&libraryCount>0&&libraryCount<assets.Clips.Count,$"Clips for this weapon limits the library to {libraryCount:N0} clip(s) in {libraryFolders?.Count} folder(s)");
            await Step("05-weapon-clips");
            var shown=libraryRoot.All.ToList();
            ClipEntry? Find(bool firstPerson)=>shown.Where(c=>c.FirstPerson==firstPerson&&c.Framework==ClipOverrides.Plain).OrderByDescending(c=>c.Name.Equals(clipName,StringComparison.OrdinalIgnoreCase)).ThenByDescending(c=>c.Name.Contains("reload",StringComparison.OrdinalIgnoreCase)).ThenBy(c=>c.Path.Length).FirstOrDefault();
            // The game takes a file from the first folder that has it; pick the copy it would play.
            ClipEntry? Played(bool firstPerson){
                var first=Find(firstPerson);if(first==null)return null;
                foreach(string folder in WeaponClipFolders())if(shown.FirstOrDefault(c=>c.FirstPerson==firstPerson&&c.Name.Equals(first.Name,StringComparison.OrdinalIgnoreCase)&&ClipFolder(c).Equals(folder,StringComparison.OrdinalIgnoreCase)&&c.Framework==ClipOverrides.Plain) is {} hit)return hit;
                return first;
            }

            // 6. Third-person reload at several times.
            var third=Played(false);
            Check(third!=null,"The weapon's clips include a third-person "+clipName);
            if(third!=null){
                Check(await Select(third),"Selecting "+third.Path+" in the library plays it");
                Check(bodyView.SelectedIndex==0&&!scene.FirstPerson&&!scene.FirstPersonCamera,"A third-person clip uses the third person body and the orbit camera");
                Check(clipRig is {Found:true}&&scene.Fo4PoseCounts() is {Applied:>0},$"Its skeleton is {clipRig?.Hkx} ({clipRig?.Kind}); {scene.Fo4PoseCounts()?.Applied} tracks drive bones");
                Check(Math.Abs((double)fps.Value-Math.Round(clip!.Fps))<.5,$"Step FPS follows the clip ({clip.Fps:0.##} FPS)");
                cameraSubject.SelectedIndex=1;viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(35,75);scene.Frame();
                var movedThird=await MovingParts();result["movingPartsThirdPerson"]=movedThird;
                log.Add("NOTE third person, weapon parts that travel in weapon space: "+string.Join("; ",((Dictionary<string,object?>[])movedThird).Select(m=>$"{m["node"]} ({Path.GetFileName((string?)m["partModel"])}) {m["maxTravelInWeaponSpace"]}{((bool)m["drivenByClip"]!?"":" not driven")}")));
                Check(((Dictionary<string,object?>[])movedThird).Any(m=>(float)m["maxTravelInWeaponSpace"]!>.5f),"The clip moves at least one weapon part in the weapon's own space (the weapon is animated, not only mounted)");
                Bitmap? firstFrame=null;double poseChange=0;
                foreach(double fraction in new[]{.1,.35,.6,.85}){
                    Go(fraction);await Task.Delay(120);
                    var state=await Step($"06-third-person-t{fraction*100:00}",window:fraction is .35);
                    using var picture=await View();if(firstFrame==null)firstFrame=(Bitmap)picture.Clone();else poseChange=Math.Max(poseChange,Difference(firstFrame,picture));
                }
                firstFrame?.Dispose();result["thirdPersonPoseChange"]=poseChange;
                Check(poseChange>.0005,$"The pose changes over the clip (largest picture difference {poseChange:F4})");
                SeekFrame(0);double before=clock.Time;SeekFrame(1);
                Check(Math.Abs(clock.Time-before-1/clip.Fps)<1e-4,$"The next-frame button moves one frame of the clip, {1/clip.Fps:F4} s");
                Check(Highlight.Rows.Count>0,"The annotation list has rows to highlight");
            }

            // 7. First-person reload, the camera and the FOV slider.
            var firstPerson=Played(true);
            Check(firstPerson!=null,"The weapon's clips include a first-person "+clipName);
            if(firstPerson!=null){
                Check(await Select(firstPerson),"Selecting "+firstPerson.Path+" in the library plays it");
                Check(bodyView.SelectedIndex==1&&scene.FirstPerson,"A first-person clip switches the build to the first person arms");
                Check(clipRig is {Found:true}&&clipRig.Kind.Contains("first person"),$"Its skeleton is {clipRig?.Hkx} ({clipRig?.Kind})");
                Check(weaponBuild is {FirstPerson:true},"The scene assembled the weapon again for first person");
                Check(fpCamera.Enabled&&fpCamera.Checked&&scene.FirstPersonCamera,"The first person camera was turned on for the first-person clip (the preference is on by default)");
                fpCamera.Checked=false;var movedFirst=await MovingParts();result["movingPartsFirstPerson"]=movedFirst;fpCamera.Checked=true;
                log.Add("NOTE first person, weapon parts that travel in weapon space: "+string.Join("; ",((Dictionary<string,object?>[])movedFirst).Select(m=>$"{m["node"]} ({Path.GetFileName((string?)m["partModel"])}) {m["maxTravelInWeaponSpace"]}{((bool)m["drivenByClip"]!?"":" not driven")}")));
                sideTabs.SelectedIndex=2;Go(.4);await Task.Delay(120);
                // Orbit view of the first person arms, then back to the camera: the orbit state must not move.
                fpCamera.Checked=false;await Task.Delay(150);
                Check(!scene.FirstPersonCamera,"Unticking First person camera shows the orbit view");
                float distance=viewport.camera.distance;var focus=viewport.camera.FocusPosition;var eye=viewport.camera.GetEyePosition();float orbitFov=viewport.FieldOfViewYDegrees;
                await Step("07-first-person-orbit");
                fpCamera.Checked=true;await Task.Delay(150);
                Check(scene.FirstPersonCamera,"Ticking it looks through the Camera node again");
                var pictures=new Dictionary<int,Bitmap>();
                foreach(int value in new[]{60,80,100}){
                    viewmodelFov.Value=value;await Task.Delay(150);
                    Check(Math.Abs(scene.ViewmodelFov-value)<1e-3&&viewmodelFovLabel.Text.EndsWith(value.ToString(invariant)),$"Slider at {value}: the scene's viewmodel FOV is {scene.ViewmodelFov:0.#} and the readout says \"{viewmodelFovLabel.Text}\"");
                    await Step($"08-first-person-fov{value}",window:value==80);
                    pictures[value]=await View();
                }
                double narrow=Difference(pictures[60],pictures[80]),wide=Difference(pictures[80],pictures[100]);result["fovPictureChange"]=new[]{narrow,wide};
                Check(narrow>.002&&wide>.002,$"Moving the slider changes the picture (60 to 80: {narrow:F4}, 80 to 100: {wide:F4})");
                foreach(var picture in pictures.Values)picture.Dispose();
                worldFov.Value=90;await Task.Delay(100);Check(Math.Abs(scene.WorldFov-90)<1e-3,"The World FOV box sets the scene's world FOV");worldFov.Value=70;
                viewmodelFov.Value=80;
                fpCamera.Checked=false;await Task.Delay(200);
                bool restored=!viewport.camera.ViewOverrideActive&&Math.Abs(viewport.camera.distance-distance)<1e-3f&&(viewport.camera.FocusPosition-focus).Length<1e-3f&&(viewport.camera.GetEyePosition()-eye).Length<1e-3f&&Math.Abs(viewport.FieldOfViewYDegrees-orbitFov)<1e-4f;
                result["orbitRestored"]=restored;
                Check(restored,"Turning the camera off gives back the orbit camera unchanged (focus, distance, eye and field of view)");
                fpCamera.Checked=true;await Task.Delay(150);viewmodelFov.Value=100;await Task.Delay(100);
            }

            // 8. Save, reset, load.
            string sceneFilePath=Path.Combine(output,"smoke.fo4scene.json");
            Go(.4);await Task.Delay(100);
            WriteScene(sceneFilePath);
            var saved=State();
            ResetPreview();await Task.Delay(300);
            Check(assets.Clips.Count==0&&weaponRecord==null&&scene.WeaponParts.Count==0&&tree.Nodes.Count==0&&weaponList.Items.Count==0&&!attachPanel.Controls.OfType<ComboBox>().Any(),"Reset clears the library, the weapon, its attach point rows and the scene");
            await Step("09-reset");
            await RestoreFile(sceneFilePath);await Settle();
            sideTabs.SelectedIndex=0;
            var loaded=await Step("10-scene-loaded");
            string[] same=["selectedClip","race","sex","perspective","sceneFirstPerson","weapon","firstPersonCameraTicked","sceneFirstPersonCamera","viewmodelFovSlider","sceneViewmodelFov","worldFovBox","skeletonHkx"];
            var differences=same.Where(k=>!Equals(JsonSerializer.Serialize(saved[k]),JsonSerializer.Serialize(loaded[k]))).ToList();
            foreach(string key in new[]{"weaponMods","partsMounted","sources"})if(JsonSerializer.Serialize(saved[key])!=JsonSerializer.Serialize(loaded[key]))differences.Add(key);
            result["sceneRoundTripDifferences"]=differences;
            Check(differences.Count==0,"The saved scene loads back with the same clip, body, weapon, object mods, parts, camera and FOV"+(differences.Count==0?"":" (differs: "+string.Join(", ",differences)+")"));
            Check(assets.Instance!=null==Mo2Instance.IsInstance(source.Split('|')[0])&&File.ReadAllText(sceneFilePath).Contains(assets.Instance!=null?"ModOrganizer.ini|":"\"Roots\""),"The scene stores an MO2 instance as its ModOrganizer.ini and profile");
            await NpcSmokeStep(Check,(name,window)=>Step(name,window),()=>Settle(),result,output,Option("npc"));

            // 9. Kept features on this data: skeleton overlay, queue, an additive clip, effect lists.
            fpCamera.Checked=false;sideTabs.SelectedIndex=1;
            if(third!=null&&await Select(third)){
                showSkeleton.Checked=true;Go(.35);await Step("11-skeleton-overlay",window:false);showSkeleton.Checked=false;
                var others=libraryRoot.All.Where(c=>!c.FirstPerson&&c!=third&&c.Framework==ClipOverrides.Plain&&ClipFolder(c).Equals(ClipFolder(third),StringComparison.OrdinalIgnoreCase)).Take(1).ToList();
                AddToQueue([third,..others]);await PlayQueue();clock.Pause();await Settle();
                Check(QueuePlaying&&clip!.Segments!.Count==1+others.Count,$"The queue plays {1+others.Count} clip(s) as one timeline of {clock.Duration:F2} s");
                inspectorTabs!.SelectedTab=queueTab;Go(.5);await Step("12-queue");inspectorTabs.SelectedIndex=0;
                queue.Clear();RefreshQueue();
                // An additive clip of this weapon, when it has one.
                ClipEntry? additive=null;
                foreach(var candidate in libraryRoot.All.Where(c=>c.Framework==ClipOverrides.Plain).Take(400)){try{if(AnimationClip.Load(assets.Read(candidate.Path)).Additive){additive=candidate;break;}}catch(Exception){}}
                if(additive!=null&&await Select(additive)){Check(additiveNote.Visible&&detail.Text.Contains("ADDITIVE CLIP"),$"An additive clip ({additive.Name}) is marked beside the clip name and in the Clip & source tab");Go(.5);await Step("13-additive");}
                else log.Add("NOTE no additive clip among this weapon's clips; the indicator was not exercised");
            }
            // Other actors: a power armor clip and a creature clip switch the race and the skeleton.
            libraryFilterBar.Controls.OfType<Button>().First().PerformClick();await Task.Delay(100);
            Check(libraryFolders==null&&libraryCount==assets.Clips.Count,"Show all brings the whole library back");
            var powerArmor=assets.Clips.Where(c=>c.Framework==ClipOverrides.Plain&&c.Actor.Equals("PowerArmor",StringComparison.OrdinalIgnoreCase)&&!c.FirstPerson).OrderByDescending(c=>c.Name.Equals(clipName,StringComparison.OrdinalIgnoreCase)).ThenBy(c=>c.Path.Length).FirstOrDefault();
            if(powerArmor!=null&&await Select(powerArmor)){
                Check(clipRig is {Found:true}&&clipRig.Kind.Contains("power armor")&&scene.Fo4PoseCounts() is {Applied:>0},$"A power armor clip ({powerArmor.Path}) plays on {clipRig?.Hkx} with race {(races.SelectedItem as GameRecord)?.EditorId}; {scene.Fo4PoseCounts()?.Applied} tracks drive bones");
                viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(35,75);scene.Frame();Go(.4);await Step("15-power-armor");
            }else log.Add("NOTE no third-person power armor clip was found or selected");
            sideTabs.SelectedIndex=0;await Task.Delay(100);removeWeapon!.PerformClick();await Settle();
            Check(weaponRecord==null&&scene.WeaponParts.Count==0&&!attachPanel.Controls.OfType<ComboBox>().Any(),"Remove weapon takes the weapon and its attach point rows away");
            var creature=assets.Clips.Where(c=>c.Framework==ClipOverrides.Plain&&c.Actor.Equals("Deathclaw",StringComparison.OrdinalIgnoreCase)).OrderByDescending(c=>c.Name.Contains("Attack",StringComparison.OrdinalIgnoreCase)).ThenBy(c=>c.Path.Length).FirstOrDefault();
            if(creature!=null&&await Select(creature)){
                Check(scene.Fo4PoseCounts() is {Applied:>0},$"A creature clip ({creature.Path}) plays on {clipRig?.Hkx} with race {(races.SelectedItem as GameRecord)?.EditorId}; {scene.Fo4PoseCounts()?.Applied} tracks drive bones");
                viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(35,75);scene.Frame();Go(.4);sideTabs.SelectedIndex=0;await Task.Delay(1500);await Step("16-creature");
                result["weaponSuggestions"]=weaponSuggestions.Visible?weaponSuggestions.Items.Count:0;
            }else log.Add("NOTE no Deathclaw clip was found or selected");
            // With no weapon chosen, a weapon clip offers the weapons that play it.
            if(third!=null&&await Select(third)){
                var wait=Stopwatch.StartNew();while(!weaponSuggestions.Visible&&wait.Elapsed.TotalSeconds<60)await Task.Delay(100);
                result["weaponSuggestions"]=weaponSuggestions.Items.Cast<object>().Select(o=>o.ToString()).Take(40).ToArray();
                Check(weaponSuggestions.Visible&&weaponSuggestions.Items.Cast<RecordRow>().Any(r=>r.Record.EditorId.Equals(weaponId,StringComparison.OrdinalIgnoreCase)),$"With no weapon chosen, the clip offers {weaponSuggestions.Items.Count} weapon(s) that play it, {weaponId} among them (found in {Timings.GetValueOrDefault("lastWeaponsUsingMs"):F0} ms)");
                Check((races.SelectedItem as GameRecord)?.EditorId=="HumanRace","A human clip after a creature clip goes back to the human race");
                sideTabs.SelectedIndex=0;Go(.3);await Step("17-weapon-suggestions");
                useSuggestion!.PerformClick();await Settle();
                Check(weaponRecord!=null&&scene.WeaponParts.Count>0,"Use this weapon mounts the offered weapon");
            }
            int impacts=ImpactEffects.Catalog(records,assets).Length,references=ReferenceEffects.Catalog(records,assets).Length;
            result["impactEffectEntries"]=impacts;result["referenceEffectEntries"]=references;
            log.Add($"NOTE Impacts / explosions lists {impacts:N0} entries, Plugin visual effects lists {references:N0} on this data");
            var impact=ImpactEffects.Catalog(records,assets).FirstOrDefault(e=>e.Model.Length>0&&assets.Exists(e.Model));
            if(impact!=null){
                PreviewParticle(impact.Model,impact.Duration);await Settle(20);clock.Pause();
                int most=0;double best=.2;for(double t=.05;t<Math.Min(clock.Duration,2);t+=.05){clock.Seek(t);scene.SetTime(t);if(scene.ParticleCount>most){most=scene.ParticleCount;best=t;}}
                clock.Seek(best);scene.SetTime(best);scene.Frame();
                sideTabs.SelectedIndex=3;inspectorTabs!.SelectedTab=diagnosticsTab;
                var effect=await Step("14-effect-preview");result["effectPreview"]=new Dictionary<string,object?>{["model"]=impact.Model,["particleSystems"]=scene.ParticleSystems,["mostParticles"]=most,["viewportFilled"]=effect["viewportFilled"]};
                log.Add($"NOTE effect preview of {impact.Model}: {scene.ParticleSystems} particle system(s), up to {most} particles, viewport filled {effect["viewportFilled"]}");
            }
            result["timings"]=new Dictionary<string,double>(Timings);
        }catch(Exception ex){log.Add("FAIL "+ex);result["error"]=ex.ToString();failed=true;}
        finally{
            if(failed)Environment.ExitCode=1;
            try{File.WriteAllLines(Path.Combine(output,"fo4-ui-smoke.txt"),log);File.WriteAllText(Path.Combine(output,"fo4-ui-smoke.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true,NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals}));}
            finally{Close();}
        }
    }
}
