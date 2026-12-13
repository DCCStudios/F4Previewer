using System.Numerics;
using FO4_Base_Library;
using NiflySharp.Blocks;

namespace FO4Preview;

// Measurements over a whole load order that the assembly rules in Fo4Weapon.cs rest on. Run with
// --weapon-inspect <data> <plugins.txt> stats. Each block answers one question with counts, so a rule that stops
// holding on some mod shows up as a number instead of as a wrong picture.
internal static class Fo4WeaponStats
{
    static Dictionary<string,int> Tally(IEnumerable<string> values,int take=40)=>values.GroupBy(v=>v).OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key,StringComparer.Ordinal).Take(take).ToDictionary(g=>g.Key,g=>g.Count());

    internal static object Collect(Fo4Mount.Mounted mounted,Fo4WeaponAssembler assembler)
    {
        var db=assembler.Data;var records=mounted.Records;
        var omods=db.AllOmods;var weaponMods=omods.Where(o=>o.FormType=="WEAP").ToList();
        var weapons=records.Of("WEAP").Select(w=>db.Moddable(w)!).ToList();

        // 1. Which record kind does each weapon property target point at? Confirms the target numbers.
        var formTargets=weaponMods.SelectMany(o=>o.Properties).Where(p=>p.IsForm&&p.FormKey!=null)
            .GroupBy(p=>p.Target).OrderBy(g=>g.Key).ToDictionary(g=>g.Key.ToString(),g=>Tally(g.Select(p=>$"{p.ValueType} -> {db.Get(p.FormKey)?.Kind??"unresolved"}")));
        var floatTargets=Tally(weaponMods.SelectMany(o=>o.Properties).Where(p=>p.Target is 89 or 68 or 71 or 72 or 73).Select(p=>$"target {p.Target} {p.ValueType} {p.FunctionName}"));

        // 2. Keyword types (KYWD TNAM) in each role.
        var attachPointTypes=Tally(omods.Where(o=>o.AttachPoint!=null).Select(o=>"type "+db.KeywordType(o.AttachPoint)));
        var slotTypes=Tally(weapons.SelectMany(w=>w.AttachParentSlots).Select(k=>"type "+db.KeywordType(k)));
        var targetKeywordTypes=Tally(omods.SelectMany(o=>o.TargetKeywords).Select(k=>"type "+db.KeywordType(k)));
        var animKeywordTypes=Tally(weapons.SelectMany(w=>w.Keywords).Where(k=>db.EditorId(k).StartsWith("Anims",StringComparison.OrdinalIgnoreCase)).Select(k=>"type "+db.KeywordType(k)));
        var keywordAddTypes=Tally(weaponMods.SelectMany(o=>o.Properties).Where(p=>p.Target==31&&p.FormKey!=null).Select(p=>$"{p.FunctionName} type {db.KeywordType(p.FormKey)}"));
        var animKeywordsAddedByMods=Tally(weaponMods.SelectMany(o=>o.Properties).Where(p=>p.Target==31&&p.FormKey!=null&&db.KeywordType(p.FormKey) is 7 or 13).Select(p=>db.EditorId(p.FormKey)),60);

        // 3. Does the mod association rule (OMOD MNAM against the object's keywords) hold for what templates install?
        int defaultMods=0,defaultFits=0,defaultNoTarget=0,templates=0,noDefaultFlag=0,withParent=0,indexNonZero=0,optional=0,dontUseAll=0,dontUseAllOnCollection=0,includes=0,modIncludes=0;
        foreach(var w in weapons){
            if(w.Combinations.Length>0){templates++;if(!w.Combinations.Any(c=>c.Default))noDefaultFlag++;}
            foreach(var c in w.Combinations){
                if(c.Parent>=0)withParent++;
                foreach(var i in c.Includes){includes++;if(i.IndexOrLevel!=0)indexNonZero++;if(i.Optional)optional++;if(i.DontUseAll){dontUseAll++;if(db.Omod(i.ModKey) is {Includes.Length:>0})dontUseAllOnCollection++;}}
            }
            var selection=assembler.DefaultSelection(w.Record);
            foreach(var m in selection.Mods){
                var mod=db.Omod(m.OmodKey);if(mod?.AttachPoint==null)continue;
                defaultMods++;
                if(mod.TargetKeywords.Length==0)defaultNoTarget++;
                else if(mod.TargetKeywords.Any(k=>w.Keywords.Contains(k,StringComparer.OrdinalIgnoreCase)))defaultFits++;
            }
        }
        modIncludes=omods.Sum(o=>o.Includes.Length);

        // 4. Model flags and first person models.
        var modelFlags=new{
            weaponsWithMOD4=weapons.Count(w=>w.FirstPersonModel!=null),weaponsWithMOD4Existing=weapons.Count(w=>w.FirstPersonModel!=null&&assembler.Nif(w.FirstPersonModel).Exists),
            weaponMODF=Tally(weapons.Select(w=>"MODF "+(w.Record.First("MODF")?.Bytes.FirstOrDefault().ToString()??"absent"))),
            omodMODF=Tally(weaponMods.Select(o=>"MODF "+(o.Record.First("MODF")?.Bytes.FirstOrDefault().ToString()??"absent"))),
            weaponsWithoutModel=weapons.Count(w=>w.Model==null),weaponsWithEmbeddedMod=weapons.Count(w=>w.EmbeddedMod!=null),
            weaponsWithOwnSwap=weapons.Count(w=>w.MaterialSwapKey!=null),omodsWithOwnSwap=weaponMods.Count(o=>o.MaterialSwapKey!=null),omodsWithColorIndex=weaponMods.Count(o=>o.ColorIndex!=null),
            omodErrors=Tally(omods.Where(o=>o.Error!=null).Select(o=>o.Error!)),weaponErrors=Tally(weapons.Where(w=>w.Error!=null).Select(w=>w.Error!)),
            omodFormTypes=Tally(omods.Select(o=>o.FormType)),animationTypes=Tally(weapons.Select(w=>Fo4Records.AnimationTypeName(w.AnimationType)))};

        // 5. Connect points of every weapon mod model and weapon base model.
        var models=weaponMods.Select(o=>o.Model).Concat(weapons.Select(w=>w.Model)).Where(m=>m!=null).Select(m=>m!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var infos=new Fo4NifInfo[models.Count];
        Parallel.For(0,models.Count,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount/2)},i=>infos[i]=assembler.Nif(models[i]));
        var loaded=infos.Where(n=>n.Loaded).ToList();var bones=assembler.SkeletonBones;
        var sockets=loaded.SelectMany(n=>n.Parents.Select(s=>(Nif:n,Socket:s))).ToList();
        var connect=new{
            models=models.Count,missing=infos.Count(n=>!n.Exists),failed=infos.Count(n=>n.Exists&&!n.Loaded),errors=Tally(infos.Where(n=>n.Exists&&!n.Loaded).Select(n=>n.Error??""),10),
            rootNames=Tally(loaded.Select(n=>n.RootName),15),
            modelsWithPlugs=loaded.Count(n=>n.Children.Count>0),plugCounts=Tally(loaded.Select(n=>n.Children.Count+" plug names")),
            skinnedFlag=Tally(loaded.Where(n=>n.Children.Count>0).Select(n=>"skinned "+n.ChildrenSkinned)),
            modelsWithSkinnedShapes=loaded.Count(n=>n.Shapes.Any(s=>s.Skinned)),
            plugPrefix=Tally(loaded.SelectMany(n=>n.Children).Select(c=>c.Length>=2?c[..2]:c),12),socketPrefix=Tally(sockets.Select(s=>s.Socket.Name.Length>=2?s.Socket.Name[..2]:s.Socket.Name),12),
            sockets=sockets.Count,socketParentFound=sockets.Count(s=>s.Socket.ParentNodeFound),socketParentEmpty=sockets.Count(s=>s.Socket.ParentNode.Length==0),
            socketParentIsRoot=sockets.Count(s=>s.Socket.ParentNode.Equals(s.Nif.RootName,StringComparison.OrdinalIgnoreCase)),
            socketParentIsSkeletonBone=sockets.Count(s=>bones.Contains(s.Socket.ParentNode)),
            socketParentMissingButSkeletonBone=sockets.Count(s=>!s.Socket.ParentNodeFound&&bones.Contains(s.Socket.ParentNode)),
            socketParentNames=Tally(sockets.Select(s=>s.Socket.ParentNode+(s.Socket.ParentNodeFound?"":" (not in NIF)")+(bones.Contains(s.Socket.ParentNode)?" [bone]":"")),40),
            socketsRotated=sockets.Count(s=>MathF.Abs(s.Socket.Rotation.W)<0.9999f),socketsScaled=sockets.Count(s=>MathF.Abs(s.Socket.Scale-1)>1e-4f),
            duplicateSocketNamesInOneNif=loaded.Count(n=>n.Parents.GroupBy(s=>s.Name,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1)),
            skeletonNodeNamesInParts=Tally(loaded.SelectMany(n=>n.Nodes.Keys.Where(bones.Contains)),40),
            skinnedPlugModels=loaded.Where(n=>n.ChildrenSkinned).Select(n=>$"{n.Path} plugs={string.Join(",",n.Children)} skinnedShapes={n.Shapes.Count(s=>s.Skinned)}/{n.Shapes.Count}").Take(20).ToArray(),
            skinnedShapeModelsWithoutFlag=loaded.Where(n=>!n.ChildrenSkinned&&n.Shapes.Any(s=>s.Skinned)).Select(n=>$"{n.Path} plugs={string.Join(",",n.Children)} bones={string.Join(",",n.Shapes.SelectMany(s=>s.Bones).Distinct().Take(6))}").Take(20).ToArray(),
            rootLocal=Tally(loaded.Select(n=>RootKind(n.RootLocal))),
            rootLocalExamples=loaded.Where(n=>RootKind(n.RootLocal) is not ("identity" or "noise")).Take(25).Select(n=>$"{n.Path} root={n.RootName} t=({n.RootLocal.M41:F2},{n.RootLocal.M42:F2},{n.RootLocal.M43:F2}) angle={Angle(n.RootLocal):F1} plugs={string.Join(",",n.Children)}").ToArray()};
        // 5b. What the name and search rules read from the executable meet in the files.
        var plugNames=loaded.SelectMany(n=>n.Children).ToList();var socketNames=loaded.SelectMany(n=>n.AllSockets).Select(s=>s.Name).ToList();
        var tails=plugNames.Concat(socketNames).Select(Fo4NifInfo.Tail).Distinct(StringComparer.Ordinal).ToList();
        var skinnedPlugs=loaded.Where(n=>n.HasPlugData&&n.ChildrenSkinned).ToList();
        static bool Plain(Matrix4x4 m)=>(m-Matrix4x4.Identity) is var d&&MathF.Abs(d.M11)+MathF.Abs(d.M12)+MathF.Abs(d.M13)+MathF.Abs(d.M21)+MathF.Abs(d.M22)+MathF.Abs(d.M23)+MathF.Abs(d.M31)+MathF.Abs(d.M32)+MathF.Abs(d.M33)+MathF.Abs(d.M41)+MathF.Abs(d.M42)+MathF.Abs(d.M43)<1e-4f;
        var connectRules=new{
            namesShorterThanTwoCharacters=plugNames.Concat(socketNames).Count(n=>n.Length<2),namesWithCommaOrBar=plugNames.Concat(socketNames).Where(n=>n.IndexOfAny([',','|'])>=0).Distinct().Take(20).ToArray(),
            namesWhereTheTwoDroppedCharactersAreNotPDashOrCDash=Tally(plugNames.Concat(socketNames).Where(n=>Fo4NifInfo.TailByPrefix(n)==n).Select(n=>n.Length>=2?n[..2]:n),20),
            tailsThatDifferOnlyByCase=tails.GroupBy(t=>t,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>string.Join(" / ",g)).Take(40).ToArray(),
            modelsWithPlugData=loaded.Count(n=>n.HasPlugData),modelsWithPlugDataButNoName=loaded.Where(n=>n.HasPlugData&&n.Children.Count==0).Select(n=>n.Path).Take(20).ToArray(),
            modelsWithoutPlugData=loaded.Count(n=>!n.HasPlugData),connectDataNotNamedCPAorCPT=loaded.Sum(n=>n.ConnectDataMisnamed),
            socketsCarriedByANodeThatIsNotTheRoot=loaded.SelectMany(n=>n.AllSockets).Count(s=>s.Carrier>0),modelsWithSuchSockets=loaded.Where(n=>n.AllSockets.Any(s=>s.Carrier>0)).Select(n=>n.Path).Take(20).ToArray(),
            fadeNodesBelowTheRoot=loaded.Sum(n=>n.Tree.Count(t=>t.Fade&&t.Index>0)),emptyChildSlots=loaded.Sum(n=>n.Tree.Sum(t=>t.Slots.Count(x=>x<0))),
            nodeNamesWithBar=loaded.SelectMany(n=>n.Tree).Where(t=>t.Name.Contains('|')).Select(t=>t.Name).Distinct().Take(20).ToArray(),
            nodesNamedLikeTheirRoot=loaded.Count(n=>n.RootName.Length>0&&n.Tree.Any(t=>t.Index>0&&t.Name.Equals(n.RootName,StringComparison.OrdinalIgnoreCase))),
            socketParentNameLandsOnAShapeFirst=loaded.SelectMany(n=>n.AllSockets.Where(s=>s.ParentNode.Length>0&&n.Tree.FirstOrDefault(t=>t.Name.Equals(s.ParentNode,StringComparison.OrdinalIgnoreCase)) is {IsNode:false}).Select(s=>$"{n.Path}: {s.Name} names {s.ParentNode}")).Take(20).ToArray(),
            skinnedPlugModels=skinnedPlugs.Count,skinnedPlugModelsWhoseDirectChildrenAllHaveNoTransform=skinnedPlugs.Count(n=>n.Tree.Where(t=>t.Parent==0).All(t=>Plain(t.Local))),
            skinnedPlugDetail=skinnedPlugs.Take(40).Select(n=>$"{n.Path}: plugs {string.Join(",",n.Children)}; direct children {n.Tree.Count(t=>t.Parent==0)} ({n.Tree.Count(t=>t.Parent==0&&!t.IsNode)} shapes, {n.Tree.Count(t=>t.Parent==0&&!Plain(t.Local))} with a transform); shapes {n.Shapes.Count} ({n.Shapes.Count(x=>x.Skinned)} skinned); root transform {RootKind(n.RootLocal)}").ToArray(),
            omodOwnFlags=Tally(omods.Select(o=>$"optional={o.Optional} childrenExclusive={o.ChildrenExclusive} collectionFlag={o.Collection} includes={(o.Includes.Length>0?"yes":"no")} attachPoint={(o.AttachPoint!=null?"yes":"no")}")),
            remapKeywordsWhoseOldSplitDiffers=records.Of("KYWD").Where(k=>db.KeywordType(k.Key)==8&&Fo4WeaponAssembler.ParseRemap(k.EditorId) is {} now&&k.EditorId.Length>10&&k.EditorId[10..] is var rest&&rest.LastIndexOf("_P-",StringComparison.OrdinalIgnoreCase) is var cut and >0&&(rest[..cut]!=now.Node||rest[(cut+1)..]!=now.Socket)).Select(k=>$"{k.EditorId}: node {Fo4WeaponAssembler.ParseRemap(k.EditorId)!.Value.Node}, socket {Fo4WeaponAssembler.ParseRemap(k.EditorId)!.Value.Socket}").ToArray()};
        var omodIncludeStats=new{
            omodsWithIncludes=omods.Count(o=>o.Includes.Length>0),ofThoseWithAttachPoint=omods.Count(o=>o.Includes.Length>0&&o.AttachPoint!=null),ofThoseWithModel=omods.Count(o=>o.Includes.Length>0&&o.Model!=null),ofThoseWithProperties=omods.Count(o=>o.Includes.Length>0&&o.Properties.Length>0),
            weaponOmodsWithIncludes=weaponMods.Count(o=>o.Includes.Length>0),
            flags=Tally(omods.SelectMany(o=>o.Includes).Select(i=>$"optional={i.Optional} dontUseAll={i.DontUseAll}")),minimumLevels=Tally(omods.SelectMany(o=>o.Includes).Select(i=>"level "+i.IndexOrLevel),12),
            weaponExamples=weaponMods.Where(o=>o.Includes.Length>0).Take(6).Select(o=>$"{o.EditorId} ap={db.EditorId(o.AttachPoint)} -> {string.Join(", ",o.Includes.Take(5).Select(i=>$"{db.EditorId(i.ModKey)}@{i.IndexOrLevel}{(i.DontUseAll?"!":"")}"))}").ToArray(),
            modsWithModelButNoAttachPoint=weaponMods.Count(o=>o.Model!=null&&o.AttachPoint==null),modsWithAttachPointNoModel=weaponMods.Count(o=>o.Model==null&&o.AttachPoint!=null),
            omodModelsWithUnderscore1Sibling=weaponMods.Where(o=>o.Model!=null).Select(o=>o.Model!).Distinct().Count(m=>assembler.Nif(m[..^4]+"_1.nif").Exists),omodModelsDistinct=weaponMods.Where(o=>o.Model!=null).Select(o=>o.Model!).Distinct().Count(),
            underscore1SiblingsNoRecordNames=Unnamed(weaponMods,weapons,assembler),
            omodModelsNamedUnderscore1=weaponMods.Where(o=>o.Model!=null).Select(o=>o.Model!).Distinct().Count(m=>m.EndsWith("_1.nif")),
            firstPersonModels=weapons.Where(w=>w.FirstPersonModel!=null).Take(70).Select(w=>$"{w.EditorId}: {w.Model} | {w.FirstPersonModel}").ToArray(),
            embeddedMods=weapons.Where(w=>w.EmbeddedMod!=null).Take(8).Select(w=>$"{w.EditorId}: {db.EditorId(w.EmbeddedMod)} model={db.Omod(w.EmbeddedMod)?.Model}").ToArray()};

        // 7. Paint and other object-wide swaps: install every swap-carrying mod on each weapon it fits and count what matches.
        int paints=0,paintSubs=0,paintSubsHit=0,paintBuildsWithHit=0,paintsCapped=0;var paintMisses=new List<string>();
        var swapMods=weaponMods.Where(o=>o.AttachPoint!=null&&o.Properties.Any(p=>p.Target==Fo4PropertyTarget.WeaponMaterialSwaps&&p.FormKey!=null)).ToList();
        foreach(var w in weapons){
            if(w.Combinations.Length==0)continue;
            var selection=assembler.DefaultSelection(w.Record);var offered=assembler.AttachPoints(w.Record,selection);
            foreach(var mod in swapMods){
                if(!assembler.Fits(mod,"WEAP",w.Keywords)||!offered.Any(a=>a.Keyword.Equals(mod.AttachPoint,StringComparison.OrdinalIgnoreCase)))continue;
                if(paints>=4000){paintsCapped++;continue;}
                paints++;
                var build=assembler.Build(w.Record,assembler.Choose(w.Record,selection,mod.AttachPoint!,mod.Key));
                var keys=build.Parts.Where(p=>p.Nif!=null).SelectMany(p=>p.Nif!.Shapes).Select(sh=>Fo4Records.MaterialKey(sh.Material)).ToHashSet();
                int hit=build.MaterialSwaps.Count(c=>keys.Contains(c.OriginalKey));
                paintSubs+=build.MaterialSwaps.Count;paintSubsHit+=hit;if(hit>0)paintBuildsWithHit++;else if(paintMisses.Count<12)paintMisses.Add($"{w.EditorId} + {mod.EditorId}: {string.Join(", ",build.MaterialSwaps.Take(3).Select(c=>c.Original))} vs {string.Join(", ",keys.Take(4))}");
            }
        }
        // 8. Which way does the muzzle point? Under the rule used (a part's root transform is replaced by its
        // placement, the base model's too) against keeping the base model's own root transform.
        int forward=0,backward=0,forwardKeeping=0,backwardKeeping=0,rotatedBases=0;var muzzleExamples=new List<string>();
        foreach(var w in weapons){
            if(w.AnimationType!=9)continue;
            var build=assembler.DefaultBuild(w.Record);
            if(build.Parts.Count==0||build.Parts[0].Nif is not {Loaded:true} baseNif)continue;
            Vector3? muzzle=null;
            foreach(var part in build.Parts){
                if(part.Nif is not {Loaded:true} nif||!part.Attached)continue;
                if(nif.Parents.FirstOrDefault(s=>Fo4NifInfo.Tail(s.Name).Equals("ProjectileNode",StringComparison.OrdinalIgnoreCase)) is {} socket)muzzle=Vector3.Transform(socket.ToRoot.Translation,part.Transform);
                else if(nif.Nodes.TryGetValue("ProjectileNode",out var node))muzzle??=Vector3.Transform(node.Translation,part.Transform);
            }
            if(muzzle is not {} at||MathF.Abs(at.Y)<2)continue;
            var kept=Vector3.Transform(at,baseNif.RootLocal);bool rotated=RootKind(baseNif.RootLocal) is not ("identity" or "noise");
            if(at.Y>0)forward++;else backward++;
            if(kept.Y>0)forwardKeeping++;else backwardKeeping++;
            if(rotated){rotatedBases++;if(muzzleExamples.Count<10)muzzleExamples.Add($"{w.EditorId}: muzzle y={at.Y:F1} replaced, y={kept.Y:F1} kept");}
            else if(at.Y<0&&muzzleExamples.Count<10)muzzleExamples.Add($"{w.EditorId}: muzzle y={at.Y:F1} (base root not rotated)");
        }
        var muzzles=new{gunsMeasured=forward+backward,muzzleAtPlusY_rootReplaced=forward,muzzleAtMinusY_rootReplaced=backward,muzzleAtPlusY_baseRootKept=forwardKeeping,muzzleAtMinusY_baseRootKept=backwardKeeping,gunsWithRotatedBaseRoot=rotatedBases,examples=muzzleExamples};
        var paint=new{modsCarryingSwapProperty=swapMods.Count,weaponPlusModBuilds=paints,buildsWhereASubstitutionMatched=paintBuildsWithHit,substitutions=paintSubs,substitutionsMatchingAShape=paintSubsHit,notBuiltOverCap=paintsCapped,missExamples=paintMisses};

        // 6. Material swaps against the shapes they are applied to, in every default build.
        int own=0,ownHit=0,ownExact=0,wide=0,wideHit=0,substitutions=0,withColor=0,emptyReplacement=0,withPrefix=0;
        foreach(var swapRecord in records.Of("MSWP")){var swap=db.MaterialSwap(swapRecord.Key)!;foreach(var s in swap.Substitutions){substitutions++;if(s.ColorIndex!=null)withColor++;if(s.Replacement.Length==0)emptyReplacement++;if(s.Original.StartsWith("materials",StringComparison.OrdinalIgnoreCase))withPrefix++;}}
        var shaderPrefix=Tally(loaded.SelectMany(n=>n.Shapes).Where(s=>s.Material.Length>0).Select(s=>s.Material.StartsWith(@"materials\",StringComparison.OrdinalIgnoreCase)?@"starts with materials\":s.Material.StartsWith("materials/",StringComparison.OrdinalIgnoreCase)?"starts with materials/":s.Material.Contains(@"materials\",StringComparison.OrdinalIgnoreCase)||s.Material.Contains("materials/",StringComparison.OrdinalIgnoreCase)?"materials inside the path":Path.GetExtension(s.Material).Length>0?"no materials prefix":"not a path"));
        foreach(var w in weapons){
            var build=assembler.DefaultBuild(w.Record);
            foreach(var part in build.Parts){
                if(part.Nif is not {Loaded:true} nif)continue;
                var keys=nif.Shapes.Select(s=>Fo4Records.MaterialKey(s.Material)).ToHashSet();
                var raw=nif.Shapes.Select(s=>s.Material).ToHashSet(StringComparer.Ordinal);
                foreach(var change in part.MaterialSwaps){
                    bool isOwn=change.Source==(part.OmodEditorId??w.EditorId)&&!build.MaterialSwaps.Contains(change);
                    if(isOwn){own++;if(keys.Contains(change.OriginalKey))ownHit++;if(raw.Contains(change.Original)||raw.Contains(@"Materials\"+change.Original))ownExact++;}
                    else{wide++;if(keys.Contains(change.OriginalKey))wideHit++;}
                }
            }
        }
        var materials=new{mswpRecords=records.Of("MSWP").Count(),substitutions,withColorIndex=withColor,emptyReplacement,originalWrittenWithMaterialsPrefix=withPrefix,shaderNameForms=shaderPrefix,
            ownModelSubstitutions=own,ownMatchingAShape=ownHit,ownMatchingByteForByte=ownExact,objectWideSubstitutionsTimesParts=wide,objectWideMatchingAShape=wideHit};

        return new{weapons=weapons.Count,omods=omods.Count,weaponOmods=weaponMods.Count,
            propertyFormTargets=formTargets,propertyFloatTargets=floatTargets,
            keywordTypes=new{omodAttachPoint=attachPointTypes,weaponAttachParentSlots=slotTypes,omodTargetKeywords=targetKeywordTypes,weaponAnimsKeywords=animKeywordTypes,keywordProperties=keywordAddTypes,animKeywordsAddedByMods},
            templates=new{weaponsWithTemplate=templates,withoutDefaultFlag=noDefaultFlag,combinationsWithParent=withParent,includes,includesWithIndex=indexNonZero,includesOptional=optional,includesDontUseAll=dontUseAll,dontUseAllOnCollection,omodIncludes=modIncludes,
                defaultModsWithAttachPoint=defaultMods,defaultModsMatchingWeaponKeyword=defaultFits,defaultModsWithoutTargetKeywords=defaultNoTarget},
            modelFlags,omodIncludes=omodIncludeStats,connect,connectRules,materials,paint,muzzles,remapKeywords=records.Of("KYWD").Where(k=>db.KeywordType(k.Key)==8).Select(k=>k.EditorId+(k.First("DNAM")?.Text is {Length:>0} note?" // "+note:"")).ToArray(),conventions=Conventions(assembler,mounted)};
    }
    // Of the "_1" files that sit beside a weapon mod's model, how many does no WEAP or OMOD record name?
    static int Unnamed(List<Fo4Omod> mods,List<Fo4Moddable> weapons,Fo4WeaponAssembler assembler)
    {
        var named=mods.Select(o=>o.Model).Concat(weapons.Select(w=>w.Model)).Concat(weapons.Select(w=>w.FirstPersonModel)).Where(m=>m!=null).Select(m=>m!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return mods.Where(o=>o.Model!=null).Select(o=>o.Model!).Distinct().Select(m=>assembler.FirstPersonSibling(m)).Count(sibling=>sibling!=null&&!named.Contains(sibling));
    }
    static float Angle(Matrix4x4 m)
    {
        float s=new Vector3(m.M11,m.M12,m.M13).Length();if(s<1e-6f)return 0;
        return MathF.Acos(Math.Clamp(((m.M11+m.M22+m.M33)/s-1)/2,-1,1))*180/MathF.PI;
    }
    static string RootKind(Matrix4x4 m)
    {
        float t=m.Translation.Length(),angle=Angle(m),scale=new Vector3(m.M11,m.M12,m.M13).Length();
        if(m.Equals(Matrix4x4.Identity))return "identity";
        if(MathF.Abs(scale-1)>1e-3f)return "scaled";
        if(t<0.02f&&angle<1)return "noise";
        return angle>=1?(t>=0.02f?"rotation and translation":"rotation"):"translation";
    }

    /// <summary>Two checks of the matrix conventions that do not depend on this project's own code agreeing with itself.
    /// (a) The human skeleton is mirror symmetric: composing node transforms the right way puts LArm_Hand and
    /// RArm_Hand at mirrored X; the transposed convention does not. (b) A node animated by a NiTransformInterpolator
    /// carries the same rest rotation twice, as its matrix and as the interpolator's quaternion; the quaternion
    /// component order and handedness that reproduce the matrix are the ones a connect point quaternion uses.</summary>
    static object Conventions(Fo4WeaponAssembler assembler,Fo4Mount.Mounted mounted)
    {
        var skeleton=assembler.Nif(Fo4WeaponAssembler.SkeletonPath);
        object? hands=null;
        if(skeleton.Loaded&&skeleton.Nodes.TryGetValue("LArm_Hand",out var l)&&skeleton.Nodes.TryGetValue("RArm_Hand",out var r)){
            // The same chain composed the other way round (parent * local) for contrast.
            hands=new{left=new[]{l.M41,l.M42,l.M43},right=new[]{r.M41,r.M42,r.M43},mirrorError=new Vector3(l.M41+r.M41,l.M42-r.M42,l.M43-r.M43).Length(),
                weapon=skeleton.Nodes.TryGetValue("Weapon",out var w)?new[]{w.M41,w.M42,w.M43}:null,weaponParent=skeleton.NodeParents.GetValueOrDefault("Weapon"),
                weaponBones=skeleton.Nodes.Keys.Where(k=>k.StartsWith("Weapon",StringComparison.OrdinalIgnoreCase)).Select(k=>$"{k} < {skeleton.NodeParents[k]}").OrderBy(k=>k).ToArray()};
        }
        double[] error=new double[4];int samples=0,opened=0;var examples=new List<string>();
        foreach(string path in FilesDictionary_class.Dictionary.Keys.Where(k=>k.StartsWith(@"meshes\",StringComparison.OrdinalIgnoreCase)&&k.EndsWith(".nif",StringComparison.OrdinalIgnoreCase)&&!k.Contains(@"\actors\",StringComparison.OrdinalIgnoreCase)).OrderBy(k=>k,StringComparer.OrdinalIgnoreCase)){
            if(samples>=400)break;
            if(samples>=60&&!path.Contains(@"\weapons\",StringComparison.OrdinalIgnoreCase)||++opened>6000)continue;
            try{
                var nif=new Nifcontent_Class_Manolo();nif.Load_Manolo(mounted.Assets.Read(path));
                foreach(var node in nif.Blocks.OfType<NiNode>()){
                    if(nif.GetBlock(node.Controller) is not NiTransformController controller||nif.GetBlock(controller.Interpolator) is not NiTransformInterpolator interpolator)continue;
                    var q=interpolator.Transform.Rotation;
                    if(!(q.LengthSquared() is >0.98f and <1.02f))continue;
                    var m=node.Rotation;var actual=new Matrix4x4(m.M11,m.M12,m.M13,0,m.M21,m.M22,m.M23,0,m.M31,m.M32,m.M33,0,0,0,0,1);
                    // Skip rest poses too close to identity or to a half turn: they do not tell the candidates apart.
                    float trace=m.M11+m.M22+m.M33;if(trace>2.9f||trace<-0.9f)continue;
                    var disk=Matrix4x4.CreateFromQuaternion(new Quaternion(q.Y,q.Z,q.W,q.X));var raw=Matrix4x4.CreateFromQuaternion(q);
                    Matrix4x4[] candidates=[disk,Matrix4x4.Transpose(disk),raw,Matrix4x4.Transpose(raw)];
                    double[] e=candidates.Select(c=>{var d=c-actual;return Math.Sqrt(d.M11*d.M11+d.M12*d.M12+d.M13*d.M13+d.M21*d.M21+d.M22*d.M22+d.M23*d.M23+d.M31*d.M31+d.M32*d.M32+d.M33*d.M33);}).ToArray();
                    // Only nodes whose rest pose one candidate reproduces count: a first key can differ from the rest pose.
                    if(e.Min()>0.01)continue;
                    for(int i=0;i<4;i++)error[i]+=e[i];
                    samples++;if(examples.Count<4)examples.Add($"{path} node {node.Name?.String}: errors {string.Join(" ",e.Select(v=>v.ToString("F4")))}");
                }
            }catch(Exception){ }
        }
        return new{skeleton=hands,quaternion=new{samples,meanError=new{wxyzOnDisk_rowVector=samples>0?error[0]/samples:0,wxyzOnDisk_transposed=samples>0?error[1]/samples:0,xyzwOnDisk_rowVector=samples>0?error[2]/samples:0,xyzwOnDisk_transposed=samples>0?error[3]/samples:0},examples}};
    }
}
