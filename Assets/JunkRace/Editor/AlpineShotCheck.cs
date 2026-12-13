using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace JunkRace.EditorTools
{
    // Only a fresh, explicit request may start the standalone benchmark.
    [InitializeOnLoad]
    internal static class AlpineShotCheck
    {
        const string Key = "JunkRace.Medium.Capture";
        const string Request = "Temp/AlpineCheck.request";
        const string ScenePath = "Assets/JunkRace/VisualOverhaul/JunkRace_VisualBenchmark.unity";
        static double _nextCheck;

        static AlpineShotCheck()
        {
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnModeChanged;
        }

        static void OnModeChanged(PlayModeStateChange mode)
        {
            if (mode == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseString(Key);
                SessionState.EraseBool(Key + ".requested");
            }
        }

        const string CaptureMenu = "JunkRace/Visual Overhaul/Capture Medium";

        [MenuItem(CaptureMenu, true)]
        static bool CanCapture() => SceneManager.GetActiveScene().path == ScenePath &&
            SceneManager.sceneCount == 1 && !SceneManager.GetActiveScene().isDirty &&
            !EditorApplication.isPlayingOrWillChangePlaymode && EditorSceneManager.playModeStartScene == null;

        [MenuItem(CaptureMenu)]
        static void RequestCapture() => File.WriteAllText(Request, CurrentEditor());

        static string CurrentEditor()
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            return process.Id.ToString();
        }

        // Editor-only probes. No movement of the in-game camera or the car.
        static void CaptureEnvironment(string path)
        {
            Camera source = Camera.main;
            if (!source) return;
            var probe = new GameObject("Medium lighting check", typeof(Camera));
            var cam = probe.GetComponent<Camera>();
            cam.CopyFrom(source);
            cam.enabled = false;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.requiresDepthTexture = true;
            data.antialiasing = source.GetUniversalAdditionalCameraData().antialiasing;
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var frame = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                cam.aspect = (float)target.width / target.height;
                View("Lake", new Vector3(-47, 37, 100), new Vector3(-134, 24, 332));
                View("Road", new Vector3(15, 15, 136), new Vector3(-10, 12, 203));
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(frame);
                UnityEngine.Object.Destroy(probe);
            }

            void View(string label, Vector3 eye, Vector3 focus)
            {
                cam.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(focus - eye));
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                RenderPipeline.SubmitRenderRequest(cam, request);
                RenderTexture.active = target;
                frame.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                File.WriteAllBytes(Path.ChangeExtension(path, label + ".png"), frame.EncodeToPNG());
                RenderTexture.active = previous;
            }
        }

        static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextCheck) return;
            _nextCheck = now + 0.5;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || Application.isBatchMode) return;
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || SceneManager.sceneCount != 1) return;

            string shot = SessionState.GetString(Key, "");
            if (shot.Length == 0)
            {
                if (!File.Exists(Request)) return;
                DateTime stamp = File.GetLastWriteTimeUtc(Request);
                string editor = File.ReadAllText(Request);
                File.Delete(Request);
                if (editor != CurrentEditor() || !CanCapture()) return;
                SessionState.SetString(Key, "Temp/Alpine-" + stamp.Ticks + ".png");
                AssetDatabase.Refresh();
                _nextCheck += 1;
                return;
            }

            if (!EditorApplication.isPlaying)
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (scene.isDirty || EditorSceneManager.playModeStartScene != null || EditorUtility.scriptCompilationFailed)
                {
                    SessionState.EraseString(Key);
                    return;
                }
                EditorApplication.EnterPlaymode();
                return;
            }

            if (EditorApplication.isPaused || Time.frameCount < 12) return;
            if (!SessionState.GetBool(Key + ".requested", false))
            {
                SessionState.SetBool(Key + ".requested", true);
                ScreenCapture.CaptureScreenshot(shot);
                CaptureEnvironment(shot);
                _nextCheck += 1;
                return;
            }
            if (File.Exists(shot) || Time.frameCount > 350)
            {
                SessionState.EraseString(Key);
                SessionState.EraseBool(Key + ".requested");
                EditorApplication.ExitPlaymode();
            }
        }
    }
}
