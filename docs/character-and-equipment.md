# Character and armor

[Back to the README](../README.md)

The **Character** tab on the right sets the body the clips play on: one NPC of the load order, or a generic actor of a race and sex.

## NPC

**NPC** lists every `NPC_` record of the loaded plugins by name, EditorID and the plugin whose version won. Click it and type to filter. **(none)** is the generic actor described under "Race, sex and view".

Picking an NPC draws that actor the way the game does:

- race and sex from the record, or from its template when the record uses template traits. The **Race**, sex and skin tone controls show the NPC's values and are locked while an NPC is chosen
- its skin (its own `WNAM`, else the race's), with the skin's own textures: a ghoul wears the human body mesh with ghoul textures
- its head (below)
- its body tint on the body, the hands and worn items that show skin
- its hair colour
- its body weights: thin, muscular and fat scale the body's bones, and worn armor follows

The list under it chooses the head:

- **Head as the game shows it**. The game uses the baked FaceGen files only for an actor whose winning record sits in Fallout4.esm, an official DLC master or a Creation Club plugin (and never for the player or the player's spouse). Every other actor, including a vanilla NPC that a mod plugin overrides, gets a head built from the record, even when a mod ships FaceGen files for it. When the game wants a baked file and it is missing, the game draws the actor without a head, and so does the preview.
- **Head from the baked FaceGen files** shows the baked files whenever they exist, whether or not the game would use them. Use it to look at the files a mod ships.
- **Head built from the record** always builds the head: the head parts, the face morphs and face regions of the record, and the face textures composited from the face texture set and the tint layers.

The line under the list says which head was drawn and why. **Diagnostics** has the full report: what was applied, what is missing, and notes.

**Wear the NPC's default outfit** puts on the NPC's `DOFT` outfit. Leveled lists in an outfit are rolled once per NPC, the same way each time, so an NPC whose outfit is a list of choices shows one of them. Armor you equip by hand wins a shared slot.

The NPC, the head choice and the outfit tick are saved in sessions and scenes.

### How close a built head is

A head built from the record was measured against the baked files of the same vanilla actors, which are the Creation Kit's output for those records. For Piper, Preston Garvey, Cait, MacCready, Curie, Hancock and Nick Valentine the vertices are 0.002 to 0.007 game units from the baked ones on average (0.18 at most, in hair), and the composited face texture differs from the baked one by 1 to 3 levels of 255 per channel on average. `--fo4-character-smoke` prints these numbers for any NPC that has baked files (see [Command line](command-line.md)).

### What is not done

- The five body region values of a record (`MRSV`) are not applied: which bones each one drives is not known. The report lists them when they are not zero.
- Bone scales that an armor addon carries (`ARMA` `BSMP`) are not applied.
- An armor's object template is not read. A worn item shows its default addon and materials, so a dress that takes its colour from an object mod shows the base colour, armor that picks its weight class from a mod shows the lightest, and power armor pieces, whose meshes come from object mods, draw nothing.
- A record with no body weights gets a random build per placed actor in game. The preview uses equal weights, which is the body as authored.
- Height (`NAM6`, `NAM4` and the race's height) is not applied.
- Expressions, eye movement and hair physics are not run. A baked head's hair hangs in its rest shape.
- LooksMenu presets are not read. LooksMenu's extra hair colour tables are read only from the game's own Data folder, not from mod folders.
- A save game's changes to a face cannot be known here.
- The first time a head is built its face textures take a second or two to composite (longer with 2K face textures). They are written to `%TEMP%\FO4AnimationPreviewer\face-textures` and reused.

## Race, sex and view

- **Race** lists the `RACE` records of the loaded plugins. `HumanRace` is picked after opening. The label shows the plugin whose version of the record won.
- **Male** or **Female**.
- **Third person body** or **First person arms**. The first person arms use the `_1stPerson` skeleton and the first-person models of the skin and the worn armor, without a head. An NPC's skin, body tint and outfit still apply.

Selecting a clip can change the race and the view for you: a first-person clip gets the first person arms, a power armor clip `PowerArmorRace`, a creature clip the race that uses its skeleton. A human clip afterwards goes back to the human race you had. The status bar and Diagnostics say when that happens. While an NPC is chosen, a clip for another race draws that race's generic actor and the NPC comes back with the next clip for its own race.

The body is the race's skin armor (`WNAM`): its addons for the sex and the view. A skin addon is hidden when worn armor covers its slot, as in game. When no addon of a skin lists the race (a subrace wearing its parent's skin), the skin's addons are used anyway and Diagnostics says so. When a skin gives no model at all, Diagnostics says the actor has no body.

## Head and skin of the generic actor

**Head parts (race defaults)** adds the race's default head parts in third person: head, eyes, hair, brows and the rest. Untick it for a headless body. Without an NPC the face is drawn as plain tinted skin, not with composited face textures.

**Skin tone…** picks the colour written into every skin-tint material. **Default tone** goes back to the game's default for the player.

Body weights apply to an NPC only. Fallout 4 has no `_0`/`_1` mesh pairs, and BodySlide morphs are not applied.

## Armor

1. Pick a biped slot, or leave **All slots**. The slots are Fallout 4's: 30 Hair Top, 33 Body, 41 to 45 the armor pieces over the torso and limbs, and so on.
2. Pick an armor. The list shows the name, the EditorID and the plugin, and filters as you type.
3. **Equip armor**. Whatever shares a slot with it comes off, and Diagnostics names what came off.

**Worn items** lists what is on. Select one and click **Remove selected** to take it off.

Armor with indexed addons (combat armor's light, medium and heavy shells) wears its lowest index. Object mods for armor are not offered.

**Simulate cloth** (on by default) runs the game's Havok cloth on worn items and hair that carry it (long coats, dresses, lab coats, long hair); a scan of 3,382 vanilla meshes found a `BSClothExtraData` block in 295. The cloth runs while a clip is bound and follows the timeline. Playing or stepping forward advances it in 33 ms ticks. Moving the time back starts it again from the clip start, or from 2 seconds before the new time on a longer clip, so a scrubbed frame looks the same as the frame reached by playing. The cloth feels the travel of the clip's root motion even when the view keeps the actor in place. The Diagnostics tab lists the garments found and the cost of the last step. With the box unticked, the cloth bones follow the body rigidly.

An addon whose mesh is skinned only to bones the actor's skeleton does not have is not drawn: some hat records also list the Mr Handy version of the hat. A hairline or other extra head part is hidden together with the hair it belongs to when a hat covers the hair.

## Skeleton overlay

**Show skeleton** draws the bones. **Bones…** opens a window to show bone names and to limit the overlay to the bones you tick; ticked bones also get their local axes.

## Extra meshes

**Add mesh…** adds any NIF to the scene. **Skeleton NIF…** replaces the skeleton with one you pick; with a skeleton chosen by hand, clips no longer switch the race or the skeleton.
