using FO4_Base_Library;
using NiflySharp.Blocks;

namespace FO4Preview;

/// <summary>What <see cref="Scene.BuildFo4Actor"/> loaded, for logs and the smoke JSON.</summary>
public sealed class Fo4ActorReport
{
    public string Race="",SkeletonNif="",SkeletonHkx="";
    public bool Female,FirstPerson;
    public List<string> Models=[],MissingModels=[],HiddenSkinAddons=[],HeadParts=[],Notes=[];
    public uint CoveredSlots;
}

// Builds a Fallout 4 actor: the race's skeleton, its skin (RACE WNAM, an ARMO whose ARMA records carry the body and
// hands for each sex and view), the worn armor, and in third person the race's default head parts.
public sealed partial class Scene
{
    /// <summary>First-person build: the _1stPerson skeleton and the ARMA first-person models (MOD4 / MOD5), no head.
    /// Read by <see cref="BuildFo4Actor"/>; changing it needs a rebuild.</summary>
    public bool FirstPerson{get;set;}
    /// <summary>The armor records the actor wears, by <see cref="EquipFo4Armor"/>. Kept across rebuilds.</summary>
    public List<GameRecord> Fo4Worn{get;}=[];
    /// <summary>Addon index per worn armor record key, for armors with indexed addons (INDX). An armor without an entry
    /// wears its lowest non-zero index.</summary>
    public Dictionary<string,int> Fo4AddonIndex{get;}=new(StringComparer.OrdinalIgnoreCase);
    public Fo4ActorReport? Fo4Actor{get;private set;}
    /// <summary>Skin tone written into the skin-tint materials (body, hands, head rear). The default is the Player
    /// record's QNAM texture lighting colour (0.914, 0.855, 0.847). Read at build time.</summary>
    public Color Fo4SkinTone{get;set;}=Color.FromArgb(255,233,218,216);
    GameRecord? fo4Race;bool fo4Female;bool fo4Head=true;string? fo4SkeletonOverride;

    /// <summary>Adds an armor (ARMO) to the worn list, taking off whatever shares a biped slot with it. Call
    /// <see cref="BuildFo4Actor"/> afterwards. Returns false when the record is not an ARMO.</summary>
    public bool EquipFo4Armor(GameRecord armor)
    {
        if(records==null||armor.Kind!="ARMO")return false;
        uint slots=armor.Slots;
        // What comes off is said in the next build's notes: a later item silently replacing an earlier one reads as a bug.
        foreach(var off in Fo4Worn.Where(w=>w.Key!=armor.Key&&(w.Slots&slots)!=0))wornNotes.Add($"{off.EditorId} came off: {armor.EditorId} uses its slot ({Fo4Character.DescribeSlots(off.Slots&slots)}).");
        Fo4Worn.RemoveAll(w=>w.Key==armor.Key||(w.Slots&slots)!=0);Fo4Worn.Add(armor);return true;
    }
    readonly List<string> wornNotes=[];
    public bool EquipFo4Armor(string editorId)=>records!=null&&Fo4Character.Armor(records,editorId) is {} armor&&EquipFo4Armor(armor);
    public void UnequipFo4Armor(GameRecord armor)=>Fo4Worn.RemoveAll(w=>w.Key==armor.Key);

