using FO4_Base_Library;

namespace FO4Preview;

// Picks the skeleton a clip plays on from the files that exist, where Fo4Anim.SkeletonFor only has the path.
// Built from the list of game paths (loose and archived); it reads behavior character files and skeleton files only
// when a lookup needs them. The steps, first hit wins:
//   1. the nearest folder above the clip with characterassets\skeleton.hkx, when the clip fits that rig
//   2. the nearest folder above the clip whose characters\ files declare rigs (hkbCharacterStringData.rigName), for
//      actors whose skeleton has another name or that have several (turrets, robots)
//   3. the same two steps with a DLC folder removed (meshes\actors\dlc03\character\... uses meshes\actors\character)
//   4. the one rig whose skeleton name equals the clip's binding name, when only one has it (ViciousDog clips name
//      "Dogmeat_Root")
//   5. the path rule (Fo4Anim.SkeletonFor): the folder's skeleton even when the clip overflows it, else the human
//      skeleton by the words in the path; a clip far too large for that rig gets the power armor rig when it fits
// A clip fits a rig when its highest bone index is inside the rig; a rig whose name equals the binding name is preferred.
public sealed class Fo4RigIndex
{
    readonly HashSet<string> paths=new(StringComparer.Ordinal);readonly Func<string,byte[]> read;
    readonly Dictionary<string,(string Name,int Bones)?> rigs=new(StringComparer.Ordinal);
    readonly Dictionary<string,List<string>> declared=new(StringComparer.Ordinal);
    readonly List<string> characterFiles=[],skeletonFiles=[];
    Dictionary<string,List<string>>? byName;
    public Fo4RigIndex(IEnumerable<string> gamePaths,Func<string,byte[]> read)
    {
        this.read=read;
        foreach(string raw in gamePaths){
            string path=Fo4Anim.GamePath(raw);if(!path.EndsWith(".hkx",StringComparison.Ordinal))continue;
            paths.Add(path);
            if(path.Contains(@"\characters\",StringComparison.Ordinal))characterFiles.Add(path);
            else if(path.Contains(@"\characterassets\",StringComparison.Ordinal))skeletonFiles.Add(path);
        }
    }
    public bool Exists(string gamePath)=>paths.Contains(gamePath);
    // The animation skeleton in a rig file: its name and bone count, or null when the file has none.
    public (string Name,int Bones)? Rig(string hkx)
    {
        if(rigs.TryGetValue(hkx,out var known))return known;
        (string,int)? info=null;
        if(paths.Contains(hkx))try{
            var graph=HkxObjectGraphParser_Class.BuildGraph(HkxPackfileParser_Class.Parse(read(hkx)));
            var skeleton=graph.EsqueletoDeAnimacion()??graph.EsqueletoPrincipal();
            if(skeleton?.Bones is {Count:>0} bones)info=(skeleton.Name??"",bones.Count);
        }catch(Exception){}
        return rigs[hkx]=info;
    }
    // Rig files the character files under <root>\characters declare.
    List<string> Declared(string root)
    {
        if(declared.TryGetValue(root,out var list))return list;
        list=[];string prefix=root+@"\characters\";
        foreach(string file in characterFiles.Where(f=>f.StartsWith(prefix,StringComparison.Ordinal)))
            try{string rig=Fo4Anim.ReadCharacter(read(file),file).Rig;if(rig.Length>0&&paths.Contains(rig)&&!list.Contains(rig))list.Add(rig);}catch(Exception){}
        return declared[root]=list;
    }
    // The first person human rigs take one bone more than they have: a clip exported on the 95-bone third person rig
    // and kept in a first person folder differs only in R_RibHelper, the last bone, which first person lacks.
    /// <summary>True when a clip whose highest bone index is <paramref name="maxBone"/> can play on this skeleton. A
    /// first-person skeleton accepts one bone more than it has: first-person clips carry one third-person bone extra.</summary>
    public bool Fits(string hkx,int maxBone)=>Rig(hkx) is {} rig&&maxBone<rig.Bones+(hkx is Fo4Anim.FirstPersonSkeleton or Fo4Anim.PowerArmorFirstPersonSkeleton?1:0);
    string? Walk(string path,string? bindingName,int maxBone)
    {
        for(string? folder=Path.GetDirectoryName(path);!string.IsNullOrEmpty(folder);folder=Path.GetDirectoryName(folder)){
            string candidate=folder+@"\characterassets\skeleton.hkx";
            if(paths.Contains(candidate)&&Fits(candidate,maxBone))return candidate;
            var options=Declared(folder).Where(r=>Fits(r,maxBone)).ToList();
            if(options.Count==0)continue;
            // Several rigs in one actor folder: the binding's skeleton name decides, then a folder name shared by the
            // clip and the rig file (turret\animations\mounted and turretmountedskeleton.hkx), then the smallest rig.
            var named=options.Where(r=>string.Equals(Rig(r)!.Value.Name,bindingName,StringComparison.OrdinalIgnoreCase)).ToList();
            if(named.Count>0)options=named;
            var words=path[folder.Length..].Split('\\',StringSplitOptions.RemoveEmptyEntries).Where(w=>w!="animations"&&!w.EndsWith(".hkx",StringComparison.Ordinal)).ToList();
            return options.OrderByDescending(r=>words.Count(w=>Path.GetFileName(r).Contains(w,StringComparison.Ordinal))).ThenBy(r=>Rig(r)!.Value.Bones).First();
        }
        return null;
    }
    // clip may be null (path only); then every rig fits and the first two steps go by the folders alone.
    public Fo4SkeletonChoice Resolve(string clipGamePath,AnimationClip? clip=null)
    {
        string path=Fo4Anim.GamePath(clipGamePath);string? name=clip?.SkeletonName;int maxBone=clip==null?-1:clip.MaxBone;
        string? found=Walk(path,name,maxBone);
        if(found==null&&Fo4Anim.WithoutDlcFolder(path) is {} plain)found=Walk(plain,name,maxBone);
        if(found==null&&!string.IsNullOrEmpty(name)){
            if(byName==null){
                byName=new(StringComparer.OrdinalIgnoreCase);
                foreach(string file in skeletonFiles)if(Rig(file) is {} rig){if(!byName.TryGetValue(rig.Name,out var list))byName[rig.Name]=list=[];list.Add(file);}
            }
            if(byName.TryGetValue(name,out var same)&&same.Count(f=>Fits(f,maxBone))==1)found=same.First(f=>Fits(f,maxBone));
        }
        if(found!=null)return Fo4Anim.Choice(found,true);
        var byPath=Fo4Anim.SkeletonFor(path,paths.Contains);
        // A clip that overflows the rig its folder points at. One bone over is the third person human clip in a first
        // person folder: the two human rigs share their first 94 bones in order and the third person rig adds
        // R_RibHelper, so the folder's rig still plays it. More than that under the human folders is a power armor
        // clip a mod keeps there (110 bones); it gets the power armor rig when that one holds it.
        if(Rig(byPath.Hkx) is {} folderRig&&maxBone>folderRig.Bones&&byPath.Kind!="actor"){
            string armor=path.Contains("1stperson",StringComparison.Ordinal)?Fo4Anim.PowerArmorFirstPersonSkeleton:Fo4Anim.PowerArmorSkeleton;
            foreach(string candidate in new[]{armor,Fo4Anim.PowerArmorSkeleton})if(Fits(candidate,maxBone))return Fo4Anim.Choice(candidate,false);
        }
        return byPath;
    }
}
