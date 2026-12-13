using System.Text.Json;
using FO4_Base_Library;

namespace FO4Preview;

// --fo4-character-smoke <data folder> [mod folder...] [name=value...]
// Builds a Fallout 4 actor off-screen through the scene API, poses it and writes PNG captures, a text log and a JSON
// of counts to the output folder. Options:
//   out=<folder>            where the files go (default fo4-character-smoke beside the exe)
//   race=<EditorID>         default HumanRace;  sex=male|female;  head=0 leaves the head parts out
//   armor=<EditorID>,...    ARMO records to wear
//   profile=<plugins.txt>   load a whole load order: the active plugins of the file and, when it sits in a Mod Organizer 2
//                           profile, the enabled mod folders of modlist.txt with their BA2 archives (see Fo4Mount)
//   weapon=<EditorID>       a WEAP record, assembled from its object template (default build) through the scene
//   weapon=<nif>,<nif>...   or weapon NIFs; the first is the base, the rest are attached by connect point name
//   mods=<attach point EditorID>:<OMOD EditorID>,...  change options of the weapon record; "none" empties the point
//   blood=1                 draw the weapon's blood overlay shapes (hidden otherwise, as on a clean weapon)
//   fptoggle=1              at the end, switch the view through the scene (FirstPerson, RebuildFo4Actor) and back
//   listmods=1              log every attach point of the weapon with its options
//   bones=<bone>,...        extra skeleton bones whose local transform is logged per sample (weapon bones always are)
//   nifquat=<text,...>      probe: quaternion field order of NiTransformInterpolator in every mounted NIF whose path has the text
//   clip=<path or suffix>   an animation file, or the end of a mounted path, or <archive.ba2>|<game path> to read the
//                           file out of that archive whatever replaces it in the load order
//   times=<f,f,...>         clip times to capture, as fractions of its length (default 0,0.25,0.5,0.75)
//   fp=1                    first-person build;  fpcam=1 first-person camera;  fov=<a,b,c> viewmodel FOV values
//   partner=<clip>          other half of a paired animation, on a second actor;  offsetfrom=<clip> takes this actor's
//                           SyncAnimOffset from another clip;  rootmotion=1 moves the actors by their root motion
//   shake=1|0               camera shake on (default) or off;  loop=0 the clip does not loop;  worldfov=<deg> world FOV
//   scrub=1                 jump back to every sample time and compare the camera;  fovscan=<text,...> Camera Control Z of matching clips
//   yaw=, pitch=, zoom=     orbit camera;  focus=<bone> aims it at a bone;  size=WxH viewport size
//   track=<node>[:<shape text>]  weapon node to measure against the skeleton bone of the same name
//   skeleton=1              draw the bone overlay;  cull=<bone>,... bones to cull by hand
//   probe=<KIND:EditorID,...> dump records;  find=<text,...> list mounted paths;  nif=<path,...> dump NIF node trees
//   annotations=<suffix>    list the annotations of every mounted clip whose path contains the text
//   cloth=0|1               Havok cloth on or off (default on); clothcheck=1 determinism and cost check; see Fo4SceneCloth.cs
//   npc=<EditorID>          show this NPC_ (race and sex come from the record);  outfit=1 wears its default outfit
//   facegen=auto|baked|runtime  the head: what the game does, the baked files when they exist, or built from the record
//   view=head               frame the head (focus on the HEAD bone, close);  view=bust frames head and shoulders
//   weights=0               leave the NPC's body weights off
//   compare=0               do not measure a head built from the record against the actor's baked files
//   ao=0, contact=0         turn ambient occlusion or contact shadows off (both are on by default)
//   weather=<EditorID>      game lighting from that WTHR at hour= (0 to 24, default 12); exposure=<value> fixes the exposure,
//                           lut=0 leaves the colour table out, facing=<degrees from north> turns the character, charlight=0 turns the character rim light off, weather=? lists the weathers
public sealed partial class MainWindow
{
    async Task Fo4CharacterSmoke(string[] arguments)
    {
        var invariant=System.Globalization.CultureInfo.InvariantCulture;
        var folders=arguments.Where(a=>Directory.Exists(a)).ToArray();
        string? Option(string name)=>arguments.LastOrDefault(a=>a.StartsWith(name+"=",StringComparison.OrdinalIgnoreCase)&&!Directory.Exists(a))?[(name.Length+1)..];
        double Number(string name,double fallback)=>Option(name) is {} text?double.Parse(text,invariant):fallback;
        string output=Path.GetFullPath(Option("out")??Path.Combine(AppContext.BaseDirectory,"fo4-character-smoke"));Directory.CreateDirectory(output);
        var log=new List<string>();var result=new Dictionary<string,object?>();bool probing=false;
        try{
            // Checks that need no game files run first; a failure stops the run.
            CharacterTests.Fo4Checks((ok,message)=>{log.Add((ok?"PASS ":"FAIL ")+message);if(!ok)throw new InvalidDataException(message);});
            if(folders.Length==0)throw new DirectoryNotFoundException("No data folder given, or it does not exist.");
            var watch=System.Diagnostics.Stopwatch.StartNew();
            await assets.Mount(folders[0],false,new Progress<string>(_=>{}),rebuildClips:false);
            if(Option("profile") is {} profile){
                // The game folder is mounted by the engine; the mod folders, their archives and the plugin list come on top.
                if(!File.Exists(profile))throw new FileNotFoundException("profile= names no file: "+profile);
                var mounted=await Task.Run(()=>Fo4Mount.Mount(folders[0],profile,folders.Skip(1).ToArray(),new Fo4Mount.Options{Assets=assets,Records=records,KeepMounted=true,LooseIntoEngine=true}));
                log.Add($"profile {profile}: {mounted.Mods} folder(s) over the game folder, {mounted.Plugins.Count} plugins, {mounted.Archives} archives with {mounted.ArchiveFiles:N0} files, {mounted.LooseFiles:N0} loose files; mount {mounted.MountSeconds:F1} s, records {mounted.RecordSeconds:F1} s");
                log.AddRange(mounted.Notes.Take(40).Select(n=>"  mount note: "+n));log.AddRange(records.Diagnostics.Take(20).Select(n=>"  record note: "+n));
                result["profile"]=profile;result["plugins"]=mounted.Plugins.Count;result["modFolders"]=mounted.Mods;
            }else{
                foreach(string mod in folders.Skip(1))await assets.Mount(mod,true,new Progress<string>(_=>{}),rebuildClips:false);
                await Task.Run(()=>records.Load(assets,null));
            }
            log.Add($"mounted {folders.Length} folder(s), {assets.Paths.Count():N0} paths, records {records.All.Count:N0}, {watch.Elapsed.TotalSeconds:F1} s; game {Config_App.Current.Game}");
            if(Option("find") is {} find){
                probing=true;
                foreach(string part in find.Split(','))log.AddRange(assets.Paths.Where(p=>p.Contains(part,StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).Take(400).Select(p=>"path "+p+"  <- "+assets.Source(p)));
            }
            if(Option("probe") is {} probe){
                probing=true;
                foreach(string item in probe.Split(',')){
                    var parts=item.Split(':');
                    foreach(var r in records.Of(parts[0]).Where(r=>parts.Length<2||(parts[1].EndsWith('*')?r.EditorId.StartsWith(parts[1][..^1],StringComparison.OrdinalIgnoreCase):r.EditorId.Equals(parts[1],StringComparison.OrdinalIgnoreCase))).Take(200)){
                        log.Add($"record {r.Kind} {r.EditorId} {r.Key}");
                        if(parts.Length>2&&parts[2]=="brief")continue;
                        foreach(var f in r.Fields)log.Add($"    {f.Tag} [{f.Bytes.Length}] "+(f.Bytes.Length>1&&f.Bytes[..^1].All(b=>b>=32&&b<127)&&f.Bytes[^1]==0?"\""+f.Text+"\"":Convert.ToHexString(f.Bytes.AsSpan(0,Math.Min(96,f.Bytes.Length))))+(f.Bytes.Length==4&&records.Resolve(r,f.UInt()) is {} target?"  -> "+target.Kind+" "+target.EditorId:""));
                    }
                }
            }
            if(Option("nifquat") is {} quatFilter){
                probing=true;
                foreach(string part in quatFilter.Split(','))log.AddRange(Fo4Scene.QuaternionOrderProbe(assets,assets.Paths.Where(p=>p.EndsWith(".nif",StringComparison.OrdinalIgnoreCase)&&p.Contains(part,StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).Take((int)Number("limit",400)).ToList()));
            }
            if(Option("nif") is {} nifPaths){probing=true;foreach(string nifPath in nifPaths.Split(','))log.AddRange(Fo4Scene.DescribeNif(assets,nifPath));}
            if(Option("annotations") is {} annotationFilter){
                probing=true;
                foreach(string path in assets.Paths.Where(p=>p.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)&&annotationFilter.Split(',').Any(part=>p.Contains(part,StringComparison.OrdinalIgnoreCase))).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).Take((int)Number("limit",300))){
                    try{var c=AnimationClip.Load(assets.Read(path));log.Add($"clip {path}: {c.Duration:0.###} s, {c.Tracks} tracks; "+string.Join(" | ",c.Events.Select(e=>$"{e.Time:0.###} {e.Text}")));}
                    catch(Exception ex){log.Add($"clip {path}: {ex.Message}");}
                }
            }
            if(Option("skinscan") is {} scan){
                // How weapon meshes are built: counts the NIFs under a path that have skinned shapes, and which nodes shapes hang under.
                probing=true;int files=0,skinnedFiles=0,failed=0;var underNode=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);var skinBones=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);var skinnedList=new List<string>();
                foreach(string path in assets.Paths.Where(p=>p.EndsWith(".nif",StringComparison.OrdinalIgnoreCase)&&scan.Split(',').Any(part=>p.Contains(part,StringComparison.OrdinalIgnoreCase))).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase)){
                    try{
                        var info=Fo4Scene.SkinSummary(assets,path);files++;
                        if(info.SkinnedShapes>0){skinnedFiles++;if(skinnedList.Count<60)skinnedList.Add($"{path}: {info.SkinnedShapes} skinned of {info.Shapes}, bones [{string.Join(",",info.Bones.Take(8))}]");foreach(string bone in info.Bones)skinBones[bone]=skinBones.GetValueOrDefault(bone)+1;}
                        foreach(string node in info.ParentNodes)underNode[node]=underNode.GetValueOrDefault(node)+1;
                    }catch{failed++;}
                }
                log.Add($"skinscan {scan}: {files} NIFs read, {failed} failed, {skinnedFiles} with skinned shapes");
                log.Add("  rigid shapes sit under bone-named nodes (files): "+string.Join(", ",underNode.Where(n=>n.Key.StartsWith("Weapon",StringComparison.OrdinalIgnoreCase)).OrderByDescending(n=>n.Value).Take(30).Select(n=>n.Key+" "+n.Value)));
                log.Add("  skin bones used (files): "+string.Join(", ",skinBones.OrderByDescending(n=>n.Value).Take(40).Select(n=>n.Key+" "+n.Value)));
                log.AddRange(skinnedList.Select(l=>"  skinned "+l));
            }
            if(probing){File.WriteAllLines(Path.Combine(output,"probe.txt"),log);return;}

            // The viewport, not the window, takes the requested size.
            if(Option("size") is {} sizeText){
                var wh=sizeText.Split('x');int width=int.Parse(wh[0],invariant),height=int.Parse(wh[1],invariant);
                for(int i=0;i<4&&(viewport.Width!=width||viewport.Height!=height);i++){Size=new Size(Size.Width+width-viewport.Width,Size.Height+height-viewport.Height);await Task.Delay(50);}
            }
            clock.Pause();clip=null;scene.Clip=null;followCamera.Checked=false;scene.FollowScene=false;gridFloor.Checked=Option("floor")=="1";scene.ShowFloor=Option("floor")=="1";
            scene.FramingSubject=Scene.FrameSubject.Character;scene.RootMotion=false;
            ClothSmokeSetup(Option,output);
            var race=Fo4Character.Race(records,Option("race")??"HumanRace")??throw new InvalidDataException("Race not found: "+(Option("race")??"HumanRace"));
            bool female=string.Equals(Option("sex"),"female",StringComparison.OrdinalIgnoreCase);
            scene.FirstPerson=Option("fp")=="1";
            scene.CameraShakeEnabled=Option("shake")!="0";scene.ClipLoops=Option("loop")!="0";if(Option("worldfov") is {} worldFovText)scene.WorldFov=float.Parse(worldFovText,invariant);
            foreach(string name in (Option("armor")??"").Split(',',StringSplitOptions.RemoveEmptyEntries)){
                if(!scene.EquipFo4Armor(name))throw new InvalidDataException("Armor not found: "+name);
            }
            var weaponNifs=(Option("weapon")??"").Split(',',StringSplitOptions.RemoveEmptyEntries);
            var assembly=new List<string>();
            if(weaponNifs.Length>0&&weaponNifs.All(w=>!w.EndsWith(".nif",StringComparison.OrdinalIgnoreCase))){
                // A WEAP record: the scene assembles it for the view chosen above.
                var weap=records.Of("WEAP").FirstOrDefault(r=>r.EditorId.Equals(weaponNifs[0],StringComparison.OrdinalIgnoreCase))??throw new InvalidDataException("No WEAP has EditorID "+weaponNifs[0]);
                scene.SetWeapon(weap);
                foreach(string change in (Option("mods")??"").Split(',',StringSplitOptions.RemoveEmptyEntries)){
                    var pair=change.Split(':');if(pair.Length!=2)throw new InvalidDataException("mods= wants <attach point>:<mod>, got "+change);
                    var points=scene.WeaponAttachPoints();
                    var point=points.FirstOrDefault(a=>a.EditorId.Equals(pair[0],StringComparison.OrdinalIgnoreCase))??throw new InvalidDataException($"The weapon offers no attach point {pair[0]}; it has {string.Join(", ",points.Select(a=>a.EditorId))}");
                    string? key=null;
                    if(!pair[1].Equals("none",StringComparison.OrdinalIgnoreCase))key=(point.Options.FirstOrDefault(o=>o.EditorId.Equals(pair[1],StringComparison.OrdinalIgnoreCase))??throw new InvalidDataException($"{pair[0]} has no option {pair[1]}; it has {string.Join(", ",point.Options.Select(o=>o.EditorId))}")).Key;
                    scene.ChooseWeaponMod(point.Keyword,key);
                    assembly.Add($"weapon mod: {pair[0]} = {pair[1]}");
                }
                if(Option("listmods")=="1")foreach(var point in scene.WeaponAttachPoints()){
                    assembly.Add($"attach point {point.EditorId} \"{point.Name}\": installed {scene.WeaponAssembler!.Data.EditorId(point.Installed)}");
                    assembly.AddRange(point.Options.Select(o=>$"    {o.EditorId}{(o.IsDefault?" [default]":"")}{(o.Installed?" [installed]":"")} | {o.Name} | {o.Model}"));
                }
            }
            else if(weaponNifs.Length>0)scene.SetWeaponParts(Fo4Scene.AssembleByConnectPoints(assets,weaponNifs,assembly));
            log.AddRange(assembly);
            Fo4ActorReport report;
            if(Option("npc") is {} npcId){
                var npcRecord=scene.NpcLooks!.Find(npcId)??throw new InvalidDataException("No NPC_ has EditorID "+npcId);
                var faceMode=(Option("facegen")??"auto").ToLowerInvariant() switch{"baked"=>Fo4FaceMode.Baked,"runtime"=>Fo4FaceMode.RunTime,"auto"=>Fo4FaceMode.Auto,var other=>throw new InvalidDataException("facegen= wants auto, baked or runtime, got "+other)};
                var npcWatch=System.Diagnostics.Stopwatch.StartNew();
                scene.SetFo4Npc(npcRecord,new Fo4NpcOptions{Face=faceMode,Outfit=Option("outfit")=="1",BodyWeights=Option("weights")!="0",Compare=Option("compare")!="0",CompareFolder=Option("compare")=="0"?null:output},resetCamera:true);
                report=scene.Fo4Actor??throw new InvalidDataException("The NPC did not build: "+string.Join("; ",scene.Fo4NpcReport?.Missing??[]));
                female=report.Female;
                log.Add($"npc {npcId}: look resolved and actor built in {npcWatch.Elapsed.TotalMilliseconds:0} ms (engine records {scene.NpcLooks.Engine.LoadSeconds:0.00} s of that on first use)");
                if(scene.Fo4NpcReport is {} npcReport){
                    log.AddRange(npcReport.Lines().Select(l=>"  "+l));
                    result["npc"]=new Dictionary<string,object?>{["editorId"]=npcReport.EditorId,["name"]=npcReport.Name,["race"]=npcReport.Race,["female"]=npcReport.Female,["faceRoute"]=npcReport.FaceRoute,["gameRoute"]=npcReport.GameRoute,["bakedGeometry"]=npcReport.BakedGeometry,
                        ["headShapes"]=npcReport.HeadShapes,["outfitWorn"]=npcReport.OutfitWorn,["bodyTint"]=npcReport.BodyTint,["bodyTintFrom"]=npcReport.BodyTintFrom,["hairColor"]=npcReport.HairColor,["applied"]=npcReport.Applied_,["missing"]=npcReport.Missing,["notes"]=npcReport.Notes,
                        ["comparison"]=npcReport.Comparison,["look"]=npcReport.Look==null?null:JsonSerializer.SerializeToElement(npcReport.Look,new JsonSerializerOptions{IncludeFields=true,DefaultIgnoreCondition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals})};
                }
            }
            else report=scene.BuildFo4Actor(race,female,Option("head")!="0",skeletonOverride:Option("skeletonnif"));
            // The actor build assembles a weapon record again for the first person view, so the build is read after it.
            var weaponBuild=scene.WeaponBuild;
            foreach(string bone in (Option("cull")??"").Split(',',StringSplitOptions.RemoveEmptyEntries)){scene.ClipDrivesBoneCulls=false;scene.SetBoneCulled(bone,true);}
            scene.ShowSkeleton=Option("skeleton")=="1";scene.ShowWeaponBlood=Option("blood")=="1";
            log.Add($"actor {report.Race} {(female?"female":"male")} {(report.FirstPerson?"first person":"third person")}: skeleton {report.SkeletonNif}, hkx {report.SkeletonHkx}, {scene.Skeleton.SkeletonDictionary.Count} bones");
            log.AddRange(report.Models.Select(m=>"  model "+m));log.AddRange(report.HeadParts.Select(m=>"  head part "+m));log.AddRange(report.HiddenSkinAddons.Select(m=>"  hidden skin addon "+m));
            log.AddRange(report.MissingModels.Select(m=>"  MISSING model "+m));log.AddRange(report.Notes.Select(m=>"  note "+m));
            if(report.CoveredSlots!=0)log.Add("  worn armor covers slots "+Fo4Character.DescribeSlots(report.CoveredSlots));

            scene.ScreenShadows.AmbientOcclusion=Option("ao")!="0";scene.ScreenShadows.ContactShadows=Option("contact")!="0";
            // weather=<WTHR EditorID> lights the scene as the game would at hour= (default 12): see Fo4GameLighting.
            if(Option("weather") is {} weatherId){
                var weatherRecords=records.Of("WTHR").ToList();
                if(weatherId=="?")log.AddRange(weatherRecords.Select(r=>"  weather "+r));
                else{
                    var weatherRecord=weatherRecords.FirstOrDefault(r=>r.EditorId.Equals(weatherId,StringComparison.OrdinalIgnoreCase))??throw new KeyNotFoundException($"weather={weatherId} is not among the {weatherRecords.Count} weathers loaded (weather=? lists them)");
                    var gameLightState=Fo4GameLighting.Resolve(Fo4Weather.Read(weatherRecord,records),Number("hour",12),Option("exposure") is {} exposureText?double.Parse(exposureText,invariant):null,Option("lut")!="0",assets,Number("facing",0),Option("charlight")!="0");
                    Fo4GameLighting.Apply(gameLightState);log.AddRange(gameLightState.Lines.Select(l=>"game lighting: "+l));result["gameLighting"]=gameLightState.Lines;
                }
            }else Fo4GameLighting.Apply(null);

            var ready=System.Diagnostics.Stopwatch.StartNew();
            do{viewport.UpdateRequired=true;viewport.Invalidate();await Task.Delay(100);}
            while(!(viewport.Model.TexturesReady&&viewport.Model.Can_Render)&&ready.Elapsed.TotalSeconds<Number("timeout",120));
            log.Add($"textures ready {viewport.Model.TexturesReady} after {ready.Elapsed.TotalSeconds:F1} s");
            log.Add(viewport.GrantedSamples>1?$"anti-aliasing: {viewport.GrantedSamples} samples per pixel, solid meshes shaded per sample":"anti-aliasing: none (the driver gave no multisample buffer)");result["antiAliasSamples"]=viewport.GrantedSamples;
            await Task.Delay(200);

            var counts=scene.Fo4Counts();
            result["race"]=report.Race;result["female"]=female;result["firstPerson"]=report.FirstPerson;result["skeletonNif"]=report.SkeletonNif;result["skeletonHkx"]=report.SkeletonHkx;
            result["skeletonBones"]=scene.Skeleton.SkeletonDictionary.Count;result["models"]=report.Models;result["headParts"]=report.HeadParts;result["hiddenSkinAddons"]=report.HiddenSkinAddons;result["missingModels"]=report.MissingModels;result["notes"]=report.Notes;
            result["shapesLoaded"]=counts.Shapes;result["skinnedShapes"]=counts.Skinned;result["weightBlendedShapes"]=scene.WeightedShapes;result["skinBonesResolved"]=counts.BonesResolved;result["skinBonesMissing"]=counts.BonesMissing;
            result["textures"]=counts.Textures;result["texturesMissing"]=counts.TexturesMissing;result["materials"]=counts.Materials;result["materialsMissing"]=counts.MaterialsMissing;result["materialSwapsApplied"]=scene.MaterialSwapsApplied;
            result["weaponRigShapes"]=scene.WeaponRigShapes;result["weaponSkinnedShapes"]=scene.WeaponSkinnedShapes;result["weaponBoneNodes"]=scene.WeaponBoneNodes.ToArray();
            log.Add($"shapes {counts.Shapes} ({counts.Skinned} skinned, {scene.WeightedShapes} weight-blended), skin bones resolved {counts.BonesResolved}, missing {counts.BonesMissing.Count}; textures {counts.Textures}, missing {counts.TexturesMissing.Count}; materials {counts.Materials}, missing {counts.MaterialsMissing.Count}");
            log.AddRange(counts.BonesMissing.Select(b=>"  skin bone not in skeleton: "+b));log.AddRange(counts.TexturesMissing.Select(b=>"  texture missing: "+b));log.AddRange(counts.MaterialsMissing.Select(b=>"  material missing: "+b));

            if(Option("materials")=="1")log.AddRange(scene.Fo4MaterialLines().Select(l=>"  "+l));
            var captures=new List<string>();
            void Aim(){
                bool cameraOn=Option("fpcam")=="1";
                scene.FirstPersonCamera=cameraOn;
                if(cameraOn)return;
                // view=head and view=bust aim at the HEAD bone from the front; yaw=, pitch= and zoom= still override.
                string? framing=Option("view")?.ToLowerInvariant();bool close=framing is "head" or "bust";
                viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate((float)Number("yaw",close?25:35),(float)Number("pitch",close?8:75));
                scene.Frame();
                if((Option("focus")??(close?"HEAD":null)) is {} focusBone&&scene.BoneWorld(focusBone) is {} world)viewport.camera.FocusPosition=new OpenTK.Mathematics.Vector3(world.M41,world.M42,world.M43+(close?(framing=="head"?5f:-4f):0));
                if(Option("zoom") is not null||close){viewport.camera.distance=(float)Number("zoom",framing=="head"?48:framing=="bust"?110:100);viewport.camera.Optimaldistance=viewport.camera.distance;}
                viewport.UpdateProjection(true);
            }
            async Task<string> Capture(string name){
                viewport.UpdateRequired=true;viewport.Invalidate();await Task.Delay(120);viewport.InvalidateRender();
                string file=Path.Combine(output,name+".png");using var image=viewport.CaptureBitmap();image.Save(file);captures.Add(file);return file;
            }
            // Orbit state before any first-person camera use, to check that turning the option off puts it back.
            viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate((float)Number("yaw",35),(float)Number("pitch",75));scene.Frame();viewport.UpdateProjection(true);
            float orbitFov=viewport.FieldOfViewYDegrees,orbitDistance=viewport.camera.distance;var orbitFocus=viewport.camera.FocusPosition;var orbitEye=viewport.camera.GetOrbitEyePosition();
            scene.SetTime(0);Aim();await Capture("rest");
            float[] P3(System.Numerics.Vector3 v)=>[MathF.Round(v.X,3),MathF.Round(v.Y,3),MathF.Round(v.Z,3)];
            System.Numerics.Vector3? InSpace(System.Numerics.Vector3 world,System.Numerics.Matrix4x4? space)=>space is {} m&&System.Numerics.Matrix4x4.Invert(m,out var inverse)?System.Numerics.Vector3.Transform(world,inverse):null;
            static float Angle(System.Numerics.Matrix4x4 m){var q=System.Numerics.Quaternion.Normalize(System.Numerics.Quaternion.CreateFromRotationMatrix(m));return MathF.Round(2*MathF.Acos(Math.Clamp(MathF.Abs(q.W),0,1))*180/MathF.PI,2);}
            float Spread(List<System.Numerics.Vector3> points)=>points.Count==0?float.NaN:points.Max(a=>points.Max(b=>(a-b).Length()));
            if(weaponBuild!=null){
                // The weapon as mounted, at rest: each part's root measured in the scene against the assembler's transform,
                // and each remapped node against the socket the assembler says it rests on.
                var db=scene.WeaponAssembler!.Data;var weaponRest=scene.BoneWorld("WEAPON");
                var partRows=new List<Dictionary<string,object?>>();float worstMount=0;
                foreach(var p in weaponBuild.Parts){
                    int at=scene.WeaponPartIndexOfBuildPart(p.Index);
                    float? residual=p.DuplicateOf<0&&scene.WeaponNodeWorld(at,null) is {} rootWorld&&InSpace(rootWorld.Translation,weaponRest) is {} mountedAt?(mountedAt-p.Transform.Translation).Length():null;
                    if(residual is float r&&r>worstMount)worstMount=r;
                    partRows.Add(new(){["index"]=p.Index,["model"]=p.Model,["loaded"]=p.Loaded,["omod"]=p.OmodEditorId,["attachPoint"]=p.AttachPointEditorId,["firstPersonFile"]=p.FirstPersonVariant,["parentPart"]=p.Parent,["socket"]=p.ParentConnectPoint,["plug"]=p.ChildConnectPoint,
                        ["parentNode"]=p.ParentNode,["parentNodePart"]=p.ParentNodePart,["parentNodeIsSkeletonBone"]=p.ParentNodeIsSkeletonBone,["socketNamesBoneNoPartHas"]=p.SocketNamesMissingBone,["translation"]=P3(p.Transform.Translation),["rotationDegrees"]=Angle(p.Transform),
                        ["duplicateOf"]=p.DuplicateOf,["scenePart"]=at,["mountResidual"]=residual,["skeletonNodes"]=p.SkeletonNodes,["materialsSwapped"]=p.Materials,["materialColors"]=p.MaterialColors.Count>0?p.MaterialColors:null,["colorIndex"]=p.ColorIndex});
                    log.Add(FormattableString.Invariant($"  build part {p.Index} {p.Model}{(p.FirstPersonVariant?" (first person file)":"")}: {p.OmodEditorId??"base"}, {(!p.Attached?"not attached ("+(p.NotAttachedReason??"no reason given")+")":p.ParentConnectPoint==null?"no socket":$"{p.ChildConnectPoint} on {p.ParentConnectPoint} of part {p.Parent}")}, parent node {p.ParentNode} of part {p.ParentNodePart}{(p.ParentNodeIsSkeletonBone?" (skeleton bone)":"")}{(p.SocketNamesMissingBone!=null?$", socket names {p.SocketNamesMissingBone} which no earlier part has":"")}, at ({p.Transform.M41:0.###}, {p.Transform.M42:0.###}, {p.Transform.M43:0.###}), ")+(residual is float mr?"mounted "+mr.ToString("0.#####",invariant)+" from there":"not mounted (duplicate of part "+p.DuplicateOf+")")+$"; {p.Materials.Count} material(s) swapped, colour index {p.ColorIndex?.ToString(invariant)??"none"}");
                }
                var remapRows=new List<Dictionary<string,object?>>();
                foreach(var r in weaponBuild.NodeRemaps){
                    float? residual=r.Part>=0&&r.SocketPart>=0&&scene.WeaponNodeWorld(scene.WeaponPartIndexOfBuildPart(r.Part),r.Node) is {} nodeWorld&&InSpace(nodeWorld.Translation,weaponRest) is {} nodeAt?(nodeAt-r.SocketTransform.Translation).Length():null;
                    remapRows.Add(new(){["keyword"]=r.Keyword,["node"]=r.Node,["part"]=r.Part,["socket"]=r.Socket,["socketPart"]=r.SocketPart,["newParentNode"]=r.SocketParentNode,["newParentNodePart"]=r.SocketParentNodePart,["applied"]=residual!=null,
                        ["movedFromNifPlace"]=float.IsNaN(r.Distance)?null:r.Distance,["restDistanceToSocket"]=residual,["socketAt"]=residual!=null?P3(r.SocketTransform.Translation):null});
                    log.Add($"  remap {r.Keyword}: {r.Node} of part {r.Part} to {r.Socket} of part {r.SocketPart}: "+(residual is float d?FormattableString.Invariant($"rests {d:0.#####} from the socket, {r.Distance:0.###} from where its NIF put it"):"not applied (node or socket is in no installed part)"));
                }
                result["weapon"]=new Dictionary<string,object?>{["editorId"]=weaponBuild.EditorId,["firstPerson"]=weaponBuild.FirstPerson,["installed"]=weaponBuild.Selection.Mods.Select(m=>db.EditorId(m.OmodKey)).ToArray(),["parts"]=partRows,["nodeRemaps"]=remapRows,
                    ["nodeMovesApplied"]=scene.WeaponNodeMovesApplied,["worstMountResidual"]=worstMount,["shadersSwappedInScene"]=scene.WeaponMaterialSwapsApplied,["bloodOverlayShapesHidden"]=scene.ShowWeaponBlood?0:scene.WeaponBloodShapes,["materialsSwappedByBuild"]=weaponBuild.Parts.Where(p=>p.DuplicateOf<0).Sum(p=>p.Materials.Count),
                    ["modsWithoutModel"]=weaponBuild.ModsWithoutModel.Select(db.EditorId).ToArray(),["issues"]=weaponBuild.Issues.Select(i=>$"{i.Severity} {i.Class}: {i.Detail}").ToArray()};
                log.Add($"  weapon {weaponBuild.EditorId}: {weaponBuild.Parts.Count} build parts, {scene.WeaponParts.Count} mounted, worst mount residual {worstMount.ToString("0.#####",invariant)}, {scene.WeaponNodeMovesApplied} node move(s) applied, {scene.WeaponMaterialSwapsApplied} shader(s) given a swapped material, {scene.WeaponBloodShapes} blood overlay shape(s) {(scene.ShowWeaponBlood?"shown":"hidden")}; issues: {string.Join("; ",weaponBuild.Issues.Select(i=>i.Class+" "+i.Detail).DefaultIfEmpty("none"))}");
            }
            if(scene.WeaponParts.Count>0){
                // Weapon bones: the skeleton's rest local against what each part's NIF authored for the node of that name.
                var boneRows=new Dictionary<string,object?>();
                foreach(var group in scene.WeaponBoneNodeLocals().GroupBy(n=>n.Node,StringComparer.OrdinalIgnoreCase)){
                    var rest=scene.BoneLocal(group.Key);
                    boneRows[group.Key]=new Dictionary<string,object?>{["skeletonParent"]=rest?.Parent,["skeletonRestTranslation"]=rest is {} b?P3(b.AtRest.Translation):null,["skeletonRestRotationDegrees"]=rest is {} b2?Angle(b2.AtRest):null,
                        ["nifNodes"]=group.Select(n=>new Dictionary<string,object?>{["part"]=n.Part,["nifParent"]=n.Parent,["translation"]=P3(n.Local.Translation),["rotationDegrees"]=Angle(n.Local),["shapesDirectlyUnder"]=n.ShapesDirect}).ToArray()};
                    log.Add("  weapon bone "+group.Key+": skeleton rest "+(rest is {} b3?FormattableString.Invariant($"({b3.AtRest.M41:0.###}, {b3.AtRest.M42:0.###}, {b3.AtRest.M43:0.###}) rot {Angle(b3.AtRest)} under {b3.Parent}"):"none")+"; "+string.Join("; ",group.Select(n=>FormattableString.Invariant($"part {n.Part} NIF local ({n.Local.M41:0.###}, {n.Local.M42:0.###}, {n.Local.M43:0.###}) rot {Angle(n.Local)} under {n.Parent}, {n.ShapesDirect} shape(s)"))));
                }
                result["weaponBonesAtRest"]=boneRows;
            }
            if(Option("shapes")=="1")log.AddRange(scene.DescribeWeaponShapes().Select(l=>"  "+l));
            if(Option("track") is {} restTrack&&scene.BoneWorld("WEAPON") is {} restWeapon&&System.Numerics.Matrix4x4.Invert(restWeapon,out var restInverse)){
                string restNode=restTrack.Split(':')[0];string? restShape=restTrack.Split(':').Skip(1).FirstOrDefault();
                if(scene.WeaponPartCentroid(scene.WeaponPartOfNode(restNode,restShape),restShape,restNode) is {} restCentroid&&scene.WeaponNodeWorld(restNode) is {} restNodeWorld){
                    var c=System.Numerics.Vector3.Transform(restCentroid,restInverse);var n=System.Numerics.Vector3.Transform(restNodeWorld.Translation,restInverse);
                    result["trackRest"]=new Dictionary<string,object?>{["centerInWeaponSpace"]=new[]{c.X,c.Y,c.Z},["nodeInWeaponSpace"]=new[]{n.X,n.Y,n.Z}};
                    log.Add(FormattableString.Invariant($"rest pose, no clip: {restNode} node at ({n.X:0.###}, {n.Y:0.###}, {n.Z:0.###}) in weapon space, tracked part centre at ({c.X:0.###}, {c.Y:0.###}, {c.Z:0.###})"));
                }
            }

            if(Option("fovscan") is {} fovScan){
                // Camera Control local Z (the FOV change in degrees) over 11 samples of every mounted clip whose path has the text.
                var scanRows=new List<Dictionary<string,object?>>();
                foreach(string path in assets.Paths.Where(p=>p.EndsWith(".hkx",StringComparison.OrdinalIgnoreCase)&&fovScan.Split(',').Any(part=>p.Contains(part,StringComparison.OrdinalIgnoreCase))).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).Take((int)Number("limit",400))){
                    try{var scanned=AnimationClip.Load(assets.Read(path));scene.BindClip(scanned);float most=0;for(int k=0;k<=10;k++){scene.SetTime(k/10.0*scanned.Duration);if(scene.BoneLocal(Scene.FirstPersonFovNode) is {} fovLocal&&Math.Abs(fovLocal.Posed.Translation.Z)>Math.Abs(most))most=fovLocal.Posed.Translation.Z;}
                        scanRows.Add(new(){["clip"]=path,["hasTrack"]=scene.ClipTrackBones.Contains(Scene.FirstPersonFovNode),["largestZ"]=most});if(Math.Abs(most)>1e-4f)log.Add(FormattableString.Invariant($"  fovscan {path}: Camera Control z up to {most:0.####}"));}
                    catch(Exception ex){log.Add($"  fovscan {path}: {ex.Message}");}
                }
                result["cameraControlScan"]=new Dictionary<string,object?>{["clips"]=scanRows.Count,["withTrack"]=scanRows.Count(r=>(bool)r["hasTrack"]!),["nonZero"]=scanRows.Where(r=>Math.Abs((float)r["largestZ"]!)>1e-4f).ToArray()};
                log.Add($"fovscan {fovScan}: {scanRows.Count} clips, {scanRows.Count(r=>(bool)r["hasTrack"]!)} with a {Scene.FirstPersonFovNode} track, {scanRows.Count(r=>Math.Abs((float)r["largestZ"]!)>1e-4f)} with a non-zero Z");scene.Clip=null;
            }
            if(Option("clip") is {} clipText){
                // "<archive.ba2>|<game path>" reads the clip out of that archive, past any loose file that replaces it.
                int bar=clipText.IndexOf(".ba2|",StringComparison.OrdinalIgnoreCase);byte[]? fromArchive=null;string clipSource="";
                if(bar>0){
                    string archive=clipText[..(bar+4)];if(!File.Exists(archive))archive=Path.Combine(folders[0],archive);
                    fromArchive=Fo4Mount.ReadArchiveFile(archive,clipText[(bar+5)..])??throw new FileNotFoundException($"{archive} has no {clipText[(bar+5)..]}");clipSource=archive;clipText=clipText[(bar+5)..];
                }
                string? clipPath=fromArchive!=null||File.Exists(clipText)?clipText:assets.Paths.Where(p=>p.EndsWith(clipText,StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p.Length).FirstOrDefault();
                if(clipPath==null)throw new FileNotFoundException("Clip not found: "+clipText);
                var loaded=AnimationClip.Load(fromArchive??assets.Read(clipPath));
                // partner=<clip>: the other half of a paired animation, on a second actor. offsetfrom=<clip> takes this
                // actor's SyncAnimOffset from another clip (a first-person arms clip that has none). rootmotion=1 moves the actors.
                byte[] OtherClip(string text){
                    int at=text.IndexOf(".ba2|",StringComparison.OrdinalIgnoreCase);
                    if(at>0){string archive=text[..(at+4)];if(!File.Exists(archive))archive=Path.Combine(folders[0],archive);return Fo4Mount.ReadArchiveFile(archive,text[(at+5)..])??throw new FileNotFoundException($"{archive} has no {text[(at+5)..]}");}
                    return File.Exists(text)?File.ReadAllBytes(text):assets.Read(assets.Paths.Where(p=>p.EndsWith(text,StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p.Length).FirstOrDefault()??throw new FileNotFoundException("Clip not found: "+text));
                }
                if(Option("rootmotion")=="1")scene.RootMotion=true;
                if(Option("partner") is {} partnerText){
                    var partnerClip=AnimationClip.Load(OtherClip(partnerText));
                    var own=Fo4Paired.SyncOffset(Option("offsetfrom") is {} from?AnimationClip.Load(OtherClip(from)).Bytes:loaded.Bytes);var theirs=Fo4Paired.SyncOffset(partnerClip.Bytes);
                    scene.SetPartner(partnerClip,own??System.Numerics.Matrix4x4.Identity,theirs??System.Numerics.Matrix4x4.Identity);scene.RebuildFo4Actor(false);
                    result["partner"]=new Dictionary<string,object?>{["clip"]=partnerText,["duration"]=partnerClip.Duration,["shapes"]=scene.PartnerShapeCount,["ownOffset"]=own is {} o?P3(o.Translation):null,["partnerOffset"]=theirs is {} q?P3(q.Translation):null};
                    log.Add($"partner {partnerText}: {partnerClip.Duration:0.###} s, {scene.PartnerShapeCount} shapes, own offset {(own is {} a?a.Translation.ToString():"none")}, partner offset {(theirs is {} b?b.Translation.ToString():"none")}");
                }
                scene.BindClip(loaded);
                if(fromArchive==null)clipSource=assets.Source(clipPath);
                result["clipSource"]=clipSource;
                log.Add($"clip {clipPath} (from {clipSource}):{loaded.Duration:0.###} s, {loaded.Frames} frames, {loaded.Tracks} tracks, {loaded.Events.Count} annotations");
                log.Add("  annotations: "+string.Join(" | ",loaded.Events.Select(e=>$"{e.Time:0.###} {e.Text}")));
                scene.SetTime(0);
                var pose=scene.Fo4PoseCounts();
                if(pose is {} p){
                    log.Add($"  pose: {p.Tracks} tracks, {p.Applied} applied to skeleton bones, {p.Unmatched} unmatched; mapping {p.Mapping}");
                    result["clip"]=clipPath;result["clipDuration"]=loaded.Duration;result["poseTracks"]=p.Tracks;result["poseBonesApplied"]=p.Applied;result["poseTracksUnmatched"]=p.Unmatched;result["poseMapping"]=p.Mapping;
                }else{log.Add("  pose: the clip did not bind");result["poseBonesApplied"]=0;}
                result["poseTrackNamesUnmatched"]=scene.ClipTracksUnmatched;
                log.Add("  unmatched track names: "+string.Join(", ",scene.ClipTracksUnmatched));
                result["weaponDrivenNodes"]=scene.WeaponDrivenNodes.ToArray();
                log.AddRange(scene.DescribeWeaponRig());
                log.AddRange(scene.Diagnostics.Where(d=>d.StartsWith("Animation")));
                var fractions=(Option("times")??"0,0.25,0.5,0.75").Split(',').Select(v=>double.Parse(v,invariant)).ToArray();
                var fovs=(Option("fov")??"").Split(',',StringSplitOptions.RemoveEmptyEntries).Select(v=>float.Parse(v,invariant)).ToArray();
                string? trackNode=Option("track")?.Split(':')[0],trackShape=Option("track")?.Split(':').Skip(1).FirstOrDefault();
                var samples=new List<Dictionary<string,object?>>();var pairSamples=new List<Dictionary<string,object?>>();result["pairedSamples"]=pairSamples;
                var offsets=new List<System.Numerics.Vector3>();var boneInWeapon=new List<System.Numerics.Vector3>();var inWeapon=new List<System.Numerics.Vector3>();var worldPoints=new List<System.Numerics.Vector3>();
                var cameraSamples=new List<Dictionary<string,object?>>();var cameraEyes=new List<System.Numerics.Vector3>();var cameraForwards=new List<System.Numerics.Vector3>();
                int index=0;
                // Every group of weapon shapes under a bone-named node, in any part: where its centre is per sample, in the
                // weapon's space, in the space of the skeleton bone of that name and in the space of its own node.
                var moving=new Dictionary<(int Part,string Node),(Scene.WeaponMovingGroup First,List<Dictionary<string,object?>> Samples,List<System.Numerics.Vector3> InWeapon,List<System.Numerics.Vector3> InBone,List<System.Numerics.Vector3> InNode,List<System.Numerics.Vector3> NodeInWeapon)>();
                var boneNames=scene.WeaponBoneNodeLocals().Select(n=>n.Node).Concat((Option("bones")??"").Split(',',StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var boneTracks=boneNames.ToDictionary(n=>n,_=>new List<Dictionary<string,object?>>(),StringComparer.OrdinalIgnoreCase);
                foreach(double fraction in fractions){
                    double t=fraction*loaded.Duration;scene.SetTime(t);Aim();
                    if(fovs.Length==0)await Capture($"frame-{index:00}-t{t:0.00}");
                    else foreach(float fov in fovs){scene.ViewmodelFov=fov;await Capture($"frame-{index:00}-t{t:0.00}-fov{fov:0}");}
                    ClothSmokeSample(t);
                    if(scene.PartnerClip!=null){
                        System.Numerics.Vector3? Own(string bone)=>scene.BoneWorld(bone)?.Translation;
                        double? Gap(System.Numerics.Vector3? a,System.Numerics.Vector3? b)=>a is {} x&&b is {} y?Math.Round((x-y).Length(),3):null;
                        var neck=scene.PartnerBoneWorld("Neck");
                        pairSamples.Add(new(){["time"]=Math.Round(t,4),["partnerPosed"]=scene.PartnerPosed,["rootToRoot"]=Gap(Own("Root"),scene.PartnerBoneWorld("Root")),["leftHandToPartnerNeck"]=Gap(Own("LArm_Hand"),neck),["rightHandToPartnerNeck"]=Gap(Own("RArm_Hand"),neck)});
                    }
                    var weaponNow=scene.BoneWorld("WEAPON");
                    foreach(var g in scene.WeaponMovingGroups()){
                        if(!moving.TryGetValue((g.Part,g.Node),out var m))moving[(g.Part,g.Node)]=m=(g,[],[],[],[],[]);
                        var row=new Dictionary<string,object?>{["time"]=Math.Round(t,3),["culled"]=g.Culled};
                        if(InSpace(g.Center,weaponNow) is {} cw){row["centerInWeaponSpace"]=P3(cw);m.InWeapon.Add(cw);}
                        if(InSpace(g.Center,scene.BoneWorld(g.Node)) is {} cb){row["centerInBoneSpace"]=P3(cb);m.InBone.Add(cb);}
                        if(InSpace(g.Center,g.NodeWorld) is {} cn){row["centerInNodeSpace"]=P3(cn);m.InNode.Add(cn);}
                        if(InSpace(g.NodeWorld.Translation,weaponNow) is {} nw){row["nodeInWeaponSpace"]=P3(nw);m.NodeInWeapon.Add(nw);}
                        m.Samples.Add(row);
                    }
                    foreach(string bone in boneNames)if(scene.BoneLocal(bone) is {} local)
                        boneTracks[bone].Add(new(){["time"]=Math.Round(t,3),["localTranslation"]=P3(local.Posed.Translation),["localRotationDegrees"]=Angle(local.Posed),["inWeaponSpace"]=scene.BoneWorld(bone) is {} bw&&InSpace(bw.Translation,weaponNow) is {} biw?P3(biw):null});
                    if(scene.FirstPersonCamera&&scene.FirstPersonCameraPose is {} cameraPose){
                        cameraSamples.Add(new(){["time"]=t,["eye"]=new[]{MathF.Round(cameraPose.Eye.X,3),MathF.Round(cameraPose.Eye.Y,3),MathF.Round(cameraPose.Eye.Z,3)},["forward"]=new[]{MathF.Round(cameraPose.Forward.X,4),MathF.Round(cameraPose.Forward.Y,4),MathF.Round(cameraPose.Forward.Z,4)}});
                        cameraEyes.Add(cameraPose.Eye);cameraForwards.Add(cameraPose.Forward);
                        var shakeNow=scene.ActiveCameraShake;var fovNow=scene.FirstPersonFovUsed;var plainForward=scene.FirstPersonCameraUnshakenForward??cameraPose.Forward;var row=cameraSamples[^1];
                        row["up"]=P3(cameraPose.Up);row["unshakenForward"]=new[]{MathF.Round(plainForward.X,4),MathF.Round(plainForward.Y,4),MathF.Round(plainForward.Z,4)};row["shakeTurnDegrees"]=Math.Round(2*Math.Asin(Math.Min(1,(cameraPose.Forward-plainForward).Length()/2.0))*180/Math.PI,4);row["shakeAnnotation"]=shakeNow?.Call.Text;row["shakeStrength"]=shakeNow?.Strength??0;row["shakeFade"]=shakeNow?.Fade??0;row["shakeApplied"]=shakeNow?.Applied??0;row["shakeTimeLeft"]=shakeNow?.TimeLeft??0;row["shakeAnglesDegrees"]=shakeNow is {} sn?new[]{MathF.Round(sn.AnglesDegrees.X,4),MathF.Round(sn.AnglesDegrees.Y,4),MathF.Round(sn.AnglesDegrees.Z,4)}:new float[3];
                        row["viewmodelFovUsed"]=fovNow.Viewmodel;row["worldFovUsed"]=fovNow.World;row["cameraControlFovAdjust"]=fovNow.Adjust;row["worldProjectionScale"]=Math.Round(Math.Tan(Scene.VerticalFov(fovNow.Viewmodel)*Math.PI/360)/Math.Tan(Scene.VerticalFov(fovNow.World)*Math.PI/360),5);row["animatedCameraSpan"]=scene.AnimatedCameraSpanStatus;
                        log.Add(FormattableString.Invariant($"  camera at {t:0.###} s: shake {(shakeNow==null?"none":$"{shakeNow.Call.Text} applied {shakeNow.Applied:0.###}, {shakeNow.TimeLeft:0.###} s left")}, turn {row["shakeTurnDegrees"]} degrees; FOV viewmodel {fovNow.Viewmodel:0.###}, world {fovNow.World:0.###}, Camera Control adjust {fovNow.Adjust:0.###}"));
                    }
                    if(trackNode!=null){
                        int partIndex=scene.WeaponPartOfNode(trackNode,trackShape);
                        var centroid=scene.WeaponPartCentroid(partIndex,trackShape,trackNode);var node=scene.WeaponNodeWorld(trackNode);var bone=scene.BoneWorld(trackNode);var weapon=scene.BoneWorld("WEAPON");
                        var sample=new Dictionary<string,object?>{["time"]=t,["culled"]=scene.CulledBones.ToArray()};
                        float[] P(System.Numerics.Vector3 v)=>[MathF.Round(v.X,3),MathF.Round(v.Y,3),MathF.Round(v.Z,3)];
                        if(centroid is {} c)sample["partCenterWorld"]=P(c);
                        if(node is {} n)sample["nodeWorld"]=P(n.Translation);
                        if(bone is {} b)sample["boneWorld"]=P(b.Translation);
                        if(centroid is {} c2&&bone is {} b2&&System.Numerics.Matrix4x4.Invert(b2,out var inverseBone)){var o=System.Numerics.Vector3.Transform(c2,inverseBone);sample["centerInBoneSpace"]=P(o);offsets.Add(o);}
                        if(bone is {} b4&&weapon is {} w4&&System.Numerics.Matrix4x4.Invert(w4,out var inverseWeapon4)){var o=System.Numerics.Vector3.Transform(b4.Translation,inverseWeapon4);sample["boneInWeaponSpace"]=P(o);boneInWeapon.Add(o);}
                        if(centroid is {} c3&&weapon is {} w&&System.Numerics.Matrix4x4.Invert(w,out var inverseWeapon)){var o=System.Numerics.Vector3.Transform(c3,inverseWeapon);sample["centerInWeaponSpace"]=P(o);inWeapon.Add(o);worldPoints.Add(c3);}
                        samples.Add(sample);
                        log.Add("  track "+JsonSerializer.Serialize(sample));
                    }
                    index++;
                }
                if(moving.Count>0||boneNames.Length>0){
                    var rows=new List<Dictionary<string,object?>>();var undriven=new List<string>();
                    foreach(var ((part,node),m) in moving.OrderBy(m=>m.Key.Part).ThenBy(m=>m.Key.Node,StringComparer.OrdinalIgnoreCase)){
                        float travel=Spread(m.InWeapon),boneDrift=Spread(m.InBone),nodeDrift=Spread(m.InNode);
                        rows.Add(new(){["part"]=part,["partModel"]=part<scene.WeaponParts.Count?scene.WeaponParts[part].Model:null,["node"]=node,["drivenByClip"]=m.First.Driven,["shapes"]=m.First.Shapes,["vertices"]=m.First.Vertices,
                            ["maxTravelInWeaponSpace"]=travel,["driftInSkeletonBoneSpace"]=boneDrift,["driftInOwnNodeSpace"]=nodeDrift,["nodeTravelInWeaponSpace"]=Spread(m.NodeInWeapon),["moves"]=travel>0.5f,["followsBone"]=boneDrift<0.05f,["samples"]=m.Samples});
                        log.Add(FormattableString.Invariant($"  moving part: {node} of part {part} ({(part<scene.WeaponParts.Count?Path.GetFileName(scene.WeaponParts[part].Model):"")}), {(m.First.Driven?"driven by the clip":"NOT driven: the clip has no track for it")}, {m.First.Shapes.Count} shape(s) [{string.Join(", ",m.First.Shapes.Take(6))}]: travel in weapon space {travel:0.###}, drift in the skeleton bone's space {boneDrift:0.#####}, drift in its own node's space {nodeDrift:0.#####}"));
                        log.Add("      centre in weapon space per sample: "+string.Join(" | ",m.InWeapon.Select(v=>FormattableString.Invariant($"({v.X:0.##}, {v.Y:0.##}, {v.Z:0.##})"))));
                        if(!m.First.Driven)undriven.Add($"{node} of part {part}");
                    }
                    result["movingParts"]=rows;result["skeletonNamedNodesWithShapesNotDriven"]=undriven;
                    log.Add("  skeleton-named nodes with shapes that the clip does not drive: "+(undriven.Count==0?"none":string.Join(", ",undriven)));
                    var boneRows=new Dictionary<string,object?>();
                    foreach(var (bone,samplesOfBone) in boneTracks){
                        if(samplesOfBone.Count==0)continue;
                        boneRows[bone]=new Dictionary<string,object?>{["hasTrack"]=scene.ClipTrackBones.Contains(bone),["samples"]=samplesOfBone};
                        log.Add($"  bone {bone} ({(scene.ClipTrackBones.Contains(bone)?"has a track":"no track")}): local translation per sample "+string.Join(" | ",samplesOfBone.Select(s=>"("+string.Join(", ",((float[])s["localTranslation"]!).Select(v=>v.ToString("0.###",invariant)))+") rot "+((float)s["localRotationDegrees"]!).ToString("0.#",invariant))));
                    }
                    result["weaponBonesInClip"]=boneRows;
                }
                if(cameraSamples.Count>0){
                    float eyeTravel=cameraEyes.Max(x=>cameraEyes.Max(y=>(x-y).Length()));
                    double turn=cameraForwards.Max(x=>cameraForwards.Max(y=>Math.Acos(Math.Clamp(System.Numerics.Vector3.Dot(x,y),-1,1))*180/Math.PI));
                    result["firstPersonCameraSamples"]=cameraSamples;result["firstPersonCameraEyeTravel"]=eyeTravel;result["firstPersonCameraTurnDegrees"]=turn;
                    log.Add($"  first-person camera over the samples: eye travel {eyeTravel:0.###} units, view direction turns up to {turn:0.##} degrees");
                }
                if(Option("scrub")=="1"&&cameraSamples.Count>0){
                    // Jumps back to every sample time, last first, and compares the camera with the forward pass.
                    double worst=0;var scrubRows=new List<Dictionary<string,object?>>();
                    for(int i=cameraSamples.Count-1;i>=0;i--){
                        double t=(double)cameraSamples[i]["time"]!;scene.SetTime(t);Aim();await Capture($"scrub-{i:00}-t{t:0.00}");
                        if(scene.FirstPersonCameraPose is not {} again)continue;
                        double turnBack=2*Math.Asin(Math.Min(1,(again.Forward-cameraForwards[i]).Length()/2.0))*180/Math.PI,moveBack=(again.Eye-cameraEyes[i]).Length();worst=Math.Max(worst,Math.Max(turnBack,moveBack));
                        scrubRows.Add(new(){["time"]=t,["forwardDifferenceDegrees"]=turnBack,["eyeDifference"]=moveBack,["shakeApplied"]=scene.ActiveCameraShake?.Applied??0});
                    }
                    result["scrubDeterminism"]=new Dictionary<string,object?>{["worstDifference"]=worst,["same"]=worst<1e-3,["samples"]=scrubRows};
                    log.Add($"  scrub check: jumping back to {scrubRows.Count} sample times gives the same camera within {worst:0.######} (degrees or units)");if(worst>=1e-3)Environment.ExitCode=1;
                }
                if(trackNode!=null){
                    result["track"]=new Dictionary<string,object?>{["node"]=trackNode,["shapeFilter"]=trackShape,["samples"]=samples,
                        ["maxOffsetDriftInBoneSpace"]=Spread(offsets),["maxTravelInWeaponSpace"]=Spread(inWeapon),["maxTravelInWorld"]=Spread(worldPoints),["maxBoneTravelInWeaponSpace"]=Spread(boneInWeapon),
                        ["followsBone"]=offsets.Count>=2&&Spread(offsets)<0.05f,["travels"]=inWeapon.Count>=2&&Spread(inWeapon)>0.5f};
                    log.Add($"  track {trackNode}: offset drift in bone space {Spread(offsets):0.####}, travel in weapon space {Spread(inWeapon):0.###}, travel in world {Spread(worldPoints):0.###}; the bone itself travels {Spread(boneInWeapon):0.###} in weapon space");
                }
            }
            if(Option("fptoggle")=="1"&&scene.WeaponRecord!=null){
                // Switching the view through the scene API: the weapon record is assembled again for the other view.
                bool was=scene.FirstPerson;string Files(WeaponBuild? b)=>b==null?"none":$"firstPerson {b.FirstPerson}, {b.Parts.Count(p=>p.FirstPersonVariant)} of {b.Parts.Count} parts use a first person file";
                string before=Files(scene.WeaponBuild);
                scene.FirstPerson=!was;scene.RebuildFo4Actor();string flipped=Files(scene.WeaponBuild);int rigAfter=scene.WeaponRigShapes;
                await Capture("view-toggled");
                scene.FirstPerson=was;scene.RebuildFo4Actor();string back=Files(scene.WeaponBuild);
                bool ok=scene.WeaponBuild?.FirstPerson==was&&flipped!=before&&back==before&&rigAfter>0;
                result["viewToggle"]=new Dictionary<string,object?>{["before"]=before,["toggled"]=flipped,["back"]=back,["weaponRigShapesWhileToggled"]=rigAfter,["ok"]=ok};
                log.Add($"view toggle through FirstPerson + RebuildFo4Actor: before [{before}], toggled [{flipped}] with {rigAfter} weapon shapes, back [{back}]: {(ok?"ok":"FAILED")}");
                if(!ok)Environment.ExitCode=1;
            }
            if(Option("fpcam")=="1"){
                string status=scene.FirstPersonCameraStatus;
                scene.FirstPersonCamera=false;await Capture("orbit-after-first-person");
                bool restored=Math.Abs(viewport.FieldOfViewYDegrees-orbitFov)<1e-4f&&!viewport.camera.ViewOverrideActive&&(viewport.camera.FocusPosition-orbitFocus).Length<1e-3f&&Math.Abs(viewport.camera.distance-orbitDistance)<1e-3f&&(viewport.camera.GetEyePosition()-orbitEye).Length<1e-3f;
                result["orbitRestoredAfterFirstPersonCamera"]=restored;result["orbitFovY"]=orbitFov;result["firstPersonCamera"]=status;
                log.Add("first-person camera: "+status);
                log.Add($"orbit camera after turning the first-person camera off: restored {restored} (FOV {viewport.FieldOfViewYDegrees} was {orbitFov}, distance {viewport.camera.distance} was {orbitDistance}, override {viewport.camera.ViewOverrideActive})");
                if(!restored)Environment.ExitCode=1;
            }
            await ClothSmokeFinish(Option,result,log);
            if(Option("materials")=="2")log.AddRange(scene.Fo4MaterialLines().Select(l=>"  "+l));
            result["captures"]=captures;
            result["diagnostics"]=scene.Diagnostics.Take(60).ToArray();
            log.Add("diagnostics:");log.AddRange(scene.Diagnostics.Take(60).Select(d=>"  "+d));
        }catch(Exception ex){log.Add("FAIL "+ex);result["error"]=ex.Message;Environment.ExitCode=1;}
        finally{
            try{File.WriteAllLines(Path.Combine(output,"fo4-character-smoke.txt"),log);if(!probing)File.WriteAllText(Path.Combine(output,"fo4-character-smoke.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));}
            finally{Close();}
        }
    }
}
