using System;
using System.Collections.Generic;
using UnityEditor;

namespace Unitycoder.PurrNetSetupWizard
{
    internal enum ProjectStart { NotSelected, NewGame, ExistingGame }
    internal enum GameKind { CasualCoop, Competitive, Racing, Survival, SocialSimulation, Strategy }
    internal enum Hosting { ListenServer, DedicatedServer, Relay, Steam }
    internal enum Platform { Desktop, Mobile, WebGL, DesktopAndWeb, MobileAndWeb, DesktopAndMobile, DesktopMobileAndWeb }
    internal enum Route { Direct, PurrRelay, SteamNetworking, DirectAndSteam }
    internal enum Movement { OwnerDriven, ServerDriven, Prediction, None }
    internal enum Avatar { ExistingPrefab, CreateTestPrefab, NoAvatar }
    [Serializable]
    internal sealed class ScenePlan
    {
        public string sceneKey;
        public int step;
        public ProjectStart projectStart;
        public GameKind kind;
        public Hosting hosting;
        public Route route;
        public bool steamRelease;
        public bool profileMigrated;
        public bool Web => platform == Platform.WebGL || platform == Platform.DesktopAndWeb || platform == Platform.MobileAndWeb || platform == Platform.DesktopMobileAndWeb;
        public bool Native => platform != Platform.WebGL;
        public bool Mobile => platform == Platform.Mobile || platform == Platform.MobileAndWeb || platform == Platform.DesktopAndMobile || platform == Platform.DesktopMobileAndWeb;
        public void Migrate()
        {
            if (profileMigrated) return;
            if (hosting == Hosting.Relay) { hosting = Hosting.ListenServer; route = Route.PurrRelay; }
            if (hosting == Hosting.Steam) { hosting = Hosting.ListenServer; route = Route.SteamNetworking; steamRelease = true; }
            profileMigrated = true;
        }
        public void CopyProfile(ScenePlan source)
        {
            source.Migrate();
            projectStart = source.projectStart; kind = source.kind; hosting = source.hosting; route = source.route; steamRelease = source.steamRelease;
            platform = source.platform; movement = source.movement; avatar = source.avatar; players = source.players; playerGuid = source.playerGuid;
            profileMigrated = true; configured = false; step = 0; confirmed.Clear();
        }
        public Platform platform;
        public Movement movement;
        public Avatar avatar;
        public int players = 4;
        public string playerGuid;
        public bool configured;
        public List<string> confirmed = new List<string>();
        public bool Has(string key) => confirmed.Contains(key);
        public void Set(string key, bool value)
        {
            if (value && !Has(key)) confirmed.Add(key);
            else if (!value) confirmed.Remove(key);
        }
        public void ClearFromPlayer()
        {
            confirmed.RemoveAll(x => x == "legacyPlayerReviewed" || x == "scenePlayerException" || x == "legacySmoke" || x == "legacyScripts" || x == "connection" || x == "registry" || x == "registryIndirect" || x == "spawnPoints" || x == "spawn" || x == "movement" || x == "ownership" || x == "stateDeferred" || x == "state" || x == "testHost" || x == "testRemote" || x == "testLate" || x == "testDisconnect" || x == "testAuthority" || x == "testDeployment" || x == "deployment" || x == "serverBuild");
        }
    }
    [FilePath("ProjectSettings/PurrNetSetupWizard.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class WizardState : ScriptableSingleton<WizardState>
    {
        public List<ScenePlan> plans = new List<ScenePlan>();
        public ScenePlan Get(string key)
        {
            var plan = plans.Find(x => x.sceneKey == key);
            if (plan != null) { if (!plan.profileMigrated) { plan.Migrate(); Store(); } return plan; }
            plan = new ScenePlan { sceneKey = key, profileMigrated = true };
            plans.Add(plan);
            Store();
            return plan;
        }
        public void Store() => Save(true);
    }
}
