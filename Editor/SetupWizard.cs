using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.PackageManager.Requests;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Client = UnityEditor.PackageManager.Client;

namespace Unitycoder.PurrNetSetupWizard
{
    public sealed class SetupWizard : EditorWindow
    {
        const string Docs = "https://purrnet.dev/docs/";
        const string ManagerDocs = Docs + "systems-and-modules/network-manager";
        const string IdentityDocs = Docs + "systems-and-modules/network-identity";
        const string TransportDocs = Docs + "systems-and-modules/transports";
        const string TransformDocs = Docs + "plug-n-play-components/network-transform";
        readonly string[] titles = { "Game profile", "Install PurrNet", "Network manager", "Transport", "Network rules", "Player prefab", "Prefab registry", "Player spawning", "Movement sync", "Ownership & input", "Gameplay state", "Connection flow", "Multiplayer testing", "Review & deployment" };
        enum Status { Missing, Review, Done, Skipped }
        sealed class Result
        {
            public Status status;
            public string message;
            public bool Ready => status == Status.Done || status == Status.Skipped;
        }
        PurrApi api;
        ScenePlan plan;
        string scope;
        string confirmedScene;
        ScenePlan previousPlan;
        Component[] managers = Array.Empty<Component>();
        Component[] spawners = Array.Empty<Component>();
        GameObject[] scenePlayers = Array.Empty<GameObject>();
        MonoBehaviour[] legacySceneScripts = Array.Empty<MonoBehaviour>();
        MonoBehaviour[] legacyPrefabScripts = Array.Empty<MonoBehaviour>();
        bool auditScanned;
        bool scenePlayersDirty = true;
        bool ExistingGame => plan.projectStart == ProjectStart.ExistingGame;
        Component manager => managers.Length == 1 ? managers[0] : null;
        GameObject player => PurrApi.Player(plan);
        Vector2 scroll, sidebarScroll;
        AddRequest install;
        string notification;
        double nextRefresh;
        bool refresh = true;
        [MenuItem("Tools/PurrNet Setup Wizard")]
        public static void Open()
        {
            var w = GetWindow<SetupWizard>();
            w.titleContent = new GUIContent("PurrNet Setup Wizard");
            w.minSize = new Vector2(740, 460);
            w.Show();
        }
        void OnEnable()
        {
            api = new PurrApi();
            titleContent = new GUIContent("PurrNet Setup Wizard");
            EditorApplication.hierarchyChanged += Invalidate;
            EditorApplication.projectChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
            refresh = true;
        }
        void OnDisable()
        {
            EditorApplication.hierarchyChanged -= Invalidate;
            EditorApplication.projectChanged -= Invalidate;
            Undo.undoRedoPerformed -= Invalidate;
        }
        void Invalidate() { refresh = true; scenePlayersDirty = true; Repaint(); }
        void OnInspectorUpdate()
        {
            if (EditorApplication.timeSinceStartup >= nextRefresh) { refresh = true; Repaint(); }
            if (install != null && install.IsCompleted)
            {
                notification = install.Status == UnityEditor.PackageManager.StatusCode.Success ? "Package added. Unity may reload scripts now." : "Package installation failed: " + (install.Error?.message ?? "Unknown error");
                install = null;
                api = new PurrApi();
                Invalidate();
            }
        }
        void Refresh()
        {
            if (PrefabStageUtility.GetCurrentPrefabStage() != null && plan != null) return;
            var scene = SceneManager.GetActiveScene();
            string key = string.IsNullOrEmpty(scene.path) ? "unsaved:" + scene.handle : AssetDatabase.AssetPathToGUID(scene.path);
            if (plan == null || (scope != key && !EditorApplication.isPlayingOrWillChangePlaymode))
            {
                previousPlan = plan;
                scope = key; plan = WizardState.instance.Get(key); scroll = Vector2.zero;
                confirmedScene = null;
                refresh = true; scenePlayersDirty = true; auditScanned = false;
            }
            if (refresh)
            {
                managers = PurrApi.SceneComponents(api.ManagerType);
                spawners = PurrApi.SceneComponents(api.SpawnerType);
                if (scenePlayersDirty) { scenePlayers = FindScenePlayers(player); scenePlayersDirty = false; }
                refresh = false;
                nextRefresh = EditorApplication.timeSinceStartup + 2;
            }
        }
        static Result R(Status s, string m) => new Result { status = s, message = m };
        Result Check(bool value, string good, string bad) => R(value ? Status.Done : Status.Missing, value ? good : bad);
        Result Manual(string key, string text) => R(plan.Has(key) ? Status.Done : Status.Review, plan.Has(key) ? "Manually confirmed: " + text : text);
        bool NoAvatar => plan.avatar == Avatar.NoAvatar;
        string Preset => plan.kind == GameKind.Competitive || plan.movement == Movement.ServerDriven || plan.movement == Movement.Prediction ? "ServerStrict" : "ServerOwner";
        Object Rules => PurrApi.Read(manager, api.RulesField(manager));
        Object Registry => PurrApi.Read(manager, api.PrefabsField(manager));
        Component Transport => PurrApi.Read(manager, api.TransportField(manager)) as Component;
        Component Spawner => spawners.Length == 1 ? spawners[0] : null;
        bool RegistryHasPlayer => player && PurrApi.References(Registry, player);
        Result Validate(int i)
        {
            if (i == 0) return Check(plan.configured && plan.projectStart != ProjectStart.NotSelected, "Game profile saved.", "Choose the game profile and confirm it.");
            if (i == 1) return Check(api.Installed, "PurrNet loaded: " + api.Version, "Install PurrNet and allow Unity to compile.");
            if (!api.Installed) return R(Status.Missing, "Install PurrNet first.");
            if (i == 2)
            {
                if (managers.Length != 1) return R(Status.Missing, managers.Length == 0 ? "No NetworkManager found in loaded scenes." : "Multiple NetworkManagers found in loaded scenes. Resolve duplicates.");
                return Check(PurrApi.Enabled(manager), "One enabled NetworkManager found: " + manager.name, "Enable the NetworkManager and its GameObject.");
            }
            if (i >= 3 && i <= 8 && !manager) return R(Status.Missing, "Resolve NetworkManager setup first.");
            switch (i)
            {
                case 3:
                    if (api.TransportField(manager) == null) return Manual("transportManual", "Verify the assigned transport in the NetworkManager Inspector (unknown field layout).");
                    if (!Transport || !PurrApi.Enabled(Transport)) return R(Status.Missing, "Assign an enabled transport to the manager.");
                    var desired = api.DesiredTransport(plan);
                    if (int.TryParse(PurrApi.Scalar(Transport, SerializedPropertyType.Integer, "serverPort", "port"), out int port) && (port < 1 || port > 65535)) return R(Status.Missing, "Transport port is outside the valid range 1-65535.");
                    if (plan.route == Route.SteamNetworking && (plan.Web || plan.Mobile)) return R(Status.Missing, "Steam-only networking is incompatible with the selected targets. Choose direct or mixed networking.");
                    if (desired != null && desired.IsInstanceOfType(Transport) && api.RequiredTransports(plan).Length > 1)
                    {
                        var refs = PurrApi.TransportReferences(Transport);
                        var missing = api.RequiredTransports(plan).Where(n => { var t = api.TransportType(n); return t == null || !refs.Any(c => t.IsInstanceOfType(c)); }).ToArray();
                        if (missing.Length > 0) return R(Status.Missing, "Composite: could not verify list entries for " + string.Join(", ", missing) + ". Add them; if using a custom layout, inspect it manually.");
                        return Manual("transportManual", "Composite list contains the expected transports. Verify client priority, platform availability and endpoints.");
                    }
                    if (desired != null && desired.IsInstanceOfType(Transport) && (plan.route == Route.PurrRelay || plan.route == Route.SteamNetworking)) return Manual("transportManual", "Verify relay/Steam integration, assigned transport and endpoint configuration.");
                    if (plan.Web && Transport.GetType().Name.Equals("UDPTransport", StringComparison.OrdinalIgnoreCase)) return R(Status.Missing, "UDP alone cannot serve WebGL clients. Assign Web or Composite Transport.");
                    if (desired == null || !desired.IsInstanceOfType(Transport)) return Manual("transportManual", "Assigned: " + Transport.GetType().Name + ". Confirm this is suitable for the chosen platform and hosting.");
                    return R(Status.Done, "Assigned: " + Transport.GetType().Name + ". Endpoint still needs a connection test.");
                case 4:
                    if (api.RulesField(manager) == null) return Manual("rulesManual", "Verify rules in the Inspector (unknown field layout).");
                    if (!Rules) return R(Status.Missing, "Network Rules asset is not assigned.");
                    if (PurrApi.Normalize(Rules.name) == PurrApi.Normalize(Preset)) return R(Status.Done, "Assigned recommended preset: " + Rules.name + ". Audit its settings before shipping.");
                    return Manual("rulesManual", "Assigned " + Rules.name + ". Recommended starting preset: " + Preset + ". Review custom permissions.");
                case 6:
                    if (api.PrefabsField(manager) == null) return Manual("registry", "Verify the registry and all runtime spawnable prefabs in the Inspector (unknown field layout).");
                    if (!Registry) return R(Status.Missing, "Assign a Network Prefabs asset.");
                    if (!NoAvatar && player && !RegistryHasPlayer && !plan.Has("registryIndirect")) return R(Status.Missing, "Player prefab is not directly referenced in the registry. Regenerate its list or confirm an indirect registration.");
                    return Manual("registry", "Review the registry for all runtime spawnable prefabs and identical contents in every build.");
                case 5:
                    if (NoAvatar) return R(Status.Skipped, "No player avatar selected.");
                    if (!player) return R(Status.Missing, "Select or create a player prefab asset.");
                    if (api.IdentityType == null && !plan.Has("identityManual")) return Manual("identityManual", "Verify a NetworkIdentity-derived component on the prefab.");
                    if (api.IdentityType != null && !PurrApi.HasComponent(player, api.IdentityType)) return R(Status.Missing, "Player prefab has no NetworkIdentity-derived component.");
                    return ValidateScenePlayer();
                case 7:
                    if (NoAvatar) return R(Status.Skipped, "No automatic avatar spawning required.");
                    if (!player) return R(Status.Missing, "Select a player prefab first.");
                    var placed = ValidateScenePlayer();
                    if (!placed.Ready) return placed;
                    if (scenePlayers.Any(go => go) && plan.Has("scenePlayerException"))
                    {
                        if (spawners.Any(c => c && PurrApi.Enabled(c))) return R(Status.Missing, "Preplaced avatars: remove or disable the built-in player spawner if using custom preplaced ownership. Do not use both flows.");
                        return Manual("spawn", "Verify custom preplaced avatar ownership, player assignment and disconnect cleanup.");
                    }
                    if (spawners.Length > 1) return R(Status.Missing, "Multiple recognized player spawners. Resolve or use a custom flow.");
                    if (PurrApi.SpawnPointCount(Spawner) == 0 && !plan.Has("spawnPoints")) return R(Status.Missing, "No assigned spawn points detected. Add points or explicitly confirm a custom/default spawn location.");
                    if (!plan.Has("spawnPoints")) return R(Status.Review, "Review spawn point placement and assignment.");
                    if (Spawner && PurrApi.Enabled(Spawner) && PurrApi.Read(Spawner, api.PlayerField(Spawner)) == player)
                        return Manual("spawn", "Spawner references the player prefab. Verify spawn, ownership assignment and cleanup.");
                    return Manual("spawn", "Configure a player spawner or your own spawn/ownership flow. No matching built-in setup was detected.");
                case 8:
                    if (NoAvatar || plan.movement == Movement.None) return R(Status.Skipped, "No avatar movement sync selected.");
                    if (!player) return R(Status.Missing, "Select a player prefab first.");
                    if (plan.movement == Movement.Prediction) return Manual("movement", "Implement and test predicted input/state using PurrDiction.");
                    if (!PurrApi.HasComponent(player, api.TypeOf("NetworkTransform")) && !PurrApi.HasComponent(player, api.TypeOf("NetworkRigidbody"))) return R(Status.Missing, "No NetworkTransform or NetworkRigidbody found on player prefab.");
                    var syncType = api.TypeOf("NetworkTransform");
                    var sync = syncType != null ? player.GetComponentInChildren(syncType, true) : null;
                    string ownerAuth = PurrApi.Scalar(sync, SerializedPropertyType.Boolean, "ownerAuth", "ownerAuthority", "isOwnerAuth");
                    if (bool.TryParse(ownerAuth, out bool owner) && owner != (plan.movement == Movement.OwnerDriven)) return R(Status.Missing, "Detected Owner Auth setting does not match your selected movement authority. Adjust it in the prefab Inspector.");
                    return Manual("movement", "Sync component found. Confirm authority, interpolation and controller configuration.");
                case 9: return NoAvatar ? R(Status.Skipped, "No avatar input setup selected.") : Manual("ownership", "Verify only the authorized peer drives gameplay; local input, camera and audio are not active on remote copies.");
                case 10:
                    if (plan.Has("stateDeferred") && !plan.Has("state")) return R(Status.Review, "Deferred for movement test. Return before implementing shared gameplay or shipping.");
                    if (ExistingGame && !plan.Has("legacyScripts")) return R(Status.Review, "Review existing gameplay scripts and assign execution roles before release.");
                    return Manual("state", "Implement and review synchronized persistent state, validated requests and one-shot events.");
                case 11: if (ExistingGame && !plan.Has("legacySmoke")) return R(Status.Review, "Prepare existing gameplay scripts for a safe movement-only test."); return Manual("connection", "Confirm start/stop flow, startup flags, connection errors and session/scene transitions.");
                case 12:
                    return TestKeys().All(plan.Has) ? R(Status.Done, "All multiplayer tests manually confirmed.") : R(Status.Review, "Run the multiplayer test checklist with independent peers.");
                case 13:
                    return plan.Has("deployment") && (plan.hosting != Hosting.DedicatedServer || plan.Has("serverBuild")) && plan.Has("state") && Enumerable.Range(0, 13).All(n => Validate(n).Ready) ? R(Status.Done, "Deployment checklist confirmed.") : R(Status.Review, "Review platform build settings, hosting and security before release.");
                default: return R(Status.Missing, "Unknown step.");
            }
        }
        string[] TestKeys() => new[] { "testHost", "testRemote", "testLate", "testDisconnect", "testAuthority", "testDeployment" };
        void Save() { WizardState.instance.Store(); Invalidate(); }
        void Step(int i)
        {
            var currentPlan = plan;
            int next = Mathf.Clamp(i, 0, titles.Length - 1);
            EditorApplication.delayCall += () =>
            {
                if (!this || currentPlan == null) return;
                currentPlan.step = next; scroll = Vector2.zero; Save(); Repaint();
            };
        }
        void OnGUI()
        {
            if (api == null) api = new PurrApi();
            Refresh();
            plan.step = Mathf.Clamp(plan.step, 0, titles.Length - 1);
            if (!EditorApplication.isPlayingOrWillChangePlaymode && PrefabStageUtility.GetCurrentPrefabStage() == null && (confirmedScene != scope || string.IsNullOrEmpty(SceneManager.GetActiveScene().path)))
            {
                DrawSceneGate();
                return;
            }
            var results = Enumerable.Range(0, titles.Length).Select(Validate).ToArray();
            int done = results.Count(x => x.Ready);
            EditorGUILayout.Space(8);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(10);
                GUILayout.Label("PurrNet Setup Wizard", EditorStyles.largeLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label("PurrNet " + api.Version, EditorStyles.miniLabel);
                if (GUILayout.Button("Revalidate", GUILayout.Width(90))) Invalidate();
                GUILayout.Space(10);
            }
            var bar = GUILayoutUtility.GetRect(1, 18, GUILayout.ExpandWidth(true));
            EditorGUI.ProgressBar(bar, done / (float)titles.Length, done + " / " + titles.Length + " steps ready (includes manual confirmations)");
            EditorGUILayout.LabelField("Active scene: " + SceneManager.GetActiveScene().name + " | Scan: all loaded scenes", EditorStyles.miniLabel);
            if (string.IsNullOrEmpty(SceneManager.GetActiveScene().path)) EditorGUILayout.HelpBox("Save the active scene before setup. Unsaved-scene progress uses a temporary key.", MessageType.Warning);
            if (!string.IsNullOrEmpty(notification)) EditorGUILayout.HelpBox(notification, MessageType.Info);
            if (PrefabStageUtility.GetCurrentPrefabStage() != null) EditorGUILayout.HelpBox("Exit Prefab Mode before using setup actions.", MessageType.Info);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("Play mode: editing actions are disabled. Use the live NetworkManager Inspector for connection testing.", MessageType.Info);
                Inspect("Select live NetworkManager", manager);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(212), GUILayout.ExpandHeight(true)))
                {
                    sidebarScroll = EditorGUILayout.BeginScrollView(sidebarScroll);
                    for (int i = 0; i < titles.Length; i++)
                    {
                        string mark = results[i].status == Status.Done ? "OK" : results[i].status == Status.Skipped ? "N/A" : results[i].status == Status.Review ? "?" : "!";
                        var old = GUI.backgroundColor;
                        if (i == plan.step) GUI.backgroundColor = new Color(0.55f, 0.75f, 1f);
                        if (GUILayout.Button((i + 1).ToString("00") + "  " + titles[i] + "  [" + mark + "]", GUILayout.Height(25))) Step(i);
                        GUI.backgroundColor = old;
                    }
                    EditorGUILayout.EndScrollView();
                    if (GUILayout.Button("First incomplete step")) { int index = Array.FindIndex(results, x => !x.Ready); Step(index < 0 ? titles.Length - 1 : index); }
                }
                using (new EditorGUILayout.VerticalScope(GUILayout.ExpandHeight(true)))
                {
                    scroll = EditorGUILayout.BeginScrollView(scroll);
                    GUILayout.Label("Step " + (plan.step + 1) + " - " + titles[plan.step], EditorStyles.boldLabel);
                    var current = results[plan.step];
                    EditorGUILayout.HelpBox(current.message, current.status == Status.Missing ? MessageType.Warning : current.status == Status.Review ? MessageType.Info : MessageType.None);
                    using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || PrefabStageUtility.GetCurrentPrefabStage() != null)) DrawStep(plan.step, results);
                    EditorGUILayout.EndScrollView();
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(plan.step == 0)) if (GUILayout.Button("Back", GUILayout.Height(28))) Step(plan.step - 1);
                        GUILayout.FlexibleSpace();
                        using (new EditorGUI.DisabledScope(plan.step == titles.Length - 1))
                        {
                            if (GUILayout.Button(current.Ready ? "Next" : "Next (leave incomplete)", GUILayout.Height(28))) Step(plan.step + 1);
                        }
                    }
                }
            }
        }
        void Text(string s) { EditorGUILayout.LabelField(s, EditorStyles.wordWrappedLabel); EditorGUILayout.Space(5); }
        void Link(string name, string url) { if (GUILayout.Button(new GUIContent(name + " \u2197", "Open in your web browser: " + url), GUILayout.Height(24))) Application.OpenURL(url); }
        void Confirm(string key, string text)
        {
            bool value = EditorGUILayout.ToggleLeft(text, plan.Has(key), EditorStyles.wordWrappedLabel, GUILayout.MinHeight(32));
            if (value != plan.Has(key)) { plan.Set(key, value); Save(); }
        }
        void Action(string title, Action action, bool enabled = true)
        {
            using (new EditorGUI.DisabledScope(!enabled))
            if (GUILayout.Button(title, GUILayout.Height(28)))
            {
                try { action(); notification = null; }
                catch (Exception ex) { notification = ex.Message; Debug.LogWarning("PurrNet Setup Wizard: " + ex); }
                Invalidate();
            }
        }
        void Select(Object obj) { if (obj) { Selection.activeObject = obj is Component c ? c.gameObject : obj; EditorGUIUtility.PingObject(obj); } }
        void Inspect(string text, Object obj) { Action(text, () => Select(obj), obj); }
        void SetRef(Object target, string path, Object value)
        {
            if (!PurrApi.Write(target, path, value)) throw new InvalidOperationException("Could not assign the reference safely. Use the native Inspector instead.");
        }
        void ChangePlayer(GameObject value)
        {
            plan.playerGuid = value ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value)) : "";
            plan.ClearFromPlayer(); plan.Set("identityManual", false); auditScanned = false; Save();
        }
        void DrawStep(int i, Result[] results)
        {
            switch (i)
            {
                case 0: DrawProfile(); break;
                case 1:
                    Text("Install the official stable release branch. The wizard has no hard package dependency and can open before PurrNet exists. Reference version: " + PurrApi.Baseline + ". Git must be installed. If Unity keeps the existing Git revision, use Package Manager > PurrNet > Update.");
                    Action(api.Installed ? "Update to latest stable release" : "Install latest stable release", () => { if (!api.Installed || EditorUtility.DisplayDialog("Update PurrNet?", "This uses the official release Git branch. Commit your project first. If you imported PurrNet under Assets, remove that copy before using UPM to avoid duplicate types.", "Continue", "Cancel")) install = Client.Add(PurrApi.StableUrl); }, install == null && !EditorApplication.isUpdating && (!api.Installed || !api.Version.StartsWith("Assets import", StringComparison.Ordinal)));
                    if (api.Installed && Version.TryParse(api.Version, out var actualVersion) && actualVersion < new Version(PurrApi.Baseline)) EditorGUILayout.HelpBox("Installed version predates the reference release. Update if practical.", MessageType.Warning);
                    if (api.Installed && api.Version.StartsWith("Assets import", StringComparison.Ordinal)) Text("PurrNet appears to be imported under Assets. Update that copy manually or remove it before switching to UPM.");
                    Action("Copy stable Git URL", () => EditorGUIUtility.systemCopyBuffer = PurrApi.StableUrl);
                    Link("Installation guide", Docs + "getting-started/installation-setup"); Link("Latest GitHub release", "https://github.com/PurrNet/PurrNet/releases/latest"); break;
                case 2:
                    Text("Use one enabled manager for the session, typically in the bootstrap scene. This wizard scans loaded scenes, including inactive objects. Open the bootstrap scene before validating additive setups.");
                    foreach (var m in managers) Inspect("Select " + m.name + " (" + m.gameObject.scene.name + ")", m);
                    Action("Create Network Manager", () => { var go = new GameObject("Network Manager"); Undo.RegisterCreatedObjectUndo(go, "Create Network Manager"); Undo.AddComponent(go, api.ManagerType); Select(go); }, api.Installed && managers.Length == 0 && !EditorSceneManager.IsPreviewScene(SceneManager.GetActiveScene()));
                    Link("Minimal setup", Docs + "getting-started/getting-started"); Link("Network Manager settings", ManagerDocs); break;
                case 3: DrawTransport(); break;
                case 4: DrawRules(); break;
                case 6: DrawRegistry(); break;
                case 5: DrawPlayer(); break;
                case 7: DrawSpawn(); break;
                case 8: DrawMovement(); break;
                case 9:
                    DrawOwnership(); break;
                case 10: DrawState(); break;
                case 11: DrawConnection(); break;
                case 12: DrawTests(); break;
                case 13: DrawReview(results); break;
            }
        }
        void DrawSceneGate()
        {
            GUILayout.Label("Before you start: open your multiplayer scene", EditorStyles.boldLabel);
            Text("Open the gameplay or bootstrap scene that will contain the NetworkManager. If you have additive scenes, load them and make the intended scene active. Save the scene before continuing.");
            var scene = SceneManager.GetActiveScene();
            Text("Active scene: " + scene.name + " | " + (string.IsNullOrEmpty(scene.path) ? "Not saved" : scene.path));
            Action("Open scene asset...", () =>
            {
                string path = EditorUtility.OpenFilePanel("Open multiplayer scene", Application.dataPath, "unity");
                if (string.IsNullOrEmpty(path)) return;
                string relative = FileUtil.GetProjectRelativePath(path);
                if (!relative.StartsWith("Assets/", StringComparison.Ordinal)) throw new InvalidOperationException("Select a scene inside this project's Assets folder.");
                if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(relative);
            });
            Action("Save active scene", () => EditorSceneManager.SaveScene(scene));
            Text("Profiles are stored per scene asset. Renaming or moving an asset normally preserves its GUID. Save As creates a new GUID, so copy the old profile here if this is a copy of your gameplay scene. Setup confirmations are intentionally reset.");
            if (!plan.configured && previousPlan != null && previousPlan != plan && previousPlan.configured)
                Action("Copy profile from previous scene", () => { plan.CopyProfile(previousPlan); Save(); });
            Action("Choose an existing scene profile to copy...", ShowProfileMenu, WizardState.instance.plans.Any(x => x != plan && x.configured));
            Action("Continue with this scene", () => { confirmedScene = scope; if (plan.projectStart == ProjectStart.NotSelected) plan.step = 0; Save(); }, !string.IsNullOrEmpty(scene.path));
        }
        void ShowProfileMenu()
        {
            var menu = new GenericMenu();
            var destination = plan;
            foreach (var source in WizardState.instance.plans.Where(x => x != destination && x.configured))
            {
                var copy = source;
                string path = AssetDatabase.GUIDToAssetPath(copy.sceneKey);
                if (string.IsNullOrEmpty(path)) path = copy.sceneKey;
                menu.AddItem(new GUIContent(path.Replace('/', '|')), false, () => { if (!destination.configured || EditorUtility.DisplayDialog("Replace scene profile?", "This copies profile choices and player reference, and resets confirmations for this scene. No scene objects will change.", "Copy", "Cancel")) { destination.CopyProfile(copy); Save(); } });
            }
            menu.ShowAsContext();
        }
        Movement RecommendedMovement => NoAvatar || plan.kind == GameKind.Strategy ? Movement.None : plan.kind == GameKind.Competitive || plan.kind == GameKind.Racing ? Movement.Prediction : Movement.OwnerDriven;
        void DrawProfile()
        {
            Text("Choose a starting architecture. Hosting describes where game logic runs, not which store sells the game. These choices tailor the wizard without changing your scene automatically.");
            EditorGUI.BeginChangeCheck();
            var projectStart = (ProjectStart)EditorGUILayout.Popup(new GUIContent("Project starting point", "Choose New game for a fresh project or Existing game when converting single-player gameplay. Existing game adds migration checks and script guidance."), (int)plan.projectStart, new[] { new GUIContent("Choose how you are starting..."), new GUIContent("Starting a new game"), new GUIContent("Adding multiplayer to an existing game") });
            var kind = (GameKind)EditorGUILayout.EnumPopup(new GUIContent("Game type", "Genre affects recommendations for movement, rules and shared gameplay."), plan.kind);
            var hosting = (Hosting)EditorGUILayout.Popup(new GUIContent("Hosting", "Listen server: a player hosts and plays. Dedicated server: a separate server process, including self-hosted/community servers."), (int)plan.hosting, new[] { new GUIContent("Listen server (player host)"), new GUIContent("Dedicated server (self-hosted or rented)") });
            var platform = (Platform)EditorGUILayout.EnumPopup(new GUIContent("Target platform", "All intended client build targets; mixed WebGL and native targets may need Composite Transport."), plan.platform);
            var avatar = (Avatar)EditorGUILayout.EnumPopup(new GUIContent("Player avatar", "Existing prefab, test capsule, or no automatically spawned player character."), plan.avatar);
            var movement = (Movement)EditorGUILayout.EnumPopup(new GUIContent("Movement authority", "Owner driven is simple and trusts the client. Server driven runs simulation on the server. Prediction hides latency with reconciliation. None disables avatar movement sync guidance."), plan.movement);
            int players = EditorGUILayout.IntSlider(new GUIContent("Target player count", "Planning estimate, not an automatic connection limit."), plan.players, 2, 128);
            bool steam = EditorGUILayout.Toggle(new GUIContent("Release on Steam", "Steam distribution does not require Steam networking."), plan.steamRelease);
            var route = (Route)EditorGUILayout.Popup(new GUIContent("Networking route", "Direct UDP/WebSocket, Purr relay, Steam networking, or direct plus Steam via Composite Transport."), (int)plan.route, new[] { new GUIContent("Direct (UDP / WebSocket)"), new GUIContent("Purr relay"), new GUIContent("Steam networking only"), new GUIContent("Direct + Steam networking") });
            if (EditorGUI.EndChangeCheck())
            {
                bool architectureChanged = kind != plan.kind || hosting != plan.hosting || platform != plan.platform || avatar != plan.avatar || movement != plan.movement || players != plan.players || steam != plan.steamRelease || route != plan.route;
                plan.projectStart = projectStart;
                plan.kind = kind; plan.hosting = hosting; plan.platform = platform; plan.avatar = avatar; plan.movement = movement; plan.players = players; plan.steamRelease = steam; plan.route = route;
                plan.configured = false;
                if (architectureChanged) plan.confirmed.Clear();
                else { plan.Set("legacyPlayerReviewed", false); plan.Set("scenePlayerException", false); plan.Set("legacySmoke", false); plan.Set("legacyScripts", false); }
                Save();
            }
            if (ExistingGame)
            {
                GUILayout.Label("Existing game: migration plan", EditorStyles.boldLabel);
                Text("Commit or back up your project. Keep the original single-player scene and create a multiplayer copy if useful. Start with one gameplay scene and one network-spawned player. Keep static level geometry and visuals; do not convert every script or object to a NetworkBehaviour.");
                Text("First get two players spawning and moving independently. Next migrate shared gameplay one system at a time. Steps 6, 8, 10, 11 and 12 include conversion-specific checks and guidance.");
            }
            if (plan.kind == GameKind.Competitive && plan.movement == Movement.OwnerDriven) EditorGUILayout.HelpBox("Owner-driven movement allows modified clients to send arbitrary poses. Consider server-driven or predicted movement.", MessageType.Warning);
            if (plan.Web) EditorGUILayout.HelpBox("Browser clients cannot connect to raw UDP. Use Web Transport or a verified browser-compatible relay, with Composite for mixed direct targets.", MessageType.Info);
            if (plan.route == Route.SteamNetworking && (plan.Web || plan.Mobile)) EditorGUILayout.HelpBox("Steam-only networking does not support WebGL/mobile. Select direct or direct + Steam.", MessageType.Warning);
            if (plan.route == Route.PurrRelay) EditorGUILayout.HelpBox("The public Purr relay is for development only; self-host a relay for production. A relay does not replace your game server.", MessageType.Warning);
            Text("Suggested movement: " + RecommendedMovement + " | Suggested rules for selected movement: " + Preset);
            Text(GameAdvice());
            Action("Confirm game profile", () => { plan.configured = true; Save(); }, plan.projectStart != ProjectStart.NotSelected);
            Action("Copy profile from another scene...", ShowProfileMenu, WizardState.instance.plans.Any(x => x != plan && x.configured));
            Link("PurrNet game guides", Docs + "full-game-guides");
        }
        string GameAdvice()
        {
            switch (plan.kind)
            {
                case GameKind.Competitive: return "Prioritize server-authoritative health, scoring and movement validation. Consider prediction for responsive gameplay.";
                case GameKind.Racing: return "Synchronize vehicle poses or predicted physics. Let the server decide checkpoints, lap times and results. Test collisions under latency.";
                case GameKind.Survival: return "Server owns loot, inventory, resource depletion, crafting and shared world persistence. Ensure late joiners see existing objects.";
                case GameKind.SocialSimulation: return "Owner-controlled avatars can be sufficient for casual play. Shared world objects, permissions and persistent results need authoritative state.";
                case GameKind.Strategy: return "Consider sending commands rather than every unit transform. Server validates resources, orders, turns and victory conditions.";
                default: return "Start with simple owner-driven avatars if trust is acceptable. Keep shared progress and world interactions on the server.";
            }
        }
        void DrawTransport()
        {
            Text("Transport is how packets travel. A dedicated server is where your game runs. Publishing on Steam does not require Steam Transport, Steam lobbies, or a relay.");
            Text("UDP: simplest choice for direct desktop/mobile connections and self-hosted servers. Web Transport: WebSocket connections for browser clients; use WSS for HTTPS pages. Purr Transport: relay rooms for testing over the internet without port forwarding; the public relay is development-only. Steam Transport: optional standalone Steam networking, requires one supported Steam library and initialization.");
            Text("Recommendation for this profile: " + string.Join(" + ", api.RequiredTransports(plan)) + (api.RequiredTransports(plan).Length > 1 ? " via CompositeTransport" : ""));
            if (api.RequiredTransports(plan).Length > 1)
            {
                Text("1. Add Composite Transport and assign it to NetworkManager. 2. Add each required transport below. 3. In Composite Transport's Inspector, add each component to its list. 4. Set client priority: the first supported entry wins. Put UDP before Web for native direct clients, or Steam first only if native clients should use Steam. The server starts supported entries; test each platform. Use distinct ports for clarity.");
                foreach (string name in api.RequiredTransports(plan))
                {
                    var childType = api.TransportType(name);
                    var existing = manager && childType != null ? manager.GetComponent(childType) : null;
                    if (existing) Inspect("Inspect " + name, existing);
                    else Action("Add " + name + " (then assign to Composite list)", () => { Select(Undo.AddComponent(manager.gameObject, childType)); plan.Set("transportManual", false); Save(); }, manager && childType != null && !childType.IsAbstract);
                }
                if (Transport) Text("Detected assigned transport references: " + string.Join(", ", PurrApi.TransportReferences(Transport).Select(c => c.GetType().Name)));
            }
            if (plan.hosting == Hosting.DedicatedServer) Text("For community self-hosting distribute a separate server build. Direct UDP or Composite is usually easiest; Steam game server integration is optional and needs separate configuration.");
            var type = api.DesiredTransport(plan);
            Text("Suggested component: " + (type != null ? type.Name : "Not detected. Install/configure the required integration first."));
            Inspect("Select Network Manager", manager);
            Inspect("Inspect assigned transport", Transport);
            Action("Add / assign suggested transport", () =>
            {
                string field = api.TransportField(manager);
                if (field == null) throw new InvalidOperationException("Unknown transport field. Assign it in the Inspector.");
                if (Transport && !type.IsInstanceOfType(Transport) && !EditorUtility.DisplayDialog("Replace assigned transport?", "The previous component remains in the scene. The manager reference will change.", "Assign", "Cancel")) return;
                var c = manager.GetComponent(type) ?? Undo.AddComponent(manager.gameObject, type);
                SetRef(manager, field, c); plan.Set("transportManual", false); plan.Set("connection", false); Save(); Select(c);
            }, manager && type != null && !type.IsAbstract && api.TransportField(manager) != null);
            if (Transport)
            {
                string port = PurrApi.Scalar(Transport, SerializedPropertyType.Integer, "serverPort", "port");
                string address = PurrApi.Scalar(Transport, SerializedPropertyType.String, "address", "serverAddress", "clientAddress");
                string max = PurrApi.Scalar(Transport, SerializedPropertyType.Integer, "maxConnections", "maxClients");
                Text("Detected endpoint: " + (address ?? "inspect manually") + " | port: " + (port ?? "inspect manually") + " | max connections: " + (max ?? "inspect manually"));
                if (int.TryParse(max, out int limit) && limit < plan.players) EditorGUILayout.HelpBox("Detected connection limit is lower than the target player count. Review host-player counting and the transport limit.", MessageType.Warning);
            }
            Text("Check server port, client address, maximum connections (target " + plan.players + ") and firewall/relay configuration. Use the same transport and compatible endpoints in each build.");
            Confirm("transportManual", "I verified the transport assignment and platform compatibility manually.");
            Link("Transport options", TransportDocs); Link("UDP settings", TransportDocs + "/udp-transport"); Link("PurrTransport relay", TransportDocs + "/purr-transport"); Link("Web Transport", TransportDocs + "/web-transport"); Link("Composite Transport", TransportDocs + "/composite-transport"); Link("Steam Transport", TransportDocs + "/steam-transport");
        }
        void DrawRules()
        {
            Text("Rules decide who can spawn, despawn, assign ownership and synchronize state. Use " + Preset + " as a starting point for this profile. Unsafe rules can help quick prototypes but should not be assumed safe for release.");
            Inspect("Select Network Manager", manager); Inspect("Inspect assigned rules", Rules);
            Action("Assign " + Preset + " preset", () =>
            {
                var asset = api.FindRule(Preset);
                if (!asset) throw new InvalidOperationException("Preset asset not found. Use the Network Manager's native rule selection controls.");
                if (Rules && Rules != asset && !EditorUtility.DisplayDialog("Replace network rules?", "The existing asset is not edited. Only the manager reference changes.", "Assign", "Cancel")) return;
                SetRef(manager, api.RulesField(manager), asset); plan.Set("rulesManual", false); Save(); Select(asset);
            }, manager && api.RulesField(manager) != null);
            Confirm("rulesManual", "I reviewed the assigned permissions, including per-object overrides.");
            Link("Network Rules", ManagerDocs + "/network-rules");
        }
        void DrawRegistry()
        {
            Text("The registry maps network prefabs to shared IDs. Use PurrNet's own Inspector to configure scanning and generation. Do not change registration order independently in different builds.");
            Inspect("Select Network Manager", manager); Inspect("Inspect registry asset", Registry);
            Action("Create and assign registry asset", () =>
            {
                var type = api.TypeOf("NetworkPrefabs");
                if (type == null || type.IsAbstract) throw new InvalidOperationException("NetworkPrefabs type not found. Use the manager Inspector's New button.");
                var asset = ScriptableObject.CreateInstance(type);
                var path = AssetDatabase.GenerateUniqueAssetPath(PurrApi.EnsureFolder() + "/NetworkPrefabs.asset");
                AssetDatabase.CreateAsset(asset, path); SetRef(manager, api.PrefabsField(manager), asset); AssetDatabase.SaveAssets(); Select(asset);
            }, manager && !Registry && api.PrefabsField(manager) != null && api.TypeOf("NetworkPrefabs") != null);
            DrawPlayerField();
            if (!NoAvatar && player) Text(RegistryHasPlayer ? "Direct prefab reference detected." : "No direct player reference detected. Select the registry, set its folder to include the player prefab and regenerate. For scene-scoped/custom registries validate manually in the appropriate scene.");
            if (!NoAvatar && player && !RegistryHasPlayer) Confirm("registryIndirect", "I verified the player is registered via a scene-scoped or custom registry.");
            Confirm("registry", "I reviewed the generated list, all spawnable prefabs and matching build contents.");
            Link("Network Prefabs", ManagerDocs + "/network-prefabs");
        }
        void DrawPlayerField()
        {
            if (NoAvatar) return;
            Text("Drag the player prefab asset from the Project window, not a GameObject from the Hierarchy. If needed, first drag your scene player into Assets to create a prefab.");
            var chosen = (GameObject)EditorGUILayout.ObjectField("Player prefab", player, typeof(GameObject), false);
            if (chosen != player)
            {
                if (chosen && (!PrefabUtility.IsPartOfPrefabAsset(chosen) || chosen.transform.parent != null)) notification = "Choose the root of a prefab asset from the Project window.";
                else ChangePlayer(chosen);
            }
        }
        // Find instances of the selected prefab, including variants based on it.
        // Do not guess by tag or name: unpacked/custom players require manual review.
        static GameObject[] FindScenePlayers(GameObject prefab)
        {
            if (!prefab) return Array.Empty<GameObject>();
            var found = new List<GameObject>();
            string path = AssetDatabase.GetAssetPath(prefab);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || EditorSceneManager.IsPreviewScene(scene)) continue;
                foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    var go = t.gameObject;
                    if (PrefabUtility.GetNearestPrefabInstanceRoot(go) != go) continue;
                    if (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go) == path) { found.Add(go); continue; }
                    var source = PrefabUtility.GetCorrespondingObjectFromSource(go);
                    var visited = new HashSet<GameObject>();
                    while (source && visited.Add(source))
                    {
                        if (source == prefab) { found.Add(go); break; }
                        source = PrefabUtility.GetCorrespondingObjectFromSource(source);
                    }
                }
            }
            return found.ToArray();
        }
        Result ValidateScenePlayer()
        {
            int count = scenePlayers.Count(go => go);
            if (count > 0 && !plan.Has("scenePlayerException")) return R(Status.Missing, count + " preplaced player prefab instance(s) found. Remove them for runtime spawning or confirm a custom scene-avatar flow.");
            if (ExistingGame && !plan.Has("legacyPlayerReviewed")) return R(Status.Review, "Check old scene player references and legacy spawn scripts before using runtime spawning.");
            return R(Status.Done, count > 0 ? "Preplaced avatars intentionally retained for custom spawning (manual review)." : "No matching scene player instances detected. Player prefab identity reviewed.");
        }
        void DrawScenePlayerReview()
        {
            GUILayout.Label("Should the player stay in the scene?", EditorStyles.boldLabel);
            Text("For normal PlayerSpawner use, NO: keep the prefab asset in the Project window, but remove its preplaced instance from the multiplayer scene Hierarchy. The spawner creates one avatar per connected player. Leaving the original in the scene may create an extra avatar, controller or camera.");
            if (!player) { Text("Select the player prefab asset first to scan for instances."); return; }
            Text("Before removing: Apply only the prefab overrides you want to keep. Check scene references to the old player and move any required components into the prefab. Put spawn markers at the original position if useful. Keep a backup of your single-player scene. Do not delete the prefab asset itself. If your registry auto-generates from scene references, recheck player prefab registration in step 7 after removing the instance.");
            var matches = scenePlayers.Where(go => go).ToArray();
            if (matches.Length > 0)
            {
                EditorGUILayout.HelpBox(matches.Length + " matching prefab instance(s) in loaded scenes (including inactive instances). Inactive is not proof that a scene identity is excluded from networking.", MessageType.Warning);
                foreach (var go in matches)
                {
                    string location = go.scene.name + " / " + go.name;
                    Inspect("Select " + location, go);
                    // Only remove an outermost instance in the active scene; never edit a nested prefab or another loaded scene.
                    bool removable = go.scene == SceneManager.GetActiveScene() && PrefabUtility.GetOutermostPrefabInstanceRoot(go) == go;
                    if (removable)
                        Action("Remove scene instance: " + go.name, () => RemoveScenePlayer(go));
                    else Text("This instance is nested or in another loaded scene. Inspect it manually; make that scene active if appropriate. No automatic removal is offered here.");
                }
                Confirm("scenePlayerException", "I intentionally use preplaced scene avatars with custom ownership/spawning, not the normal PlayerSpawner flow.");
                if (plan.Has("scenePlayerException")) Text("Configure ownership assignment, unique avatars, disconnect cleanup and scene readiness yourself. Disable/remove the built-in spawner if using custom preplaced avatars; validate with two independent clients.");
            }
            else Text("No matching prefab instances detected in loaded scenes. Unpacked objects, unrelated prefabs and legacy runtime spawners cannot be identified automatically; check the Hierarchy and your scripts.");
            if (ExistingGame) Confirm("legacyPlayerReviewed", "I checked for old player objects, scene references, legacy player creation and any singleton player assumptions.");
            Link("PurrNet spawning and despawning", IdentityDocs + "/spawning-and-despawning");
        }
        void RemoveScenePlayer(GameObject go)
        {
            if (!go || !player || EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null || go.scene != SceneManager.GetActiveScene() || PrefabUtility.GetOutermostPrefabInstanceRoot(go) != go || !FindScenePlayers(player).Contains(go)) return;
            if (managers.Concat(spawners).Any(c => c && (c.transform == go.transform || c.transform.IsChildOf(go.transform))))
                throw new InvalidOperationException("The instance contains a NetworkManager or PlayerSpawner. Move it outside the player before removing the instance.");
            if (!EditorUtility.DisplayDialog("Remove player from scene?", "Remove " + go.name + " and its children from " + go.scene.name + " only? The prefab asset remains. Unapplied overrides and references to this instance may be lost. You can Undo before saving/closing the scene. The wizard cannot guarantee all references are safe.", "Remove instance", "Cancel")) return;
            var scene = go.scene;
            Undo.DestroyObjectImmediate(go);
            EditorSceneManager.MarkSceneDirty(scene);
            plan.Set("scenePlayerException", false); plan.Set("legacyPlayerReviewed", false); plan.Set("spawn", false); plan.Set("ownership", false); plan.Set("legacySmoke", false); plan.Set("connection", false); plan.Set("deployment", false); plan.Set("serverBuild", false);
            foreach (var key in TestKeys()) plan.Set(key, false);
            auditScanned = false; Save();
        }
        void DrawLegacyScripts()
        {
            GUILayout.Label("Convert existing gameplay scripts gradually", EditorStyles.boldLabel);
            Text("Keep plain MonoBehaviour scripts for purely local presentation, UI, audio and effects. Only add networking to scripts that need to read/write shared state or communicate across peers. Use a NetworkBehaviour on an appropriate identity or a small network adapter around your existing gameplay logic; don't blindly replace every MonoBehaviour.");
            Text("Local owner: input, camera, HUD, personal settings and owner-driven movement. Server: spawning/despawning, shared gameplay timers, AI decisions, inventory, scores, pickups, world changes and authoritative physics. All peers: visuals and animations that display replicated state, with local-only effects kept separate. Static scenery can remain unchanged unless it needs synchronized behavior.");
            Text("Example: clicking a pickup should send a request, the server validates distance/availability and awards it once, then clients display the updated state. For a trusted movement-only test you can defer this, but independent local copies of shared state will disagree.");
            Text("Audit Awake/Start/OnEnable, Update/FixedUpdate, coroutines, static singletons, player searches and direct Instantiate/Destroy calls. Cache ordinary component references in Awake, but wait for network spawn/ownership before using networking. On a host avoid running the same gameplay action in both roles. Unsubscribe and clean up on despawn. Preserve offline behavior explicitly if you still support single-player.");
            Text("Existing scene managers can remain if their roles are explicit. Do not assume one PlayerController exists per process. Track shared players by network identity/PlayerID and bind UI to the local player. Runtime spawnable objects need appropriate identities, permissions and registry entries; scene objects can remain scene identities.");
            Action("Scan existing scene and player prefab scripts", () =>
            {
                legacySceneScripts = PurrApi.SceneComponents(typeof(MonoBehaviour)).OfType<MonoBehaviour>().Where(IsProjectScript).ToArray();
                legacyPrefabScripts = player ? player.GetComponentsInChildren<MonoBehaviour>(true).Where(IsProjectScript).ToArray() : Array.Empty<MonoBehaviour>();
                auditScanned = true;
            });
            if (auditScanned)
            {
                Text("Inventory only: project scripts under Assets (including imported assets), not a code analyzer. Review roles yourself. Rescan after changes.");
                DrawScriptInventory("Loaded scene scripts", legacySceneScripts);
                DrawScriptInventory("Selected player prefab scripts", legacyPrefabScripts);
            }
            Confirm("legacyScripts", "I reviewed legacy script execution roles, shared state, network lifecycle, scene references and offline behavior if needed.");
            Link("NetworkBehaviour", IdentityDocs + "/networkbehaviour");
            Link("Network lifecycle and connection events", ManagerDocs + "/connection-and-player-events");
            Link("Network Reflection (optional value sync)", Docs + "plug-n-play-components/network-reflection-auto-sync");
        }
        static bool IsProjectScript(MonoBehaviour behaviour)
        {
            if (!behaviour) return false;
            var script = MonoScript.FromMonoBehaviour(behaviour);
            return script && AssetDatabase.GetAssetPath(script).StartsWith("Assets/", StringComparison.Ordinal);
        }
        void DrawScriptInventory(string label, MonoBehaviour[] scripts)
        {
            var groups = scripts.Where(b => b).GroupBy(b => b.GetType()).OrderBy(g => g.Key.FullName).ToArray();
            GUILayout.Label(label + " (" + groups.Length + " types)", EditorStyles.boldLabel);
            foreach (var group in groups.Take(40))
            {
                var first = group.First();
                string role = api.IdentityType != null && api.IdentityType.IsAssignableFrom(group.Key) ? "network identity" : "review role";
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(new GUIContent(group.Key.Name + " x" + group.Count() + " - " + role, group.Key.FullName), EditorStyles.miniLabel);
                    if (GUILayout.Button("Select object", GUILayout.Width(100))) Select(first);
                    if (GUILayout.Button("Script", GUILayout.Width(60))) Select(MonoScript.FromMonoBehaviour(first));
                }
            }
            if (groups.Length > 40) Text("Showing first 40 script types; review remaining types in the project manually.");
            if (groups.Length == 0) Text("No matching project scripts found in this inventory.");
        }
        void DrawPlayer()
        {
            if (NoAvatar) { Text("This profile uses no automatic player avatar. You can still add network identities to shared objects and use custom player/session management."); return; }
            DrawPlayerField();
            Text("Select your actual character prefab or create a simple capsule with NetworkTransform for a spawn/sync smoke test. The capsule has no movement, camera or input script. Prediction profiles should use their own predicted prefab.");
            Action("Create test capsule prefab", () => { var go = PurrApi.CreateTestPrefab(api.TypeOf("NetworkTransform")); if (!go) throw new InvalidOperationException("Prefab creation failed."); ChangePlayer(go); Select(go); }, api.TypeOf("NetworkTransform") != null && plan.movement != Movement.Prediction);
            Inspect("Select player prefab", player);
            DrawScenePlayerReview();
            Action("Add NetworkTransform to player prefab", () => AddPlayerComponent(api.TypeOf("NetworkTransform")), player && plan.movement != Movement.Prediction && api.TypeOf("NetworkTransform") != null && !PurrApi.HasComponent(player, api.TypeOf("NetworkTransform")));
            Confirm("identityManual", "I verified a network identity on the player prefab.");
            Link("Network Identity", IdentityDocs); Link("Network Transform", TransformDocs);
        }
        void AddPlayerComponent(Type type)
        {
            if (!EditorUtility.DisplayDialog("Modify prefab asset?", "This saves a component to the selected prefab asset. Commit or back up your project first. Prefab asset changes are not guaranteed to be undoable.", "Add component", "Cancel")) return;
            PurrApi.AddPrefabComponent(player, type); plan.ClearFromPlayer(); Save(); Select(player);
        }
        void DrawSpawn()
        {
            if (NoAvatar) { Text("Skipped: no automatic player avatar."); return; }
            DrawPlayerField();
            DrawScenePlayerReview();
            Text("Spawn the avatar on the correct peer when a player enters the game scene, assign ownership to that player, and remove or retain it intentionally when they leave. Register the prefab first.");
            foreach (var s in spawners) Inspect("Select " + s.GetType().Name + " on " + s.name, s);
            Action("Add built-in player spawner / assign prefab", () =>
            {
                var c = Spawner;
                if (c && PurrApi.Read(c, api.PlayerField(c)) && PurrApi.Read(c, api.PlayerField(c)) != player && !EditorUtility.DisplayDialog("Replace player prefab?", "The existing spawner reference will be changed.", "Assign", "Cancel")) return;
                if (!c) c = Undo.AddComponent(manager.gameObject, api.SpawnerType);
                SetRef(c, api.PlayerField(c), player); plan.Set("spawn", false); Save(); Select(c);
            }, manager && player && api.SpawnerType != null && !api.SpawnerType.IsAbstract && spawners.Length <= 1 && !(scenePlayers.Any(go => go) && plan.Has("scenePlayerException")));
            if (api.SpawnerType == null) Text("No recognized built-in spawner type is loaded. Use your own server-side spawn implementation or the PurrNet sample for your installed version.");
            if (scenePlayers.Any(go => go) && plan.Has("scenePlayerException"))
            {
                Confirm("spawn", "I tested the custom preplaced avatar flow, unique ownership and disconnect cleanup.");
                Link("Ownership", IdentityDocs + "/ownership");
                return;
            }
            GUILayout.Label("Set up spawn points", EditorStyles.boldLabel);
            Text("1. Create empty GameObjects in the gameplay scene where players should appear. 2. Move them above the ground and away from obstacles, with enough separation for each player. 3. Select PlayerSpawner and drag their Transforms into its Spawn Points list, if exposed. If your spawner uses a provider, configure that provider instead. 4. Test with two players and check their positions.");
            Action("Create empty spawn point at Scene view pivot", () =>
            {
                var point = new GameObject("Player Spawn Point");
                Undo.RegisterCreatedObjectUndo(point, "Create player spawn point");
                if (SceneView.lastActiveSceneView != null) point.transform.position = SceneView.lastActiveSceneView.pivot;
                EditorSceneManager.MarkSceneDirty(point.scene); Select(point); plan.Set("spawnPoints", false); plan.Set("spawn", false); Save();
            });
            int count = PurrApi.SpawnPointCount(Spawner);
            Text(count < 0 ? "Spawn point list not recognized. Inspect the spawner/provider manually." : "Detected assigned spawn point references: " + count);
            Inspect("Select spawner to assign spawn points", Spawner);
            Confirm("spawnPoints", "I assigned suitable spawn points, or intentionally configured a custom/default spawn position.");
            Confirm("spawn", "I verified spawn timing, ownership and disconnect cleanup (built-in or custom).");
            Link("Spawning and despawning", IdentityDocs + "/spawning-and-despawning"); Link("Ownership", IdentityDocs + "/ownership");
        }
        void DrawMovement()
        {
            GUILayout.Label("Choose a movement method", EditorStyles.boldLabel);
            Text("Owner driven (local trusted): the owning client runs its existing movement controller and sends poses using NetworkTransform with Owner Auth enabled. Easiest to prototype, immediately responsive; cheating and inconsistent physics are possible.");
            Text("Server driven: clients send input commands, the server runs movement and collision logic, and NetworkTransform uses Owner Auth disabled. Better authority, but requires input networking and can feel delayed without prediction.");
            Text("Prediction: clients simulate input immediately and reconcile with authoritative server state. Best for responsive competitive/physics-heavy games; most implementation and testing effort. Use PurrDiction, not a second competing transform writer.");
            Text("None: for games without networked avatar movement, e.g. command-driven strategy.");
            Text("Suggested for " + plan.kind + ": " + RecommendedMovement + ". " + GameAdvice());
            Text("Selected: " + plan.movement);
            Link("Owner Auth explained", Docs + "terminology/owner-auth");
            Action("Use suggested movement method", () => { plan.movement = RecommendedMovement; plan.configured = false; plan.confirmed.Clear(); Save(); }, plan.movement != RecommendedMovement);

            if (NoAvatar || plan.movement == Movement.None) { Text("Skipped: no avatar movement sync selected."); return; }
            if (plan.movement == Movement.Prediction)
            {
                Text("PurrDiction is a separate prediction architecture. Follow its installation and input/state guides. Do not mix standard transform sync with predicted state on the same simulated object.");
                Link("PurrDiction setup and architecture", Docs + "client-side-prediction");
            }
            else
            {
                Text(plan.movement == Movement.OwnerDriven ? "Enable Owner Auth on the relevant sync component. The owning client moves its avatar and other peers observe it. This trusts the owner." : "Disable Owner Auth on the relevant sync component. Run gameplay movement on the server and send validated input commands from clients.");
                Action("Add NetworkTransform", () => AddPlayerComponent(api.TypeOf("NetworkTransform")), player && plan.movement != Movement.Prediction && api.TypeOf("NetworkTransform") != null && !PurrApi.HasComponent(player, api.TypeOf("NetworkTransform")));
                Inspect("Inspect player prefab and sync options", player);
                Link("Network Transform", TransformDocs);
            }
            Confirm("movement", "I configured and verified movement authority, interpolation and controller behavior.");
        }
        void DrawOwnership()
        {
            if (NoAvatar) { Text("No avatar selected. Still validate who can perform gameplay actions."); return; }
            Text("Current movement mode: " + plan.movement);
            if (plan.movement == Movement.OwnerDriven)
                Text("Local trusted setup: enable the existing PlayerController/movement and input scripts on the local owning player only. Disable those scripts on every remote copy. In NetworkOwnershipToggle, add these components and tick the owner-active option for each. Leave NetworkTransform, renderers and required colliders active so remote players remain visible and synchronized.");
            else if (plan.movement == Movement.ServerDriven)
                Text("Server-driven setup: separate input collection from movement simulation. Enable the input reader only on the owning client; send validated inputs to the server. Run movement/physics only on the server, not on all clients. Use server-role checks in the simulation script; do not owner-toggle the server movement component. On a host, both roles run in one process, so avoid duplicate simulation.");
            else if (plan.movement == Movement.Prediction)
                Text("Prediction: enable local input collection only for the owner and follow PurrDiction's simulation roles. Do not disable prediction components required for server simulation or reconciliation. Do not run a separate unpredicted movement script in parallel.");
            else Text("No movement sync selected. Local input and camera should still only belong to the owning client.");
            if (ExistingGame)
            {
                GUILayout.Label("Reuse your current player scripts", EditorStyles.boldLabel);
                Text("Keep the existing controller on the player prefab. Do not rewrite it just to use networking. Separate local input, gameplay simulation, animation and UI if they currently live in one script. An owner-only controller must not be the only code that updates remote visuals. For server-driven movement, move simulation to the server and keep the input reader local.");
                Text("Replace scene references to the original player (UI, camera follow, interaction scripts) with references to the spawned local player's components. Bind when the local player is ready and clear references when it despawns. Avoid FindWithTag(\"Player\"), a global Player.Instance, or FindFirstObjectByType as a way to identify the local player; there will be multiple players.");
            }
            Text("Camera and audio: if the camera is a child of the player prefab, add the child camera GameObject to NetworkOwnershipToggle's GameObjects list (owner-active checked), or toggle Camera and AudioListener components individually. Only the local player's view/listener should be enabled. For a scene camera, bind it to the local player instead. Never disable the entire player root or shared visual hierarchy.");
            Text("Double-click the player prefab in the Project window to enter Prefab Mode before assigning child GameObjects or components to the toggle. Drag references from that prefab's Hierarchy, not from a scene instance. Save the prefab and exit Prefab Mode to resume the wizard. For scripts that execute before ownership is known, start local-only components disabled or gate their initialization in code; test ownership changes.");
            Inspect("Select player prefab", player);
            Action("Open player in Prefab Mode", () => AssetDatabase.OpenAsset(player), player);
            Action("Add NetworkOwnershipToggle (configure manually)", () => AddPlayerComponent(api.TypeOf("NetworkOwnershipToggle")), player && api.TypeOf("NetworkOwnershipToggle") != null && !PurrApi.HasComponent(player, api.TypeOf("NetworkOwnershipToggle")));
            if (player) Text("Prefab contains " + player.GetComponentsInChildren<Camera>(true).Length + " Camera(s) and " + player.GetComponentsInChildren<AudioListener>(true).Length + " AudioListener(s). Check their ownership gating manually.");
            Confirm("ownership", "I configured and tested local input, movement roles, camera and audio isolation.");
            Link("Ownership", IdentityDocs + "/ownership"); Link("Network Ownership Toggle", Docs + "plug-n-play-components/network-ownership-toggle");
        }
        void DrawState()
        {
            EditorGUILayout.HelpBox(plan.movement == Movement.OwnerDriven ? "Yes, skip this for now if you only want to test trusted player spawning and movement. NetworkTransform handles pose sync. Return here for actual gameplay state." : "You can defer unrelated gameplay state for a movement-only test, but server-driven/predicted movement still needs its input and simulation networking implemented.", MessageType.Info);
            Action("Defer gameplay state and continue to connection setup", () => { plan.Set("stateDeferred", true); plan.Set("state", false); Save(); Step(11); });
            Text(GameAdvice());
            if (ExistingGame) DrawLegacyScripts();
            Text("Use SyncVar and other sync types for lasting state such as health, score or an object's current state. Use RPCs for requests and transient events. Validate sender, ownership, bounds and cooldowns on the server. Late joiners must receive current state without replaying old one-shot effects.");
            if (plan.movement == Movement.Prediction) Text("For predicted systems use PurrDiction's input/state APIs instead of regular RPC/SyncVar inside the predicted simulation.");
            Action("Copy minimal SyncVar example", () => EditorGUIUtility.systemCopyBuffer = "using PurrNet;\n\npublic class WizardScoreExample : NetworkBehaviour\n{\n    private SyncVar<int> score = new(0);\n\n    protected override void OnSpawned(bool asServer)\n    {\n        if (asServer) score.value = 0;\n    }\n}\n");
            Confirm("state", "I reviewed authoritative state, RPC validation and late-join behavior.");
            if (plan.Has("state") && plan.Has("stateDeferred")) { plan.Set("stateDeferred", false); Save(); }
            Link("SyncVar", Docs + "systems-and-modules/network-modules/sync-types/syncvar");
            Link("RPCs", Docs + "systems-and-modules/remote-procedure-call-rpc");
            Link("Full game guides", Docs + "full-game-guides");
        }
        void DrawConnection()
        {
            GUILayout.Label("First goal: connect two players and move around", EditorStyles.boldLabel);
            if (ExistingGame)
            {
                GUILayout.Label("Prepare your existing scene for a movement-only test", EditorStyles.boldLabel);
                Text("Keep terrain, lighting, static props, required collision and the player controller. Stop old player-instantiation/bootstrap code and temporarily disable only unrelated gameplay scripts that mutate shared state, spawn objects, run AI, load scenes or need the old scene player. Do not disable the network manager, spawner, sync components or dependencies needed by movement. If necessary use a separate test scene, then re-enable and migrate one system at a time.");
                Text("Check the Console for missing references after removing the old player. The camera, HUD and other player-specific systems should bind to the spawned local player, not a deleted scene object. A dedicated server should run without camera, UI, local input or a local player.");
                Confirm("legacySmoke", "I reviewed old spawn scripts, scene references and movement-test dependencies; unsafe legacy gameplay is deferred or isolated.");
            }
            Text("You do not need a main menu, lobby, account system or production dedicated server yet. Start with the same gameplay scene and matching prefab registry in two instances.");
            if (plan.route == Route.Direct || plan.route == Route.DirectAndSteam)
                Text("1. In the assigned UDP/Web Transport set client Address to 127.0.0.1 (localhost), and use the same port in both instances. For Composite, verify which entry each client will use.");
            else if (plan.route == Route.PurrRelay) Text("1. Configure PurrTransport with the same unique room name in both instances. Choose a region on the host. Use the public relay for development only.");
            else Text("1. Install one Steam library, initialize Steam, configure app ID and the target Steam ID/address. Test with separate authorized accounts. For an easier local smoke test you may temporarily select direct UDP instead.");
            Text("2. In NetworkManager set Start Server Flags and Start Client Flags to no automatic startup (Nothing/None, depending on version) for manual testing. Save the scene. In Unity 6 use File > Build Profiles; in older versions use File > Build Settings. Include this scene in the client build and make it the first scene for this test.");
            Text("3. Run Play Mode in the editor and select the live NetworkManager. Start Host (or start Server and then Client). Wait until connected and your avatar spawns. For a second editor clone, use its live NetworkManager to start Client only.");
            Text("4. Launch a second standalone client build or a multiplayer editor clone. Start Client only, not Host. If you have no connection UI in the standalone, before building set Start Client Flags to start on client builds, with Start Server Flags off; save and build. Restore manual flags in the editor before hosting. Alternatively wire buttons to NetworkManager.StartHost() / StartClient() / StopClient().");
            Text("5. Move both players. Each instance should control only its own character and see the other moving. If there are no players, check the spawner and prefab registry. If both move from one keyboard, check ownership gating. If connection fails, check role, endpoint, port and Console/logs.");
            if (plan.hosting == Hosting.DedicatedServer) Text("Next test your actual architecture: run a separate server-only process, then connect two clients. Server startup must not start a local client. See step 14 for building it.");
            Text("Later: add Host/Join/Disconnect buttons for listen servers or Join/Disconnect for dedicated clients. Handle invalid addresses, failed connections and returning to the menu. Wait for the local player ID/spawn before enabling gameplay. For internet testing use the server's reachable address, open appropriate ports and configure WSS for HTTPS browser clients.");
            Inspect("Inspect manager startup settings", manager);
            Inspect("Inspect assigned transport", Transport);
            if (manager)
            {
                string path = manager.gameObject.scene.path;
                if (!string.IsNullOrEmpty(path) && !EditorBuildSettings.scenes.Any(x => x.enabled && x.path == path))
                    EditorGUILayout.HelpBox("Manager scene is not enabled in the global build scene list. Unity 6 build profiles can override this list; check the actual active profile.", MessageType.Warning);
            }
            Confirm("connection", "I verified startup roles, connection errors and session/scene transitions.");
            Link("Network Manager", ManagerDocs); Link("Connection and player events", ManagerDocs + "/connection-and-player-events"); Link("Minimal setup", Docs + "getting-started/getting-started"); Link("PurrLobby (optional)", Docs + "tools/purrlobby");
        }
        void DrawTests()
        {
            Text("Run independent peers: one host/server and at least one separate client build. Use localhost for a same-machine UDP test, then test on separate machines and real target networks. Do not mark checks complete just because Play Mode starts.");
            Action("Enable Run In Background", () => { PlayerSettings.runInBackground = true; });
            Text("Run In Background: " + (PlayerSettings.runInBackground ? "Enabled" : "Disabled"));
            Confirm("testHost", "Host/server starts with the intended role and no relevant errors.");
            Confirm("testRemote", "A second peer connects; spawning and synchronization work in both directions.");
            Confirm("testLate", "A late joiner sees the current shared game state.");
            Confirm("testDisconnect", "Disconnect, reconnect and cleanup work without ghost players or duplicate state.");
            Confirm("testAuthority", "Wrong-owner requests cannot change authoritative gameplay state.");
            Confirm("testDeployment", "Separate target builds connect under realistic latency and network conditions.");
            Link("Minimal setup", Docs + "getting-started/getting-started");
        }
        void DrawReview(Result[] results)
        {
            Text("Review all incomplete checks before release. OK means an editor check passed or you explicitly confirmed a manual check, not that multiplayer correctness was proven. Reset confirmations and repeat runtime tests after changing gameplay, networking or build configuration.");
            for (int i = 0; i < results.Length - 1; i++)
                if (!results[i].Ready && GUILayout.Button(titles[i] + ": " + results[i].status)) Step(i);
            if (plan.hosting == Hosting.DedicatedServer)
            {
                GUILayout.Label("Build a standalone dedicated server", EditorStyles.boldLabel);
                Text("1. Install Windows or Linux Dedicated Server Build Support for your Unity version through Unity Hub. 2. Open File > Build Profiles (Unity 6) or Build Settings (older versions), add/select a Dedicated Server target for Windows or Linux. Include the bootstrap/game scene and ensure the server loads it directly, bypassing client menus.");
                Text("3. In NetworkManager enable Start Server Flags for server builds and exclude server builds from Start Client Flags. Client builds must start client only when joining. Use UNITY_SERVER in your own scripts if needed to skip client UI, input, cameras and audio. Keep server gameplay, spawning and physics running headless.");
                Text("4. Build server into a separate folder, for example Builds/Server; build clients separately with matching content. Start the server executable (optional -batchmode -nographics -logFile server.log for desktop headless testing). Check logs for listening and no local player. Connect two clients using localhost first, then the server's LAN/public address.");
                Text("5. For community hosting, distribute the server build separately (Steam dedicated server tool or a ZIP). Document port/protocol, startup command, server settings and firewall/router forwarding. UDP needs UDP; WebSockets use TCP and WSS for secure browser clients. A normal Steam game build is not itself a dedicated server. Lobby/server discovery can be added later.");
                Link("PurrNet game server hosting", Docs + "game-server-hosting");
                Link("Unity Dedicated Server build guide", "https://docs.unity3d.com/6000.0/Documentation/Manual/dedicated-server-build.html");
                Confirm("serverBuild", "I built and tested a server-only executable with independent clients.");
            }
            else Text("Listen server: a player hosts and plays. A separate standalone server is optional unless you want persistent/self-hosted community servers.");
            Text("Confirm production hosting, startup scene in the active build profile, build parity, platform transport compatibility, dedicated server headless behavior if applicable, authentication, rate limiting, and capacity testing.");
            Confirm("deployment", "I reviewed deployment configuration and production security.");
            Action("Copy validation report", () => EditorGUIUtility.systemCopyBuffer = "PurrNet Setup Wizard\nScene: " + SceneManager.GetActiveScene().name + "\nPurrNet: " + api.Version + "\nProject start: " + plan.projectStart + "\nProfile: " + plan.kind + " / " + plan.hosting + " / " + plan.platform + " / " + plan.route + "\n" + string.Join("\n", titles.Select((t, i) => t + ": " + results[i].status + " - " + results[i].message)));
            Action("Reset confirmations for this scene", () => { if (EditorUtility.DisplayDialog("Reset wizard progress?", "Scene and prefab assets will not be modified.", "Reset", "Cancel")) { plan.confirmed.Clear(); plan.configured = false; Step(0); } });
            Link("PurrNet documentation", Docs); Link("GitHub issues", "https://github.com/PurrNet/PurrNet/issues");
        }
    }
}
