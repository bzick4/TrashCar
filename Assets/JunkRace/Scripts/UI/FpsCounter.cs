using UnityEngine;

namespace JunkRace
{
    /// <summary>Тестовый FPS в левом верхнем углу. UiPainter, не OnGUI (Linear).</summary>
    public class FpsCounter : MonoBehaviour
    {
        UiPainter paint;
        UiPainter.Style style;
        float smooth = 60f;
        int frames;
        float window;

        void LateUpdate()
        {
            frames++;
            window += Time.unscaledDeltaTime;
            if (window < 0.25f) return;
            float fps = frames / window;
            smooth = Mathf.Lerp(smooth, fps, 0.35f);
            frames = 0;
            window = 0f;

            paint ??= new UiPainter("FPS", 200);
            paint.Begin();
            style = new UiPainter.Style(18, new Color(0.55f, 1f, 0.55f, 0.95f), TextAnchor.UpperLeft, bold: true, wrap: false);
            paint.Label(new Rect(8f, 8f, 160f, 28f), $"{smooth:0} FPS", style);
            paint.End();
        }

        void OnDestroy()
        {
            paint?.Destroy();
            paint = null;
        }
    }
}
