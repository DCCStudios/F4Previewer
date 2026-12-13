using System.Globalization;
using System.Text;

namespace FO4Preview;

public enum OarPlayKind{Original,FullBody,TrackFilter}

/// <summary>One submod that registers a replacement for the clip (or for its file name), with how its conditions came out.</summary>
public sealed class OarCandidate
{
    public OarReplacement Replacement=null!;
    public OarSubMod SubMod=>Replacement.SubMod;
    public List<OarEval> Evals=[];
    /// <summary>The whole condition set: true, false or unknown. True for a submod with no conditions.</summary>
    public OarTri Result=OarTri.True;
    public bool Winner,Disabled,GateBlocked,Evaluated;
    /// <summary>One line: why this submod wins or does not.</summary>
    public string Status="";
    /// <summary>The replacement file sits under another skeleton folder than the clip (first against third person, or another actor).</summary>
    public bool OtherRoot;
}

/// <summary>What the game would do with one clip under one actor state: the submods in the order it tries them, the
/// winner, the variant file and how the replacement is played.</summary>
public sealed class OarResolution
{
    public string ClipPath="",Suffix="",Mode="",ResolvedSuffix="";
    public List<OarCandidate> Candidates=[];
    public OarCandidate? Winner;
    /// <summary>The result would change if a condition the previewer could not evaluate came out the other way.</summary>
    public bool RestsOnUnknown;
    public List<string> Notes=[];
    public OarVariant? Variant;public int VariantIndex;public string VariantWhy="";
    public OarPlayKind Kind=>Winner==null?OarPlayKind.Original:Winner.SubMod.TrackFilter.Enabled?OarPlayKind.TrackFilter:OarPlayKind.FullBody;
    /// <summary>The file that plays: the winning variant, or the clip itself.</summary>
    public string PlayFile=>Variant?.File??ClipPath;
    public string Headline=>Winner==null
        ?(Candidates.Count==0?"No submod replaces this clip.":"No submod wins: the original clip plays."+(RestsOnUnknown?" This rests on a condition the previewer cannot evaluate.":""))
        :$"{Winner.SubMod.Label} wins (priority {Winner.SubMod.Priority}, {(Kind==OarPlayKind.TrackFilter?"partial body":"full body")}){(RestsOnUnknown?"; this rests on a condition the previewer cannot evaluate":"")}.";
    public string Explain()
    {
        var text=new StringBuilder();
        text.AppendLine(Headline);
        text.AppendLine($"Clip: {ClipPath}").AppendLine($"Match key: {Suffix} ({Mode})");
        if(Winner!=null){
            text.AppendLine($"Plays: {PlayFile}");
            if(Winner.Replacement.HasVariants)text.AppendLine($"Variant: {VariantIndex+1} of {Winner.Replacement.Variants.Count}, {VariantWhy}");
        }
        foreach(string note in Notes)text.AppendLine("Note: "+note);
        text.AppendLine().AppendLine($"Submods in the order the game tries them ({Candidates.Count}):");
        foreach(var c in Candidates){
            text.AppendLine($"{(c.Winner?">>":"  ")} [{c.SubMod.Priority}] {c.SubMod.Label}: {c.Status}");
            foreach(var e in c.Evals)Write(text,e,2);
        }
        return text.ToString();
    }
    static void Write(StringBuilder text,OarEval e,int depth)
    {
        text.Append(' ',depth*2).Append($"[{e.Mark}] ").Append(e.Condition.ToString());if(e.Detail.Length>0)text.Append("  : ").Append(e.Detail);text.AppendLine();
        foreach(var child in e.Children)Write(text,child,depth+1);
    }
    public Dictionary<string,object?> ToJson()=>new(){
        ["clip"]=ClipPath,["matchKey"]=Suffix,["mode"]=Mode,["resolvedKey"]=ResolvedSuffix,["winner"]=Winner?.SubMod.Label,["winnerPriority"]=Winner?.SubMod.Priority,["kind"]=Kind.ToString(),["plays"]=PlayFile,
        ["variantIndex"]=Winner==null?null:VariantIndex,["variantCount"]=Winner?.Replacement.Variants.Count,["variantWhy"]=VariantWhy,["restsOnUnknown"]=RestsOnUnknown,["headline"]=Headline,["notes"]=Notes.ToArray(),
        ["candidates"]=Candidates.Select(c=>new Dictionary<string,object?>{["submod"]=c.SubMod.Label,["priority"]=c.SubMod.Priority,["key"]=c.Replacement.Suffix,["file"]=c.Replacement.File,["result"]=c.Result.ToString(),["winner"]=c.Winner,["status"]=c.Status,
            ["conditions"]=c.Evals.Select(Json).ToArray()}).ToArray()};
    static Dictionary<string,object?> Json(OarEval e)=>new(){["condition"]=e.Condition.ToString(),["result"]=e.Mark,["detail"]=e.Detail,["children"]=e.Children.Count==0?null:e.Children.Select(Json).ToArray()};
}

