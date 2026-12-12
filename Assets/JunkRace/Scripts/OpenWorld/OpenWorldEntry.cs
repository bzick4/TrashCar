using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace JunkRace
{
    sealed partial class OpenWorldEntry : MonoBehaviour
    {
        public static bool MenuOpen { get; private set; }

        readonly IOpenWorldSaveStore _Saves = new LocalOpenWorldSaveStore();
        OpenWorldSave _World;
        OpenWorldYard _Yard;
        OpenWorldRailway _Railway;
        OpenWorldMap _Map;
        OpenWorldActivities _Activities;
        OpenWorldSync _Sync;
        JunkNet _Net;
        DayNightCycle _DayNight;
        VolumeProfile _LookOverride;
        Camera _LoadingCamera;
        bool _WorldFrameRendered;
        RectTransform _Menu, _MainPage, _SettingsPage, _MapPage;
        UiText _Status;
        OpenWorldMenuViewModel _MenuViewModel;
        InputAction _MenuInput, _MapInput;
        bool _Leaving;
        bool _Building;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != GameSession.OpenWorldScene) return;
            foreach (var root in scene.GetRootGameObjects())
                if (root.GetComponent<OpenWorldEntry>() != null) return;
            GameLoading.Show(GameSession.OpenWorldScene);
            var instance = new GameObject("Свободный мир");
            SceneManager.MoveGameObjectToScene(instance, scene);
            instance.AddComponent<OpenWorldEntry>();
        }

        IEnumerator Start()
        {
            MenuOpen = true;
            _Building = true;
            Time.timeScale = 0f;
            var camera = Camera.main;
            if (camera != null && FindFirstObjectByType<AudioListener>() == null)
                camera.gameObject.AddComponent<AudioListener>();
            yield return null; // сначала показать окно, потом начинать генерацию
            var network = NetworkManager.Singleton;
            bool joining = network != null && network.IsListening && !network.IsServer;
            if (network != null && network.IsListening)
            {
                Authority.Provider = HasAuthority;
                // NGO может загрузить сцену до возврата JoinSessionByCodeAsync.
                if (!network.IsServer && GameSession.OpenWorld == null)
                {
                    float deadline = Time.realtimeSinceStartup + 25f;
                    yield return new WaitUntil(() => GameSession.OpenWorld != null || network == null ||
                        !network.IsListening || Time.realtimeSinceStartup >= deadline);
                }
                if (GameSession.OpenWorld == null)
                {
                    GameSession.ReturnToMenu("Не получены параметры мира.");
                    yield break;
                }
            }

            // Run both builders here so errors in scenery also leave the loading screen.
            var build = GuardLoading(BuildWorldRoutine(network));
            while (build.MoveNext()) yield return build.Current;
            if (_Leaving) yield break;
            if (joining)
            {
                float deadline = Time.realtimeSinceStartup + 25f;
                while (network != null && network.IsListening && Time.realtimeSinceStartup < deadline &&
                       !InitialNetworkStateApplied())
                    yield return null;
                if (network == null || !network.IsListening || !InitialNetworkStateApplied())
                {
                    GameSession.ReturnToMenu("Не удалось получить начальное состояние мира.");
                    yield break;
                }
            }

            // В URP первый кадр сцены рисуется под непрозрачным окном и прогревает видимые материалы.
            var spawn = GuardLoading(PrepareSpawn());
            while (spawn.MoveNext()) yield return spawn.Current;
            if (_Leaving) yield break;
            if (_LoadingCamera != null && _LoadingCamera.isActiveAndEnabled)
            {
                _WorldFrameRendered = false;
                RenderPipelineManager.endCameraRendering += OnLoadingCameraRendered;
                float renderDeadline = Time.realtimeSinceStartup + 10f;
                while (!_WorldFrameRendered && _LoadingCamera != null && _LoadingCamera.isActiveAndEnabled &&
                       Time.realtimeSinceStartup < renderDeadline) yield return null;
                RenderPipelineManager.endCameraRendering -= OnLoadingCameraRendered;
                _LoadingCamera = null;
                if (!_WorldFrameRendered)
                {
                    GameSession.ReturnToMenu("Камера мира не отрисовала кадр. Попробуйте снова.");
                    yield break;
                }
            }
            yield return null;
            Time.timeScale = 1f;
            yield return new WaitForFixedUpdate();
            _Building = false;
            GameLoading.Hide(GameSession.OpenWorldScene);
            SetMenu(false);
            if (Authority.IsAuthority) StartCoroutine(AutoSave());
        }

        System.Collections.IEnumerator BuildWorldRoutine(NetworkManager network)
        {
            _World = GameSession.OpenWorld ?? OpenWorldSave.Create("Тестовый остров");
            GameSession.Mode = GameMode.OpenWorld;
            var island = gameObject.AddComponent<OpenWorldIsland>();
            var islandBuild = island.BuildAsync(_World);
            while (islandBuild.MoveNext())
                yield return islandBuild.Current;

            yield return null;
            var atmosphere = gameObject.AddComponent<StylizedAtmosphere>();
            island.ApplySceneryCulling(Camera.main, atmosphere);
            Weather.BeginIsland(transform, island.Layout, _World.Seed);
            _DayNight = DayNightCycle.BeginIsland(transform, _World.Seed,
                _World.HasSavedDayHour ? _World.DayHour : 9f, island.DayCycleMinutes);
            _LookOverride = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = _LookOverride.Add<UnityEngine.Rendering.Universal.Bloom>();
            bloom.intensity.Override(0.18f);
            bloom.threshold.Override(1.2f);
            if (OpenWorldVisualPreview.Enabled)
                OpenWorldVisualPreview.Apply(atmosphere, _DayNight, _LookOverride, bloom);
            var look = gameObject.AddComponent<Volume>();
            look.isGlobal = true;
            look.priority = 100f;
            look.sharedProfile = _LookOverride;

            Physics.SyncTransforms();
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                if (root.TryGetComponent<PlayerController>(out var player))
                {
                    OpenWorldIdentity.Assign(root, OpenWorldIdentity.LocalPlayerId);
                    var saved = _World.Player(OpenWorldIdentity.LocalPlayerId);
                    player.SpawnInOpenWorld(saved != null && Authority.IsAuthority ? saved.Position : root.transform.position + island.Layout.MainYardOrigin);
                }
                if (root.name != "Junkyard") continue;
                root.transform.position += island.Layout.MainYardOrigin;
                _Yard = gameObject.AddComponent<OpenWorldYard>();
                _Yard.Build(island, _World, root.transform);
            }

            yield return null;
            _Railway = gameObject.AddComponent<OpenWorldRailway>();
            _Railway.Build(island, _World);
            _Activities = gameObject.AddComponent<OpenWorldActivities>();
            _Activities.Build(island, _World);
            _Sync = gameObject.AddComponent<OpenWorldSync>();
            BuildMenu(island.Layout);
            _Sync.Bind(_World, _Map, _Activities, _Yard, _Railway, _DayNight);
            if (network != null && network.IsListening) _Net = gameObject.AddComponent<JunkNet>();

            _MenuInput = new InputAction(type: InputActionType.Button, binding: "<Keyboard>/escape");
            _MenuInput.AddBinding("<Gamepad>/start");
            _MenuInput.performed += _ => { if (!GameLoading.Active) SetMenu(!MenuOpen); };
            _MenuInput.Enable();
            _MapInput = new InputAction(type: InputActionType.Button, binding: "<Keyboard>/m");
            _MapInput.AddBinding("<Gamepad>/dpad/up");
            _MapInput.performed += _ => { if (!GameLoading.Active) ToggleMap(); };
            _MapInput.Enable();
        }

        IEnumerator GuardLoading(IEnumerator work)
        {
            while (true)
            {
                bool moved;
                try { moved = work.MoveNext(); }
                catch (System.Exception error)
                {
                    Debug.LogException(error);
                    _Leaving = true;
                    GameSession.ReturnToMenu("Свободный мир не удалось загрузить.");
                    yield break;
                }
                if (!moved) yield break;
                yield return work.Current;
            }
        }

        IEnumerator PrepareSpawn()
        {
            var island = GetComponent<OpenWorldIsland>();
            var scenery = island.PrepareSpawnScenery();
            var map = _Map.PrepareMap(island);
            // Advance both jobs under the same error guard, without a second loading phase.
            bool sceneryPending = true, mapPending = true;
            while (sceneryPending || mapPending)
            {
                if (sceneryPending) sceneryPending = scenery.MoveNext();
                if (mapPending) mapPending = map.MoveNext();
                if (sceneryPending || mapPending) yield return null;
            }
            Physics.SyncTransforms();
            _LoadingCamera = Camera.main;
            if (_LoadingCamera == null || !_LoadingCamera.isActiveAndEnabled)
                throw new System.InvalidOperationException("Нет активной камеры мира.");
            if (OpenWorldVisualPreview.Enabled) OpenWorldVisualPreview.EnablePostProcessing(_LoadingCamera);
        }

        bool InitialNetworkStateApplied() => _Sync.InitialStateApplied && _Net != null && _Net.InitialStateApplied;

        void OnLoadingCameraRendered(ScriptableRenderContext context, Camera camera)
        {
            if (camera == _LoadingCamera) _WorldFrameRendered = true;
        }

        static bool HasAuthority()
        {
            var network = NetworkManager.Singleton;
            return network == null || !network.IsListening || network.IsServer;
        }

        void BuildMenu(IslandLayout layout)
        {
            if (_MenuViewModel != null) _MenuViewModel.StatusChanged -= RefreshMenuStatus;
            _MenuViewModel = new OpenWorldMenuViewModel(_World, Authority.IsAuthority);
            _Menu = Ui.Canvas("Меню свободного мира", 20, transform);
            Ui.Stretch(Ui.Image("Фон", _Menu, null, new Color(0.12f, 0.11f, 0.10f, 0.91f)).rectTransform);
            var panel = Ui.Stretch(Ui.Node("Мир", _Menu), 40f, 25f, 40f, 25f);
            Ui.Column(panel, 8f);
            _MainPage = Page(panel, "Мир");
            _SettingsPage = Page(panel, "Настройки");
            _MapPage = Page(panel, "Карта");
            Ui.Header(_MainPage, _MenuViewModel.Title);
            Ui.Body(_MainPage, _MenuViewModel.SeedLabel);
            Ui.Button(_MainPage, "Продолжить", null, Ui.Big, () => SetMenu(false), 420f);
            if (_MenuViewModel.MaySave)
                Ui.Button(_MainPage, "Сохранить мир", null, Ui.Small, () => SaveWorld(), 420f);
            Ui.Button(_MainPage, "Настройки", null, Ui.Small, () => ShowPage(_SettingsPage), 420f);
            Ui.Button(_MainPage, "Карта · M", null, Ui.Small, () => ShowPage(_MapPage), 420f);
            var races = Ui.Node("Заезды", _MainPage);
            Ui.Row(races, 6f);
            for (int i = 0; i < OpenWorldActivities.Names.Length; i++)
            {
                int route = i;
                Ui.Button(races, OpenWorldActivities.Names[i], null, Ui.Small, () =>
                {
                    if (route < 2 && _Activities.Courses.Stops.Count > 0) { OpenPit(route); return; }
                    SetMenu(false);
                    _Sync.RequestRace(route);
                }, 230f);
            }
            Ui.Hint(_MainPage, "Спринт и кольцо — на пит-стопах. Бирюзовые точки на карте.");
            Ui.Button(_MainPage, _MenuViewModel.ExitLabel, "back", Ui.Big, ExitWorld, 420f);
            _Status = Ui.Hint(_MainPage, _MenuViewModel.Status);
            _MenuViewModel.StatusChanged += RefreshMenuStatus;
            Ui.Space(_MainPage, 0f, true);
            string code = CoopSession.Instance?.JoinCode;
            if (!string.IsNullOrEmpty(code))
                Ui.Button(_MainPage, $"Код: {code} · копировать", "copy", Ui.Small, () =>
                {
                    GUIUtility.systemCopyBuffer = code;
                    _MenuViewModel.SetStatus("Код скопирован");
                }, 490f);

            Ui.Header(_SettingsPage, "Настройки");
            Ui.VolumeSliders(_SettingsPage, 520f);
            Ui.TouchSensitivitySlider(_SettingsPage, 520f);
            Ui.Button(_SettingsPage, "Назад", "back", Ui.Small, () =>
            {
                GameAudio.Save();
                TouchControls.SaveSettings();
                ShowPage(_MainPage);
            }, 420f);

            _Map = gameObject.AddComponent<OpenWorldMap>();
            _Map.Pits = _Activities.Courses;
            _Map.Build(_World, layout, _MapPage);
            BuildPitUi(panel);
            Ui.Button(_MapPage, "Назад", "back", Ui.Small, () => ShowPage(_MainPage), 420f);
            ShowPage(_MainPage);
            _Menu.gameObject.SetActive(false);
        }

        static RectTransform Page(RectTransform parent, string title)
        {
            var page = Ui.Node(title, parent);
            Ui.Column(page, 8f);
            return page;
        }

        void ShowPage(RectTransform page)
        {
            pitPage.gameObject.SetActive(page == pitPage);
            _MainPage.gameObject.SetActive(page == _MainPage);
            _SettingsPage.gameObject.SetActive(page == _SettingsPage);
            _MapPage.gameObject.SetActive(page == _MapPage);
            _Map.SetVisible(page == _MapPage);
        }

        void ToggleMap()
        {
            bool alreadyOpen = MenuOpen && _MapPage.gameObject.activeSelf;
            SetMenu(!alreadyOpen);
            if (!alreadyOpen) ShowPage(_MapPage);
        }

        IEnumerator AutoSave()
        {
            var wait = new WaitForSecondsRealtime(45f);
            while (true)
            {
                yield return wait;
                if (!_Leaving) SaveWorld(showStatus: false);
            }
        }

        internal bool SaveAfterTransportFailure() => _World != null && SaveWorld(showStatus: false);

        bool SaveWorld(bool showStatus = true)
        {
            if (!Authority.IsAuthority) return false;
            _Yard?.Capture();
            _Sync?.CapturePlayers();
            if (_Railway != null) _World.TrainDistance = _Railway.Distance;
            if (_DayNight != null)
            {
                _World.HasSavedDayHour = true;
                _World.DayHour = _DayNight.Hour;
            }
            try
            {
                _Saves.Save(_World);
                if (showStatus) _MenuViewModel?.SetStatus("Мир сохранён");
                return true;
            }
            catch (System.IO.IOException)
            {
                _MenuViewModel?.SetStatus("Не удалось записать сохранение.");
                return false;
            }
            catch (System.UnauthorizedAccessException)
            {
                _MenuViewModel?.SetStatus("Нет доступа к папке сохранений.");
                return false;
            }
        }

        async void ExitWorld()
        {
            if (_Leaving || Authority.IsAuthority && !SaveWorld()) return;
            _Leaving = true;
            if (CoopSession.Instance != null && !string.IsNullOrEmpty(CoopSession.Instance.JoinCode))
                await CoopSession.Instance.LeaveAsync();
            if (this != null) GameSession.ReturnToMenu();
        }

        void SetMenu(bool open)
        {
            if (_Menu == null || _Leaving) return;
            if (!open && _SettingsPage.gameObject.activeSelf)
            {
                GameAudio.Save();
                TouchControls.SaveSettings();
            }
            if (open) ShowPage(_MainPage);
            MenuOpen = open;
            _Map.SetHudVisible(!open);
            _Menu.gameObject.SetActive(open);
            Cursor.lockState = open ? CursorLockMode.None : TouchControls.GameLock;
            Cursor.visible = open || TouchControls.TouchMode;
        }

        void RefreshMenuStatus()
        {
            if (_Status != null) _Status.text = _MenuViewModel.Status;
        }

        void OnDestroy()
        {
            if (_MenuViewModel != null) _MenuViewModel.StatusChanged -= RefreshMenuStatus;
            RenderPipelineManager.endCameraRendering -= OnLoadingCameraRendered;
            if (_Building)
            {
                Time.timeScale = 1f;
                GameLoading.Hide(GameSession.OpenWorldScene);
            }
            if (_LookOverride != null) Destroy(_LookOverride);
            foreach (var action in pitKeys) action.Dispose();
            _MenuInput?.Dispose();
            _MapInput?.Dispose();
            MenuOpen = false;
            if (World.Net == null) Authority.Provider = () => true;
        }
    }
}
