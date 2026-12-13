# Annotations and sounds

[Back to the README](../README.md)

The **Annotations** tab lists the selected clip's annotations with their times. While the clip plays, the lines in effect at the playback time are lit.

## What "in effect" means

An ordinary annotation is lit from the moment it fires until the next annotation fires. Annotations that open a state stay lit until the annotation that closes it:

| Opens | Closes |
|---|---|
| `CullBone.<bone>` | `UncullBone.<bone>`, per bone |
| `CullWeapons` | `UnCullWeapons` |
| `AnimObjLoad.<object>`, `AnimObjDraw.<object>` | `AnimObjUnequip` |
| the reload state | `reloadComplete` |
| `attackWinStart` | `attackWinEnd` |
| `preHitFrame` | `hitFrame` |
| `HeadTrackingOff` | `HeadTrackingOn` |
| `PathTweenerStart`, `PathTweenerRotateStart` | `PathTweenerEnd`, `PathTweenerRotateEnd` |
| `CharFXOn` | `CharFXOff` |
| `StartAnimatedCamera` | `EndAnimatedCamera` |

A reload clip is in the reload state from its first frame, and most have no annotation for that. For a clip that has `reloadComplete` and no `reloadStart`, the tab adds a first row, `reload (state runs until reloadComplete)`, so the state has a line to light.

## Sections under the list

- **Weapon bones hidden and shown**: the `CullBone.` and `UncullBone.` events, which the scene applies to the mounted weapon.
- **Animation objects**: listed only. The objects are not drawn.
- **Weapon events**: `weaponFire`, `reloadComplete` and `EjectShellCasing`.
- **Camera events**: listed only.
- **Sounds**: each `SoundPlay.<EditorID>` with what it resolved to.

## Sounds

Tick **Sounds** under the timeline. A `SoundPlay.<EditorID>` annotation is looked up in the loaded plugins as a sound descriptor, and one of its files is played as playback passes the annotation.

The **Warnings** tab lists the sounds that cannot play and why: no record with that EditorID, a descriptor with no files, or files that are not in the mounted data. For an EditorID no loaded plugin defines, the mod folders beside the loaded ones are searched in the background, and the tab names the plugin that has it.

Looping and conditional descriptors are played as a single shot of their first usable file.
