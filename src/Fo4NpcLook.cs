using System.Text.Json.Serialization;
using FO4_Base_Library;
using FO4_Base_Library.Canon;
using Canon=FO4_Base_Library.Canon;

namespace FO4Preview;

// What an NPC_ record says the actor looks like, resolved to plain data: no rendering, no texture decoding. The scene
// builds the actor from this (Fo4SceneNpc), --npc-inspect writes it as JSON. Records are read through the engine's
// model (Fo4NpcEngine); rules the engine does not implement are in Fo4NpcRules.

public sealed class Fo4NpcTemplateStep{public string From="",To="",Kind="",Via="";public string? Note;}
public sealed class Fo4NpcColor{public string EditorId="",Key="",Source="";public int[]? Rgb;public float? RemapIndex;public uint Flags;[JsonIgnore]public uint FormId;}
public sealed class Fo4NpcTextureSet{public string EditorId="",Key="",Source="";public string Diffuse="",Normal="",Specular="";public string? Material;public List<string> Missing=[];[JsonIgnore]public uint FormId;}
public sealed class Fo4NpcHeadPart
{
    public string EditorId="",Key="",Source="";public int Type;public string TypeName="";public string? Model;public bool ModelExists;
    /// <summary>For an extra part (HNAM), the type of the part that brought it in; else its own type.</summary>
    public int OwnerType;
    public string? RaceMorph,Tri,ChargenMorph;public Fo4NpcTextureSet? TextureSet;public bool Extra;public byte Flags;
    /// <summary>The part's own colour form (HDPT CNAM), which the head build prefers over the NPC's hair colour.</summary>
    public Fo4NpcColor? Color;
    [JsonIgnore]public uint FormId;
}
public sealed class Fo4NpcMorph{public uint Key;public float Value;public string Kind="";public string? Group,Name,Morph,MorphMin,MorphMax,Texture;}
public sealed class Fo4NpcFaceRegion{public uint Id;public string? Name;public float[] Position=[0,0,0],Rotation=[0,0,0];public float Scale;public bool Known;}
public sealed class Fo4NpcTintLayer
{
    public int Order;public string Name="",Slot="",Kind="",Blend="";public int SlotIndex,BlendOp;public float Opacity;public int[] Rgb=[0,0,0];
    public string Texture="";public string? Normal,Specular,HairPalette;public float? HairPaletteRow;public bool TakesSkinTone,IsSkinTone,UniformColor;
}
public sealed class Fo4NpcRegionSwap{public string Name="",Mask="";public string? Diffuse,Normal,Specular;public float Intensity;}
public sealed class Fo4NpcOutfit
{
    public string EditorId="",Key="",Source="";public List<string> Worn=[],WornKeys=[],Possible=[];public List<string> Notes=[];
}
public sealed class Fo4NpcBaked
{
    public string Plugin="";public uint LocalId;public string Geometry="";public bool GeometryExists;public string? GeometrySource;
    /// <summary>Where the Creation Kit writes the face textures of this actor. The baked NIF names its own textures;
    /// these paths are for counting what exists and for comparing a run-time composite with the baked one.</summary>
    public string Diffuse="",Normal="",Specular="";public bool DiffuseExists,NormalExists,SpecularExists;public string? TextureSource;
    /// <summary>Whether the game uses the baked head for this actor (Fo4NpcRules.BakedEligible), and why.</summary>
    public bool Eligible;public string EligibleReason="";public string WinningFile="";
    /// <summary>"baked", "run time", or "no head" when the game wants the baked file and it is missing.</summary>
    public string GameRoute=>!Eligible?"run time":GeometryExists?"baked":"no head";
}

public sealed class Fo4NpcLook
{
    public string EditorId="",Name="",Plugin="",Key="",DefinedIn="";public uint FormId;public bool Unique,CharGenPreset;
    public string Race="",RaceKey="";public bool Female,HumanLike;
    /// <summary>The NPC the traits were read from: this one, or the end of its template chain.</summary>
    public string TraitsFrom="";
    public List<Fo4NpcTemplateStep> TemplateChain=[];public List<string> FromTemplate=[];
    public List<Fo4NpcHeadPart> HeadParts=[];
    public Fo4NpcColor? HairColor,FacialHairColor;public Fo4NpcTextureSet? FaceTexture;
    /// <summary>QNAM: red, green, blue and the strength of the tone on the body, 0..1.</summary>
    public float[]? SkinTone;
    /// <summary>The tint the game writes into the actor's skin-tint materials (body, hands, head rear): QNAM for an
    /// actor on the baked route, otherwise the skin tone tint layer, otherwise neutral grey. Red, green, blue, strength.</summary>
    public float[] BodyTint=[128/255f,128/255f,128/255f,1f];public string BodyTintFrom="";
    public List<Fo4NpcMorph> Morphs=[];public List<Fo4NpcFaceRegion> FaceRegions=[];public float MorphIntensity=1;public bool HasMorphIntensity;
    /// <summary>MRSV: head, upper torso, arms, lower torso, legs.</summary>
    public float[]? BodyRegions;
    public List<Fo4NpcTintLayer> TintLayers=[];public List<Fo4NpcRegionSwap> RegionSwaps=[];public int TintLayersAuthored;
    /// <summary>Thin, muscular, fat.</summary>
    public float[] Weights=[0,0,0];public string WeightsFrom="";public float Height=1;
    public string Skin="",SkinKey="",SkinFrom="";
    public Fo4NpcOutfit? Outfit;public Fo4NpcBaked Baked=new();
    /// <summary>"class: detail" lines for every reference that did not resolve to a record or a mounted file.</summary>
    public List<string> Unresolved=[];public List<string> Notes=[];
    [JsonIgnore]public uint TraitsFormId,RaceFormId,InventoryFormId;
    /// <summary>Whether QNAM stands in as the skin tone tint layer when the record has none (baked-route actors).</summary>
    public bool TintsUseQnam;
    public override string ToString()=>$"{EditorId} ({Race}, {(Female?"female":"male")})";
}

