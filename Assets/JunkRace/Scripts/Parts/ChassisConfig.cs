using UnityEngine;

namespace JunkRace
{
    public enum VehicleClass { Medium, Light, Heavy }

    /// <summary>
    /// Редактируемая конфигурация универсальной рамы под конкретный корпус.
    /// Точки колёс — локальные координаты корня рамы (Unity; эталон — пустые узлы Wheel_* в FBX).
    /// Имена точек в сцене имеют префикс AP_ — методы ниже его снимают.
    /// </summary>
    [CreateAssetMenu(menuName = "JunkRace/Рама/Конфигурация", fileName = "ChassisConfig", order = 0)]
    public class ChassisConfig : ScriptableObject
    {
        [Tooltip("DisplayName корпуса (Ванна, Диван, …).")]
        public string hullDisplayName = "Ванна";
        public VehicleClass vehicleClass;

        [Tooltip("Имя FBX в Assets/Prefab/Car/Chassis без расширения.")]
        public string chassisModel = "bathtub_buggy";

        [Header("Расширение рамы · метры")]
        [Min(0), InspectorName("На каждую сторону"), Tooltip("Добавка слева и справа. Общая прибавка к колее вдвое больше.")]
        public float extraPerSide;
        [Min(0), InspectorName("Вперёд и назад"), Tooltip("Добавка с каждого торца. Средняя ось остаётся на месте.")]
        public float extraPerEnd;

        public Vector3 ExpandedSize => colliderSize + new Vector3(2 * extraPerSide, 0, 2 * extraPerEnd);

        [Header("Крепления двигателя и ускорителя из FBX")]
        public Vector3 powerFront, powerRear;

        [Header("Исходные точки колёс из FBX")]
        public Vector3 wheelFrontLeft;
        public Vector3 wheelFrontRight;
        public Vector3 wheelRearLeft;
        public Vector3 wheelRearRight;
        [Tooltip("Средняя пара (6-колёсные шасси). Vector3.zero — точек нет.")]
        public Vector3 wheelMiddleLeft;
        public Vector3 wheelMiddleRight;

        [Header("Корпус на раме")]
        public Vector3 bodyOffset = Vector3.zero;
        public Vector3 bodyEuler = Vector3.zero;

        [Header("Коллайдер")]
        public Vector3 colliderCenter = new Vector3(0f, 0.3f, 0f);
        public Vector3 colliderSize = new Vector3(1.4f, 0.5f, 2.4f);

        /// <summary>Снять префикс AP_ с имени точки сцены.</summary>
        public static string Bare(string n) =>
            !string.IsNullOrEmpty(n) && n.StartsWith("AP_") ? n.Substring(3) : n;

        public Vector3 WheelLocal(string pointName)
        {
            var point = OriginalWheel(pointName);
            if (point == Vector3.zero) return point;
            return Extend(point, Bare(pointName).Contains("Middle"));
        }

        internal Vector3 Extend(Vector3 p, bool middle = false) =>
            p + new Vector3(Mathf.Sign(p.x) * extraPerSide, 0, middle ? 0 : Mathf.Sign(p.z) * extraPerEnd);

        Vector3 OriginalWheel(string pointName)
        {
            switch (Bare(pointName))
            {
                case "Wheel_FrontLeft": return wheelFrontLeft;
                case "Wheel_FrontRight": return wheelFrontRight;
                case "Wheel_RearLeft": return wheelRearLeft;
                case "Wheel_RearRight": return wheelRearRight;
                case "Wheel_MiddleLeft": return wheelMiddleLeft;
                case "Wheel_MiddleRight": return wheelMiddleRight;
                default: return Vector3.zero;
            }
        }

        /// <summary>Есть ли в конфиге эта точка колеса (средняя пара — только если задана).</summary>
        public bool HasWheelPoint(string pointName)
        {
            switch (Bare(pointName))
            {
                case "Wheel_FrontLeft":
                case "Wheel_FrontRight":
                case "Wheel_RearLeft":
                case "Wheel_RearRight":
                    return true;
                case "Wheel_MiddleLeft":
                    return wheelMiddleLeft != Vector3.zero;
                case "Wheel_MiddleRight":
                    return wheelMiddleRight != Vector3.zero;
                default:
                    return false;
            }
        }

        public static bool IsWheelPointName(string n) =>
            Bare(n) is "Wheel_FrontLeft" or "Wheel_FrontRight"
                or "Wheel_RearLeft" or "Wheel_RearRight"
                or "Wheel_MiddleLeft" or "Wheel_MiddleRight";

        /// <summary>Перевод координат пустого узла Blender (Z-up, -Y вперёд) → Unity.</summary>
        public static Vector3 BlenderEmptyToUnity(Vector3 blender) =>
            new Vector3(-blender.x, blender.z, -blender.y);
    }
}
