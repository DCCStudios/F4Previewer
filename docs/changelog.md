# Changelog

Each release has a section headed by its version number. The release workflow copies the section into the GitHub release notes. Write the section before pushing the version tag. A bullet may wrap onto lines indented by two spaces.

## 0.1.0

First Fallout 4 version, ported from SSE Animation Previewer 0.6.0.

- **Fallout 4 data.** Opens a Data folder, a mod folder or a Mod Organizer 2 instance with its profile's mods, plugins and BA2 archives.
- **Animation library.** Clips are grouped by actor, third or first person, and category. Open Animation Replacer submods are listed with their priorities. The tree is built as folders open.
- **Skeleton per clip.** A clip plays on the rig it was made for: human, first person, power armor or a creature.
- **Weapons.** A weapon is assembled from its record and object mods, with one list per attach point. Its magazine, bolt and other bone-named parts follow the clip.
- **Clips for a weapon.** The library can be limited to the folders the game searches for a weapon, and a clip lists the weapons that play it.
- **First person camera.** Looks through the skeleton's Camera node, with a viewmodel FOV slider (30 to 140) and a world FOV.
- **Annotations.** Fallout 4 spans stay lit while they are in effect: bone culls, animation objects, the reload state.
- **Removed.** The Skyrim-only controls: MCO and BFCO queue hand-over, conditional DAC triggers, True PBR, holster node, HDT-SMP, Precision, body weight, head part and hair colour lists, the animated camera list.
