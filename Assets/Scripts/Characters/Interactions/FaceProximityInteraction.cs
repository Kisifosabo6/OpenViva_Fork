using UnityEngine;

namespace Viva.Characters.Interactions
{
    /// <summary>
    /// Reacts to player hands approaching the character's head before physical contact,
    /// ported from openviva021's ProximityBehavior.
    /// </summary>
    public class FaceProximityInteraction : CharacterInteraction
    {
        [Header("Proximity Detection")]
        [SerializeField] private float proximityRadius = 0.5f;
        [SerializeField] private float minLocalForwardZ = -0.2f;
        [SerializeField] private float slowTriggerDelay = 0.5f;
        [SerializeField] private float exitHangDuration = 0.6f;
        [SerializeField] private float fastApproachMinSpeed = 0.75f;
        [SerializeField] private float fastSurpriseCooldown = 2.0f;

        private Transform headBone;
        private HeadpatInteraction headpatInteraction;
        private HandGrabSystem[] cachedHands;
        private float nextHandRefreshTime;

        private HandGrabSystem trackedHand;
        private Vector3 lastHandWorldPos;
        private float lastHeadDist;
        private float proximityStartTimer;
        private float proximityHangTimer;
        private float lastSurpriseTime = -Mathf.Infinity;
        private string activeProxState;

        public override string InteractionId => "FaceProximity";
        public override int Priority => 5;
        public override bool IsPhysical => false;

        public override void Initialize(CharacterInteractionManager manager)
        {
            base.Initialize(manager);
            CacheReferences();
        }

        private void CacheReferences()
        {
            if (Manager == null) return;
            headpatInteraction = Manager.GetInteraction<HeadpatInteraction>();

            var anim = Manager.Animator;
            if (anim != null && anim.isHuman && headBone == null)
            {
                headBone = anim.GetBoneTransform(HumanBodyBones.Head);
            }
            if (headBone == null && Manager.PhysicalReaction != null)
            {
                headBone = Manager.PhysicalReaction.headBone;
            }
            if (headBone == null && Manager.CharacterAI != null)
            {
                headBone = Manager.CharacterAI.headBone;
            }
        }

        public override void ForceCancel()
        {
            EndProximity(false);
            base.ForceCancel();
        }

        public override void OnFixedUpdate(float dt)
        {
            if (headBone == null || headpatInteraction == null)
            {
                CacheReferences();
            }
            if (headBone == null || Manager == null) return;

            // Never run while headpatting, knocked down, or another higher-priority interaction is active
            if ((headpatInteraction != null && headpatInteraction.IsActive) ||
                (Manager.ActiveInteraction != null && Manager.ActiveInteraction != this) ||
                (Manager.PhysicalReaction != null && Manager.PhysicalReaction.CurrentState != CharacterPhysicalReaction.PhysicalState.Normal))
            {
                EndProximity(false);
                return;
            }

            // Tired characters stay indifferent to slow/idle hand proximity
            bool isTired = headpatInteraction != null && headpatInteraction.IsTired;

            RefreshHandsIfNeeded();
            HandGrabSystem nearestHand = FindNearestEligibleHand(out Vector3 handPos, out float headDist);

            if (nearestHand == null)
            {
                if (IsActive)
                {
                    proximityHangTimer -= dt;
                    if (proximityHangTimer <= 0f)
                    {
                        EndProximity(true);
                    }
                }
                else
                {
                    proximityStartTimer = 0f;
                    trackedHand = null;
                }
                return;
            }

            Vector3 charHeadLocal = Manager.transform.InverseTransformPoint(headBone.position);
            Vector3 charHandLocal = Manager.transform.InverseTransformPoint(handPos);
            float localForwardOffset = charHandLocal.z - charHeadLocal.z;

            if (headDist < proximityRadius && localForwardOffset > minLocalForwardZ)
            {
                if (trackedHand != nearestHand)
                {
                    trackedHand = nearestHand;
                    lastHandWorldPos = handPos;
                    lastHeadDist = headDist;
                }

                float handSpeed = dt > 0.0001f ? Vector3.Distance(handPos, lastHandWorldPos) / dt : 0f;
                bool movingTowardHead = headDist < lastHeadDist - 0.001f;

                if (movingTowardHead && handSpeed > fastApproachMinSpeed && Time.time - lastSurpriseTime >= fastSurpriseCooldown)
                {
                    StartFastSurprise();
                }
                else if (!IsActive && !isTired)
                {
                    proximityStartTimer += dt;
                    if (proximityStartTimer >= slowTriggerDelay)
                    {
                        StartSlowProximity();
                    }
                }

                proximityHangTimer = exitHangDuration;
                lastHeadDist = headDist;
                lastHandWorldPos = handPos;
            }
            else if (IsActive)
            {
                proximityHangTimer -= dt;
                if (proximityHangTimer <= 0f)
                {
                    EndProximity(true);
                }
            }
            else
            {
                proximityStartTimer = 0f;
            }
        }

