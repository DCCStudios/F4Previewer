# Command line

[Back to the README](../README.md)

The exe takes switches for scripted runs. Most exist to test the program itself. The first few below are useful to anyone.

## Background mode

Every run started with one of the tool or test switches on this page works in the background without being asked: off-screen, out of the taskbar and never as the foreground window. A script therefore cannot take the keyboard from whoever is using the machine. It renders with the same code as a normal run.

- `--background`, or the environment variable `FO4_PREVIEW_BACKGROUND=1`, asks for the same thing explicitly. Older scripts that pass it keep working.
- A background run refuses every activation of its own windows. OpenTK's GL window becomes a child window before OpenTK parents it into the form; the old order (parent first, child style after) activated it. The run also holds the system foreground lock for that fraction of a second. Before 2026-11-03 every background start took the foreground for about two seconds, pulling focus from a running game. Each run appends one line to `%TEMP%\sse-previewer-focus-guard.log`.
- `--show` keeps a tool run on screen, for watching what a check does.
- A background run never shows a dialog. A scene that references a missing file or folder skips that reference, as **No** would, and the run writes a line naming it to standard error and `previewer.log`.
- `--no-activate`, or `FO4_PREVIEW_NO_ACTIVATE=1`, is for a normal start. The window opens on screen as usual but leaves the focus where it was, for example `"FO4 Animation Previewer.exe" --no-activate --data <Data folder>`.

`--data <folder>` mounts a Data folder at start.

`scripts\test-focus.ps1` checks all of this without disturbing the desktop in use: it starts the exe on a separate hidden desktop and reads the log the previewer writes when `FO4_PREVIEW_FOCUS_LOG=<file>` is set, which records when the window is shown and every time it is activated.

## Reading clips from a script

```
"FO4 Animation Previewer.exe" --background --dump-annotations <clip.hkx> [more clips]
```

Writes each clip's duration and annotations, with times and track numbers, to `annotations.txt` beside the exe.

```
"FO4 Animation Previewer.exe" --background --track-bone <bone> <reference bone> <clip.hkx> [more clips]
```

Writes `track-bone.txt` beside the exe, a log of how a bone moves relative to another across each clip. It takes the skeleton from your last session, so run the previewer once and mount your data first, or point the `FO4_PREVIEW_SESSION_FILE` environment variable at a session file. It answers questions such as "is `WEAPON` animated separately from the right hand in this export".

```
"FO4 Animation Previewer.exe" --playback-probe <clip path suffix> [seconds]
```

Loads your last session, plays one clip for a few seconds (4 by default) the way the window does, and writes `playback-probe\playback-probe.txt` beside the exe: the race and skeleton the clip bound to, frames per second, the gaps between presented frames, scene draw time and the cost of each part of a playback tick. A capture of the last frame goes to `after.png`. If no clip path ends with the suffix, `clips.txt` lists every clip path. Use it when playback feels slow or a clip binds to the wrong skeleton.

## View captures

This tool comes from the Skyrim version of the program and has not been tested on Fallout 4 data. The text below describes it as written for Skyrim.

```
"FO4 Animation Previewer.exe" --view-capture <data folder> <out.png> <nif or manifest.json> [eye=x,y,z] [yaw=deg] [pitch=deg] [fov=deg] [size=WxH] [colors=<shapes.png>] [timeout=s]
```

Renders a NIF, or several placed NIFs, from a camera standing at a point, in the game's units and axes, so materials can be checked from where a player would stand. It mounts the data folder, turns on the engine's PBR path for meshes that carry True PBR flags, and writes the PNG only after every texture has loaded.

