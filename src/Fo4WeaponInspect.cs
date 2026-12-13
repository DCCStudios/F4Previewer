using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using BSA_BA2_Library_DLL.BethesdaArchive.Core;
using FO4_Base_Library;

namespace FO4Preview;

// --weapon-inspect <dataFolder> <plugins.txt or "-"> <EditorID | * | nif:<game path> | stats> [modFolder...]
// Writes weapon-inspection.json beside the exe. For "*" also weapon-inspection-summary.txt (one line per weapon) and
// weapon-inspection-builds.jsonl (one JSON object per weapon: parts, sockets, transforms and node remaps of the
// default build, for comparing two versions of the assembly rules).
internal static class Fo4WeaponInspect
{
    static readonly JsonSerializerOptions Json=new(){WriteIndented=true,IncludeFields=true,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull};

    static bool Wanted(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".nif" or ".strings"||path.EndsWith("skeleton.hkx",StringComparison.OrdinalIgnoreCase);
    // Texture, voice and sound archives hold nothing this check reads.
    static bool Skip(string name)=>name.Contains(" - Textures",StringComparison.OrdinalIgnoreCase)||name.Contains(" - Voices",StringComparison.OrdinalIgnoreCase)||name.Contains(" - Sounds",StringComparison.OrdinalIgnoreCase);
    /// <summary>A load order mounted for record and mesh reading only: plugins by name, and the NIFs and string
    /// tables of loose folders and BA2 archives, with the game's precedence (loose over archive, later over earlier).
    /// The mounting itself is Fo4Mount's, shared with the character smoke.</summary>
    internal static Fo4Mount.Mounted Mount(string data,string? pluginsFile,IReadOnlyList<string> modFolders)
        =>Fo4Mount.Mount(data,pluginsFile,modFolders,new Fo4Mount.Options{Wanted=Wanted,LooseSubfolders=["meshes","strings"],SkipArchive=Skip});

    static readonly JsonSerializerOptions Compact=new(){IncludeFields=true,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull};
    static float[] Rounded(Matrix4x4 m)=>Flat(m).Select(v=>MathF.Round(v,4)).ToArray();
    /// <summary>One weapon's default build on one line, for comparing two versions of the assembly rules: which
    /// parts are shown, what each sits on and where, and where each remapped node ends up.</summary>
    static object Row(Fo4Records db,string plugin,WeaponBuild b)=>new{e=b.EditorId,p=plugin,sel=b.Selection.Mods.Select(m=>db.EditorId(m.OmodKey)+(m.Index!=0?"#"+m.Index:"")),
        parts=b.Parts.Select(p=>new{i=p.Index,m=p.Model,o=p.OmodEditorId,ld=p.Loaded,at=p.Attached,why=p.NotAttachedReason,par=p.Parent,sock=p.ParentConnectPoint,plug=p.ChildConnectPoint,found=p.FoundIn,pn=p.ParentNode,pnp=p.ParentNodePart,np=p.NoPlug,sk=p.Skinned,dup=p.DuplicateOf,t=Rounded(p.Transform),dc=p.DirectChildLocal is {} dc?Rounded(dc):null,drv=p.DrivenNodes.Length>0?p.DrivenNodes:null}),
        remaps=b.NodeRemaps.Select(r=>new{k=r.Keyword,n=r.Node,part=r.Part,s=r.Socket,sp=r.SocketPart,pn=r.SocketParentNode,pnp=r.SocketParentNodePart,d=float.IsNaN(r.Distance)?(float?)null:MathF.Round(r.Distance,4),w=Rounded(r.SocketTransform),turn=MathF.Round(r.TurnFromSocket,2),note=r.Note}),
        issues=b.Issues.Where(i=>i.Severity!="Info").Select(i=>i.Class+": "+i.Detail),notAttached=b.ModsNotAttached.Select(db.EditorId),picks=b.Selection.Picks.Count>0?b.Selection.Picks.Select(k=>db.EditorId(k.Collection)+" -> "+db.EditorId(k.Chosen)+" of "+k.Alternatives.Count+(k.Optional?" optional":"")):null};
    static float[] V(Vector3 v)=>[MathF.Round(v.X,3),MathF.Round(v.Y,3),MathF.Round(v.Z,3)];
    static float[] Flat(Matrix4x4 m)=>[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];
    static object Describe(Fo4WeaponAssembler assembler,WeaponBuild build)
    {
        var data=assembler.Data;
        return new{build.EditorId,build.Weapon,build.FormType,build.FirstPerson,combination=build.Selection.Combination,
            installed=build.Selection.Mods.Select(m=>new{mod=data.EditorId(m.OmodKey),m.OmodKey,m.Index,attachPoint=data.EditorId(data.Omod(m.OmodKey)?.AttachPoint)}),
            parts=build.Parts.Select(p=>new{p.Index,p.InstanceOrder,p.Model,p.FirstPersonVariant,p.Exists,p.Loaded,p.Attached,p.NotAttachedReason,omod=p.OmodEditorId,attachPoint=p.AttachPointEditorId,oneOf=p.OneOf>0?p.OneOf:(int?)null,p.Parent,p.ParentConnectPoint,p.ChildConnectPoint,p.FoundIn,p.ParentNode,p.ParentNodePart,p.ParentNodeOrdinal,p.ParentNodeIsSkeletonBone,p.SocketNamesMissingBone,
                translation=new[]{p.Transform.M41,p.Transform.M42,p.Transform.M43},transform=Flat(p.Transform),localToParentNode=Flat(p.LocalToParentNode),residual=p.Residual,p.Skinned,p.NoPlug,p.DuplicateOf,p.ColorIndex,
                sockets=p.Nif?.AllSockets.Select(s=>$"{s.Name} @ {(s.ParentNodeFound?s.ParentNode:"("+s.ParentNode+")")}{(s.Carrier>0?" carried by "+p.Nif.Tree[s.Carrier].Name:"")}"),plugs=p.Nif?.Children,hasPlugData=p.Nif?.HasPlugData,p.SkeletonNodes,p.DrivenNodes,
                shapes=p.Nif?.Shapes.Select(s=>new{s.Name,s.Material,s.ParentNode,skinned=s.Skinned?s.Bones:null,radius=s.Radius,
                    center=V(Vector3.Transform(s.Center,p.Transform))}),
                socketPositions=p.Nif?.AllSockets.Select(s=>new{s.Name,at=V(Vector3.Transform(s.ToRoot.Translation,p.Transform))}),
                materialSwaps=p.MaterialSwaps.Count==0?null:p.MaterialSwaps.Select(c=>new{c.Original,c.Replacement,c.ColorIndex,swap=c.SwapEditorId,c.Source}),materials=p.Materials.Count==0?null:p.Materials,materialColors=p.MaterialColors.Count==0?null:p.MaterialColors}),
            nodeRemaps=build.NodeRemaps.Count==0?null:build.NodeRemaps.Select(r=>new{r.Keyword,r.Node,r.Part,r.Socket,r.SocketPart,r.SocketParentNode,r.SocketParentNodePart,r.SocketParentIsSkeletonBone,socketAt=V(r.SocketTransform.Translation),nodeAt=V(r.NodeTransform.Translation),r.Distance,turnFromSocketDegrees=MathF.Round(r.TurnFromSocket,2),r.Note}),
            modsWithoutModel=build.ModsWithoutModel.Select(data.EditorId),modsNotAttached=build.ModsNotAttached.Select(data.EditorId),
            randomPicks=build.Selection.Picks.Count==0?null:build.Selection.Picks.Select(k=>new{collection=data.EditorId(k.Collection),shown=data.EditorId(k.Chosen),k.Optional,oneOf=k.Alternatives.Select(data.EditorId)}),objectMaterialSwaps=build.MaterialSwaps.Count,build.ColorIndex,zoom=data.EditorId(build.Zoom),
            keywords=build.Keywords.Select(k=>$"{data.EditorId(k)} (type {data.KeywordType(k)})"),
            issues=build.Issues};
    }

    internal static int Run(string[] args)
    {
        int at=Array.IndexOf(args,"--weapon-inspect");
        if(args.Length<at+4){Console.Error.WriteLine("--weapon-inspect <dataFolder> <plugins.txt or -> <EditorID | * | nif:<path> | stats> [modFolder...]");return 2;}
        string data=args[at+1],plugins=args[at+2],what=args[at+3];
        var folders=args.Skip(at+4).Where(a=>!a.StartsWith("--")).ToArray();
        string output=Path.Combine(AppContext.BaseDirectory,"weapon-inspection.json");
        var total=Stopwatch.StartNew();
        var mounted=Mount(data,plugins=="-"?null:plugins,folders);
        var process=Process.GetCurrentProcess();process.Refresh();
        long afterRecords=GC.GetTotalMemory(true);
        var assembler=new Fo4WeaponAssembler(mounted.Records,mounted.Assets);var db=assembler.Data;
        var load=new{mounted.MountSeconds,mounted.RecordSeconds,plugins=mounted.Plugins.Count,folders=mounted.Mods,archives=mounted.Archives,looseFiles=mounted.LooseFiles,archiveFiles=mounted.ArchiveFiles,
            records=mounted.Records.All.Count,managedMBAfterRecords=afterRecords/1048576.0,workingSetMB=process.WorkingSet64/1048576.0,peakWorkingSetMB=process.PeakWorkingSet64/1048576.0,
            kinds=mounted.Records.All.Values.GroupBy(r=>r.Kind).OrderByDescending(g=>g.Count()).ToDictionary(g=>g.Key,g=>g.Count())};
        var notes=mounted.Notes.Concat(mounted.Records.Diagnostics).ToList();

        if(what.StartsWith("nif:",StringComparison.OrdinalIgnoreCase)){
            var rows=what[4..].Split(';',StringSplitOptions.RemoveEmptyEntries).Select(path=>{
                var nif=assembler.Nif(Fo4Records.ModelPath(path)!);
                return new{nif.Path,nif.Exists,nif.Loaded,nif.Error,nif.RootName,nif.ChildrenSkinned,plugs=nif.Children,
                    sockets=nif.Parents.Select(s=>new{s.Name,s.ParentNode,s.ParentNodeFound,rotation=new[]{s.Rotation.X,s.Rotation.Y,s.Rotation.Z,s.Rotation.W},translation=new[]{s.Translation.X,s.Translation.Y,s.Translation.Z},s.Scale,toRoot=new[]{s.ToRoot.M41,s.ToRoot.M42,s.ToRoot.M43}}),
                    nodes=nif.Nodes.Select(n=>new{name=n.Key,parent=nif.NodeParents[n.Key],skeletonBone=assembler.SkeletonBones.Contains(n.Key),toRoot=Flat(n.Value)}),
                    shapes=nif.Shapes.Select(s=>new{s.Name,s.Material,s.ParentNode,s.Skinned,s.Bones})};
            });
            File.WriteAllText(output,JsonSerializer.Serialize(new{load,notes,nifs=rows},Json));return 0;
        }
        if(what.StartsWith("find:",StringComparison.OrdinalIgnoreCase)){
            File.WriteAllText(output,JsonSerializer.Serialize(new{paths=mounted.Assets.Paths.Where(p=>p.Contains(what[5..],StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p).Select(p=>p+"  <  "+mounted.Assets.Source(p))},Json));return 0;
        }
        if(what.StartsWith("strings:",StringComparison.OrdinalIgnoreCase)){
            // Printable runs of a binary file, for reading bone names out of a Havok skeleton.
            var bytes=mounted.Assets.Read(what[8..]);var found=new List<string>();var run=new System.Text.StringBuilder();
            foreach(byte b in bytes){if(b is >=32 and <127)run.Append((char)b);else{if(run.Length>=3)found.Add(run.ToString());run.Clear();}}
            File.WriteAllText(output,JsonSerializer.Serialize(new{file=what[8..],bytes=bytes.Length,strings=found},Json));return 0;
        }
        if(what.StartsWith("blocks:",StringComparison.OrdinalIgnoreCase)){
            var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(mounted.Assets.Read(Fo4Records.ModelPath(what[7..])!));
            File.WriteAllText(output,JsonSerializer.Serialize(new{blocks=nif.Blocks.Select((b,i)=>$"{i} {b.GetType().Name} {(b as NiflySharp.Blocks.NiObjectNET)?.Name?.String}{(b as NiflySharp.Blocks.NiExtraData)?.Name?.String}{(b is NiflySharp.Blocks.BSConnectPoint_Children c?" skinned="+c.Skinned+" "+string.Join(",",c.PointName.Select(n=>n.Content)):"")}{(b is NiflySharp.Blocks.NiStringExtraData se?" = "+se.StringData?.String:"")}")},Json));return 0;
        }
        if(what=="stats"){File.WriteAllText(output,JsonSerializer.Serialize(new{load,notes,stats=Fo4WeaponStats.Collect(mounted,assembler)},Json));return 0;}

        var weapons=what=="*"?mounted.Records.Of("WEAP").ToList():mounted.Records.Of("WEAP").Where(w=>what.Split(';').Contains(w.EditorId,StringComparer.OrdinalIgnoreCase)).ToList();
        if(weapons.Count==0){File.WriteAllText(output,JsonSerializer.Serialize(new{load,notes,error="No WEAP has EditorID "+what},Json));return 1;}
        var clock=Stopwatch.StartNew();
        var builds=new WeaponBuild[weapons.Count];
        Parallel.For(0,weapons.Count,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount/2)},i=>builds[i]=assembler.DefaultBuild(weapons[i]));
        double buildSeconds=clock.Elapsed.TotalSeconds;clock.Restart();
        // Every single change from the default: each option of each attach point, installed on its own. This is the
        // cascade the window offers, so every one of these has to assemble.
        var variantIssues=new System.Collections.Concurrent.ConcurrentDictionary<string,int>();int variants=0,variantClean=0,variantFailed=0,variantParts=0,variantSockets=0;float variantResidual=0;
        var variantExamples=new System.Collections.Concurrent.ConcurrentDictionary<string,string>();
        Parallel.For(0,weapons.Count,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount/2)},i=>{
            if(builds[i].Selection.Combination<0)return;
            var selection=builds[i].Selection;
            foreach(var point in assembler.AttachPoints(weapons[i],selection))foreach(var option in point.Options){
                if(option.Installed)continue;
                var build=assembler.Build(weapons[i],assembler.Choose(weapons[i],selection,point.Keyword,option.Key));
                Interlocked.Increment(ref variants);Interlocked.Add(ref variantParts,build.Parts.Count);Interlocked.Add(ref variantSockets,build.Parts.Count(p=>p.ParentConnectPoint!=null));
                if(build.Clean)Interlocked.Increment(ref variantClean);else if(build.Failed)Interlocked.Increment(ref variantFailed);
                float worst=build.Parts.Select(p=>p.Residual).DefaultIfEmpty().Max();
                lock(variantIssues)if(worst>variantResidual)variantResidual=worst;
                // Only what the change itself brought: an issue the default build already has is not counted again.
                foreach(var issue in build.Issues.Where(x=>x.Severity!="Info"&&!builds[i].Issues.Contains(x))){variantIssues.AddOrUpdate(issue.Class,1,(_,n)=>n+1);variantExamples.TryAdd(issue.Class,$"{weapons[i].EditorId} + {option.EditorId}: {issue.Detail}");}
            }
        });
        var variantSummary=new{builds=variants,clean=variantClean,failed=variantFailed,parts=variantParts,placedOnSocket=variantSockets,maxResidual=variantResidual,seconds=clock.Elapsed.TotalSeconds,
            newIssuesByClass=variantIssues.OrderByDescending(p=>p.Value).ToDictionary(p=>p.Key,p=>p.Value),examples=variantExamples.ToDictionary(p=>p.Key,p=>p.Value)};
        process.Refresh();
        // The first person build of everything that has parts: MOD4 for the base model, "_1" siblings for mod models.
        clock.Restart();int firstBuilds=0,firstClean=0,firstParts=0,firstVariantParts=0,firstSockets=0,firstWithMod4=0;float firstResidual=0;var firstIssues=new System.Collections.Concurrent.ConcurrentDictionary<string,int>();var firstExamples=new List<string>();
        Parallel.For(0,weapons.Count,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount/2)},i=>{
            if(!builds[i].Parts.Any(p=>p.Loaded))return;
            var build=assembler.DefaultBuild(weapons[i],true);
            Interlocked.Increment(ref firstBuilds);if(build.Clean)Interlocked.Increment(ref firstClean);
            if(db.Moddable(weapons[i])?.FirstPersonModel!=null)Interlocked.Increment(ref firstWithMod4);
            Interlocked.Add(ref firstParts,build.Parts.Count);Interlocked.Add(ref firstVariantParts,build.Parts.Count(p=>p.FirstPersonVariant));Interlocked.Add(ref firstSockets,build.Parts.Count(p=>p.ParentConnectPoint!=null));
            float worst=build.Parts.Select(p=>p.Residual).DefaultIfEmpty().Max();lock(firstIssues)if(worst>firstResidual)firstResidual=worst;
            foreach(var issue in build.Issues.Where(x=>x.Severity!="Info"&&!builds[i].Issues.Contains(x))){firstIssues.AddOrUpdate(issue.Class,1,(_,n)=>n+1);lock(firstExamples)if(firstExamples.Count<40)firstExamples.Add($"{weapons[i].EditorId}: {issue.Class}: {issue.Detail}");}
        });
        var firstPersonSummary=new{builds=firstBuilds,clean=firstClean,baseModelFromMOD4=firstWithMod4,parts=firstParts,partsUsingUnderscore1File=firstVariantParts,placedOnSocket=firstSockets,maxResidual=firstResidual,seconds=clock.Elapsed.TotalSeconds,
            issuesTheThirdPersonBuildDoesNotHave=firstIssues.OrderByDescending(p=>p.Value).ToDictionary(p=>p.Key,p=>p.Value),examples=firstExamples};
        // What the game's instance filter leaves out: build everything again with the unoffered mods kept, to count
        // the weapons that would show more or other parts if the game tried those mods too.
        static string Shown(WeaponBuild b)=>string.Join("|",b.Parts.Where(p=>p.Attached&&p.Loaded).Select(p=>p.Model+":"+string.Join(",",Rounded(p.Transform))).OrderBy(x=>x,StringComparer.Ordinal));
        var keeping=new Fo4WeaponAssembler(mounted.Records,mounted.Assets){KeepUnofferedMods=true};int moreParts=0,otherParts=0,droppedWithModel=0;var unofferedExamples=new List<string>();
        for(int i=0;i<weapons.Count;i++){
            if(builds[i].ModsNotAttached.Count==0)continue;
            if(builds[i].ModsNotAttached.Any(k=>db.Omod(k)?.Model!=null))droppedWithModel++;
            var kept=keeping.DefaultBuild(weapons[i]);int now=builds[i].Parts.Count(p=>p.Attached&&p.Loaded),then=kept.Parts.Count(p=>p.Attached&&p.Loaded);
            if(then>now)moreParts++;else if(Shown(kept)!=Shown(builds[i]))otherParts++;else continue;
            if(unofferedExamples.Count<25)unofferedExamples.Add($"{weapons[i].EditorId} ({weapons[i].Plugin}): {now} parts shown, {then} with {string.Join(", ",builds[i].ModsNotAttached.Select(db.EditorId))} kept");
        }
        var unoffered=new{weaponsWithAModTheInstanceLeavesOut=builds.Count(b=>b.ModsNotAttached.Count>0),ofThoseWithAModelAmongThem=droppedWithModel,weaponsThatWouldShowMoreParts=moreParts,weaponsThatWouldShowOtherParts=otherParts,examples=unofferedExamples};
        // One node per bone name follows a clip. Where two attached parts both have a node of a weapon bone's name,
        // the second one keeps its NIF transform: list those weapons, since they looked different when every node was driven.
        static IEnumerable<string> SharedBones(WeaponBuild b){var shown=b.Parts.Where(p=>p.Attached&&p.Loaded&&p.DuplicateOf<0).ToList();var driven=shown.SelectMany(p=>p.DrivenNodes).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return shown.SelectMany(p=>p.SkeletonNodes.Where(driven.Contains).Where(n=>!n.Equals(p.Nif!.RootName,StringComparison.OrdinalIgnoreCase)).Select(n=>(n,p))).GroupBy(x=>x.n,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>$"{g.Key} in {string.Join(" and ",g.Select(x=>Path.GetFileName(x.p.Model)))}, driven in {Path.GetFileName(shown.First(p=>p.DrivenNodes.Contains(g.Key,StringComparer.OrdinalIgnoreCase)).Model)}");}
        var sharedBones=builds.Select(b=>(b,shared:SharedBones(b).ToList())).Where(x=>x.shared.Count>0).ToList();
        var bones=new{weaponsWhereTwoPartsHaveANodeOfOneBoneName=sharedBones.Count,examples=sharedBones.Take(25).Select(x=>$"{x.b.EditorId}: {string.Join("; ",x.shared.Take(3))}").ToArray()};
        var summary=new{weapons=weapons.Count,variants=variantSummary,firstPerson=firstPersonSummary,buildSeconds,totalSeconds=total.Elapsed.TotalSeconds,peakWorkingSetMB=process.PeakWorkingSet64/1048576.0,
            clean=builds.Count(b=>b.Clean),withWarnings=builds.Count(b=>!b.Clean&&!b.Failed),failed=builds.Count(b=>b.Failed),
            cleanWithGeometry=builds.Count(b=>b.Clean&&b.Parts.Any(p=>p.Loaded)),cleanWithoutAnyModel=builds.Count(b=>b.Clean&&!b.Parts.Any(p=>p.Loaded)),
            withTemplate=builds.Count(b=>b.Selection.Combination>=0),
            parts=builds.Sum(b=>b.Parts.Count),partsAttached=builds.Sum(b=>b.Parts.Count(p=>p.Attached&&p.Loaded)),partsLoadedButNotAttached=builds.Sum(b=>b.Parts.Count(p=>!p.Attached&&p.Loaded)),weaponsWithAPartNotAttached=builds.Count(b=>b.Parts.Any(p=>!p.Attached&&p.Loaded)),
            placedOnSocket=builds.Sum(b=>b.Parts.Count(p=>p.Attached&&p.ParentConnectPoint!=null)),partsWithoutPlug=builds.Sum(b=>b.Parts.Count(p=>p.NoPlug)),skinnedPlugsMounted=builds.Sum(b=>b.Parts.Count(p=>p.DirectChildLocal!=null)),duplicatesOfBase=builds.Sum(b=>b.Parts.Count(p=>p.DuplicateOf>=0)),
            foundIn=builds.SelectMany(b=>b.Parts).Where(p=>p.FoundIn!=null).GroupBy(p=>p.FoundIn!).ToDictionary(g=>g.Key,g=>g.Count()),
            weaponsWithRandomPick=builds.Count(b=>b.Selection.Picks.Count>0),randomPicks=builds.Sum(b=>b.Selection.Picks.Count),unoffered,bones,
            remaps=builds.Sum(b=>b.NodeRemaps.Count),remapsHandedToTheScene=builds.SelectMany(b=>b.NodeRemaps).Count(r=>r.SocketParentNodePart>=0),remapsMovingTheNodeOver005=builds.SelectMany(b=>b.NodeRemaps).Count(r=>r.SocketParentNodePart>=0&&r.Distance>=0.05f),
            remapsWhereTheSocketIsTurnedAgainstTheNode=builds.SelectMany(b=>b.NodeRemaps).Count(r=>r.SocketParentNodePart>=0&&r.TurnFromSocket>0.1f),
            socketNamesMissingBone=builds.Sum(b=>b.Parts.Count(p=>p.SocketNamesMissingBone!=null)),
            remapsRestingOnSocket=builds.SelectMany(b=>b.NodeRemaps).Count(r=>r.Distance<0.05f),remapsRestingOnSocketMaxDistance=builds.SelectMany(b=>b.NodeRemaps).Where(r=>r.Distance<0.05f).Select(r=>r.Distance).DefaultIfEmpty().Max(),
            maxResidual=builds.SelectMany(b=>b.Parts).Select(p=>p.Residual).DefaultIfEmpty().Max(),
            rotatedSockets=builds.SelectMany(b=>b.Parts).Count(p=>p.Attached&&p.ParentConnectPoint!=null&&MathF.Abs(Quaternion.CreateFromRotationMatrix(p.LocalToParentNode).W)<0.9999f),
            socketsOnSkeletonBones=builds.SelectMany(b=>b.Parts).Count(p=>p.ParentNodeIsSkeletonBone),
            remapDistanceByKeyword=builds.SelectMany(b=>b.NodeRemaps).Where(r=>!float.IsNaN(r.Distance)).GroupBy(r=>r.Keyword).OrderByDescending(g=>g.Count()).ToDictionary(g=>g.Key,g=>$"{g.Count()} remaps, at rest under 0.05 from the socket: {g.Count(r=>r.Distance<0.05f)}, median distance {g.Select(r=>r.Distance).OrderBy(d=>d).ElementAt(g.Count()/2):F2}, parent is a weapon bone: {g.Count(r=>r.SocketParentIsSkeletonBone)}"),
            weaponsBySeverity=new{failed=builds.Count(b=>b.Failed),warningsOnly=builds.Count(b=>!b.Clean&&!b.Failed)},
            weaponsByIssueClass=builds.SelectMany(b=>b.Issues.Select(i=>i.Class).Distinct()).GroupBy(c=>c).OrderByDescending(g=>g.Count()).ToDictionary(g=>g.Key,g=>g.Count()),
            issuesByClass=builds.SelectMany(b=>b.Issues).GroupBy(i=>i.Class).OrderByDescending(g=>g.Count()).ToDictionary(g=>g.Key,g=>g.Count()),
            matching=assembler.Stats.OrderByDescending(p=>p.Value).ToDictionary(p=>p.Key,p=>p.Value)};
        if(what=="*"){
            // The full list would be tens of MB: write every weapon that has an issue, and one line per weapon.
            File.WriteAllText(output,JsonSerializer.Serialize(new{load,notes,summary,
                withIssues=builds.Where(b=>!b.Clean).Select(b=>new{b.EditorId,plugin=mounted.Records.All[b.Weapon].Plugin,parts=b.Parts.Count,issues=b.Issues.Where(i=>i.Severity!="Info")})},Json));
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"weapon-inspection-summary.txt"),builds.Select(b=>
                $"{(b.Failed?"FAIL":b.Clean?"OK  ":"WARN")}\t{b.EditorId}\t{mounted.Records.All[b.Weapon].Plugin}\tparts={b.Parts.Count}\tshown={b.Parts.Count(p=>p.Attached&&p.Loaded)}\tsockets={b.Parts.Count(p=>p.Attached&&p.ParentConnectPoint!=null)}\tresidual={b.Parts.Select(p=>p.Residual).DefaultIfEmpty().Max():G3}\t{string.Join(",",b.Issues.Select(i=>i.Class).Distinct())}"));
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"weapon-inspection-builds.jsonl"),builds.Select(b=>JsonSerializer.Serialize(Row(db,mounted.Records.All[b.Weapon].Plugin,b),Compact)));
        }
        else File.WriteAllText(output,JsonSerializer.Serialize(new{load,notes,summary,
            weapons=builds.Select((b,i)=>new{record=RecordSummary(db,weapons[i]),build=Describe(assembler,b),
                firstPerson=Describe(assembler,assembler.DefaultBuild(weapons[i],true)),
                attachPoints=assembler.AttachPoints(weapons[i]).Select(a=>new{a.EditorId,a.Name,provider=db.EditorId(a.Provider)is{Length:>0} p?p:"(weapon)",installed=db.EditorId(a.Installed),
                    options=a.Options.Select(o=>$"{o.EditorId}{(o.IsDefault?" [default]":"")}{(o.Craftable?"":" [no recipe]")} | {o.Name} | {o.Model}")})})},Json));
        return 0;
    }

    static object RecordSummary(Fo4Records db,GameRecord weapon)
    {
        var w=db.Moddable(weapon)!;
        return new{w.EditorId,weapon.Plugin,name=db.Name(weapon),w.Model,w.FirstPersonModel,materialSwap=db.EditorId(w.MaterialSwapKey),w.ColorIndex,
            animationType=Fo4Records.AnimationTypeName(w.AnimationType),ammo=db.EditorId(w.Ammo),zoom=db.EditorId(w.Zoom),flags="0x"+w.WeaponFlags.ToString("X8"),w.Capacity,
            instanceNaming=db.EditorId(w.InstanceNaming),embeddedMod=db.EditorId(w.EmbeddedMod),
            attachParentSlots=w.AttachParentSlots.Select(db.EditorId),keywords=w.Keywords.Select(k=>$"{db.EditorId(k)} (type {db.KeywordType(k)})"),
            combinations=w.Combinations.Select(c=>new{c.Index,c.Default,c.Parent,c.LevelMin,c.LevelMax,c.EditorOnlyName,keywords=c.Keywords.Select(db.EditorId),
                includes=c.Includes.Select(i=>$"{db.EditorId(i.ModKey)} index={i.IndexOrLevel} optional={i.Optional} dontUseAll={i.DontUseAll}"),properties=c.Properties.Length})};
    }
}