public static class OarResolver
{
    /// <summary>ClaimSkeletonAllowed (Hooks.cpp:6608-6652) with the gate switched on: the folders between "actors\" and
    /// "\animations\" must be equal when both paths have them; otherwise first person must meet first person.</summary>
    public static bool SkeletonAllowed(OarReplacement replacement,string clipPath)
    {
        string file=replacement.RootSignature,clip=OarPaths.RootSignature(clipPath);
        if(file.Length>0&&clip.Length>0)return file==clip;
        return replacement.FirstPerson==OarPaths.FirstPerson(clipPath);
    }
    // SelectRandomIndex (Variants.cpp:91-109) with the roll supplied: weights add up, the first entry whose running sum
    // passes the roll wins.
    public static int WeightedIndex(IReadOnlyList<OarVariant> variants,float roll)
    {
        if(variants.Count<=1)return 0;
        float total=variants.Sum(v=>v.Weight);if(total<=0)return 0;
        float at=roll*total,sum=0;
        for(int i=0;i<variants.Count;i++){sum+=variants[i].Weight;if(at<sum)return i;}
        return variants.Count-1;
    }
    /// <summary>Resolves a clip as the update hook does (Hooks.cpp:9156-9336 for file name matching, 9747-9759 for the
    /// winner). forcedVariant plays that entry whatever the selection rule says; loop is the number of times the clip has
    /// wrapped, which rolls a new variant unless keepRandomResultsOnLoop is set (Hooks.cpp:10658-10668).</summary>
    public static OarResolution Resolve(OarLibrary library,string clipPath,OarContext ctx,int? forcedVariant=null,int loop=0)
    {
        var state=ctx.State;
        var result=new OarResolution{ClipPath=clipPath,Suffix=OarPaths.Suffix(clipPath)};
        string suffix=result.Suffix,leaf=OarPaths.Leaf(suffix);
        bool resolved=!state.PathUnresolved,registered=library.BySuffix.ContainsKey(suffix),direct=library.Settings.DirectPathMatching;
        var cache=new Dictionary<OarReplacement,OarCandidate>(ReferenceEqualityComparer.Instance);
        OarCandidate Candidate(OarReplacement r)
        {
            if(cache.TryGetValue(r,out var known))return known;
            var c=new OarCandidate{Replacement=r,Disabled=r.SubMod.Disabled,OtherRoot=!SkeletonAllowed(r,clipPath)};
            c.GateBlocked=state.SkeletonGate&&c.OtherRoot;
            c.Evals=OarEvaluator.EvaluateSet(r.SubMod.Conditions,ctx,r.SubMod.Order.ToString(CultureInfo.InvariantCulture));
            c.Result=OarEvaluator.All(c.Evals);
            return cache[r]=c;
        }
        // One candidate's turn in a loop that takes the first submod whose conditions pass.
        bool Passes(OarCandidate c)
        {
            c.Evaluated=true;
            if(c.Result==OarTri.True)return true;
            if(c.Result==OarTri.Unknown){result.RestsOnUnknown=true;return state.UnknownPasses;}
            return false;
        }
        string ApplyLeafOverride(string s)=>library.LeafOverride.ContainsKey(OarPaths.Leaf(s))?"multi:"+OarPaths.Leaf(s):s;
        // ResolveOrLeafFallback (Hooks.cpp:4656-4690).
        string LeafFallback(string s)
        {
            string over=ApplyLeafOverride(s);if(over!=s)return over;
            if(library.BySuffix.ContainsKey(s))return s;
            string name=OarPaths.Leaf(s);if(name==s)return s;
            if(!library.LeafToSuffixes.TryGetValue(name,out var all)||all.Count==0)return s;
            return all.Count==1?all[0]:"multi:"+name;
        }
        // GetClipSuffixFromContext (Hooks.cpp:6686-6741): a resolved real path is matched exactly, unless a Leaf Matching
        // submod claims the file name or direct path matching is off.
        string key=resolved?(registered||direct?ApplyLeafOverride(suffix):LeafFallback(suffix)):LeafFallback(suffix);
        string exact=resolved?suffix:"";
        List<OarReplacement>? candidates=null;OarSubMod? forced=null;
        if(key.StartsWith("multi:",StringComparison.Ordinal)){
            result.Mode=library.LeafOverride.ContainsKey(leaf)?"file name matching: a Leaf Matching submod registers "+leaf:"file name fallback";
            // Leaf Matching pre-pass (Hooks.cpp:9205-9255): the clip's own path first when it is flagged, then the flagged
            // paths by priority.
            if(library.LeafOverride.TryGetValue(leaf,out var flagged)){
                bool TryClaim(string s)
                {
                    foreach(var r in library.BySuffix[s]){
                        if(!r.SubMod.LeafMatching)continue;
                        var c=Candidate(r);
                        if(c.Disabled||c.GateBlocked)continue;
                        if(Passes(c)){candidates=library.BySuffix[s];result.ResolvedSuffix=s;if(s!=exact)forced=r.SubMod;return true;}
                    }
                    return false;
                }
                bool claimed=exact.Length>0&&flagged.Contains(exact)&&TryClaim(exact);
                if(!claimed)foreach(string s in flagged){if(s==exact)continue;if(TryClaim(s))break;}
            }
            if(candidates==null&&exact.Length>0){
                // The real path is known, so nothing but its own registration applies (Hooks.cpp:9292-9309).
                result.ResolvedSuffix=exact;library.BySuffix.TryGetValue(exact,out candidates);
            }else if(candidates==null&&library.LeafToSuffixes.TryGetValue(leaf,out var all)){
                // Path unknown: the first path, most specific first, with an enabled submod that passes (Hooks.cpp:9311-9336).
                foreach(string s in all){
                    foreach(var r in library.BySuffix[s]){
                        var c=Candidate(r);if(c.Disabled)continue;
                        if(r.SubMod.Conditions==null||Passes(c)){candidates=library.BySuffix[s];result.ResolvedSuffix=s;break;}
                    }
                    if(candidates!=null)break;
                }
            }
            // Every submod that shares the file name is listed, the ones the game settled on first.
            if(library.LeafToSuffixes.TryGetValue(leaf,out var listed))foreach(string s in listed.OrderBy(s=>s==result.ResolvedSuffix?0:1))foreach(var r in library.BySuffix[s])result.Candidates.Add(Candidate(r));
        }else{
            result.Mode=key==suffix?(resolved?"exact path":"exact path (the name is registered as it stands)"):"file name fallback: one registered path ends in "+leaf;
            result.ResolvedSuffix=key;library.BySuffix.TryGetValue(key,out candidates);
            if(candidates!=null)foreach(var r in candidates)result.Candidates.Add(Candidate(r));
        }
        // The winner (Hooks.cpp:9709-9759): the claiming Leaf Matching submod when the claim is on another path, else
        // the first enabled submod, highest priority first, with no conditions or with conditions that pass.
        if(candidates!=null){
            if(forced!=null)result.Winner=candidates.Select(Candidate).FirstOrDefault(c=>c.SubMod==forced);
            else foreach(var r in candidates){
                var c=Candidate(r);
                if(c.Disabled||c.GateBlocked)continue;
                if(r.SubMod.Conditions is not {Count:>0}||c.Evals.All(e=>e.Skipped)){c.Evaluated=true;result.Winner=c;break;}
                if(Passes(c)){result.Winner=c;break;}
            }
        }
        if(result.Winner!=null)result.Winner.Winner=true;
        foreach(var c in result.Candidates){
            bool inPlay=candidates!=null&&candidates.Contains(c.Replacement);
            c.Status=c.Winner?(forced!=null?"wins: its Leaf Matching claim takes this clip by file name":c.Result==OarTri.Unknown?"wins, counting its unknown condition as passing":c.SubMod.Conditions is {Count:>0}?"wins: conditions pass":"wins: no conditions, it always matches")
                :c.Disabled?"disabled, skipped"
                :c.GateBlocked?$"blocked by the skeleton gate: its file is under '{c.Replacement.RootSignature}', the clip under '{OarPaths.RootSignature(clipPath)}'"
                :!inPlay?$"registered for {c.Replacement.Suffix}, another path with the same file name; not in play for this clip"+(c.Result==OarTri.False?" (and its conditions fail)":"")
                :c.Result==OarTri.False?"conditions fail"
                :c.Result==OarTri.Unknown?"unknown: a condition has no value in the previewer"+(c.Evaluated?"; counted as failing":"")
                :result.Winner!=null?"conditions pass, but a submod before it wins":"conditions pass";
        }
        // Notes on what decides the order and on what the default settings let through.
        var inOrder=candidates?.Select(Candidate).Where(c=>!c.Disabled).ToList()??[];
        foreach(var tie in inOrder.GroupBy(c=>c.SubMod.Priority).Where(g=>g.Count()>1&&(result.Winner==null||g.Key>=result.Winner.SubMod.Priority)))
            result.Notes.Add($"{tie.Count()} submods share priority {tie.Key} ({string.Join(", ",tie.Select(c=>c.SubMod.Name))}). The plugin's sort does not promise an order among equals; here they stand in the order the folders are read.");
        if(result.Winner is {OtherRoot:true} other)result.Notes.Add($"The winning file is authored under '{other.Replacement.RootSignature}' and the clip plays under '{OarPaths.RootSignature(clipPath)}'. The plugin matches by the path after Animations\\ alone unless bSkeletonCompatibilityGate is on, so in game this file is installed on the other skeleton's clip.");
        if(!library.Settings.Enabled)result.Notes.Add("bEnabled is 0 in OpenAnimationReplacer.ini: in game the plugin replaces nothing.");
        if(!resolved)result.Notes.Add("Resolved as if the game could not find the clip's real file: matching falls back to the file name.");
        // The variant (Hooks.cpp:9881-9921).
        if(result.Winner is {} winner){
            var r=winner.Replacement;var sub=r.SubMod;
            if(!r.HasVariants){result.VariantIndex=0;result.VariantWhy="";}
            else if(forcedVariant is {} step){result.VariantIndex=Math.Clamp(step,0,r.Variants.Count-1);result.VariantWhy="chosen by hand with the variant stepper";}
            else if(!sub.VariantsEnabled){result.VariantIndex=0;result.VariantWhy="variants.enabled is false, so the base file always plays";}
            else if(!sub.RerollWhileActive){
                float roll=ctx.Roll($"variant|{r.Suffix}|{sub.Order}|{(sub.KeepRandomResultsOnLoop?0:loop)}");
                result.VariantIndex=WeightedIndex(r.Variants,roll);
                result.VariantWhy=$"weighted random pick for this play (roll {roll:0.000}, seed {state.Seed}, play {state.Play}{(sub.KeepRandomResultsOnLoop?"; kept on loop":$"; loop {loop}, a new pick on every loop")})"+(sub.VariantSequential?"; the sequential mode is not consulted with rerollPolicy onEachPlay":"");
            }else if(sub.VariantSequential){result.VariantIndex=0;result.VariantWhy="sequential with rerollPolicy whileActive: this version of the plugin reads the position back without advancing it, so the base file plays";}
            else{
                float roll=ctx.Roll($"variant|{r.Suffix}|{sub.Order}|active");
                result.VariantIndex=WeightedIndex(r.Variants,roll);
                result.VariantWhy=$"one weighted random pick kept while the conditions hold (roll {roll:0.000}, seed {state.Seed}, play {state.Play})";
            }
            result.Variant=r.Variants[result.VariantIndex];
        }
        return result;
    }
    /// <summary>The submods that can replace a clip under some state: those registered for its path or claiming its file name.</summary>
    public static List<OarReplacement> For(OarLibrary library,string clipPath)
    {
        string suffix=OarPaths.Suffix(clipPath),leaf=OarPaths.Leaf(suffix);var list=new List<OarReplacement>();
        if(library.BySuffix.TryGetValue(suffix,out var exact))list.AddRange(exact);
        if(library.LeafOverride.TryGetValue(leaf,out var flagged))foreach(string s in flagged)if(s!=suffix)list.AddRange(library.BySuffix[s].Where(r=>r.SubMod.LeafMatching));
        return list;
    }
}

