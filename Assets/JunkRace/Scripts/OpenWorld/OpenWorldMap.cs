using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace JunkRace
{
    [Serializable]
    public sealed class OpenWorldMapMarker
    {
        public int Kind;
        public Vector2 Position;
    }

    sealed class OpenWorldMap : MonoBehaviour, IPointerClickHandler
    {
        const int Resolution = 512;
        const int Cells = 40;
        const float CellSize = IslandLayout.HalfSize * 2f / Cells;
        static readonly string[] MarkerNames = { "Деталь", "Машина", "Опасность", "Встреча", "Короткий путь", "Интересное место" };

        /// <summary>Встроенные точки интереса: открываются приближением игрока, как участки карты.</summary>
        enum Poi { Bridge, Station, RaceStart, Stunt }

        readonly List<(Vector2 position, Poi kind)> _Pois = new();
        static readonly Color32[] Biomes = { new(104, 139, 94, 255), new(185, 140, 81, 255), new(123, 116, 105, 255), new(193, 214, 219, 255) };
        readonly HashSet<int> _Discovered = new();
        OpenWorldSave _World;
        IslandLayout _Layout;
        Texture2D _Texture;
        Color32[] _BasePixels;
        RectTransform _Panel;
        RectTransform _Image;
        UiText _MarkerLabel;
        readonly List<UnityEngine.UI.Image> _PlayerIcons = new();
        int _MarkerKind;
        bool _Dirty = true;

        public event Action Changed;
        public event Action<OpenWorldMapMarker> MarkerRequested;

        public void Build(OpenWorldSave world, IslandLayout layout, Transform panel)
        {
            _World = world;
            _Layout = layout;
            _World.MapMarkers ??= new List<OpenWorldMapMarker>();
            foreach (int cell in world.DiscoveredCells ?? new List<int>())
                if (cell >= 0 && cell < Cells * Cells) _Discovered.Add(cell);

            _Panel = Ui.Node("Карта острова", panel);
            Ui.Column(_Panel, 8f);
            _Texture = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };
            CollectPois(layout);
            var image = Ui.Raw("Рельеф", _Panel, _Texture);
            image.raycastTarget = true;
            _Image = image.rectTransform;
            Ui.Size(_Image, 580f, 580f);
            image.gameObject.AddComponent<OpenWorldMapClick>().Map = this;
            var marker = Ui.Button(_Panel, $"Метка: {MarkerNames[0]}", null, Ui.Small, () =>
            {
                _MarkerKind = (_MarkerKind + 1) % MarkerNames.Length;
                _MarkerLabel.text = $"Метка: {MarkerNames[_MarkerKind]}";
            }, 500f);
            _MarkerLabel = marker.Text;
            Ui.Hint(_Panel, "Нажмите на бирюзовую точку для выбора гонки. В другом месте — общая метка.");
            _Panel.gameObject.SetActive(false);
            StartCoroutine(Observe());
        }

        public void SetVisible(bool visible)
        {
            _Panel.gameObject.SetActive(visible);
            if (!visible) return;
            Draw();
            UpdatePlayerIcons();
        }

        IEnumerator Observe()
        {
            var wait = new WaitForSecondsRealtime(0.75f);
            while (true)
            {
                if (Authority.IsAuthority)
                {
                    bool changed = false;
                    foreach (var avatar in World.All())
                    {
                        if (avatar is not Component c) continue;
                        changed |= Discover(new Vector2(c.transform.position.x, c.transform.position.z));
                    }
                    if (changed) CommitDiscovery();
                }
                if (_Panel.gameObject.activeInHierarchy)
                {
                    Draw();
                    UpdatePlayerIcons();
                }
                yield return wait;
            }
        }

        bool Discover(Vector2 p)
        {
            bool changed = false;
            int x = Mathf.FloorToInt((p.x + IslandLayout.HalfSize) / CellSize);
            int z = Mathf.FloorToInt((p.y + IslandLayout.HalfSize) / CellSize);
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int col = x + dx, row = z + dz;
                if (col < 0 || col >= Cells || row < 0 || row >= Cells) continue;
                Vector2 center = new Vector2(col + 0.5f, row + 0.5f) * CellSize - Vector2.one * IslandLayout.HalfSize;
                if ((center - p).sqrMagnitude <= 100f * 100f) changed |= _Discovered.Add(row * Cells + col);
            }
            return changed;
        }

        void CommitDiscovery()
        {
            _World.DiscoveredCells = new List<int>(_Discovered);
            _World.DiscoveredCells.Sort();
            NotifyChanged();
        }

        void NotifyChanged()
        {
            _Dirty = true;
            Changed?.Invoke();
            Draw();
        }

        public void ApplyState(List<int> cells, List<OpenWorldMapMarker> markers)
        {
            _Discovered.Clear();
            if (cells != null)
                foreach (int cell in cells)
                    if (cell >= 0 && cell < Cells * Cells) _Discovered.Add(cell);
            _World.DiscoveredCells = cells;
            _World.MapMarkers = markers ?? new List<OpenWorldMapMarker>();
            _Dirty = true;
            Draw();
        }

        public bool AddMarker(OpenWorldMapMarker marker)
        {
            if (!Authority.IsAuthority || marker == null || marker.Kind < 0 || marker.Kind >= MarkerNames.Length ||
                !float.IsFinite(marker.Position.x) || !float.IsFinite(marker.Position.y) ||
                Mathf.Abs(marker.Position.x) > IslandLayout.HalfSize || Mathf.Abs(marker.Position.y) > IslandLayout.HalfSize ||
                _World.MapMarkers.Count >= 128) return false;
            _World.MapMarkers.Add(marker);
            NotifyChanged();
            return true;
        }

        internal Action<int> PitSelected;

        public void OnPointerClick(PointerEventData e)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_Image, e.position, e.pressEventCamera, out var local)) return;
            Vector2 uv = Rect.PointToNormalized(_Image.rect, local);
            var marker = new OpenWorldMapMarker { Kind = _MarkerKind, Position = (uv * 2f - Vector2.one) * IslandLayout.HalfSize };
            if (PitSelected != null)
                for (int i = 0; i < Pits.Stops.Count; i++)
                    if (Vector2.Distance(PitCourses.XZ(Pits.Stops[i].Position), marker.Position) < IslandLayout.HalfSize * .04f)
                    {
                        PitSelected(i);
                        return;
                    }
            if (Authority.IsAuthority) AddMarker(marker);
            else MarkerRequested?.Invoke(marker);
        }

        Color32[] _DrawPixels;
        readonly List<(int pixel, int cell, Color32 color)> _Transport = new();

        bool _Ready;
        Texture2D _Arrow;

        internal IEnumerator PrepareMap(OpenWorldIsland island)
        {
            var bake = BakeMap(island);
            while (bake.MoveNext()) yield return bake.Current;
            _Ready = true;
            Draw();
            var hud = Ui.Canvas("Миникарта", 4, transform);
            var frame = Ui.Image("Рамка карты", hud, null, new Color(0.13f,0.10f,0.08f,0.95f));
            frame.raycastTarget = false;
            var rect = frame.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            LayoutMiniMap(rect);
            var map = Ui.Raw("Местность", rect, _Texture);
            map.raycastTarget = false;
            Ui.Stretch(map.rectTransform,4,4,4,4);
            _Arrow = new Texture2D(32,32,TextureFormat.RGBA32,false);
            for (int y=0;y<32;y++)
            for (int x=0;x<32;x++)
            {
                float edge = (31-y)*0.46f - Mathf.Abs(x-15.5f);
                _Arrow.SetPixel(x,y,edge < 0 ? Color.clear : edge < 2 || y < 3 ? Color.black : Color.white);
            }
            _Arrow.Apply(false,true);
            var arrow = Ui.Raw("Направление",map.transform,_Arrow);
            arrow.raycastTarget = false;
            arrow.rectTransform.sizeDelta = Vector2.one*22;
            _MiniFrame = frame.gameObject;
            _MiniMap = map;
            _Pointer = arrow.rectTransform;
            var camera = Camera.main;
            if (camera != null) _Follow = camera.GetComponent<FollowCamera>();
            if (_Follow != null) _Follow.ViewChanged += MovePointer;
            SetHudVisible(!OpenWorldEntry.MenuOpen);
        }

        FollowCamera _Follow;
        GameObject _MiniFrame;
        UnityEngine.UI.RawImage _MiniMap;
        RectTransform _Pointer;

        bool _TouchLayout;

        void LayoutMiniMap(RectTransform rect)
        {
            // WebGL can expose a Touchscreen even when the joystick is hidden.
            bool touch = _TouchLayout = TouchControls.TouchMode;
            rect.sizeDelta = Vector2.one * (touch ? 184 : 244);
            rect.anchoredPosition = new Vector2(26, touch ? 365 : 26);
        }

        internal void SetHudVisible(bool visible)
        {
            if (_MiniFrame == null) return;
            _MiniFrame.SetActive(visible);
            if (!visible || World.Local is not Component player) return;
            Draw();
            var camera = Camera.main;
            MovePointer(player.transform.position, (camera ? camera.transform : player.transform).eulerAngles.y);
        }

        void MovePointer(Vector3 p, float heading)
        {
            if (!_MiniFrame.activeSelf) return;
            if (_TouchLayout != TouchControls.TouchMode)
                LayoutMiniMap((RectTransform)_MiniFrame.transform);
            const float span = 680f / (IslandLayout.HalfSize * 2f);
            Vector2 uv = new Vector2(p.x,p.z)/(IslandLayout.HalfSize*2f) + Vector2.one*0.5f;
            Vector2 origin = new(Mathf.Clamp(uv.x-span/2,0,1-span), Mathf.Clamp(uv.y-span/2,0,1-span));
            if (_MiniMap.uvRect.position != origin || _MiniMap.uvRect.width != span)
                _MiniMap.uvRect = new Rect(origin, Vector2.one*span);
            Vector2 anchor = (uv-origin)/span;
            if (_Pointer.anchorMin != anchor)
            {
                _Pointer.anchorMin = _Pointer.anchorMax = anchor;
                _Pointer.anchoredPosition = Vector2.zero;
            }
            _Pointer.localRotation = Quaternion.Euler(0,0,-heading);
        }

        IEnumerator BakeMap(OpenWorldIsland island)
        {
            _BasePixels = new Color32[Resolution * Resolution];
            _DrawPixels = new Color32[_BasePixels.Length];
            _Transport.Clear();
            for (int y = 0; y < Resolution; y++)
            for (int x = 0; x < Resolution; x++)
            {
                if (x == 0 && y % 8 == 0) yield return null;
                Vector2 p = Point(x, y);
                // Sample the finished terrain instead of rebuilding its height a second time.
                float height = island.GroundPoint(p).y;
                Color color = Biomes[(int)_Layout.Biome(p) - 1];
                _BasePixels[y * Resolution + x] = IsWater(p, height)
                    ? new Color32(68, 117, 149, 255)
                    : (Color32)(color * Mathf.Lerp(0.82f, 1.21f, Mathf.InverseLerp(0, 170, height)));
                int i = y * Resolution + x;
                _BasePixels[i].a = 255;
                // Blend the edges once during baking. Discovery only reveals cached pixels.
                const float step = IslandLayout.HalfSize * 2f / (Resolution - 1);
                float road = Mathf.Clamp01(.5f + (10f - _Layout.RoadDistance(p, out _)) / step);
                float rail = Mathf.Clamp01(.5f + (8f - _Layout.RailClearance(p)) / step);
                if (road > 0 || rail > 0)
                {
                    var tint = Color32.Lerp(_BasePixels[i], new Color32(238, 210, 156, 255), road);
                    _Transport.Add((i, Cell(p), Color32.Lerp(tint, new Color32(61, 58, 60, 255), rail)));
                }
            }
        }

        internal PitCourses Pits;
        internal Texture Preview => _Texture;
        PitCourses.Course _Course;
        int _Next, _Pit = -1;

        internal void Guide(int pit, PitCourses.Course course = null, int next = 0)
        {
            if (_Pit == pit && _Course == course && _Next == next) return;
            _Pit = pit;
            _Course = course;
            _Next = next;
            _Dirty = true;
            Draw();
        }

        void DrawPits(Color32[] pixels)
        {
            if (Pits == null) return;
            for (int i = 0; i < Pits.Stops.Count; i++)
            {
                var p = PitCourses.XZ(Pits.Stops[i].Position);
                Dot(pixels, p, new Color32(18, 28, 38, 255), i == _Pit ? 4 : 2);
                Dot(pixels, p, i == _Pit ? new Color32(255, 212, 48, 255) : new Color32(50, 245, 232, 255), i == _Pit ? 3 : 1);
            }
            if (_Course == null) return;
            var path = _Course.Path;
            int k = _Course.Gates[_Next];
            for (int i = 1; i < path.Length; i++)
            {
                var color = i <= k ? new Color32(255, 209, 34, 255) : new Color32(255, 248, 173, 255);
                int steps = 1 + (int)((_Course.Distance[i] - _Course.Distance[i - 1]) * Resolution / IslandLayout.HalfSize);
                for (int j = 1; j <= steps; j++)
                    Dot(pixels, PitCourses.XZ(Vector3.Lerp(path[i - 1], path[i], (float)j / steps)), color, 0);
            }
            Dot(pixels, PitCourses.XZ(path[^1]), Color.black, 3);
            Dot(pixels, PitCourses.XZ(path[^1]), Color.white, 2);
            Dot(pixels, PitCourses.XZ(path[k]), new Color32(255, 93, 27, 255), 1);
        }

        void Draw()
        {
            if (!_Dirty) return;
            if (!_Ready) return;
            var pixels = _DrawPixels;
            Array.Copy(_BasePixels, pixels, pixels.Length);
            foreach (var item in _Transport)
                if (_Discovered.Contains(item.cell))
                    pixels[item.pixel] = item.color;

            Dot(pixels, _Layout.MainYard, new Color32(245, 163, 76, 255), 3);
            for (int i = 0; i < 4; i++) DrawDiscovered(pixels, _Layout.RegionalYard(i));
            DrawDiscovered(pixels, _Layout.QuarryLip);
            // Встроенные точки: мосты, станции, старты — только после открытия.
            foreach (var (position, kind) in _Pois)
                if (_Discovered.Contains(Cell(position))) Dot(pixels, position, PoiColor(kind), 2);
            foreach (var marker in _World.MapMarkers)
                if (marker != null) Dot(pixels, marker.Position, MarkerColor(marker.Kind), 2);
            DrawPits(pixels);
            _Texture.SetPixels32(pixels);
            _Texture.Apply(false);
            _Dirty = false;
        }

        void DrawDiscovered(Color32[] pixels, Vector2 p)
        {
            if (_Discovered.Contains(Cell(p))) Dot(pixels, p, new Color32(240, 176, 77, 255), 2);
        }

        /// <summary>
        /// Встроенные точки: мосты (дорога и рельсы через реку + северный),
        /// станции железной дороги и старты четырёх заездов. Координаты —
        /// те же формулы, что у IslandLayout / OpenWorldRailway / OpenWorldActivities,
        /// поэтому точки всегда совпадают с объектами в мире.
        /// </summary>
        void CollectPois(IslandLayout layout)
        {
            _Pois.Clear();

            if (layout.Natural)
            {
                foreach (var bridge in layout.Bridges) _Pois.Add((bridge.point, Poi.Bridge));
                for (int i = 0; i < 2; i++)
                {
                    float distance = layout.RailDistanceAt((0.25f + i) * Mathf.PI);
                    _Pois.Add((layout.RailPosition(distance), Poi.Station));
                }
                for (int i = Pits?.Stops.Count > 0 ? 2 : 0; i < 4; i++)
                {
                    Vector3 start = layout.NaturalRace(i)[0];
                    _Pois.Add((new Vector2(start.x, start.z), Poi.RaceStart));
                }
                _Pois.Add((layout.QuarryLip, Poi.RaceStart));
            }
            else
            {
                // Мосты: кольцо дороги и рельсы пересекают реку — по два с каждой стороны.
                foreach (float radius in new[] { IslandLayout.RoadRadius, IslandLayout.RailRadius })
                    for (int side = -1; side <= 1; side += 2)
                        _Pois.Add((RingCrossing(layout, radius, side), Poi.Bridge));
                // Северный мост через реку (опора у съезда с кольца).
                _Pois.Add((new Vector2(0f, layout.RiverZ(0f)), Poi.Bridge));

                // Станции железной дороги: те же углы, что у OpenWorldRailway (0.25π и 1.25π).
                foreach (float angle in new[] { 0.25f * Mathf.PI, 1.25f * Mathf.PI })
                    _Pois.Add((new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * IslandLayout.RailRadius, Poi.Station));

                // Старты заездов: начало каждого из четырёх маршрутов + трамплин карьера.
                _Pois.Add((new Vector2(0f, 0f), Poi.RaceStart));
                _Pois.Add((new Vector2(380f, 0f), Poi.RaceStart));
                _Pois.Add((new Vector2(0f, -40f), Poi.RaceStart));
                _Pois.Add((new Vector2(-650f, 0f), Poi.RaceStart));
                _Pois.Add((layout.QuarryLip, Poi.RaceStart));

            }
            // Площадки трамплинов по биомам — те же точки, где строятся прыжки.
            foreach (var site in layout.StuntSites())
                _Pois.Add((site.at, Poi.Stunt));
        }

        /// <summary>Точка кольца radius, где оно пересекает реку (та же итерация, что у мостов острова).</summary>
        static Vector2 RingCrossing(IslandLayout layout, float radius, int side)
        {
            float x = side * Mathf.Sqrt(Mathf.Max(0f, radius * radius - 141f * 141f));
            for (int i = 0; i < 4; i++)
            {
                float z = layout.RiverZ(x);
                x = side * Mathf.Sqrt(Mathf.Max(0f, radius * radius - z * z));
            }
            return new Vector2(x, layout.RiverZ(x));
        }

        static Color32 PoiColor(Poi kind) => kind switch
        {
            Poi.Bridge => new Color32(120, 190, 235, 255),
            Poi.Station => new Color32(186, 140, 230, 255),
            Poi.Stunt => new Color32(255, 200, 90, 255),
            _ => new Color32(110, 235, 120, 255),
        };

        void UpdatePlayerIcons()
        {
            int i = 0;
            foreach (var avatar in World.All())
            {
                if (avatar is not Component component) continue;
                if (_PlayerIcons.Count <= i)
                {
                    var icon = Ui.Image("Игрок", _Image, null, Color.white);
                    icon.raycastTarget = false;
                    icon.rectTransform.sizeDelta = new Vector2(9f, 9f);
                    _PlayerIcons.Add(icon);
                }
                var item = _PlayerIcons[i++];
                var p = component.transform.position;
                var uv = new Vector2(p.x, p.z) / (IslandLayout.HalfSize * 2f) + Vector2.one * 0.5f;
                item.rectTransform.anchorMin = item.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));
                item.rectTransform.anchoredPosition = Vector2.zero;
                item.color = avatar == World.Local ? Color.white : Color.cyan;
                item.gameObject.SetActive(true);
            }
            for (; i < _PlayerIcons.Count; i++) _PlayerIcons[i].gameObject.SetActive(false);
        }

        static Color32 MarkerColor(int kind) => kind switch
        {
            0 => new Color32(239, 124, 54, 255),
            1 => new Color32(176, 218, 228, 255),
            2 => new Color32(207, 48, 47, 255),
            3 => new Color32(216, 129, 208, 255),
            4 => new Color32(122, 224, 107, 255),
            _ => new Color32(248, 231, 130, 255),
        };

        bool IsWater(Vector2 p, float h) =>
            h < IslandLayout.SeaLevel || (_Layout.Natural ? _Layout.InRiver(p) && h < _Layout.RiverSurfaceNear(p) : h < IslandLayout.RiverLevel && Mathf.Abs(p.y - _Layout.RiverZ(p.x)) < 12f) ||
            h < _Layout.LakeHeightAt(p) && (_Layout.RaisedLake ? _Layout.InLake(p) : Vector2.Distance(p, _Layout.LakeCenter) < 78f);

        static void Dot(Color32[] pixels, Vector2 p, Color32 color, int radius)
        {
            Vector2 uv = (p / IslandLayout.HalfSize + Vector2.one) * 0.5f;
            Vector2 center = uv * (Resolution - 1);
            float r = (radius + .5f) * Resolution / 256f;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(center.x - r));
            int x1 = Mathf.Min(Resolution - 1, Mathf.CeilToInt(center.x + r));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(center.y - r));
            int y1 = Mathf.Min(Resolution - 1, Mathf.CeilToInt(center.y + r));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float coverage = r + .5f - Vector2.Distance(center, new Vector2(x, y));
                int index = y * Resolution + x;
                if (coverage > 0) pixels[index] = Color32.Lerp(pixels[index], color, coverage);
            }
        }

        static int Cell(Vector2 p)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt((p.x + IslandLayout.HalfSize) / CellSize), 0, Cells - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt((p.y + IslandLayout.HalfSize) / CellSize), 0, Cells - 1);
            return x + y * Cells;
        }

        static Vector2 Point(int x, int y) => new Vector2(x, y) / (Resolution - 1) * (IslandLayout.HalfSize * 2f) - Vector2.one * IslandLayout.HalfSize;

        void OnDestroy()
        {
            if (_Follow != null) _Follow.ViewChanged -= MovePointer;
            if (_Arrow != null) Destroy(_Arrow);
            if (_Texture != null) Destroy(_Texture);
        }
    }
}
