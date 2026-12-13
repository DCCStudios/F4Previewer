# Animation library

[Back to the README](../README.md)

The library lists every `.hkx` animation clip in the mounted files, loose or inside a BA2.

## How clips are grouped

Clips at their normal paths are grouped by where the winning file comes from:

- **Vanilla / loose** holds the base game's clips: its own archives and loose files in the Data folder.
- Each mod that supplies clips has a group named after its folder, listed in name order after Vanilla / loose and OAR. Inside it:
  - **Replaces vanilla** holds the clips that take the place of a file in the base game's archives (`Fallout4 - *.ba2`, `DLC*.ba2`). The clip's tooltip says so.
  - **New animations** holds the clips at paths the base game does not have.

Below those the folders are the same as under Vanilla / loose.

1. **Actor**: the folder under `meshes\actors`, such as `Character`, `PowerArmor`, `Deathclaw` or `DLC03\FogCrawler`.
2. **View**: `3rd person` or `1st person`. A clip is first person when a folder on its path has `1stPerson` in its name.
3. **Category**: the folders under `Animations`, one level per folder, such as `Weapon` then `HuntingRifle` then `Player`.

**OAR** holds Open Animation Replacer clips: mod, then submod (highest priority first), then a variants folder when the submod has one. Selecting a mod or a submod shows its `config.json` in the Clip & source tab. A submod that is disabled is listed with `[disabled in OAR]`. Picking a file of a submod plays that file as it is, and the OAR tab says whether it is the one that would play for the clip it replaces.

Each folder shows how many clips are under it. A folder's rows are created when you open it, so a load order with tens of thousands of clips opens at once.

## Search

Type in the box above the tree. Every word must be in the clip's path, mod, submod, actor or view. With 300 clips or fewer left, the whole result is opened.

## Selecting a clip

Click a clip to load and play it. The program:

- finds the skeleton the clip was made for (see below),
- switches the body to the first person arms for a first-person clip and back for a third-person one,
- switches the race when the clip belongs to another actor,
- sets **Step FPS** to the clip's own frame rate.

The playing clip's row is green. It is orange when an Open Animation Replacer submod replaces the clip under the actor state set in the OAR tab, and the file that submod plays is marked blue. Hover a clip for the submods that can replace it. With **Play what OAR would play** ticked in the OAR tab, the viewport plays the winning file in place of the clip you picked. See [Open Animation Replacer](open-animation-replacer.md).

An additive clip (a sighted or pitch offset) shows a list beside its name: pick a base clip there to lay the offsets over it.

### Paired animations

A paired animation is two clips, one per actor: a kill move, a throw, a block and counter. The vanilla files are in a `paired` folder and are named `<pair>_attackerlead.hkx` or `<pair>_lead.hkx` for one actor and `<pair>_victim.hkx` for the other.

Select either half and the other half plays with it on a second actor. **Partner** under the timeline turns the second actor off and on. The Clip & source tab names the partner clip and both `SyncAnimOffset` values.

- The second actor is a generic actor of the chosen race and sex, with no armor and no weapon.
- A first-person lead clip (the player's arms, under `_1stPerson\Animations\Paired`) pairs with the third-person victim clip. Turn on the first person camera to see the move as the player does.
- The two actors are placed as the game places them: the partner sits at inverse(own offset x own root motion) x (partner offset x partner root motion). The game steers the actors to that pose over the first half second; the previewer shows the pose itself from the first frame.
- The game reads the offsets from `Meshes\AnimTextData\SyncAnimData\ResolvedSyncAnimData.txt`. The previewer reads the copy inside each clip, which holds the same numbers in the vanilla files. A new pair needs an entry in that text file to be placed in game.
- A pair with a creature (a deathclaw, Dogmeat) keeps its other half in that creature's folder and is not paired up.
- The queue plays one actor.

### Which skeleton

The first match wins:

1. the nearest folder above the clip that has `characterassets\skeleton.hkx`, when the clip fits that rig,
2. the rigs named by the behavior character files in that actor's folder,
3. the same two steps with a DLC folder removed from the path,
4. the one rig whose name equals the name stored in the clip,
5. the human rig by the words in the path, or the power armor rig for a clip too large for the human one.

The Clip & source tab names the skeleton that was picked and how many of the clip's tracks drive a bone of it. When no loaded race uses that skeleton, the clip plays on the bare skeleton with the bones drawn.

## Clips for a weapon

**Clips for this weapon** in the Weapon tab limits the library to the folders the game searches for that weapon. A bar above the tree says so, and **Show all** brings the rest back. See [Weapons and attachments](weapons.md).

## Your own files

Drop `.hkx` files or folders on the library, or use **Add HKX…**. Dropped files are kept in the library and in the session.

## Queue

Right-click a clip or a folder and choose **Add to queue**, or drag it into the Queue tab. Ctrl+click and Shift+click pick several rows. See [Animation queue](animation-queue.md).
