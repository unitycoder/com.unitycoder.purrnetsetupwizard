<img src="https://img.shields.io/badge/VibeCoded-100%25-green" alt="AI Generated Content"/>

# PurrNet Setup Wizard

<img width="1059" height="714" alt="image" src="https://github.com/user-attachments/assets/dd4f44bb-24d5-43c8-8dfc-686b44595836" />

An independent Unity editor extension for planning and checking multiplayer setup. It is not an official PurrNet product.

## Installation

### Install from GitHub (recommended)

1. Open **Window > Package Manager** in Unity.
2. Click the **+** button (or **Install** in newer Unity versions) and select **Add package from git URL** (or **Install package from git URL**).
3. Paste the following URL:

```text
https://github.com/unitycoder/com.unitycoder.purrnetsetupwizard.git
```

4. Click **Add** or **Install** and let Unity import the package.
5. Open **Tools > PurrNet Setup Wizard**.
6. Open and save the scene you want to configure, confirm it in the wizard, and select your game profile. Install PurrNet from the wizard if it is not already present.

Git must be installed and available to Unity. The wizard can be installed before PurrNet.

### Install manually (optional)

Download and extract the package ZIP, then use **Add package from disk** in Package Manager and select the package's `package.json`. If you have a `.tgz` package, use **Add package from tarball** instead.

### PurrNet dependency

The wizard targets Unity 2022.3+ and Unity 6, with PurrNet 1.26.1 (stable release dated 2026-12-02) as its documentation reference. It requests the official moving stable Git branch, not the prerelease branch:

```
https://github.com/PurrNet/PurrNet.git?path=/Assets/PurrNet#release
```

Git must be installed. Restart Unity and Hub after installing Git if necessary. If PurrNet was imported into Assets rather than installed through UPM, update the existing copy manually; do not install a second copy alongside it. If Unity caches the Git revision, use its Package Manager Update command. For reproducible builds, pin a tested PurrNet tag or commit once your setup works.

## Workflow

The left side displays the checklist and the right side shows one step at a time. Back/Next navigates, while First incomplete step jumps to the first unresolved item. Incomplete steps can be left for later. Revalidate refreshes the scene scan; it also refreshes periodically while the window is open.

| Step | What it does |
| --- | --- |
| Game profile | Confirm the active scene; select new/existing game, genre, hosting, platform(s), avatar, movement authority, Steam release, networking route and player count. |
| Install PurrNet | Detect the loaded package, show its version where available, install/update via UPM. |
| Network manager | Detect zero, one or multiple managers across loaded scenes; create one when missing. |
| Transport | Check assignment and active state, suggest a transport, add/assign it if recognized; inspect exposed endpoint settings. |
| Network rules | Check assignment and offer a recommended existing preset. Review permissions manually. |
| Player prefab | Select an existing prefab or create a test capsule. Check for NetworkIdentity-derived components and preplaced player instances. |
| Prefab registry | Create/assign a registry asset if recognized; look for a player reference. Use the native registry inspector for regeneration. |
| Player spawning | Find recognized spawners, assign a player prefab if supported, create empty spawn points and guide their assignment. |
| Movement sync | Check for transform/rigidbody sync and a recognized Owner Auth setting; guide prediction separately. |
| Ownership and input | Offer NetworkOwnershipToggle and instructions for camera, input and audio isolation. |
| Gameplay state | Explain SyncVar, RPCs and genre-specific authoritative state. Copy a minimal SyncVar example. Existing-game mode adds a script inventory and migration checklist. |
| Connection flow | Explain roles, startup flags, relay/Steam/direct hosting, build scene list and optional lobby flow. |
| Multiplayer testing | Confirm independent peers, late joins, disconnects, authority and realistic network tests. |
| Review and deployment | Jump to incomplete steps, copy a text report, reset confirmations. |

## Profile examples

- Casual co-op: listen server or relay, owner-driven movement if trust is acceptable.
- Competitive: dedicated server or listen server during prototyping; server-driven movement or prediction.
- Racing: choose server authority or prediction where competitive physics and lap times matter.
- Survival: prioritize authoritative inventories, resource depletion and shared world persistence.
- Social simulation: owner-driven avatars can be sufficient; validate shared interactions and persistent state.
- Strategy: choose no avatar if appropriate; synchronize validated commands and game state.

The selected player count is a planning target, not a server-capacity guarantee or a setting automatically written to the transport.

## Validation and safety

