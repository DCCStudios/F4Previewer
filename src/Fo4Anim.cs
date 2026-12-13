using System.Numerics;
using FO4_Base_Library;

namespace FO4Preview;

// A bone shown or hidden by an annotation (CullBone.<bone> hides it, UncullBone.<bone> shows it again).
public sealed record Fo4BoneCull(double Time,string Bone,bool Culled);
// An AnimObject annotation. Kind is the event name (AnimObjLoad, AnimObjDraw, AnimObjUnequip, ...); Argument is the
// text after the first '.', empty when the event has none.
public sealed record Fo4AnimObjectEvent(double Time,string Kind,string Argument);
// A sound annotation. Kind is SoundPlay, SoundStop or SoundPlayAt; Name is the sound descriptor's EditorID; Node is
// the skeleton node a SoundPlayAt sound plays from, empty otherwise.
public sealed record Fo4SoundEvent(double Time,string Kind,string Name,string Node);
// A camera annotation: StartAnimatedCamera (Argument is the bone the camera follows), EndAnimatedCamera,
// CameraOverrideStart, CameraOverrideStop, CameraShake (Argument is its values), ZeroOutCameraPitch.
public sealed record Fo4CameraEvent(double Time,string Kind,string Argument);

// The skeleton files a clip plays on. Hkx and Nif are game paths (lower case, from "meshes\"). Kind is "third person",
// "first person", "power armor", "power armor first person", or "actor" for a creature, robot or animated object.
// Found is false when the path gave no skeleton and the human one was assumed.
public sealed record Fo4SkeletonChoice(string Hkx,string Nif,string Kind,bool Found);

