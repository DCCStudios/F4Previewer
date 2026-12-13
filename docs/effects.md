# Effects

[Back to the README](../README.md)

The **Effects** tab on the right previews effect meshes. These tools come from the Skyrim version of the program. They open Fallout 4 NIFs, with the limits listed at the end.

## Preview an effect NIF

**Preview effect NIF…** opens one NIF from disk and plays it alone: its particle systems, controllers and sequences. If the file sits in a folder with `meshes` and `textures`, that folder is mounted so its textures load.

**Emitter sources…** lists the mesh emitters of the scene and lets you bind them to other source meshes for the preview. Nothing is written to the NIF.

**Effect sequence** picks one of the NIF's controller sequences when it has several.

## Effects from plugin records

**Impacts / explosions...** lists impact and explosion records of the loaded plugins with their models. **Preview mesh** plays the model. One large load order listed 3,895 entries.

**Plugin visual effects…** lists the visual effect records that reference art. **Preview art** plays the mesh alone. **Play here** and **Stop here** put it on the timeline of the current clip at the current time, at a position you set. **Clear played effects** removes those.

## Overlays

**Add effect overlay…** adds an effect NIF to the scene for the whole clip. **Clear effect overlays** removes them. Overlays are saved with the session.

## Particle budget and LOD

**Particle budget** caps live particles per system so a heavy effect stays interactive. 0 uses only the limit stored in the NIF. Births dropped by the cap are listed in Diagnostics.

**Particle LOD** sets a fixed test distance for systems that thin out with distance. 0 is full detail.

## Limits

- Controller types the Skyrim tool never met are skipped. Diagnostics names each one, for example `NiLightRadiusController`.
- Lights in effect NIFs are not drawn.
- Effects that the game spawns from annotations, such as muzzle flashes from `weaponFire`, are not resolved. Nothing appears on the weapon when it fires.
- Only the explosion preview was checked on Fallout 4 data. Play here, Stop here, overlays and emitter sources were not.
