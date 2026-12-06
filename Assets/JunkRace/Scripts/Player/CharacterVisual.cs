using UnityEngine;

namespace JunkRace
{
    /// <summary>
    /// Вид персонажа вместо капсулы. Префаб собирает редактор (JunkRace → Игрок: подключить модель)
    /// в Resources/JunkRace/PlayerModel. Один и тот же — для себя и для чужих игроков.
    /// Анимации ведём сами по движению корня, так что работает и у чужих (их позы приходят по сети).
    /// Нет аниматора (модель без скелета) — просто покачиваем при ходьбе.
    /// </summary>
    public class CharacterVisual : MonoBehaviour
    {
        public const string ResourcePath = "JunkRace/PlayerModel";
        /// <summary>Ноги ниже корня игрока: CharacterController 1.7 м с центром в корне.</summary>
        const float FeetOffset = -0.85f;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int GroundedId = Animator.StringToHash("Grounded");
        static readonly int DrivingId = Animator.StringToHash("Driving");
        static readonly int SittingId = Animator.StringToHash("Sitting");
        static readonly int CarryingId = Animator.StringToHash("Carrying");

        Animator anim;
        bool hasController;
        int carryLayer = -1;
        float carryWeight;
        IAvatar avatar;
        CharacterController cc;
        Transform root;
        Vector3 lastPos;
        float speed, bobPhase;
        Vector3 basePos;

        static GameObject prefab;
        static bool loaded;

        public static readonly Color DefaultColor = new Color(0.78f, 0.78f, 0.76f);
        SkinnedMeshRenderer skin;
        Matrix4x4 modelToSkin;
        readonly SkinnedMeshRenderer[] clothes = new SkinnedMeshRenderer[3];
        ushort outfit;

        /// <summary>
        /// Поставить вид на игрока: собранная модель (если есть), иначе человечек из примитивов.
        /// Капсулу-заглушку прячем.
        /// </summary>
        public static CharacterVisual Attach(Transform owner)
        {
            if (!loaded) { prefab = Resources.Load<GameObject>(ResourcePath); loaded = true; }
            if (owner == null) return null;

            foreach (var name in new[] { "Тело", "Нос" })
            {
                var t = owner.Find(name);
                if (t != null && t.TryGetComponent(out Renderer r)) r.enabled = false;
            }

            var go = prefab != null ? Instantiate(prefab, owner) : BuildDoll(owner, DefaultColor);
            go.name = "Модель";
            go.transform.localPosition = new Vector3(0f, FeetOffset, 0f);
            go.transform.localRotation = Quaternion.identity;
            var cv = go.GetComponent<CharacterVisual>();
            if (cv == null) cv = go.AddComponent<CharacterVisual>();
            cv.Init(owner);
            return cv;
        }

        void Init(Transform owner)
        {
            root = owner;
            avatar = owner.GetComponent<IAvatar>();
            cc = owner.GetComponent<CharacterController>();
            anim = GetComponentInChildren<Animator>();
            hasController = anim != null && anim.runtimeAnimatorController != null;
            if (hasController)
            {
                anim.applyRootMotion = false;
                carryLayer = anim.GetLayerIndex("Carry");
            }
            lastPos = owner.position;
            basePos = transform.localPosition;
        }

        internal void ApplyOutfit(ushort appearance)
        {
            appearance = Wardrobe.Sanitize(appearance);
            if (skin == null || appearance == outfit) return;
            for (int i = 0; i < clothes.Length; i++)
            {
                var slot = (Wardrobe.Slot)i;
                int choice = Wardrobe.Choice(appearance, slot);
                if (choice == Wardrobe.Choice(outfit, slot)) continue;
                if (clothes[i] != null)
                {
                    clothes[i].enabled = false;
                    Destroy(clothes[i].sharedMesh);
                    Destroy(clothes[i].gameObject);
                    clothes[i] = null;
                }
                if (choice != 0) clothes[i] = FitGarment(Wardrobe.Items[i][choice - 1]);
            }
            outfit = appearance;
        }

