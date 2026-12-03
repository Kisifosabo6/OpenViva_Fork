using UnityEngine;
using Viva.Interaction;

namespace Viva.Dolls
{
    /// <summary>
    /// Dedicated interactable trigger placed inside the wardrobe so grabbing or opening
    /// the outer wardrobe doors does not accidentally open DollWardrobeMenu.
    /// </summary>
    public class WardrobeMenuTrigger : MonoBehaviour, IInteractable
    {
        [SerializeField] private DollWardrobeMenu wardrobeMenu;
        private Collider triggerCollider;

        public bool CanInteract => wardrobeMenu != null && wardrobeMenu.CanInteract;

        private void Awake()
        {
            triggerCollider = GetComponent<Collider>();
        }

        private void Update()
        {
            if (triggerCollider != null)
            {
                triggerCollider.enabled = CanInteract;
            }
        }

        public void Configure(DollWardrobeMenu menu)
        {
            wardrobeMenu = menu;
        }

        public void Interact(GameObject interactor)
        {
            if (wardrobeMenu != null)
            {
                wardrobeMenu.Interact(interactor);
            }
        }
    }
}
