using UnityEngine;

namespace JunkRace
{
    // Wheel-force equations adapted from Sergey Makeev's ArcadeCar.cs (MIT).
    internal sealed class MakeevArcadePhysics
    {
#if UNITY_EDITOR
        internal static bool Enabled = true;
#endif
        readonly Axle[] axles = new Axle[3];
        static readonly RaycastHit[] landingHits = new RaycastHit[16];
        Vector3 takeoffUp;
        Vector3 desiredUp;
        bool wasAirborne;

        struct Axle
        {
            public Vector3 LeftPoint, RightPoint;
            public float LeftCompression, RightCompression;
            public bool LeftGrounded, RightGrounded;
        }

        internal void BeginStep() => System.Array.Clear(axles, 0, axles.Length);

        internal float Steer(float angle, float speed, Vector3 mount)
        {
            float limit = Mathf.Lerp(38f, 13f, Mathf.InverseLerp(3f, 25f, speed));
            angle = Mathf.Clamp(angle, -limit, limit);
            if (Mathf.Abs(angle) < 0.01f) return angle;
            // Ackermann: the inner front wheel follows a smaller turning circle.
            float wheelbase = Mathf.Max(0.5f, Mathf.Abs(mount.z) * 2f);
            float radius = wheelbase / Mathf.Tan(angle * Mathf.Deg2Rad);
            return Mathf.Atan(wheelbase / (radius - mount.x)) * Mathf.Rad2Deg;
        }

        internal void RecordContact(Vector3 mount, Vector3 point, float compression)
        {
            int index = mount.z > 0.3f ? 0 : mount.z < -0.3f ? 2 : 1;
            ref Axle axle = ref axles[index];
            if (mount.x < 0f)
            {
                axle.LeftPoint = point;
                axle.LeftCompression = compression;
                axle.LeftGrounded = true;
            }
            else
            {
                axle.RightPoint = point;
                axle.RightCompression = compression;
                axle.RightGrounded = true;
            }
        }

        internal void EndStep(Rigidbody body, Vector3 up)
        {
            float antiRollRate = Mathf.Lerp(2.5f, 5f, WeightFactor(body.mass));
            foreach (var axle in axles)
            {
                if (!axle.LeftGrounded || !axle.RightGrounded) continue;
                float antiRoll = (axle.LeftCompression - axle.RightCompression) * body.mass * antiRollRate;
                body.AddForceAtPosition(up * antiRoll, axle.LeftPoint);
                body.AddForceAtPosition(-up * antiRoll, axle.RightPoint);
            }
        }

        internal Vector3 TireForcePoint(Rigidbody body, Vector3 mount, Vector3 contact)
        {
            float centerHeight = body.worldCenterOfMass.y;
            Vector3 point = Vector3.Lerp(new Vector3(mount.x, centerHeight, mount.z), contact, 0.6f);
            // Low, light builds still need a small lever for tire forces to pitch and roll the chassis.
            float minimumLever = 0.35f * (1f - WeightFactor(body.mass));
            point.y = Mathf.Min(point.y, centerHeight - minimumLever);
            float weightTransferScale = Mathf.Lerp(1.30f, 1.10f, WeightFactor(body.mass));
            point.y = centerHeight + (point.y - centerHeight) * weightTransferScale;
            return point;
        }

        internal void StabilizeAir(Rigidbody body, bool airborne, float airTime, float delay,
            float strength, float damping, float lookAhead, float assistance, float dt)
        {
            Vector3 up = body.transform.up;
            if (!wasAirborne || airTime <= dt)
                takeoffUp = desiredUp = up;
            wasAirborne = airborne;
            if (!airborne || airTime <= delay) return;

            Vector3 target = takeoffUp;
            Vector3 velocity = body.linearVelocity;
            if (velocity.y < 0f)
            {
                Vector3 landingUp = LandingNormal(body, velocity, lookAhead);
                target = Vector3.Slerp(takeoffUp, landingUp, Mathf.InverseLerp(0f, -3f, velocity.y));
            }
            desiredUp = Vector3.Slerp(desiredUp, target, 1f - Mathf.Exp(-7f * dt));
            Quaternion.FromToRotation(up, desiredUp).ToAngleAxis(out float angle, out Vector3 axis);
            Vector3 pitchAndRoll = Vector3.ProjectOnPlane(body.angularVelocity, up);
            Vector3 correction = axis * (angle * Mathf.Deg2Rad * strength) - pitchAndRoll * damping;
            body.AddTorque(Vector3.ClampMagnitude(correction, 24f) * assistance, ForceMode.Acceleration);
        }

        static Vector3 LandingNormal(Rigidbody body, Vector3 velocity, float lookAhead)
        {
            Vector3 origin = body.worldCenterOfMass + Vector3.ProjectOnPlane(velocity, Vector3.up) * lookAhead;
            float distance = 2.5f - velocity.y * lookAhead;
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, landingHits, distance, ~0, QueryTriggerInteraction.Ignore);
            var normal = Vector3.up;
            for (int i = 0; i < count; i++)
            {
                var hit = landingHits[i];
                if (hit.rigidbody != null || hit.collider is CharacterController || hit.normal.y < 0.55f ||
                    hit.distance >= distance) continue;
                distance = hit.distance;
                normal = hit.normal;
            }
            return normal;
        }

        static float WeightFactor(float mass) => Mathf.InverseLerp(55f, 110f, mass);
    }
}