        void OnDestroy()
        {
            foreach (var garment in clothes)
                if (garment != null) Destroy(garment.sharedMesh);
        }

        SkinnedMeshRenderer FitGarment(Wardrobe.Item item)
        {
            var asset = Wardrobe.Model(item);
            var source = asset != null ? asset.GetComponentInChildren<SkinnedMeshRenderer>() : null;
            if (source == null || source.sharedMesh == null || skin.sharedMesh == null) return null;
            var skinBones = skin.bones;
            var skinBindposes = skin.sharedMesh.bindposes;
            var bonesByName = new System.Collections.Generic.Dictionary<string, int>();
            for (int i = 0; i < skinBones.Length; i++)
                if (skinBones[i] != null) bonesByName[skinBones[i].name] = i;

            var sourceBones = source.bones;
            var fittedBones = new Transform[sourceBones.Length];
            var bindposes = source.sharedMesh.bindposes;
            // FBX character and garments use different mesh units. Rebind through their common model space.
            var garmentToSkin = modelToSkin * asset.transform.worldToLocalMatrix * source.transform.localToWorldMatrix;
            for (int i = 0; i < sourceBones.Length; i++)
            {
                if (sourceBones[i] == null) continue;
                if (!bonesByName.TryGetValue(sourceBones[i].name, out int index) ||
                    i >= bindposes.Length || index >= skinBindposes.Length) return null;
                fittedBones[i] = skinBones[index];
                bindposes[i] = skinBindposes[index] * garmentToSkin;
            }

            var mesh = Instantiate(source.sharedMesh);
            mesh.bindposes = bindposes;
            var node = new GameObject(item.Model);
            node.layer = skin.gameObject.layer;
            node.transform.SetParent(skin.transform, false);
            var renderer = node.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = source.sharedMaterials;
            renderer.bones = fittedBones;
            renderer.rootBone = source.rootBone != null && bonesByName.TryGetValue(source.rootBone.name, out var boneRoot)
                ? skinBones[boneRoot] : skin.rootBone;
            renderer.localBounds = source.localBounds;
            renderer.updateWhenOffscreen = skin.updateWhenOffscreen;
            return renderer;
        }

        void LateUpdate()
        {
            if (root == null) return;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector3 delta = root.position - lastPos;
            lastPos = root.position;

            bool driving = avatar != null && avatar.Driving != null;
            bool sitting = avatar != null && avatar.Seat != null;
            bool carrying = avatar != null && avatar.Held != null;
            bool seated = driving || sitting;

            delta.y = 0f;
            float target = seated ? 0f : delta.magnitude / dt;
            if (target > 20f) target = 0f;   // телепорт — не бег
            speed = Mathf.Lerp(speed, target, 1f - Mathf.Exp(-10f * dt));

            bool grounded = seated || IsGrounded();

            if (doll != null)
            {
                AnimateDoll(dt, grounded, driving, sitting, carrying);
                return;
            }

            if (hasController)
            {
                anim.SetFloat(SpeedId, speed);
                anim.SetBool(GroundedId, grounded);
                anim.SetBool(DrivingId, driving);
                anim.SetBool(SittingId, sitting);
                anim.SetBool(CarryingId, carrying);
                if (carryLayer >= 0)
                {
                    carryWeight = Mathf.MoveTowards(carryWeight, carrying && !seated ? 1f : 0f, dt * 5f);
                    anim.SetLayerWeight(carryLayer, carryWeight);
                }
                return;
            }

            // Без анимаций: покачивание при ходьбе и лёгкий наклон вперёд.
            float k = Mathf.Clamp01(speed / 4f);
            bobPhase += dt * Mathf.Lerp(0f, 14f, k);
            transform.localPosition = basePos + Vector3.up * (Mathf.Abs(Mathf.Sin(bobPhase)) * 0.06f * k);
            // Без крена вбок (было Z ±3°) — игрок не выглядел повёрнутым.
            transform.localRotation = Quaternion.Euler(k * 8f, 0f, 0f);
        }

