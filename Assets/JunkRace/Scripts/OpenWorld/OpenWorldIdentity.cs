using System;
using UnityEngine;

namespace JunkRace
{
    /// <summary>Постоянный ключ экземпляра для сохранений открытого мира.</summary>
    public sealed class OpenWorldIdentity : MonoBehaviour
    {
        public string Id { get; private set; }
        public bool InStorage { get; internal set; }

        public static bool IsStored(Part part) =>
            part.TryGetComponent<OpenWorldIdentity>(out var identity) && identity.InStorage;

        public static string LocalPlayerId
        {
            get
            {
                const string key = "jr_open_world_player_id";
                string id = PlayerPrefs.GetString(key);
                if (Guid.TryParseExact(id, "N", out _)) return id;
                id = Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString(key, id);
                PlayerPrefs.Save();
                return id;
            }
        }

        public static string PlacementId(OpenWorldSave world, string placementKey) =>
            $"{world.WorldId}/{world.GeneratorVersion}/{placementKey}";

        public static OpenWorldIdentity Assign(GameObject target, string id)
        {
            if (!target.TryGetComponent(out OpenWorldIdentity identity))
                identity = target.AddComponent<OpenWorldIdentity>();
            if (!string.IsNullOrEmpty(identity.Id) && identity.Id != id)
                throw new InvalidOperationException("The object already has a persistent ID.");
            identity.Id = id;
            return identity;
        }

        /// <summary>Назначить ключ клону (пополнение склада): перезаписывает унаследованный ID.</summary>
        public static OpenWorldIdentity Reassign(GameObject target, string id)
        {
            if (!target.TryGetComponent(out OpenWorldIdentity identity))
                identity = target.AddComponent<OpenWorldIdentity>();
            identity.Id = id;
            identity.InStorage = false;
            return identity;
        }
    }
}
