using System.Collections.Generic;
using UnityEngine;
using Viva.Interaction;

namespace Viva.Minigames.BalloonShooting
{
    /// <summary>
    /// Physical arrow projectile that aligns with its flight velocity, pops balloons,
    /// sticks into solid surfaces on impact, and can be grabbed via IItemInteractable.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class ArrowProjectile : MonoBehaviour, IItemInteractable
    {
        public static readonly HashSet<ArrowProjectile> ActiveArrows = new();

        [Header("Flight & Impact")]
        [SerializeField] private float returnOrDestroyAfterHit = 1f;
        [SerializeField] private float maxFlightLifetime = 3f;
        [SerializeField] private float minVelocityToStick = 2f;

        [Header("Hold Offset")]
        [SerializeField] private Vector3 holdLocalPosition = Vector3.zero;
        [SerializeField] private Vector3 holdLocalEuler = Vector3.zero;

        [Header("Audio")]
        [SerializeField] private AudioClip pickupClip;
        [SerializeField] private AudioClip whooshClip;
        [SerializeField] private AudioClip struckClip;
        [SerializeField] private float pickupVolume = 0.7f;
        [SerializeField] private float whooshVolume = 0.75f;
        [SerializeField] private float struckVolume = 0.85f;

        public InteractionType CurrentType { get; private set; } = InteractionType.Grab;
        public bool IsHeld { get; private set; }
        public HandSide HeldHand { get; private set; } = HandSide.Any;
        public Transform HeldHandTransform { get; private set; }
        public bool CanBePickedUp { get; set; } = true;
        public bool IsInFlight => _inFlight;

        private Rigidbody _rb;
        private Collider[] _colliders;
        private Outline _outline;
        private AudioSource _audioSource;
        private PlayerInteractionHandler _holdingInteractor;
        private bool _inFlight;
        private bool _hasHit;
        private bool _isNocked;

        private Transform _homeParent;
        private Vector3 _homeLocalPos;
        private Quaternion _homeLocalRot;
        private Vector3 _homeLocalScale = Vector3.one;
        private bool _hasHomePose;
        private bool _destroyOnExpire;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _colliders = GetComponentsInChildren<Collider>(true);
            _outline = GetComponent<Outline>();

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _audioSource.loop = false;
            _audioSource.spatialBlend = 1f;

            if (transform.parent != null)
            {
                _homeParent = transform.parent;
                _homeLocalPos = transform.localPosition;
                _homeLocalRot = transform.localRotation;
                _homeLocalScale = transform.localScale;
                _hasHomePose = true;

                // Rest cleanly in place on the table until grabbed
                if (_rb != null)
                {
                    _rb.isKinematic = true;
                    _rb.useGravity = false;
                }
            }
        }

        private void OnEnable()
        {
            ActiveArrows.Add(this);
        }

        private void OnDisable()
        {
            ActiveArrows.Remove(this);
        }

        public bool ExecuteAction(GameObject interactor, HandSide hand, Transform handTransform)
        {
            if (CurrentType == InteractionType.Grab)
            {
                if (!CanBePickedUp) return false;

                CancelInvoke(nameof(HandleLifetimeExpired));
                _inFlight = false;
                _hasHit = false;

                transform.SetParent(handTransform);
                transform.SetLocalPositionAndRotation(holdLocalPosition, Quaternion.Euler(holdLocalEuler));

                if (_rb != null)
                {
                    _rb.isKinematic = true;
                    _rb.useGravity = false;
                    _rb.detectCollisions = false;
                }

                SetCollidersEnabled(false);
                SetInteractableLayer(false);
                if (_outline != null) _outline.enabled = false;

                IsHeld = true;
                HeldHand = hand;
                HeldHandTransform = handTransform;
                _holdingInteractor = interactor != null ? interactor.GetComponentInParent<PlayerInteractionHandler>() : null;
                CurrentType = InteractionType.Use;

                if (pickupClip != null) AudioSource.PlayClipAtPoint(pickupClip, transform.position, pickupVolume);

                return true;
            }

            return false;
        }

        public void OnDropped(HandSide hand)
        {
            IsHeld = false;
            HeldHand = HandSide.Any;
            HeldHandTransform = null;
            _holdingInteractor = null;

            transform.SetParent(null);

            if (!_isNocked)
            {
                if (_rb != null)
                {
                    _rb.isKinematic = false;
                    _rb.useGravity = true;
                    _rb.detectCollisions = true;
                }

                SetCollidersEnabled(true);
            }
            SetInteractableLayer(true);
            CurrentType = InteractionType.Grab;
        }

        /// <summary>
        /// Re-attaches a held arrow back to its hand transform (e.g. when disarmed from the bow nock).
        /// </summary>
        public void AttachToHandTransform(Transform handTransform)
        {
            if (handTransform == null) return;
            transform.SetParent(handTransform);
            transform.SetLocalPositionAndRotation(holdLocalPosition, Quaternion.Euler(holdLocalEuler));
        }

        /// <summary>
        /// Clears hand ownership when an arrow is fired directly from the player's hand.
        /// </summary>
        public void ForceReleaseFromHand()
        {
            if (IsHeld && _holdingInteractor != null)
            {
                _holdingInteractor.ReleaseObject(HeldHand);
            }

            IsHeld = false;
            HeldHand = HandSide.Any;
            HeldHandTransform = null;
            _holdingInteractor = null;
            CurrentType = InteractionType.Grab;
        }

