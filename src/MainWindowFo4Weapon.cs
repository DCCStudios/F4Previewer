using System.Diagnostics;
using FO4_Base_Library;

namespace FO4Preview;

// The weapon panel: a searchable list of the loaded WEAP records, the weapon assembled from its object mods, one row
// per attach point with the mods that fit it, and the link between a weapon and the folders its animations come from.
public sealed partial class MainWindow
{
    readonly TextBox weaponSearch=new(){Width=310,PlaceholderText="Search weapons by name, EditorID or plugin"};
    readonly ListBox weaponList=new(){Height=200,Width=310,BorderStyle=BorderStyle.None,IntegralHeight=false};
    readonly ToolTip weaponTip=new();string weaponTipText="";
    readonly CheckBox weaponsWithoutModel=new(){Text="Also list records without a model",AutoSize=true};
    readonly Label weaponInfo=new(){AutoSize=true,MaximumSize=new Size(310,0),Text="No weapon."};
    readonly FlowLayoutPanel attachPanel=new(){AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=new Padding(0)};
    readonly ComboBox weaponActor=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=310};
    readonly ComboBox weaponSuggestions=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=310,Visible=false};
    readonly Label suggestionNote=new(){AutoSize=true,MaximumSize=new Size(310,0),Visible=false};
    Button? useSuggestion,clipsForWeapon,removeWeapon;
    RecordRow[] weaponRows=[];
    // The weapon on show lives in the scene: its record, the object mods installed and the assembled parts.
    GameRecord? weaponRecord=>scene.WeaponRecord;Fo4Selection? weaponSelection=>scene.WeaponSelection;WeaponBuild? weaponBuild=>scene.WeaponBuild;
    IReadOnlyList<Fo4AttachPointInfo> attachPoints=[];
    // The scene rebuilt the actor itself when the weapon changed; the next RebuildScene can keep that build.
    bool actorFresh,fillingWeapons;
    readonly CheckBox weaponBlood=new(){Text="Show blood overlay",AutoSize=true};
    Fo4WeaponAnimations? weaponAnimations;readonly object weaponAnimationsGate=new();
    CancellationTokenSource? suggestionSearch;

    Fo4WeaponAnimations WeaponAnimations()
    {
        // The plugins in the order they loaded: a later plugin's subgraph entries and keywords win, as in the game.
        lock(weaponAnimationsGate){if(weaponAnimations==null||weaponAnimations.RecordsRevision!=records.Revision)weaponAnimations=new Fo4WeaponAnimations(records,records.LoadedPlugins.Count>0?records.LoadedPlugins.Select(p=>p.Name).ToList():null);return weaponAnimations;}
    }
    void BuildWeaponControls(FlowLayoutPanel stack,Func<Control[],FlowLayoutPanel> row,Func<string,Label> note)
    {
        stack.Controls.Add(weaponList);stack.Controls.Add(weaponsWithoutModel);stack.Controls.Add(weaponInfo);
        stack.Controls.Add(row([showWeapon,removeWeapon=Button("Remove weapon",()=>PickWeapon(null))]));stack.Controls.Add(weaponBlood);
        weaponBlood.CheckedChanged+=(_,_)=>{scene.ShowWeaponBlood=weaponBlood.Checked;viewport.InvalidateRender();};
        stack.Controls.Add(new Label{Text="ATTACH POINTS · the object mods that fit each one",AutoSize=true,Margin=new Padding(0,13,0,6)});
        stack.Controls.Add(attachPanel);
        stack.Controls.Add(new Label{Text="ANIMATIONS FOR THIS WEAPON",AutoSize=true,Margin=new Padding(0,13,0,6)});
        weaponActor.Items.AddRange(["Player animations","NPC animations"]);weaponActor.SelectedIndex=0;
        stack.Controls.Add(weaponActor);stack.Controls.Add(clipsForWeapon=Button("Clips for this weapon",ShowWeaponClips));
        stack.Controls.Add(suggestionNote);stack.Controls.Add(weaponSuggestions);stack.Controls.Add(useSuggestion=Button("Use this weapon",()=>{if(weaponSuggestions.SelectedItem is RecordRow r)PickWeapon(r.Record);}));
        useSuggestion.Visible=false;
        weaponSearch.TextChanged+=(_,_)=>FillWeaponList();
        // A row wider than the list shows whole in a tooltip.
        weaponList.MouseMove+=(_,e)=>{int i=weaponList.IndexFromPoint(e.Location);string text=i>=0?weaponList.Items[i].ToString()??"":"";if(text!=weaponTipText){weaponTipText=text;weaponTip.SetToolTip(weaponList,text);}};
        weaponsWithoutModel.CheckedChanged+=(_,_)=>FillWeaponList();
        weaponList.SelectedIndexChanged+=(_,_)=>{if(!fillingWeapons&&!selecting&&weaponList.SelectedItem is RecordRow r&&r.Record!=weaponRecord)PickWeapon(r.Record);};
        weaponActor.SelectedIndexChanged+=(_,_)=>{if(selecting)return;
            // The player holds the detailed "_1" models in third person too; an NPC holds the plain ones.
            if(scene.WeaponRecord!=null&&scene.WeaponAsPlayer!=(weaponActor.SelectedIndex==0))try{MountWeapon(scene.WeaponRecord,scene.WeaponSelection);}catch(Exception ex){ShowError(ex);}
            if(libraryFolders!=null&&weaponRecord!=null)ShowWeaponClips();if(!busy)SaveSession();};
        UpdateWeaponInfo();
    }
    // Reads the name, EditorID and plugin of every weapon and armor once per load. Runs off the UI thread: decoding
    // 12,000 records takes a moment.
    (RecordRow[] Weapons,RecordRow[] Armors) ReadRecordRows()
    {
        RecordRow Row(GameRecord r,bool hasModel){string name=records.FullName(r)??"";string label=(name.Length>0?name+"  ·  ":"")+r.EditorId+"  ["+r.Plugin+"]";return new(r,label,label.ToLowerInvariant(),hasModel);}
        var weapons=records.Of("WEAP").AsParallel().AsOrdered().Select(r=>Row(r,r.First("MODL")?.Text is {Length:>0})).OrderBy(r=>r.Label,StringComparer.OrdinalIgnoreCase).ToArray();
        var armors=records.Of("ARMO").AsParallel().AsOrdered().Select(r=>Row(r,true)).OrderBy(r=>r.Label,StringComparer.OrdinalIgnoreCase).ToArray();
        return (weapons,armors);
    }
    void FillWeaponList()
    {
        var watch=Stopwatch.StartNew();
        var terms=weaponSearch.Text.ToLowerInvariant().Split(' ',StringSplitOptions.RemoveEmptyEntries);
        var shown=weaponRows.Where(r=>(weaponsWithoutModel.Checked||r.HasModel||r.Record==weaponRecord)&&terms.All(r.Key.Contains)).Cast<object>().ToArray();
        fillingWeapons=true;
        try{
            weaponList.BeginUpdate();weaponList.Items.Clear();weaponList.Items.AddRange(shown);
            if(weaponRecord!=null)weaponList.SelectedItem=weaponRows.FirstOrDefault(r=>r.Record==weaponRecord);
            weaponList.EndUpdate();
        }finally{fillingWeapons=false;}
        Timings["weaponListFillMs"]=watch.Elapsed.TotalMilliseconds;
        weaponsWithoutModel.Text=$"Also list the {weaponRows.Count(r=>!r.HasModel):N0} without a model";
    }
    // Picks a weapon: the scene assembles it with its default object mods for the current view and mounts it.
    void PickWeapon(GameRecord? weapon)
    {
        var watch=Stopwatch.StartNew();
        try{MountWeapon(weapon,null);}catch(Exception ex){ShowError(ex);try{MountWeapon(null,null);}catch(Exception){}}
        Timings["lastWeaponBuildMs"]=watch.Elapsed.TotalMilliseconds;
        fillingWeapons=true;try{weaponList.SelectedItem=weaponRecord==null?null:weaponRows.FirstOrDefault(r=>r.Record==weaponRecord);if(weaponRecord!=null&&weaponList.SelectedItem==null)FillWeaponList();}finally{fillingWeapons=false;}
        RefreshAttachPoints();
        if(libraryFolders!=null){if(weaponRecord!=null)ShowWeaponClips();else ClearLibraryFilter();}
        HideSuggestions();
        RebuildScene();
        Timings["lastWeaponPickMs"]=watch.Elapsed.TotalMilliseconds;
    }
    // THE ONE PLACE a weapon goes into the scene: Scene.SetWeapon assembles the record with the given object mods
    // (null: its default template) for the view Scene.FirstPerson names, and assembles it again when the view changes.
    // A null record removes the weapon.
    WeaponBuild? MountWeapon(GameRecord? weapon,Fo4Selection? selection)
    {
        scene.WeaponAsPlayer=weaponActor.SelectedIndex==0;
        var build=scene.SetWeapon(weapon,selection);actorFresh=true;return build;
    }
    // One row per attach point: its name and a list of the object mods that fit, with the installed one selected.
    // Read again after every change, because a mod can add attach points of its own or take some away.
    void RefreshAttachPoints()
    {
        attachPoints=[];
        if(weaponRecord!=null)try{attachPoints=scene.WeaponAttachPoints();}catch(Exception ex){ShowError(ex);}
        attachPanel.SuspendLayout();
        foreach(Control old in attachPanel.Controls.Cast<Control>().ToArray())old.Dispose();attachPanel.Controls.Clear();
        foreach(var point in attachPoints){
            if(point.Options.Count==0)continue;
            string name=string.IsNullOrWhiteSpace(point.Name)||point.Name==point.EditorId?point.EditorId:point.Name+"  ·  "+point.EditorId;
            attachPanel.Controls.Add(new Label{Text=name+(point.Provider==null||scene.WeaponAssembler==null?"":"  (offered by "+scene.WeaponAssembler.Data.EditorId(point.Provider)+")"),AutoSize=true,Margin=new Padding(0,6,0,2),Tag="attach-label"});
            var list=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=sideWidth,DropDownHeight=330,IntegralHeight=false,Tag=point,Margin=new Padding(0,0,0,2)};
            list.Items.Add(new AttachChoice(null,"(empty)"));
            foreach(var option in point.Options)list.Items.Add(new AttachChoice(option,(string.IsNullOrWhiteSpace(option.Name)?option.EditorId:option.Name+"  ·  "+option.EditorId)+(option.IsDefault?"  (default)":"")+(option.Model==null?"  (no model)":"")));
            int installed=point.Options.ToList().FindIndex(o=>o.Installed);list.SelectedIndex=installed+1;
            list.SelectedIndexChanged+=(_,_)=>{if(list.SelectedItem is AttachChoice choice&&list.Tag is Fo4AttachPointInfo at)BeginInvoke(()=>ChooseAttachment(at.Keyword,choice.Option?.Key));};
            // The wheel scrolls the side panel, not the mod under the pointer.
            list.MouseWheel+=(_,e)=>{if(!list.DroppedDown&&e is HandledMouseEventArgs handled)handled.Handled=true;};
            attachPanel.Controls.Add(list);
        }
        if(attachPanel.Controls.Count==0)attachPanel.Controls.Add(new Label{Text=weaponRecord==null?"Pick a weapon to list its attach points.":"This weapon offers no attach points.",AutoSize=true,MaximumSize=new Size(sideWidth,0)});
        Theme(attachPanel);attachPanel.ResumeLayout();FitAttachRows();
    }
    sealed record AttachChoice(Fo4ModOption? Option,string Label){public override string ToString()=>Label;}
    void FitAttachRows()
    {
        foreach(Control c in attachPanel.Controls){if(c is ComboBox)c.Width=sideWidth;else if(c is Label label)label.MaximumSize=new Size(sideWidth,0);}
    }
    // Installs a mod on an attach point (null empties it): the scene assembles the weapon again and mounts it.
    void ChooseAttachment(string attachPoint,string? omodKey)
    {
        if(weaponRecord==null||busy)return;
        var watch=Stopwatch.StartNew();
        try{scene.ChooseWeaponMod(attachPoint,omodKey);actorFresh=true;}catch(Exception ex){ShowError(ex);return;}
        RefreshAttachPoints();
        if(libraryFolders!=null)ShowWeaponClips();
        RebuildScene();
        Timings["lastAttachmentMs"]=watch.Elapsed.TotalMilliseconds;
    }
    void UpdateWeaponInfo()
    {
        if(removeWeapon!=null)removeWeapon.Enabled=weaponRecord!=null;if(clipsForWeapon!=null)clipsForWeapon.Enabled=weaponRecord!=null;
        weaponBlood.Enabled=scene.WeaponBloodShapes>0;
        if(weaponRecord==null||weaponBuild==null){weaponInfo.Text="No weapon.";return;}
        int mounted=scene.WeaponParts.Count,failed=weaponBuild.Issues.Count(i=>i.Severity=="Failed"),warned=weaponBuild.Issues.Count(i=>i.Severity=="Warning");
        weaponInfo.Text=$"{records.FullName(weaponRecord)??weaponRecord.EditorId}: {weaponBuild.Parts.Count} part(s), {mounted} mounted, {(weaponBuild.FirstPerson?"first person models":"third person models")}"
            +(failed+warned==0?"":$". {failed} failed, {warned} warning(s), see Diagnostics")+(weaponBuild.ModsWithoutModel.Count==0?"":$". {weaponBuild.ModsWithoutModel.Count} mod(s) change stats only");
    }
    // The object mod records installed on the weapon, for the animation folder lookup.
    IEnumerable<GameRecord> InstalledMods()=>weaponSelection==null?[]:weaponSelection.Mods.Select(m=>records.All.GetValueOrDefault(m.OmodKey)).OfType<GameRecord>();
    // The folders the game searches for this weapon's animations, for both views, in search order.
    List<string> WeaponClipFolders()
    {
        var folders=new List<string>();
        if(weaponRecord==null||races.SelectedItem is not GameRecord race)return folders;
        string[]? actor=weaponActor.SelectedIndex==0?["AnimArchetypePlayer"]:null;
        lock(weaponAnimationsGate){
            var map=WeaponAnimations();var mods=InstalledMods().ToList();
            foreach(bool firstPerson in new[]{false,true})
                foreach(string folder in map.Folders(race,weaponRecord,firstPerson,mods,weaponBuild?.Keywords,actor).Folders)if(!folders.Contains(folder,StringComparer.OrdinalIgnoreCase))folders.Add(folder);
        }
        return folders;
    }
    // "Clips for this weapon": limits the library to the folders the weapon's animations come from.
    void ShowWeaponClips()
    {
        if(weaponRecord==null)return;
        var watch=Stopwatch.StartNew();
        List<string> folders;
        try{folders=WeaponClipFolders();}catch(Exception ex){ShowError(ex);return;}
        Timings["lastWeaponFoldersMs"]=watch.Elapsed.TotalMilliseconds;
        string who=weaponActor.SelectedIndex==0?"player":"NPC";
        if(folders.Count==0){status.Text=$"{(races.SelectedItem as GameRecord)?.EditorId} has no weapon animation entry that fits {weaponRecord.EditorId}.";return;}
        SetLibraryFilter(folders,$"{weaponRecord.EditorId} ({who})");
        detail.Text=$"Animation folders for {weaponRecord.EditorId} ({who}, {(races.SelectedItem as GameRecord)?.EditorId}), in the order the game searches them. The first folder that has a file supplies it.\n\n"+string.Join("\n",folders.Select((f,i)=>$"{i+1}. {f}  ({assets.Clips.Count(c=>ClipFolder(c).Equals(f,StringComparison.OrdinalIgnoreCase)):N0} clips)"))
            +"\n\nWeapon keywords: "+string.Join(", ",(weaponBuild?.Keywords??[]).Select(k=>records.All.GetValueOrDefault(k)?.EditorId??k));
        status.Text=$"Library limited to {libraryCount:N0} clip(s) for {weaponRecord.EditorId}. Show all brings the rest back.";
    }
    void HideSuggestions(){suggestionSearch?.Cancel();weaponSuggestions.Visible=suggestionNote.Visible=false;if(useSuggestion!=null)useSuggestion.Visible=false;}
    // With no weapon chosen, lists the weapons whose animation folders lead to the selected clip.
    void SuggestWeapons(ClipEntry entry)
    {
        HideSuggestions();
        if(weaponRecord!=null||races.SelectedItem is not GameRecord race)return;
        string key=entry.ReplacementKey.Length>0?entry.ReplacementKey:entry.Path;
        if(Path.IsPathRooted(key))return;
        var cancel=suggestionSearch=new CancellationTokenSource();var watch=Stopwatch.StartNew();
        _=Task.Run(()=>{lock(weaponAnimationsGate){return WeaponAnimations().WeaponsUsing(assets,race,key);}}).ContinueWith(task=>{
            if(cancel.IsCancellationRequested||task.Status!=TaskStatus.RanToCompletion||selected!=entry||weaponRecord!=null||IsDisposed)return;
            Timings["lastWeaponsUsingMs"]=watch.Elapsed.TotalMilliseconds;
            var byRecord=weaponRows.ToDictionary(r=>r.Record);
            var rows=task.Result.Select(w=>byRecord.GetValueOrDefault(w)).OfType<RecordRow>().Where(r=>r.HasModel||weaponsWithoutModel.Checked).Cast<object>().ToArray();
            if(rows.Length==0)return;
            weaponSuggestions.Items.Clear();weaponSuggestions.Items.AddRange(rows);weaponSuggestions.SelectedIndex=0;
            suggestionNote.Text=$"{rows.Length:N0} weapon(s) play this clip. Pick one to see it in the hands:";
            weaponSuggestions.Visible=suggestionNote.Visible=true;if(useSuggestion!=null)useSuggestion.Visible=true;
        },TaskScheduler.FromCurrentSynchronizationContext());
    }
}
