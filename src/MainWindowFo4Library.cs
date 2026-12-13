using System.Diagnostics;

namespace FO4Preview;

// The animation library tree. Plain clips are grouped by actor, view (third or first person) and category; Open
// Animation Replacer clips by mod, submod and variant folder. A load order can hold tens of thousands of clips, so
// the tree is built lazily: a folder's rows are created when it is first opened, and a search only creates the rows
// it has to show.
public sealed partial class MainWindow
{
    // One folder of the library: its sub-folders, the clips directly in it and the clip count beneath it.
    sealed class LibraryGroup
    {
        public string Name="",Path="";public int Depth;public LibraryGroup? Parent;
        public readonly Dictionary<string,LibraryGroup> Groups=new(StringComparer.OrdinalIgnoreCase);
        public readonly List<ClipEntry> Clips=[];
        public int Count;public bool Built;
        public bool Oar=>Root.Name=="OAR";
        public LibraryGroup Root{get{var g=this;while(g.Parent!=null&&g.Parent.Parent!=null)g=g.Parent;return g;}}
        public IEnumerable<ClipEntry> All=>Groups.Values.SelectMany(g=>g.All).Concat(Clips);
        // The text shown in the Clip & source tab when the folder is selected.
        public string Info=>Depth==0?"":Oar&&Depth==2?string.Join("\n\n",All.Select(c=>c.Config).Where(c=>c.Length>0).Distinct().Take(40))
            :Oar&&Depth>2?All.FirstOrDefault()?.Config??"":$"{Path}\n{Count:N0} clip(s)";
    }
    const string LazyMarker="\u0001lazy";
    const int ExpandAllBelow=300;
    LibraryGroup libraryRoot=new();int libraryCount;
    // Folders the library is limited to ("Clips for this weapon"), or null for everything.
    HashSet<string>? libraryFolders;
    readonly Dictionary<ClipEntry,string> searchKeys=new(ReferenceEqualityComparer.Instance);long searchKeysRevision=-1;int searchKeysCount=-1;
    bool libraryEventsHooked;