- `eye` is the camera position in game units, Z up. Default `0,0,0`.
- `yaw` is the game's angle z in degrees: 0 looks north (+Y), 90 east (+X). Default 0.
- `pitch` is the game's angle x in degrees: positive looks down. Default 0, limited to ±89.
- `fov` is the horizontal field of view in degrees. Default 75.
- `size` is the image size. Default `1600x900`.
- `colors=<path>` also writes a second PNG with every shape in a flat colour of its own, for finding seams and which shape a surface belongs to. Alpha-tested cut-outs stay cut out.
- `timeout` is how long to wait for textures, in seconds. Default 300.
- `maxtex` is the largest texture size uploaded, in pixels; larger textures use their first mip level that fits. Default 1024, `0` for full size. The graphics driver keeps a copy of every texture in system memory, and a level's textures add up to tens of GB at full size: one grasslands tile with 1,535 textures used 13.4 GB at 2048 and 9.1 GB at 1024.
- `maxmem` is how many GB of memory the run may use. Past it, the run stops with FAIL instead of exhausting the machine. Default 16, `0` for no limit.
- `static=0` turns off static geometry mode, below. Default 1.
- `time=<seconds>` is the moment the still is taken, for looping controllers such as waterfalls and for the water's wave scroll. Default 0.
- `weather=<WTHR EditorID>` draws that weather's sky, fog and light in place of the viewer's background and light rig. See the weather section below.
- `hour=<0-24>` is the time of day for `weather=`. Default 12.
- `climate=<CLMT EditorID>` supplies the sunrise and sunset times for `hour=`. Default: SkyrimClimate's, sunrise 5:30 to 10:00 and sunset 16:00 to 20:30.
- `fog=0`, `skystatics=0` and `weatherlight=0` leave out the weather's fog, its sky statics, or its light (the viewer's rig is used).
- `base=<Data folder>` reads the `.ba2` archives in that folder underneath the mounted data folder, so NIFs that use vanilla textures (effect shaders such as `textures\effects\FXfluidTile01.dds`) draw as they do in game. A file in the mounted folder always wins over the same path in an archive. The folder needs the `Skyrim - Textures*.bsa` archives; some modlists' Stock Game folders leave them out.

Water surfaces (shapes with a `BSWaterShaderProperty`, such as `meshes\Water\Water2048.nif`) draw with Skyrim's water shader, rebuilt from the vanilla paths of Community Shaders' `Water.hlsl`. The look comes from the water type (WATR record):

- three noise normal layers scrolling with the type's wind direction and speed, at its UV scales and amplitudes
- fresnel, and a reflection traced against the drawn scene in screen space over the type's reflection colour
- refraction of what lies under the surface, tinted from the shallow to the deep colour with depth and fogged over the type's fog distances, so shallow water shows its bed
- the sun highlight, from the previewer's key light
- river flowmaps, when the type enables them and the manifest names a flowmap folder
- the NIF's own flags: depth, reflections, refractions, mesh UVs for the normals, and vertex alpha as depth (puddles and stream edges)

What differs from the game: the reflection only shows what is on screen (the game renders a mirrored sky and world), the sun is the previewer's key light rather than the weather's, and there is no distance fog, underwater view, rain or wading ripples. Wave and flow speeds use estimated time scales.

Water types are read from the plugins in the `base=` folder (Skyrim.esm, Update.esm and the DLC masters), then from the mounted folder; a later plugin replaces an earlier one's record with the same EditorID. A manifest placement names its type with `"water": "<EditorID>"`. Without one, or when the name is not found, `DefaultWater` is used and a scene line says so.

Waterfalls are lit meshes and effect meshes (the `FXWaterfall` kit) and draw through the normal paths. The water pass runs after opaque geometry and before blended effects, so foam and spray stay on top of the water.

`Water2048.nif` is 2048 units square and centred on its origin, so cell water at height `z` is a placement at the cell's centre with `"scale": 2`.