        private void RefreshHandsIfNeeded()
        {
            if (cachedHands == null || Time.time >= nextHandRefreshTime)
            {
                cachedHands = FindObjectsByType<HandGrabSystem>(FindObjectsSortMode.None);
                nextHandRefreshTime = Time.time + 2.0f;
            }
        }

        private HandGrabSystem FindNearestEligibleHand(out Vector3 bestPos, out float bestDist)
        {
            bestPos = Vector3.zero;
            bestDist = float.MaxValue;
            HandGrabSystem best = null;

            if (cachedHands == null) return null;

            Vector3 headPos = headBone.position;
            foreach (var hand in cachedHands)
            {
                if (hand == null || !hand.isActiveAndEnabled) continue;
                if (hand.IsHolding || hand.IsInCharacterInteraction) continue;

                Transform target = hand.EffectiveTargetBone != null ? hand.EffectiveTargetBone : hand.transform;
                float d = Vector3.Distance(headPos, target.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestPos = target.position;
                    best = hand;
                }
            }
            return best;
        }

        private void StartFastSurprise()
        {
            lastSurpriseTime = Time.time;
            proximityStartTimer = 0f;

            bool isAngry = headpatInteraction != null &&
                           headpatInteraction.MoodStatus == HeadpatInteraction.CharacterMoodStatus.Angry;
            string state = isAngry ? "stand_face_prox_angry_surprise" : "stand_face_prox_happy_surprise";
            string torsoState = isAngry ? "stand_angry_loop" : "stand_happy_loop";

            CrossFade3Layer(state, torsoState, state, 0.2f);
            activeProxState = state;
            MarkStarted();
        }

        private void StartSlowProximity()
        {
            proximityStartTimer = 0f;

            bool isAngry = headpatInteraction != null &&
                           headpatInteraction.MoodStatus == HeadpatInteraction.CharacterMoodStatus.Angry;
            string state = isAngry ? "stand_face_prox_angry_loop" : "stand_face_prox_happy_loop";
            string torsoState = isAngry ? "stand_angry_loop" : "stand_happy_loop";

            CrossFade3Layer(state, torsoState, state, 0.25f);
            activeProxState = state;
            MarkStarted();
        }

        private void EndProximity(bool returnToIdle)
        {
            bool wasActive = IsActive;
            proximityStartTimer = 0f;
            trackedHand = null;
            activeProxState = null;

            if (wasActive)
            {
                MarkEnded();
                if (returnToIdle)
                {
                    if (headpatInteraction != null)
                    {
                        headpatInteraction.ReturnCharacterToIdle();
                    }
                    else if (Manager.CharacterAI != null)
                    {
                        Manager.CharacterAI.ReturnToLocomotion();
                    }
                }
            }
        }

        private void CrossFade3Layer(string layer0, string layer1, string layer2, float duration)
        {
            var anim = Manager.Animator;
            if (anim == null) return;

            CrossFadeLayer(anim, 0, layer0, duration);
            if (anim.layerCount > 1) CrossFadeLayer(anim, 1, layer1, duration);
            if (anim.layerCount > 2) CrossFadeLayer(anim, 2, layer2, duration);
        }

        private static void CrossFadeLayer(Animator anim, int layer, string stateName, float duration)
        {
            if (string.IsNullOrEmpty(stateName)) return;
            int hash = Animator.StringToHash(stateName);
            if (anim.HasState(layer, hash))
            {
                anim.CrossFadeInFixedTime(hash, duration, layer);
            }
        }
    }
}
