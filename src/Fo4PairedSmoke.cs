using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using FO4_Base_Library;
using FO4_Base_Library.Havok.Canon.Objects;

namespace FO4Preview;

// --fo4-paired-smoke <Data> lead=<hkx> partner=<hkx> times=0,0.5,... out=<dir> [place=auto|offset|none] [bones=a,b,...]
//
// Poses two human skeletons, one per clip of a paired animation, at the same times and writes where their bones are
// in the space the pair shares. No window: the poses come from the same engine session --fo4-pose-check uses.
//
// Each paired clip carries an hkSimpleLocalFrame named "SyncAnimOffset" (16 floats: rotation columns 0, 1, 2, then the
// translation). The game does not read that frame: the OG 1.10.163 exe has no "SyncAnimOffset" string. It reads the
// same numbers from Meshes\AnimTextData\SyncAnimData\ResolvedSyncAnimData.txt (parser RVA 0x812CA0) and every frame
// steers the actors toward scene x offset x clip motion since time 0, for the lead as well as the partner (0x80E860,
// notes in E:\tmp\fo4prev\re-paired\NOTES.md). That is place=offset here. Nothing in that code looks at the Root
// bone track, so a lead clip that also holds the offset as a Root constant has it twice in game; place=auto drops
// the second copy and is NOT the exe's rule. The JSON says what was done per actor and also holds every bone in the
// actor's own space, so another rule can be applied to the same numbers.
//
//   world = SyncAnimOffset x root motion x bone        (place=offset)
//   world =                  root motion x bone        (place=none)
//   place=auto is place=offset, except for a clip whose Root track already sits on the offset's translation at the
//   first frame (the vanilla lead clips): the offset is then not applied a second time.
//
// The pictures are line drawings of the two skeletons from above, from the front and from the side, not bodies.
public static class Fo4PairedSmoke
{
    public const string Switch="--fo4-paired-smoke";
    static readonly string[] DefaultBones=["Root","COM","Neck","LArm_Hand","RArm_Hand"];
    const string Usage=Switch+" <Data folder> lead=<hkx> partner=<hkx> times=0,0.5,... out=<folder> [place=auto|offset|none] [bones=Root,COM,...]";

    sealed class Actor
    {
        public required string Role,File;
        public required AnimationClip Clip;
        public required SkeletonInstance Live;
        public required HkxPoseImportSession Session;
        public float[]? Offset;
        public Matrix4x4 Sync=Matrix4x4.Identity;
        public bool Applied;
        public string Placement="";
        public Vector3 RootAtStart;
        public List<(string Bone,string? Parent)> Hierarchy=[];
        // Per requested time: every bone's position in the actor's own space and in the shared space.
        public List<Dictionary<string,(Vector3 Actor,Vector3 World)>> Frames=[];
        public List<(Vector3 Position,float Yaw)> Motions=[];
    }

