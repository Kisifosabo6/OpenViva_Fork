using UnityEngine;
using Viva.Interaction;

namespace Viva.Minigames.BalloonShooting
{
    /// <summary>
    /// Secondary grab handle on the bowstring's nock point. Allows a second hand
    /// to pull the string back and release to fire via IItemInteractable.
    /// </summary>
    public class BowStringNockGrab : MonoBehaviour, IItemInteractable
    {
        [SerializeField] private BowController bowController;

        public InteractionType CurrentType { get; private set; } = InteractionType.Grab;

        private Outline _outline;
        private Collider _grabCollider;
        private int _interactableLayer;
        private int _defaultLayer;
        private bool _isHeld;
        private Transform _heldHandTransform;

        private void Awake()
        {
            _outline = GetComponent<Outline>();
            _grabCollider = GetComponent<Collider>();
            _interactableLayer = LayerMask.NameToLayer("Interactable");
            _defaultLayer = LayerMask.NameToLayer("Default");
            if (bowController == null)
            {
                bowController = GetComponentInParent<BowController>();
            }
            UpdateGrabbableState();
        }

        private void UpdateGrabbableState()
        {
            bool canGrabNock = bowController != null && bowController.IsHeld;
            int targetLayer = canGrabNock && _interactableLayer >= 0 ? _interactableLayer : _defaultLayer;
            if (targetLayer >= 0 && gameObject.layer != targetLayer)
            {
                gameObject.layer = targetLayer;
            }
            if (_grabCollider != null)
            {
                _grabCollider.enabled = canGrabNock || _isHeld;
            }
        }

        public bool ExecuteAction(GameObject interactor, HandSide hand, Transform handTransform)
        {
            if (CurrentType == InteractionType.Grab)
            {
                if (bowController == null || !bowController.IsHeld || hand == bowController.HeldHand)
                {
                    return false;
                }

                _isHeld = true;
                _heldHandTransform = handTransform;
                CurrentType = InteractionType.Use;

                if (_outline != null) _outline.enabled = false;
                bowController.BeginHandDraw(hand, handTransform);
                return true;
            }

            return false;
        }

        public void OnDropped(HandSide hand)
        {
            if (!_isHeld) return;

            _isHeld = false;
            _heldHandTransform = null;
            CurrentType = InteractionType.Grab;

            if (bowController != null)
            {
                bowController.ReleaseDraw();
                transform.SetParent(bowController.StringNockParent, false);
                transform.localPosition = Vector3.zero;
                transform.localRotation = Quaternion.identity;
            }
        }

        private void LateUpdate()
        {
            UpdateGrabbableState();
            if (!_isHeld || bowController == null || _heldHandTransform == null) return;
            bowController.UpdateHandDraw(_heldHandTransform.position);
        }
    }
}
