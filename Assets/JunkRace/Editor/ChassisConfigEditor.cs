using UnityEditor;
using UnityEngine;

namespace JunkRace.Editor
{
    [CustomEditor(typeof(ChassisConfig)), CanEditMultipleObjects]
    sealed class ChassisConfigEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (DrawDefaultInspector() && Application.isPlaying)
                foreach (var frame in UnityEngine.Object.FindObjectsByType<ChassisFrame>(FindObjectsSortMode.None))
                    if (frame != null && frame.Active != null && System.Array.IndexOf(targets, frame.Active) >= 0)
                        frame.RefreshDimensions();

            if (targets.Length != 1) return;
            var config = (ChassisConfig)target;
            var front = config.WheelLocal("Wheel_FrontRight");
            var rear = config.WheelLocal("Wheel_RearRight");
            EditorGUILayout.HelpBox(
                $"Колея по креплениям спереди: {front.x - config.WheelLocal("Wheel_FrontLeft").x:F2} м\n" +
                $"Сзади: {rear.x - config.WheelLocal("Wheel_RearLeft").x:F2} м\nБаза: {front.z - rear.z:F2} м",
                MessageType.Info);
        }
    }
}