        // ============================ Человечек из примитивов ============================

        /// <summary>Шарниры человечка (поворачиваем их — это и есть анимация).</summary>
        sealed class Doll
        {
            public Transform Body, ArmL, ArmR, LegL, LegR, KneeL, KneeR;
            public float Phase;
            public Vector3 ArmLRot, ArmRRot, LegLRot, LegRRot;   // текущие углы (градусы)
            public float KneeLRot, KneeRRot;
            public float Drop, Lean;
            public float HipY;   // высота шарнира тела (бёдер) над ногами
        }

        Doll doll;

        // Размеры, м (рост ~1.73): бёдра на 0.72, плечи на 1.27, центр головы на 1.54.
        const float HipY = 0.72f, ShoulderY = 0.55f, HipX = 0.1f, ShoulderX = 0.25f;

        static GameObject BuildDoll(Transform owner, Color color)
        {
            var root = new GameObject("Модель");
            root.transform.SetParent(owner, false);
            var mat = Material(color);

            var d = new Doll { HipY = HipY };
            var cvm = root.AddComponent<CharacterVisual>();
            cvm.doll = d;
            if (BuildRigged(root.transform, d, mat)) return root;
            if (BuildMannequin(root.transform, d, mat)) return root;
            DestroyImmediate(cvm);

            d.Body = Joint("Тело", root.transform, new Vector3(0f, HipY, 0f));
            Part(PrimitiveType.Capsule, "Туловище", d.Body, new Vector3(0f, 0.3f, 0f), new Vector3(0.44f, 0.34f, 0.3f), mat);
            Part(PrimitiveType.Sphere, "Голова", d.Body, new Vector3(0f, 0.82f, 0f), Vector3.one * 0.38f, mat);

            d.ArmL = Joint("Рука_Л", d.Body, new Vector3(-ShoulderX, ShoulderY, 0f));
            d.ArmR = Joint("Рука_П", d.Body, new Vector3(ShoulderX, ShoulderY, 0f));
            foreach (var arm in new[] { d.ArmL, d.ArmR })
                Part(PrimitiveType.Capsule, "Рука", arm, new Vector3(0f, -0.27f, 0f), new Vector3(0.14f, 0.29f, 0.14f), mat);

            d.LegL = Joint("Нога_Л", root.transform, new Vector3(-HipX, HipY, 0f));
            d.LegR = Joint("Нога_П", root.transform, new Vector3(HipX, HipY, 0f));
            // Нога: бедро и голень, колено посередине.
            d.KneeL = Joint("Колено_Л", d.LegL, new Vector3(0f, -0.36f, 0f));
            d.KneeR = Joint("Колено_П", d.LegR, new Vector3(0f, -0.36f, 0f));
            foreach (var leg in new[] { d.LegL, d.LegR })
                Part(PrimitiveType.Capsule, "Бедро", leg, new Vector3(0f, -0.18f, 0f), new Vector3(0.17f, 0.21f, 0.17f), mat);
            foreach (var knee in new[] { d.KneeL, d.KneeR })
                Part(PrimitiveType.Capsule, "Голень", knee, new Vector3(0f, -0.18f, 0f), new Vector3(0.16f, 0.21f, 0.16f), mat);

            // Ноги крепятся к телу, чтобы при посадке опускались вместе с ним.
            d.LegL.SetParent(d.Body, true);
            d.LegR.SetParent(d.Body, true);

            var cv = root.AddComponent<CharacterVisual>();
            cv.doll = d;
            return root;
        }

        /// <summary>Модель манекена: Resources/JunkRace/Mannequin — части тела отдельными объектами, начало каждой — в её шарнире.</summary>
        public const string MannequinPath = "JunkRace/Mannequin";
        static GameObject mannequin;
        static bool mannequinLoaded;
        const float DollHeight = 1.82f;   // 1.73 × 1.05 — игроку +5% к размеру