Shapes with no shader property are left out, as Skyrim draws none (a waterfall's `CurrentPlane` shapes, for example), and so are shapes named `EditorMarker`, the Creation Kit's placement box. The `.txt` file counts both.

With `weather=`, the capture reads the weather (WTHR) and climate (CLMT) records from the `base=` folder's plugins, then the mounted folder's, the same way as water types: a later plugin's record with the same EditorID wins. At `hour=` it blends the weather's four colour sets: night until sunrise begins, then night into sunrise and sunrise into day across the sunrise window, day until sunset begins, then day into sunset and sunset into night. It then draws:

- the sky: a gradient from the weather's lower-sky colour below the horizon, through its horizon colour, to its upper-sky colour overhead
- the sky statics the weather lists (TNAM), resolved through each plugin's master list to their STAT models, centred on the eye and tinted by the weather's sky-statics colour. Single-sided shapes lose their back faces as in game (front is counter-clockwise; SLSF2 Double_Sided draws both), and the `.txt` file gives each shape's count of triangles facing the eye. A single-sided static with none facing fails the capture, since the game would show nothing. Nothing writes over geometry: every mesh draws in front of them whatever the dome's size, and their textures load at full size, not capped by `maxtex`.
- distance fog over the opaque scene, with the game's formula: factor = min(max, pow(saturate((distance - near) / (far - near)), power)), from the fog-near colour to the fog-far colour by that factor, using the day or night fog distances as the hour blends them. Sky pixels are not fogged.
- the weather's light in place of the viewer's rig: its sunlight colour as the key light, from the sun's position by day and the moon's by night, with no fill or back light, and its directional ambient (DALC) up and down colours as the sky and ground ambient. The rig is put back when the capture ends.

What differs from the game:

- The gradient's shape is an estimate: the game draws a sky dome mesh with these colours.
- The sun's path (east, through south at up to 65 degrees, to west) and the moon's are estimates. The light never drops below 15 degrees, so it still casts shadows.
- There are no cloud layers, sun or moon discs, stars, aurora or precipitation.
- Water and blended meshes are not fogged.
- The weather's imagespaces are not applied. Weathers that rely on them, as Obsidian Weathers does, read darker and flatter than in game. `weatherlight=0` keeps the viewer's rig for checking materials under the weather's sky.
- Vanilla weathers list distant cloud meshes as sky statics. Their in-game placement is not reproduced: centred on the eye they surround the camera, so pass `skystatics=0` for those.

A weather or climate that is not found stops the capture. A sky static that does not resolve to a model, or whose model or texture is missing, fails it after the PNG is written, with each one listed under "sky failures".

The run fails when an effect shader's base or palette texture did not load. Without them an effect shader draws its base colour as an opaque sheet. The `.txt` file lists each missing texture under "effect-shader textures that did not load", and the FAIL line names `base=` when it was not given.

Static geometry mode is how a view capture fits a large level in memory. Unskinned meshes are loaded 256 shapes at a time: each chunk is decoded, uploaded to the GPU with packed normals and colours, and then its CPU-side copies (the engine's vertex arrays and the NIF's own vertex list) are dropped before the next chunk. Textures load in batches of 32, and the memory they leave behind is collected as they go. On the grasslands level, 26 baked tiles (57 million vertices, 1,535 textures each) went from over 60 GB to a 20 GB peak at `maxtex=1024`. The image matches a normal load except for packed normals, which moved some pixels by up to 3 levels of 255.

The third argument is a NIF path under the data folder, drawn at the origin, or a JSON manifest that places several:

```json
{ "meshes": [ { "nif": "meshes\\level\\rock.nif", "position": [x, y, z], "angles": [x, y, z], "scale": 1 } ] }
```

For water, a placement may add `"water": "RiverWaterFlow"`, and the manifest may add `"flowmaps": "skyrim.esm"`: the folder under `textures\water` with the worldspace's per-cell flowmaps (`flow.<x>.<y>.dds`).

`angles` are a reference's rotation angles in radians, applied as NiMatrix3::SetEulerAnglesXYZ does (world = Rx Ry Rz local), the same values a placed reference stores. `<out>.txt` beside the PNG records the camera, the shape count, the texture cap and peak memory, any shape whose diffuse texture did not load, the water drawn (surface count, the types used and the plugins they came from, NIF water flags, flowmaps and the surfaces' extent), with `weather=` the weather, climate, hour and colour-set mix, the sky and fog colours (0-255), the fog distances, the light and each sky static with its model, and the scene's diagnostics. The exit code is 0 only for a complete render, 1 when anything failed, and 2 for too few arguments. A failed run writes no PNG, except when the failure is a missing effect-shader texture or sky static: that PNG is written so the gap can be seen.

## Capturing an effect NIF

This tool comes from the Skyrim version of the program and has not been tested on Fallout 4 data. The text below describes it as written for Skyrim.

```
"FO4 Animation Previewer.exe" --background --effect-capture <output folder> <nif> <nif> <Data folder>
```

Renders two effect NIFs (the same file twice is fine) with the textures in the Data folder, and writes `original_sample.png`, `original_wrapped.png`, `corrected_sample.png`, `corrected_wrapped.png` and `validation.txt` to the output folder. It exits with code 1 when an effect shows nothing or its clock does not loop, and with code 3 when the NIF or its textures were still loading when a frame was due (nothing is saved for that frame, so the caller can retry). Before each image it waits until the engine has uploaded every texture, up to `FO4_PREVIEW_EFFECT_CAPTURE_READY_TIMEOUT` seconds (default 180), so several captures can run at once without saving the "Loading..." card. Other tools use it to build preview sheets. For a run of frames, use `--effect-frames` (below).

