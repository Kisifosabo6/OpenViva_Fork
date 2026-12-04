using UnityEngine;

namespace Viva.Characters.Interactions
{
    /// <summary>
    /// Lightweight trigger collider forwarder attached to character body parts (head, face, torso, hands, etc.).
    /// Routes physical contact events to CharacterInteractionManager without interfering with ragdoll physics.
    /// </summary>
    public class CharacterInteractionZone : MonoBehaviour
    {
        [SerializeField] private string zoneId = "Default";
        [SerializeField] private CharacterInteractionManager manager;

        public string ZoneId => zoneId;

        public void Configure(string id, CharacterInteractionManager interactionManager)
        {
            zoneId = id;
            manager = interactionManager;
        }

        private void Awake()
        {
            if (manager == null)
            {
                manager = GetComponentInParent<CharacterInteractionManager>();
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            manager?.HandleZoneEnter(this, other);
        }

        private void OnTriggerStay(Collider other)
        {
            manager?.HandleZoneStay(this, other);
        }

        private void OnTriggerExit(Collider other)
        {
            manager?.HandleZoneExit(this, other);
        }
    }
}
