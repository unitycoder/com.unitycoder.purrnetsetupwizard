using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Unitycoder.PurrNetSetupWizard
{
    // No compile-time dependency on PurrNet. Unknown serialized layouts are never written.
    internal sealed class PurrApi
    {
        public const string PackageId = "dev.purrnet.purrnet";
        public const string StableUrl = "https://github.com/PurrNet/PurrNet.git?path=/Assets/PurrNet#release";
        public const string Baseline = "1.26.1";
        readonly Dictionary<string, Type> types = new Dictionary<string, Type>();
        public PurrApi()
        {
            foreach (var t in TypeCache.GetTypesDerivedFrom<Component>().Concat(TypeCache.GetTypesDerivedFrom<ScriptableObject>()))
            {
                if (t.Namespace == null || !(t.Namespace == "PurrNet" || t.Namespace.StartsWith("PurrNet.", StringComparison.Ordinal))) continue;
                if (t.ContainsGenericParameters) continue;
                if (!types.ContainsKey(t.Name)) types.Add(t.Name, t);
            }
        }
        public Type TypeOf(params string[] names)
        {
            foreach (var name in names) if (types.TryGetValue(name, out var t)) return t;
            return null;
        }
        public Type ManagerType => TypeOf("NetworkManager");
        public Type IdentityType => TypeOf("NetworkIdentity");
        public Type SpawnerType => TypeOf("PlayerSpawner", "SimplePlayerSpawner");
        public bool Installed => ManagerType != null;
        public string Version
        {
            get
            {
                if (ManagerType == null) return "Not installed";
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(ManagerType.Assembly);
                return info != null ? info.version : "Assets import (version unknown)";
            }
        }
        public static Component[] SceneComponents(Type type)
        {
            if (type == null) return Array.Empty<Component>();
            var list = new List<Component>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || EditorSceneManager.IsPreviewScene(scene)) continue;
                foreach (var root in scene.GetRootGameObjects()) list.AddRange(root.GetComponentsInChildren(type, true));
            }
            return list.Where(x => x != null).ToArray();
        }
        public static bool Enabled(Component c) => c && c.gameObject.activeInHierarchy && (!(c is Behaviour b) || b.enabled);
        public static string Normalize(string s) => new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        // Match a top-level serialized field by explicit names, or a uniquely typed field.
        public static string Field(Object target, Type expected, params string[] aliases)
        {
            if (!target) return null;
            var so = new SerializedObject(target);
            var names = aliases.Select(Normalize).ToArray();
            var it = so.GetIterator();
            var matches = new List<string>();
            var typed = new List<string>();
            bool enter = true;
            while (it.Next(enter))
            {
                enter = false;
                if (it.depth != 0 || it.propertyType != SerializedPropertyType.ObjectReference || it.name == "m_Script" || it.name.StartsWith("m_")) continue;
                var fieldType = GetFieldType(target.GetType(), it.name);
                if (fieldType == null) continue;
                // The field may be declared as a transport base class, for example.
                bool compatible = expected == null || fieldType.IsAssignableFrom(expected) || expected.IsAssignableFrom(fieldType);
                if (!compatible) continue;
                if (names.Contains(Normalize(it.name))) matches.Add(it.propertyPath);
                if (expected != null && fieldType != typeof(Object) && (fieldType == expected || fieldType.IsAssignableFrom(expected))) typed.Add(it.propertyPath);
            }
            return matches.Count == 1 ? matches[0] : matches.Count == 0 && typed.Count == 1 ? typed[0] : null;
        }
        static Type GetFieldType(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f.FieldType;
            }
            return null;
        }
        public static string Scalar(Object target, SerializedPropertyType kind, params string[] aliases)
        {
            if (!target) return null;
            var names = aliases.Select(Normalize).ToArray();
            var it = new SerializedObject(target).GetIterator();
            string found = null;
            while (it.Next(true))
            {
                if (it.propertyType != kind || !names.Contains(Normalize(it.name))) continue;
                string value;
                switch (kind)
                {
                    case SerializedPropertyType.Boolean: value = it.boolValue.ToString(); break;
                    case SerializedPropertyType.Integer: value = it.longValue.ToString(); break;
                    case SerializedPropertyType.String: value = it.stringValue; break;
                    case SerializedPropertyType.Enum: value = "raw value " + it.intValue; break;
                    default: return null;
                }
                if (found != null) return null;
                found = value;
            }
            return found;
        }
        public static Object Read(Object target, string path)
        {
            if (!target || string.IsNullOrEmpty(path)) return null;
            var p = new SerializedObject(target).FindProperty(path);
            return p != null && p.propertyType == SerializedPropertyType.ObjectReference ? p.objectReferenceValue : null;
        }
        public static bool Write(Object target, string path, Object value)
        {
            if (!target || string.IsNullOrEmpty(path) || !value) return false;
            var so = new SerializedObject(target);
            var p = so.FindProperty(path);
            var fieldType = GetFieldType(target.GetType(), path);
            if (p == null || p.propertyType != SerializedPropertyType.ObjectReference || fieldType == null || !fieldType.IsInstanceOfType(value)) return false;
            Undo.RecordObject(target, "PurrNet Wizard: Assign reference");
            p.objectReferenceValue = value;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(target);
            if (target is Component c && c.gameObject.scene.IsValid())
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(c);
                EditorSceneManager.MarkSceneDirty(c.gameObject.scene);
            }
            return Read(target, path) == value;
        }
        public string RulesField(Component manager) => Field(manager, TypeOf("NetworkRules"), "networkRules", "rules");
        public string PrefabsField(Component manager) => Field(manager, TypeOf("NetworkPrefabs"), "networkPrefabs", "prefabs", "networkPrefabsAsset", "prefabProvider");
        public string TransportField(Component manager) => Field(manager, null, "transport", "networkTransport", "transportComponent");
        public string PlayerField(Component spawner) => Field(spawner, typeof(GameObject), "playerPrefab", "prefab", "player", "playerObject");
        public string[] RequiredTransports(ScenePlan plan)
        {
            var names = new List<string>();
            if (plan.route == Route.PurrRelay) return new[] { "PurrTransport" };
            if (plan.route != Route.SteamNetworking)
            {
                if (plan.Native) names.Add("UDPTransport");
                if (plan.Web) names.Add("WebTransport");
            }
            if (plan.route == Route.SteamNetworking || plan.route == Route.DirectAndSteam) names.Add("SteamTransport");
            return names.ToArray();
        }
        public Type TransportType(string name)
        {
            if (name == "UDPTransport") return TypeOf(name, "UdpTransport");
            if (name == "WebTransport") return TypeOf(name, "WebSocketTransport", "WebsocketTransport");
            if (name == "SteamTransport") return TypeOf(name, "SteamworksTransport", "SteamworksNetTransport", "FacepunchTransport");
            return TypeOf(name);
        }
        public Type DesiredTransport(ScenePlan plan)
        {
            var names = RequiredTransports(plan);
            return TransportType(names.Length > 1 ? "CompositeTransport" : names[0]);
        }
        public static Component[] TransportReferences(Component composite)
        {
            if (!composite) return Array.Empty<Component>();
            var list = new List<Component>();
            var it = new SerializedObject(composite).GetIterator();
            while (it.Next(true))
                if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is Component c && c != composite && c.GetType().Name.EndsWith("Transport", StringComparison.OrdinalIgnoreCase) && !list.Contains(c)) list.Add(c);
            return list.ToArray();
        }
        // Only recognize a uniquely named serialized array. Never guess at a custom provider.
        public static SerializedProperty SpawnPoints(SerializedObject so)
        {
            var it = so.GetIterator();
            SerializedProperty found = null;
            while (it.Next(true))
            {
                if (!it.isArray || it.propertyType == SerializedPropertyType.String || Normalize(it.name) != "spawnpoints") continue;
                if (found != null) return null;
                found = it.Copy();
            }
            return found;
        }
        public static int SpawnPointCount(Component spawner)
        {
            if (!spawner) return -1;
            var so = new SerializedObject(spawner);
            var points = SpawnPoints(so);
            if (points == null) return -1;
            int count = 0;
            for (int i = 0; i < points.arraySize; i++)
            {
                var item = points.GetArrayElementAtIndex(i);
                if (item.propertyType != SerializedPropertyType.ObjectReference) return -1;
                if (item.objectReferenceValue is Transform || item.objectReferenceValue is GameObject) count++;
            }
            return count;
        }
        public Object FindRule(string preset)
        {
            var type = TypeOf("NetworkRules");
            if (type == null) return null;
            foreach (var guid in AssetDatabase.FindAssets("t:" + type.Name))
            {
                var asset = AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(guid), type);
                if (asset && (Normalize(asset.name) == Normalize(preset) || Normalize(asset.name) == Normalize(preset + "Rules"))) return asset;
            }
            return null;
        }
        public static bool References(Object target, Object wanted)
        {
            if (!target || !wanted) return false;
            var it = new SerializedObject(target).GetIterator();
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                var value = it.objectReferenceValue;
                if (value == wanted || (wanted is GameObject go && value is Component c && c.gameObject == go)) return true;
            }
            return false;
        }
        public static GameObject Player(ScenePlan plan) => string.IsNullOrEmpty(plan.playerGuid) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(plan.playerGuid));
        public static bool HasComponent(GameObject go, Type type) => go && type != null && go.GetComponentInChildren(type, true) != null;
        public static string EnsureFolder()
        {
            const string root = "Assets/PurrNetWizard";
            if (!AssetDatabase.IsValidFolder(root)) AssetDatabase.CreateFolder("Assets", "PurrNetWizard");
            return root;
        }
        public static GameObject CreateTestPrefab(Type sync)
        {
            if (sync == null) throw new InvalidOperationException("NetworkTransform was not found.");
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            try
            {
                go.name = "WizardTestPlayer";
                go.AddComponent(sync);
                var path = AssetDatabase.GenerateUniqueAssetPath(EnsureFolder() + "/WizardTestPlayer.prefab");
                return PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally { Object.DestroyImmediate(go); }
        }
        public static void AddPrefabComponent(GameObject prefab, Type type)
        {
            if (!prefab || type == null || !AssetDatabase.IsOpenForEdit(prefab)) throw new InvalidOperationException("Prefab is missing or read-only.");
            string path = AssetDatabase.GetAssetPath(prefab);
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || PrefabUtility.GetPrefabAssetType(prefab) == PrefabAssetType.Model) throw new InvalidOperationException("Use an editable prefab under Assets, not an imported model.");
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (!root.GetComponent(type)) root.AddComponent(type);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
