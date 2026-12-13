# Getting started

[Back to the README](../README.md)

## Open your game data

**Open Data…** offers two entries.

- **Data folder, MO2 instance folder or mod folder…** takes any of the three. The program looks for `ModOrganizer.ini` in the folder you pick. If it is there, the folder is opened as a Mod Organizer 2 instance. Otherwise it is mounted as a folder of loose files and BA2 archives.
- **ModOrganizer.ini…** picks the ini file of an instance directly.

### A Mod Organizer 2 instance

An instance is read the way the game sees it through Mod Organizer:

- the game's `Data` folder at the bottom,
- every mod folder ticked in the profile's `modlist.txt`, in priority order,
- the `overwrite` folder on top,
- the BA2 archives of the plugins that are active in the profile's `plugins.txt`, plus the archives the ini files name.

The profile's `plugins.txt` becomes the load order without asking. When the instance has more than one profile, a **MO2 profile** list appears in the toolbar. It starts on the profile selected in Mod Organizer, and picking another one loads that profile.

Nothing is written to the instance. A 1,260 mod instance with 37,000 clips opened in 7 to 14 seconds on the machine it was measured on.

### A Data folder or a mod folder

A `Data` folder is mounted with its loose files and every BA2 in it. Without a load order every plugin found is loaded. **Load order…** picks a `plugins.txt` to limit and order them.

**Add mod folder…** puts one more folder on top of what is open. Later folders win file conflicts. A Mod Organizer 2 instance cannot be added on top of something else, only opened as the base.

The **Loaded sources** list at the bottom left shows what is mounted. Right-click a folder to open it in Explorer, copy its path, or remove it.

## Look around

The window has four areas.

- **Animation library** on the left. See [Animation library](animation-library.md).
- **The viewport** in the middle, with the timeline and transport under it. See [Playback](playback.md).
- **Tabs under the viewport**: Clip & source, Annotations, Diagnostics, Warnings and Queue.
- **Tabs on the right**: [Weapon](weapons.md), [Character](character-and-equipment.md), [Camera](first-person-camera.md), [Lighting](game-lighting.md) and [Effects](effects.md).

After opening, a male `HumanRace` character stands at the origin in its rest pose.

## Play a weapon's reload

1. In the **Weapon** tab, type `hunting` in the search box and click **Hunting Rifle**. The rifle appears in the character's hand with its default object mods.
2. Click **Clips for this weapon**. The library now holds only the folders the game searches for that weapon.
3. Open **3rd person** and click `WPNReload.hkx`. The clip plays in a loop.
4. Open **1st person** and click its `WPNReload.hkx`. The body changes to the first person arms and the view changes to the first person camera.
5. In the **Camera** tab, drag **Viewmodel FOV** to see the arms and weapon at another field of view.

## Camera controls

Hold **Alt** and drag: left button orbits, middle button pans, right button or the wheel moves in and out. **F** frames the scene. Untick **Require Alt for camera controls** in the Camera tab to drag without Alt.

## Scenes and the session

The program saves what you have open to `session.json` beside the exe as you work. **Restore session** loads it after a restart.

**Scenes...** saves the same state to a file you name (`*.fo4scene.json`) and loads it back: the data sources, the clip and time, the character, the worn armor, the weapon with its object mods, and the camera settings. A scene made from a Mod Organizer 2 instance stores the path of its `ModOrganizer.ini` and the profile name, and opens the instance again on load.

**Reset** clears everything that is open.

## Settings files

All of them sit beside the exe: `session.json`, `recent-scenes.json`, `viewer-settings.json` (lighting, background, Alt for camera, the first person camera options) and `previewer.log`.
