# First person camera

[Back to the README](../README.md)

The **Camera** tab on the right holds the first person view and the orbit camera options.

## First person build and first person camera

These are two things.

- The **first person build** is the body: the `_1stPerson` skeleton with the first person arms and the weapon's first-person models. Selecting a first-person clip switches to it. **First person arms** in the Character tab switches by hand.
- The **first person camera** is the view: the camera sits on the skeleton's `Camera` node and takes that node's animated transform every frame, so the camera motion a reload clip carries shows.

The controls below are enabled only in a first-person build.

## Controls

**First person camera** looks through the Camera node. Unticked, the orbit camera shows the arms from outside, exactly where you left it: the orbit focus, distance and angles are not touched while the first person camera is on.

**Viewmodel FOV** is the field of view the arms and weapon are drawn with, the game's `fDefault1stPersonFOV`. The slider runs from 30 to 140, starts at 80, and the picture follows it while you drag. The number is shown above the slider.

**World FOV (floor and sky)** is the field of view of everything else, 80 by default. In first person the game draws the world with the first-person FOV setting too (see below); 70, the game's `fDefaultWorldFOV`, is the third-person value. It changes how the floor grid and the background sit behind the weapon.

Both values mean what they mean in the game: the horizontal angle of a 16:9 picture. The vertical angle depends on the number alone (80 is 50.5 degrees, 70 is 43.0), so a wider viewport shows more to the sides and a narrower one less. At 4:3, 80 is about 64 degrees across. This rule was read from the game executable (1.10.163), which builds the frustum as `top = tan(fov/2) * 9/16` and `right = top * width/height`, and draws the first-person model with a second camera that uses the first-person FOV through the same formula. The note under the controls gives the angle across the current viewport.

For a picture that matches the game, give the viewport the shape of your game resolution.

**Use first person camera for first-person clips** is on by default. With it on, selecting a first-person clip turns the camera on, and selecting a third-person clip turns it off again if the clip turned it on. With it off, you tick the box yourself.

**Camera shake** applies the clip's `CameraShake` annotations to the first person camera. It is on by default. The note under the controls shows the shake that is running, and says when the clip is in an animated camera span.

## What the game does with the camera

This section follows a pass over the game executable (Fallout4.exe 1.10.163).

**Camera node.** Every frame the game copies the full world transform of the camera under the skeleton's `Camera` node: rotation and position, with no multiplier, no limit and no ini switch. `bApplyCameraNodeAnimations` is a third-person setting and has no effect in first person. The previewer does the same.

**World FOV in first person.** In first person the game writes `fDefault1stPersonFOV` into the world FOV every frame, so with stock settings the floor, the sky and the weapon all use 80. `fDefaultWorldFOV` (70) is used only in third person. That is why World FOV starts at 80. The two boxes stay separate because the console can set the two FOVs apart.

**Camera Control.** The first-person skeleton has a `Camera Control` bone beside `Camera`. Each frame the game adds that bone's local Z position, in degrees, to both FOVs, and the previewer does the same before it turns the setting into an angle. Of the 2,512 first-person clips in the stock game data (base game and DLC), 318 move it: 215 sighted clips by up to -7.5 (most by -5.5, a slight zoom in), 78 sprint clips by +2.9 to +9.9, the Pip-Boy clips by about -56 (the Pip-Boy zoom), and `UseStimpakOnTarget` and `UseRepairKit` by -31.8. The bone's X and Y drive a screen effect in game, which the previewer does not draw.

**Camera shake.** `CameraShake.<a>,<b>,<c>` shakes the camera. `a` is the strength, `b` how many seconds the shake lasts (1.25 when it is 0 or left out), and `c` scales the distance at which it is felt (1 when left out). Nothing happens unless `a` is above 0, and a bare `CameraShake` does nothing. The first number can hold a dot, as in `CameraShake.1.2,0.4,0.1`.

The strength depends on the distance from the camera to the actor. The shake has the full strength `a` up to max(2000 x a, 300) units, then fades to nothing over the next 2500 x a units, and `c` multiplies both distances. The strength is capped at 1. For the actor's own clip the distance is eye height, about 120 units, so `CameraShake.0.9,0.5` (stagger and recoil clips) shakes at 0.9 for half a second, and `CameraShake.0.4,0.35,0.1` (the Ripper) shakes at 0.24.

The motion is the rotation of the one node in `Meshes\Actors\Character\CameraShake.nif`: a 3.33 second loop of up to about 2 degrees on each axis. Each of its three angles is multiplied by the strength, and the result is applied on top of the camera's rotation. Over the last 0.25 seconds the shake fades out. A new `CameraShake` replaces one that is still running.

The shake turns the camera that the whole first-person picture is drawn with, so the floor, the sky, the arms and the weapon all move on screen together. This is inferred from two facts read in the executable: the shake is multiplied into the camera's rotation, and the pass that draws the arms copies that rotation while the arms themselves are posed from the unshaken `Camera` node. In game the shake signal runs on a clock that the annotation does not restart, so the exact wobble differs from one play to the next. The previewer starts the signal at the annotation instead, so scrubbing to a time always gives the same picture. In a looping clip, a shake that starts near the end carries on after the wrap. The order in which the NIF's three angles become pitch, roll and yaw is inferred from the camera's axes (X right, Y forward, Z up), not read from the executable.

**Animated camera.** `StartAnimatedCamera.<node>` makes the game leave first person. It switches to an animated camera that follows `<node>` on the third-person skeleton, blending in over about half a second, until `EndAnimatedCamera`. The previewer keeps the first person view and says in the note under the controls that the game switches camera there. `StartAnimatedCameraDelta` acts only while an animated camera is already running, so from first person it does nothing.

**Known and not applied.** These annotations change the look pitch or the game's camera state, and a level preview has neither: `CameraOverrideStart`, `CameraOverrideStop`, `ZeroOutCameraPitch`, `PitchOverrideStart`, `PitchOverrideEnd`, `EnablePACameraAdd`, `DisablePACameraAdd`. `AnimatedCameraEnd` has no handler in the game and does nothing there either.

## What is saved

The camera tick box, both FOV values and the first-person clip option are kept in `viewer-settings.json` and restored at the next start. A saved scene also stores the tick box and both FOV values, and loading the scene applies them.

The Camera shake tick box is kept in `viewer-settings.json` and in a saved scene too. Settings saved before World FOV started at 80 keep the 70 they stored.

## Limits

- The animated camera and the pitch annotations listed above are reported, not applied.
- While aiming, the game moves the eye by the weapon's zoom data camera offset. The previewer does not do that yet.
- The game moves the arms with the weapon's sighted state, sprint and sway. None of that runs here. You see the clip as authored.
- The game clips the first-person model at `fNear1stPersonDistance` (1 unit unless your ini changes it). The previewer uses its own near plane, so a part closer than 1 unit to the camera can show here and be cut in game.
