# Building

[Back to the README](../README.md)

Everything needed to build is in this repository. You install one thing, the .NET 8 SDK or a later one. GitHub Actions builds with the .NET 8 SDK on every push, so that minimum stays tested.

```
dotnet build FO4AnimationPreviewer.sln -c Release
```

The exe lands in `bin\Release\net8.0-windows\win-x64`. The first build downloads its NuGet packages (OpenTK, BulletSharp, NAudio, SharpZipLib, LZ4, miniball, the Roslyn packages the generator uses, and the .NET runtime packs), so it needs a network connection once.

Windows x64 only. Visual Studio is not required.

## What is in the repository

| Path | Contents |
|---|---|
| `src` | The previewer itself |
| `engine` | The renderer and file readers it is built on, as source. See [engine/README.md](../engine/README.md). |
| `native` | Source of the C++/CLI DDS wrapper. See [native/README.md](../native/README.md). |
| `lib` | The built DDS wrapper and the Microsoft C++ runtime files that ship with the program |
| `particle-fixtures` | Small NIF files written for the particle tests |
| `scripts` | Packaging scripts |
| `docs`, `licenses` | These pages and the third-party license texts |

`dotnet build` compiles `src` and everything under `engine`. The DDS wrapper in `lib` is the only prebuilt part. It is C++/CLI, which the .NET SDK cannot compile, so a built copy is checked in and its source sits beside it in `native`. Rebuild it only if you change it. The Microsoft C++ runtime files it needs are in `lib\crt` and are copied beside the exe by the build.

## Portable folder

```
.\scripts\build-portable.ps1
```

This publishes a self-contained build to `Portable`, adds the C++ runtime, licenses, docs and particle fixtures, writes a SHA-256 manifest and verifies it. If `Portable` already exists, your scenes, presets and settings are carried over and the old folder is kept under `verification\package-builds`.

`.\scripts\build-portable.ps1 -Public -Output <folder>` builds the copy that gets released. It always uses the floor textures in `src\resources`.

GitHub Actions (`.github/workflows/build.yml`) builds every push to `main`, every pull request and every version tag of the form `v1.2.3`, and can be started by hand on any branch. Pushing a tag such as `v0.2.0` also attaches the portable zip to a release and stamps that version into the build. A tag with anything after the three numbers, such as `v0.2.0-rc1`, makes a prerelease.

Before pushing a version tag, add a section for the version to [docs/changelog.md](changelog.md). The release notes are that section. Without one, the release uses GitHub's generated notes.

`scripts\build-portable.ps1` finishes by running `scripts\verify-portable.ps1`, which checks every file against the manifest. To confirm the folder works by itself, run the packaged exe with `--self-test`, or with `--fo4-ui-smoke` against an installation. In a package `--ci-test` reports its particle suite as failed, because that suite reads fixtures from the source tree.

### Floor textures

`src\resources\testgrid_*.dds` are grid textures generated for this project. To use your own, put files with the same three names in `src\resources\local`. That folder is ignored by git, and a normal build picks it up automatically.

## Source map

| File | Contents |
|---|---|
| `src\MainWindow.cs` | The window's shared parts: playback, queue, sounds, effect dialogs, scene files and the capture tools |
| `src\MainWindowFo4Ui.cs` | Every control and the layout |
| `src\MainWindowFo4Session.cs` | Opening data, the record lists, sessions and scenes, the Loaded sources list |
| `src\MainWindowFo4Library.cs` | The animation library tree |
| `src\MainWindowFo4Actor.cs` | Skeleton and body per clip, the scene rebuild, clip selection, the camera controls |
| `src\MainWindowFo4Weapon.cs` | The weapon panel |
| `src\MainWindowFo4Smoke.cs` | Switch dispatch and `--fo4-ui-smoke` |
| `src\Scene*.cs`, `Fo4Scene*.cs` | Scene assembly, the Fallout 4 actor, the weapon rig, the first person camera |
| `src\Animation.cs`, `Fo4Anim*.cs` | Clip decoding, Fallout 4 events, the rig index, the queue timeline |
| `src\Fo4Weapon*.cs`, `Fo4Records.cs`, `Fo4Subgraph.cs` | Weapon assembly from object mods, and the animation folder lookup |
| `src\Fo4Npc*.cs`, `MainWindowFo4Npc.cs` | NPC looks: the record reading (`Fo4NpcLook.cs` over the engine's record model, `Fo4NpcEngine.cs`), the rules taken from the game (`Fo4NpcRules.cs`), the head built from a record (`Fo4NpcFace.cs`, `Fo4NpcFaceTextures.cs`), body weights (`Fo4NpcBody.cs`), the scene side (`Fo4NpcScene.cs`), `--npc-inspect` and the picker |
| `src\Assets.cs`, `Mo2Instance.cs`, `Archive*.cs` | The virtual file system, Mod Organizer 2 instances, BA2 load order |
| `src\ClipCatalog.cs` | Clip classification, Open Animation Replacer folders, the override lookup |
| `src\Records.cs` | Plugin records |
| `src\Effects.cs`, `Particle*.cs`, `Nif*.cs` | Effect resolution and the particle simulator, from the Skyrim tool |
| `src\Smp*.cs`, `Precision*.cs`, `Bfco.cs` | Skyrim features kept as code and tests. The window has no controls for them. |
| `engine\FO4_Base_Library\Render.vb` | The viewport, shaders, lighting and camera |

## Tests

The checks are built into the exe. See [Command line](command-line.md).

```
cd bin\Release\net8.0-windows\win-x64
"FO4 Animation Previewer.exe" --ci-test
```

`--ci-test` runs every check that needs only the files in this repository. It is what GitHub Actions runs.

`--fo4-ui-smoke <MO2 instance or Data folder> out=<folder>` drives the window against a real installation and writes pictures and a JSON of what the controls showed. Look at the pictures: a passing run only proves the checks it makes.

Some checks read a folder of mods, named by the `FO4_PREVIEW_TEST_MODS` environment variable or by the first line of a `test-mods.txt` file at the repository root (git ignores that file). A check whose files are missing reports that it was skipped.

Every tool and test switch runs off-screen and never takes the keyboard focus. `--show` keeps such a run on screen.

## Code style

The previewer source is written dense, with long lines and few blank lines. The engine is VB.NET with Spanish comments. Match the file you are in.
