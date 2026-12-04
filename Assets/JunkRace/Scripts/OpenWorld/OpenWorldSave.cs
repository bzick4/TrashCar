using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace JunkRace
{
    [Serializable]
    public sealed class OpenWorldMountSave
    {
        public string PartId;
        public string OwnerId;
        public string SlotName;
    }

    [Serializable]
    public sealed class OpenWorldVehicleSave
    {
        public string FrameId;
        public string BodyId;
        public Vector3 Position;
        public Quaternion Rotation;
        public List<OpenWorldMountSave> Mounts = new();
    }

    [Serializable]
    public sealed class OpenWorldPlayerSave
    {
        public string Id;
        public Vector3 Position;
    }

    [Serializable]
    public sealed class OpenWorldSave
    {
        public const int CurrentFormat = 1;
        public const int CurrentGeneratorVersion = IslandLayout.Version;

        public string WorldId;
        public string Name;
        public int Seed;
        public int GeneratorVersion;
        public int FormatVersion;
        public List<OpenWorldVehicleSave> Vehicles = new();
        public string TowVehicleId;
        public List<string> StoredParts = new();
        public List<string> TrailerCargo = new();
        /// <summary>Счётчик пополнений базового запаса — для стабильных ID клонов.</summary>
        public int RestockSerial;
        public bool HasTrailerPose;
        public Vector3 TrailerPosition;
        public Quaternion TrailerRotation;
        public float TrainDistance;
        public bool HasSavedDayHour;
        public float DayHour;
        public List<int> DiscoveredCells = new();
        public List<OpenWorldMapMarker> MapMarkers = new();
        public List<OpenWorldResult> Results = new();
        public List<OpenWorldPlayerSave> Players = new();

        public OpenWorldPlayerSave Player(string id) => Players?.Find(p => p != null && p.Id == id);

        public void RememberPlayer(string id, Vector3 position)
        {
            Players ??= new List<OpenWorldPlayerSave>();
            var saved = Player(id);
            if (saved == null) Players.Add(new OpenWorldPlayerSave { Id = id, Position = position });
            else saved.Position = position;
        }

        public static OpenWorldSave Create(string name) => new OpenWorldSave
        {
            WorldId = Guid.NewGuid().ToString("N"),
            Name = name,
            Seed = new System.Random().Next(),
            GeneratorVersion = CurrentGeneratorVersion,
            FormatVersion = CurrentFormat,
        };
    }

    public interface IOpenWorldSaveStore
    {
        IReadOnlyList<OpenWorldSave> List();
        void Create(OpenWorldSave world);
        void Save(OpenWorldSave world);
        void Delete(string worldId);
    }

    sealed class LocalOpenWorldSaveStore : IOpenWorldSaveStore
    {
        static string Folder => Path.Combine(Application.persistentDataPath, "open-worlds");

        /// <summary>Зеркало в localStorage: спасает миры, если браузер снёс IndexedDB.</summary>
        const string BrowserPrefix = "open-worlds.";

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int JunkStorageSet(string key, string value);
        [DllImport("__Internal")] static extern int JunkStorageRemove(string key);
        [DllImport("__Internal")] static extern IntPtr JunkStorageGet(string key);
        [DllImport("__Internal")] static extern IntPtr JunkStorageList(string prefix);
#endif

        /// <summary>Сохранить копию мира в localStorage (веб). На других платформах — пустышка.</summary>
        static void MirrorToBrowser(string worldId, string json)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try { JunkStorageSet(BrowserPrefix + worldId, json); }
            catch (Exception e) { Debug.LogWarning("Сохранение мира не попало в localStorage: " + e.Message); }
#endif
        }

        /// <summary>
        /// Вернуть миры из localStorage, которых нет на диске. Так мир переживает
        /// очистку данных сайта: файл пересоздаётся из зеркала.
        /// </summary>
        static void RestoreFromBrowser(List<OpenWorldSave> worlds)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (worlds.Count > 0) return;   // диск цел — зеркало не нужно
            try
            {
                IntPtr p = JunkStorageList(BrowserPrefix);
                if (p == IntPtr.Zero) return;
                string list = Marshal.PtrToStringUTF8(p) ?? "";
                Marshal.FreeHGlobal(p);
                foreach (string id in list.Split('\n'))
                {
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    IntPtr v = JunkStorageGet(BrowserPrefix + id.Trim());
                    if (v == IntPtr.Zero) continue;
                    string json = Marshal.PtrToStringUTF8(v);
                    Marshal.FreeHGlobal(v);
                    if (string.IsNullOrEmpty(json)) continue;
                    var world = JsonUtility.FromJson<OpenWorldSave>(json);
                    if (world == null || world.WorldId != id.Trim()) continue;
                    worlds.Add(world);
                    try { Write(world, overwrite: true); } catch { }   // вернуть на диск
                }
            }
            catch (Exception e) { Debug.LogWarning("Не удалось восстановить миры из localStorage: " + e.Message); }
#endif
        }

        public IReadOnlyList<OpenWorldSave> List()
        {
            var worlds = new List<OpenWorldSave>();
            var files = Directory.Exists(Folder) ? Directory.EnumerateFiles(Folder, "*.json") : Array.Empty<string>();
            foreach (string file in files)
            {
                try
                {
                    var world = JsonUtility.FromJson<OpenWorldSave>(File.ReadAllText(file));
                    if (world != null && world.FormatVersion == OpenWorldSave.CurrentFormat
                        && world.WorldId == Path.GetFileNameWithoutExtension(file)
                        && Guid.TryParseExact(world.WorldId, "N", out _)
                        && !string.IsNullOrWhiteSpace(world.Name))
                        worlds.Add(world);
                }
                catch (ArgumentException)
                {
                    Debug.LogWarning($"Не удалось прочитать сохранение мира: {Path.GetFileName(file)}");
                }
            }

            RestoreFromBrowser(worlds);
            worlds.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
            return worlds;
        }

        public void Create(OpenWorldSave world) => Write(world, overwrite: false);
        public void Save(OpenWorldSave world) => Write(world, overwrite: true);

        public void Delete(string worldId)
        {
            if (!Guid.TryParseExact(worldId, "N", out _))
                throw new ArgumentException("Invalid world ID.", nameof(worldId));

            string destination = Path.Combine(Folder, worldId + ".json");
#if UNITY_WEBGL && !UNITY_EDITOR
            // Убираем зеркало до основного файла, иначе список может восстановить мир.
            if (JunkStorageRemove(BrowserPrefix + worldId) == 0)
                throw new IOException("Could not delete the browser backup.");
#endif
            File.Delete(destination + ".bak");
            File.Delete(destination);
        }

        static void Write(OpenWorldSave world, bool overwrite)
        {
            Directory.CreateDirectory(Folder);
            string json = JsonUtility.ToJson(world, true);
            string destination = Path.Combine(Folder, world.WorldId + ".json");
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                    writer.Write(json);
                if (overwrite && File.Exists(destination))
                    File.Replace(temporary, destination, destination + ".bak");
                else
                    File.Move(temporary, destination);
                MirrorToBrowser(world.WorldId, json);   // зеркало на случай сброса IndexedDB
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