- `OK` indicates an editor check or a manual confirmation; `?` indicates review required, `!` missing/incomplete, and `N/A` an intentionally skipped step.
- The window scans loaded scenes, not every scene asset. Open the bootstrap scene together with relevant additive scenes. Progress is tracked by active scene GUID and stored in `ProjectSettings/PurrNetSetupWizard.asset`. Save untitled scenes before starting. After Save As, the wizard requests scene confirmation and offers to copy another scene profile (choices and player prefab, not validation confirmations).
- Scene changes use Unity Undo when practical. Prefab asset modifications, generated assets, package installation and Player Settings changes are not guaranteed undoable. Commit your project first. Generated assets go under `Assets/PurrNetWizard`.
- The wizard uses reflection and serialized field discovery rather than a hard dependency on PurrNet. It only assigns a recognized, compatible top-level object reference. Unsupported layouts fall back to native inspector instructions and manual confirmation. Recognition of custom or optional PurrNet components is best-effort.
- The registry check looks for a serialized reference; it does not prove consistent IDs or complete registration. Indirect or scene-scoped registries can be explicitly confirmed after manual inspection.
- The test capsule is deliberately minimal and has no gameplay movement, camera or input. It is not a full playable character. Configure movement on an actual prefab, or implement prediction using PurrDiction.
- The wizard does not automatically implement gameplay, Steam/relay configuration, player ownership, lobby flows, scene transitions, prediction, authentication or server deployment. The test checklist is manual. Reset confirmations and repeat tests after relevant changes.
- The global build scene list check is advisory; Unity 6 Build Profiles may override it.
- This version was statically reviewed but has not been compiled or run inside Unity. Field detection and setup shortcuts require verification with your installed version.

## Official documentation

- [Installation](https://purrnet.dev/docs/getting-started/installation-setup)
- [Minimal setup](https://purrnet.dev/docs/getting-started/getting-started)
- [Network Manager](https://purrnet.dev/docs/systems-and-modules/network-manager)
- [Network Rules](https://purrnet.dev/docs/systems-and-modules/network-manager/network-rules)
- [Network Prefabs](https://purrnet.dev/docs/systems-and-modules/network-manager/network-prefabs)
- [Network Transform](https://purrnet.dev/docs/plug-n-play-components/network-transform)
- [PurrDiction](https://purrnet.dev/docs/client-side-prediction)
- [Full game guides](https://purrnet.dev/docs/full-game-guides)
- [PurrNet repository](https://github.com/PurrNet/PurrNet)

## Direct hosting, Steam and WebGL

Steam distribution is independent of transport. For a native self-hosted game choose Dedicated server + Direct. For native and WebGL clients select Desktop And Web; assign Composite Transport to the manager, then add and assign UDP and Web Transport in its list. Native clients normally prefer UDP; WebGL needs WebSocket (WSS when served over HTTPS). Steam-only networking requires a Steam integration; the public Purr relay is development-only.

## First movement test

For a trusted owner-driven prototype, enable Owner Auth on the network transform and gate the controller, input, camera and listener to the local player. Edit child references in Prefab Mode. Defer the gameplay-state step if you only need a movement test; it stays incomplete for release. Follow the connection instructions for an editor host and standalone client, then test a dedicated server separately if that is your production architecture.

## Upgrading

For Git installations, select PurrNet Setup Wizard in Unity Package Manager and use **Update** if available. If Unity does not fetch the latest Git revision, remove the package and reinstall it using the same Git URL. For manual installations, replace the old package with the same package name. Existing per-scene plans and GUIDs are retained. The legacy Relay and Steam hosting choices migrate to Listen Server with the corresponding networking route; review those choices if you intend a dedicated server. New validation items may require confirmation. Copying a profile intentionally resets confirmations.


## Adding multiplayer to an existing game

In Game profile choose **Adding multiplayer to an existing game**. Existing profiles from older releases request this choice once. Your player prefab and existing architecture choices remain intact; selecting only the new starting-point option preserves unrelated manual checks.

1. Back up or duplicate the original scene. Select the player prefab asset from Project. For normal PlayerSpawner use, remove the original player instance from the multiplayer scene after applying desired overrides and checking references. Keep the prefab asset. The wizard detects linked instances (including inactive instances and recognized variants) in loaded scenes, and offers individually confirmed, Undo-supported removal of outermost instances in the active scene. Nested instances and other loaded scenes require manual inspection. Unpacked objects and custom spawners are not reliably detectable. Custom preplaced scene avatars are supported as a manual exception; do not combine this with an enabled built-in spawner.
2. Stop legacy player creation and update references from the old player to the spawned local player's components. Recheck the prefab registry, especially if it is generated from scene references. Gate input, camera and controller as appropriate for the selected authority model.
3. For the first movement test, temporarily isolate unrelated shared gameplay. Keep the required scene and movement dependencies. The wizard will not disable or rewrite scripts automatically.
4. In Gameplay state, review the script roles and optionally scan project MonoBehaviours under Assets in loaded scenes and the chosen prefab. The inventory groups by type and offers selection shortcuts; it shows up to 40 types per scope and is not source-code analysis. Imported assets may appear; package scripts and unattached scripts are not included. Rescan after changes.
5. Keep local-only scripts local, run shared decisions on the server, and display replicated state on peers. Migrate one system at a time; ensure host execution is not duplicated and preserve offline behavior explicitly if needed. The movement-test preparation and full script review are separate manual confirmations, and deferring gameplay state still leaves release work incomplete.

The wizard cannot know whether removing a scene object breaks serialized references, event subscriptions, or game-specific dependencies. Confirm each deletion, inspect the Console, and run independent client tests. Scene scans are editor-only; no runtime behavior is generated by this update.
