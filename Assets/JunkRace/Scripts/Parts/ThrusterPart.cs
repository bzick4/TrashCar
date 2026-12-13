using System.Collections.Generic;
using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Вентилятор / пылесос: в кузове толкает машину туда, куда смотрит. Криво прикрутил — крутишься.
    /// В слоте «Мотор» крутит колёса, но слабо (~0.8 Вт на 1 Н тяги).
    /// </summary>
    public class ThrusterPart : Part, IBodyTicker
    {
        [SerializeField] float thrust = 2500f;
        [SerializeField] Transform spinner;
        [SerializeField] float spinSpeed = 1500f;

        float power;

        public float Thrust => thrust;

        public override bool WorksInBody => true;
        public override float AsEnginePower => thrust * 0.8f * VehicleStats.PowerScale;

        public override void DescribeStats(List<string> lines)
        {
            lines.Add($"Нитро на Shift · тяга {thrust:0} Н");
            lines.Add("Толкает туда, куда смотрит");
            base.DescribeStats(lines);
        }

        public override void Tick(float dt)
        {
            float forceScale = Vehicle.NitroForceScale(this);
            power = forceScale > 0f ? 1f : 0f;
            if (forceScale <= 0f) return;
            // Толкаем на высоте центра масс (по вертикали мира): иначе вентилятор, стоящий выше центра масс,
            // опрокидывает лёгкую машину вперёд. Смещение вбок сохраняем — криво прикрутил, крутишься.
            var body = Vehicle.Body;
            Vector3 at = new Vector3(transform.position.x, body.worldCenterOfMass.y, transform.position.z);
            body.AddForceAtPosition(transform.forward * thrust * forceScale, at);
        }

        public override void OnDetached()
        {
            base.OnDetached();
            power = 0f;
        }

        void Update()
        {
            if (spinner) spinner.Rotate(0f, 0f, spinSpeed * power * Time.deltaTime, Space.Self);
        }
    }
}