/// <summary>How a winning replacement changes what plays, in the terms the scene needs. Times are seconds.</summary>
public sealed class OarPlayback
{
    public OarPlayKind Kind;
    public OarSubMod? SubMod;
    public string File="";
    /// <summary>Full body: seconds over which the frozen original pose blends into the replacement (customBlendTimeOnInterrupt, Hooks.cpp:10327-10329).</summary>
    public double BlendIn;
    public OarBlendCurve Curve;
    public List<string> Notes=[];
    public static OarPlayback From(OarResolution resolution)
    {
        var play=new OarPlayback{Kind=resolution.Kind,SubMod=resolution.Winner?.SubMod,File=resolution.PlayFile};
        if(resolution.Winner is not {} winner)return play;
        var sub=winner.SubMod;var filter=sub.TrackFilter;play.Curve=sub.BlendCurve;
        if(play.Kind==OarPlayKind.FullBody){
            play.BlendIn=Math.Max(0,sub.CustomBlendTimeOnInterrupt);
            play.Notes.Add(play.BlendIn>0?$"Blends in from the original pose over {play.BlendIn:0.###} s ({sub.BlendCurve}).":"No blend time: the replacement is swapped in at once.");
            play.Notes.Add("The clip runs for the replacement's own length.");
            play.Notes.Add(sub.PreserveExtractedMotion?"preserveExtractedMotion: the replacement's root motion moves the actor.":"The replacement's root motion is dropped (preserveExtractedMotion is off), so the actor stays in place.");
        }else{
            play.Notes.Add($"Partial body, {filter.ModeName}, weight {filter.Weight:0.##}: the original clip keeps playing and the replacement is laid over the filtered bones."+(filter.BlendInTime>0||filter.BlendOutTime>0?$" Blend in {filter.BlendInTime:0.###} s, blend out {filter.BlendOutTime:0.###} s{(filter.BlendOutAtEnd?" after the end":" ending on the last frame")} ({sub.BlendCurve}).":""));
            if(filter.SampleFrame>=0)play.Notes.Add($"sampleFrame {filter.SampleFrame:0.##}: the filtered bones hold frame {filter.SampleFrame:0.##} of the replacement (at 30 frames per second).");
            if(filter.TriggerOnlySpecialIdle)play.Notes.Add(filter.NativeIdlePlayback
                ?"triggerOnlySpecialIdle with nativeIdlePlayback: when this file is played as an idle, the engine's full body idle plays as it is on the third person body, and the overlay goes onto the first person clips only. The previewer shows the overlay over the clip you selected."
                :"triggerOnlySpecialIdle: when this file is played as an idle, the engine's own idle is not started and the filtered bones are stamped over whatever else the graph plays. The previewer shows them over the clip you selected.");
            if(filter.Bones.Concat(filter.ExcludeBones).Any(b=>b.Equals("Camera",StringComparison.OrdinalIgnoreCase))||filter.Bones.Count==0)play.Notes.Add("The Camera bone is never written into the pose by the plugin; it moves the camera node afterwards. The previewer leaves the camera to the original clip.");
            if(sub.EndClipIfShorter)play.Notes.Add("endClipIfShorter: a replacement shorter than the original ends the clip at its own length.");
        }
        play.Notes.Add(sub.ReplaceAnnotations
            ?"Annotations: the replacement file's own fire"+(sub.SuppressAllAnnotations?", all of them muted by suppressAnnotations":sub.SuppressedAnnotations.Count>0?$", except {string.Join(", ",sub.SuppressedAnnotations)} (suppressAnnotations)":"")+"; the original's are filtered out."
            :"Annotations: replaceAnnotations is off, so the original clip's annotations fire and the replacement's do not.");
        play.Notes.Add(sub.PlayOnceFullBody?"playOnceFullBody: the decision made when the clip starts holds until it ends, whatever the conditions do."
            :sub.Interruptible?"Interruptible: the conditions are tested every frame, so a state change takes effect at once."
            :"Not interruptible: once it plays, the conditions are tested again only "+(sub.ReplaceOnLoop?"when the clip loops (replaceOnLoop)":"when the clip starts again (replaceOnLoop is off)")+".");
        return play;
    }
}