/// <summary>One row of the NPC picker, read from the app's Records without touching the engine model.</summary>
public sealed record Fo4NpcEntry(GameRecord Record,string EditorId,string Name,string Plugin,string Race,bool Female,bool Unique,bool UsesTemplate)
{
    public override string ToString()=>Name.Length>0?$"{Name}  ({EditorId})  [{Plugin}]":$"{EditorId}  [{Plugin}]";
}

public sealed class Fo4NpcLooks
{
    readonly Records records;readonly Assets assets;Fo4NpcEngine? engine;
    public Fo4NpcLooks(Records records,Assets assets){this.records=records;this.assets=assets;}
    /// <summary>The engine record model, loaded on first use and again after the app's Records reloads.</summary>
    public Fo4NpcEngine Engine{get{if(engine==null||engine.RecordsRevision!=records.Revision){engine=Fo4NpcEngine.Load(records.LoadedPlugins,records.Revision);raceCache.Clear();headPartCache.Clear();boneRegionCache.Clear();materialCache.Clear();faceSkeletons.Clear();lock(traitsCache)traitsCache.Clear();}return engine;}}
    public bool EngineLoaded=>engine!=null&&engine.RecordsRevision==records.Revision;

    /// <summary>Every NPC_ of the load order for a picker: name, EditorID, the plugin whose version won, race, sex and
    /// the unique flag. Sex and race are the record's own; a templated NPC takes them from its template when resolved.</summary>
    public List<Fo4NpcEntry> Entries()
    {
        var list=new List<Fo4NpcEntry>();
        foreach(var npc in records.All.Values){
            if(npc.Kind!="NPC_")continue;
            var acbs=npc.First("ACBS");uint flags=acbs?.UInt()??0;ushort template=acbs is {Bytes.Length:>=16}?BitConverter.ToUInt16(acbs.Bytes,14):(ushort)0;
            var race=records.Resolve(npc,npc.First("RNAM")?.UInt()??0);
            list.Add(new Fo4NpcEntry(npc,npc.EditorId,records.FullName(npc)??"",npc.Plugin,race?.EditorId??"",(flags&1)!=0,(flags&0x20)!=0,(template&(1<<Fo4NpcRules.TemplateTraits))!=0));
        }
        list.Sort((a,b)=>{int c=string.Compare(a.Name.Length>0?a.Name:a.EditorId,b.Name.Length>0?b.Name:b.EditorId,StringComparison.OrdinalIgnoreCase);return c!=0?c:string.Compare(a.EditorId,b.EditorId,StringComparison.OrdinalIgnoreCase);});
        return list;
    }
    public GameRecord? Find(string editorId)=>records.All.Values.FirstOrDefault(r=>r.Kind=="NPC_"&&r.EditorId.Equals(editorId,StringComparison.OrdinalIgnoreCase));

