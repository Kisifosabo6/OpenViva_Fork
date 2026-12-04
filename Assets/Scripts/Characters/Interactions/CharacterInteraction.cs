using UnityEngine;

namespace Viva.Characters.Interactions
{
    /// <summary>
    /// Base class for modular character interactions (both physical and non-physical).
    /// Subclass this to add new interactions such as Headpat, FacePoke, HandHold, Kiss, Gift, etc.
    /// </summary>
    public abstract class CharacterInteraction : MonoBehaviour
    {
        [Header("Interaction Settings")]
        [SerializeField] private bool interactionEnabled = true;

        /// <summary>
        /// Unique identifier for this interaction (e.g., "Headpat", "FacePoke", "HandHold").
        /// </summary>
        public abstract string InteractionId { get; }

        /// <summary>
        /// Higher priority interactions can interrupt lower priority ones when CanInterruptLowerPriority is true.
        /// </summary>
        public virtual int Priority => 0;

        /// <summary>
        /// Whether this interaction involves physical contact / bone manipulation.
        /// Non-physical interactions (e.g., wave, dialogue, gaze reactions) return false.
        /// </summary>
        public virtual bool IsPhysical => true;

        /// <summary>
        /// Whether this interaction is currently active.
        /// </summary>
        public bool IsActive { get; protected set; }

        /// <summary>
        /// Whether this interaction is enabled.
        /// </summary>
        public bool InteractionEnabled
        {
            get => interactionEnabled;
            set
            {
                interactionEnabled = value;
                if (!interactionEnabled && IsActive)
                {
                    ForceCancel();
                }
            }
        }

        protected CharacterInteractionManager Manager { get; private set; }

        public virtual void Initialize(CharacterInteractionManager manager)
        {
            Manager = manager;
        }

        /// <summary>
        /// Override to add custom preconditions (cooldowns, mood, posture, etc.).
        /// </summary>
        public virtual bool CanStart(object context = null)
        {
            return interactionEnabled && Manager != null && Manager.CanBeginInteraction(this);
        }

        /// <summary>
        /// Programmatic or non-physical trigger entry point (e.g., UI command, AI autonomous trigger, hotkey).
        /// Returns true if the interaction started.
        /// </summary>
        public virtual bool TryTrigger(object context = null)
        {
            return false;
        }

        /// <summary>
        /// Immediately cancels the interaction (e.g., character knocked down, disabled, or interrupted).
        /// </summary>
        public virtual void ForceCancel()
        {
            if (!IsActive) return;
            IsActive = false;
            Manager?.NotifyEnded(this);
        }

        public virtual void OnFixedUpdate(float dt) { }
        public virtual void OnLateUpdate(float dt) { }

        public virtual void OnZoneEnter(CharacterInteractionZone zone, Collider other) { }
        public virtual void OnZoneStay(CharacterInteractionZone zone, Collider other) { }
        public virtual void OnZoneExit(CharacterInteractionZone zone, Collider other) { }

        protected void MarkStarted()
        {
            IsActive = true;
            Manager?.NotifyStarted(this);
        }

        protected void MarkEnded()
        {
            if (!IsActive) return;
            IsActive = false;
            Manager?.NotifyEnded(this);
        }
    }
}
