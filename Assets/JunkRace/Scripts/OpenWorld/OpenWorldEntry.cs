using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace JunkRace
{
    sealed class OpenWorldEntry : MonoBehaviour
    {
        public static bool MenuOpen { get; private set; }

        readonly IOpenWorldSaveStore _Saves = new LocalOpenWorldSaveStore();
        OpenWorldSave _World;
        OpenWorldYard _Yard;
        OpenWorldRailway _Railway;
        OpenWorldMap _Map;
        OpenWorldActivities _Activities;
        OpenWorldSync _Sync;
        RectTransform _Menu, _MainPage, _SettingsPage, _MapPage;
        UiText _Status;
        InputAction _MenuInput, _MapInput;
        bool _Leaving;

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
            var instance = new GameObject("Свободный мир");
            SceneManager.MoveGameObjectToScene(instance, scene);
            instance.AddComponent<OpenWorldEntry>();
        }

        IEnumerator Start()
        {
            MenuOpen = true;
            var network = NetworkManager.Singleton;
            if (network != null && network.IsListening)
            {
                Authority.Provider = HasAuthority;
                // NGO может загрузить сцену до возврата JoinSessionByCodeAsync.
                if (!network.IsServer && GameSession.OpenWorld == null)
                    yield return new WaitUntil(() => GameSession.OpenWorld != null || network == null || !network.IsListening);
                if (GameSession.OpenWorld == null)
                {
                    GameSession.ReturnToMenu("Не получены параметры мира.");
                    yield break;
                }
            }

            _World = GameSession.OpenWorld ?? OpenWorldSave.Create("Тестовый остров");
            GameSession.Mode = GameMode.OpenWorld;
            var island = gameObject.AddComponent<OpenWorldIsland>();
            island.Build(_World);
            gameObject.AddComponent<StylizedAtmosphere>();
            Weather.BeginIsland(transform, island.Layout, _World.Seed);

            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                if (root.TryGetComponent<PlayerController>(out var player))
                {
                    OpenWorldIdentity.Assign(root, OpenWorldIdentity.LocalPlayerId);
                    var saved = _World.Player(OpenWorldIdentity.LocalPlayerId);
                    if (saved != null && Authority.IsAuthority) player.Teleport(saved.Position);
                }
                if (root.name != "Junkyard") continue;
                _Yard = gameObject.AddComponent<OpenWorldYard>();
                _Yard.Build(island, _World, root.transform);
            }

            _Railway = gameObject.AddComponent<OpenWorldRailway>();
            _Railway.Build(island, _World);
            _Activities = gameObject.AddComponent<OpenWorldActivities>();
            _Activities.Build(island, _World);
            _Sync = gameObject.AddComponent<OpenWorldSync>();
            BuildMenu(island.Layout);
            _Sync.Bind(_World, _Map, _Activities, _Yard, _Railway);
            if (network != null && network.IsListening) gameObject.AddComponent<JunkNet>();
            SetMenu(false);

            _MenuInput = new InputAction(type: InputActionType.Button, binding: "<Keyboard>/escape");
            _MenuInput.AddBinding("<Gamepad>/start");
            _MenuInput.performed += _ => SetMenu(!MenuOpen);
            _MenuInput.Enable();
            _MapInput = new InputAction(type: InputActionType.Button, binding: "<Keyboard>/m");
            _MapInput.performed += _ => ToggleMap();
            _MapInput.Enable();
            if (Authority.IsAuthority) StartCoroutine(AutoSave());
        }

        static bool HasAuthority()
        {
            var network = NetworkManager.Singleton;
            return network == null || !network.IsListening || network.IsServer;
        }

        void BuildMenu(IslandLayout layout)
        {
            _Menu = Ui.Canvas("Меню свободного мира", 20, transform);
            Ui.Stretch(Ui.Image("Фон", _Menu, null, new Color(0.12f, 0.11f, 0.10f, 0.91f)).rectTransform);
            var panel = Ui.Stretch(Ui.Node("Мир", _Menu), 40f, 25f, 40f, 25f);
            Ui.Column(panel, 8f);
            _MainPage = Page(panel, "Мир");
            _SettingsPage = Page(panel, "Настройки");
            _MapPage = Page(panel, "Карта");
            Ui.Header(_MainPage, _World.Name);
            Ui.Body(_MainPage, $"Seed: {_World.Seed}");
            Ui.Button(_MainPage, "Продолжить", null, Ui.Big, () => SetMenu(false), 420f);
            if (Authority.IsAuthority)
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
                    SetMenu(false);
                    _Sync.RequestRace(route);
                }, 230f);
            }
            Ui.Hint(_MainPage, "Заезды запускаются на собранной машине возле старта.");
            Ui.Button(_MainPage, Authority.IsAuthority ? "Сохранить и выйти" : "Покинуть мир", "back", Ui.Big, ExitWorld, 420f);
            _Status = Ui.Hint(_MainPage, "");
            Ui.Space(_MainPage, 0f, true);
            string code = CoopSession.Instance?.JoinCode;
            if (!string.IsNullOrEmpty(code))
                Ui.Button(_MainPage, $"Код: {code} · копировать", "copy", Ui.Small, () =>
                {
                    GUIUtility.systemCopyBuffer = code;
                    _Status.text = "Код скопирован";
                }, 490f);

            Ui.Header(_SettingsPage, "Настройки");
            Ui.VolumeSliders(_SettingsPage, 520f);
            Ui.Button(_SettingsPage, "Назад", "back", Ui.Small, () =>
            {
                GameAudio.Save();
                ShowPage(_MainPage);
            }, 420f);

            _Map = gameObject.AddComponent<OpenWorldMap>();
            _Map.Build(_World, layout, _MapPage);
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
            try
            {
                _Saves.Save(_World);
                if (showStatus && _Status != null) _Status.text = "Мир сохранён";
                return true;
            }
            catch (System.IO.IOException)
            {
                if (_Status != null) _Status.text = "Не удалось записать сохранение.";
                return false;
            }
            catch (System.UnauthorizedAccessException)
            {
                if (_Status != null) _Status.text = "Нет доступа к папке сохранений.";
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
            if (!open && _SettingsPage.gameObject.activeSelf) GameAudio.Save();
            if (open) ShowPage(_MainPage);
            MenuOpen = open;
            _Menu.gameObject.SetActive(open);
            Cursor.lockState = open ? CursorLockMode.None : TouchControls.GameLock;
            Cursor.visible = open || TouchControls.TouchMode;
        }

        void OnDestroy()
        {
            _MenuInput?.Dispose();
            _MapInput?.Dispose();
            MenuOpen = false;
            if (World.Net == null) Authority.Provider = () => true;
        }
    }
}