        /// <summary>
        /// Prepares the arrow while nocked on the bow (disables physics and collider interference).
        /// </summary>
        public void SetNockedState(bool nocked, bool allowGrabWhileNocked = false)
        {
            _isNocked = nocked;
            _inFlight = false;
            _hasHit = false;

            bool keepHeldKinematic = !nocked && IsHeld;
            if (_rb != null)
            {
                bool kinematic = nocked || keepHeldKinematic;
                _rb.isKinematic = kinematic;
                _rb.useGravity = !kinematic;
                _rb.detectCollisions = !kinematic;
                if (!kinematic)
                {
                    _rb.linearVelocity = Vector3.zero;
                    _rb.angularVelocity = Vector3.zero;
                }
            }

            CanBePickedUp = !nocked || allowGrabWhileNocked;
            SetCollidersEnabled(!nocked && !IsHeld);
        }

        /// <summary>
        /// Marks this arrow as dynamically spawned so it destroys instead of returning to a table slot.
        /// </summary>
        public void MarkAsSpawned()
        {
            _destroyOnExpire = true;
            _hasHomePose = false;
        }

        /// <summary>
        /// Launches the arrow with the given world velocity.
        /// </summary>
        public void Launch(Vector3 worldVelocity, Collider[] ignoreColliders = null)
        {
            CancelInvoke(nameof(HandleLifetimeExpired));
            ForceReleaseFromHand();

            transform.SetParent(null, true);
            SetNockedState(false);
            SetInteractableLayer(false);

            if (ignoreColliders != null && _colliders != null)
            {
                foreach (var aCol in _colliders)
                {
                    if (aCol == null) continue;
                    foreach (var bCol in ignoreColliders)
                    {
                        if (bCol != null) Physics.IgnoreCollision(aCol, bCol, true);
                    }
                }
            }

            _inFlight = true;
            _hasHit = false;

            if (worldVelocity.sqrMagnitude > 0.001f)
            {
                transform.rotation = Quaternion.LookRotation(worldVelocity.normalized, Vector3.up);
            }

            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.linearVelocity = worldVelocity;
            _rb.angularVelocity = Vector3.zero;

            if (_audioSource != null && whooshClip != null)
            {
                _audioSource.clip = whooshClip;
                _audioSource.volume = whooshVolume;
                _audioSource.Play();
            }

            Invoke(nameof(HandleLifetimeExpired), maxFlightLifetime);
        }

        private void FixedUpdate()
        {
            if (!_inFlight || _hasHit || _rb == null || _rb.isKinematic) return;

            if (_rb.linearVelocity.sqrMagnitude > 0.5f)
            {
                transform.rotation = Quaternion.LookRotation(_rb.linearVelocity.normalized, Vector3.up);
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!_inFlight || _hasHit) return;

            if (collision.collider.GetComponentInParent<BowController>() != null ||
                collision.collider.GetComponentInParent<PlayerInteractionHandler>() != null ||
                collision.collider.GetComponentInParent<Player>() != null)
            {
                return;
            }

            var balloon = collision.collider.GetComponentInParent<BalloonTarget>();
            if (balloon != null)
            {
                Vector3 hitPoint = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
                balloon.Pop(hitPoint);
                // Keep flying through popped balloons!
                return;
            }

            if (collision.relativeVelocity.magnitude < minVelocityToStick) return;

            StickIntoSurface(collision);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!_inFlight || _hasHit) return;

            var balloon = other.GetComponentInParent<BalloonTarget>();
            if (balloon != null)
            {
                balloon.Pop(transform.position);
            }
        }

        private void StickIntoSurface(Collision collision)
        {
            _hasHit = true;
            _inFlight = false;
            CancelInvoke(nameof(HandleLifetimeExpired));

            if (_audioSource != null && _audioSource.isPlaying)
            {
                _audioSource.Stop();
            }

            Vector3 hitPoint = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
            if (struckClip != null) AudioSource.PlayClipAtPoint(struckClip, hitPoint, struckVolume);

            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            _rb.isKinematic = true;
            _rb.useGravity = false;

            if (collision.collider != null && collision.collider.attachedRigidbody == null)
            {
                transform.SetParent(collision.collider.transform, true);
            }

            CanBePickedUp = true;
            SetInteractableLayer(true);

            Invoke(nameof(HandleLifetimeExpired), returnOrDestroyAfterHit);
        }

        private void HandleLifetimeExpired()
        {
            if (IsHeld) return;

            if (_destroyOnExpire || !_hasHomePose)
            {
                Destroy(gameObject);
                return;
            }

            ResetToHomePose();
        }

        /// <summary>
        /// Teleports the arrow back to its initial resting pose on the table for reuse.
        /// </summary>
        public void ResetToHomePose()
        {
            CancelInvoke(nameof(HandleLifetimeExpired));
            _inFlight = false;
            _hasHit = false;
            IsHeld = false;
            HeldHand = HandSide.Any;
            HeldHandTransform = null;
            _holdingInteractor = null;
            CurrentType = InteractionType.Grab;

            transform.SetParent(_homeParent, false);
            transform.localPosition = _homeLocalPos;
            transform.localRotation = _homeLocalRot;
            transform.localScale = _homeLocalScale;

            if (_rb != null)
            {
                _rb.isKinematic = true;
                _rb.useGravity = false;
                _rb.detectCollisions = true;
                _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }

            CanBePickedUp = true;
            SetInteractableLayer(true);
            SetCollidersEnabled(true);
        }

        private void SetInteractableLayer(bool interactable)
        {
            int layer = LayerMask.NameToLayer(interactable ? "Interactable" : "Default");
            if (layer >= 0)
            {
                gameObject.layer = layer;
            }
        }

        private void SetCollidersEnabled(bool enabledState)
        {
            if (_colliders == null) return;
            foreach (var col in _colliders)
            {
                if (col != null) col.enabled = enabledState;
            }
        }
    }
}