    /// <summary>Clears the scene and loads a Fallout 4 actor of this race and sex, in third person or (with
    /// <see cref="FirstPerson"/>) first person, wearing <see cref="Fo4Worn"/> and holding the parts given to
    /// <see cref="SetWeaponParts"/>. Bind a clip afterwards with BindClip.</summary>
    public Fo4ActorReport BuildFo4Actor(GameRecord race,bool female,bool headParts=true,bool resetCamera=true,string? skeletonOverride=null)
    {
        if(records==null)throw new InvalidOperationException("The scene has no records.");
        var keepClip=Clip;double keepTime=Time;
        Clear();hairRows.Clear();faceShapes.Clear();faceComposite=null;bool bakedHead=false;
        // The NPC set by SetFo4Npc is drawn when the build is for its race; its sex is the NPC's. A build for another
        // race (a creature clip, a power armor clip) draws that race's generic actor and keeps the NPC for later.
        var look=fo4NpcLook!=null&&fo4NpcLook.RaceKey.Equals(race.Key,StringComparison.OrdinalIgnoreCase)?fo4NpcLook:null;
        Fo4NpcReport? npcReport=null;
        if(fo4NpcLook!=null){
            npcReport=new Fo4NpcReport{EditorId=fo4NpcLook.EditorId,Name=fo4NpcLook.Name,Race=fo4NpcLook.Race,Female=fo4NpcLook.Female,GameRoute=fo4NpcLook.Baked.GameRoute+" ("+fo4NpcLook.Baked.EligibleReason+")",Look=fo4NpcLook,Applied=look!=null};
            if(look==null){npcReport.FaceRoute="not shown";npcReport.Notes.Add($"The build is for {race.EditorId}, not the NPC's race {fo4NpcLook.Race}; the generic actor of that race is drawn and the NPC stays chosen.");}
            else{if(female!=look.Female)npcReport.Notes.Add($"The build asked for a {(female?"female":"male")} actor; the NPC is {(look.Female?"female":"male")} and that is used.");female=look.Female;}
        }
        Fo4NpcReport=npcReport;
        fo4Race=race;fo4Female=female;fo4Head=headParts;fo4SkeletonOverride=skeletonOverride;
        var report=new Fo4ActorReport{Race=race.EditorId,Female=female,FirstPerson=FirstPerson};Fo4Actor=report;
        string third=skeletonOverride??Fo4Character.SkeletonNif(race,female)??@"meshes\actors\character\characterassets\skeleton.nif";
        string skeleton=FirstPerson?Fo4Character.FirstPersonSkeleton(third):third;
        if(FirstPerson&&!assets.Exists(skeleton)){report.Notes.Add($"No first-person skeleton at {skeleton}; the third-person one is used.");skeleton=third;}
        LoadSkeleton(skeleton,Path.ChangeExtension(third,"hkx"));
        report.SkeletonNif=skeleton;report.SkeletonHkx=SkeletonHkx;
        report.Notes.AddRange(wornNotes);wornNotes.Clear();
        // Race height (and for an NPC its body weights) go into the skeleton's appearance layer in one pose.
        float height=FirstPerson?1:Fo4Character.RaceHeight(race,female);
        if(look==null&&!FirstPerson&&MathF.Abs(height-1)>1e-4f){Fo4NpcBody.Apply(Skeleton,new Dictionary<string,System.Numerics.Vector3>(),height);report.Notes.Add(FormattableString.Invariant($"Race height {height:0.###} for {race.EditorId} {(female?"female":"male")}: the actor is scaled by it."));}
        // The weapon bones under WEAPON come from skeleton.hkx, and the base game's file gives them leftover reference
        // values (WeaponBolt rests at 3.881, 8.046, 4.438). The engine's pose step fills a component that a clip's
        // track leaves out with the bone's rest value, where Havok reads such a component as identity, so a clip that
        // stores no X for WeaponBolt put the bolt 3.9 units beside the gun. With an identity rest the fill gives what
        // Havok gives. Nothing draws these bones at rest: a weapon node only takes a bone's transform from a clip track.
        if(Environment.GetEnvironmentVariable("FO4_PREVIEW_KEEP_WEAPON_BONE_REST")!="1"){
            int reset=0;
            foreach(string name in Fo4WeaponAssembler.WeaponBones){
                if(name is "Weapon" or "WeaponLeft"||!Skeleton.SkeletonDictionary.TryGetValue(name,out var bone))continue;
                var rest=bone.OriginalLocaLTransform.ToMatrix4();
                if((rest-OpenTK.Mathematics.Matrix4.Identity).Row0.Length+(rest-OpenTK.Mathematics.Matrix4.Identity).Row1.Length+(rest-OpenTK.Mathematics.Matrix4.Identity).Row2.Length+(rest-OpenTK.Mathematics.Matrix4.Identity).Row3.Length<1e-5f)continue;
                bone.OriginalLocaLTransform=new FO4_Base_Library.Transform_Class(OpenTK.Mathematics.Matrix4.Identity);reset++;
            }
            if(reset>0)report.Notes.Add($"{reset} weapon bone(s) of {SkeletonHkx} had a rest transform other than identity; reset to identity so clip tracks decode as in the game.");
        }

        if(look!=null)ApplyNpcBody(look,npcReport!,race,female,height);
        var skin=Fo4Character.Skin(records,race);
        // The NPC's own skin (WNAM) replaces the race's.
        if(look!=null&&look.SkinFrom=="npc"&&records.All.GetValueOrDefault(look.SkinKey) is {Kind:"ARMO"} npcSkin&&npcSkin.Key!=skin?.Key){skin=npcSkin;npcReport!.Applied_.Add($"skin {npcSkin.EditorId} (the NPC's own, in place of the race's)");}
        if(skin==null)report.Notes.Add($"{race.EditorId} has no skin armor (WNAM).");
        // What is worn: the armor put on by hand, and with the option the NPC's outfit where it does not share a slot
        // with that.
        var worn=new List<GameRecord>(Fo4Worn);
        if(look!=null&&fo4NpcOptions.Outfit)AddNpcOutfit(look,npcReport!,worn);
        uint covered=Fo4Character.CoveredSlots(records,worn,race,Fo4AddonIndex);report.CoveredSlots=covered;
        int skinModels=0;
        void Add(GameRecord armor,uint hidden,bool isSkin){
            int? index=Fo4AddonIndex.TryGetValue(armor.Key,out int addonIndex)?addonIndex:null;
            // A skin's addons are the body whatever race they name; worn armor keeps the race match.
            var addons=(isSkin?Fo4Character.SkinAddons(records,armor,race,index):Fo4Character.Addons(records,armor,race,index)).ToList();
            if(isSkin&&addons.Any(a=>!records.ArmorAddons(armor,race).Any(f=>f.Key==a.Key)))report.Notes.Add($"The skin {armor.EditorId} has addons that do not list {race.EditorId}; they are drawn as the body all the same.");
            foreach(var addon in addons){
                // A skin addon that includes the body slot (33) is replaced only by something worn on 33: the power armor
                // frame covers nearly every slot and stays under the armor pieces worn on 41..45. Other skin addons
                // (hands on 34 and 35) go when any of their slots is covered.
                uint overlap=addon.Slots&hidden;if((addon.Slots&Fo4Character.Body)!=0)overlap&=Fo4Character.Body;
                if(overlap!=0){report.HiddenSkinAddons.Add($"{addon.EditorId} ({Fo4Character.DescribeSlots(overlap)})");continue;}
                string? model=Fo4Character.AddonModel(addon,female,FirstPerson);
                if(model==null){if(!FirstPerson)report.Notes.Add($"{addon.EditorId} has no {(female?"female":"male")} model.");continue;}
                if(!assets.Exists(model)){report.MissingModels.Add(model);Diagnostics.Add("Missing model: "+model);continue;}
                // An addon whose mesh was skinned for another body is not drawn: some hat records also list the Mr
                // Handy version of the hat. Third person only: first person meshes are bound to the arms skeleton.
                if(!isSkin&&!FirstPerson){
                    string? other=null;
                    try{other=Fo4Scene.SkinnedForAnotherBody(assets,model,Skeleton);}catch(Exception){ /* AddModel reports a model that does not load. */ }
                    if(other!=null){report.Notes.Add($"{addon.EditorId} of {armor.EditorId} is not drawn: {model} was made for another body, {other}.");continue;}
                }
                AddModel(model,bipedSlots:addon.Slots,materialSwaps:Fo4Character.AddonMaterialSwaps(records,addon,female,FirstPerson));
                report.Models.Add($"{(isSkin?"skin":"armor")} {armor.EditorId} / {addon.EditorId}: {model}");if(isSkin)skinModels++;
                // Dismemberment caps in a skin NIF (DeathclawBodyCap, DeathclawCrippleCaps) only show on a severed limb.
                if(isSkin)foreach(var shape in lastModelShapes.Where(Fo4Scene.IsGoreShape).ToArray()){shapes.Remove(shape);modelOwners.Remove(shape);report.Notes.Add($"{shape.ShapeName} in {model} is a dismemberment cap and is not drawn.");}
                // Binary: when the addon has a skin texture set (ARMA NAM0 male, NAM1 female), the textures of its
                // skin-tint shapes are replaced from it: a ghoul wears the human body mesh with the ghoul's textures.
                if(Fo4Character.AddonSkinTextures(records,addon,female) is {} skinSet){
                    int replaced=ApplyTextureSet(lastModelShapes,skinSet,m=>m.SkinTint);
                    if(replaced>0)report.Notes.Add($"{addon.EditorId}: {(string.IsNullOrWhiteSpace(skinSet.Material)?"skin textures":"skin material "+skinSet.Material)} of {skinSet.EditorId} on {replaced} skin shape(s).");
                }
            }
        }
        // The skin addon that shares a biped slot with a worn addon is not drawn, as in Skyrim: a suit on slot 33 replaces
        // the naked torso and keeps the hands (34, 35).
        if(skin!=null)Add(skin,covered,true);
        // A body that did not load is said plainly: a count of zero missing files reads as success.
        if(skin!=null&&skinModels==0&&report.HiddenSkinAddons.Count==0){
            string line=$"The skin {skin.EditorId} gave no model for {race.EditorId} {(female?"female":"male")}{(FirstPerson?" in first person":"")}: the actor has no body.";
            report.Notes.Add(line);Diagnostics.Add(line);npcReport?.Missing.Add(line);
        }
        foreach(var item in worn)Add(item,0,false);
        if(!FirstPerson&&headParts&&look!=null){bakedHead=AddNpcHead(look,npcReport!,covered,female);report.HeadParts.AddRange(npcReport!.HeadShapes);}
        else if(!FirstPerson&&headParts){
            // Each default part with its extra parts (HNAM). A part that is not drawn takes its extra parts with it:
            // a hairline under a hat is as covered as the hair it belongs to.
            var drawnParts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var top in records.DefaultHeadParts(race,female))foreach(var part in records.HeadPartRecords([top])){
                if(!drawnParts.Add(part.Key))continue;
                uint type=Fo4Character.HeadPartType(part),owner=Fo4Character.HeadPartType(top);
                if((type==3||owner==3)&&(covered&(Fo4Character.HairTop|Fo4Character.HairLong))!=0){report.Notes.Add($"{part.EditorId} is not drawn: worn equipment covers a hair slot.");continue;}
                if((type==4||owner==4)&&(covered&Fo4Character.Beard)!=0)continue;
                // Meat caps (type 7, the neck gore) only show on a dismembered actor.
                if(type==7||owner==7)continue;
                string? model=part.First("MODL")?.Text;if(string.IsNullOrWhiteSpace(model))continue;
                model=Fo4Character.MeshPath(model);
                if(!assets.Exists(model)){report.MissingModels.Add(model);continue;}
                AddModel(model,bipedSlots:type==3||owner==3?Fo4Character.HairTop:Fo4Character.Head);
                // The face material is a FaceGen one: the game draws it from a face texture it composites per actor (base
                // skin plus tint layers). Without that composite the engine draws the head much darker than the body, so
                // the head is drawn as plain tinted skin with the same tone as the body.
                // The head part's texture set (TNAM), and for a face part without one the race's default face texture
                // set, replace the mesh's material: a ghoul's head rear and face are made ghoul by them.
                if(Fo4Character.TextureSet(records.Resolve(part,part.First("TNAM")?.UInt()??0),"head part") is {} partSet)ApplyTextureSet(lastModelShapes,partSet,_=>true);
                else if(type==1&&Fo4Character.DefaultFaceTextures(records,race,female) is {} faceSet)ApplyTextureSet(lastModelShapes,faceSet,m=>m.Facegen||m.SkinTint);
                if(Environment.GetEnvironmentVariable("FO4_PREVIEW_KEEP_FACEGEN")!="1")foreach(var shape in lastModelShapes){
                    MaterialResolver.EnsureShapeMaterialResolved(shape);
                    if(shape.ShapeMaterial?.material is {Facegen:true} face){face.Facegen=false;face.SkinTint=true;}
                }
                report.HeadParts.Add($"{part.EditorId} (type {type}): {model}");
            }
        }
        AddWeaponPartModels(report);
        AddPartnerModels(race,female,third,report);
        Commit(resetCamera);
        AfterFo4Commit();
        BindPartner();
        foreach(var mesh in view.Model.meshes)if(partnerShapes.Contains(mesh.MeshData.Shape)&&mesh.MeshData.Material.MaterialBase is {SkinTint:true} partnerSkin){partnerSkin.SkinTintColor=Fo4SkinTone;partnerSkin.TintColorScale=1;}
        // The game writes the actor's skin tone into every skin-tint material; the BGSM files carry different
        // placeholder values (white on the hands, mid grey on the body), which would draw as two skin colours.
        if(look!=null)ApplyNpcMaterials(look,npcReport!,bakedHead);
        else foreach(var mesh in view.Model.meshes)if(mesh.MeshData.Material.MaterialBase is {SkinTint:true} material){material.SkinTintColor=Fo4SkinTone;material.TintColorScale=1;}
        if(npcReport!=null){
            if(look!=null){if(FirstPerson){npcReport.FaceRoute="not built (first person arms)";npcReport.Notes.Add("First person arms: the head is not built; skin, tint, body weights and outfit are the NPC's.");}else if(!headParts)npcReport.FaceRoute="not built (head parts are turned off)";npcReport.Missing.AddRange(look.Unresolved.Select(u=>"record reference, "+u));}
            Diagnostics.AddRange(npcReport.Lines());
        }
        // The clip that was playing plays on, at the time it was at: without the SetTime the new build would stand in
        // its rest pose, with no bone culls, until the caller moved the clock.
        if(keepClip!=null){BindClip(keepClip);SetTime(keepTime);}
        return report;
    }
    /// <summary>Applies a texture set to the materials of shapes that pass the test, as the game applies a skin or head
    /// part texture set: the material file it names is loaded in place of the mesh's material, otherwise its diffuse,
    /// normal and specular textures replace the material's. Call before the commit. Returns how many shapes changed.</summary>
    int ApplyTextureSet(IEnumerable<IRenderableShape> targets,Fo4NpcTextureSet set,Func<FO4UnifiedMaterial_Class,bool> test)
    {
        int changed=0;byte[]? file=null;string? path=null;
        if(!string.IsNullOrWhiteSpace(set.Material)){path=@"materials\"+MaterialOverrides.MaterialKey(set.Material);if(assets.Exists(path))file=assets.Read(path);else Diagnostics.Add($"Missing material: {path} (texture set {set.EditorId})");}
        foreach(var shape in targets){
            MaterialResolver.EnsureShapeMaterialResolved(shape);
            if(shape.ShapeMaterial?.material is not {} material||!test(material))continue;
            if(file!=null){
                try{
                    var loaded=new FO4UnifiedMaterial_Class();loaded.Deserialize(file,typeof(MaterialLib.BGSM),shape.NifShape,shape.NifContent);
                    shape.ShapeMaterial.material=loaded;shape.ShapeMaterial.path=path;changed++;
                }catch(Exception ex){Diagnostics.Add($"{path}: {ex.Message}");}
                continue;
            }
            bool any=false;
            if(set.Diffuse.Length>0&&assets.Exists(set.Diffuse)){material.Diffuse_or_Base_Texture=set.Diffuse;any=true;}
            if(set.Normal.Length>0&&assets.Exists(set.Normal)){material.NormalTexture=set.Normal;any=true;}
            if(set.Specular.Length>0&&assets.Exists(set.Specular)){material.SmoothSpecTexture=set.Specular;any=true;}
            if(any)changed++;
        }
        return changed;
    }
    /// <summary>Rebuilds the actor with the race, sex and head choice of the last build, after the worn list, the weapon
    /// parts or <see cref="FirstPerson"/> changed.</summary>
    public Fo4ActorReport? RebuildFo4Actor(bool resetCamera=false)=>fo4Race==null?null:BuildFo4Actor(fo4Race,fo4Female,fo4Head,resetCamera,fo4SkeletonOverride);
    /// <summary>Forgets the last actor build, so weapon, armor and NPC calls no longer rebuild it. For a scene that
    /// shows something else after <see cref="Clear"/>, such as a bare skeleton.</summary>
    public void ForgetFo4Actor(){fo4Race=null;fo4SkeletonOverride=null;}

    /// <summary>Counts over the committed scene for the smoke JSON: shapes, skinned shapes, skin bones resolved against the
    /// skeleton, and the textures and materials the shapes name that are not in the mounted files.</summary>
    public (int Shapes,int Skinned,int BonesResolved,List<string> BonesMissing,List<string> TexturesMissing,List<string> MaterialsMissing,int Textures,int Materials) Fo4Counts()
    {
        var bonesMissing=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);var bones=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var texturesMissing=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);var textures=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var materialsMissing=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);var materials=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skinned=0;
        foreach(var shape in shapes){
            if(shape.IsSkinned){
                skinned++;
                foreach(var bone in shape.ShapeBones){string name=bone?.Name?.String??"";if(name.Length==0)continue;if(Skeleton.SkeletonDictionary.ContainsKey(name))bones.Add(name);else bonesMissing.Add(name);}
            }
            string material=(shape.NifShader as NiObjectNET)?.Name?.String??"";
            if(material.EndsWith(".bgsm",StringComparison.OrdinalIgnoreCase)||material.EndsWith(".bgem",StringComparison.OrdinalIgnoreCase)){
                string path=@"materials\"+MaterialOverrides.MaterialKey(material);
                if(assets.Exists(path))materials.Add(path);else materialsMissing.Add(path);
            }
        }
        foreach(var mesh in view.Model.meshes)foreach(string texture in mesh.MeshData.Material.Textures_Path_List){
            if(string.IsNullOrWhiteSpace(texture))continue;
            string path=Assets.Normalize(texture);if(!path.StartsWith(@"textures\",StringComparison.OrdinalIgnoreCase))path=@"textures\"+path;
            if(assets.Exists(path))textures.Add(path);else texturesMissing.Add(path);
        }
        return (shapes.Count,skinned,bones.Count,bonesMissing.ToList(),texturesMissing.ToList(),materialsMissing.ToList(),textures.Count,materials.Count);
    }
    /// <summary>One line per drawn mesh with the material values that decide its colour.</summary>
    public IEnumerable<string> Fo4MaterialLines()
    {
        foreach(var mesh in view.Model.meshes){
            var m=mesh.MeshData.Material.MaterialBase;var shape=mesh.MeshData.Shape;
            yield return $"mesh {shape.ShapeName}: material {shape.ShapeMaterial?.path}; skinTint {m?.SkinTint} hair {m?.Hair} facegen {m?.Facegen} tint {m?.HairTintColor} x{m?.TintColorScale} skinAlpha {m?.SkinTintAlpha} palette {m?.GrayscaleToPaletteColor} scale {m?.GrayscaleToPaletteScale} grey {m?.GreyscaleTexture}; diffuse {m?.Diffuse_or_Base_Texture}; alpha {m?.Alpha} test {m?.AlphaTest}; hidden {shape.RenderHide}";
        }
    }
    /// <summary>Tracks of the bound clip: how many there are, how many drive a bone of the loaded skeleton, and how many
    /// name a bone it lacks (see <see cref="ClipTracksUnmatched"/> for the names).</summary>
    public (int Tracks,int Applied,int Unmatched,string Mapping)? Fo4PoseCounts()
    {
        var d=Session?.Diagnostics;if(d==null)return null;
        return (ClipTrackCount,posedBones.Count,unmatchedTracks.Count,d.MappingStrategy);
    }
}
