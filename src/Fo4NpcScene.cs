using FO4_Base_Library;
using NiflySharp.Blocks;

namespace FO4Preview;

public enum Fo4FaceMode
{
    /// <summary>What the game does: the baked head when the actor is eligible for it, otherwise a head built from the
    /// record. An eligible actor whose baked file is missing has no head, as in game.</summary>
    Auto,
    /// <summary>The baked FaceGen files whenever they exist, whether or not the game would use them.</summary>
    Baked,
    /// <summary>Always built from the record: head parts, morphs, face regions and composited tints.</summary>
    RunTime
}
public sealed class Fo4NpcOptions
{
    public Fo4FaceMode Face=Fo4FaceMode.Auto;
    /// <summary>Wear the NPC's default outfit. Armor worn by hand (Scene.Fo4Worn) wins a shared slot.</summary>
    public bool Outfit;
    /// <summary>Apply the NPC's body weights. Off draws the body at its authored shape.</summary>
    public bool BodyWeights=true;
    /// <summary>For a head built from the record of an actor that also has baked files: measure the built geometry
    /// and face texture against them and put the numbers in the report. <see cref="CompareFolder"/> also gets the
    /// composited, baked and difference images.</summary>
    public bool Compare;
    public string? CompareFolder;
}
/// <summary>What <see cref="Scene.SetFo4Npc"/> applied and what it could not, for Diagnostics and the smoke JSON.</summary>
public sealed class Fo4NpcReport
{
    public string EditorId="",Name="",Race="",FaceRoute="",GameRoute="",BakedGeometry="";public bool Female,Applied;
    public List<string> Applied_=[],Missing=[],Notes=[];
    public List<string> HeadShapes=[],OutfitWorn=[];
    public float[] BodyTint=[0,0,0,0];public string BodyTintFrom="";public string? HairColor;
    public Fo4NpcLook? Look;
    /// <summary>Numbers from comparing a run-time head with the baked files, when both exist.</summary>
    public Dictionary<string,object?>? Comparison;
    /// <summary>The lines shown in Diagnostics.</summary>
    public IEnumerable<string> Lines()
    {
        yield return $"NPC {EditorId}{(Name.Length>0?" \""+Name+"\"":"")}: {Race}, {(Female?"female":"male")}; head {FaceRoute} (in game: {GameRoute})";
        foreach(string line in Applied_)yield return "  applied: "+line;
        foreach(string line in Missing)yield return "  MISSING: "+line;
        foreach(string line in Notes)yield return "  note: "+line;
    }
}

// An NPC's look on the Fallout 4 actor: SetFo4Npc resolves the record (Fo4NpcLooks) and BuildFo4Actor then draws
// that NPC in place of the generic race build: its skin, its head (baked FaceGen files or built from the record), its
// body tint and hair colour, its body weights and optionally its outfit.
public sealed partial class Scene
{
    Fo4NpcLooks? npcLooks;GameRecord? fo4Npc;Fo4NpcLook? fo4NpcLook;Fo4NpcOptions fo4NpcOptions=new();
    /// <summary>The NPC chosen by <see cref="SetFo4Npc"/>, or null for the generic actor.</summary>
    public GameRecord? Fo4Npc=>fo4Npc;
    public Fo4NpcOptions Fo4NpcOptions=>fo4NpcOptions;
    /// <summary>The look of the NPC set by <see cref="SetFo4Npc"/>, or null for the generic actor.</summary>
    public Fo4NpcLook? Fo4NpcLook=>fo4NpcLook;
    /// <summary>What the last build did with the NPC; null when none is set.</summary>
    public Fo4NpcReport? Fo4NpcReport{get;private set;}
    public Fo4NpcLooks? NpcLooks=>records==null?null:npcLooks??=new Fo4NpcLooks(records,assets);
    /// <summary>How a head built from the record is shaped. Changing it needs a rebuild.</summary>
    public Fo4FaceGeometryRule Fo4FaceGeometry{get;set;}=new();
    // Shapes of the current build whose hair palette row the head build decides.
    readonly Dictionary<IRenderableShape,float> hairRows=[];
    // Face shapes of the current build that take the composited face textures.
    readonly List<IRenderableShape> faceShapes=[];Fo4FaceComposite? faceComposite;
    readonly Dictionary<string,Fo4FaceComposite> faceComposites=new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string,GameRecord>? headPartsByName;long headPartsRevision=-1;

