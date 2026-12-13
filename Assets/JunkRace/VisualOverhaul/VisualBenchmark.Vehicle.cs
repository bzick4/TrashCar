using UnityEngine;

namespace JunkRace
{
    public sealed partial class VisualBenchmark
    {
        [SerializeField] Texture2D enamel;
        [SerializeField] Texture2D tireTread;

        void DressVehicle()
        {
            var car = vehicle.transform;
            var body = FitModel(bathtub, car, new Vector3(0f, 0.33f, 0f),
                new Vector3(2.02f, 0.87f, 2.90f), Quaternion.identity, longestAxisForward: true);
            if (body != null && enamel != null)
            {
                var oxide = Matte(new Color(0.42f, 0.24f, 0.12f), "Benchmark · exposed iron");
                var ceramic = Alpine(Surface.Enamel);
                ceramic.SetTexture("_BaseMap", enamel);
                foreach (var renderer in body.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var filter = renderer.GetComponent<MeshFilter>();
                    if (!filter || !filter.sharedMesh || !filter.sharedMesh.isReadable) continue;
                    // Bake metre-scale paint coordinates on this instance only.
                    var copy = Own(Instantiate(filter.sharedMesh));
                    var toCar = car.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                    var points = copy.vertices;
                    var paint = new Vector2[points.Length];
                    for (int j = 0; j < points.Length; j++)
                    {
                        var v = toCar.MultiplyPoint3x4(points[j]);
                        paint[j] = new Vector2(v.x + Mathf.Clamp(v.x * 2f, -1f, 1f) * Mathf.Max(0f, v.z + 1.2f), v.y);
                    }
                    copy.uv = paint;
                    filter.sharedMesh = copy;
                    var slots = renderer.sharedMaterials;
                    for (int i = 0; i < slots.Length; i++)
                    {
                        string label = slots[i].name.ToLowerInvariant();
                        slots[i] = label.Contains("oxide") ? oxide : label.Contains("steel") ? metal : ceramic;
                    }
                    renderer.sharedMaterials = slots;
                }
            }
            foreach (Transform pivot in wheelPivots)
            {
                var wheelModel = FitModel(wheel, pivot, Vector3.zero, new Vector3(0.33f, 0.80f, 0.80f),
                    Quaternion.identity, wheelAxis: true);
                if (wheelModel != null && tireTread != null)
                {
                    var tire = Matte(new Color(0.67f, 0.62f, 0.55f), "Benchmark · dirt-stained rubber");
                    tire.mainTexture = tireTread;
                    foreach (var renderer in wheelModel.GetComponentsInChildren<Renderer>(true))
                    {
                        var slots = renderer.sharedMaterials;
                        for (int i = 0; i < slots.Length; i++)
                            if (slots.Length == 1 || slots[i].name.ToLowerInvariant().Contains("tire") ||
                                slots[i].name.ToLowerInvariant().Contains("rubber")) slots[i] = tire;
                        renderer.sharedMaterials = slots;
                    }
                }
            }
            FitModel(chair, seat, new Vector3(0f, 0.26f, 0f), new Vector3(0.68f, 0.75f, 0.65f), Quaternion.identity);
            FitModel(steeringWheel, steering, new Vector3(0f, 0.24f, 0f), new Vector3(0.54f, 0.59f, 0.29f),
                Quaternion.Euler(16f, 0f, 0f));

            Shape(car, PrimitiveType.Cube, "Задняя ось", new Vector3(0f, -0.12f, -1.04f), new Vector3(2.5f, 0.14f, 0.14f), metal);
            Shape(car, PrimitiveType.Cube, "Передняя ось", new Vector3(0f, -0.12f, 1.01f), new Vector3(2.5f, 0.14f, 0.14f), metal);
            for (int side = -1; side <= 1; side += 2)
                Shape(car, PrimitiveType.Cube, "Боковая балка", new Vector3(side * 0.65f, -0.11f, 0f),
                    new Vector3(0.14f, 0.15f, 2.72f), metal);
            BuildDriver(car);
        }

        void BuildDriver(Transform car)
        {
            var driver = Node("Силуэт водителя", car);
            driver.localPosition = new Vector3(0f, 0.16f, -0.04f);
            var skin = Matte(new Color(0.73f, 0.52f, 0.35f), "Benchmark · skin");
            var jacket = Matte(new Color(0.38f, 0.36f, 0.21f), "Benchmark · olive canvas");
            var hair = Matte(new Color(0.23f, 0.14f, 0.08f), "Benchmark · brown hair");
            var scarf = Matte(new Color(0.77f, 0.27f, 0.09f), "Benchmark · orange scarf");
            var dark = Matte(new Color(0.22f, 0.19f, 0.16f), "Benchmark · gloves and pants");
            Shape(driver, PrimitiveType.Capsule, "Куртка", new Vector3(0f, 0.63f, -0.12f), new Vector3(0.59f, 0.37f, 0.40f), jacket);
            Shape(driver, PrimitiveType.Sphere, "Голова", new Vector3(0f, 1.08f, -0.06f), new Vector3(0.46f, 0.46f, 0.43f), skin);
            Shape(driver, PrimitiveType.Sphere, "Волосы", new Vector3(0f, 1.18f, -0.11f), new Vector3(0.48f, 0.29f, 0.45f), hair);
            for (int k = 0; k < 6; k++)
            {
                float a = k * Mathf.PI / 3f;
                var tuft = Shape(driver, PrimitiveType.Cube, "Прядь",
                    new Vector3(Mathf.Cos(a) * 0.135f, 1.29f + 0.025f * (k % 3), Mathf.Sin(a) * 0.13f - 0.1f),
                    new Vector3(0.10f, 0.17f, 0.13f), hair);
                tuft.localRotation = Quaternion.Euler(-26f, 34f * k, k * 9f - 22f);
            }
            Shape(driver, PrimitiveType.Sphere, "Платок", new Vector3(0f, 0.87f, -0.12f), new Vector3(0.40f, 0.105f, 0.33f), scarf);
            var tail = Shape(driver, PrimitiveType.Cube, "Конец платка", new Vector3(-0.24f, 0.84f, -0.30f), new Vector3(0.38f, 0.022f, 0.15f), scarf);
            tail.localRotation = Quaternion.Euler(5f, -24f, -6f);

            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 shoulder = new(side * 0.245f, 0.77f, -0.10f);
                Vector3 elbow = new(side * 0.32f, 0.58f, 0.20f);
                Vector3 hand = new(side * 0.22f, 0.72f, 0.58f);
                Limb("Плечо", shoulder, elbow, 0.16f, jacket);
                Limb("Рукав", elbow, hand, 0.14f, jacket);
                Shape(driver, PrimitiveType.Sphere, "Перчатка", hand, new Vector3(0.11f, 0.10f, 0.12f), dark);
                Limb("Нога", new Vector3(side * 0.14f, 0.36f, -0.05f), new Vector3(side * 0.15f, 0.28f, 0.43f), 0.23f, dark);
            }