    public static int Run(string[] args)
    {
        var inv=CultureInfo.InvariantCulture;
        int at=Array.IndexOf(args,Switch);
        var rest=args.Skip(at+1).TakeWhile(a=>!a.StartsWith("--")).ToList();
        var keys=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);string? data=null;
        foreach(string a in rest){
            int eq=a.IndexOf('=');
            // A drive path such as D:\Data has no key in front of it; a key is letters only.
            if(eq>0&&a[..eq].All(char.IsLetter))keys[a[..eq]]=a[(eq+1)..];else data??=a;
        }
        int Fail(string message,int code){Console.Error.WriteLine(message);try{File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"skipped.txt"),"FAILED: "+message);}catch(IOException){}return code;}
        if(data==null||!keys.TryGetValue("lead",out string? leadFile)||!keys.TryGetValue("partner",out string? partnerFile)||!keys.TryGetValue("out",out string? outFolder))
            return Fail("Usage: "+Usage,2);
        string place=keys.GetValueOrDefault("place","auto").ToLowerInvariant();
        if(place is not("auto" or "offset" or "none"))return Fail("place= must be auto, offset or none.",2);
        var times=new List<double>();
        foreach(string part in keys.GetValueOrDefault("times","0").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            if(!double.TryParse(part,NumberStyles.Float,inv,out double t)||t<0)return Fail($"times= holds \"{part}\", which is not a time in seconds.",2);
            times.Add(t);
        }
        if(times.Count==0)times.Add(0);
        string[] wanted=keys.TryGetValue("bones",out string? boneList)?boneList.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries):DefaultBones;
        foreach(string file in new[]{leadFile,partnerFile})if(!File.Exists(file))return Fail("Clip not found: "+file,2);
        if(!Directory.Exists(data))return Fail("Data folder not found: "+data,2);
        var notes=new List<string>();
        try{
            Directory.CreateDirectory(outFolder);
            var mounted=Fo4Mount.Mount(data,null,[],new Fo4Mount.Options{LoadRecords=false});var assets=mounted.Assets;
            string hkxPath=Fo4Anim.ThirdPersonSkeleton,nifPath=Path.ChangeExtension(hkxPath,"nif");
            if(!assets.Exists(hkxPath)||!assets.Exists(nifPath))return Fail($"{data} has no {hkxPath} and {nifPath}, loose or in an archive.",1);
            byte[] hkx=assets.Read(hkxPath),nif=assets.Read(nifPath);
            var actors=new List<Actor>();
            foreach(var (role,file) in new[]{("lead",leadFile),("partner",partnerFile)}){
                var clip=AnimationClip.Load(File.ReadAllBytes(file));
                var live=new SkeletonInstance();
                if(!live.LoadFromBytes(nif))return Fail(nifPath+" did not load.",1);
                live.MergeHkxSkeleton(hkx);
                var actor=new Actor{Role=role,File=Path.GetFullPath(file),Clip=clip,Live=live,Session=HkxPoseImportSession.Create(hkx,clip.Bytes,live,file,hkxPath)};
                foreach(var (name,bone) in live.SkeletonDictionary)actor.Hierarchy.Add((name,bone.Parent?.BoneName));
                var graph=HkxObjectGraphParser_Class.BuildGraph(HkxPackfileParser_Class.Parse(clip.Bytes));
                var frames=HkObj_HkSimpleLocalFrame.Todos(graph);
                var frame=frames.FirstOrDefault(f=>string.Equals(f.Name,"SyncAnimOffset",StringComparison.OrdinalIgnoreCase));
                // The engine's reader does not always resolve the frame's name. A file with one local frame and the
                // text SyncAnimOffset in it has no other candidate.
                if(frame==null&&frames.Count==1&&clip.Bytes.AsSpan().IndexOf("SyncAnimOffset"u8)>=0){
                    frame=frames[0];notes.Add($"{role}: the local frame's name read as \"{frame.Name}\"; it is taken as SyncAnimOffset because it is the only local frame and the file holds that name.");
                }
                if(frame?.Transform is {Length:>=16} f16){
                    actor.Offset=f16.Take(16).ToArray();
                    // Stored columns become the rows of a row-vector matrix: v x M moves a point as the column matrix would.
                    actor.Sync=new Matrix4x4(f16[0],f16[1],f16[2],0,f16[4],f16[5],f16[6],0,f16[8],f16[9],f16[10],0,f16[12],f16[13],f16[14],1);
                }else notes.Add($"{role}: the clip has no SyncAnimOffset local frame"+(frames.Count>0?" (local frames in the file: "+string.Join(", ",frames.Select(x=>x.Name))+")":"")+".");
                actor.RootAtStart=Pose(actor,0).TryGetValue("Root",out var root)?root:Vector3.Zero;
                bool rootHoldsIt=actor.Offset!=null&&actor.Sync.Translation.Length()>.05f&&(actor.RootAtStart-actor.Sync.Translation).Length()<.05f;
                actor.Applied=actor.Offset!=null&&(place=="offset"||place=="auto"&&!rootHoldsIt);
                actor.Placement=actor.Offset==null?"no SyncAnimOffset in the clip: root motion and tracks only"
                    :place=="none"?"place=none: SyncAnimOffset not applied, root motion and tracks only"
                    :actor.Applied?"SyncAnimOffset applied: world = SyncAnimOffset x root motion x bone"+(rootHoldsIt?" (place=offset; note the Root track also holds the offset's translation at the first frame, so it counts twice)":"")
                    :"SyncAnimOffset NOT applied: the Root track sits on the offset's translation at the first frame, so the tracks already place the actor (compared by translation only, not by turn)";
                foreach(double t in times){
                    double clipTime=Math.Min(t,clip.Duration);
                    if(t>clip.Duration+1e-6)notes.Add(string.Create(inv,$"{role}: time {t:0.####} is past the clip's end ({clip.Duration:0.####} s); the last pose is held."));
                    var motion=clip.Motion(clipTime);var turn=Matrix4x4.CreateRotationZ(motion.Yaw);
                    var bones=new Dictionary<string,(Vector3,Vector3)>(StringComparer.OrdinalIgnoreCase);
                    foreach(var (name,p) in Pose(actor,clipTime)){
                        var world=Vector3.Transform(p,turn)+motion.Position;
                        if(actor.Applied)world=Vector3.Transform(world,actor.Sync);
                        bones[name]=(p,world);
                    }
                    actor.Frames.Add(bones);actor.Motions.Add(motion);
                }
                live.ApplyPose(null);
                foreach(string bone in wanted)if(!live.SkeletonDictionary.ContainsKey(bone))notes.Add($"{role}: the skeleton has no bone named {bone}.");
                actors.Add(actor);
            }
            double[] V(Vector3 v)=>[Math.Round(v.X,4),Math.Round(v.Y,4),Math.Round(v.Z,4)];
            double Deg(double radians)=>Math.Round(radians*180/Math.PI,3);
            object Describe(Actor a){
                var end=a.Clip.Motion(a.Clip.Duration);
                return new{role=a.Role,file=a.File,animationClass=a.Clip.AnimationClass,duration=Math.Round(a.Clip.Duration,5),frames=a.Clip.Frames,fps=Math.Round(a.Clip.Fps,3),tracks=a.Clip.Tracks,
                    syncAnimOffset=a.Offset==null?null:new{floats=a.Offset.Select(x=>Math.Round(x,5)).ToArray(),translation=V(a.Sync.Translation),yawDegrees=Deg(Math.Atan2(a.Offset[1],a.Offset[0]))},
                    rootTrackAtStart=V(a.RootAtStart),
                    rootMotion=new{source=a.Clip.MotionSource,samples=a.Clip.MotionSamples,endPosition=V(end.Position),endYawDegrees=Deg(end.Yaw)},
                    offsetApplied=a.Applied,placement=a.Placement};
            }
            var rows=new List<object>();
            for(int i=0;i<times.Count;i++){
                double? Gap(string from,string to)=>actors[0].Frames[i].TryGetValue(from,out var a)&&actors[1].Frames[i].TryGetValue(to,out var b)?Math.Round((a.World-b.World).Length(),4):null;
                rows.Add(new{time=times[i],
                    actors=actors.Select(a=>new{role=a.Role,clipTime=Math.Round(Math.Min(times[i],a.Clip.Duration),5),
                        rootMotion=new{position=V(a.Motions[i].Position),yawDegrees=Deg(a.Motions[i].Yaw)},
                        bones=wanted.Where(a.Frames[i].ContainsKey).ToDictionary(b=>b,b=>new{world=V(a.Frames[i][b].World),actor=V(a.Frames[i][b].Actor)})}).ToArray(),
                    distances=new{rootToRoot=Gap("Root","Root"),leadLeftHandToPartnerNeck=Gap("LArm_Hand","Neck"),leadRightHandToPartnerNeck=Gap("RArm_Hand","Neck"),partnerLeftHandToLeadNeck=Swap(i,"LArm_Hand"),partnerRightHandToLeadNeck=Swap(i,"RArm_Hand")}});
            }
            double? Swap(int i,string hand)=>actors[1].Frames[i].TryGetValue(hand,out var a)&&actors[0].Frames[i].TryGetValue("Neck",out var b)?Math.Round((a.World-b.World).Length(),4):null;
            var pictures=Draw(actors,times,outFolder);
            var report=new{tool=Switch,data=Path.GetFullPath(data),skeleton=hkxPath,place,
                units="game units, Z up, +Y forward; angles in degrees about +Z",
                rule="world = SyncAnimOffset x root motion x bone when offsetApplied is true, else root motion x bone. 'actor' is the bone before root motion and offset. place=offset is the rule read from the game exe (offset applied to both actors, Root track not compensated); place=auto drops the offset for a clip whose Root track already holds it and is not the exe's rule.",
                actors=actors.Select(Describe).ToArray(),times=rows,pictures,notes};
            File.WriteAllText(Path.Combine(outFolder,"paired.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
            return 0;
        }catch(Exception ex){return Fail(ex.GetType().Name+": "+ex.Message,1);}
    }

    // Every bone's position in the actor's own space at a clip time.
    static Dictionary<string,Vector3> Pose(Actor actor,double time)
    {
        var result=actor.Session.BuildPoseAtTime((float)time,"paired",false);
        actor.Live.ApplyPose(result.Pose);
        var bones=new Dictionary<string,Vector3>(StringComparer.OrdinalIgnoreCase);
        foreach(var (name,bone) in actor.Live.SkeletonDictionary){var p=bone.GetGlobalTransform.Translation;bones[name]=new(p.X,p.Y,p.Z);}
        return bones;
    }

    // One picture per time: both skeletons as lines, seen from above (X right, Y up), from the front (X right, Z up)
    // and from the side (Y right, Z up). The scale and the framing are the same in every picture of a run.
    static List<string> Draw(List<Actor> actors,List<double> times,string folder)
    {
        var inv=CultureInfo.InvariantCulture;var files=new List<string>();
        // Bones far from the body (camera, weapon and anim object helpers) would shrink the figures; frame on the limbs.
        bool Framed(string name)=>!name.Contains("Camera",StringComparison.OrdinalIgnoreCase)&&!name.Contains("AnimObject",StringComparison.OrdinalIgnoreCase)&&!name.StartsWith("Weapon",StringComparison.OrdinalIgnoreCase)&&!name.Contains("Pipboy",StringComparison.OrdinalIgnoreCase);
        var all=actors.SelectMany(a=>a.Frames.SelectMany(f=>f.Where(b=>Framed(b.Key)).Select(b=>b.Value.World))).Where(p=>float.IsFinite(p.X)&&float.IsFinite(p.Y)&&float.IsFinite(p.Z)).ToList();
        if(all.Count==0)return files;
        Vector3 min=all.Aggregate(Vector3.Min),max=all.Aggregate(Vector3.Max),mid=(min+max)/2;
        float span=Math.Max(Math.Max(max.X-min.X,max.Y-min.Y),Math.Max(max.Z-min.Z,60))*1.15f;
        const int panel=560,margin=20,top=46;
        (string Title,Func<Vector3,PointF> Map)[] views=[
            ("From above: X right, Y up",p=>new(p.X-mid.X,p.Y-mid.Y)),
            ("From the front: X right, Z up",p=>new(p.X-mid.X,p.Z-mid.Z)),
            ("From the side: Y right, Z up",p=>new(p.Y-mid.Y,p.Z-mid.Z))];
        Color[] colours=[Color.FromArgb(255,150,40),Color.FromArgb(70,160,255)];
        for(int i=0;i<times.Count;i++){
            using var bitmap=new Bitmap(margin+views.Length*(panel+margin),top+panel+margin);
            using var g=Graphics.FromImage(bitmap);g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.FromArgb(24,26,30));
            using var font=new Font("Segoe UI",10);using var grid=new Pen(Color.FromArgb(52,56,64));using var axis=new Pen(Color.FromArgb(90,96,108));
            g.DrawString(string.Create(inv,$"time {times[i]:0.###} s    lead: {Path.GetFileName(actors[0].File)}    partner: {Path.GetFileName(actors[1].File)}"),font,Brushes.Gainsboro,margin,6);
            for(int v=0;v<views.Length;v++){
                float left=margin+v*(panel+margin),scale=panel/span;
                PointF At(Vector3 p){var q=views[v].Map(p);return new(left+panel/2f+q.X*scale,top+panel/2f-q.Y*scale);}
                g.DrawRectangle(grid,left,top,panel,panel);
                // The shared space's origin and its axes in this view, 20 units long.
                var origin=At(Vector3.Zero);
                g.DrawLine(axis,origin,At(new(20,0,0)));g.DrawLine(axis,origin,At(new(0,20,0)));g.DrawLine(axis,origin,At(new(0,0,20)));
                g.DrawString(views[v].Title,font,Brushes.Gray,left+6,top+4);
                var clip=g.Clip;g.SetClip(new RectangleF(left,top,panel,panel));
                for(int a=0;a<actors.Count;a++){
                    using var pen=new Pen(colours[a],2f);using var brush=new SolidBrush(colours[a]);var pose=actors[a].Frames[i];
                    foreach(var (bone,parent) in actors[a].Hierarchy){
                        if(parent==null||!Framed(bone)||!Framed(parent)||!pose.TryGetValue(bone,out var p)||!pose.TryGetValue(parent,out var q))continue;
                        g.DrawLine(pen,At(p.World),At(q.World));
                    }
                    if(pose.TryGetValue("Root",out var root)){var c=At(root.World);g.FillEllipse(brush,c.X-4,c.Y-4,8,8);}
                    if(pose.TryGetValue("Head",out var head)){var c=At(head.World);g.DrawEllipse(pen,c.X-6,c.Y-6,12,12);}
                }
                g.Clip=clip;
            }
            using(var lead=new SolidBrush(colours[0]))g.DrawString("lead",font,lead,margin,26);
            using(var partner=new SolidBrush(colours[1]))g.DrawString("partner",font,partner,margin+44,26);
            g.DrawString("dot = Root, ring = Head, grey lines = origin axes (20 units)",font,Brushes.Gray,margin+124,26);
            string name=string.Create(inv,$"paired-{i:00}-t{times[i]:0.000}.png");
            bitmap.Save(Path.Combine(folder,name),System.Drawing.Imaging.ImageFormat.Png);files.Add(name);
        }
        return files;
    }
}
