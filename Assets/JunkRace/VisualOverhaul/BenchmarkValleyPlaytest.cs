#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace JunkRace
{
    static class BenchmarkValleyPlaytest
    {
        internal const int Seed = 42072;
        const string MenuPath = "JunkRace/Visual Overhaul/Play Free World - Benchmark Valley";

        [MenuItem(MenuPath, true)]
        static bool CanPlay() => EditorApplication.isPlaying && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == GameSession.MenuScene &&
            (Unity.Netcode.NetworkManager.Singleton == null || !Unity.Netcode.NetworkManager.Singleton.IsListening);

        [MenuItem(MenuPath)]
        static void Play()
        {
            var saves = new LocalOpenWorldSaveStore();
            var world = saves.List().FirstOrDefault(save =>
                save.Seed == Seed && save.GeneratorVersion == IslandLayout.BenchmarkValleyVersion);
            if (world == null)
            {
                world = OpenWorldSave.Create("Эталонная долина");
                world.Seed = Seed;
                world.GeneratorVersion = IslandLayout.BenchmarkValleyVersion;
                world.HasSavedDayHour = true;
                world.DayHour = 9.5f;
                saves.Create(world);
            }
            GameSession.StartOpenWorld(world);
        }
    }
}
#endif
