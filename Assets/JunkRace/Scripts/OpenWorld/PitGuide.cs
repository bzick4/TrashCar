using UnityEngine;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        internal AudioClip GateTone()
        {
            var samples = new float[4410];
            for (int i = 0; i < samples.Length; i++)
            {
                float u = (float)i / samples.Length;
                samples[i] = Mathf.Sin(2 * Mathf.PI * 880 * i / 44100) * Mathf.Min(1, u * 25) * (1 - u) * (1 - u);
            }
            var clip = Own(AudioClip.Create("КП", samples.Length, 1, 44100, false));
            clip.SetData(samples, 0);
            return clip;
        }

        internal Transform RaceArch(Transform parent)
        {
            var root = new GameObject("Арка гонки").transform;
            root.SetParent(parent, false);
            if (_Art == null || _Art.FinishArch == null) return root;
            var obj = PlaceModel(_Art.FinishArch, root, Vector3.zero, Quaternion.identity, Vector3.one);
            var parts = obj.GetComponentsInChildren<Renderer>();
            if (parts.Length == 0) return root;
            var bounds = parts[0].bounds;
            foreach (var part in parts) bounds.Encapsulate(part.bounds);
            obj.transform.position -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            root.localScale = new Vector3(29 / Mathf.Max(.01f, bounds.size.x), 8 / Mathf.Max(.01f, bounds.size.y), 4 / Mathf.Max(.01f, bounds.size.z));
            return root;
        }
    }

    sealed class PitGuide
    {
        readonly Transform root, finish;
        readonly LineRenderer arrow;
        readonly LineRenderer gate;
        AudioSource signal;
        readonly OpenWorldIsland island;
        readonly Material gold, cyan;

        LineRenderer Line(Transform parent, Material mat, float width, params Vector3[] points)
        {
            var line = new GameObject("Разметка").AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.sharedMaterial = mat;
            line.useWorldSpace = false;
            line.widthMultiplier = width;
            line.positionCount = points.Length;
            line.SetPositions(points);
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        public PitGuide(OpenWorldIsland island, PitCourses courses)
        {
            this.island = island;
            Material Bright(Color color)
            {
                var m = island.MaterialFor(color);
                m.EnableKeyword("_EMISSION");
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", color * 1.3f);
                return m;
            }
            gold = Bright(new Color(1, .65f, .025f));
            cyan = Bright(new Color(.04f, .9f, 1));
            foreach (var s in courses.Stops)
            {
                var pit = island.RaceArch(island.transform);
                pit.name = "Пит-стоп";
                pit.SetPositionAndRotation(s.Position, Quaternion.LookRotation(Vector3.Cross(s.Side, Vector3.up)));
                var q = s.Position + s.Side * 9;
                q = island.GroundPoint(PitCourses.XZ(q));
                var mark = Line(island.transform, cyan, .23f, new(-3, 0, -5), new(-3, 0, 5), new(3, 0, 5), new(3, 0, -5), new(-3, 0, -5));
                mark.transform.SetPositionAndRotation(q, pit.rotation);
                for (int j = 0; j < mark.positionCount; j++)
                {
                    var point = mark.transform.TransformPoint(mark.GetPosition(j));
                    var surface = island.GroundPoint(PitCourses.XZ(point));
                    mark.SetPosition(j, mark.transform.InverseTransformPoint(surface + Vector3.up * .12f));
                }
                var sign = Line(island.transform, cyan, .55f, new(-2, 2, 0), Vector3.zero, new(2, 2, 0));
                sign.transform.SetPositionAndRotation(s.Position + Vector3.up * 9, pit.rotation);
            }
            root = new GameObject("Навигация гонщика").transform;
            root.SetParent(island.transform, false);
            finish = island.RaceArch(root);
            gate = Line(root, cyan, .32f, new(-6, 0, 0), new(-6, 5, 0), new(6, 5, 0), new(6, 0, 0));
            arrow = Line(root, gold, .38f, new(0, 0, -3), new(0, 0, 3), new(-1.7f, 0, .8f), new(0, 0, 3), new(1.7f, 0, .8f));
            Hide();
        }

        internal void Signal()
        {
            if (signal == null)
            {
                signal = root.gameObject.AddComponent<AudioSource>();
                signal.playOnAwake = false;
                signal.clip = island.GateTone();
            }
            signal.volume = GameAudio.Effects * GameAudio.Master * .35f;
            if (root.gameObject.activeInHierarchy) signal.Play();
        }

        internal void Hide()
        {
            if (root.gameObject.activeSelf) root.gameObject.SetActive(false);
        }

        internal string Show(PitCourses.Course c, int next, Vector3 pos, Vehicle car, bool last)
        {
            root.gameObject.SetActive(true);
            int from = c.Gates[next - 1], to = c.Gates[next];
            var path = c.Path;
            var dist = c.Distance;
            var target = path[to];
            bool line = next == c.Gates.Length - 1;
            float nearest = float.PositiveInfinity;
            int at = from;
            for (int i = from; i <= to; i++)
            {
                float d = (pos - path[i]).sqrMagnitude;
                if (d < nearest) { nearest = d; at = i; }
            }
            gate.transform.SetPositionAndRotation(target, Quaternion.LookRotation(path[to] - path[to - 1]));
            gate.sharedMaterial = line ? gold : cyan;
            finish.gameObject.SetActive(last && (path[^1] - path[0]).sqrMagnitude > 25 && (path[^1] - pos).sqrMagnitude < 250 * 250);
            finish.SetPositionAndRotation(path[^1], Quaternion.LookRotation(path[^1] - path[^2]));
            string turn = "";
            bool visible = false;
            foreach (int i in c.Junctions)
            {
                if (i < at) continue;
                if (dist[i] - dist[at] > 145) break;
                int before = i - 1, after = i + 1;
                while (before > 0 && dist[i] - dist[before] < 12) before--;
                while (after < path.Length - 1 && dist[after] - dist[i] < 12) after++;
                var incoming = path[i] - path[before];
                var outgoing = path[after] - path[i];
                float ahead = Vector3.Dot(path[i] - pos, incoming.normalized);
                if (i == at && (ahead < -3 || Vector3.Dot(pos - path[i], outgoing.normalized) > 4)) continue;
                float bend = Vector3.SignedAngle(Vector3.ProjectOnPlane(incoming, Vector3.up),
                    Vector3.ProjectOnPlane(outgoing, Vector3.up), Vector3.up);
                string direction = Mathf.Abs(bend) < 22 ? "прямо" : bend > 0 ? "направо" : "налево";
                turn = $" · {direction} через {Vector3.Distance(pos, path[i]):F0} м";
                arrow.transform.SetPositionAndRotation(path[i] + Vector3.up * .55f, Quaternion.LookRotation(outgoing));
                visible = true;
                break;
            }
            arrow.gameObject.SetActive(visible);
            if (car == null) return "Вернитесь за руль";
            var dir = path[Mathf.Min(at + 1, to)] - path[Mathf.Max(from, at - 1)];
            if (nearest > 18 * 18 || (pos - target).sqrMagnitude < 20 * 20 && Vector3.Dot(pos - target, dir.normalized) > 5)
            {
                var delta = target - pos;
                float angle = Vector3.SignedAngle(car.transform.forward, delta, Vector3.up);
                string side = Mathf.Abs(angle) > 120 ? "развернитесь" : Mathf.Abs(angle) < 20 ? "прямо" : angle < 0 ? "левее" : "правее";
                return $"Вернитесь к КП · {side} · {delta.magnitude:F0} м";
            }
            if (Vector3.Dot(car.transform.forward, dir.normalized) < -.55f) return "Обратное направление · развернитесь";
            string label = line ? (last ? "ФИНИШ" : "Новый круг") : "До ворот";
            return $"{label} · {dist[to] - dist[at]:F0} м{turn}";
        }
    }
}