    sealed class RaceInfo
    {
        public RaceFO4 Race=null!;public uint FormId;public string EditorId="";public bool FaceGen;
        public List<GrupoDeTinteEfectivo> Tints=[];public List<RACE_MorphGroup> MorphGroups=[];
        public Dictionary<uint,(RACE_MorphGroup Group,RACE_MorphPresetDef Preset)> Presets=[];
        public Dictionary<uint,(string Min,string Max)> Sliders=[];public Dictionary<uint,string> SliderGroups=[];
        public Dictionary<uint,string> FaceMorphNames=[];
        public List<uint> HeadParts=[];public uint DefaultHair,DefaultFaceTexture,Skin;public float[] Weights=[0,0,0];public float Height=1;
        public Dictionary<string,byte[]> TintSeed=new(StringComparer.OrdinalIgnoreCase);public List<string> TintTexturesMissing=[];
    }
    readonly Dictionary<(uint,bool),RaceInfo?> raceCache=[];
    readonly Dictionary<uint,IHdpt?> headPartCache=[];
    readonly Dictionary<string,FacialBoneRegionsFile?> boneRegionCache=new(StringComparer.OrdinalIgnoreCase);
    static readonly byte[] Marker=[0];
    // The master flag as the game sees it: bit 0 of the file's header flags, forced on by the .esm and .esl extensions.
    bool MasterFlag(string file)=>Path.GetExtension(file).ToLowerInvariant() is ".esm" or ".esl"||(Engine.Plugins.GetPluginByName(file)?.IsESM??false);
    HashSet<string>? ccc;
    /// <summary>The plugins Fallout4.ccc lists (the file beside the game's Data folder), which the game treats as its own.</summary>
    HashSet<string> CreationClub()
    {
        if(ccc!=null)return ccc;
        var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try{
            string? data=assets.Roots.FirstOrDefault();string? file=data==null?null:Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(data))??data,"Fallout4.ccc");
            if(file!=null&&File.Exists(file))foreach(string line in File.ReadLines(file)){string name=line.Trim();if(name.Length>0&&name[0]!='#'&&name[0]!=';')set.Add(name);}
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return ccc=set;
    }

    bool Mounted(string? path)=>!string.IsNullOrWhiteSpace(path)&&assets.Exists(path);
    static string Texture(string? path){if(string.IsNullOrWhiteSpace(path))return "";string p=Assets.Normalize(path);return p.StartsWith(@"textures\",StringComparison.OrdinalIgnoreCase)?p:@"textures\"+p;}

    RaceInfo? RaceFor(uint formId,bool female)
    {
        if(raceCache.TryGetValue((formId,female),out var known))return known;
        var e=Engine;RaceInfo? info=null;
        if(e.Race(formId) is {} race){
            info=new RaceInfo{Race=race,FormId=formId,EditorId=race.EditorID??"",FaceGen=race.DataFlagsFaceGenHead};
            info.Tints=race.TintesDelRecord(female);info.MorphGroups=race.ReadMorphGroups(female);
            foreach(var group in info.MorphGroups){
                foreach(var preset in group.Presets)info.Presets.TryAdd(preset.Index,(group,preset));
                foreach(uint slider in group.SliderIndices)info.SliderGroups.TryAdd(slider,group.Name);
            }
            foreach(var value in race.MorphValues)info.Sliders.TryAdd(value.ValueIndex,(value.ValueMinName??"",value.ValueMaxName??""));
            if(female)foreach(var m in race.FemaleFaceMorphs)info.FaceMorphNames.TryAdd(m.FaceMorphIndex,m.FaceMorphName??"");
            else foreach(var m in race.MaleFaceMorphs)info.FaceMorphNames.TryAdd(m.FaceMorphIndex,m.FaceMorphName??"");
            info.HeadParts=race.HeadPartsDe(female);info.DefaultFaceTexture=race.DefaultFaceTextureDe(female);info.Skin=race.SkinDe();
            var hair=race.DefaultHairColors;if(hair.Count>(female?1:0))info.DefaultHair=hair[female?1:0].DefaultHairColor;
            info.Weights=female?[race.FemaleDefaultWeightThin,race.FemaleDefaultWeightMuscular,race.FemaleDefaultWeightFat]:[race.MaleDefaultWeightThin,race.MaleDefaultWeightMuscular,race.MaleDefaultWeightFat];
            info.Height=female?race.DataFemaleHeight:race.DataMaleHeight;
            // The engine's tint builder reads each layer texture while it orders the layers. For a description the
            // bytes are not needed, so its cache is seeded with a marker for every texture that is mounted: the
            // builder then makes the same decisions without reading a file, and leaves out what is missing, as it
            // does when it composites.
            void Seed(string? path){
                if(string.IsNullOrWhiteSpace(path))return;string key=FaceTintInputBuilder.NormalizeDictionaryKeyWithTexturesPrefix(path);
                if(assets.Exists(key))info.TintSeed[key]=Marker;else if(!info.TintTexturesMissing.Contains(key))info.TintTexturesMissing.Add(key);
            }
            foreach(var group in info.Tints)foreach(var option in group.Options)foreach(string texture in option.Textures)Seed(texture);
            foreach(var (_,preset) in info.Presets.Values)if(preset.TextureFormID!=0&&e.TextureSet(preset.TextureFormID) is {} swap){Seed(swap.Ranura(0));Seed(swap.Ranura(1));Seed(swap.Ranura(7));}
            Seed(race.HairColorLookupTexture);Seed(race.HairColorExtendedLookupTexture);
        }
        return raceCache[(formId,female)]=info;
    }
    IHdpt? HeadPart(uint formId){if(!headPartCache.TryGetValue(formId,out var part))headPartCache[formId]=part=Engine.HeadPart(formId);return part;}

    Fo4NpcColor? ColorOf(uint formId,string source,Fo4NpcLook look,string what)
    {
        if(formId==0)return null;var e=Engine;
        if(e.Color(formId) is not {} clfm){look.Unresolved.Add($"{what}: {e.Key(formId)} is not a loaded CLFM");return null;}
        var color=new Fo4NpcColor{EditorId=clfm.EditorID??"",Key=e.Key(formId),Source=source,FormId=formId,Flags=clfm.BanderasDe()};
        if(clfm.TieneColor()){var c=clfm.ColorDe();color.Rgb=[c.R,c.G,c.B];}
        if(clfm.TieneIndiceDePaleta())color.RemapIndex=clfm.IndiceDePaleta();
        return color;
    }
    Fo4NpcTextureSet? TextureSetOf(uint formId,string source,Fo4NpcLook look,string what)
    {
        if(formId==0)return null;var e=Engine;
        if(e.TextureSet(formId) is not {} txst){look.Unresolved.Add($"{what}: {e.Key(formId)} is not a loaded TXST");return null;}
        var set=new Fo4NpcTextureSet{EditorId=txst.EditorID??"",Key=e.Key(formId),Source=source,FormId=formId,Diffuse=Texture(txst.Ranura(0)),Normal=Texture(txst.Ranura(1)),Specular=Texture(txst.Ranura(7))};
        string material=txst.MaterialDe();
        if(!string.IsNullOrWhiteSpace(material)){
            // A texture set that names a material file takes its textures from that file.
            set.Material=material;
            if(set.Diffuse.Length==0&&MaterialTextures(material) is {} fromFile){set.Diffuse=Texture(fromFile.Diffuse);set.Normal=Texture(fromFile.Normal);set.Specular=Texture(fromFile.Specular);}
        }
        foreach(string path in new[]{set.Diffuse,set.Normal,set.Specular})if(path.Length>0&&!assets.Exists(path)){set.Missing.Add(path);look.Unresolved.Add($"texture: {path} ({what} {set.EditorId})");}
        return set;
    }

    readonly Dictionary<string,(string Diffuse,string Normal,string Specular)?> materialCache=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The diffuse, normal and specular textures a BGSM file names, or null when it is not mounted or unreadable.</summary>
    public (string Diffuse,string Normal,string Specular)? MaterialTextures(string material)
    {
        string path=@"materials\"+MaterialOverrides.MaterialKey(material);
        lock(materialCache){
            if(materialCache.TryGetValue(path,out var known))return known;
            (string,string,string)? result=null;
            try{
                if(assets.Exists(path)){var file=new FO4UnifiedMaterial_Class();file.Deserialize(assets.Read(path),typeof(MaterialLib.BGSM),null,null);result=(file.Diffuse_or_Base_Texture??"",file.NormalTexture??"",file.SmoothSpecTexture??"");}
            }catch(Exception){result=null;}
            return materialCache[path]=result;
        }
    }
    readonly Dictionary<string,Fo4FaceSkeleton?> faceSkeletons=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The facial bone hierarchy of a look's race and sex, or null when the race ships none.</summary>
    public Fo4FaceSkeleton? FaceSkeleton(Fo4NpcLook look)
    {
        string nif=SkeletonNif(look)??@"meshes\actors\character\characterassets\skeleton.nif";string key=nif+"|"+look.Female;
        if(!faceSkeletons.TryGetValue(key,out var skeleton)){try{skeleton=Fo4FaceSkeleton.Load(assets,nif,look.Female);}catch(Exception){skeleton=null;}faceSkeletons[key]=skeleton;}
        return skeleton;
    }
    /// <summary>Follows a template reference to an NPC_: the form itself, or for a leveled NPC its first entry that
    /// leads to one.</summary>
    uint TemplateNpc(uint formId,List<Fo4NpcTemplateStep> chain,string from,string via,HashSet<uint> seen)
    {
        var e=Engine;
        for(int depth=0;depth<Fo4NpcRules.TemplateDepthLimit&&formId!=0;depth++){
            if(!seen.Add(formId))return 0;
            var record=e.Record(formId);
            if(record==null){chain.Add(new(){From=from,To=e.Key(formId),Kind="missing",Via=via});return 0;}
            if(record.Header.Signature=="NPC_"){chain.Add(new(){From=from,To=record.EditorID,Kind="NPC_",Via=via});return formId;}
            if(record.Header.Signature!="LVLN"){chain.Add(new(){From=from,To=record.EditorID,Kind=record.Header.Signature,Via=via,Note="not an actor"});return 0;}
            var list=CanonRecords.Lvln(record,e.Plugins);
            var entries=list.LeveledListEntries.Select(x=>x.LeveledListEntryNPC).Where(x=>x!=0).ToList();
            chain.Add(new(){From=from,To=record.EditorID,Kind="LVLN",Via=via,Note=$"leveled actor with {entries.Count} entries; the game rolls one at spawn, the preview takes the first that leads to an actor"});
            from=record.EditorID;via="first entry";uint next=0;
            foreach(uint entry in entries){
                var probe=new List<Fo4NpcTemplateStep>();var branch=new HashSet<uint>(seen);
                uint found=TemplateNpc(entry,probe,from,via,branch);
                if(found!=0){chain.AddRange(probe);return found;}
                next=entry;
            }
            _=next;return 0;
        }
        return 0;
    }

    /// <summary>The NPC a template category resolves to, following the chain while each actor in it has the flag.</summary>
    (INpc Npc,uint FormId) FollowTemplate(INpc npc,uint formId,int flagBit,NPC_TemplateCategory category,List<Fo4NpcTemplateStep> chain,string label)
    {
        var e=Engine;var seen=new HashSet<uint>{formId};
        for(int depth=0;depth<Fo4NpcRules.TemplateDepthLimit;depth++){
            if((npc.ConfigurationTemplateFlags&(1<<flagBit))==0)break;
            uint actor=npc.ActorDePlantilla(category);string via=actor!=0?$"TPTA {label}":"TPLT";
            if(actor==0)actor=npc.Plantilla();
            if(actor==0){chain.Add(new(){From=npc.EditorID??"",To="",Kind="missing",Via=label,Note="the template flag is set but the record names no template"});break;}
            uint next=TemplateNpc(actor,chain,npc.EditorID??"",via,seen);
            if(next==0||e.Npc(next) is not {} template)break;
            npc=template;formId=next;
        }
        return (npc,formId);
    }

    // The engine's tint builder for one actor. The synthetic skin tone layer it makes from QNAM stands for what the
    // Creation Kit bakes; an actor whose head the game builds at run time ignores QNAM (Fo4NpcRules, body skin tint),
    // so the caller says whether QNAM takes part.
    FaceTintInputBuilder.TintBuildResult BuildTints(uint traitsId,RaceInfo race,bool female,uint hairColor,float[]? skinTone,bool useQnam,Dictionary<string,byte[]> cache)
    {
        var e=Engine;var data=RecordParsers.ParseNPC(e.Record(traitsId),e.Plugins);
        static int Byte(float v)=>Math.Clamp((int)MathF.Round(v*255),0,255);
        int argb=skinTone!=null?System.Drawing.Color.FromArgb(Byte(skinTone[3]),Byte(skinTone[0]),Byte(skinTone[1]),Byte(skinTone[2])).ToArgb():0;
        return FaceTintInputBuilder.Build(data,race.Race,female,e.Plugins,cache,race.Tints,hairColor,useQnam&&skinTone!=null,argb,TintDataPath);
    }
    /// <summary>The tint layers and region swaps of a resolved look with their texture bytes read, as the engine's
    /// compositor takes them. Null when the look has no race or traits actor.</summary>
    public FaceTintInputBuilder.TintBuildResult? TintInputs(Fo4NpcLook look,Dictionary<string,byte[]> cache)
    {
        if(look.TraitsFormId==0||RaceFor(look.RaceFormId,look.Female) is not {} race)return null;
        return BuildTints(look.TraitsFormId,race,look.Female,look.HairColor?.FormId??0,look.SkinTone,look.TintsUseQnam,cache);
    }
    readonly Dictionary<uint,Fo4NpcLook> traitsCache=[];
    /// <summary>The part of a look that the traits actor decides: race, sex, baked files, head parts, colours, face
    /// texture, skin tone, morphs, face regions, tint layers, weights and skin.</summary>
    Fo4NpcLook ResolveTraits(INpc traits,uint traitsId,string fallbackPlugin)
    {
        var e=Engine;var look=new Fo4NpcLook{EditorId=traits.EditorID??"",FormId=traitsId};
        var nf=traits as NpcFO4;
        look.Female=traits.ConfigurationFlagsFemale;look.RaceFormId=traits.Race;
        var race=RaceFor(traits.Race,look.Female);
        if(race==null){look.Unresolved.Add($"race: {e.Key(traits.Race)} is not a loaded RACE");look.Race=e.EditorId(traits.Race);return look;}
        look.Race=race.EditorId;look.RaceKey=e.Key(race.FormId);look.HumanLike=race.FaceGen;

        // Baked FaceGen files belong to the actor whose traits are shown.
        string traitsKey=e.Key(traitsId);int tb=traitsKey.IndexOf('|');
        var owner=tb>0?e.Plugins.GetPluginByName(traitsKey[..tb]):null;
        uint localId=Fo4NpcRules.FaceGenLocalId(traitsId&0xFFFFFF,(traitsId>>24)==0xFE);
        string folder=owner?.FileName??(tb>0?traitsKey[..tb]:fallbackPlugin);
        var baked=look.Baked;baked.Plugin=folder;baked.LocalId=localId;
        var winner=e.Record(traitsId);baked.WinningFile=winner?.SourcePluginName??folder;
        var keywords=traits.PalabrasClave().Select(e.EditorId).ToList();
        (baked.Eligible,baked.EligibleReason)=Fo4NpcRules.BakedEligible(new(traitsId&((traitsId>>24)==0xFE?0xFFFu:0xFFFFFFu),folder,traits.EditorID??"",baked.WinningFile,MasterFlag(baked.WinningFile),e.Plugins.GetLoadOrderPosition(baked.WinningFile)==0,CreationClub().Contains(baked.WinningFile),keywords,race.FaceGen));
        baked.Geometry=Fo4NpcRules.FaceGeomPath(folder,localId);baked.GeometryExists=assets.Exists(baked.Geometry);if(baked.GeometryExists)baked.GeometrySource=assets.Source(baked.Geometry);
        baked.Diffuse=Fo4NpcRules.FaceTexturePath(folder,localId,"_d");baked.Normal=Fo4NpcRules.FaceTexturePath(folder,localId,"_msn");baked.Specular=Fo4NpcRules.FaceTexturePath(folder,localId,"_s");
        baked.DiffuseExists=assets.Exists(baked.Diffuse);baked.NormalExists=assets.Exists(baked.Normal);baked.SpecularExists=assets.Exists(baked.Specular);if(baked.DiffuseExists)baked.TextureSource=assets.Source(baked.Diffuse);

        Lap("identity, template, race, baked paths");
        // Head parts: the engine's composition over the race's defaults and the NPC's own, then their extra parts.
        var ownParts=traits.PartesDeCabeza();
        var sources=new List<CanonInterpretacion.FuenteDePartes>{new("race",race.HeadParts,false),new("npc",ownParts,false)};
        var composed=CanonInterpretacion.ResolverPartesDeCabeza(sources,HeadPart);
        var listed=new HashSet<uint>();
        void AddPart(uint id,string source,bool extra,int depth,int ownerType=-1){
            if(id==0||!listed.Add(id)||depth>8)return;
            var hdpt=HeadPart(id);
            if(hdpt==null){look.Unresolved.Add($"head part: {e.Key(id)} is not a loaded HDPT");return;}
            var part=new Fo4NpcHeadPart{EditorId=hdpt.EditorID??"",Key=e.Key(id),FormId=id,Source=source,Type=hdpt.TipoDeParte(),TypeName=hdpt.TypeNombre??"",Extra=extra,Flags=hdpt.Flags};
            part.OwnerType=ownerType>=0?ownerType:part.Type;
            string model=hdpt.ModelFileName??"";
            if(model.Length>0){part.Model=Fo4Character.MeshPath(model);part.ModelExists=assets.Exists(part.Model);if(!part.ModelExists)look.Unresolved.Add($"head part model: {part.Model} ({part.EditorId})");}
            string? Morph(uint type,string what){string file=hdpt.ArchivoDeDeformacion(type);if(file.Length==0)return null;string path=Fo4Character.MeshPath(file);if(!assets.Exists(path))look.Unresolved.Add($"morph file: {path} ({part.EditorId} {what})");return path;}
            part.RaceMorph=Morph(0,"race morph");part.Tri=Morph(1,"tri");part.ChargenMorph=Morph(2,"chargen morph");
            if(hdpt.TextureSet!=0)part.TextureSet=TextureSetOf(hdpt.TextureSet,"head part",look,"head part texture set");
            if(hdpt.Color!=0)part.Color=ColorOf(hdpt.Color,"head part",look,"head part colour");
            look.HeadParts.Add(part);
            foreach(uint child in hdpt.PartesExtra())AddPart(child,source,true,depth+1,part.OwnerType);
        }
        foreach(uint id in ownParts)if(HeadPart(id)==null)look.Unresolved.Add($"head part: {e.Key(id)} is not a loaded HDPT");
        foreach(uint id in composed)AddPart(id,ownParts.Contains(id)?"npc":"race",false,0);

        Lap("head parts");
        // Colours, face texture, skin tone.
        uint hairId=traits.HairColorPresente&&traits.HairColor!=0?traits.HairColor:0;
        look.HairColor=hairId!=0?ColorOf(hairId,"npc",look,"hair colour"):ColorOf(race.DefaultHair,"race default",look,"hair colour");
        uint effectiveHair=look.HairColor?.FormId??0;
        uint beardId=traits.TieneColorDeBarba()?traits.ColorDeBarba():0;
        // BCLF is read into the look but the game's head build never uses it (Fo4NpcRules, hair colour).
        look.FacialHairColor=beardId!=0?ColorOf(beardId,"npc",look,"facial hair colour"):null;
        uint faceId=traits.HeadTexturePresente&&traits.HeadTexture!=0?traits.HeadTexture:0;
        look.FaceTexture=faceId!=0?TextureSetOf(faceId,"npc",look,"face texture set"):TextureSetOf(race.DefaultFaceTexture,"race default",look,"face texture set");
        bool hasTone=traits.TextureLightingRedPresente;
        if(hasTone)look.SkinTone=[traits.TextureLightingRed,traits.TextureLightingGreen,traits.TextureLightingBlue,traits.AlphaDeIluminacionDeTextura()];

        Lap("colours and face texture");
        // Morphs: each key is a preset of a morph group or a slider of the race.
        if(nf!=null){
            int count=Math.Min(nf.MorphKeys.Count,nf.MorphValues.Count);
            for(int i=0;i<count;i++){
                uint key=nf.MorphKeys[i].Key;var morph=new Fo4NpcMorph{Key=key,Value=nf.MorphValues[i].Value,Kind="unknown"};
                if(race.Presets.TryGetValue(key,out var preset)){morph.Kind="preset";morph.Group=preset.Group.Name;morph.Name=preset.Preset.PresetName;morph.Morph=preset.Preset.MorphName;if(preset.Preset.TextureFormID!=0)morph.Texture=e.EditorId(preset.Preset.TextureFormID);}
                else if(race.Sliders.TryGetValue(key,out var slider)){morph.Kind="slider";morph.MorphMin=slider.Min;morph.MorphMax=slider.Max;morph.Group=race.SliderGroups.GetValueOrDefault(key);}
                else look.Unresolved.Add($"morph key: {key:X8} is neither a preset nor a slider of {race.EditorId}");
                look.Morphs.Add(morph);
            }
            var regions=RegionsFor(race.EditorId,look.Female);
            foreach(var m in nf.FaceMorphs){
                var region=new Fo4NpcFaceRegion{Id=m.FaceMorphIndex,Position=[m.ValuesPositionX,m.ValuesPositionY,m.ValuesPositionZ],Rotation=[m.ValuesRotationX,m.ValuesRotationY,m.ValuesRotationZ],Scale=m.ValuesScale};
                region.Name=race.FaceMorphNames.GetValueOrDefault(region.Id);
                if(regions!=null&&regions.Regions.TryGetValue(region.Id,out var known)){region.Known=true;region.Name??=known.Name;}
                else if(region.Position.Concat(region.Rotation).Append(region.Scale).Any(v=>v!=0))look.Unresolved.Add($"face region: {region.Id} has values but is not in the bone region file of {race.EditorId}");
                look.FaceRegions.Add(region);
            }
            look.Height=nf.HeightMinPresente?nf.HeightMin:1;
        }

        Lap("morphs and face regions");
        // Body weights (Fo4NpcBody): the record's MWGT, with the game's rule for values that are not set.
        float?[] rawWeights=[traits.PesoDelCuerpo(0),traits.PesoDelCuerpo(1),traits.PesoDelCuerpo(2)];
        look.Weights=Fo4NpcBody.Weights(rawWeights,out string weightNote);if(weightNote.Length>0)look.Notes.Add(weightNote);
        look.WeightsFrom=rawWeights.All(w=>w!=null)?"record":rawWeights.All(w=>w==null)?"not set":"record, in part";
        // Skin: the NPC's WNAM, else the race's.
        uint skinId=traits.SkinPresente&&traits.Skin!=0?traits.Skin:0;look.SkinFrom=skinId!=0?"npc":"race";if(skinId==0)skinId=race.Skin;
        if(skinId!=0){look.SkinKey=e.Key(skinId);look.Skin=e.EditorId(skinId);if(e.Record(skinId,"ARMO")==null)look.Unresolved.Add($"skin: {look.SkinKey} is not a loaded ARMO");}
        else if(race.FaceGen)look.Unresolved.Add($"skin: neither the NPC nor {race.EditorId} names a skin");

        Lap("weights and skin");
        // Tint layers, through the engine's builder.
        try{
            if(nf!=null){
                look.TintLayersAuthored=nf.FaceTintingLayers.Count;
                look.TintsUseQnam=hasTone&&Fo4NpcRules.BodyTintFromQnam(traitsId==7,baked.Eligible);
                var built=BuildTints(traitsId,race,look.Female,effectiveHair,look.SkinTone,look.TintsUseQnam,new Dictionary<string,byte[]>(race.TintSeed,StringComparer.OrdinalIgnoreCase));
                int order=0;
                foreach(var layer in built.Layers)look.TintLayers.Add(new Fo4NpcTintLayer{Order=order++,Name=layer.DebugName??"",SlotIndex=layer.Slot,Slot=FaceTintInputBuilder.TintSlotName(layer.Slot),Kind=layer.Kind.ToString(),BlendOp=layer.BlendOp,Blend=FaceTintInputBuilder.BlendOpName((uint)layer.BlendOp),
                    Opacity=layer.Opacity,Rgb=[layer.R,layer.G,layer.B],Texture=layer.LayerCacheKey??"",Normal=layer.NormalCacheKey,Specular=layer.SpecularCacheKey,HairPalette=layer.UseHairPalette?layer.HairLutCacheKey:null,HairPaletteRow=layer.UseHairPalette?layer.HairPaletteRow:null,
                    TakesSkinTone=layer.TakesSkinTone,IsSkinTone=layer.IsSkinTone,UniformColor=layer.ForceUniformColor});
                foreach(var swap in built.RegionSwaps)look.RegionSwaps.Add(new Fo4NpcRegionSwap{Name=swap.DebugName??"",Mask=swap.RegionMaskCacheKey??"",Diffuse=swap.SwapDiffuseCacheKey,Normal=swap.SwapNormalCacheKey,Specular=swap.SwapSpecularCacheKey,Intensity=swap.Intensity});
                // What the builder left out: a layer whose option the race does not have, or whose texture is not mounted.
                foreach(var authored in nf.FaceTintingLayers){
                    var option=race.Tints.BuscarOpcion(authored.LayerIndex);
                    if(option==null)look.Unresolved.Add($"tint layer: option {authored.LayerIndex} is not in the tint templates of {race.EditorId} ({(look.Female?"female":"male")})");
                    else if(option.Textures.Count>0&&!assets.Exists(FaceTintInputBuilder.NormalizeDictionaryKeyWithTexturesPrefix(option.Textures[0])))look.Unresolved.Add($"tint texture: {FaceTintInputBuilder.NormalizeDictionaryKeyWithTexturesPrefix(option.Textures[0])} ({option.Name})");
                }
            }
        }catch(Exception ex){look.Unresolved.Add("tint layers: the engine's builder failed: "+ex.Message);}
        // Body tint (Fo4NpcRules): QNAM on the baked route, else the first skin tone layer, else neutral grey.
        bool qnamRoute=Fo4NpcRules.BodyTintFromQnam(traitsId==7,baked.Eligible);
        if(qnamRoute&&look.SkinTone!=null){look.BodyTint=(float[])look.SkinTone.Clone();look.BodyTintFrom="QNAM";}
        else if(!qnamRoute&&look.TintLayers.FirstOrDefault(l=>l.IsSkinTone) is {} toneLayer){look.BodyTint=[toneLayer.Rgb[0]/255f,toneLayer.Rgb[1]/255f,toneLayer.Rgb[2]/255f,toneLayer.Opacity];look.BodyTintFrom="skin tone tint layer \""+toneLayer.Name+"\"";}
        else{look.BodyTint=(float[])Fo4NpcRules.NeutralSkinTint.Clone();look.BodyTintFrom=qnamRoute?"neutral grey (the record has no QNAM)":"neutral grey (no skin tone tint layer)";}

        Lap("tint layers");
        return look;
    }
    public Fo4NpcLook Resolve(GameRecord record,bool withOutfit=true)
    {
        var e=Engine;var look=new Fo4NpcLook{EditorId=record.EditorId,Key=record.Key,Plugin=record.Plugin,Name=records.FullName(record)??""};
        mark=System.Diagnostics.Stopwatch.GetTimestamp();
        look.FormId=e.FormId(record);
        int bar=record.Key.IndexOf('|');look.DefinedIn=bar>0?e.Plugins.GetPluginByName(record.Key[..bar])?.FileName??record.Key[..bar]:record.Plugin;
        var own=look.FormId==0?null:e.Npc(look.FormId);
        if(own==null){look.Unresolved.Add($"npc: {record.Key} did not load in the engine's record model (its plugin may lack a master)");return look;}
        look.Unique=own.ConfigurationFlagsUnique;look.CharGenPreset=own.ConfigurationFlagsIsCharGenFacePreset;

        // Traits: this record, or the end of its template chain.
        var (traits,traitsId)=FollowTemplate(own,look.FormId,Fo4NpcRules.TemplateTraits,NPC_TemplateCategory.Traits,look.TemplateChain,"Traits");
        look.TraitsFormId=traitsId;look.TraitsFrom=traits.EditorID??"";
        if(traitsId!=look.FormId)look.FromTemplate.AddRange(["race","sex","head parts","hair colour","face texture","skin tone","morphs","face regions","tint layers","body weights","skin","height"]);
        foreach(var step in look.TemplateChain.Where(s=>s.Kind is "missing"))look.Unresolved.Add($"template: {step.From} -> {step.To} {step.Note}".TrimEnd());
        // Everything the traits decide is resolved once per traits actor: thousands of leveled actors share a few
        // hundred face templates.
        Fo4NpcLook shared;
        lock(traitsCache)if(!traitsCache.TryGetValue(traitsId,out shared!))shared=null!;
        if(shared==null){shared=ResolveTraits(traits,traitsId,record.Plugin);lock(traitsCache)traitsCache[traitsId]=shared;}
        look.Female=shared.Female;look.RaceFormId=shared.RaceFormId;look.Race=shared.Race;look.RaceKey=shared.RaceKey;look.HumanLike=shared.HumanLike;look.Baked=shared.Baked;look.HeadParts=shared.HeadParts;
        look.HairColor=shared.HairColor;look.FacialHairColor=shared.FacialHairColor;look.FaceTexture=shared.FaceTexture;look.SkinTone=shared.SkinTone;look.BodyTint=shared.BodyTint;look.BodyTintFrom=shared.BodyTintFrom;look.Morphs=shared.Morphs;look.FaceRegions=shared.FaceRegions;
        look.Height=shared.Height;look.TintLayers=shared.TintLayers;look.RegionSwaps=shared.RegionSwaps;
        look.TintLayersAuthored=shared.TintLayersAuthored;look.TintsUseQnam=shared.TintsUseQnam;look.Weights=shared.Weights;look.WeightsFrom=shared.WeightsFrom;look.Notes.AddRange(shared.Notes);look.Skin=shared.Skin;look.SkinKey=shared.SkinKey;look.SkinFrom=shared.SkinFrom;
        look.Unresolved.AddRange(shared.Unresolved);
        // Binary: the morph intensity (FMIN) and the five body region values (MRSV) are not copied with the traits;
        // they stay the actor's own.
        look.HasMorphIntensity=own.TieneIntensidadDeMorfoFacial();look.MorphIntensity=own.IntensidadDeMorfoFacial();
        var bodyRegions=own.ValoresDeRegionCorporal();if(bodyRegions.Count>0)look.BodyRegions=bodyRegions.ToArray();
        Lap("traits");
        // Outfit: the NPC's own DOFT, or the Inventory template's.
        if(withOutfit){
            var (inventory,inventoryId)=FollowTemplate(own,look.FormId,Fo4NpcRules.TemplateInventory,NPC_TemplateCategory.Inventory,look.TemplateChain,"Inventory");
            look.InventoryFormId=inventoryId;if(inventoryId!=look.FormId)look.FromTemplate.Add("outfit");
            uint outfitId=inventory.DefaultOutfitPresente?inventory.DefaultOutfit:0;
            if(outfitId!=0){
                var outfit=new Fo4NpcOutfit{Key=e.Key(outfitId),EditorId=e.EditorId(outfitId),Source=inventoryId!=look.FormId?"template "+inventory.EditorID:"npc"};look.Outfit=outfit;
                if(e.Record(outfitId,"OTFT")==null)look.Unresolved.Add($"outfit: {outfit.Key} is not a loaded OTFT");
                else{
                    try{
                        var warnings=new List<string>();
                        // The engine's sampler rolls leveled lists as the game does. A seed from the actor's FormID gives
                        // the same NPC the same roll every time.
                        lock(SampleLock){
                            OutfitResolver.SetSeed(unchecked((int)look.FormId));
                            foreach(var pick in OutfitResolver.SampleOutfitWithKeywords(outfitId,e.Plugins,warnings)){outfit.Worn.Add(e.EditorId(pick.ArmoFormID));outfit.WornKeys.Add(e.Key(pick.ArmoFormID));}
                        }
                        outfit.Possible=OutfitResolver.EnumerateAllTerminalArmos(outfitId,e.Plugins).Select(e.EditorId).ToList();
                        // The sampler calls an item "missing" when a leveled list leads to a record kind this reader
                        // leaves out (weapons, ammunition, junk). Those are notes; an outfit entry that is not a loaded
                        // armor or leveled list is an unresolved reference.
                        outfit.Notes.AddRange(warnings.Distinct());
                        foreach(uint item in CanonRecords.Otft(e.Record(outfitId),e.Plugins).Prendas())if(e.Record(item)?.Header.Signature is not ("ARMO" or "LVLI"))look.Unresolved.Add($"outfit item: {e.Key(item)} of {outfit.EditorId} is not a loaded ARMO or LVLI");
                    }catch(Exception ex){look.Unresolved.Add("outfit: the engine's resolver failed: "+ex.Message);}
                }
            }
        }
        Lap("outfit");
        return look;
    }
    static readonly object SampleLock=new();
    /// <summary>The third person skeleton NIF of a look's race and sex, as the race record names it.</summary>
    public string? SkeletonNif(Fo4NpcLook look)=>look.RaceKey.Length>0&&records.All.GetValueOrDefault(look.RaceKey) is {} race?Fo4Character.SkeletonNif(race,look.Female):null;
    /// <summary>Seconds spent per part of Resolve since the resolver was made, for --npc-inspect.</summary>
    public readonly Dictionary<string,double> Timings=new();
    long mark;void Lap(string name){long now=System.Diagnostics.Stopwatch.GetTimestamp();Timings[name]=Timings.GetValueOrDefault(name)+System.Diagnostics.Stopwatch.GetElapsedTime(mark,now).TotalSeconds;mark=now;}
    /// <summary>Folder the engine reads LooksMenu's hair colour tables from (Data\F4SE\Plugins\F4EE\LUTs). Under Mod
    /// Organizer 2 those sit in mod folders, so only tables in the game's own Data folder are found.</summary>
    public string? TintDataPath=>assets.Roots.FirstOrDefault();

    /// <summary>The face bone region table of a race and sex: Meshes\Actors\Character\CharacterAssets\
    /// &lt;Race&gt;FacialBoneRegions&lt;Male or Female&gt;.txt (FacialBoneRegionsFile.vb). Null when the race ships none.</summary>
    public FacialBoneRegionsFile? RegionsFor(string raceEditorId,bool female)
    {
        string path=$@"meshes\actors\character\characterassets\{raceEditorId}facialboneregions{(female?"female":"male")}.txt";
        if(boneRegionCache.TryGetValue(path,out var known))return known;
        FacialBoneRegionsFile? file=null;
        try{if(assets.Exists(path))file=FacialBoneRegionsFile.ParseFromBytes(assets.Read(path));}catch(Exception){file=null;}
        return boneRegionCache[path]=file;
    }
}