public static class Fo4Anim
{
    public const string ThirdPersonSkeleton=@"meshes\actors\character\characterassets\skeleton.hkx",FirstPersonSkeleton=@"meshes\actors\character\_1stperson\characterassets\skeleton.hkx";
    public const string PowerArmorSkeleton=@"meshes\actors\powerarmor\characterassets\skeleton.hkx",PowerArmorFirstPersonSkeleton=@"meshes\actors\powerarmor\_1stperson\characterassets\skeleton.hkx";
    // A game path in the form the lookups use: lower case, backslashes, starting at "meshes\". Anything in front of
    // the last "meshes" folder (a drive, a mod folder) is dropped.
    public static string GamePath(string path)
    {
        path=path.Replace('/','\\').ToLowerInvariant();
        int at=path.LastIndexOf(@"\meshes\",StringComparison.Ordinal);
        if(at>=0)path=path[(at+1)..];
        return path;
    }
    static string KindOf(string hkx)=>hkx==ThirdPersonSkeleton?"third person":hkx==FirstPersonSkeleton?"first person":hkx==PowerArmorSkeleton?"power armor":hkx==PowerArmorFirstPersonSkeleton?"power armor first person":"actor";
    internal static Fo4SkeletonChoice Choice(string hkx,bool found)=>new(hkx,Path.ChangeExtension(hkx,"nif"),KindOf(hkx),found);
    // A DLC clip path with its DLC folder removed: meshes\actors\dlc03\character\_1stperson\animations\x.hkx becomes
    // meshes\actors\character\_1stperson\animations\x.hkx. DLC clips for a base-game actor sit in such a folder and
    // use the base actor's skeleton. "1stperson" without the underscore (DLC03 power armor) is put back as
    // "_1stperson". Null when the path has no DLC folder under meshes\actors.
    public static string? WithoutDlcFolder(string gamePath)
    {
        const string actors=@"meshes\actors\";
        if(!gamePath.StartsWith(actors+"dlc",StringComparison.Ordinal))return null;
        int end=gamePath.IndexOf('\\',actors.Length);
        if(end<0||!gamePath.AsSpan(actors.Length+3,end-actors.Length-3).ToString().All(char.IsAsciiDigit))return null;
        return (actors+gamePath[(end+1)..]).Replace(@"\1stperson\",@"\_1stperson\",StringComparison.Ordinal);
    }
    // The skeleton.hkx and skeleton.nif a clip plays on, from the clip's game path. FO4 keeps an actor's clips under
    // <actor>\animations and its skeleton in <actor>\characterassets, so the nearest folder above the clip that has a
    // characterassets\skeleton.hkx is the one; a DLC clip of a base-game actor is tried again without its DLC folder.
    // exists answers whether a game path is present (loose or in an archive); without it the folder holding
    // "animations" is taken on trust. A clip outside any such folder (some mods keep human clips under
    // meshes\animations) gets the human skeleton: first person when the path says 1stperson, power armor when it says
    // powerarmor. Fo4RigIndex.Resolve is the fuller lookup: it also reads the behavior character files and checks
    // that the clip fits the rig.
    public static Fo4SkeletonChoice SkeletonFor(string clipGamePath,Func<string,bool>? exists=null)
    {
        string path=GamePath(clipGamePath);
        foreach(string? tried in new[]{path,exists!=null?WithoutDlcFolder(path):null}){
            if(tried==null)continue;
            string child="";
            for(string? folder=Path.GetDirectoryName(tried);!string.IsNullOrEmpty(folder);child=Path.GetFileName(folder),folder=Path.GetDirectoryName(folder)){
                string candidate=folder+@"\characterassets\skeleton.hkx";
                if(exists!=null?exists(candidate):child=="animations")return Choice(candidate,true);
            }
        }
        bool first=path.Contains("1stperson",StringComparison.Ordinal),armor=path.Contains("powerarmor",StringComparison.Ordinal);
        return Choice(first?armor?PowerArmorFirstPersonSkeleton:FirstPersonSkeleton:armor?PowerArmorSkeleton:ThirdPersonSkeleton,false);
    }
    // The annotation text with its argument removed, for counting what kinds of events exist.
    public static string VocabularyKey(string text)
    {
        text=text.Trim();int dot=text.IndexOf('.');
        return dot>0?text[..dot]+".*":text;
    }
    public static (string Name,string Argument) Split(string text)
    {
        text=text.Trim();int dot=text.IndexOf('.');
        return dot>0?(text[..dot],text[(dot+1)..]):(text,"");
    }
    // What a behavior character file (<actor>\characters\*.hkx) declares: the rig it animates and the clips it
    // plays, as game paths. hkbCharacterStringData gives rigName and the animation bundles relative to the actor
    // folder, the folder above "characters". This is the game's own statement of which skeleton a clip belongs to.
    public static (string Rig,List<string> Clips) ReadCharacter(byte[] characterHkx,string characterGamePath)
    {
        string path=GamePath(characterGamePath);int marker=path.LastIndexOf(@"\characters\",StringComparison.Ordinal);
        string root=marker>=0?path[..marker]:Path.GetDirectoryName(Path.GetDirectoryName(path)??"")??"";
        var graph=HkxObjectGraphParser_Class.BuildGraph(HkxPackfileParser_Class.Parse(characterHkx));
        string rig="";var clips=new List<string>();
        string Resolve(string relative)
        {
            var parts=new List<string>(root.Split('\\',StringSplitOptions.RemoveEmptyEntries));
            foreach(string part in relative.Replace('/','\\').ToLowerInvariant().Split('\\',StringSplitOptions.RemoveEmptyEntries)){
                if(part==".")continue;
                if(part==".."){if(parts.Count>0)parts.RemoveAt(parts.Count-1);continue;}
                parts.Add(part);
            }
            return Path.ChangeExtension(string.Join('\\',parts),"hkx");
        }
        foreach(var o in graph.GetObjectsByClassName(FO4_Base_Library.Havok.Canon.Objects.HkObj_HkbCharacterStringData.NombreDeClase)){
            var data=FO4_Base_Library.Havok.Canon.Objects.HkObj_HkbCharacterStringData.Read(graph,o);
            if(data==null)continue;
            if(!string.IsNullOrWhiteSpace(data.RigName))rig=Resolve(data.RigName);
            foreach(var bundle in data.AnimationBundleFilenameData??[])foreach(string name in bundle.AssetNames??[])if(!string.IsNullOrWhiteSpace(name))clips.Add(Resolve(name));
            foreach(string name in data.AnimationFilenames??[])if(!string.IsNullOrWhiteSpace(name))clips.Add(Resolve(name));
        }
        return (rig,clips);
    }
    public static void ReadRootMotion(HkxObjectGraph_Class graph,HkxAnimacionDescomprimida_Class anim,AnimationClip clip)
    {
        var reference=anim.Animacion.ExtractedMotion;
        if(reference==null)return;
        var frame=FO4_Base_Library.Havok.Canon.Objects.HkObj_HkaDefaultAnimatedReferenceFrame.Leer(graph,reference);
        if(frame==null){clip.MotionSource=reference.ClassName??"unknown reference frame";return;}
        var samples=frame.ReferenceFrameSamples;
        clip.MotionSource="reference frame";clip.MotionSamples=samples?.Count??0;
        if(frame.Up is {Length:>=3} up)clip.MotionUp=new(up[0],up[1],up[2]);
        if(frame.Forward is {Length:>=3} forward)clip.MotionForward=new(forward[0],forward[1],forward[2]);
        if(samples==null||samples.Count==0)return;
        double duration=frame.Duration>0?frame.Duration:clip.Duration;
        for(int i=0;i<samples.Count;i++){
            double time=samples.Count>1?duration*i/(samples.Count-1):0;var s=samples[i];
            clip.Translation.Add((time,new(s[0],s[1],s[2])));clip.Rotation.Add((time,s[3]));
        }
    }
    // Sorts a clip's annotations into the lists the scene acts on. Names are matched without regard to case, as the
    // game files spell them both ways (CullBone and Cullbone). What each event is, from the swept vanilla and mod clips:
    //   CullBone.<bone> / UncullBone.<bone>   hide and show one skeleton bone (most often WeaponMagazine and its
    //       children in a reload, AnimObjectL1/R1, PipboyBone)
    //   CullWeapons / UnCullWeapons           hide and show the equipped weapon (paired kills, scenes)
    //   weaponDraw / weaponSheathe            the weapon goes to the hand or leaves it. Rare in FO4: scene and
    //       kill-move clips only. WPNEquip and WPNUnequip clips carry neither, the weapon is simply in the hand.
    //   AnimObjLoad.<ANIO> / AnimObjDraw.<ANIO> / AnimObjUnequip[.<ANIO>]   load, show and remove an AnimObject by
    //       its record EditorID (three clips spell them AnimObjectLoad, AnimObjectDraw, AnimObjectUnequip)
    //   SoundPlay.<sound> / SoundStop.<sound> / SoundPlayAt.<sound>.<node>   sound descriptor EditorID
    //   weaponFire[.<slot>] / weaponAttach.<slot>   fire the weapon in an equip slot (no slot: the main weapon; 2 is
    //       the grenade slot in every throw clip), and put that slot's weapon in the hand
    //   StartAnimatedCamera.<bone> / EndAnimatedCamera / CameraOverrideStart / CameraOverrideStop / CameraShake.<values>
    //       the camera follows a skeleton bone (AnimObjectA or AnimObjectB in the workbench clips) until the end event
    //   reloadComplete / reloadEnd / EjectShellCasing / initiateStart   reload refills the magazine, reload state
    //       ends, a casing leaves the ejection port, the clip may be interrupted by the next action
    // The Skyrim MCO and BFCO speed annotations (PIE.@SGVF|MCO_AttackSpeed|x) do not occur in FO4 clips, so
    // SpeedChanges and BfcoSpeedChanges stay empty and every clip plays at its own speed.
    public static void ReadEvents(AnimationClip clip)
    {
        clip.WeaponEvents=AnimationClip.ReadWeaponEvents(clip.Events);
        foreach(var e in clip.Events){
            var (name,argument)=Split(e.Text);
            switch(name.ToLowerInvariant()){
                case "cullbone":if(argument.Length>0)clip.BoneCulls.Add(new(e.Time,argument,true));break;
                case "uncullbone":if(argument.Length>0)clip.BoneCulls.Add(new(e.Time,argument,false));break;
                case "cullweapons":clip.WeaponCulls.Add((e.Time,true));break;
                case "uncullweapons":clip.WeaponCulls.Add((e.Time,false));break;
                case "animobjload" or "animobjectload":clip.AnimObjects.Add(new(e.Time,"AnimObjLoad",argument));break;
                case "animobjdraw" or "animobjectdraw":clip.AnimObjects.Add(new(e.Time,"AnimObjDraw",argument));break;
                case "animobjunequip" or "animobjectunequip":clip.AnimObjects.Add(new(e.Time,"AnimObjUnequip",argument));break;
                case "animobjunequipalt":clip.AnimObjects.Add(new(e.Time,"AnimObjUnequipAlt",argument));break;
                case "soundplay":if(argument.Length>0)clip.Sounds.Add(new(e.Time,"SoundPlay",argument,""));break;
                case "soundstop":clip.Sounds.Add(new(e.Time,"SoundStop",argument,""));break;
                case "soundplayat":{
                    // SoundPlayAt.<sound>.<node>: the node name may itself contain dots, the sound EditorID does not.
                    int dot=argument.IndexOf('.');
                    if(argument.Length>0)clip.Sounds.Add(new(e.Time,"SoundPlayAt",dot>0?argument[..dot]:argument,dot>0?argument[(dot+1)..]:""));
                    break;
                }
                case "weaponfire":clip.WeaponFires.Add((e.Time,int.TryParse(argument,out int slot)?slot:0));break;
                case "weaponattach":clip.WeaponAttaches.Add((e.Time,int.TryParse(argument,out int attach)?attach:0));break;
                case "startanimatedcamera" or "endanimatedcamera" or "animatedcameraend" or "cameraoverridestart" or "cameraoverridestop" or "camerashake" or "zerooutcamerapitch":clip.CameraEvents.Add(new(e.Time,name,argument));break;
                case "reloadcomplete":clip.ReloadCompletes.Add(e.Time);break;
                case "ejectshellcasing":clip.ShellEjects.Add(e.Time);break;
            }
        }
    }
    // Bones hidden at a clip time: every bone whose latest CullBone or UncullBone annotation at or before it is a
    // CullBone. Before a bone's first annotation it is shown: of 159 bones with such annotations in the vanilla
    // clips, 141 are culled first and uncull later in the same clip.
    public static HashSet<string> CulledBonesAt(IReadOnlyList<Fo4BoneCull> culls,double time)
    {
        var hidden=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var cull in culls.OrderBy(c=>c.Time)){
            if(cull.Time>time+1e-9)break;
            if(cull.Culled)hidden.Add(cull.Bone);else hidden.Remove(cull.Bone);
        }
        return hidden;
    }
}
