using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Тип места на машине. Место решает, как работает деталь:
    /// в слоте колеса всё катится как колесо, в слоте мотора — даёт мощность (если может), и т. д.
    /// </summary>
    public enum SlotType { Body, Wheel, Steering, Engine, Seat, Side }

    /// <summary>
    /// Точка крепления («место под скотч»). Дочерний объект детали.
    /// Прикрученная деталь встаёт в позицию и поворот точки.
    /// Принимает любую деталь: колесо в слот руля, зонт на багажник — пожалуйста.
    /// </summary>
    public class AttachPoint : MonoBehaviour
    {
        public static readonly List<AttachPoint> All = new List<AttachPoint>();

        [Tooltip("Что это за место. От него зависит, как будет работать прикрученная деталь.")]
        [SerializeField] SlotType slot = SlotType.Body;
        [Tooltip("Только для колёс: поворачивает ли рулём (передняя пара).")]
        [SerializeField] bool steers = false;
        [Tooltip("Только для сидений: место водителя. Кресло здесь — водительское (F — за руль).")]
        [SerializeField] bool driver = false;
        [Tooltip("Подпись для игрока. Пусто = имя объекта без «AP_».")]
        [SerializeField] string label = "";

        [SerializeField] bool settleOnModel = true;

        [SerializeField] bool useMountPosition;

        internal bool UseMountPosition => useMountPosition;
        internal bool SettleOnModel => settleOnModel;
        public SlotType Slot => slot;
        public bool Steers => slot == SlotType.Wheel && steers;
        public bool IsDriver => slot == SlotType.Seat && driver;
        public string Label => string.IsNullOrEmpty(label) ? DefaultLabel() : label;

        public Part Owner { get; private set; }
        public Part Occupant { get; internal set; }
        public bool Occupied => Occupant != null;

        static readonly string[] SlotNames = { "Кузов", "Колесо", "Руль", "Мотор", "Сиденье", "Борт" };
        public static string SlotName(SlotType slot) => SlotNames[(int)slot];

        void Awake()
        {
            Owner = GetComponentInParent<Part>();
            if (Owner == null || (slot != SlotType.Steering && !IsDriver)) return;
            var center = Owner.transform.InverseTransformPoint(transform.position);
            center.x = 0f;
            transform.position = Owner.transform.TransformPoint(center);
        }
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        /// <summary>Ставить можно что угодно куда угодно — как оно будет работать, решает слот.</summary>
        public bool Accepts(Part part) => part != null && (!FramePowerMount ||
            (Owner is ChassisFrame frame && frame.IsConfigured && (part is EnginePart || part is ThrusterPart)));

        internal bool FramePowerMount { get; private set; }

        internal void ConfigureFramePowerMount(string title)
        {
            // Side сохраняет и привод двигателя, и режим нитро у ускорителя.
            slot = SlotType.Side;
            label = title;
            FramePowerMount = true;
        }

        string DefaultLabel()
        {
            string n = name.StartsWith("AP_") ? name.Substring(3) : name;
            return n.Replace('_', ' ');
        }

        void OnDrawGizmos()
        {
            Gizmos.color = Occupied ? Color.red
                : slot == SlotType.Wheel ? Color.cyan
                : slot == SlotType.Steering ? Color.yellow
                : slot == SlotType.Engine ? new Color(1f, 0.5f, 0f)
                : slot == SlotType.Seat ? Color.magenta
                : slot == SlotType.Side ? new Color(0.6f, 0.6f, 0.65f)
                : Color.green;
            Gizmos.DrawWireSphere(transform.position, 0.15f);
            Gizmos.DrawRay(transform.position, transform.forward * 0.4f);
        }
    }
}
