using UnityEngine;

namespace JunkRace
{
    static class SettingsViewModel
    {
        internal static string RenderScaleLabel
        {
            get
            {
                int scale = QualitySetup.ScaleIndex;
                return scale == 0
                    ? $"Чёткость: Авто ({Mathf.RoundToInt(QualitySetup.EffectiveScale * 100f)}%)"
                    : $"Чёткость: {QualitySetup.ScaleNames[scale]}";
            }
        }

        internal static string FrameLimitLabel => $"Лимит кадров: {QualitySetup.FpsNames[QualitySetup.FpsIndex]}";
        internal static void CycleScale() => QualitySetup.ScaleIndex = (QualitySetup.ScaleIndex + 1) % QualitySetup.ScaleNames.Length;
        internal static void CycleFrameLimit() => QualitySetup.FpsIndex = (QualitySetup.FpsIndex + 1) % QualitySetup.FpsNames.Length;
        internal static string VolumeLabel(GameAudio.Channel channel, float value) =>
            $"{GameAudio.Names[(int)channel]}: {Mathf.RoundToInt(value * 100f)}%";

        internal static float TouchSlider => Mathf.InverseLerp(
            TouchControls.MinLookSensitivity, TouchControls.MaxLookSensitivity, TouchControls.LookSensitivity);
        internal static string TouchLabel => $"Сенсор · чувствительность обзора: {Mathf.RoundToInt(TouchControls.LookSensitivity * 100f)}%";
        internal static void SetTouchSlider(float normalized) => TouchControls.SetLookSensitivity(
            Mathf.Lerp(TouchControls.MinLookSensitivity, TouchControls.MaxLookSensitivity, normalized));
    }
}