        /// <summary>
        /// Деревянный манекен вместо примитивов: части (Body, Arm_*, Thigh_*, Shin_*) вешаем на те же шарниры,
        /// что и у человечка, — анимация общая. Красим цветом игрока (текстура не нужна).
        /// </summary>
        static bool BuildMannequin(Transform root, Doll d, Material mat)
        {
            if (!mannequinLoaded) { mannequin = Resources.Load<GameObject>(MannequinPath); mannequinLoaded = true; }
            if (mannequin == null) return false;

            var inst = Instantiate(mannequin, root);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;

            Transform body = null, shin = null;
            var arms = new System.Collections.Generic.List<Transform>();
            var thighs = new System.Collections.Generic.List<Transform>();
            var shins = new System.Collections.Generic.List<Transform>();
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("Body")) body = t;
                else if (t.name.StartsWith("Arm_")) arms.Add(t);
                else if (t.name.StartsWith("Thigh_")) thighs.Add(t);
                else if (t.name.StartsWith("Shin_")) { shins.Add(t); shin = t; }
            }
            if (body == null || arms.Count != 2 || thighs.Count != 2 || shins.Count != 2) { Destroy(inst); return false; }

            // Рост и «на земле»: масштаб по рамке всех частей.
            Bounds b = RootBounds(inst, root);
            if (b.size.y < 1e-3f) { Destroy(inst); return false; }
            inst.transform.localScale = Vector3.one * (DollHeight / b.size.y);
            // Носки ботинок — вперёд (+Z). Если модель смотрит назад — разворачиваем.
            var sb = shin.GetComponent<Renderer>().bounds;
            if (root.InverseTransformPoint(sb.center).z < root.InverseTransformPoint(shin.position).z)
                inst.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            b = RootBounds(inst, root);
            inst.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);

            Vector3 At(Transform t) => root.InverseTransformPoint(t.position);
            // Левая сторона — меньший x (как у человечка: Рука_Л на −X).
            arms.Sort((p, q) => At(p).x.CompareTo(At(q).x));
            thighs.Sort((p, q) => At(p).x.CompareTo(At(q).x));
            shins.Sort((p, q) => At(p).x.CompareTo(At(q).x));

            Vector3 hip = At(body);
            d.HipY = hip.y;
            d.Body = Joint("Тело", root, new Vector3(0f, hip.y, 0f));
            d.ArmL = Joint("Рука_Л", d.Body, At(arms[0]) - new Vector3(0f, hip.y, 0f));
            d.ArmR = Joint("Рука_П", d.Body, At(arms[1]) - new Vector3(0f, hip.y, 0f));
            d.LegL = Joint("Нога_Л", root, At(thighs[0]));
            d.LegR = Joint("Нога_П", root, At(thighs[1]));
            d.KneeL = Joint("Колено_Л", d.LegL, At(shins[0]) - At(thighs[0]));
            d.KneeR = Joint("Колено_П", d.LegR, At(shins[1]) - At(thighs[1]));

            body.SetParent(d.Body, true);
            arms[0].SetParent(d.ArmL, true); arms[1].SetParent(d.ArmR, true);
            thighs[0].SetParent(d.LegL, true); thighs[1].SetParent(d.LegR, true);
            shins[0].SetParent(d.KneeL, true); shins[1].SetParent(d.KneeR, true);
            d.LegL.SetParent(d.Body, true);
            d.LegR.SetParent(d.Body, true);
            Destroy(inst);

            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            return true;
        }

        /// <summary>Лоу-поли персонаж со скелетом: Resources/JunkRace/Character (Kenney, кости Hips, *Arm, *UpLeg, *Leg).</summary>
        public const string CharacterPath = "JunkRace/Character";
        static GameObject character;
        static bool characterLoaded;

        /// <summary>
        /// Персонаж со скелетом вместо манекена: кости бёдер, плеч, бёдер ног и голеней перевешиваем на шарниры
        /// человечка — анимация та же, что у манекена. Руки из T-позы опускаем вдоль тела. Красим цветом игрока.
        /// </summary>
        static bool BuildRigged(Transform root, Doll d, Material mat)
        {
            if (!characterLoaded) { character = Resources.Load<GameObject>(CharacterPath); characterLoaded = true; }
            if (character == null) return false;

            var inst = Instantiate(character, root);
            inst.name = "Скелет";
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;
            foreach (var a in inst.GetComponentsInChildren<Animator>(true)) Destroy(a);

            Transform Bone(string n)
            {
                foreach (var t in inst.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t;
                return null;
            }
            Transform hips = Bone("Hips"), armL = Bone("LeftUpperArm") ?? Bone("LeftArm"),
                      armR = Bone("RightUpperArm") ?? Bone("RightArm"),
                      foreL = Bone("LeftLowerArm") ?? Bone("LeftForeArm"), foreR = Bone("RightLowerArm") ?? Bone("RightForeArm"),
                      upL = Bone("LeftUpperLeg") ?? Bone("LeftUpLeg"), upR = Bone("RightUpperLeg") ?? Bone("RightUpLeg"),
                      legL = Bone("LeftLowerLeg") ?? Bone("LeftLeg"), legR = Bone("RightLowerLeg") ?? Bone("RightLeg"),
                      foot = Bone("LeftFoot"), toes = Bone("LeftToes");
            var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>();
            if (hips == null || armL == null || armR == null || foreL == null || foreR == null || upL == null || upR == null
                || legL == null || legR == null || smr == null) { Destroy(inst); return false; }
            var cv = root.GetComponent<CharacterVisual>();
            cv.modelToSkin = smr.transform.worldToLocalMatrix * inst.transform.localToWorldMatrix;

            // Рост и «на земле»: масштаб по высоте (ширина у T-позы обманчива).
            Bounds b = RootBounds(inst, root);
            if (b.size.y < 1e-3f) { Destroy(inst); return false; }
            inst.transform.localScale = inst.transform.localScale * (DollHeight / b.size.y);
            // Носки — вперёд (+Z).
            if (foot != null && toes != null && root.InverseTransformPoint(toes.position).z < root.InverseTransformPoint(foot.position).z)
                inst.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            b = RootBounds(inst, root);
            inst.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);

            // Руки из T-позы — вниз, чуть в стороны от тела.
            foreach (var (arm, fore) in new[] { (armL, foreL), (armR, foreR) })
            {
                Vector3 dir = fore.position - arm.position;
                Vector3 side = root.InverseTransformDirection(dir);
                Vector3 want = root.TransformDirection(new Vector3(Mathf.Sign(side.x) * 0.12f, -1f, 0f).normalized);
                arm.rotation = Quaternion.FromToRotation(dir, want) * arm.rotation;
            }

            Vector3 At(Transform t) => root.InverseTransformPoint(t.position);
            // Левая сторона — меньший x (как у человечка: Рука_Л на −X).
            var arms = new System.Collections.Generic.List<Transform> { armL, armR };
            var ups = new System.Collections.Generic.List<Transform> { upL, upR };
            var legs = new System.Collections.Generic.List<Transform> { legL, legR };
            arms.Sort((p, q) => At(p).x.CompareTo(At(q).x));
            ups.Sort((p, q) => At(p).x.CompareTo(At(q).x));
            legs.Sort((p, q) => At(p).x.CompareTo(At(q).x));

            Vector3 hip = At(hips);
            d.HipY = hip.y;
            d.Body = Joint("Тело", root, new Vector3(0f, hip.y, 0f));
            d.ArmL = Joint("Рука_Л", d.Body, At(arms[0]) - new Vector3(0f, hip.y, 0f));
            d.ArmR = Joint("Рука_П", d.Body, At(arms[1]) - new Vector3(0f, hip.y, 0f));
            d.LegL = Joint("Нога_Л", root, At(ups[0]));
            d.LegR = Joint("Нога_П", root, At(ups[1]));
            d.KneeL = Joint("Колено_Л", d.LegL, At(legs[0]) - At(ups[0]));
            d.KneeR = Joint("Колено_П", d.LegR, At(legs[1]) - At(ups[1]));

            // Кости — на шарниры (с сохранением позы): дальше их крутит общая анимация человечка.
            hips.SetParent(d.Body, true);
            arms[0].SetParent(d.ArmL, true); arms[1].SetParent(d.ArmR, true);
            ups[0].SetParent(d.LegL, true); ups[1].SetParent(d.LegR, true);
            legs[0].SetParent(d.KneeL, true); legs[1].SetParent(d.KneeR, true);
            d.LegL.SetParent(d.Body, true);
            d.LegR.SetParent(d.Body, true);

            var neutral = new Material[smr.sharedMaterials.Length];
            System.Array.Fill(neutral, mat);
            smr.sharedMaterials = neutral;
            cv.skin = smr;
            smr.updateWhenOffscreen = true;   // кости уехали из исходной иерархии — рамку считаем по ним
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return true;
        }

        static Bounds RootBounds(GameObject go, Transform root)
        {
            bool any = false;
            Bounds b = default;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var wb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 l = root.InverseTransformPoint(c);
                    if (!any) { b = new Bounds(l, Vector3.zero); any = true; } else b.Encapsulate(l);
                }
            }
            return b;
        }

        static Transform Joint(string name, Transform parent, Vector3 pos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            return t;
        }

        static void Part(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            DestroyImmediate(go.GetComponent<Collider>());   // игрок — это CharacterController, части тела ни с чем не сталкиваются
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        static readonly System.Collections.Generic.Dictionary<Color, Material> materials =
            new System.Collections.Generic.Dictionary<Color, Material>();

        internal static Material Material(Color color)
        {
            if (materials.TryGetValue(color, out var m) && m != null) return m;
            var shader = Shader.Find("JunkRace/Toon") ?? Shader.Find("Universal Render Pipeline/Lit");
            m = new Material(shader) { color = color, name = "Человечек" };
            if (m.HasProperty("_ObjectFinish"))
            {
                m.SetFloat("_ObjectFinish", 1f);
                m.SetFloat("_NoiseStrength", 0f);
                m.SetFloat("_RampSoftness", 0.24f);
            }
            materials[color] = m;
            return m;
        }

        void AnimateDoll(float dt, bool grounded, bool driving, bool sitting, bool carrying)
        {
            var d = doll;
            bool seated = driving || sitting;
            float walk = Mathf.Clamp01(speed / 2f);   // 0 — стоит, 1 — идёт/бежит
            d.Phase += dt * speed * 2.6f;
            float swing = Mathf.Sin(d.Phase) * 38f * walk;

            // Отрицательный угол по X — конечность вперёд; колено сгибается положительным (голень назад).
            Vector3 legL, legR, armL, armR;
            float kneeL, kneeR;
            float drop = 0f, lean = 0f;
            bool standingDriver = driving && avatar.Driving != null && !avatar.Driving.HasDriverChair;
            if (standingDriver)
            {
                // Кресла нет — стоит за рулём, руки вниз-вперёд к баранке, ноги чуть согнуты.
                legL = new Vector3(-8f, 0f, 4f);
                legR = new Vector3(-8f, 0f, -4f);
                kneeL = kneeR = 16f;
                float steer = Mathf.Sin(Time.time * 3f) * 4f;
                armL = new Vector3(-45f + steer, 0f, 10f);
                armR = new Vector3(-45f - steer, 0f, -10f);
                drop = -0.04f;
            }
            else if (seated)
            {
                drop = -0.3f;                                  // бёдра на сиденье
                legL = new Vector3(-85f, 0f, 3f);              // бёдра вперёд, голени вниз
                legR = new Vector3(-85f, 0f, -3f);
                kneeL = kneeR = 85f;
                if (driving)
                {
                    // Руки на руле, чуть покачиваются, будто рулит.
                    float steer = Mathf.Sin(Time.time * 3f) * 4f;
                    armL = new Vector3(-70f + steer, 0f, 8f);
                    armR = new Vector3(-70f - steer, 0f, -8f);
                }
                else
                {
                    armL = new Vector3(-25f, 0f, 10f);
                    armR = new Vector3(-25f, 0f, -10f);
                }
            }
            else if (!grounded)
            {
                legL = new Vector3(-45f, 0f, 4f);              // ноги поджаты
                legR = new Vector3(-10f, 0f, -4f);
                kneeL = 80f;
                kneeR = 50f;
                armL = new Vector3(0f, 0f, -60f);              // руки в стороны
                armR = new Vector3(0f, 0f, 60f);
            }
            else
            {
                legL = new Vector3(swing, 0f, 2f);
                legR = new Vector3(-swing, 0f, -2f);
                // Колено гнётся, когда нога идёт вперёд (переносим её над землёй).
                float bend = 55f * walk;
                kneeL = Mathf.Max(0f, Mathf.Sin(d.Phase + 1.2f)) * bend;
                kneeR = Mathf.Max(0f, Mathf.Sin(d.Phase + 1.2f + Mathf.PI)) * bend;
                armL = new Vector3(-swing * 0.8f, 0f, -6f);
                armR = new Vector3(swing * 0.8f, 0f, 6f);
                drop = Mathf.Abs(Mathf.Sin(d.Phase)) * 0.04f * walk;
                lean = 6f * walk;
            }
            if (carrying && !seated)
            {
                armL = new Vector3(-80f, 0f, 12f);             // держит перед собой
                armR = new Vector3(-80f, 0f, -12f);
            }

            float k = 1f - Mathf.Exp(-14f * dt);
            d.LegLRot = Vector3.Lerp(d.LegLRot, legL, k);
            d.LegRRot = Vector3.Lerp(d.LegRRot, legR, k);
            d.ArmLRot = Vector3.Lerp(d.ArmLRot, armL, k);
            d.ArmRRot = Vector3.Lerp(d.ArmRRot, armR, k);
            d.KneeLRot = Mathf.Lerp(d.KneeLRot, kneeL, k);
            d.KneeRRot = Mathf.Lerp(d.KneeRRot, kneeR, k);
            d.Drop = Mathf.Lerp(d.Drop, drop, k);
            d.Lean = Mathf.Lerp(d.Lean, lean, k);

            // Ноги висят на теле — наклон тела у них вычитаем, чтобы стояли прямо.
            d.LegL.localRotation = Quaternion.Euler(d.LegLRot - new Vector3(d.Lean, 0f, 0f));
            d.LegR.localRotation = Quaternion.Euler(d.LegRRot - new Vector3(d.Lean, 0f, 0f));
            d.KneeL.localRotation = Quaternion.Euler(d.KneeLRot, 0f, 0f);
            d.KneeR.localRotation = Quaternion.Euler(d.KneeRRot, 0f, 0f);
            d.ArmL.localRotation = Quaternion.Euler(d.ArmLRot);
            d.ArmR.localRotation = Quaternion.Euler(d.ArmRRot);
            d.Body.localPosition = new Vector3(0f, d.HipY + d.Drop, 0f);
            d.Body.localRotation = Quaternion.Euler(d.Lean, 0f, 0f);
        }

        bool IsGrounded()
        {
            if (cc != null && cc.enabled) return cc.isGrounded;
            // Чужой игрок: луч вниз от ног.
            Vector3 feet = root.position + Vector3.up * (FeetOffset + 0.15f);
            return Physics.Raycast(feet, Vector3.down, 0.35f, ~0, QueryTriggerInteraction.Ignore);
        }
    }
}
