using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JunkRace.EditorTools
{
    /// <summary>
    /// Радиальное размытие нитро (в духе GTA): Full Screen Pass в рендерерах URP.
    /// Материал — Resources, чтобы FollowCamera находил его и в билде.
    /// Силу (_Strength) крутит FollowCamera по NitroBonus; 0 — pass-through.
    /// </summary>
    public static class NitroBlurBuilder
    {
        static readonly string[] RendererPaths = { "Assets/Settings/PC_Renderer.asset", "Assets/Settings/Mobile_Renderer.asset" };
        const string SettingsFolder = "Assets/JunkRace/Settings";
        const string ResourcesFolder = "Assets/JunkRace/Resources";
        const string MatPath = ResourcesFolder + "/JR_NitroRadial.mat";
        const string FeatureName = "Нитро (радиальное размытие)";
        public const string ShaderName = "Hidden/JunkRace/NitroRadialBlur";
        public const string ResourcePath = "JR_NitroRadial";

        [MenuItem("JunkRace/Нитро: радиальное размытие (установить)")]
        public static void Install()
        {
            EnsureFolders();
            var mat = LoadOrCreateMaterial();
            if (mat == null) return;
            foreach (var path in RendererPaths) EnsureFeature(path, mat);
            AssetDatabase.SaveAssets();
            Debug.Log("JunkRace: радиальное размытие нитро установлено в рендереры. " +
                      "Силу крутит FollowCamera при NitroBonus; материал — Resources/JR_NitroRadial.");
        }

        [MenuItem("JunkRace/Нитро: радиальное размытие (убрать)")]
        public static void Remove()
        {
            foreach (var path in RendererPaths)
            {
                var data = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(path);
                if (data == null) continue;
                foreach (var f in data.rendererFeatures)
                    if (f is FullScreenPassRendererFeature fs && fs.name == FeatureName) f.SetActive(false);
                EditorUtility.SetDirty(data);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("JunkRace: фича нитро-размытия выключена (не удалена).");
        }

        static Material LoadOrCreateMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (m != null) return m;
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogWarning($"JunkRace: не найден шейдер {ShaderName} — материал не создан.");
                return null;
            }
            m = new Material(shader) { name = "JR_NitroRadial" };
            m.SetFloat("_Strength", 0f);
            AssetDatabase.CreateAsset(m, MatPath);
            return m;
        }

        static void EnsureFeature(string rendererPath, Material mat)
        {
            var data = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
            if (data == null) return;
            foreach (var f in data.rendererFeatures)
                if (f is FullScreenPassRendererFeature fs && (fs.name == FeatureName || fs.passMaterial == mat))
                {
                    fs.passMaterial = mat;
                    fs.SetActive(true);
                    EditorUtility.SetDirty(fs);
                    return;
                }

            var feature = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
            feature.name = FeatureName;
            feature.passMaterial = mat;
            feature.passIndex = 0;
            // После атмосферы, до постобработки — шлейф виден, но не ест bloom/виньетку.
            feature.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingPostProcessing;
            feature.fetchColorBuffer = true;
            feature.requirements = ScriptableRenderPassInput.None;
            AssetDatabase.AddObjectToAsset(feature, data);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);

            var so = new SerializedObject(data);
            var list = so.FindProperty("m_RendererFeatures");
            var map = so.FindProperty("m_RendererFeatureMap");
            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = feature;
            map.arraySize++;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            so.ApplyModifiedPropertiesWithoutUndo();
            data.SetDirty();
            EditorUtility.SetDirty(data);
        }

        static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder(SettingsFolder))
                AssetDatabase.CreateFolder("Assets/JunkRace", "Settings");
            if (!AssetDatabase.IsValidFolder(ResourcesFolder))
                AssetDatabase.CreateFolder("Assets/JunkRace", "Resources");
        }
    }
}
