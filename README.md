# FO4 Animation Previewer

Plays Fallout 4 animations on a character, with armor and an assembled weapon, outside the game. It reads the game's own files: plugins, BA2 archives, loose files and a Mod Organizer 2 instance as the game would see it.

It is a port of [SSE Animation Previewer](https://github.com/DCCStudios/SSE-Animation-Previewer), the same tool for Skyrim. The window, the renderer and the playback come from there. The Fallout 4 parts are new: BA2 and MO2 instance mounting, the Fallout 4 Havok clip reader, the actor builder, weapon assembly from object mods, and the first person camera.

## What it does

- Opens a Fallout 4 `Data` folder, a Mod Organizer 2 instance (its folder or its `ModOrganizer.ini`), or one mod folder. An instance loads with the profile's enabled mods, plugins and archives in their order.
- Lists every animation clip it finds, grouped by actor, third or first person, and category. Open Animation Replacer submods are listed with their priorities.
- Plays a clip on the skeleton it was made for. A first-person clip gets the first person arms, a power armor clip the power armor race, a creature clip its creature.
- Assembles a weapon from its record and object mods, with one drop-down per attach point, and animates its moving parts (magazine, bolt, anything a clip has a track for) from the clip.
- Shows the folders the game searches for a weapon's animations, limits the library to them, and lists the weapons that play a selected clip.
- Looks through the first person camera node with a viewmodel FOV you set (30 to 140, default 80) and a separate world FOV (default 70).
- Lists a clip's annotations and lights the ones in effect at the playback time, plays `SoundPlay.` annotations, steps frame by frame at the clip's own rate, and chains clips in a queue with a blend time.
- Saves and loads scenes, and keeps the last session.

## Requirements

Windows 10 or 11 (x64), a graphics card with OpenGL 4.3, and Fallout 4. The portable build carries the .NET and C++ runtimes.

## Quick start

1. Run `FO4 Animation Previewer.exe`.
2. **Open Data…** and pick your Mod Organizer 2 instance folder, or the game's `Data` folder.
3. In the **Weapon** tab, type part of a weapon's name and click it.
4. Click **Clips for this weapon**, then pick a clip in the library, for example `WPNReload.hkx`.
5. Pick the same clip under **1st person** to see it through the first person camera.

[Getting started](docs/getting-started.md) goes through this in more detail.

## Pages

- [Getting started](docs/getting-started.md)
- [Animation library](docs/animation-library.md)
- [Open Animation Replacer](docs/open-animation-replacer.md)
- [Playback](docs/playback.md)
- [Annotations and sounds](docs/annotations.md)
- [Character and armor](docs/character-and-equipment.md)
- [Weapons and attachments](docs/weapons.md)
- [First person camera](docs/first-person-camera.md)
- [Game lighting](docs/game-lighting.md)
- [Animation queue](docs/animation-queue.md)
- [Effects](docs/effects.md)
- [Command line](docs/command-line.md)
- [Building](docs/building.md)
- [Changelog](docs/changelog.md)

## Known limits

- Additive clips (sighted and pitch offsets, injured blends) are marked as additive. Played alone they show only their offsets, so pick a base clip in the list beside the clip name to lay one over it. The order in which base and offset are combined is assumed, not checked against the game.
- No behavior graph runs. One clip plays at a time, or a queue of clips end to end. Blends the game makes between states, aim offsets and inverse kinematics are not reproduced.
- Faces are drawn as plain tinted skin with the race's default head parts. There is no face morphing, no hair colour choice and no body sliders.
- Animation objects (`AnimObjLoad`, `AnimObjDraw`) are listed in the Annotations tab and not drawn.
- The first person camera follows the skeleton's Camera node. Camera shake and other camera annotations are listed and not applied.
- Weapon assembly follows the records. Where a mod's records or meshes do not fit together (a missing connect point, a missing NIF), the part is left out or placed at the root, and Diagnostics says which.
- The effect tools (effect NIF preview, impacts and explosions, plugin visual effects) come from the Skyrim tool. They open Fallout 4 NIFs, but controllers Skyrim does not have are skipped and named in Diagnostics.
- The view capture, effect capture and frame capture switches on the command line page were written for Skyrim data and are not tested on Fallout 4.

## Building

```
dotnet build FO4AnimationPreviewer.sln -c Release
```

The exe lands in `bin\Release\net8.0-windows\win-x64`. [Building](docs/building.md) covers the layout, the portable package and the tests.

## License and credits

The application source is GPL-3.0-or-later. See [LICENSE](LICENSE).

It is built from [SSE Animation Previewer](https://github.com/DCCStudios/SSE-Animation-Previewer) by DCCStudios, and stands on the same work as that project: MANOLOV02's FO4_Base_Library, NiflySharp fork and BSA/BA2 library, ousnius's Material Editor, Microsoft's DirectXTex, Bullet and BulletSharp, OpenTK and NAudio. The refraction shaders adapt equations from Community Shaders. [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and the `licenses` folder have the details.

Fallout 4 and its assets belong to Bethesda Softworks. No game or mod files are included.