Environment variables set the shot: `FO4_PREVIEW_EFFECT_CAPTURE_TIME` (seconds into the effect, default 0.934), `FO4_PREVIEW_EFFECT_CAPTURE_DISTANCE` (camera distance, default 350), `FO4_PREVIEW_EFFECT_CAPTURE_FOCUS_ORIGIN=1` (aim at the point 100 units above the origin) and `FO4_PREVIEW_EFFECT_CAPTURE_AUTOMOUNT=1` (mount the folder above the NIF's `meshes` folder in place of the Data argument). More settings, all `FO4_PREVIEW_EFFECT_CAPTURE_` plus:

- `PBR=1` draws True PBR shapes with the Community Shaders response (below). Without it they draw as the vanilla shader reads their slots.
- `BUDGET=<particles>` sets the preview particle budget (the capture does not read the session file, so it is otherwise the default).
- `BASE=<Data folder>` reads that folder's `.ba2` archives underneath the mounted folder, as `base=` does for view captures.
- `ENVMAP=<cubemap game path>` is what True PBR surfaces reflect, for example `textures\cubemaps\quicksky_e.dds` (a vanilla cubemap needs `BASE`). `ENV_INTENSITY` scales it. Without it they reflect the ambient sky and ground colours.
- `BACKGROUND=<colour name>` paints a flat background, for example `MidnightBlue`. Any .NET colour name works.
- `YAW` and `PITCH` turn the orbit camera, in degrees (default 45 and 65).
- `EXTRA=<nif>@<seconds>;<nif>@<seconds>` spawns more NIFs with the first, each at its own start offset, the way a spell spawns its impact, extra explosion and tell.
- `BLOOM=<strength>` adds a bloom to the saved images (0.5 to 1 is a useful range). It works on the 8-bit image, so light that clipped to white carries less energy than the game's HDR bloom gives it.

`validation.txt` lists each True PBR shape with the features it asks for (two-layer, interlayer parallax, coat values, subsurface colour and opacity) and its feature slots. A clock outside 0.1 to 60 s fails the capture. The live-loop check fails when a single NIF of 1 to 4 s stops at its end instead of coming round to the start, and otherwise logs a warning.

True PBR shapes draw what Community Shaders' True PBR draws, read from its source (`TruePBR.cpp`, `Lighting.hlsl`, `PBR.hlsli`):

- the base layer: GGX specular, roughness, metal, AO and specular level from the RMAOS map, the slot-2 emissive, and the indirect lobes
- two-layer coats (flags 2 bit 24): the coat lobe with its roughness and F0 over the inner layer, which it attenuates by its Fresnel; a coloured coat (bit 30) and a coat normal (bit 27, slot 6)
- interlayer parallax (bits 24 and 25): the view and the lights refract through the coat normal, and the inner layer's UVs move along the refracted ray over the slot-3 height map (CS parallax with its fixed scale and offset; a 32-step march in place of CS's adaptive step count)
- subsurface (bit 26, single layer): forward and back scatter from the subsurface colour and opacity, and its share of the ambient
- colour space as CS uses it with Linear Lighting off: CS uses PBR textures as stored and lights those gamma values, which this linear renderer reproduces by decoding the albedo, emissive and feature colours from sRGB. Textures that store linear values in a UNORM format therefore show dark here, as they do in that game.

Not drawn: fuzz, glint, hair, thin surfaces, dynamic cubemaps of the scene (`ENVMAP` stands in), screen-space reflections, and CS's wetness.

## Effect frame sequences and GIFs

This tool comes from the Skyrim version of the program and has not been tested on Fallout 4 data. The text below describes it as written for Skyrim.

```
"FO4 Animation Previewer.exe" --effect-frames <jobs file>
```

Renders effect NIFs as numbered frames (`f0000.png` and up), and optionally a looping GIF, from a JSON jobs file, in one process. The folder is mounted once for every job, without plugin records or the animation library. Frames are taken in time order, so the simulation steps forward from one frame to the next instead of starting over. Before the first frame of each job it waits until the NIF and all its textures are on the GPU; if a later frame finds a texture still loading, it waits and takes that frame again.

```json
{
  "Data": "C:/mods/My Spell Mod",
  "Background": "Black", "Pbr": true, "Budget": 8000,
  "Floor": false, "FarPlane": 40000,
  "Jobs": [
    {"Nif": "C:/mods/My Spell Mod/meshes/effects/MeteorStop.nif", "Out": "C:/shots/stop",
     "Start": 0, "Fps": 30, "Count": 90, "Distance": 3000, "FocusOrigin": true,
     "Width": 640, "Height": 360, "Gif": "C:/shots/stop.gif"}
  ]
}
```

Top-level settings apply to every job:

