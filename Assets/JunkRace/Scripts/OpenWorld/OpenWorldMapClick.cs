using UnityEngine;
using UnityEngine.EventSystems;

namespace JunkRace
{
    sealed class OpenWorldMapClick : MonoBehaviour, IPointerClickHandler
    {
        public OpenWorldMap Map { get; set; }
        public void OnPointerClick(PointerEventData eventData) => Map.OnPointerClick(eventData);
    }
}
