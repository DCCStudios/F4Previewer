using System.Globalization;
using System.Numerics;
using FO4_Base_Library;

namespace FO4Preview;

// --fo4-pose-check <data folder> [more data folders]: binds FO4 clips to the skeleton their path resolves to and
// samples poses, without a window. Each folder is a loose Data folder (it holds "Meshes"); an earlier folder wins.
// Writes fo4-pose-check.txt beside the exe: per clip, how many bones resolve, whether every sampled bone transform is
// finite with an orthonormal rotation, and how far the named bones move.
public static class Fo4AnimPoseCheck
{
    // Clip game path and the bones that must move in it (world position or orientation changes over the clip).
    static readonly (string Clip,string[] Moving)[] Cases=[
        (@"meshes\actors\character\animations\mt\neutral\walkforward.hkx",["LLeg_Thigh","RLeg_Calf","LArm_UpperArm"]),
        (@"meshes\actors\character\animations\weapon\huntingrifle\wpnreload.hkx",["WeaponMagazine","LArm_Hand","RArm_Hand"]),
        (@"meshes\actors\character\_1stperson\animations\huntingrifle\wpnreload.hkx",["WeaponMagazine","LArm_Hand","RArm_Hand"]),
        (@"meshes\actors\character\_1stperson\animations\huntingrifle\wpnpitchdownsightedadd.hkx",[]),
        (@"meshes\actors\character\animations\mt\neutral\stand_to_run_l90.hkx",[]),
        (@"meshes\actors\character\animations\mt\neutral\run_to_run_r180.hkx",[]),
        (@"meshes\actors\character\animations\mt\neutral\jumprun.hkx",[]),
        (@"meshes\actors\powerarmor\animations\mt\runforward.hkx",["LLeg_Thigh","RLeg_Calf"]),
        (@"meshes\actors\powerarmor\_1stperson\animations\1hm\runforward.hkx",["LArm_ForeArm1"]),
        (@"meshes\actors\deathclaw\animations\deathclaw_runforward.hkx",["Tail4"]),
        (@"meshes\actors\dogmeat\animations\default\neutral\runforward.hkx",["Dogmeat_Front_LLegAnkle"]),
        (@"meshes\actors\supermutant\animations\mt\neutral\walkforward.hkx",[]),
        (@"meshes\actors\character\_1stperson\animations\laserpistol\wpnreload.hkx",["WeaponMagazine"]),
        (@"meshes\actors\character\animations\furniture\workbenchchemistrya\enterfromstand.hkx",[]),
        (@"meshes\actors\turret\animations\mounted\idle_weapready.hkx",[]),
        (@"meshes\actors\dlc03\character\_1stperson\animations\gammarifle\wpnreload.hkx",[]),
    ];
    public static int Run(string[] folders)
    {
        var inv=CultureInfo.InvariantCulture;var text=new List<string>();int failures=0;
        string? Find(string gamePath)=>folders.Select(f=>Path.Combine(f,gamePath)).FirstOrDefault(File.Exists);
        // Extra clips can be named after the folders as game paths; a folder is anything that exists as a directory.
        var cases=Cases.ToList();
        foreach(string extra in folders.Where(f=>!Directory.Exists(f)))cases.Add((Fo4Anim.GamePath(extra),[]));
        folders=folders.Where(Directory.Exists).ToArray();
        // The rig lookup works on game paths; it gets every skeleton and character file under the folders.
        var known=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(string folder in folders.Reverse())foreach(string file in Directory.EnumerateFiles(folder,"*.hkx",SearchOption.AllDirectories)){
            string lower=file.ToLowerInvariant();
            if(lower.Contains(@"\characterassets\")||lower.Contains(@"\characters\"))known[Fo4Anim.GamePath(Path.GetRelativePath(folder,file).Insert(0,@"\"))]=file;
        }
        var rigs=new Fo4RigIndex(known.Keys,p=>File.ReadAllBytes(known[p]));
        foreach(var (clipPath,moving) in cases){
            text.Add(clipPath);
            try{
                string? clipFile=Find(clipPath);
                if(clipFile==null){text.Add("  SKIP clip not found");continue;}
                var clip=AnimationClip.Load(File.ReadAllBytes(clipFile));
                var choice=rigs.Resolve(clipPath,clip);
                string? hkxFile=Find(choice.Hkx),nifFile=Find(choice.Nif);
                text.Add($"  skeleton {choice.Kind}: {choice.Hkx} ({(hkxFile==null?"missing":"found")}), {choice.Nif} ({(nifFile==null?"missing":"found")})");
                if(hkxFile==null||nifFile==null){text.Add("  FAIL skeleton files missing");failures++;continue;}
                byte[] hkx=File.ReadAllBytes(hkxFile);
                var live=new SkeletonInstance();
                if(!live.LoadFromBytes(File.ReadAllBytes(nifFile))){text.Add("  FAIL skeleton NIF did not load");failures++;continue;}
                int nifBones=live.SkeletonDictionary.Count;
                var rig=HkxObjectGraphParser_Class.BuildGraph(HkxPackfileParser_Class.Parse(hkx)).EsqueletoDeAnimacion()??throw new InvalidDataException("skeleton.hkx has no animation skeleton");
                var names=rig.Bones.Select(b=>b.Name).ToList();
                int missing=names.Count(n=>!live.SkeletonDictionary.ContainsKey(n));
                if(missing>0)text.Add("  rig bones not in the NIF: "+string.Join(", ",names.Where(n=>!live.SkeletonDictionary.ContainsKey(n))));int merged=live.MergeHkxSkeleton(hkx);
                text.Add($"  rig \"{rig.Name}\": {names.Count} bones, {rig.FloatSlots?.Count??0} float slots; NIF {nifBones} nodes, {missing} rig bones not in the NIF, MergeHkxSkeleton returned {merged}, {names.Count(n=>!live.SkeletonDictionary.ContainsKey(n))} rig bones unresolved after it");
                var trackBones=Enumerable.Range(0,clip.Tracks).Select(t=>clip.TrackToBone.Length>t?clip.TrackToBone[t]:t).ToList();
                // A first-person clip carries one bone more than the first-person skeleton has; the rig lookup accepts that too.
                int extra=choice.Hkx is Fo4Anim.FirstPersonSkeleton or Fo4Anim.PowerArmorFirstPersonSkeleton?1:0;
                int outside=trackBones.Count(b=>b<0||b>=names.Count+extra);
                var trackNames=trackBones.Where(b=>b>=0&&b<names.Count).Select(b=>names[b]).ToList();
                text.Add(string.Create(inv,$"  clip {clip.AnimationClass}: {clip.Duration:0.###} s, {clip.Frames} frames, {clip.Fps:0.##} fps, {clip.Tracks} tracks, {clip.FloatTracks} float tracks, binding \"{clip.SkeletonName}\" ({(clip.TrackToBone.Length==0?"no track map, track i is bone i":clip.TrackToBone.Length+" mapped tracks")}), blend hint {clip.BlendHint}"));
                text.Add($"  tracks: {outside} outside the rig, {trackNames.Count(n=>!live.SkeletonDictionary.ContainsKey(n))} with no bone in the live skeleton");
                if(outside>0){text.Add("  FAIL tracks outside the rig");failures++;}
                var session=HkxPoseImportSession.Create(hkx,clip.Bytes,live,clipPath,choice.Hkx);
                const int samples=17;
                var first=new Dictionary<string,(Vector3 Position,NiflySharp.Structs.Matrix33 Rotation)>(StringComparer.OrdinalIgnoreCase);
                var travel=new Dictionary<string,(float Move,float Turn)>(StringComparer.OrdinalIgnoreCase);
                int bad=0,skewed=0,imported=0;double worst=0;
                for(int i=0;i<samples;i++){
                    float t=(float)(clip.Duration*i/(samples-1));
                    var result=session.BuildPoseAtTime(t,"check",false);imported=Math.Max(imported,result.ImportedBoneCount);
                    live.ApplyPose(result.Pose);
                    foreach(var (name,bone) in live.SkeletonDictionary){
                        var world=bone.GetGlobalTransform;var p=world.Translation;var r=world.Rotation;
                        float[] m=[r.M11,r.M12,r.M13,r.M21,r.M22,r.M23,r.M31,r.M32,r.M33];
                        if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||m.Any(v=>!float.IsFinite(v))){bad++;continue;}
                        Vector3 a=new(m[0],m[1],m[2]),b=new(m[3],m[4],m[5]),c=new(m[6],m[7],m[8]);
                        double error=new[]{Math.Abs(a.Length()-1),Math.Abs(b.Length()-1),Math.Abs(c.Length()-1),Math.Abs(Vector3.Dot(a,b)),Math.Abs(Vector3.Dot(a,c)),Math.Abs(Vector3.Dot(b,c))}.Max();
                        if(error>worst)worst=error;if(error>0.01)skewed++;
                        if(i==0){first[name]=(p,r);travel[name]=(0,0);continue;}
                        var (p0,r0)=first[name];
                        // Angle between the first and the current orientation, from the trace of R0^T R.
                        float trace=r0.M11*r.M11+r0.M12*r.M12+r0.M13*r.M13+r0.M21*r.M21+r0.M22*r.M22+r0.M23*r.M23+r0.M31*r.M31+r0.M32*r.M32+r0.M33*r.M33;
                        float angle=MathF.Acos(Math.Clamp((trace-1)/2,-1,1))*180/MathF.PI;
                        var old=travel[name];travel[name]=(Math.Max(old.Move,(p-p0).Length()),Math.Max(old.Turn,angle));
                    }
                }
                live.ApplyPose(null);
                text.Add(string.Create(inv,$"  sampled {samples} times: {imported} bones posed, {bad} non-finite bone transforms, {skewed} rotations off orthonormal (worst error {worst:0.#####})"));
                if(bad>0||skewed>0){text.Add("  FAIL bad bone transforms");failures++;}
                var top=travel.OrderByDescending(t=>t.Value.Move).Take(6).Select(t=>string.Create(inv,$"{t.Key} {t.Value.Move:0.#}u/{t.Value.Turn:0.#}deg"));
                text.Add("  most travel: "+string.Join(", ",top));
                text.Add("  first rig bones: "+string.Join(", ",names.Take(5).Where(travel.ContainsKey).Select(n=>string.Create(inv,$"{n} {travel[n].Move:0.#}u/{travel[n].Turn:0.#}deg"))));
                foreach(string bone in moving){
                    if(!travel.TryGetValue(bone,out var moved)){text.Add($"  FAIL bone {bone} is not in the live skeleton");failures++;continue;}
                    bool ok=moved.Move>0.5f||moved.Turn>2;if(!ok)failures++;
                    text.Add(string.Create(inv,$"  {(ok?"PASS":"FAIL")} {bone} moves {moved.Move:0.##} units, turns {moved.Turn:0.#} degrees"));
                }
                if(travel.Count>0&&travel.Values.All(v=>v.Move<0.01f&&v.Turn<0.05f)&&clip.Frames>2&&!clip.Additive){text.Add("  FAIL nothing moves");failures++;}
                if(clip.Events.Count>0)text.Add(string.Create(inv,$"  events: {clip.Events.Count} annotations, {clip.Sounds.Count} sounds, {clip.BoneCulls.Count} bone culls, {clip.AnimObjects.Count} AnimObject events, {clip.WeaponFires.Count} fires, {clip.ReloadCompletes.Count} reloadComplete, {clip.ShellEjects.Count} shell ejects, {clip.CameraEvents.Count} camera events, {clip.SpeedChanges.Count} speed changes"));
                foreach(var cull in clip.BoneCulls)text.Add(string.Create(inv,$"    {cull.Time:0.###} s {(cull.Culled?"hide":"show")} {cull.Bone}{(live.SkeletonDictionary.ContainsKey(cull.Bone)?"":" (not a bone of this skeleton)")}"));
                if(clip.BoneCulls.Count>0){
                    var changes=clip.BoneCulls.Select(c=>c.Time).Distinct().OrderBy(t=>t).ToList();
                    text.Add("    hidden bones just after each change: "+string.Join(" | ",changes.Select(t=>string.Create(inv,$"{t:0.###} s: {string.Join(",",clip.CulledBonesAt(t).OrderBy(b=>b).DefaultIfEmpty("none"))}"))));
                }
                var motion=clip.Motion(clip.Duration);
                text.Add(string.Create(inv,$"  root motion ({clip.MotionSource}, {clip.MotionSamples} samples): ends at ({motion.Position.X:0.##}, {motion.Position.Y:0.##}, {motion.Position.Z:0.##}), yaw {motion.Yaw*180/Math.PI:0.#} degrees, {(clip.Duration>0?motion.Position.Length()/clip.Duration:0):0.#} units/s"));
            }catch(Exception ex){text.Add("  FAIL "+ex.GetType().Name+": "+ex.Message.ReplaceLineEndings(" "));failures++;}
        }
        text.Insert(0,$"FO4 pose check: {cases.Count} clips, {failures} failures");
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"fo4-pose-check.txt"),text);
        return failures==0?0:1;
    }
}