- `Data` is the folder to mount (default: the folder above the first NIF's `meshes` folder). `Base` adds a game Data folder's archives underneath it.
- `Pbr`, `Budget`, `Envmap` and `EnvIntensity` work as `PBR`, `BUDGET`, `ENVMAP` and `ENV_INTENSITY` do for `--effect-capture`.
- `Background` is a flat .NET colour name. Without it the viewer's pale cyan gradient shows, and additive effects add their colour onto it.
- `Floor` (default false) draws the grid floor, `FloorSize` sets its width in units (default 6144), and `FarPlane` keeps the far clip plane at least that far, for effects thousands of units across.
- `Window` sets the window size (`"1500x950"` by default); the viewport is part of it.
- `ReadyTimeout` (seconds, default 180) is how long a job waits for its NIF and textures.
- `Ffmpeg` is the ffmpeg to use for GIFs (else `FO4_PREVIEW_FFMPEG`, else `ffmpeg` on the path).

Each job:

- `Nif` (a file path) and `Out` (a folder; its old `f????.png` files are removed).
- `Times` (a list of clip times), or `Start`, `Fps` and `Count`. Frame files are numbered in the order given.
- `MaxClock` (default 60): the longest effect clock, in seconds, the job accepts. A clock outside 0.1 s to `MaxClock` fails the job, because it usually means a NIF's duration was misread. Raise it for a long sequence whose Extras run past 60 s.
- `Distance` (default 350), `Yaw` and `Pitch` (degrees), `Focus` (`[x, y, z]`) or `FocusOrigin` (the point 100 units above the origin).
- `Extra`: more NIFs spawned with the first, as `[{"Nif": "...", "Offset": 0.5}]`.
- `Bloom`, as for `--effect-capture`.
- `Width` and `Height`: the output size. The frame is cropped around its centre to that shape, then scaled. One alone keeps the viewport's shape.
- `Gif` and `GifFps` (default `Fps`, else 30): a looping GIF of the frames, encoded with palettegen `reserve_transparent=0`, paletteuse `diff_mode=none`, `-gifflags -transdiff`, and byte 12 of the file set to 0.

Each job writes `frames.txt` to its folder (its time, visible meshes and particles per frame, and any NIF diagnostics). The jobs file gets a `.log.txt` beside it with one line per job. The exit code is 0 when every job worked, 3 when a job timed out waiting for its NIF or textures (worth a retry), and 1 for any other failure.

## Recording frames for an animated picture

This tool comes from the Skyrim version of the program and has not been tested on Fallout 4 data. The text below describes it as written for Skyrim.

```
"FO4 Animation Previewer.exe" --background --frames-capture <scene file> <output folder> <seconds> [options]
```

Loads a saved scene, plays it in real time and writes `frame_0000.png` and up, with the real frame rate on the first line of `frames.txt`. Sounds are muted. Options include `fps=15`, `clip=<part of a clip path>`, `queue=<part>|<part>`, `skeleton`, `follow`, `window` (the whole window, not the viewport alone), `rotate=<dx>,<dy>`, `zoom=<steps>`, `size=<width>x<height>` (the window keeps its 1150x750 minimum), `camera=game|look` and `cameraevents` (the animated camera, below), `notrails` (no Precision blade trails, below), `sky=day` (a clear daylight gradient behind the scene: blue overhead, pale horizon, sand below, no fog) and `nogrid` (no grid floor, for this capture only). `restart` replays the clip from 0 once the warm-up is over, which a GIF of a whole clip wants. `frames.txt` notes the clip time at the first and last frame and warns when it never changed. Turn the frames into a GIF with a tool such as ffmpeg.

## Fallout 4 tools

These read a real installation and write a report beside the exe (or into `out=`). None of them needs the window to be used by hand.

| Switch | What it does |
|---|---|
| `--fo4-ui-smoke <MO2 instance, ModOrganizer.ini or Data folder> [out=<folder>] [weapon=<EditorID>] [clip=<file name>]` | Drives the window through its own handlers: opens the data, searches the library, picks the weapon, changes one attach point, runs Clips for this weapon, plays a third-person and a first-person reload, turns the first person camera on, moves the viewmodel FOV slider to 60, 80 and 100, saves a scene, resets and loads it back. Writes a picture of the window and of the viewport per step, `fo4-ui-smoke.json` (what every control showed, timings, how far each weapon part travels over the clip) and `fo4-ui-smoke.txt` (the checks). Exit code 1 when a check fails. |
| `--fo4-character-smoke <Data folder> [mod folder...] [name=value...]` | Builds an actor through the scene API without the window's controls and writes captures, a log and a JSON of counts. Options are listed below. |
| `--mount-probe <Data folder, ModOrganizer.ini or instance folder> [profile]` | Mounts the folder or the Mod Organizer 2 profile and reports folders, archives, path counts, clip counts and timings. |
| `--weapon-anims <Data folder or ModOrganizer.ini> [profile]` | For the loaded weapons, lists the animation folders the game searches for each and checks the reverse lookup from a clip to its weapons. |
| `--sound-probe <Data folder or ModOrganizer.ini> [profile]` | Resolves every `SoundPlay.` annotation of the mounted clips to sound descriptors and files, and counts what cannot play. |
| `--fo4-paired-smoke <Data folder> lead=<hkx> partner=<hkx> times=0,0.5,... out=<folder> [place=auto\|offset\|none] [bones=Root,COM,...]` | Poses two human skeletons, one per clip of a paired animation, at the same times, with no window. Writes `paired.json` (per time and actor: root motion, and each named bone in the shared space and in the actor's own space; the `SyncAnimOffset` each clip holds; whether it was applied; root and hand-to-neck distances) and one line drawing per time (from above, front and side). `place=auto` applies the offset unless the clip's Root track already sits on it at the first frame. The Data folder supplies the human skeleton, loose or from a BA2. The bones default to Root, COM, Neck, LArm_Hand, RArm_Hand. `place=offset` is the rule read from the game exe: the offset places both actors and the Root track is not compensated. The game takes the numbers from `Meshes\AnimTextData\SyncAnimData\ResolvedSyncAnimData.txt`, not from the clip; this switch reads the clip's copy. |
| `--sound-latency` | Plays short 1 kHz bursts on the default output device and listens for them on its loopback. Writes `sound-latency.txt` beside the exe: the delay from the mixer to the Windows mix for the WASAPI path and for the waveOut fallback, and when a burst scheduled 250 ms ahead was heard. The bursts are audible. |
| `--weapon-inspect <Data folder> <plugins.txt or -> <EditorID, *, nif:<game path> or stats> [mod folder...]` | Assembles a weapon from its object mods and writes `weapon-inspection.json`: parts, sockets, transforms, material swaps and issues. `*` does every weapon and adds `weapon-inspection-summary.txt` (one line per weapon) and `weapon-inspection-builds.jsonl` (one JSON object per weapon: each part's socket, parent node and transform, each node remap). |
| `--npc-inspect <Data folder or MO2 instance> <plugins.txt or -> <EditorID[;EditorID] or *> [mod folder...]` | Resolves what an NPC looks like from its records and writes `npc-inspection.json`. Details below. |
| `--hkx-sweep <folder or .ba2> [more]` | Loads every `.hkx`, classifies it and decodes every animation clip. Writes `hkx-sweep.txt`, `hkx-sweep.json` and `fo4-annotation-vocabulary.txt`. |
| `--fo4-pose-check <Data folder> [more]` | Binds clips to the skeleton their path resolves to and samples poses. Writes `fo4-pose-check.txt`. |
| `--ba2-extract <archive.ba2> <output folder> [path filter...]` | Copies matching files out of an archive. |
| `--record-inspect <plugin file>` | Dumps every record of one plugin to `record-inspection.json`. |
| `--oar-inspect <Data folder, MO2 instance or mod folder> [clip name or path] [add=<mod folder>]... [scan=<folder>]... [weapon=<EditorID>] [state=<oar-state.json>] [records=0] [out=<folder>]` | Reads every Open Animation Replacer mod and submod the game would load and writes `oar-inspect.txt` and `oar-inspect.json`: parsed settings, condition trees, conditions counted by type, and what the game would reject or load differently from how it is written. `add=` mounts a mod folder on top; `scan=` reads a folder as it is on disk, a `Meshes.mohidden` folder included, without mounting it. With a clip, the resolution of every clip of that name under the default actor state (or the `state=` file) is added; without one, of every clip a submod can replace. See [Open Animation Replacer](open-animation-replacer.md). |
| `--oar-ui-smoke <MO2 instance, ModOrganizer.ini or Data folder> [out=<folder>] [weapon=<EditorID>] [add=<mod folder>]...` | Drives the OAR tab through its own handlers: picks clips that installed packs replace, turns **Play what OAR would play** on, changes state values, steps a variant, measures a partial body replacement bone by bone against the original clip, checks the library mark, saves and loads a scene. Writes a picture of the window and of the viewport per step, `oar-ui-smoke.json` (the resolution at each step) and `oar-ui-smoke.txt` (the checks). Exit code 1 when a check fails. |

### Options of `--fo4-character-smoke`

`name=value` pairs after the folders:

- `out=<folder>`: where the files go. Default `fo4-character-smoke` beside the exe.
- `profile=<plugins.txt>`: load a whole load order. When the file sits in a Mod Organizer 2 profile, the enabled mod folders of `modlist.txt` and their BA2 archives are mounted too.
- `race=<EditorID>` (default `HumanRace`), `sex=male|female`, `head=0` to leave the head parts out, `armor=<EditorID>,...` to wear ARMO records.
- `weapon=<EditorID>`: a WEAP record, assembled from its default object mods. `weapon=<nif>,<nif>...` mounts NIFs by connect point name instead.
- `mods=<attach point EditorID>:<OMOD EditorID>,...`: change attach point options of the weapon record. `none` empties a point.
- `listmods=1`: log every attach point of the weapon with its options.
- `blood=1`: draw the weapon's blood overlay shapes, which are hidden otherwise.
- `fptoggle=1`: at the end, switch the view through the scene and back, to check that the weapon is assembled again for each view.
- `bones=<bone>,...`: extra skeleton bones whose local transform is logged per sample.
- `clip=<path or suffix>`: an animation file or the end of a mounted path. `clip=<archive.ba2>|<game path>` reads the file out of that archive whatever replaces it in the load order.
- `times=<f,f,...>`: clip times to capture, as fractions of its length. Default `0,0.25,0.5,0.75`.
- `fp=1` first-person build, `fpcam=1` first person camera, `fov=<a,b,c>` viewmodel FOV values to capture.
- `partner=<path or suffix>`: the other half of a paired animation, played by a second actor (same forms as `clip=`). `offsetfrom=<clip>` takes this actor's `SyncAnimOffset` from another clip, for a first-person arms clip that has none. `rootmotion=1` moves the actors by their root motion. The JSON gets `partner` and, per sample, `pairedSamples` with the Root to Root and hand to partner Neck distances.
- `weather=<WTHR EditorID>`: game lighting from that weather in place of the studio rig, at `hour=<0 to 24>` (default 12). `exposure=<value>` fixes the exposure instead of estimating it, `lut=0` leaves the colour table out, `facing=<degrees from north>` turns the character relative to the sun, `charlight=0` turns the character rim light off, `weather=?` lists the loaded weathers. The log and `gameLighting` in the JSON give the resolved values. See [Game lighting](game-lighting.md).
- `ao=0`, `contact=0`: turn ambient occlusion or contact shadows off (both are on by default).
- `shake=0` turns camera shake off (it is on by default), `loop=0` treats the clip as not looping, `worldfov=<degrees>` sets the world FOV. With `fpcam=1`, every entry of `firstPersonCameraSamples` in the JSON also has the shake (`shakeAnnotation`, `shakeStrength`, `shakeFade`, `shakeApplied`, `shakeTimeLeft`, `shakeAnglesDegrees` as pitch, roll, yaw, `shakeTurnDegrees`, `unshakenForward`), the FOVs used (`viewmodelFovUsed`, `worldFovUsed`, `cameraControlFovAdjust`, `worldProjectionScale`) and `animatedCameraSpan`.
- `scrub=1`: after the samples, jump back to every sample time, last first, and check that the first person camera is the same (`scrubDeterminism`; exit code 1 when it is not).
- `fovscan=<text,...>`: for every mounted clip whose path has the text, the largest `Camera Control` Z (the game's FOV change in degrees) over 11 samples (`cameraControlScan`). `limit=` caps the number of clips (default 400).
- `yaw=`, `pitch=`, `zoom=`, `focus=<bone>`, `size=WxH`: the orbit camera and the viewport size.
- `track=<node>[:<shape text>]`: a weapon node to measure against the skeleton bone of the same name.
- `skeleton=1` draws the bone overlay, `cull=<bone>,...` hides weapon bones by hand.
- `probe=<KIND:EditorID,...>`, `find=<text,...>`, `nif=<path,...>`, `annotations=<text>`: dump records, mounted paths, NIF node trees or clip annotations and stop.
- `cloth=0|1`: Havok cloth on or off (default on). Each capture logs how far the cloth bones sit from the rigid pose. `clothcheck=1` adds a determinism, loop and cost check at `clothcheckat=<fraction>` (default 0.75); `clothwindow=<seconds>` sets the pre-roll window, `clothtravel=0` hides the root motion from the cloth, `clothlog=1` writes the engine log to `cloth-engine.log` and copies its cloth lines into the diagnostics.
- `npc=<EditorID>`: show this `NPC_` in place of the generic actor. Race and sex come from the record.
- `facegen=auto|baked|runtime`: the head. `auto` is what the game shows, `baked` the baked FaceGen files whenever they exist, `runtime` the head built from the record.
- `outfit=1`: wear the NPC's default outfit. `weights=0`: leave its body weights off.
- `view=head` or `view=bust`: aim the camera at the head from the front. `yaw=`, `pitch=` and `zoom=` still apply.
- `compare=0`: skip the comparison below.

With `npc=` the JSON gets an `npc` object: the head that was drawn and the one the game uses, what was applied, what is missing, and the resolved look. When the head was built from the record and the actor also has baked FaceGen files, `comparison` holds the distance between the built vertices and the baked ones per shape (mean and largest, in game units) and the mean absolute difference per channel between the composited face diffuse and the baked one. The composited, baked and difference pictures (`<EditorID>-face-composited.png`, `-face-baked.png`, `-face-difference-x4.png`, the last showing four times the difference) go to the output folder. For an actor whose winning record is a mod's, the baked files may come from another version of the record, and the JSON says so.

### `--npc-inspect`

```
"FO4 Animation Previewer.exe" --npc-inspect <Data folder or MO2 instance> <plugins.txt or -> <EditorID[;EditorID] or *> [mod folder...]
```

Resolves NPC looks without drawing anything and writes `npc-inspection.json` beside the exe. The first argument is a Data folder or a Mod Organizer 2 instance; with an instance, `-` uses the profile's own plugins.txt.

For each EditorID the JSON holds: race and sex, the template chain and what came through it, the head parts with their models, morph files and texture sets, hair colour, face texture set, skin tone (`QNAM`) and the body tint the game derives, morph keys and values with the morph each one names, face region values, morph intensity, the tint layers in compositing order (texture, colour, blend operation, opacity), body weights, skin, the default outfit with one roll of its leveled lists and every piece it can produce, the baked FaceGen paths with whether each exists, whether the game uses the baked head and why, and every reference that did not resolve. For an actor with a baked FaceGeom NIF it also lists that file's shapes and compares them with the resolved head parts.

`*` resolves every `NPC_` of the load order and also writes `npc-inspection-summary.txt`: how many NPCs there are, how many are human-like, what the game does for each (baked head, head built at run time, no head), how many baked files exist and whether their shapes match the resolved head parts, unresolved references by class with examples, and the time each part took. On a 1,095 plugin load order with 9,941 NPCs it took 55 to 85 seconds.

Plugin records are read twice: once by the previewer's own reader, and once by the engine library's reader for the record kinds a look needs, because the engine's face code takes its own record model. The second read took 0.7 to 1.1 s on that load order.

### The NPC step of `--fo4-ui-smoke`

After the scene round trip, the run picks an NPC through the picker on the Character tab (`npc=<EditorID>`, default `CompanionPiper`), checks that race, sex and skin tone are locked to the NPC's and that the look report is in Diagnostics, ticks the outfit, switches to the head built from the record, saves a scene, goes back to (none), loads the scene and checks that the NPC, the head choice and the outfit tick came back. Pictures `18-npc` to `21-npc-scene-loaded`.

## Built-in checks

These run a feature against fixtures and write a pass/fail log beside the exe. They expect the source tree's folder layout. `--ci-test` runs everything that needs only the files in the repository.

| Switch | Covers |
|---|---|
| `--ci-test` | The three suites below in one run, with a summary in `ci-test.txt`. Exit code 0 only if all pass. |
| `--particle-test` | Particle simulation, effect resolution, annotation activity and the switch list (no window) |
| `--catalog-test` | Clip classification by actor, view and category, Open Animation Replacer folders and the override lookup |
| `--oar-test` | The Open Animation Replacer parser, condition evaluator and resolver on fixtures the test writes itself. Writes `oar-tests.txt`. The catalog suite runs the same checks. |
| `--smp-test` | The cloth solver kept from the upstream project. The window has no control for it. |
| `--archive-test` | BA2 mounting, archive load order and Mod Organizer 2 instance reading, on fixtures the test writes itself |
| `--self-test` | Playback clock, root motion interpolation and the Fallout 4 annotation spans. Writes `self-test.txt`. |
| `--preferences-test` | Viewer settings round trip, the first person camera values included |
| `--camera-smoke`, `--particle-smoke`, `--refraction-smoke`, `--remote-cast-smoke`, `--archive-order-smoke` | Camera following, the particle fixtures, refraction, remote effect casts and archive order in a render |
| `--sources-recent-smoke`, `--scene-save-smoke`, `--scene-dialog-smoke` | The Loaded sources list, the recent scenes menu and the scene file dialogs. The last two open real file dialogs. |

A run that fails exits with code 1 and names the failed check in its log. A switch given too few arguments exits with code 2 and says how many it needs. A switch the program does not know also exits with code 2, with a line on standard error and in `error.log`, so a script never mistakes a run that did nothing for one that worked.
