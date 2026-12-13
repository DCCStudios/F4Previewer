# Open Animation Replacer

[Back to the README](../README.md)

The previewer reads Open Animation Replacer (OAR) packs the way the Fallout 4 plugin reads them, evaluates their conditions against an actor state, and can play what the plugin would play in game. Every rule here was taken from the plugin's source; the file and line are given so a rule can be checked. Where the plugin's own documents and its source disagree, the previewer follows the source, and the last section lists those places.

## Quick tour

1. Open a Data folder or a Mod Organizer 2 instance and pick a weapon.
2. Pick a clip in the library, for example a weapon's `WPNReload.hkx`.
3. Open the **OAR** tab at the bottom. It lists every submod that can replace the clip, in the order the game tries them, with `[pass]`, `[fail]` or `[unknown]` beside each condition. The submod that wins is marked `WINS`.
4. Open the **OAR** tab on the right and tick **Play what OAR would play**. The viewport now plays the winner's file in place of the clip you picked.
5. Change a value under **Actor state**, for example **Rounds in the magazine** to 0. The list is worked out again and the viewport follows.

In the library, the clip you picked turns orange when a submod replaces it under the current state, and the file that submod plays is marked blue.

## Which submods can replace a clip

| Rule | Source |
|---|---|
| A replacement's match key is the path after `Animations\`, lower case, without the extension: `Rifle\WPNReload.hkx` gives `rifle\wpnreload`. | `Parsing.cpp:42-65`, `Hooks.cpp:4603-4626` |
| The clip gets the same kind of key from its own path. With direct path matching (the plugin's default) only replacements registered under exactly that key apply. | `Hooks.cpp:6686-6741` |
| The key leaves out everything before `Animations\`. A file under `Character\Animations\OpenAnimationReplacer` therefore also matches the first person clip of the same name under `Character\_1stPerson\Animations`, and the other way round. The plugin only separates them when `bSkeletonCompatibilityGate` is on, which it is not by default. | `Hooks.cpp:6608-6652`, `Settings.h:38` |
| Candidates are tried from the highest priority down. Disabled submods are skipped. The first submod with no conditions, or with conditions that all pass, wins. | `Hooks.cpp:4797-4802`, `Hooks.cpp:9747-9759` |
| Submods with the same priority keep the order their folders were read in. The plugin's sort does not promise that order, so the result is pointed out when a tie decides it. | `Hooks.cpp:4798` |
| A submod with `leafMatching` matches by file name alone. When its conditions pass it outranks the path match, whatever the priorities, and plays its own file on the other weapon's clip. | `Hooks.cpp:9205-9255`, `Hooks.cpp:9695-9702` |
| When the game cannot find a clip's real file it falls back to the file name. Set **Clip path unresolved** to see that case. | `Hooks.cpp:4656-4690`, `Hooks.cpp:9311-9336` |

A loose file wins over the same file in a BA2, as in game. The previewer reads `bEnabled`, `bDirectPathMatching` and `bSkeletonCompatibilityGate` from `F4SE\Plugins\OpenAnimationReplacer.ini` and the `.user.ini` beside it when they are mounted. **Skeleton compatibility gate** under Actor state starts from that value.

## The actor state

A condition tests the actor. The previewer takes what it can from the scene and asks you for the rest.

### From the scene

| What | Where it comes from | Conditions |
|---|---|---|
| Player or NPC | **Player animations** or **NPC animations** in the Weapon tab | `IsForm`, `PLAYER`, the location conditions, the F4Parkour conditions |
| Race, sex | The Character tab | `IsRace`, `IsFemale`, `HasKeyword` |
| The actor's NPC record | The player's own record for the player. For an NPC, the one picked under **NPC** in the Character tab; with none picked, set **NPC base form** by hand. | `IsActorBase`, `IsUnique`, `IsGhost`, `HasKeyword`, `IsInFaction`, `FactionRank`, `HasPerk` |
| First or third person | The path of the clip you picked: any folder with `1stPerson` in its name | `IsFirstPerson`, `IsThirdPerson` |
| Power armor | The race or rig the clip plays on | `IsInPowerArmor` |
| Equipped weapon | The weapon in the Weapon tab, with the keywords its installed object mods add | `IsEquipped`, `IsEquippedType`, `IsWeaponType`, `IsEquippedHasKeyword`, `IsWorn`, `IsWornHasKeyword` |
| Worn armor | **Worn items** in the Character tab | `IsWorn`, `IsWornHasKeyword` |
| Clip time and length | The playback clock | `AnimTimeElapsed`, `AnimTimeRemaining`, `AnimProgress` |
| The other replacer mods | The mounted packs | `IsReplacerEnabled` |

### Set by hand

Everything else lives in the state editor of the OAR tab, grouped by subject. Each value has a default; **Reset state** puts them all back. The description under the grid names the conditions a value feeds.

- Stance and movement: sneaking, sprinting, running, on ground / in air / swimming, movement speed and direction, fall distance, blocking.
- Weapon and combat: weapon drawn, gun state (drawn, sighted, reloading, firing and the rest of the engine's list), rounds in the magazine, in combat, combat target with distance and angle, dry firing, buttons held.
- Actor: level, scale, height, weights, life state, sit or sleep state, the yes or no flags, and the reference and base form of an NPC.
- World: hour of day, interior, worldspace, cell, location and its keywords, the dialogue values.
- Forms, keywords and tables: actor values, graph variables, extra actor keywords, factions, perks, spells, magic effects, inventory counts, crime gold, quest stages, global variables. Forms are typed as `Plugin.esp|hex ID`.
- Other plugins: the F4Parkour move. F4Parkour registers nine conditions of its own (`Parkour_IsVault` and the rest), adds keywords to the player and sets two graph variables while a vault or mantle runs; one value drives all three.
- Matching and random: the random seed, the play number, the two matching switches and how the previewer treats an unknown.

The state is saved to `oar-state.json` beside the exe as you change it, and inside a saved scene.

### What cannot be evaluated

| Condition | Why |
|---|---|
| `DetectedBy`, `Detects` | They walk the actors around and ask the game's detection system. |
| `DetectionDistance`, `DetectionRelationship`, `DetectionAngle` | They read the other actor of a detection group. Outside such a group the plugin answers false, and so does the previewer. |
| `TARGET` with a combat target | The children are tested on the target, and the previewer holds one actor's state. Without a target it is false, as in game. |
| `PLAYER` for an NPC | The children are tested on the player, and the state describes the NPC. |
| A condition name the plugin does not register | Another plugin may register it. The game drops it otherwise. |
| A numeric value of type `GlobalVariable`, an actor value, a graph variable or a quest that you have not listed | There is no value to compare. |

Seven conditions are stubs in the plugin and always answer false there: `CurrentWeather`, `LightLevel`, `SurfaceMaterial`, `MovementSurfaceAngle`, `IsOnStairs`, `WindSpeed`, `WindAngleDifference`. The previewer answers false as well.

In numbers: of the 104 condition types the plugin registers, 20 are answered from the scene, 67 from values set by hand, 5 are groups, 7 are the plugin's stubs and 5 cannot be evaluated. The 9 F4Parkour conditions are set by hand.

### Unknown

A condition is true, false or unknown. Unknown spreads only where it could change the result: an AND group with a false child is false whatever else is unknown, and an OR group with a true child is true.

A submod whose conditions come out unknown does not win by default. Turn **Unknown conditions pass** on to let it win. Either way the result says "rests on a condition the previewer cannot evaluate" whenever an unknown stood between the top of the list and the winner.

## Variants

`name_1.hkx`, `name_2.hkx` beside `name.hkx` in the same submod folder are variants of it (`Parsing.cpp:507-590`). A numbered file with no base file is a replacement of its own.

- With `rerollPolicy` `onEachPlay` (the default) the plugin takes a weighted random pick for every play of the clip, and a new one on every loop unless `keepRandomResultsOnLoop` is set (`Hooks.cpp:9886-9913`, `Hooks.cpp:10658-10668`). `variants.weights` matches file names with exact letter case (`Parsing.cpp:706-712`).
- With `whileActive` one pick is kept while the conditions hold (`Variants.cpp:9-41`).
- `mode: sequential` has no effect with `onEachPlay`, and with `whileActive` this version of the plugin reads the position back without advancing it, so the base file plays every time (`Variants.cpp:42-53`). The previewer does the same and says so.

The pick is repeatable: it depends on **Random seed** and **Play number** only. **Roll again** raises the play number. The **<** and **>** buttons play the next variant whatever the rule says, and **Auto** goes back to the rule.

## How the replacement plays

### Full body

The winner's file replaces the clip (`Hooks.cpp:9923-9932`).

- The clip runs for the replacement's own length.
- With `customBlendTimeOnInterrupt` above 0 the original pose, frozen at the swap, fades into the replacement over that time along `blendCurve` (`Hooks.cpp:10323-10400`, `Hooks.cpp:11285-11346`).
- The replacement's root motion is dropped unless `preserveExtractedMotion` is set (`AnimationCache.cpp:808-822`).
- With `replaceAnnotations` (the default) the Annotations tab, the sounds and the bone culls follow the replacement's annotations, minus the ones `suppressAnnotations` names. Without it they follow the original's.

### Partial body (track filter)

The original clip keeps playing and the replacement is laid over the filtered bones (`Hooks.cpp:12929-13188`).

- The bones: the ones named in `bones` with their children, or every bone when the list is empty; minus `excludeBones` with their children; minus `freezeBones` with all of theirs (`Hooks.cpp:1891-2012`). A filtered bone the replacement has no track for stays with the original.
- Override mode lerps each filtered bone from the original to the replacement by `weight` times the blend. Additive mode adds the replacement's difference from the pose already there, which on the clip that hosts the filter is the same mix (`Hooks.cpp:1455-1490`, `Hooks.cpp:1817-1839`).
- Frozen bones hold the pose they had when the overlay started.
- `blendInTime` fades the overlay in. On a clip that plays once, `blendOutTime` fades it out so that the fade ends on the replacement's last frame, or starts there with `blendOutAtEnd`; then the overlay is off until the clip starts again. Under a looping clip the replacement wraps at its own length, or stretches over the host's cycle with `syncToSourceCycle` (`Hooks.cpp:12452-12639`).
- `sampleFrame` holds one frame of the replacement, counted at 30 frames per second.
- `modelSpaceAnchor` puts the root of each filtered chain where the replacement has it in the skeleton's space.

The OAR tab lists the bones the filter drives and freezes on the loaded skeleton, and any name in the config that the skeleton lacks.

### When a change takes effect

While the clip plays, a change of state waits as it does in game (`Hooks.cpp:9606-9684`):

- a submod with `playOnceFullBody`, or a clip that started unreplaced while such a submod was a candidate, keeps its decision until the clip ends;
- a submod that is not `interruptible` tests its conditions again when the clip loops, and only with `replaceOnLoop`;
- an `interruptible` submod, and a clip nothing replaces, follow the change at once.

The tab says when a change is waiting. **Restart clip** makes the decision again. A paused or stopped preview takes a change at once.

## Config findings

**Config findings** lists what the game would do with the mounted packs that their authors may not expect.

Not loaded by the game:

- a value of the wrong type in `config.json` or `user.json`, for example `"disabled": 1`. The read throws and the plugin skips the whole submod (`Parsing.cpp:373-384`);
- a top level condition whose `condition` is not a string;
- a mod folder whose `config.json` has a `name`, `author` or `description` that is not a string: the whole mod is skipped (`Parsing.cpp:138-140`);
- a replacer folder outside `meshes\actors` while any mod exists under it (`Parsing.cpp:232-255`);
- a submod that sits in a BA2 without a `config.json` (`Parsing.cpp:388-415`).

Loads, but not as written:

- one level too shallow: the mirrored folder is read as the submod, so `Vault.hkx` registers as `vault` where the game plays `f4parkour\vault`;
- behaviour settings in the mod folder's `config.json`, which reads `name`, `author` and `description` only (`Parsing.cpp:736-743`);
- a `config.json` that is not valid JSON. The plugin ignores the whole file without a message, so the submod has no conditions and replaces its animations all the time (`Parsing.cpp:999-1012`). Comments are allowed, a trailing comma is not;
- a condition the game leaves out of the set: an unknown name, a parameter of the wrong type, an entry with no `condition` key. The submod then matches as if the condition were not there (`Conditions.cpp:3878-3898`);
- a form condition without a `Form` object (the key has a capital F), which is always false;
- a replacement registered under a path no mounted animation has;
- a variant weight that names no file, two variants with the same number, a replacer folder not spelled `OpenAnimationReplacer`.

## An additive clip over a base clip

An additive clip (a sighted or pitch offset, for example) stores offsets, not a pose. When you pick one, a list beside the clip name offers the other clips of its folder. Pick one and the additive clip is laid over it; the base loops underneath.

## What the previewer does not reproduce

- The behavior graph. The previewer plays one clip, so it cannot know which clip the graph would pick, whether that clip loops (**Host clip loops** sets it; Auto treats idle and movement clips as loops), or which other clips blend with it. A track filter in game also stamps the other clips the graph blends; here it shows on the clip you picked.
- `triggerOnlySpecialIdle` and `nativeIdlePlayback`. In game these act when the file is played as an idle form: the overlay then goes onto whatever the graph plays, or onto the first person clips only. The previewer lays the overlay over the clip you picked and says so.
- The Camera bone of a track filter. The plugin never writes it into the pose; it moves the camera node afterwards. The previewer leaves the camera to the original clip.
- Echo. A preview has no second activation of a clip that is still playing, so `replaceOnEcho` never comes into play. `deactivationDelay`, the first 0.15 s in which a one shot clip is always tested again, `eventsOnStart`, `eventsOnEnd`, `disableIdleStop` and the grace window of `IsADS` are not modelled either.
- A replacement authored for another skeleton. The plugin installs it by track number on the host clip's binding; the previewer binds it by bone name. The result notes when the winner's file sits under another skeleton folder than the clip.
- A track with no content in a replacement. The previewer leaves such a bone at rest; what the game samples there was not checked.
- The order of equal priorities across different folders, and the order in which Mod Organizer's virtual folders are listed.

## Command line

- `--oar-inspect <Data folder | MO2 instance | mod folder> [clip] [add=<mod folder>]... [scan=<folder>]... [weapon=<EditorID>] [state=<oar-state.json>] [out=<folder>]` writes `oar-inspect.txt` and `oar-inspect.json`: every mod and submod with its parsed config, condition tree and findings, and the resolution of the named clip (or of every clip a submod can replace) under the default state.
- `--oar-ui-smoke <instance> [out=<folder>] [weapon=<EditorID>]` drives the window through the steps above and saves pictures and the resolution at each step.
- `--oar-test` runs the parser, evaluator and resolver checks on fixtures it writes itself. `--ci-test` runs them as part of the catalog suite.

See [Command line](command-line.md).

## Where the plugin's documents and its source differ

The previewer follows the source in each case.

| The documents or the in-game descriptions say | The source does |
|---|---|
| 97 conditions | 104 are registered (`Conditions.cpp:3761-3876`). |
| `CompareActorValue` takes `actorValueName` | It reads `actorValue` (`Conditions.cpp:853`). |
| `HasGraphVariable` takes `variableType` | It reads `type` (`Bool`, `Int`, anything else is a float) and `value` (`Conditions.cpp:1887-1904`). |
| `IsMovementDirection` takes a comparison and a number | It reads `direction`, 0 to 3 (`Conditions.cpp:1790-1793`). |
| `IsInLocation` also matches parent locations | It compares the player's current location only, and is false for an NPC (`Conditions.cpp:1392-1400`). |
| `LocationHasKeyword` takes a form | It reads `editorID` only (`Conditions.cpp:2030-2036`). |
| `IsEquippedHasKeyword` covers weapon and armor | It looks at equipped weapons only (`Conditions.cpp:977-996`). |
| `FactionRank` is -1 for a non member | It is false for a non member and compares rank 0 for any member (`Conditions.cpp:1551-1565`). |
| A numeric value of type `ActorValue` reads the actor value | It reads 0 (`Conditions.cpp:97-98`). |
| `SubmergeLevel` runs from 0 to 1 | It is the water height minus the actor's height, in game units (`Conditions.cpp:2445-2457`). |
| `IsBlocking` and `FallDistance` read the graph variables `IsBlocking` and `FallDistance` | They read the actor's `wantBlocking` and the graph variable `fFallDistance` (`Conditions.cpp:1344`, `Conditions.cpp:2682`). |
| `CurrentFurniture` tests a furniture form | With a form it is always false; without one it is true while any furniture is used (`Conditions.cpp:2086-2102`). |
| `variants.mode: sequential` cycles 0, 1, 2 per actor | See Variants above. |
| `customBlendTimeOnLoop`, `customBlendTimeOnEcho`, `requiredProjectName`, `overrideAnimationsFolder` are settings | They are read and nothing acts on them (`Hooks.cpp:10327-10331`, `ReplacerMods.cpp:8-12`). |

Two defaults worth knowing: a `trackFilter` without `mode` is additive (`ReplacerMods.h:194`), and `interruptible` is false, so a submod holds its clip until the next loop unless its config says otherwise.
