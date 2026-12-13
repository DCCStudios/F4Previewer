# Game lighting

The **Lighting** tab on the right lights the scene the way Fallout 4 does for a weather at an hour of the day. It replaces the studio rig (toolbar, **Lighting…**) while it is on. Your studio rig is not changed and comes back when you turn game lighting off.

## Shadowing (both lightings)

Two checkboxes at the top of the tab, both on by default. They work under the studio rig and under game lighting.

- **Ambient occlusion**: darkens creases and the places where surfaces meet (a collar against the neck, a strap on a sleeve, fingers in a fist), where indirect light would not reach.
- **Contact shadows**: short shadows cast toward the key light or the sun, for small gaps the shadow map is too coarse to hold.

This is the previewer's own screen-space pass, not a copy of the game's. It runs on the solid scene before glass, effects and particles, so those are not darkened. Both terms darken the finished colour, so occlusion also dims direct light a little and a contact shadow also dims ambient.

## Controls

- **Game lighting**: on or off.
- **Weather**: every WTHR record of the loaded plugins. The last plugin to change a weather wins, as in the game.
- **Hour**: 0:00 to 24:00 in quarter hours.
- **Character faces**: the compass direction the character looks toward. The sun is fixed to the world, as in the game, so turning the character is how you bring another side of a weapon or body into the sun.
- **Exposure**: estimated from the light by default. Untick the box to set it yourself inside the imagespace's range.
- **Colour table (LUT)**: applies the imagespace's colour grading texture.
- **Character rim light**: the game's character lighting pass (console command `cl`), on by default as in the game.
- **Resolved values**: the numbers in use (colour sets and their weights, sun direction and colour, ambient, imagespace values, colour tables).

The choices are saved with the session and with a scene.

## What it reproduces

All of this is read from the game's compiled shaders and from the 1.10.163 executable. None of it has been compared with the running game yet.

- **Hour to colour set.** A weather has 8 colour sets. Night holds until sunrise begin minus half an hour and from sunset end plus half an hour (4:30 and 21:30 with the vanilla climate). Sunrise and sunset each run through an early, a middle and a late set in four equal steps. Two sets are mixed at most.
- **Sun colour.** The weather's sunlight colour, mixed in CIE Lab like the game does, raised to 2.2, times the imagespace's sunlight scale.
- **Sun direction.** East to west on the game's tent shaped path, highest at 13:00, and the same light again over the night, highest at 1:00. The light never comes from lower than 27.6 degrees, which is the game's shadow angle limit.
- **Ambient.** The weather's six directional ambient colours as the matrix the game's sun shader uses. The sixth colour lights upward faces.
- **Character rim light.** The game adds a rim in the colour of the ambient to actors, from the upper left and upper right of the screen. Its strength grows with the scene's brightness; rim strength is the game's default 0.02. It is the bluish edge glow characters have outdoors. That first-person weapons receive it too is assumed.
- **Tone curve.** Exposure, the filmic curve with the imagespace's E value and white at 11.2, then saturation, tint, contrast and brightness, then the gamma step and the 16 cell colour table.
- **Reflections.** Opaque materials reflect their own environment cube with the game's composite formula. This applies under the studio rig too.

## What it cannot reproduce

- **Shade is dark by the game's own numbers.** Under a clear midday sky the sun reaches the shader about 20 times stronger than the ambient on a side face. The tone curve brings that to roughly a third on screen for mid-toned materials, but dark steel seen from its shaded side stays dark. Use **Character faces** or the hour to put the sun on it.
- **Exposure is an estimate.** The game measures the average brightness of the whole frame and adapts over time. Here the average is that of a grey ground under the same light. In daylight the result sits at the imagespace's minimum, at night at its maximum, which is where the game usually ends up.
- **No bloom.**
- **No world.** Shadows from buildings, light bounced from the surroundings, point lights, fog and wetness are absent.
- **Blended materials** are tonemapped one by one. The game blends them into the frame first and tonemaps the result, so glass and effects can differ slightly.
- **Interiors.** Only weathers are offered. Cell lighting templates are not read.
- **INI changes** to the sun path settings (`fSunXExtreme`, `fSunYExtreme`, `fSunShadowMinAngle`, `fSunAlphaTransTime`, `fDaytimeColorExtension`) are not read; the defaults are used.
- **Particles and the floor** take the sun and ambient, and the floor takes the tone curve, but particles are not tonemapped.

## Headless

`--fo4-character-smoke` accepts `weather=<EditorID>`, `hour=<0 to 24>`, `exposure=<value>`, `lut=0`, `facing=<degrees from north>` and `charlight=0`. `ao=0` and `contact=0` turn the shadowing passes off. `weather=?` lists the weathers. See [Command line](command-line.md).
