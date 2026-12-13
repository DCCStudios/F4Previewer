# Weapons and attachments

[Back to the README](../README.md)

The **Weapon** tab on the right picks a weapon, assembles it from its object mods and ties it to its animations.

## Picking a weapon

The list holds the `WEAP` records of the loaded plugins as name, EditorID and plugin. Type in the search box to narrow it. Every word must match.

Records without a model are left out: creature attacks, unarmed entries and records that mods use as data only. In one large load order that was 4,015 of 12,388 records. **Also list the ... without a model** shows them.

Click a weapon. The program assembles the record's default build and puts it in the character's hand:

- the record's own model, or the first-person model in a first-person build,
- each object mod of the default template that has a model, placed on the socket whose name matches the part's own plug (see "How parts are placed" below),
- material swaps and colour remapping from the record and the mods,
- nodes the build moves onto a socket (the `remapNode` keywords).

The line under the list says how many parts were assembled and mounted. Problems the build met are listed in the **Diagnostics** tab, each with the weapon's EditorID in front: a missing NIF, a part with no socket to sit on, an object mod that names an attach point nothing offers.

**Show weapon** hides and shows it. **Show blood overlay** draws the blood layer some melee weapons carry, which the game fades in after a hit. **Remove weapon** takes it out.

## Attach points

There is one row per attach point the weapon offers with what is installed now. Each row lists the object mods that fit, with the installed one selected. Entries are marked `(default)` when the default build uses them and `(no model)` when the mod changes stats only.

Pick another entry to install it. `(empty)` takes the mod off. The weapon is assembled again and the rows are read again, because a mod can bring attach points of its own (a receiver that offers a different magazine) or take some away. Mods whose attach point is gone are dropped. Newly offered points start empty.

## How parts are placed

The rules below were read from the game executable (Fallout4.exe 1.10.163). They have not been compared with the running game.

- A part NIF carries a plug name such as `C-Mag`. A NIF that can hold other parts carries sockets such as `P-Mag`, each with a position, a rotation and a scale. The first two characters are ignored and the rest must match.
- The game looks for the socket in the base weapon first, then inside the other parts that are loaded. The part takes the socket's position, rotation and scale.
- A part that finds no socket is not attached. The game does not draw it, and neither does the previewer. Diagnostics names the part and its plug.
- A part with no plug at all keeps its own position and hangs under the last other part.
- A `remapNode` keyword moves a node, most often the projectile node, to a socket. The node keeps its own rotation and scale.
- Attach point keywords decide which mods a weapon can take. They play no part in where a part sits.

Where the game picks one mod out of several at random for a new weapon, the previewer takes the first of the lowest level. The Diagnostics tab lists each such pick as `RandomPick`.

A material file that cannot be read does not stop a part from loading. The part is drawn with the settings in its own shader block and Diagnostics names the file as `MaterialError`.

## Moving parts

A clip moves the weapon's parts the way the game does. A weapon node that has the name of a skeleton bone (`WeaponMagazine`, `WeaponBolt`, `WeaponTrigger`, `WeaponExtra1` and so on) takes the clip's transform for that bone. When two parts each have a node of the same name, only the first one in the assembled weapon follows the clip, as in the game. `CullBone.` and `UncullBone.` annotations hide and show what hangs under a bone, which is how a magazine disappears from the hand.

## Animations for this weapon

The game finds a weapon's animations through the race's subgraph list: the entry whose keywords fit the actor and the weapon best names the folders to search, in order, and the first folder that has a file supplies it.

- The list above the button chooses **Player animations** (the actor has the `AnimArchetypePlayer` keyword) or **NPC animations**.
- **Clips for this weapon** limits the library to those folders, for third and first person together. The Clip & source tab lists the folders in search order with their clip counts and the weapon keywords that were used. The keywords include the ones the installed object mods add, so changing a grip or a receiver can change the folders.

The list is the folders, not a per-file answer: when two of the folders hold a file of the same name, the game plays the one from the earlier folder.

### From a clip to its weapons

When no weapon is chosen and you select a weapon clip, the tab lists the weapons whose folder search ends at that clip. Pick one and click **Use this weapon**.

## Limits

- The default build is the record's default template. Levelled variations the game rolls for a spawned weapon are not offered as presets.
- A weapon is held on the `WEAPON` bone. Holstered and sheathed positions are not shown.
- Muzzle flashes, projectiles and shell casings are not drawn. `weaponFire` and `EjectShellCasing` are listed in the Annotations tab.
