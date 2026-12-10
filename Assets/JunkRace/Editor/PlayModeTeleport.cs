using UnityEditor;
using UnityEngine;

namespace JunkRace.EditorTools
{
    sealed class PlayModeTeleport : EditorWindow
    {
        Vector3 destination;
        bool snapToGround = true;
        string status;

        [MenuItem("JunkRace/Телепорт в Play Mode")]
        static void Open() => GetWindow<PlayModeTeleport>("Телепорт");

        void OnEnable() => EditorApplication.playModeStateChanged += OnPlayModeChanged;
        void OnDisable() => EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        void OnPlayModeChanged(PlayModeStateChange _) { status = null; Repaint(); }

        void OnGUI()
        {
            var player = World.Local as PlayerController;
            bool ready = EditorApplication.isPlaying && player != null;
            if (!ready)
            {
                EditorGUILayout.HelpBox("Запусти Play Mode и войди в мир.", MessageType.Info);
                return;
            }

            snapToGround = EditorGUILayout.ToggleLeft("Автоматически подобрать высоту", snapToGround);
            destination.x = EditorGUILayout.FloatField("X", destination.x);
            destination.z = EditorGUILayout.FloatField("Z", destination.z);
            if (!snapToGround) destination.y = EditorGUILayout.FloatField("Y", destination.y);

            if (GUILayout.Button("Взять текущие координаты"))
                destination = player.CurrentVehicle != null
                    ? player.CurrentVehicle.transform.position : player.transform.position;
            if (GUILayout.Button("Телепортироваться")) status = Move(player, destination, snapToGround);
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.Info);
        }

        static string Move(PlayerController player, Vector3 point, bool onGround)
        {
            if (World.Net != null && !World.Net.IsServer) return "Телепорт доступен в одиночной игре или хосту.";
            if (player.InVehicle && player.CurrentVehicle == null) return "Подожди, пока игрок займёт место.";
            Rigidbody body = player.CurrentVehicle != null ? player.CurrentVehicle.Body : null;
            if (player.InVehicle && (body == null || body.isKinematic)) return "Машина ещё не готова к перемещению.";

            if (onGround)
            {
                var root = body != null ? body.transform : player.transform;
                var origin = new Vector3(point.x, 1000f, point.z);
                var hits = Physics.RaycastAll(origin, Vector3.down, 1500f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                float ground = float.NegativeInfinity;
                foreach (var hit in hits)
                {
                    var hitTransform = hit.collider.transform;
                    if (hitTransform.IsChildOf(root) || hitTransform.IsChildOf(player.transform) || hit.normal.y < 0.35f) continue;
                    ground = Mathf.Max(ground, hit.point.y);
                }
                if (float.IsNegativeInfinity(ground)) return "Под этими координатами нет поверхности.";

                var controller = player.GetComponent<CharacterController>();
                float clearance = body != null ? 1.5f : controller != null
                    ? Mathf.Max(0.1f, controller.height * 0.5f - controller.center.y + 0.1f) : 1f;
                point.y = ground + clearance;
            }

            if (body == null) player.Teleport(point);
            else
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.position = point;
                body.WakeUp();
            }
            return $"Готово. X {point.x:F1}, Y {point.y:F1}, Z {point.z:F1}";
        }
    }
}