    /// <summary>Shows this NPC on the actor: race, sex, skin, head, tint, hair colour, body weights and (by option)
    /// outfit, and rebuilds. Null goes back to the generic build of the race and sex in use. Returns what was applied,
    /// or null for null. The NPC stays set across <see cref="RebuildFo4Actor"/>, view changes, armor and weapon calls.</summary>
    public Fo4NpcReport? SetFo4Npc(GameRecord? npc,Fo4NpcOptions? options=null,bool resetCamera=false)
    {
        if(records==null)throw new InvalidOperationException("The scene has no records.");
        if(options!=null)fo4NpcOptions=options;
        if(npc==null){
            bool had=fo4Npc!=null;fo4Npc=null;fo4NpcLook=null;Fo4NpcReport=null;
            if(had)RebuildFo4Actor(resetCamera);
            return null;
        }
        ChooseFo4Npc(npc);
        var race=fo4NpcLook!.RaceKey.Length>0?records.All.GetValueOrDefault(fo4NpcLook.RaceKey):null;
        if(race==null){
            var failed=new Fo4NpcReport{EditorId=npc.EditorId,Name=fo4NpcLook.Name,Look=fo4NpcLook};failed.Missing.AddRange(fo4NpcLook.Unresolved);failed.Missing.Add("The NPC's race did not resolve; the actor is unchanged.");
            Fo4NpcReport=failed;Diagnostics.AddRange(failed.Lines());return failed;
        }
        BuildFo4Actor(race,fo4NpcLook.Female,fo4Head,resetCamera);
        return Fo4NpcReport;
    }
    /// <summary>Chooses the NPC and resolves its look without building: the next <see cref="BuildFo4Actor"/> for the
    /// NPC's race, or <see cref="RebuildFo4Actor"/>, draws it. For callers that set several things and build once.
    /// Returns the look, or null for null.</summary>
    public Fo4NpcLook? ChooseFo4Npc(GameRecord? npc,Fo4NpcOptions? options=null)
    {
        if(records==null)throw new InvalidOperationException("The scene has no records.");
        if(options!=null)fo4NpcOptions=options;
        if(npc==null){fo4Npc=null;fo4NpcLook=null;Fo4NpcReport=null;return null;}
        if(npc.Kind!="NPC_")throw new ArgumentException($"{npc.EditorId} is a {npc.Kind}, not an NPC_.");
        fo4Npc=npc;return fo4NpcLook=NpcLooks!.Resolve(npc);
    }
    Dictionary<string,GameRecord> HeadPartsByName()
    {
        if(headPartsByName!=null&&headPartsRevision==records!.Revision)return headPartsByName;
        var map=new Dictionary<string,GameRecord>(StringComparer.OrdinalIgnoreCase);
        foreach(var part in records!.All.Values)if(part.Kind=="HDPT")map[part.EditorId]=part;
        headPartsRevision=records.Revision;return headPartsByName=map;
    }
    enum HeadRoute{Baked,RunTime,None}
    /// <summary>The head a build draws for the look and the options, and the words for it.</summary>
    static (HeadRoute Route,string Why) ChooseFace(Fo4NpcLook look,Fo4FaceMode mode)
    {
        var b=look.Baked;
        return mode switch{
            Fo4FaceMode.RunTime=>(HeadRoute.RunTime,b.Eligible?"built from the record (asked for; the game uses the baked files)":"built from the record"),
            Fo4FaceMode.Baked=>b.GeometryExists?(HeadRoute.Baked,b.Eligible?"baked files":"baked files (asked for; the game builds this head from the record)"):(HeadRoute.RunTime,"built from the record (there is no baked file to show)"),
            _=>!b.Eligible?(HeadRoute.RunTime,"built from the record"):b.GeometryExists?(HeadRoute.Baked,"baked files"):(HeadRoute.None,"none: the game wants the baked file, it is missing, and there is no fallback")};
    }
    // The NPC's part of BuildFo4Actor: called where the generic build adds the race's default head parts. Returns
    // true when the baked files were drawn.
    bool AddNpcHead(Fo4NpcLook look,Fo4NpcReport report,uint covered,bool female)
    {
        var (route,why)=ChooseFace(look,fo4NpcOptions.Face);report.FaceRoute=why;
        bool hairCovered=(covered&(Fo4Character.HairTop|Fo4Character.HairLong))!=0,beardCovered=(covered&Fo4Character.Beard)!=0;
        bool Draw(int type,string name){
            if(!Fo4NpcRules.DrawnOnIntactActor(type))return false;
            if(type==Fo4NpcRules.HeadPartHair&&hairCovered){report.Notes.Add($"{name} is not drawn: worn equipment covers a hair slot.");return false;}
            if(type==Fo4NpcRules.HeadPartFacialHair&&beardCovered)return false;
            return true;
        }
        if(route==HeadRoute.None){
            report.Missing.Add($"head: {look.TraitsFrom} is eligible for a baked head ({look.Baked.EligibleReason}) and {look.Baked.Geometry} is not in the mounted files. The game draws this actor without a head, and so does the preview. Choose the head built from the record to see a face.");
            return false;
        }
        if(route==HeadRoute.Baked){
            // The game clones every skinned shape under the last child of the baked NIF's root; the head part list does
            // not choose geometry, no tint is composited and the hair keeps the palette row the NIF holds (Fo4NpcRules).
            // The shapes are named after their HDPT, which says what each is.
            report.BakedGeometry=look.Baked.Geometry;
            AddModel(look.Baked.Geometry,bipedSlots:Fo4Character.Head);
            if(lastModelShapes.Count==0){report.Missing.Add($"The baked head {look.Baked.Geometry} did not load; the head is built from the record.");report.FaceRoute="built from the record (the baked file did not load)";}
            else{
                var parts=HeadPartsByName();
                // The type of the part that owns each extra part (HNAM), so a hairline is hidden with its hair.
                var owners=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
                foreach(var shape in lastModelShapes)if(parts.TryGetValue(shape.ShapeName,out var top))foreach(var child in records!.HeadPartRecords([top]).Skip(1))owners.TryAdd(child.EditorId,(int)Fo4Character.HeadPartType(top));
                foreach(var shape in lastModelShapes.ToArray()){
                    int type=parts.TryGetValue(shape.ShapeName,out var part)?(int)Fo4Character.HeadPartType(part):-1;
                    if(owners.TryGetValue(shape.ShapeName,out int ownerType)&&!Draw(ownerType,shape.ShapeName)){shapes.Remove(shape);modelOwners.Remove(shape);continue;}
                    if(type<0&&Fo4Scene.IsGoreCap(shape.ShapeName.Replace("Gore","Cap")))type=Fo4NpcRules.HeadPartMeatcap;
                    if(type<0&&shape.NifShader is BSLightingShaderProperty{IsTypeHairTint:true})type=Fo4NpcRules.HeadPartHair;
                    if(!Draw(type,shape.ShapeName)){shapes.Remove(shape);modelOwners.Remove(shape);continue;}
                    report.HeadShapes.Add($"{shape.ShapeName}{(type>=0?$" (type {type})":"")}");
                }
                report.Applied_.Add($"baked head {look.Baked.Geometry} from {look.Baked.GeometrySource}: {report.HeadShapes.Count} shapes with the textures and hair colour the file holds; no tint layers composited");
                return true;
            }
        }
        AddRunTimeHead(look,report,Draw);
        return false;
    }
    // The head built from the record, as the game builds it for an actor without a baked head: the composed head parts,
    // each moved by the chargen morphs and the face regions, the face textures composited from the face texture set
    // and the tint layers, and the hair colour on every part (Fo4NpcRules; Fo4NpcFace; Fo4NpcFaceTextures).
    void AddRunTimeHead(Fo4NpcLook look,Fo4NpcReport report,Func<int,string,bool> draw)
    {
        var looks=NpcLooks!;var table=looks.RegionsFor(look.Race,look.Female);var skeleton=looks.FaceSkeleton(look);var rule=Fo4FaceGeometry;
        var notes=new List<string>();int added=0,moved=0,textureSets=0;
        var built=new List<(Fo4NpcHeadPart Part,IRenderableShape Shape,List<System.Numerics.Vector3> Vertices)>();
        foreach(var part in look.HeadParts){
            // An extra part goes with the part that owns it: a hairline is hidden with its hair.
            if(part.Model==null||!draw(part.Type,part.EditorId)||(part.OwnerType!=part.Type&&!draw(part.OwnerType,part.EditorId)))continue;
            if(!part.ModelExists){report.Missing.Add($"head part model {part.Model} ({part.EditorId})");continue;}
            AddModel(part.Model,bipedSlots:part.Type==Fo4NpcRules.HeadPartHair||part.OwnerType==Fo4NpcRules.HeadPartHair?Fo4Character.HairTop:Fo4Character.Head);
            int index=0;
            foreach(var shape in lastModelShapes){
                // Binary: every head part takes its own colour form, else the NPC's hair colour, and a colour form with
                // the remapping flag sets the material's palette row. The facial hair colour is not used.
                if((part.Color??look.HairColor)?.RemapIndex is float row)hairRows[shape]=row;
                try{
                    var plain=shape.Geometry.GetVertexPositions();
                    var vertices=Fo4NpcFace.Bake(assets,look,part,table,skeleton,rule,notes,plain,index);
                    if(vertices!=null&&vertices.Count==plain.Count){shape.Geometry.SetVertexPositions(vertices);shape.Geometry.UpdateBounds();moved++;}
                    built.Add((part,shape,vertices??plain));
                }catch(Exception ex){report.Missing.Add($"face shape of {part.EditorId}: {ex.Message}");}
                MaterialResolver.EnsureShapeMaterialResolved(shape);
                // Binary: the composited textures go to every head shape whose material is of the face type.
                bool isFace=shape.ShapeMaterial?.material is {Facegen:true}||shape.NifShader is BSLightingShaderProperty{IsTypeFaceTint:true};
                if(isFace)faceShapes.Add(shape);
                // The head part's own texture set (HDPT TNAM) replaces the textures of its mesh: the eye colours are
                // one mesh with a texture set each. Verified on baked heads, whose eye shapes carry these textures.
                else if(part.TextureSet is {} set)textureSets+=ApplyTextureSet([shape],set,_=>true);
                index++;
            }
            report.HeadShapes.Add($"{part.EditorId} (type {part.Type})");added++;
        }
        report.Applied_.Add($"{added} head parts from the record ({look.HeadParts.Count(p=>p.Source=="npc"&&!p.Extra)} the NPC's own, the rest race defaults and extra parts)"+(textureSets>0?$"; {textureSets} with their own texture set":""));
        if(look.Morphs.Count>0||look.FaceRegions.Count>0){
            int outOfRange=look.Morphs.Count(m=>!(m.Value>=-1&&m.Value<=1));
            report.Applied_.Add(FormattableString.Invariant($"face shape: {look.Morphs.Count(m=>m.Kind!="unknown")-outOfRange} morphs and {look.FaceRegions.Count(r=>r.Known)} face regions at intensity {look.MorphIntensity:0.##} moved {moved} shapes")+(skeleton==null?"":$" through {Path.GetFileName(skeleton.Path)}"));
            if(outOfRange>0)report.Notes.Add($"{outOfRange} morph value(s) outside -1..1 are not applied, as in game.");
            if(look.FaceRegions.Count>0&&table==null)report.Missing.Add($"face regions: {look.Race} ships no facial bone region table; the {look.FaceRegions.Count} region values are not applied");
            if(look.FaceRegions.Count>0&&skeleton==null)report.Missing.Add("face regions: no face bones skeleton is mounted; master bones do not carry the bones under them");
            foreach(string note in notes.Where(n=>n.Contains("left out")||n.Contains("no face bones mesh")).Distinct().Take(12))report.Notes.Add(note);
        }
        // Face textures.
        if(faceShapes.Count==0)report.Notes.Add("No head part has a face material; no face texture is composited.");
        else{
            try{
                string key=look.Key+"|"+look.TraitsFrom+"|"+look.TintsUseQnam+"|"+records!.Revision;
                if(!faceComposites.TryGetValue(key,out var composite)||composite.DiffusePath==null||!assets.Exists(composite.DiffusePath)){
                    composite=Fo4NpcFaceTextures.Compose(looks,assets,look);
                    if(composite!=null){Fo4NpcFaceTextures.Register(assets,look,composite);if(faceComposites.Count>24)faceComposites.Clear();faceComposites[key]=composite;}
                }
                faceComposite=composite;
                if(composite==null||composite.DiffusePath==null)report.Missing.Add($"face textures: the face texture set {look.FaceTexture?.EditorId} names no mounted diffuse texture; the face is drawn as plain skin with the body tint");
                else{
                    // Before the commit, so the renderer loads the composited textures with the rest: texture set slots
                    // 0, 1 and 7 of the face material (Fo4NpcRules, run-time head).
                    foreach(var shape in faceShapes)if(shape.ShapeMaterial?.material is {} material){
                        material.Facegen=true;material.SkinTint=false;material.Diffuse_or_Base_Texture=composite.DiffusePath;
                        if(composite.NormalPath!=null)material.NormalTexture=composite.NormalPath;
                        if(composite.SpecularPath!=null)material.SmoothSpecTexture=composite.SpecularPath;
                    }
                }
                if(composite?.DiffusePath!=null)report.Applied_.Add(FormattableString.Invariant($"face textures composited from {look.FaceTexture?.EditorId} ({look.FaceTexture?.Source}): {composite.LayersWithOpacity} tint layers with effect of {composite.Layers}, {composite.RegionSwaps} region texture swaps, {composite.Width}x{composite.Height}, {composite.Seconds:0.0} s"));
            }catch(Exception ex){report.Missing.Add("face textures: the compositor failed: "+ex.Message);faceComposite=null;}
            // Without a composite the engine would draw the raw face texture much darker than the body; the face is
            // then drawn as plain tinted skin, as the generic actor's is.
            if(faceComposite?.DiffusePath==null){foreach(var shape in faceShapes)if(shape.ShapeMaterial?.material is {} material){material.Facegen=false;material.SkinTint=true;}faceShapes.Clear();}
        }
        if(fo4NpcOptions.Compare&&look.Baked.GeometryExists)CompareWithBaked(look,report,built);
    }
    // A head built from the record against the baked files of the same actor: per-vertex distance in game units for
    // every shape the two share, and the composited face diffuse against the baked one.
    void CompareWithBaked(Fo4NpcLook look,Fo4NpcReport report,List<(Fo4NpcHeadPart Part,IRenderableShape Shape,List<System.Numerics.Vector3> Vertices)> built)
    {
        var comparison=new Dictionary<string,object?>{["baked"]=look.Baked.Geometry};report.Comparison=comparison;
        try{
            var baked=Fo4NpcFace.Shapes(assets,look.Baked.Geometry);
            var rows=new List<Dictionary<string,object?>>();double sum=0,max=0;int count=0;var unmatched=new List<string>();
            foreach(var (part,_,vertices) in built){
                var match=baked.FirstOrDefault(b=>b.Name.Equals(part.EditorId,StringComparison.OrdinalIgnoreCase));
                if(match.Shape==null||match.Vertices.Count!=vertices.Count){unmatched.Add(part.EditorId);continue;}
                var d=Fo4NpcFace.Measure(vertices,match.Vertices);sum+=d.Mean*d.Count;count+=d.Count;max=Math.Max(max,d.Max);
                rows.Add(new(){["shape"]=part.EditorId,["type"]=part.Type,["vertices"]=d.Count,["mean"]=Math.Round(d.Mean,5),["max"]=Math.Round(d.Max,5),["worstVertex"]=d.WorstIndex});
            }
            comparison["shapes"]=rows;comparison["shapesNotInBakedFile"]=unmatched;
            comparison["vertexMean"]=count>0?Math.Round(sum/count,5):null;comparison["vertexMax"]=count>0?Math.Round(max,5):null;comparison["vertices"]=count;
            var face=rows.FirstOrDefault(r=>r["type"] is int type&&type==Fo4NpcRules.HeadPartFace);
            if(face!=null){comparison["faceVertexMean"]=face["mean"];comparison["faceVertexMax"]=face["max"];}
            comparison["bakedIsTheGamesOutputForThisRecord"]=look.Baked.Eligible;
            if(count>0)report.Notes.Add(FormattableString.Invariant($"against the baked head: {count} vertices of {rows.Count} shapes, mean distance {sum/count:0.0000} and largest {max:0.0000} game units")+(unmatched.Count>0?$"; not in the baked file: {string.Join(", ",unmatched)}":"")+(look.Baked.Eligible?"":$"; the winning record is {look.Baked.WinningFile}'s and the baked file may have been made from another version of it, so a difference here is not an error"));
        }catch(Exception ex){comparison["geometryError"]=ex.Message;}
        try{
            if(faceComposite!=null&&Fo4NpcFaceTextures.Compare(assets,look,faceComposite,fo4NpcOptions.CompareFolder,look.EditorId) is {} texture){
                comparison["texture"]=new Dictionary<string,object?>{["baked"]=texture.Baked,["width"]=texture.Width,["height"]=texture.Height,["bakedResampled"]=texture.Resampled,["meanAbsRed"]=Math.Round(texture.MeanRed,3),["meanAbsGreen"]=Math.Round(texture.MeanGreen,3),["meanAbsBlue"]=Math.Round(texture.MeanBlue,3),
                    ["max"]=texture.Max,["percentOver40"]=Math.Round(texture.PixelsOver16Percent,3),["differenceImage"]=texture.DifferenceImage,["compositedImage"]=texture.CompositeImage,["bakedImage"]=texture.BakedImage};
                report.Notes.Add(FormattableString.Invariant($"against the baked face diffuse: mean absolute difference red {texture.MeanRed:0.00}, green {texture.MeanGreen:0.00}, blue {texture.MeanBlue:0.00} of 255, largest {texture.Max:0}"));
            }
        }catch(Exception ex){comparison["textureError"]=ex.Message;}
    }
    // Body weights: the race's bone scales for the NPC's thin, muscular and fat weights, written into the skeleton's
    // appearance layer before any mesh is skinned (Fo4NpcBody). Worn armor is skinned to the same bones and follows.
    void ApplyNpcBody(Fo4NpcLook look,Fo4NpcReport report,GameRecord race,bool female,float height)
    {
        if(MathF.Abs(height-1)>1e-4f)report.Applied_.Add(FormattableString.Invariant($"race height {height:0.###}: the actor is scaled by it"));
        if(!fo4NpcOptions.BodyWeights){Fo4NpcBody.Apply(Skeleton,new Dictionary<string,System.Numerics.Vector3>(),height);report.Notes.Add("Body weights are turned off; the body has its authored shape.");return;}
        var scales=Fo4NpcBody.Pose(race,female,look.Weights);
        int applied=Fo4NpcBody.Apply(Skeleton,scales,height);
        var w=look.Weights;
        if(scales.Count==0)report.Notes.Add(FormattableString.Invariant($"body weights thin {w[0]:0.##}, muscular {w[1]:0.##}, fat {w[2]:0.##} ({look.WeightsFrom}) change no bone: ")+(Fo4NpcBody.BoneScales(race,female).Count==0?$"{race.EditorId} lists no bone scales":"they are the neutral build"));
        else report.Applied_.Add(FormattableString.Invariant($"body weights thin {w[0]:0.##}, muscular {w[1]:0.##}, fat {w[2]:0.##} ({look.WeightsFrom}): {applied} of {scales.Count} skin bones scaled")+(FirstPerson&&applied<scales.Count?" (the first person skeleton has fewer of them)":""));
        if(look.BodyRegions is {} regions&&regions.Any(v=>v!=0))report.Missing.Add(FormattableString.Invariant($"body region values (MRSV: head {regions[0]:0.##}, upper torso {regions[1]:0.##}, arms {regions[2]:0.##}, lower torso {regions[3]:0.##}, legs {regions[4]:0.##}) are not applied: which bones each value drives is not known"));
        foreach(string note in look.Notes.Where(n=>n.Contains("body weight",StringComparison.OrdinalIgnoreCase)))report.Notes.Add(note);
    }
    // The NPC's default outfit as resolved by the look (one roll of its leveled lists). A piece that shares a slot with
    // armor worn by hand is left out; among the outfit's own pieces a later one replaces an earlier one on a shared slot.
    void AddNpcOutfit(Fo4NpcLook look,Fo4NpcReport report,List<GameRecord> worn)
    {
        if(look.Outfit==null){report.Notes.Add("The NPC has no default outfit.");return;}
        uint byHand=Fo4Worn.Aggregate(0u,(mask,item)=>mask|item.Slots);var pieces=new List<GameRecord>();
        foreach(string key in look.Outfit.WornKeys){
            if(records!.All.GetValueOrDefault(key) is not {Kind:"ARMO"} armor){report.Missing.Add($"outfit piece {key} of {look.Outfit.EditorId} is not a loaded ARMO");continue;}
            if((armor.Slots&byHand)!=0){report.Notes.Add($"{armor.EditorId} of the outfit is left off: armor worn by hand uses its slot.");continue;}
            pieces.RemoveAll(p=>(p.Slots&armor.Slots)!=0);pieces.Add(armor);
        }
        worn.AddRange(pieces);report.OutfitWorn.AddRange(pieces.Select(p=>p.EditorId));
        report.Applied_.Add($"outfit {look.Outfit.EditorId} ({look.Outfit.Source}): {(pieces.Count==0?"nothing to wear":string.Join(", ",pieces.Select(p=>p.EditorId)))}"+(look.Outfit.Possible.Count>look.Outfit.Worn.Count?$"; one roll of {look.Outfit.Possible.Count} possible pieces":""));
    }
    // After the commit: the body tint into every skin-tint material (worn armor included), the composited face
    // textures into the face materials and the hair colour into the head part materials.
    void ApplyNpcMaterials(Fo4NpcLook look,Fo4NpcReport report,bool bakedHead)
    {
        // A baked face has QNAM composited in by the Creation Kit, so a baked head shown by request on an actor the
        // game would build at run time takes QNAM for the body too, or the neck would not match its own face.
        var tint=look.BodyTint;string from=look.BodyTintFrom;
        if(bakedHead&&!look.Baked.Eligible&&look.SkinTone!=null){tint=look.SkinTone;from=$"QNAM, to match the baked face shown by request (in game this actor's body takes {look.BodyTintFrom})";}
        var colour=Color.FromArgb(255,Math.Clamp((int)MathF.Round(tint[0]*255),0,255),Math.Clamp((int)MathF.Round(tint[1]*255),0,255),Math.Clamp((int)MathF.Round(tint[2]*255),0,255));
        int skin=0,hair=0,faces=0;
        foreach(var mesh in view.Model.meshes){
            var material=mesh.MeshData.Material.MaterialBase;if(material==null)continue;var shape=mesh.MeshData.Shape;
            // Binary: the tint goes to every shape whose shader has the skin tint flag, armor addons included; the
            // face material gets no tint and shows its textures as they are.
            if(material.SkinTint&&!material.Hair&&!faceShapes.Contains(shape)){material.SkinTintColor=colour;material.TintColorScale=1;material.SkinTintAlpha=Math.Clamp(tint[3],0,1);skin++;}
            if(hairRows.TryGetValue(shape,out float row)){material.GrayscaleToPaletteScale=row;if(material.Hair||material.GrayscaleToPaletteColor)hair++;}
            // The composited face has the skin tone in it: the renderer must not tone it again.
            if(faceComposite?.DiffusePath!=null&&faceShapes.Contains(shape)){mesh.MeshData.Material.SkinToneBaked=true;faces++;}
        }
        report.BodyTint=tint;report.BodyTintFrom=from;
        report.Applied_.Add(FormattableString.Invariant($"body tint ({tint[0]*255:0}, {tint[1]*255:0}, {tint[2]*255:0}) at strength {tint[3]:0.##} from {from}, on {skin} skin materials (soft light over the diffuse, the engine renderer's skin tint)"));
        if(look.HairColor!=null){
            report.HairColor=look.HairColor.EditorId;
            if(bakedHead)report.Notes.Add($"The baked head keeps the hair colour its file holds; the record's is {look.HairColor.EditorId}.");
            else report.Applied_.Add($"hair colour {look.HairColor.EditorId} ({(look.HairColor.RemapIndex is float r?FormattableString.Invariant($"palette row {r:0.###}"):"no palette row: left as the material has it")}, {look.HairColor.Source}) on {hair} hair materials");
        }
        if(faces>0)view.InvalidateRender();
    }
}
