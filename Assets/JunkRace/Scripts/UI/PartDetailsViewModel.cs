using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace JunkRace
{
    sealed class PartDetailsViewModel
    {
        const string Up = "#7CFC7C", Down = "#FF7A6B", Same = "#C8C2B8", Meh = "#FFD25A";
        readonly List<string> lines = new();
        readonly StringBuilder sb = new();
        readonly StringBuilder footer = new();
        readonly List<StatRow> rows = new();
        Part selectedPart;
        AttachPoint selectedPoint;
        Vehicle selectedTarget;
        int selectedRevision;
        bool onPaper;
        string rowsText;

        internal struct StatRow { public string Icon, Label, Value; public int Arrow; public float Bar; }
        internal IReadOnlyList<StatRow> Rows => rows;
        internal string Body { get; private set; }
        internal string Footer { get; private set; }
        internal string CDown => onPaper ? "#B3261E" : Down;
        string CUp => onPaper ? "#2E7D1E" : Up;
        string CSame => onPaper ? "#5B4A3A" : Same;
        string CMeh => onPaper ? "#9A6A00" : Meh;

        internal void Inspect(Part part, AttachPoint point, Vehicle target)
        {
            var hull = part.Vehicle != null && part.Vehicle.RootPart == part ? part.Vehicle : part.GetComponent<Vehicle>();
            var assembly = hull != null ? hull : part.Vehicle != null ? part.Vehicle : target;
            var mount = part.MountedOn != null ? part.MountedOn : point;
            int revision = assembly != null ? assembly.AssemblyRevision : 0;
            if (selectedPart == part && selectedPoint == mount && selectedTarget == assembly && selectedRevision == revision) return;

            selectedPart = part;
            selectedPoint = mount;
            selectedTarget = assembly;
            selectedRevision = revision;
            sb.Clear(); rows.Clear(); footer.Clear();
            rowsText = null;
            sb.Append("<color=#8FE39A>Ставится как: ").Append(part.FitsAs()).Append("</color>\n");
            if (!string.IsNullOrEmpty(part.Description))
                sb.Append("<i>").Append(part.Description).Append("</i>\n");

            lines.Clear();
            part.DescribeStats(lines);
            if (lines.Count > 0) sb.Append('\n');
            foreach (var l in lines) sb.Append("• ").Append(l).Append('\n');

            if (hull != null)
            {
                sb.Append("\n<b>Как корпус машины:</b>");
                AppendEstimate(VehicleStats.Estimate(hull));
            }
            else if (part.MountedOn != null && part.Vehicle != null)
            {
                // Уже прикручена: что она даёт сейчас и что будет, если снять.
                var v = part.Vehicle;
                sb.Append("\n<b>Стоит на «").Append(v.RootPart.DisplayName).Append("» → ").Append(part.MountedOn.Label).Append(":</b>\n");
                AppendSlotEffect(part, part.MountedOn.Slot, part.MountedOn.Steers);
                sb.Append("<b>Если снять:</b>");
                AppendComparison(VehicleStats.Estimate(v), VehicleStats.EstimateWithout(v, part));
            }
            else
            {
                // Куда прикрутим: в точку под прицелом, иначе к ближайшей машине в родной слот детали.
                if (target != null)
                {
                    sb.Append("\n<b>Если прикрутить к корпусу:</b>\n");
                    AppendSlotEffect(part, point != null ? point.Slot : part.NativeSlot, point != null && point.Steers);
                    AppendComparison(VehicleStats.Estimate(target), VehicleStats.EstimateWith(target, part, point));
                }
                else
                {
                    footer.Append("<color=#C8C2B8>Подойди к корпусу, чтобы сравнить</color>");
                }
            }
            Body = sb.ToString().TrimEnd('\n');
            Footer = footer.ToString();

        }

        internal void ShowVehicle(Vehicle vehicle, VehicleEstimate estimate, bool paper)
        {
            if (Footer != null && selectedTarget == vehicle && selectedPart == null && onPaper == paper &&
                (vehicle == null || selectedRevision == vehicle.AssemblyRevision)) return;
            selectedPart = null;
            selectedPoint = null;
            selectedTarget = vehicle;
            selectedRevision = vehicle != null ? vehicle.AssemblyRevision : 0;
            onPaper = paper;
            rowsText = null;
            rows.Clear();
            footer.Clear();
            if (vehicle == null) footer.Append("Рядом нет машины. Подойди к корпусу.");
            else AppendEstimate(estimate);
            Footer = footer.ToString();
        }

        /// <summary>Строка «В слоте «Руль»: колесо будет рулить туго (60%)» — как деталь сработает в этом месте.</summary>
        void AppendSlotEffect(Part part, SlotType slot, bool steers)
        {
            string name = part.DisplayName;
            string color, what;
            switch (slot)
            {
                case SlotType.Wheel:
                    if (part.NativeSlot == SlotType.Wheel)
                    { color = Up; what = steers ? "работает как колесо, поворачивает рулём" : "работает как колесо"; }
                    else
                    { color = Meh; what = $"«{name}» будет колесом, но плохим: скребёт по земле"; }
                    break;
                case SlotType.Steering:
                {
                    float q = part.AsSteering;
                    if (q >= 0.999f) { color = Up; what = "рулит"; }
                    else if (q > 0f) { color = Meh; what = $"«{name}» будет рулить туго ({q * 100f:0}%)"; }
                    else { color = Down; what = "здесь не работает"; }
                    break;
                }
                case SlotType.Engine:
                {
                    float hp = part.AsEnginePower / 735.5f;
                    if (part.NativeSlot == SlotType.Engine) { color = Up; what = $"работает как мотор ({hp:0.0} л.с.)"; }
                    else if (hp > 0f) { color = Meh; what = $"«{name}» будет крутить колёса слабо ({hp:0.0} л.с.)"; }
                    else { color = Down; what = "здесь не работает"; }
                    break;
                }
                case SlotType.Side:
                    if (part is ArmorPart armor) { color = Up; what = $"прикрывает машину (+{armor.Protection * 100f:0}%)"; }
                    else if (part.NativeSlot == SlotType.Engine && part.GivesPowerIn(slot))
                    { color = Up; what = $"работает как мотор ({part.AsEnginePower / 735.5f:0.0} л.с.)"; }
                    else if (part.WorksInBody) { color = Up; what = "работает"; }
                    else { color = Down; what = "здесь не работает, просто груз"; }
                    break;
                default:
                    if (part is ArmorPart) { color = Meh; what = "просто груз: защищает только на борту"; }
                    else if (part.NativeSlot == SlotType.Engine && part.GivesPowerIn(slot))
                    { color = Up; what = $"работает как мотор ({part.AsEnginePower / 735.5f:0.0} л.с.)"; }
                    else if (part.WorksInBody) { color = Up; what = "работает"; }
                    else { color = Down; what = "здесь не работает, просто груз"; }
                    break;
            }
            sb.Append("В слоте «").Append(AttachPoint.SlotName(slot)).Append("»: <color=").Append(color).Append('>')
              .Append(what).Append("</color>\n");
        }

        void AppendComparison(VehicleEstimate before, VehicleEstimate after)
        {
            Row("speed", "Макс. скорость", before.TopSpeedKmh, after.TopSpeedKmh, "км/ч", true, "0");
            Row("accel", "Разгон", before.Accel, after.Accel, "м/с²", true, "0.0");
            Row("weight", "Вес", before.Mass, after.Mass, "кг", false, "0");
            if (Mathf.Abs(before.SteerQuality - after.SteerQuality) > 0.001f)
                Row("steering", "Руль", before.SteerQuality * 100f, after.SteerQuality * 100f, "%", true, "0");
            if (Mathf.Abs(before.Protection - after.Protection) > 0.001f)
                Row("protection", "Защита", before.Protection * 100f, after.Protection * 100f, "%", true, "0");
            if (before.Wheels != after.Wheels)
                Row("wheel", "Колёс", before.Wheels, after.Wheels, "", true, "0");
            if (before.Floats != after.Floats) Flag(after.Floats ? "floats" : "sinks", "Плавает", before.Floats, after.Floats);
            if (!after.CanDrive) footer.Append("<color=").Append(CDown).Append(">Ехать всё ещё нечем: нужен мотор и колёса или вентилятор</color>");
        }

        void Row(string icon, string label, float before, float after, string unit, bool higherIsBetter, string fmt)
        {
            float diff = after - before;
            bool same = Mathf.Abs(diff) < 0.05f;
            string color = same ? CSame : (diff > 0f) == higherIsBetter ? CUp : CDown;
            rows.Add(new StatRow
            {
                Icon = icon, Label = label, Bar = -1f,
                Value = before.ToString(fmt) + " → <color=" + color + "><b>" + after.ToString(fmt) + "</b>" + (unit.Length > 0 ? " " + unit : "") + "</color>",
                Arrow = same ? 0 : (diff > 0f) == higherIsBetter ? 1 : -1,
            });
        }

        void Flag(string icon, string label, bool before, bool after)
        {
            rows.Add(new StatRow
            {
                Icon = icon, Label = label, Bar = -1f, Arrow = after ? 1 : -1,
                Value = (before ? "да" : "нет") + " → <color=" + (after ? CUp : CDown) + "><b>" + (after ? "да" : "нет") + "</b></color>",
            });
        }

        void Stat(string icon, string label, string value, float bar = -1f) =>
            rows.Add(new StatRow { Icon = icon, Label = label, Value = value, Bar = bar });

        /// <summary>Характеристики машины строками со шкалами. Шкалы — от «типичного хлама» до «очень бодро».</summary>
        void AppendEstimate(VehicleEstimate e)
        {
            if (e.CanDrive)
            {
                Stat("speed", "Макс. скорость", "~" + e.TopSpeedKmh.ToString("0") + " км/ч", e.TopSpeedKmh / 90f);
                Stat("accel", "Разгон", e.Accel.ToString("0.0") + " м/с²", e.Accel / 8f);
            }
            else footer.Append("<color=").Append(CDown).Append(">Не едет: нужен мотор и колёса или вентилятор</color>");
            Stat("weight", "Вес", e.Mass.ToString("0") + " кг", e.Mass / 300f);
            Stat("power", "Мощность", e.PowerHp.ToString("0.0") + " л.с.", e.PowerHp / 12f);
            Stat("wheel", "Колёс", e.Wheels.ToString());
            Stat("steering", "Руль", !e.CanSteer ? "<color=" + CDown + ">нет</color>"
                : e.SteerQuality >= 0.999f ? "есть" : "<color=" + CMeh + ">туго " + (e.SteerQuality * 100f).ToString("0") + "%</color>",
                e.CanSteer ? e.SteerQuality : 0f);
            if (e.Protection > 0f)
                Stat("protection", "Защита бортами", "+" + (e.Protection * 100f).ToString("0") + "%", e.Protection / ArmorPart.MaxProtection);
            Stat(e.Floats ? "floats" : "sinks", "В воде", e.Floats ? "плавает" : "<color=" + CDown + ">тонет</color>");
        }

        internal string RowsAsText()
        {
            if (rowsText != null) return rowsText;
            var t = new StringBuilder();
            foreach (var r in rows) t.Append(r.Label).Append(": ").Append(r.Value).Append('\n');
            return rowsText = t.ToString();
        }

    }
}
