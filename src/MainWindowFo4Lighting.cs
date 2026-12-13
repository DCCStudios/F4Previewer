namespace FO4Preview;

// The Lighting tab: game lighting from a weather of the load order at an hour of the day, in place of the studio rig.
public sealed partial class MainWindow
{
    readonly CheckBox gameLighting=new(){Text="Game lighting (weather, hour, imagespace)",AutoSize=true};
    readonly ComboBox weatherPick=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=310};
    readonly TrackBar hourBar=new(){Minimum=0,Maximum=96,Value=48,TickFrequency=12,SmallChange=1,LargeChange=4,Width=310,AutoSize=false,Height=32};
    readonly Label hourLabel=new(){AutoSize=true,Text="Hour 12:00"};
    readonly TrackBar facingBar=new(){Minimum=0,Maximum=72,Value=0,TickFrequency=9,SmallChange=1,LargeChange=9,Width=310,AutoSize=false,Height=32};
    readonly Label facingLabel=new(){AutoSize=true,Text="Character faces north"};
    readonly CheckBox autoExposure=new(){Text="Exposure estimated from the light",Checked=true,AutoSize=true};
    readonly TrackBar exposureBar=new(){Minimum=0,Maximum=100,Value=0,TickFrequency=10,Width=310,AutoSize=false,Height=32,Enabled=false};
    readonly Label exposureLabel=new(){AutoSize=true,Text="Exposure"};
    readonly CheckBox gameLut=new(){Text="Colour table (LUT) of the imagespace",Checked=true,AutoSize=true};
    readonly CheckBox characterLight=new(){Text="Character rim light (the game's cl)",Checked=true,AutoSize=true};
    readonly CheckBox ambientOcclusion=new(){Text="Ambient occlusion (shadowing of indirect light)",Checked=true,AutoSize=true};
    readonly CheckBox contactShadows=new(){Text="Contact shadows (short shadows toward the key light)",Checked=true,AutoSize=true};
    readonly Label gameLightNote=new(){AutoSize=true,MaximumSize=new Size(330,0)};
    List<Fo4Weather> weatherList=[];
    Fo4GameLight? gameLight;

    void BuildLightingControls(FlowLayoutPanel stack,Action<string,Control> labelled,Func<string,Label> note)
    {
        labelled("SHADOWING · both lightings",ambientOcclusion);stack.Controls.Add(contactShadows);
        stack.Controls.Add(note("The previewer's own screen-space pass, not the game's. It darkens creases, places where surfaces meet, and small gaps the shadow map misses."));
        void Shadowing(){scene.ScreenShadows.AmbientOcclusion=ambientOcclusion.Checked;scene.ScreenShadows.ContactShadows=contactShadows.Checked;viewport.InvalidateRender();if(!busy&&!selecting)SaveSession();}
        ambientOcclusion.CheckedChanged+=(_,_)=>Shadowing();contactShadows.CheckedChanged+=(_,_)=>Shadowing();
        labelled("GAME LIGHTING",gameLighting);
        stack.Controls.Add(note("Lights and tonemaps the Fallout 4 materials the way the game's shaders do: one sun or moon, the weather's directional ambient, and the imagespace's tone curve and colour table. Off, the studio rig under Lighting… is used."));
        labelled("WEATHER",weatherPick);
        stack.Controls.Add(hourLabel);stack.Controls.Add(hourBar);
        stack.Controls.Add(facingLabel);stack.Controls.Add(facingBar);
        stack.Controls.Add(note("The sun is fixed to the world, as in the game. Turn the character to bring another side into the sun."));
        labelled("EXPOSURE",autoExposure);stack.Controls.Add(exposureLabel);stack.Controls.Add(exposureBar);
        stack.Controls.Add(gameLut);stack.Controls.Add(characterLight);
        labelled("RESOLVED VALUES",gameLightNote);
        void Changed(){if(busy||selecting)return;ApplyGameLighting();SaveSession();}
        gameLighting.CheckedChanged+=(_,_)=>Changed();weatherPick.SelectedIndexChanged+=(_,_)=>Changed();gameLut.CheckedChanged+=(_,_)=>Changed();characterLight.CheckedChanged+=(_,_)=>Changed();
        hourBar.ValueChanged+=(_,_)=>{hourLabel.Text=$"Hour {hourBar.Value/4}:{hourBar.Value%4*15:00}";Changed();};
        facingBar.ValueChanged+=(_,_)=>{facingLabel.Text=FacingText();Changed();};
        autoExposure.CheckedChanged+=(_,_)=>{exposureBar.Enabled=!autoExposure.Checked;Changed();};
        exposureBar.ValueChanged+=(_,_)=>Changed();
    }

    // The weathers of the loaded records. Keeps the chosen one by EditorID across a reload.
    void FillWeathers()
    {
        string? kept=(weatherPick.SelectedItem as Fo4Weather)?.EditorId;
        weatherList=Fo4GameLighting.Weathers(records);
        weatherPick.Items.Clear();weatherPick.Items.AddRange(weatherList.Cast<object>().ToArray());
        SelectWeather(kept);
    }
    void SelectWeather(string? editorId)
    {
        var pick=weatherList.FirstOrDefault(w=>w.EditorId.Equals(editorId,StringComparison.OrdinalIgnoreCase))??weatherList.FirstOrDefault(w=>w.EditorId.Equals("CommonwealthClear",StringComparison.OrdinalIgnoreCase))??weatherList.FirstOrDefault();
        if(pick!=null)weatherPick.SelectedItem=pick;
    }
    string FacingText(){int degrees=facingBar.Value*5%360;string[] names=["north","north-east","east","south-east","south","south-west","west","north-west"];return $"Character faces {names[(int)Math.Round(degrees/45.0)%8]} ({degrees}°)";}
    double? ChosenExposure(Fo4GameLight automatic)
    {
        if(autoExposure.Checked)return null;
        float low=Math.Min(automatic.Image.ExposureMin,automatic.Image.ExposureMax),high=Math.Max(automatic.Image.ExposureMin,automatic.Image.ExposureMax);
        return low+(high-low)*exposureBar.Value/100.0;
    }

    // Resolves the tab's choices and hands them to the engine; off or without a weather, the studio rig lights the scene.
    void ApplyGameLighting()
    {
        if(!gameLighting.Checked||weatherPick.SelectedItem is not Fo4Weather weather){
            gameLight=null;Fo4GameLighting.Apply(null);gameLightNote.Text=gameLighting.Checked?"No weather is loaded.":"Off: the studio rig lights the scene.";
            exposureLabel.Text="Exposure";viewport.InvalidateRender();return;
        }
        try{
            double hour=hourBar.Value/4.0;
            var automatic=Fo4GameLighting.Resolve(weather,hour,null,false,null);
            gameLight=Fo4GameLighting.Resolve(weather,hour,ChosenExposure(automatic),gameLut.Checked,assets,facingBar.Value*5,characterLight.Checked);
            Fo4GameLighting.Apply(gameLight);
            exposureLabel.Text=FormattableString.Invariant($"Exposure {gameLight.Exposure:0.##} (imagespace range {Math.Min(gameLight.Image.ExposureMin,gameLight.Image.ExposureMax):0.##} to {Math.Max(gameLight.Image.ExposureMin,gameLight.Image.ExposureMax):0.##})");
            gameLightNote.Text=string.Join("\n",gameLight.Lines);
        }catch(Exception ex){gameLight=null;Fo4GameLighting.Apply(null);gameLightNote.Text="Game lighting failed: "+ex.Message;}
        viewport.InvalidateRender();
    }

    void RestoreGameLighting(bool on,string? weather,double hour,double exposure,bool lut,double facing,bool rim)
    {
        SelectWeather(weather);
        hourBar.Value=(int)Math.Clamp(Math.Round((double.IsFinite(hour)?hour:12)*4),0,96);
        autoExposure.Checked=!(exposure>=0);exposureBar.Enabled=!autoExposure.Checked;exposureBar.Value=(int)Math.Clamp(Math.Round(exposure>=0?exposure:0),0,100);
        facingBar.Value=(int)Math.Clamp(Math.Round((double.IsFinite(facing)?facing:0)/5),0,72);facingLabel.Text=FacingText();
        characterLight.Checked=rim;gameLut.Checked=lut;gameLighting.Checked=on;
    }
}