            void Limb(string label, Vector3 a, Vector3 b, float width, Material material)
            {
                var part = Shape(driver, PrimitiveType.Capsule, label, (a + b) * 0.5f,
                    new Vector3(width, Vector3.Distance(a, b) * 0.62f, width), material);
                part.localRotation = Quaternion.FromToRotation(Vector3.up, b - a);
            }
        }

        static Transform Shape(Transform parent, PrimitiveType primitive, string label, Vector3 at, Vector3 scale, Material material)
        {
            var go = GameObject.CreatePrimitive(primitive);
            go.name = label;
            var collider = go.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            var model = go.transform;
            model.SetParent(parent, false);
            model.localPosition = at;
            model.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;
            return model;
        }

        GameObject FitModel(GameObject prefab, Transform owner, Vector3 at, Vector3 size, Quaternion rotation,
            bool groundPivot = false, bool longestAxisForward = false, bool wheelAxis = false, Material overrideMaterial = null)
        {
            if (prefab == null) return null;
            var fitter = Node(prefab.name + " · benchmark", owner);
            var inst = Instantiate(prefab, fitter, false);
            inst.transform.localPosition = Vector3.zero;
            foreach (var collider in inst.GetComponentsInChildren<Collider>(true))
            {
                collider.enabled = false;
                Destroy(collider);
            }
            fitter.localRotation = rotation;
            var bounds = BoundsInOwner();
            if (longestAxisForward && bounds.size.x > bounds.size.z)
                fitter.localRotation = Quaternion.Euler(0f, 90f, 0f) * fitter.localRotation;
            if (wheelAxis)
            {
                Vector3 dimensions = bounds.size;
                Vector3 thin = dimensions.x <= dimensions.y && dimensions.x <= dimensions.z ? Vector3.right
                    : dimensions.y <= dimensions.z ? Vector3.up : Vector3.forward;
                fitter.localRotation = Quaternion.FromToRotation(thin, Vector3.right) * fitter.localRotation;
            }
            bounds = BoundsInOwner();
            float Ratio(float target, float measured) => target / Mathf.Max(0.001f, measured);
            var desired = new Vector3(Ratio(size.x, bounds.size.x), Ratio(size.y, bounds.size.y), Ratio(size.z, bounds.size.z));
            var s = Quaternion.Inverse(fitter.localRotation) * desired;
            fitter.localScale = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
            bounds = BoundsInOwner();
            Vector3 pivot = bounds.center;
            if (groundPivot) pivot.y = bounds.min.y;
            fitter.localPosition += at - pivot;
            foreach (var renderer in inst.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var source = materials[i];
                    if (overrideMaterial != null) { materials[i] = overrideMaterial; continue; }
                    if (source == null) { materials[i] = stone; continue; }
                    if (!matteCopies.TryGetValue(source, out var matte))
                    {
                        matte = Matte(source.HasProperty("_BaseColor") || source.HasProperty("_Color") ? source.color : Color.white,
                            source.name + " · benchmark");
                        matte.mainTexture = source.mainTexture;
                        if (prefab == pine)
                        {
                            // Warm up the saturated green in the pine palette texture.
                            matte.color *= new Color(0.66f, 0.44f, 0.33f);
                            matte.SetFloat("_NoiseStrength", 0.045f);
                        }
                        matteCopies.Add(source, matte);
                    }
                    materials[i] = matte;
                }
                renderer.sharedMaterials = materials;
            }
            return inst;

            Bounds BoundsInOwner()
            {
                bool started = false;
                Bounds result = default;
                foreach (var mesh in inst.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mesh.sharedMesh == null) continue;
                    Bounds box = mesh.sharedMesh.bounds;
                    Matrix4x4 matrix = owner.worldToLocalMatrix * mesh.transform.localToWorldMatrix;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var vertex = new Vector3((corner & 1) == 0 ? box.min.x : box.max.x,
                            (corner & 2) == 0 ? box.min.y : box.max.y,
                            (corner & 4) == 0 ? box.min.z : box.max.z);
                        var point = matrix.MultiplyPoint3x4(vertex);
                        if (!started) { result = new Bounds(point, Vector3.zero); started = true; }
                        else result.Encapsulate(point);
                    }
                }
                return result;
            }
        }
    }
}
