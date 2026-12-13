using System.Diagnostics;
using FO4_Base_Library;

namespace FO4Preview;

// The NPC picker on the Character tab: one NPC_ of the load order drawn as the game draws it, in place of the generic
// actor of a race and sex. The scene does the work (Scene.ChooseFo4Npc, Fo4NpcScene.cs); this file is the controls,
// what they lock, their place in sessions and scenes, and the NPC step of --fo4-ui-smoke.
public sealed partial class MainWindow
{
    const string NpcNone="(none)";
    readonly SearchableComboBox npcPicker=new(){Width=310,DropDownHeight=420,SearchPlaceholder="Search NPCs by name, EditorID or plugin"};
    readonly ComboBox npcHead=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=310};
    readonly CheckBox npcOutfit=new(){Text="Wear the NPC's default outfit",AutoSize=true};
    Label? npcNote;
    // The chosen NPC by record key, kept across reloads of the records (which make new record objects).
    string? npcKey;bool npcFilling;

    Fo4NpcOptions NpcOptions()=>new(){Face=npcHead.SelectedIndex switch{1=>Fo4FaceMode.Baked,2=>Fo4FaceMode.RunTime,_=>Fo4FaceMode.Auto},Outfit=npcOutfit.Checked};

    void BuildNpcControls(FlowLayoutPanel stack,Action<string,Control> labelled,Func<Control[],FlowLayoutPanel> row,Func<string,Label> note)
    {
        labelled("NPC · one actor of the load order",npcPicker);
        npcPicker.Items.Add(NpcNone);npcPicker.SelectedIndex=0;
        npcHead.Items.AddRange(["Head as the game shows it","Head from the baked FaceGen files","Head built from the record"]);npcHead.SelectedIndex=0;
        stack.Controls.Add(npcHead);stack.Controls.Add(npcOutfit);
        npcNote=note("(none) draws the generic actor of the race and sex below.");stack.Controls.Add(npcNote);
        npcPicker.SelectedIndexChanged+=(_,_)=>{if(!selecting&&!npcFilling)ApplyNpcChoice();};
        npcHead.SelectedIndexChanged+=(_,_)=>{if(!selecting&&!npcFilling&&scene.Fo4Npc!=null)ApplyNpcChoice();};
        npcOutfit.CheckedChanged+=(_,_)=>{if(!selecting&&!npcFilling&&scene.Fo4Npc!=null)ApplyNpcChoice();};
        UpdateNpcControls();
    }
    // After the records load: the list, and the chosen NPC found again by key.
    void FillNpcList()
    {
        npcFilling=true;
        try{
            var watch=Stopwatch.StartNew();
            var entries=scene.NpcLooks?.Entries()??[];
            npcPicker.Items.Clear();npcPicker.Items.Add(NpcNone);npcPicker.Items.AddRange(entries.Cast<object>().ToArray());
            var kept=npcKey==null?null:entries.FirstOrDefault(e=>e.Record.Key.Equals(npcKey,StringComparison.OrdinalIgnoreCase));
            if(npcKey!=null&&kept==null){assets.Diagnostics.Add("Selected NPC "+npcKey+" is no longer loaded; the generic actor is shown.");npcKey=null;}
            npcPicker.SelectedItem=kept??(object)NpcNone;
            try{scene.ChooseFo4Npc(kept?.Record,NpcOptions());}catch(Exception ex){assets.Diagnostics.Add("NPC "+npcKey+" could not be resolved: "+ex.Message);scene.ChooseFo4Npc(null);npcKey=null;npcPicker.SelectedIndex=0;}
            Timings["npcListMs"]=watch.Elapsed.TotalMilliseconds;
            UpdateNpcControls();
        }finally{npcFilling=false;}
    }
    // Picks the NPC (or none), sets race and sex to the NPC's and rebuilds.
    void ApplyNpcChoice()
    {
        var entry=npcPicker.SelectedItem as Fo4NpcEntry;
        bool wait=UseWaitCursor;UseWaitCursor=true;string before=status.Text;
        if(entry!=null){status.Text=$"Building {entry.EditorId}…";status.Refresh();}
        try{
            var look=scene.ChooseFo4Npc(entry?.Record,NpcOptions());npcKey=entry?.Record.Key;
            if(look!=null&&records.All.GetValueOrDefault(look.RaceKey) is {} race){
                bool was=selecting;selecting=true;
                try{if(races.Items.Contains(race))races.SelectedItem=race;sex.SelectedIndex=look.Female?1:0;}finally{selecting=was;}
            }
        }catch(Exception ex){
            scene.ChooseFo4Npc(null);npcKey=null;assets.Diagnostics.Add($"NPC {entry?.EditorId} could not be resolved: {ex.Message}");
            npcFilling=true;try{npcPicker.SelectedIndex=0;}finally{npcFilling=false;}
        }finally{UseWaitCursor=wait;status.Text=before;}
        UpdateNpcControls();
        RebuildScene();
        UpdateNpcControls();
    }
    // What an NPC fixes is locked while one is chosen: race, sex and the skin tone.
    void UpdateNpcControls()
    {
        bool chosen=scene.Fo4Npc!=null;
        races.Enabled=sex.Enabled=!chosen;if(skinSwatch.Parent!=null)skinSwatch.Parent.Enabled=!chosen;
        npcHead.Enabled=npcOutfit.Enabled=chosen;
        if(npcNote==null)return;
        var report=scene.Fo4NpcReport;var look=scene.Fo4NpcLook;
        npcNote.Text=!chosen||look==null?"(none) draws the generic actor of the race and sex below."
            :report is {Applied:true}?$"Head: {report.FaceRoute}. In game: {look.Baked.GameRoute}, because {look.Baked.EligibleReason}."+(report.Missing.Count>0?$" {report.Missing.Count} thing(s) missing, listed in Diagnostics.":"")
            :report!=null?string.Join(" ",report.Notes.Concat(report.Missing).Take(2))
            :$"{look.EditorId}: {look.Race}, {(look.Female?"female":"male")}.";
    }
    // From a session or scene: the NPC by record key, the head choice and the outfit tick. Called with the controls
    // quiet; the caller rebuilds.
    void ApplyNpcSettings(string? key,int face,bool outfit)
    {
        npcFilling=true;
        try{
            npcHead.SelectedIndex=Math.Clamp(face,0,2);npcOutfit.Checked=outfit;npcKey=null;
            var entry=key==null?null:npcPicker.Items.OfType<Fo4NpcEntry>().FirstOrDefault(e=>e.Record.Key.Equals(key,StringComparison.OrdinalIgnoreCase));
            if(key!=null&&entry==null)assets.Diagnostics.Add("Scene NPC unavailable: "+key);
            npcPicker.SelectedItem=entry??(object)NpcNone;
            try{var look=scene.ChooseFo4Npc(entry?.Record,NpcOptions());npcKey=entry?.Record.Key;if(look!=null)sex.SelectedIndex=look.Female?1:0;if(look!=null&&records.All.GetValueOrDefault(look.RaceKey) is {} race&&races.Items.Contains(race))races.SelectedItem=race;}
            catch(Exception ex){assets.Diagnostics.Add("Scene NPC "+key+" could not be resolved: "+ex.Message);scene.ChooseFo4Npc(null);npcPicker.SelectedIndex=0;}
            UpdateNpcControls();
        }finally{npcFilling=false;}
    }
    void ResetNpc()
    {
        npcFilling=true;
        try{npcKey=null;scene.ChooseFo4Npc(null);npcPicker.Items.Clear();npcPicker.Items.Add(NpcNone);npcPicker.SelectedIndex=0;npcHead.SelectedIndex=0;npcOutfit.Checked=false;UpdateNpcControls();}
        finally{npcFilling=false;}
    }

    // The NPC step of --fo4-ui-smoke: pick an NPC through the picker, check what it locks and reports, change the head
    // and outfit choices, save a scene, go back to (none), load the scene, and leave the window as it was found.
    async Task NpcSmokeStep(Action<bool,string> check,Func<string,bool,Task<Dictionary<string,object?>>> step,Func<Task> settle,Dictionary<string,object?> result,string output,string? wanted)
    {
        var info=new Dictionary<string,object?>();result["npc"]=info;
        try{
            sideTabs!.SelectedIndex=1;
            var entries=npcPicker.Items.OfType<Fo4NpcEntry>().ToList();
            info["listed"]=entries.Count;info["listMs"]=Timings.GetValueOrDefault("npcListMs");
            check(entries.Count>0&&Equals(npcPicker.Items[0],NpcNone)&&Equals(npcPicker.SelectedItem,NpcNone),$"The NPC picker lists {entries.Count:N0} NPCs after (none), which is selected");
            var entry=entries.FirstOrDefault(e=>e.EditorId.Equals(wanted??"CompanionPiper",StringComparison.OrdinalIgnoreCase))??entries.FirstOrDefault(e=>e.Unique&&e.Race=="HumanRace"&&!e.UsesTemplate)??entries.FirstOrDefault();
            if(entry==null)return;
            void Head(){
                viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(25,8);scene.Frame();
                if(scene.BoneWorld("HEAD") is {} head)viewport.camera.FocusPosition=new OpenTK.Mathematics.Vector3(head.M41,head.M42,head.M43+4);
                viewport.camera.distance=70;viewport.camera.Optimaldistance=70;viewport.UpdateProjection(true);
            }
            // The pictures want the third person body; the view the run had comes back at the end.
            int view=bodyView.SelectedIndex;bodyView.SelectedIndex=0;await settle();
            var watch=Stopwatch.StartNew();
            npcPicker.SelectedItem=entry;await settle();
            info["editorId"]=entry.EditorId;info["pickMs"]=Math.Round(watch.Elapsed.TotalMilliseconds);
            var look=scene.Fo4NpcLook;var report=scene.Fo4NpcReport;
            check(scene.Fo4Npc?.Key==entry.Record.Key&&report is {Applied:true},$"Picking {entry.EditorId} draws that NPC: head {report?.FaceRoute}");
            check(look!=null&&!races.Enabled&&!sex.Enabled&&(races.SelectedItem as GameRecord)?.Key==look.RaceKey&&sex.SelectedIndex==(look.Female?1:0)&&skinSwatch.Parent is {Enabled:false},"The race, sex and skin tone controls show the NPC's and are locked");
            check(diagnostics.Text.Contains("NPC "+entry.EditorId),"The look report is in Diagnostics");
            info["report"]=report?.Lines().ToArray();info["note"]=npcNote?.Text;
            Head();await step("18-npc",true);
            npcOutfit.Checked=true;await settle();
            report=scene.Fo4NpcReport;
            check(report!=null&&(look?.Outfit==null||report.OutfitWorn.Count>0||report.Missing.Count>0||report.Notes.Any(n=>n.Contains("outfit"))),$"The outfit tick wears {(report?.OutfitWorn.Count>0?string.Join(", ",report.OutfitWorn):"nothing (the NPC has no outfit piece to wear)")}");
            info["outfit"]=report?.OutfitWorn;
            viewport.camera=new OrbitCamera{MaxDistance=100000};viewport.camera.Rotate(25,20);scene.Frame();viewport.UpdateProjection(true);
            await step("19-npc-outfit",false);
            npcHead.SelectedIndex=2;await settle();
            report=scene.Fo4NpcReport;
            check(report!=null&&report.FaceRoute.StartsWith("built from the record",StringComparison.Ordinal),"The head choice \"built from the record\" builds the head from the record: "+report?.FaceRoute);
            info["missing"]=report?.Missing;info["headBuiltFromRecord"]=report?.Applied_;
            Head();await step("20-npc-head-from-record",false);
            string path=Path.Combine(output,"smoke-npc.fo4scene.json");WriteScene(path);
            npcPicker.SelectedItem=NpcNone;await settle();
            check(scene.Fo4Npc==null&&scene.Fo4NpcReport==null&&races.Enabled&&sex.Enabled&&skinSwatch.Parent is {Enabled:true},"(none) goes back to the generic actor and unlocks race, sex and skin tone");
            await RestoreFile(path);await settle();
            sideTabs.SelectedIndex=1;
            check(scene.Fo4Npc?.Key==entry.Record.Key&&(npcPicker.SelectedItem as Fo4NpcEntry)?.Record.Key==entry.Record.Key&&npcOutfit.Checked&&npcHead.SelectedIndex==2&&scene.Fo4NpcReport is {Applied:true},"A scene saved with an NPC loads back with the NPC, the head choice and the outfit tick");
            Head();await step("21-npc-scene-loaded",true);
            // As found: no NPC, default choices.
            npcHead.SelectedIndex=0;npcOutfit.Checked=false;npcPicker.SelectedItem=NpcNone;bodyView.SelectedIndex=view;await settle();
            check(scene.Fo4Npc==null&&races.Enabled&&bodyView.SelectedIndex==view,"The NPC step leaves the window with no NPC chosen and the view it had");
        }catch(Exception ex){check(false,"The NPC step failed: "+ex.Message);info["error"]=ex.ToString();}
    }
}
