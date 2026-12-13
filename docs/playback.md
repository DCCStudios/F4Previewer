# Playback

[Back to the README](../README.md)

## Transport

| Control | What it does |
|---|---|
| **▶ / Ⅱ**, or Space | Play and pause |
| **■** | Stop and go to the start |
| **‹** and **›** | Step one frame back or forward |
| Timeline | Drag to scrub. Playback resumes when you let go if it was playing. |
| **Loop** | Repeat the clip |
| **Root motion** | Move the character by the clip's root motion |
| **Effects** | Show or hide effect meshes in the scene |
| **Sounds** | Play the clip's `SoundPlay.` annotations |
| **Snap to frame** | Hold each frame's pose until the next frame, as a frame-by-frame viewer would |
| **Step FPS** | The frame rate the step buttons and the frame counter use |
| **Speed** | Playback rate, 0.05 to 4 |

## Frames

**Step FPS** is set to the clip's own rate when you select it. Most Fallout 4 clips are 30 frames per second. Some mods ship 60 and up to 240. You can change the value, and the step buttons then move by that amount.

The label beside the controls shows the time, the length and the frame number.

## Root motion

Fallout 4 clips carry root motion in a reference frame track, not in annotations. With **Root motion** ticked the character travels, and an arrow at the feet shows the direction. **Follow scene** in the Camera tab keeps the camera with the character.

## Additive clips

Some clips are additive: the game adds their pose to another clip's pose. Sighted offsets, pitch offsets and injured blends are examples. When you select one, a note appears beside the clip name and the Clip & source tab says so. The previewer applies the clip alone, so the pose is not what the game shows. Layering over a base clip is not built yet.

## Lighting and background

**Lighting…** in the toolbar opens the light rig and background settings. They are saved in `viewer-settings.json`.

## Anti-aliasing

The viewport draws with 8 samples per pixel. Solid and cut-out meshes are shaded once per sample, so mesh edges, hair and other cut-out edges, and specular highlights are smooth. Blended meshes, particles and full screen passes are shaded once per pixel, since they have no hard edges. It is always on. A graphics driver that cannot give 8 samples gives the most it has.
