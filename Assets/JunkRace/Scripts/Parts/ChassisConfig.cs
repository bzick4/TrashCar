using System;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Редактируемая конфигурация универсальной рамы под конкретный корпус.
    /// Точки колёс — локальные координаты корня рамы (Unity; эталон — пустые узлы Wheel_* в FBX).
    /// </summary>
    [CreateAssetMenu(menuName = "JunkRace/Рама/Конфигурация", fileName = "ChassisConfig", order = 0)]
    public class ChassisConfig : ScriptableObject
    {
        [Tooltip("DisplayName корпуса (Ванна, Диван, …).")]
        public string hullDisplayName = "Ванна";

        [Tooltip("Имя FBX в Assets/Prefab/Car/Chassis без расширения.")]
        public string chassisModel = "bathtub_buggy";

        [Header("Колёса (локальные, Unity)")]
        public Vector3 wheelFrontLeft;
        public Vector3 wheelFrontRight;
        public Vector3 wheelRearLeft;
        public Vector3 wheelRearRight;

        [Header("Корпус на раме")]
        public Vector3 bodyOffset = Vector3.zero;
        public Vector3 bodyEuler = Vector3.zero;

        [Header("Коллайдер")]
        public Vector3 colliderCenter = new Vector3(0f, 0.3f, 0f);
        public Vector3 colliderSize = new Vector3(1.4f, 0.5f, 2.4f);

        public Vector3 WheelLocal(string pointName)
        {
            switch (pointName)
            {
                case "Wheel_FrontLeft": return wheelFrontLeft;
                case "Wheel_FrontRight": return wheelFrontRight;
                case "Wheel_RearLeft": return wheelRearLeft;
                case "Wheel_RearRight": return wheelRearRight;
                default: return Vector3.zero;
            }
        }

        public static bool IsWheelPointName(string n) =>
            n == "Wheel_FrontLeft" || n == "Wheel_FrontRight"
            || n == "Wheel_RearLeft" || n == "Wheel_RearRight";

        /// <summary>Перевод координат пустого узла Blender (Z-up, -Y вперёд) → Unity.</summary>
        public static Vector3 BlenderEmptyToUnity(Vector3 blender) =>
            new Vector3(-blender.x, blender.z, -blender.y);
    }
}
