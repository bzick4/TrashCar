using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace JunkRace
{
    sealed class GameLoading : MonoBehaviour
    {
        static GameLoading screen;
        static readonly string[] Artwork = { "UI/loading/Loading1", "UI/loading/Loading2", "UI/loading/Loading3", "UI/loading/Loading4" };
        string destination;
        string localLoad;
        UiText label;
        int revision;

        internal static bool Active => screen != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Show(string.Empty);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void CompleteStartup()
        {
            // При запуске Play Mode стартовая сцена может уже быть открыта без события sceneLoaded.
            if (screen != null && string.IsNullOrEmpty(screen.destination))
                OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        internal static Texture2D PickArtwork()
        {
            return Resources.Load<Texture2D>(Artwork[Random.Range(0, Artwork.Length)]);
        }

        internal static void Show(string scene)
        {
            if (screen == null)
            {
                var canvas = Ui.Canvas("Загрузка игры", 300);
                DontDestroyOnLoad(canvas.gameObject);
                screen = canvas.gameObject.AddComponent<GameLoading>();
                var background = Ui.Stretch(Ui.Image("Фон", canvas, null, new Color(0.14f, 0.105f, 0.085f)).rectTransform);
                var art = PickArtwork() ?? Ui.Load("menu_background_blurred");
                if (art != null)
                {
                    var image = Ui.Raw("Иллюстрация", background, art);
                    var fit = image.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                    fit.aspectRatio = (float)art.width / art.height;
                }
                var caption = Ui.Image("Подложка", background, null, new Color(0.11f, 0.08f, 0.06f, 0.88f)).rectTransform;
                caption.anchorMin = new Vector2(0.19f, 0.07f);
                caption.anchorMax = new Vector2(0.81f, 0.16f);
                caption.offsetMin = caption.offsetMax = Vector2.zero;
                screen.label = Ui.Label(caption, "", 38, Ui.Cream, true, TextAnchor.MiddleCenter, wrap: true);
                Ui.Stretch(screen.label.rectTransform);
            }
            if (screen.destination == scene && !string.IsNullOrEmpty(scene)) return;
            screen.destination = scene;
            screen.localLoad = null;
            screen.revision++;
            screen.label.text = scene switch
            {
                GameSession.OpenWorldScene => "Загружаем свободный мир…",
                GameSession.TrackScene => GameSession.IsTutorial ? "Загружаем обучение…" : "Загружаем свалку…",
                GameSession.MenuScene => "Загружаем меню…",
                _ => "Загружаем игру…"
            };
        }

        internal static void Load(string scene)
        {
            Show(scene);
            if (screen.localLoad == scene) return;
            screen.localLoad = scene;
            screen.StartCoroutine(screen.LoadAfterFrame(scene, screen.revision));
        }

        IEnumerator LoadAfterFrame(string scene, int request)
        {
            yield return null;
            yield return null;
            if (request != revision) yield break;
            try
            {
                if (!Application.CanStreamedLevelBeLoaded(scene) || SceneManager.LoadSceneAsync(scene) == null)
                    LoadFailed(scene);
            }
            catch (System.Exception error)
            {
                Debug.LogException(error);
                LoadFailed(scene);
            }
        }

        static void LoadFailed(string scene)
        {
            string message = $"Не удалось открыть сцену {scene}. Проверьте состав сборки.";
            Debug.LogError(message);
            Hide(scene);
            if (scene != GameSession.MenuScene && Application.CanStreamedLevelBeLoaded(GameSession.MenuScene))
                GameSession.ReturnToMenu(message);
        }

        internal static SceneEventProgressStatus LoadNetwork(NetworkSceneManager scenes, string scene)
        {
            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Hide(scene);
                return SceneEventProgressStatus.InvalidSceneName;
            }
            bool alreadyLoading = screen != null && screen.destination == scene;
            Show(scene);
            SceneEventProgressStatus status;
            try { status = scenes.LoadScene(scene, LoadSceneMode.Single); }
            catch
            {
                if (!alreadyLoading) Hide(scene);
                throw;
            }
            if (status != SceneEventProgressStatus.Started && !alreadyLoading) Hide(scene);
            return status;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single || screen == null) return;
            if (string.IsNullOrEmpty(screen.destination)) Show(scene.name);
            if (screen.destination != scene.name) return;
            screen.localLoad = null;
            // Мир снимает окно после генерации и первого кадра. Гонка продолжает своим экраном подготовки.
            if (scene.name != GameSession.OpenWorldScene)
                screen.StartCoroutine(screen.RevealAfterFrame(scene.name, screen.revision));
        }

        IEnumerator RevealAfterFrame(string scene, int request)
        {
            yield return null;
            yield return null;
            if (request == revision) Hide(scene);
        }

        internal static void Hide(string scene)
        {
            if (screen == null || screen.destination != scene) return;
            screen.gameObject.SetActive(false);
            Destroy(screen.gameObject);
            screen = null;
        }
    }
}
