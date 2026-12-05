using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace JunkRace
{
    public partial class MainMenuUi
    {
        RectTransform avatarPanel;
        GameObject avatarStage;
        Ui.UiButton customizeButton;
        CharacterVisual previewCharacter;
        Camera previewCamera;
        RenderTexture previewTexture;
        readonly WardrobeViewModel wardrobe = new();
        readonly System.Collections.Generic.List<System.Action> outfitHighlights = new();

        void BuildAvatarPanel()
        {
            avatarPanel = Ui.Node("Аватар игрока", canvas);
            avatarPanel.anchorMin = new Vector2(mainArea.anchorMin.x, 0.14f);
            avatarPanel.anchorMax = new Vector2(1f, 0.96f);
            avatarPanel.offsetMin = new Vector2(mainHome.x + MainButtonWidth, 0f);
            avatarPanel.offsetMax = Vector2.zero;

            var portrait = Ui.Stretch(Ui.Node("Портрет", avatarPanel), 0f, 0f, 0f, 115f);
            previewTexture = new RenderTexture(384, 512, 24, RenderTextureFormat.ARGB32)
            {
                name = "Портрет игрока", filterMode = FilterMode.Bilinear, useMipMap = false,
            };
            var raw = Ui.Raw("Модель игрока", portrait, previewTexture);
            raw.raycastTarget = false;
            var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = 0.75f;

            customizeButton = Ui.Button(avatarPanel, "Кастомизация", null, Ui.Big, () =>
            {
                if (sliding || screen != Screen.Main || (fx != null && fx.Available && fx.Busy)) return;
                Show(Screen.Wardrobe);
            }, 420f);
            var button = customizeButton.Rect;
            button.anchorMin = button.anchorMax = new Vector2(0.5f, 0f);
            button.anchoredPosition = new Vector2(0f, 55f);
            button.sizeDelta = new Vector2(420f, Ui.Big.Height);

            const int previewLayer = 31;
            avatarStage = new GameObject("Студия аватара");
            avatarStage.transform.SetParent(transform, false);
            avatarStage.transform.position = new Vector3(0f, -1200f, 0f);
            var owner = new GameObject("Игрок в меню").transform;
            owner.SetParent(avatarStage.transform, false);
            owner.localPosition = Vector3.up * 0.85f;
            previewCharacter = CharacterVisual.Attach(owner);
            previewCharacter.enabled = false;
            foreach (var child in owner.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = previewLayer;

            var cameraNode = new GameObject("Камера аватара");
            cameraNode.transform.SetParent(avatarStage.transform, false);
            cameraNode.transform.localPosition = new Vector3(0f, 1.04f, 5.6f);
            cameraNode.transform.rotation = Quaternion.LookRotation(avatarStage.transform.TransformPoint(0f, 1.04f, 0f) - cameraNode.transform.position);
            previewCamera = cameraNode.AddComponent<Camera>();
            previewCamera.enabled = false;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = Color.clear;
            previewCamera.orthographic = true;
            previewCamera.orthographicSize = 1.25f / 1.10f;
            previewCamera.nearClipPlane = 0.1f;
            previewCamera.farClipPlane = 16f;
            previewCamera.allowHDR = false;
            previewCamera.allowMSAA = false;
            previewCamera.cullingMask = 1 << previewLayer;
            previewCamera.targetTexture = previewTexture;
            PreviewLight(new Vector3(-2f, 4f, 3f), new Color(1f, 0.91f, 0.80f), 2.9f, previewLayer);
            PreviewLight(new Vector3(2f, 2.5f, -3f), new Color(0.62f, 0.78f, 1f), 2.2f, previewLayer);
            RenderPipelineManager.endCameraRendering += FinishAvatarFrame;
            wardrobe.Load();
            wardrobe.Changed += OnOutfitChanged;
            RefreshAvatar();
        }

        void PreviewLight(Vector3 position, Color color, float intensity, int layer)
        {
            var node = new GameObject("Свет аватара");
            node.transform.SetParent(avatarStage.transform, false);
            node.transform.localPosition = position;
            var light = node.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 9f;
            light.color = color;
            light.intensity = intensity;
            light.cullingMask = 1 << layer;
        }

        void RefreshAvatar()
        {
            previewCharacter.ApplyOutfit(wardrobe.Outfit);
            previewCamera.enabled = avatarPanel.gameObject.activeInHierarchy;
        }

        void OnOutfitChanged()
        {
            RefreshAvatar();
            foreach (var highlight in outfitHighlights) highlight();
        }

        void FinishAvatarFrame(ScriptableRenderContext context, Camera camera)
        {
            if (camera == previewCamera) previewCamera.enabled = false;
        }

        void DestroyAvatarPanel()
        {
            wardrobe.Changed -= OnOutfitChanged;
            RenderPipelineManager.endCameraRendering -= FinishAvatarFrame;
            if (previewCamera != null) previewCamera.targetTexture = null;
            if (previewTexture != null)
            {
                previewTexture.Release();
                Destroy(previewTexture);
            }
        }

        void BuildWardrobe()
        {
            outfitHighlights.Clear();
            Ui.Header(content, "Кастомизация");
            var scroll = Ui.Scroll(content, 610f, new Color(0.11f, 0.09f, 0.075f, 0.58f));
            var scrollRect = scroll.GetComponentInParent<ScrollRect>();
            AddWardrobeScrollbar(scrollRect);
            for (int i = 0; i < JunkRace.Wardrobe.Items.Length; i++)
            {
                var slot = (JunkRace.Wardrobe.Slot)i;
                var items = JunkRace.Wardrobe.Items[i];
                Ui.Label(scroll, JunkRace.Wardrobe.Labels[i], 32, Ui.Cream, true);
                var grid = Ui.Node(JunkRace.Wardrobe.Labels[i] + " · ячейки", scroll);
                var layout = grid.gameObject.AddComponent<GridLayoutGroup>();
                layout.cellSize = new Vector2(136f, 132f);
                layout.spacing = new Vector2(8f, 8f);
                layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                layout.constraintCount = 4;
                int rows = Mathf.CeilToInt((items.Length + 1) / 4f);
                Ui.Size(grid, -1f, rows * 140f - 8f);
                OutfitTile(grid, slot, 0, "Снять", null);
                for (int j = 0; j < items.Length; j++)
                    OutfitTile(grid, slot, j + 1, items[j].Name, JunkRace.Wardrobe.Icon(items[j]));
                Ui.Space(scroll, 14f);
            }
            foreach (var highlight in outfitHighlights) highlight();
            Ui.Button(content, "Назад", "back", Ui.Big, () =>
            {
                if (sliding || screen != Screen.Wardrobe) return;
                wardrobe.Save();
                Show(Screen.Main);
            });
        }

        void OutfitTile(RectTransform grid, JunkRace.Wardrobe.Slot slot, int option, string name, Texture icon)
        {
            bool locked = wardrobe.IsLocked(slot, option);
            var tile = Ui.Node(name, grid);
            var background = tile.gameObject.AddComponent<Image>();
            var button = tile.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            button.interactable = !locked;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => wardrobe.Select(slot, option));
            if (icon != null)
            {
                var image = Ui.Raw("Предмет", tile, icon);
                Ui.Stretch(image.rectTransform, 18f, 3f, 18f, 30f);
                image.raycastTarget = false;
                image.color = locked ? new Color(0.65f, 0.65f, 0.65f, 0.48f) : Color.white;
            }
            var label = Ui.Label(tile, name, option == 0 ? 24 : 17, Ui.Cream, option == 0,
                TextAnchor.MiddleCenter, wrap: true);
            Ui.FitButtonText(label, option == 0 ? 24f : 17f);
            Ui.Stretch(label.rectTransform, 3f, option == 0 ? 3f : 93f, 3f, 2f);
            if (locked)
            {
                var stamp = Ui.Image("Замок", tile, Ui.Sprite(Ui.Icon("lock")), Color.white);
                stamp.rectTransform.anchorMin = stamp.rectTransform.anchorMax = new Vector2(1f, 1f);
                stamp.rectTransform.anchoredPosition = new Vector2(-19f, -19f);
                stamp.rectTransform.sizeDelta = Vector2.one * 28f;
                stamp.raycastTarget = false;
            }
            outfitHighlights.Add(() => background.color = wardrobe.IsSelected(slot, option)
                ? new Color(0.60f, 0.31f, 0.09f) : locked ? new Color(0.17f, 0.15f, 0.14f) : new Color(0.32f, 0.26f, 0.21f));
        }

        static void AddWardrobeScrollbar(ScrollRect scroll)
        {
            scroll.viewport.offsetMax -= new Vector2(18f, 0f);
            var track = Ui.Image("Полоса прокрутки", scroll.transform, null, new Color(0.24f, 0.20f, 0.17f));
            track.rectTransform.anchorMin = new Vector2(1f, 0f);
            track.rectTransform.anchorMax = Vector2.one;
            track.rectTransform.offsetMin = new Vector2(-20f, 8f);
            track.rectTransform.offsetMax = new Vector2(-7f, -8f);
            var slider = track.gameObject.AddComponent<Scrollbar>();
            var slidingArea = Ui.Stretch(Ui.Node("Дорожка", track.rectTransform), 2f, 2f, 2f, 2f);
            var handle = Ui.Image("Ползунок", slidingArea, null, Ui.Accent);
            Ui.Stretch(handle.rectTransform);
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = slider;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        }
    }
}