    // Library highlight: the playing clip's row is green, or orange when Open Animation Replacer would play another
    // file in its place (see LibraryRowColor).
    public static readonly Color PlayingRow=Color.FromArgb(46,125,50),OverriddenRow=Color.FromArgb(204,102,0);
    ILookup<string,ClipEntry>? overrideIndex;readonly Dictionary<ClipEntry,List<ClipEntry>> overrideCache=new(ReferenceEqualityComparer.Instance);
    List<ClipEntry> Overriders(ClipEntry entry)
    {
        overrideIndex??=ClipOverrides.Index(assets.Clips);
        return overrideCache.TryGetValue(entry,out var found)?found:overrideCache[entry]=ClipOverrides.For(entry,overrideIndex);
    }
    bool IsPlaying(ClipEntry entry)=>selected!=null&&entry.Path.Equals(selected.Path,StringComparison.OrdinalIgnoreCase)&&entry.ConfigPath.Equals(selected.ConfigPath,StringComparison.OrdinalIgnoreCase);
    // Open Animation Replacer conditions are evaluated against the actor state of the OAR tab: the picked clip's row is
    // orange when a submod replaces it under that state, and the row of the file that submod plays is blue.
    Color? LibraryRowColor(TreeNode node)
    {
        if(node.Tag is not ClipEntry entry)return null;
        bool playing=IsPlaying(entry);
        if(OarWinnerFile is {} winner&&entry.Path.Equals(winner,StringComparison.OrdinalIgnoreCase))return playing?PlayingRow:OarWinnerRow;
        if(!playing)return null;
        return entry.Framework==ClipOverrides.Plain?(OarReplaced(entry)?OverriddenRow:PlayingRow):(OarWinnerFile!=null||Overriders(entry).Count>0?OverriddenRow:PlayingRow);
    }
    string ClipToolTip(ClipEntry entry)
    {
        string text=entry.Path+"\nSource: "+assets.SourceLabel(entry.Path)+(entry.Origin==ClipOverrides.Replacer?"\nReplaces the base game's file of the same path.":"");
        if(entry.Framework==ClipOverrides.Plain&&!Path.IsPathRooted(entry.Path)){
            var can=OarResolver.For(OarLib(),entry.Path);
            return can.Count==0?text:text+$"\n\n{can.Count} Open Animation Replacer submod(s) can replace this clip. Select it and open the OAR tab to see which one wins:\n"+string.Join("\n",can.Take(8).Select(r=>$"  [{r.SubMod.Priority}] {r.SubMod.Label}"))+(can.Count>8?$"\n  and {can.Count-8} more":"");
        }
        string overridden=ClipOverrides.Describe(entry,Overriders(entry),8);
        return overridden.Length>0?text+"\n\n"+overridden:text;
    }
    // The folder a clip is played from: the folder of the file it replaces for an OAR clip, its own otherwise.
    static string ClipFolder(ClipEntry clip)=>Path.GetDirectoryName(Assets.Normalize(clip.ReplacementKey.Length>0?clip.ReplacementKey:clip.Path))??"";
    // The folders a clip sits under in the tree, top down.
    static IEnumerable<string> LibraryPath(ClipEntry c)
    {
        // A mod's plain clips sit under the mod folder's name, split into the ones that take the place of a base game
        // file and the ones the base game does not have.
        if(c.Origin.Length>0){yield return c.Mod.Length>0?c.Mod:"(no mod name)";yield return c.Origin;}
        else yield return c.Framework.Length>0?c.Framework:ClipOverrides.Plain;
        if(c.Framework=="OAR"){
            yield return c.LibraryMod.Length>0?c.LibraryMod:"(no mod name)";
            if(c.Group.Length>0)yield return c.Group;
            if(c.VariantGroup.Length>0)yield return c.VariantGroup+" · variants";
            yield break;
        }
        if(c.Actor.Length==0){yield return c.Mod.Length>0?c.Mod:"Other";if(c.Group.Length>0)yield return c.Group;yield break;}
        yield return c.Actor;
        yield return c.Perspective.Length>0?c.Perspective:ClipCatalog.ThirdPersonLabel;
        foreach(string part in c.Category.Split('\\',StringSplitOptions.RemoveEmptyEntries))yield return part;
    }
    string SearchKey(ClipEntry c)
    {
        if(searchKeysRevision!=assets.Revision||searchKeysCount!=assets.Clips.Count){searchKeys.Clear();searchKeysRevision=assets.Revision;searchKeysCount=assets.Clips.Count;}
        return searchKeys.TryGetValue(c,out var key)?key:searchKeys[c]=(c.Path+" "+c.LibraryMod+" "+c.Group+" "+c.VariantGroup+" "+c.Actor+" "+c.Perspective).ToLowerInvariant();
    }
    void SetLibraryFilter(IEnumerable<string> folders,string label)
    {
        libraryFolders=new(folders.Select(f=>Assets.Normalize(f).TrimEnd('\\')),StringComparer.OrdinalIgnoreCase);
        libraryFilterNote.Text="Clips for "+label;libraryFilterBar.Visible=true;BuildTree();
        if(!busy&&!selecting)SaveSession();
    }
    void ClearLibraryFilter()
    {
        if(libraryFolders==null)return;
        libraryFolders=null;libraryFilterBar.Visible=false;BuildTree();
        if(!busy&&!selecting)SaveSession();
    }
    // Filters the clips, groups them and shows the top of the tree. Rows below are made when their folder opens.
    void BuildTree()
    {
        var watch=Stopwatch.StartNew();
        if(!libraryEventsHooked){
            libraryEventsHooked=true;
            tree.BeforeExpand+=(_,e)=>{if(e.Node?.Tag is LibraryGroup group)Materialize(e.Node,group);};
        }
        overrideIndex=null;overrideCache.Clear();((ResponsiveTreeView)tree).RowColor=LibraryRowColor;
        var terms=search.Text.ToLowerInvariant().Split(' ',StringSplitOptions.RemoveEmptyEntries);
        var root=new LibraryGroup();int total=0;
        foreach(var c in assets.Clips){
            if(libraryFolders!=null&&!libraryFolders.Contains(ClipFolder(c)))continue;
            if(terms.Length>0){string key=SearchKey(c);bool all=true;foreach(string t in terms)if(!key.Contains(t,StringComparison.Ordinal)){all=false;break;}if(!all)continue;}
            var group=root;group.Count++;
            foreach(string part in LibraryPath(c)){
                if(!group.Groups.TryGetValue(part,out var next))group.Groups[part]=next=new LibraryGroup{Name=part,Parent=group,Depth=group.Depth+1,Path=group.Depth==0?part:group.Path+" / "+part};
                group=next;group.Count++;
            }
            group.Clips.Add(c);total++;
        }
        libraryRoot=root;libraryCount=total;
        Timings["libraryFilterMs"]=watch.Elapsed.TotalMilliseconds;
        tree.BeginUpdate();tree.Nodes.Clear();((ResponsiveTreeView)tree).ClearMarks();
        foreach(var group in Ordered(root)){
            var node=GroupNode(group);tree.Nodes.Add(node);
            if(total<=ExpandAllBelow)ExpandAll(node);else node.Expand();
        }
        tree.ShowNodeToolTips=true;tree.EndUpdate();
        Timings["libraryBuildMs"]=watch.Elapsed.TotalMilliseconds;Timings["libraryClipsShown"]=total;Timings["libraryNodesCreated"]=CountNodes(tree.Nodes);
    }
    static int CountNodes(TreeNodeCollection nodes){int n=0;foreach(TreeNode node in nodes)n+=(node.Text==LazyMarker?0:1)+CountNodes(node.Nodes);return n;}
    // The base game's clips first, then the replacer frameworks, then one group per mod folder in name order. OAR submods run from the highest priority down, as the game
    // tries them; everything else is in name order.
    static IEnumerable<LibraryGroup> Ordered(LibraryGroup parent)
    {
        if(parent.Depth==0)return parent.Groups.Values.OrderBy(g=>g.Name==ClipOverrides.Plain?0:g.Name=="OAR"?1:2).ThenBy(g=>g.Name,StringComparer.OrdinalIgnoreCase);
        if(parent.Oar&&parent.Depth==2)return parent.Groups.Values.OrderByDescending(g=>g.All.FirstOrDefault()?.Priority??int.MinValue).ThenBy(g=>g.Name,StringComparer.OrdinalIgnoreCase);
        return parent.Groups.Values.OrderBy(g=>g.Name,StringComparer.OrdinalIgnoreCase);
    }
    TreeNode GroupNode(LibraryGroup group)
    {
        var node=new TreeNode($"{group.Name} · {group.Count:N0}"){Tag=group,ToolTipText=group.Path+(group.Oar&&group.Depth>2&&group.All.FirstOrDefault() is {ConfigPath.Length:>0} first?"\n"+first.ConfigPath:"")};
        node.Nodes.Add(LazyMarker);return node;
    }
    // Creates the rows of a folder the first time it opens.
    void Materialize(TreeNode node,LibraryGroup group)
    {
        if(group.Built&&!(node.Nodes.Count==1&&node.Nodes[0].Text==LazyMarker))return;
        group.Built=true;
        var rows=new List<TreeNode>(group.Groups.Count+group.Clips.Count);
        foreach(var sub in Ordered(group))rows.Add(GroupNode(sub));
        foreach(var entry in group.Clips.OrderBy(c=>c.Name,StringComparer.OrdinalIgnoreCase))
            rows.Add(new TreeNode(entry.DisplayName){Tag=entry,ToolTipText=ClipToolTip(entry),ForeColor=entry.Disabled?Color.Silver:tree.ForeColor});
        node.Nodes.Clear();node.Nodes.AddRange(rows.ToArray());
    }
    void ExpandAll(TreeNode node)
    {
        if(node.Tag is not LibraryGroup group)return;
        Materialize(node,group);node.Expand();
        foreach(TreeNode child in node.Nodes)ExpandAll(child);
    }
    // The clips a library action covers, in library order. A node that is part of a multiple selection stands for
    // every marked node; a folder stands for every clip beneath it, opened or not.
    ClipEntry[] LibraryClips(TreeNode node)
    {
        var library=(ResponsiveTreeView)tree;
        var nodes=library.Marked.Count>1&&library.IsMarked(node)?library.Marked:[node];
        var result=new List<ClipEntry>();var seen=new HashSet<ClipEntry>(ReferenceEqualityComparer.Instance);
        void Collect(LibraryGroup group){foreach(var sub in Ordered(group))Collect(sub);foreach(var entry in group.Clips.OrderBy(c=>c.Name,StringComparer.OrdinalIgnoreCase))if(seen.Add(entry))result.Add(entry);}
        foreach(var n in nodes){if(n.Tag is ClipEntry entry){if(seen.Add(entry))result.Add(entry);}else if(n.Tag is LibraryGroup group)Collect(group);}
        return result.ToArray();
    }
    // The tree row of a clip, opening the folders on the way. Null when the current filter hides the clip.
    TreeNode? LibraryNode(ClipEntry entry)
    {
        TreeNodeCollection level=tree.Nodes;TreeNode? node=null;var group=libraryRoot;
        foreach(string part in LibraryPath(entry)){
            if(!group.Groups.TryGetValue(part,out var next))return null;
            node=level.Cast<TreeNode>().FirstOrDefault(n=>ReferenceEquals(n.Tag,next));if(node==null)return null;
            Materialize(node,next);node.Expand();level=node.Nodes;group=next;
        }
        return level.Cast<TreeNode>().FirstOrDefault(n=>ReferenceEquals(n.Tag,entry))??level.Cast<TreeNode>().FirstOrDefault(n=>n.Tag is ClipEntry c&&c.Path.Equals(entry.Path,StringComparison.OrdinalIgnoreCase)&&c.ConfigPath.Equals(entry.ConfigPath,StringComparison.OrdinalIgnoreCase));
    }
    // Selects a clip in the tree as a click on its row does. False when the row is not shown.
    bool SelectLibraryClip(ClipEntry entry)
    {
        var node=LibraryNode(entry);if(node==null)return false;
        node.EnsureVisible();
        if(tree.SelectedNode==node)tree.SelectedNode=null;
        tree.SelectedNode=node;return true;
    }
}
