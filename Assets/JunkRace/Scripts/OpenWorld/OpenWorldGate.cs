using UnityEngine;

namespace JunkRace
{
    sealed class OpenWorldGate : MonoBehaviour
    {
        OpenWorldActivities _Activities;
        int _Route;
        int _Gate;

        public void Initialize(OpenWorldActivities activities, int route, int gate)
        {
            _Activities = activities;
            _Route = route;
            _Gate = gate;
        }

        void OnTriggerEnter(Collider other)
        {
            var body = other.attachedRigidbody;
            if (body != null && body.TryGetComponent(out Vehicle vehicle)) _Activities.Enter(_Route, _Gate, vehicle);
        }
    }
}
