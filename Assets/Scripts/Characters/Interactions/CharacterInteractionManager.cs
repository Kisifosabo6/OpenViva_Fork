using System;
using System.Collections.Generic;
using UnityEngine;
using Viva.Dolls;

namespace Viva.Characters.Interactions
{
    /// <summary>
    /// Central coordinator for all character interactions (physical and non-physical).
    /// Runs at execution order 150 so LateUpdate IK and hand-surface blending apply cleanly
    /// after Animator and DesktopHandDriver (order 100).
    /// </summary>
    [DefaultExecutionOrder(150)]
    public class CharacterInteractionManager : MonoBehaviour
    {
        [Header("Core References")]
        [SerializeField] private CharacterAI characterAI;
        [SerializeField] private Animator animator;
        [SerializeField] private CharacterPhysicalReaction physicalReaction;
        [SerializeField] private DollInstance dollInstance;
        [SerializeField] private CharacterVoiceController voiceController;

        [Header("Auto-Setup")]
        [Tooltip("Automatically add HeadpatInteraction if no HeadpatInteraction is present.")]
        [SerializeField] private bool autoAddHeadpat = true;

        private readonly List<CharacterInteraction> interactions = new List<CharacterInteraction>();
        private readonly Dictionary<string, CharacterInteraction> interactionById =
            new Dictionary<string, CharacterInteraction>(StringComparer.OrdinalIgnoreCase);

        public CharacterAI CharacterAI => characterAI;
        public Animator Animator => animator;
        public CharacterPhysicalReaction PhysicalReaction => physicalReaction;
        public DollInstance DollInstance => dollInstance;
        public DollModel DollModel => dollInstance != null ? dollInstance.CurrentModel : null;
        public CharacterVoiceController VoiceController => voiceController;
        public CharacterInteraction ActiveInteraction { get; private set; }

        private void Awake()
        {
            if (characterAI == null) characterAI = GetComponent<CharacterAI>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (physicalReaction == null) physicalReaction = GetComponent<CharacterPhysicalReaction>();
            if (dollInstance == null) dollInstance = GetComponent<DollInstance>() ?? GetComponentInChildren<DollInstance>();
            if (voiceController == null) voiceController = GetComponent<CharacterVoiceController>() ?? gameObject.AddComponent<CharacterVoiceController>();

            if (characterAI == null || !characterAI.isPreviewMode)
            {
                AudioSource source = characterAI != null ? characterAI.voiceSource : null;
                string defaultSet = characterAI != null ? characterAI.voiceSetName : "shinobu";
                voiceController.Initialize(source, animator, defaultSet);
            }

            if (autoAddHeadpat && GetComponent<HeadpatInteraction>() == null)
            {
                gameObject.AddComponent<HeadpatInteraction>();
            }
            if (autoAddHeadpat && GetComponent<FaceProximityInteraction>() == null)
            {
                gameObject.AddComponent<FaceProximityInteraction>();
            }

            RefreshInteractions();
        }

        /// <summary>
        /// Discovers and initializes all CharacterInteraction components on this character.
        /// </summary>
        public void RefreshInteractions()
        {
            interactions.Clear();
            interactionById.Clear();

            GetComponents(interactions);
            foreach (var interaction in interactions)
            {
                if (interaction == null) continue;
                interaction.Initialize(this);
                if (!string.IsNullOrEmpty(interaction.InteractionId))
                {
                    interactionById[interaction.InteractionId] = interaction;
                }
            }
        }

        public T GetInteraction<T>() where T : CharacterInteraction
        {
            foreach (var interaction in interactions)
            {
                if (interaction is T typed)
                {
                    return typed;
                }
            }
            return null;
        }

        public CharacterInteraction GetInteraction(string interactionId)
        {
            if (string.IsNullOrEmpty(interactionId)) return null;
            interactionById.TryGetValue(interactionId, out var interaction);
            return interaction;
        }

        /// <summary>
        /// Triggers an interaction by ID (e.g., from UI commands, gestures, or AI).
        /// </summary>
        public bool TriggerInteraction(string interactionId, object context = null)
        {
            var interaction = GetInteraction(interactionId);
            return interaction != null && interaction.TryTrigger(context);
        }

        /// <summary>
        /// Checks whether an interaction is currently allowed to start.
        /// </summary>
        public bool CanBeginInteraction(CharacterInteraction candidate)
        {
            if (candidate == null || !candidate.InteractionEnabled) return false;

            // Block physical interactions while character is falling, on floor, getting up, or being pulled.
            if (candidate.IsPhysical && physicalReaction != null &&
                physicalReaction.CurrentState != CharacterPhysicalReaction.PhysicalState.Normal)
            {
                return false;
            }

            if (ActiveInteraction != null && ActiveInteraction != candidate)
            {
                if (candidate.Priority <= ActiveInteraction.Priority)
                {
                    return false;
                }
                ActiveInteraction.ForceCancel();
            }

            return true;
        }

        public void NotifyStarted(CharacterInteraction interaction)
        {
            ActiveInteraction = interaction;
        }

        public void NotifyEnded(CharacterInteraction interaction)
        {
            if (ActiveInteraction == interaction)
            {
                ActiveInteraction = null;
            }
        }

        public void CancelAllPhysical()
        {
            foreach (var interaction in interactions)
            {
                if (interaction != null && interaction.IsPhysical && interaction.IsActive)
                {
                    interaction.ForceCancel();
                }
            }
        }

        private void FixedUpdate()
        {
            // Cancel physical interactions immediately if character loses normal posture.
            if (ActiveInteraction != null && ActiveInteraction.IsPhysical && physicalReaction != null &&
                physicalReaction.CurrentState != CharacterPhysicalReaction.PhysicalState.Normal)
            {
                ActiveInteraction.ForceCancel();
            }

            float dt = Time.fixedDeltaTime;
            for (int i = 0; i < interactions.Count; i++)
            {
                var interaction = interactions[i];
                if (interaction != null && interaction.InteractionEnabled)
                {
                    interaction.OnFixedUpdate(dt);
                }
            }
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < interactions.Count; i++)
            {
                var interaction = interactions[i];
                if (interaction != null && interaction.InteractionEnabled)
                {
                    interaction.OnLateUpdate(dt);
                }
            }
        }

        public void HandleZoneEnter(CharacterInteractionZone zone, Collider other)
        {
            for (int i = 0; i < interactions.Count; i++)
            {
                var interaction = interactions[i];
                if (interaction != null && interaction.InteractionEnabled)
                {
                    interaction.OnZoneEnter(zone, other);
                }
            }
        }

        public void HandleZoneStay(CharacterInteractionZone zone, Collider other)
        {
            for (int i = 0; i < interactions.Count; i++)
            {
                var interaction = interactions[i];
                if (interaction != null && interaction.InteractionEnabled)
                {
                    interaction.OnZoneStay(zone, other);
                }
            }
        }

        public void HandleZoneExit(CharacterInteractionZone zone, Collider other)
        {
            for (int i = 0; i < interactions.Count; i++)
            {
                var interaction = interactions[i];
                if (interaction != null && interaction.InteractionEnabled)
                {
                    interaction.OnZoneExit(zone, other);
                }
            }
        }
    }
}
