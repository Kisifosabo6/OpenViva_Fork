using UnityEngine;

namespace Viva.Characters.Interactions
{
    /// <summary>
    /// Collision-based headpatting interaction ported from openviva021.
    /// Works identically for both Desktop (KB) and VR physics hands (HandGrabSystem)
    /// without requiring an action button.
    /// </summary>
    public class HeadpatInteraction : CharacterInteraction
    {
        public const string ZoneId = "Headpat";

        [Header("Headpat Detection")]
        [Tooltip("Fallback local sphere center on headBone when DollModel.headpatWorldSphere.w == 0")]
        [SerializeField] private Vector3 defaultLocalCenter = new Vector3(0f, 0.1575f, 0f);
        [Tooltip("Fallback sphere radius when DollModel.headpatWorldSphere.w == 0")]
        [SerializeField] private float defaultSphereRadius = 0.121875f;
        [Tooltip("Extra radius added to the trigger collider so it extends slightly past any solid head collider")]
        [SerializeField] private float triggerRadiusPadding = 0.04f;
        [Tooltip("Minimum local Y on headBone required to begin a headpat")]
        [SerializeField] private float minEntryLocalY = 0.02f;
        [Tooltip("Extra distance beyond head surface before releasing the headpat")]
        [SerializeField] private float releaseDistanceMargin = 0.45f;

        [Header("Blend & Force Tuning (openviva021 values)")]
        [SerializeField] private float blendInDuration = 0.8f;
        [SerializeField] private float blendOutDuration = 0.4f;
        [SerializeField] private float softPatThreshold = 0.01f;
        [SerializeField] private float roughPatThreshold = 0.09f;
        [SerializeField] private float roughToleranceSeconds = 0.5f;
        [SerializeField] private float properSuccessSeconds = 2.0f;

        [Header("Spine / Neck / Head IK")]
        [SerializeField] private bool enableReceiveIK = true;

        private static readonly int HeadpatProperHash = Animator.StringToHash("HeadpatProper");
        private static readonly int HeadpatRoughnessHash = Animator.StringToHash("HeadpatRoughness");

        [Header("Debug")]
        [SerializeField] private bool debugLogs = true;

        private SphereCollider headpatZoneCollider;
        private float headSurfaceWorldRadius;
        private Transform headBone;
        private Transform neckBone;
        private Transform chestBone;
        private readonly System.Collections.Generic.List<Collider> ignoredCharacterColliders =
            new System.Collections.Generic.List<Collider>();

        // Active hand state
        private HandGrabSystem activeHand;
        private float headpatBlend;
        private float headpatBlendTarget;
        private float headpatBlendDuration = 0.8f;

        // Force / mood state
        private float headpatProper;
        private float headpatProperCooldownMult;
        private float headpatRoughness;
        private float headpatRoughnessCooldownMult;
        private float headpatRoughnessTolerance;
        private float headpatProperTotal;
        private float acceptHeadpatsAfterTime;
        private float lastHeadpatIdleSadTime = -Mathf.Infinity;
        private float lastVoiceTime = -Mathf.Infinity;
        private bool hasSucceededThisSession;

        private float headpatStartTime;
        private bool switchedToLoop;
        private float pendingReturnToLocomotionAt = -1f;
        private bool hasProperParam;
        private bool hasRoughnessParam;

        public override string InteractionId => "Headpat";
        public override int Priority => 10;
        public override bool IsPhysical => true;

        public override void Initialize(CharacterInteractionManager manager)
        {
            base.Initialize(manager);
            CacheBonesAndAnimatorParams();
            EnsureHeadpatZoneCollider();
        }

        private void CacheBonesAndAnimatorParams()
        {
            var anim = Manager.Animator;
            if (anim != null &&
                Manager.DollInstance == null && Manager.TryGetComponent<VivaCharacter>(out _) &&
                (anim.runtimeAnimatorController == null ||
                 (anim.runtimeAnimatorController.name != "VivaHeadpatOverride" &&
                  !(anim.runtimeAnimatorController is AnimatorOverrideController))))
            {
                var vivaOverride = Resources.Load<RuntimeAnimatorController>("Animation/VivaHeadpatOverride");
                if (vivaOverride != null)
                {
                    anim.runtimeAnimatorController = vivaOverride;
                }
            }

            // DefaultDoll.prefab has its facial blendshapes on "head" instead of "body",
            // so attach BlendshapeTranslator to bridge DollAC "body" curves to "head".
            if (anim != null && Manager.DollInstance != null &&
                anim.GetComponent<BlendshapeTranslator>() == null &&
                Manager.GetComponentInChildren<BlendshapeTranslator>(true) == null)
            {
                anim.gameObject.AddComponent<BlendshapeTranslator>();
            }

            if (anim != null && anim.isHuman)
            {
                if (headBone == null) headBone = anim.GetBoneTransform(HumanBodyBones.Head);
                if (neckBone == null) neckBone = anim.GetBoneTransform(HumanBodyBones.Neck);
                if (chestBone == null) chestBone = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
            }

            if (Manager.PhysicalReaction != null)
            {
                if (headBone == null) headBone = Manager.PhysicalReaction.headBone;
                if (chestBone == null) chestBone = Manager.PhysicalReaction.chestBone;
            }

            if (headBone == null && Manager.CharacterAI != null)
            {
                headBone = Manager.CharacterAI.headBone;
            }
            if (headBone == null && Manager.TryGetComponent<VivaCharacter>(out var vivaChar) &&
                !string.IsNullOrEmpty(vivaChar.characterData?.Info?.HeadBonePath))
            {
                var found = Manager.transform.Find(vivaChar.characterData.Info.HeadBonePath);
                if (found != null) headBone = found;
            }
            if (neckBone == null && headBone != null)
            {
                neckBone = headBone.parent;
            }

            hasProperParam = false;
            hasRoughnessParam = false;
            if (anim != null && anim.runtimeAnimatorController != null)
            {
                foreach (var p in anim.parameters)
                {
                    if (p.nameHash == HeadpatProperHash) hasProperParam = true;
                    else if (p.nameHash == HeadpatRoughnessHash) hasRoughnessParam = true;
                }
            }
        }

        private void EnsureHeadpatZoneCollider()
        {
            if (headBone == null) return;

            var existing = headBone.Find("HeadpatZone");
            GameObject zoneObj = existing != null ? existing.gameObject : new GameObject("HeadpatZone");
            if (existing == null)
            {
                zoneObj.transform.SetParent(headBone, false);
            }

            headpatZoneCollider = zoneObj.GetComponent<SphereCollider>();
            if (headpatZoneCollider == null)
            {
                headpatZoneCollider = zoneObj.AddComponent<SphereCollider>();
            }
            headpatZoneCollider.isTrigger = true;

            Vector3 localCenter = defaultLocalCenter;
            float worldRadius = defaultSphereRadius;

            if (Manager.DollModel != null && Manager.DollModel.headpatWorldSphere.w > 0.001f)
            {
                Vector4 sphere = Manager.DollModel.headpatWorldSphere;
                Vector3 worldPos = Manager.transform.TransformPoint(new Vector3(-sphere.x, sphere.y, sphere.z));
                localCenter = headBone.InverseTransformPoint(worldPos);
                worldRadius = sphere.w;
            }
            else
            {
                // Convert default local center to scale-safe local space if headBone is scaled
                float s = Mathf.Max(0.0001f, Mathf.Abs(headBone.lossyScale.x));
                localCenter = defaultLocalCenter / s;
            }

            float scale = Mathf.Max(0.0001f, Mathf.Abs(headBone.lossyScale.x));
            headSurfaceWorldRadius = worldRadius;
            headpatZoneCollider.center = localCenter;
            headpatZoneCollider.radius = (worldRadius + triggerRadiusPadding) / scale;

            if (debugLogs)
            {
                Debug.Log($"[HeadpatInteraction] Zone configured on '{headBone.name}' (scale={scale:F3}), worldRadius={worldRadius:F4}, localCenter={localCenter}");
            }

            var zone = zoneObj.GetComponent<CharacterInteractionZone>();
            if (zone == null)
            {
                zone = zoneObj.AddComponent<CharacterInteractionZone>();
            }
            zone.Configure(ZoneId, Manager);
        }

        public override bool TryTrigger(object context = null)
        {
            // Non-physical command fallback (e.g. from command wheel "Headpat")
            if (Manager.CharacterAI != null)
            {
                Manager.CharacterAI.TriggerHeadpat();
                return true;
            }
            return false;
        }

        public override void OnZoneEnter(CharacterInteractionZone zone, Collider other)
        {
            if (zone.ZoneId != ZoneId) return;
            TryBeginFromCollider(other);
        }

        public override void OnZoneStay(CharacterInteractionZone zone, Collider other)
        {
            if (zone.ZoneId != ZoneId) return;
            if (!IsActive)
            {
                TryBeginFromCollider(other);
            }
        }

        private void TryBeginFromCollider(Collider other)
        {
            if (IsActive) return;
            if (Time.time < acceptHeadpatsAfterTime) return;
            if (headBone == null || headpatZoneCollider == null) return;
            if (!CanStart()) return;

            var hand = other.GetComponentInParent<HandGrabSystem>();
            if (hand == null || hand.IsHolding || hand.IsInCharacterInteraction) return;

            Vector3 handPos = other.bounds.center;
            Vector3 headCenter = headpatZoneCollider.transform.TransformPoint(headpatZoneCollider.center);
            Vector3 handVelocity = hand.HandVelocity;

            // Hand must be moving toward the head (or resting gently on it)
            if (handVelocity.sqrMagnitude > 0.01f &&
                Vector3.Dot(handVelocity, handPos - headCenter) > 0.05f)
            {
                return;
            }

            // Must touch the top half of the head (scale-independent world-space check)
            float heightAboveHead = Vector3.Dot(handPos - headBone.position, headBone.up);
            if (heightAboveHead < minEntryLocalY)
            {
                return;
            }

            BeginHeadpat(hand);
        }

        private void BeginHeadpat(HandGrabSystem hand)
        {
            activeHand = hand;
            activeHand.IsInCharacterInteraction = true;
            SetCharacterCollisionIgnored(activeHand.handCollider, true);

            if (activeHand.handAnimator != null)
            {
                activeHand.handAnimator.PlayGesture(HandAnimator.Gesture.Headpat);
            }

            if (debugLogs)
            {
                Debug.Log($"[HeadpatInteraction] BeginHeadpat on '{Manager.name}' with hand '{hand.name}'");
            }

            headpatBlendTarget = 1f;
            headpatBlendDuration = blendInDuration;

            headpatRoughnessTolerance = roughToleranceSeconds;
            headpatProper = 0f;
            headpatProperCooldownMult = 0f;
            headpatRoughness = 0f;
            headpatRoughnessCooldownMult = 0f;
            headpatProperTotal = 0f;
            hasSucceededThisSession = false;
            headpatStartTime = Time.time;
            switchedToLoop = false;
            pendingReturnToLocomotionAt = -1f;

            CrossFadeAnim3Layer("stand_headpat_happy_start", "stand_headpat_happy_start", "stand_headpat_happy_start", 0.2f);
            MarkStarted();
        }

        private void StopHeadpat(string endAnimState, float cooldownSeconds)
        {
            if (!IsActive && activeHand == null) return;

            acceptHeadpatsAfterTime = Time.time + cooldownSeconds;
            headpatBlendTarget = 0f;
            headpatBlendDuration = blendOutDuration;

            if (activeHand != null)
            {
                SetCharacterCollisionIgnored(activeHand.handCollider, false);
                activeHand.IsInCharacterInteraction = false;
                if (activeHand.handAnimator != null &&
                    (activeHand.handAnimator.CurrentGesture == HandAnimator.Gesture.Headpat ||
                     activeHand.handAnimator.CurrentGesture == HandAnimator.Gesture.HeadpatScrub))
                {
                    activeHand.handAnimator.ClearGesture();
                }
                activeHand = null;
            }

            if (debugLogs)
            {
                Debug.Log($"[HeadpatInteraction] StopHeadpat -> '{endAnimState ?? "ReturnToLocomotion"}'");
            }

            if (!string.IsNullOrEmpty(endAnimState))
            {
                string layer1 = endAnimState.Contains("angry") ? "stand_angry_loop" : "stand_happy_loop";
                CrossFadeAnim3Layer(endAnimState, layer1, endAnimState, 0.25f);
                pendingReturnToLocomotionAt = Time.time + 1.4f;
            }
            else if (Manager.CharacterAI != null)
            {
                Manager.CharacterAI.ReturnToLocomotion();
            }

            MarkEnded();
        }

        public override void ForceCancel()
        {
            if (!IsActive && activeHand == null) return;
            StopHeadpat(null, 0.5f);
            headpatBlend = 0f;
            SetFloatSafe(HeadpatProperHash, hasProperParam, 0f);
            SetFloatSafe(HeadpatRoughnessHash, hasRoughnessParam, 0f);
            base.ForceCancel();
        }

        public override void OnFixedUpdate(float dt)
        {
            if (headBone == null || headpatZoneCollider == null)
            {
                CacheBonesAndAnimatorParams();
                EnsureHeadpatZoneCollider();
            }

            if (headpatBlendDuration > 0f)
            {
                headpatBlend = Mathf.MoveTowards(headpatBlend, headpatBlendTarget, dt / headpatBlendDuration);
            }
            else
            {
                headpatBlend = headpatBlendTarget;
            }

            if (!IsActive || activeHand == null)
            {
                if (pendingReturnToLocomotionAt > 0f && Time.time >= pendingReturnToLocomotionAt)
                {
                    pendingReturnToLocomotionAt = -1f;
                    if (Manager.CharacterAI != null)
                    {
                        Manager.CharacterAI.ReturnToLocomotion();
                    }
                }

                // Decay animator floats smoothly after release
                if (headpatProper > 0f || headpatRoughness > 0f)
                {
                    headpatProper = Mathf.MoveTowards(headpatProper, 0f, dt * 3f);
                    headpatRoughness = Mathf.MoveTowards(headpatRoughness, 0f, dt * 3f);
                    UpdateAnimatorFloats();
                }
                return;
            }

            if (activeHand.IsHolding)
            {
                StopHeadpat(null, 0.2f);
                return;
            }

            if (!switchedToLoop && Time.time - headpatStartTime >= 0.35f)
            {
                switchedToLoop = true;
                CrossFadeAnim3Layer("stand_headpat_happy_loop", "stand_headpat_happy_loop", "stand_headpat_happy_loop", 0.25f);
            }

            RespondToHeadpatForces(dt);
        }

        private void RespondToHeadpatForces(float dt)
        {
            if (headpatBlend <= 0.001f) return;

            headpatProperCooldownMult = Mathf.Clamp01(headpatProperCooldownMult + dt);
            headpatRoughnessCooldownMult = Mathf.Clamp01(headpatRoughnessCooldownMult + dt * 1.333f);

            Vector3 force = activeHand.HandVelocity * headpatBlend;
            force.y = 0f;
            float forceMag = force.magnitude / 20.0f;

            if (forceMag > roughPatThreshold)
            {
                headpatRoughness += forceMag;
                headpatRoughnessCooldownMult = 0f;
                headpatProperCooldownMult = 1f;
                headpatProper = Mathf.Max(headpatProper - dt * 4.0f * headpatProperCooldownMult, 0f);

                // Don't penalize initial contact velocity while still blending in
                if (headpatBlend >= 0.8f)
                {
                    headpatRoughnessTolerance -= dt;
                    if (headpatRoughnessTolerance < 0f)
                    {
                        StopHeadpat("stand_headpat_angry_brush_away", 1.0f);
                        return;
                    }
                }
            }
            else if (forceMag > softPatThreshold)
            {
                headpatProper = Mathf.Min(headpatProper + dt * 2.0f, 1.1f);
                headpatProperCooldownMult = 0f;

                if (headpatProper >= 1.0f)
                {
                    headpatProperTotal += dt;
                    if (headpatProperTotal > 0.4f && Time.time - lastVoiceTime > 3.5f)
                    {
                        lastVoiceTime = Time.time;
                        if (Manager.CharacterAI != null)
                        {
                            Manager.CharacterAI.PlayRandomVoice(Manager.CharacterAI.headpatClips);
                        }
                    }

                    if (!hasSucceededThisSession && headpatProperTotal > properSuccessSeconds)
                    {
                        hasSucceededThisSession = true;
                        CrossFadeAnim3Layer("stand_headpat_climax_to_happy", "stand_headpat_climax_to_happy", "stand_headpat_climax_to_happy", 0.2f);
                        if (Manager.CharacterAI != null)
                        {
                            Manager.CharacterAI.TriggerHappySmile(4.0f);
                        }
                    }
                }
            }
            else
            {
                headpatProper = Mathf.Max(headpatProper - dt * 4.0f * headpatProperCooldownMult, 0f);
                if (headpatProper == 0f && headpatRoughness == 0f && headpatProperTotal > 0f)
                {
                    if (Time.time - lastHeadpatIdleSadTime > 7.0f)
                    {
                        lastHeadpatIdleSadTime = Time.time;
                        CrossFadeAnim3Layer("stand_headpat_happy_idle_sad_right", "stand_headpat_happy_idle_sad_right", "stand_headpat_happy_idle_sad_right", 0.25f);
                    }
                }
            }

            headpatRoughness = Mathf.Clamp01(headpatRoughness - dt * headpatRoughnessCooldownMult);
            UpdateAnimatorFloats();
        }

        private void UpdateAnimatorFloats()
        {
            float properNorm = Mathf.Clamp01(headpatProper);
            float properEased = properNorm < 0.5f
                ? 2f * properNorm * properNorm
                : 1f - Mathf.Pow(-2f * properNorm + 2f, 2f) / 2f;

            float roughApplied = 1f - Mathf.Pow(1f - Mathf.Clamp01(headpatRoughness), 2f);

            SetFloatSafe(HeadpatProperHash, hasProperParam, properEased);
            SetFloatSafe(HeadpatRoughnessHash, hasRoughnessParam, roughApplied);
        }

        public override void OnLateUpdate(float dt)
        {
            if (headpatBlend <= 0.001f || headBone == null || headpatZoneCollider == null) return;

            if (IsActive && activeHand != null)
            {
                ProjectSourceHandToHead();
                if (enableReceiveIK && activeHand != null)
                {
                    ApplyReceiveHeadpatIK();
                }
            }
        }

        private void ProjectSourceHandToHead()
        {
            Transform sourceWrist = activeHand.EffectiveVisualWrist;
            Transform sourceTargetBone = activeHand.EffectiveTargetBone;
            if (sourceWrist == null || sourceTargetBone == null) return;

            Vector3 headCenter = headpatZoneCollider.transform.TransformPoint(headpatZoneCollider.center);
            float headWorldRadius = (headSurfaceWorldRadius > 0.001f ? headSurfaceWorldRadius : defaultSphereRadius) + 0.01f;

            float currentHeadDistance = Vector3.Distance(sourceTargetBone.position, headCenter);
            if (currentHeadDistance > headWorldRadius + releaseDistanceMargin && headpatBlend >= 0.99f)
            {
                StopHeadpat("stand_headpat_happy_wanted_more", 0.25f);
                return;
            }

            // Exit if the player's hand drops well below the head (chin/chest level)
            if (Vector3.Dot(sourceTargetBone.position - headCenter, headBone.up) < -0.25f && headpatBlend >= 0.99f)
            {
                StopHeadpat("stand_headpat_happy_wanted_more", 0.25f);
                return;
            }

            Vector3 headToSource = sourceTargetBone.position - headCenter;
            if (headToSource.sqrMagnitude < 0.0001f) headToSource = headBone.up;
            headToSource.Normalize();

            // Clamp projection strictly to the upper hemisphere so the hand never clips through the underside
            float upDot = Vector3.Dot(headToSource, headBone.up);
            if (upDot < 0.25f)
            {
                Vector3 horiz = Vector3.ProjectOnPlane(headToSource, headBone.up);
                if (horiz.sqrMagnitude < 0.0001f) horiz = Manager.transform.forward;
                headToSource = (horiz.normalized * 0.9682f + headBone.up * 0.25f).normalized;
            }

            // Keep the player's natural hand orientation from DesktopHandDriver / VR without flipping
            Vector3 targetBonePos = headCenter + headToSource * headWorldRadius;
            Vector3 targetWristPos = sourceWrist.position + (targetBonePos - sourceTargetBone.position);

            sourceWrist.position = Vector3.LerpUnclamped(sourceWrist.position, targetWristPos, headpatBlend);
        }

        private void ApplyReceiveHeadpatIK()
        {
            Vector3 targetPos = activeHand.EffectiveTargetBone.position;
            Vector3 localTargetPos = headBone.InverseTransformPoint(targetPos) * headpatBlend;

            if (localTargetPos.y < -1.0f)
            {
                StopHeadpat("stand_headpat_happy_wanted_more", 0.25f);
                return;
            }

            float spineBlend = headpatBlend * (0.1f + headpatRoughness * 0.3f);
            float neckBlend = headpatBlend * (0.5f + headpatRoughness * 0.5f);

            float pitchOffset = Mathf.Clamp(localTargetPos.z * 200f, -30f, 30f);
            float yawOffset = Mathf.Clamp(localTargetPos.x * -200f, -30f, 30f);

            if (chestBone != null)
            {
                Quaternion targetChestRot = chestBone.rotation * Quaternion.Euler(pitchOffset * 0.4f, yawOffset * 0.4f, 0f);
                chestBone.rotation = Quaternion.RotateTowards(
                    chestBone.rotation,
                    Quaternion.LerpUnclamped(chestBone.rotation, targetChestRot, spineBlend),
                    30f
                );
            }

            if (neckBone != null)
            {
                Quaternion targetNeckRot = neckBone.rotation * Quaternion.Euler(pitchOffset * 0.6f, -yawOffset * 0.6f, 0f);
                neckBone.rotation = Quaternion.RotateTowards(
                    neckBone.rotation,
                    Quaternion.LerpUnclamped(neckBone.rotation, targetNeckRot, neckBlend),
                    45f
                );
            }

            Vector3 dirToHand = targetPos - headBone.position;
            if (dirToHand.sqrMagnitude > 0.0001f)
            {
                Vector3 upRef = chestBone != null ? chestBone.right : Vector3.up;
                Quaternion lookRot = Quaternion.LookRotation(dirToHand.normalized, upRef) * Quaternion.Euler(0f, 90f, 90f);
                headBone.rotation = Quaternion.RotateTowards(
                    headBone.rotation,
                    Quaternion.LerpUnclamped(headBone.rotation, lookRot, neckBlend),
                    50f
                );
            }
        }

        private void SetCharacterCollisionIgnored(Collider handCollider, bool ignore)
        {
            if (ignore)
            {
                ignoredCharacterColliders.Clear();
                if (handCollider == null || Manager == null) return;
                foreach (var col in Manager.GetComponentsInChildren<Collider>(true))
                {
                    if (col != null && !col.isTrigger && col != handCollider)
                    {
                        Physics.IgnoreCollision(handCollider, col, true);
                        ignoredCharacterColliders.Add(col);
                    }
                }
            }
            else
            {
                if (handCollider != null)
                {
                    foreach (var col in ignoredCharacterColliders)
                    {
                        if (col != null)
                        {
                            Physics.IgnoreCollision(handCollider, col, false);
                        }
                    }
                }
                ignoredCharacterColliders.Clear();
            }
        }

        private void CrossFadeAnim3Layer(string layer0State, string layer1State, string layer2State, float transitionDuration)
        {
            var anim = Manager.Animator;
            if (anim == null) return;

            CrossFadeLayerState(anim, 0, layer0State, transitionDuration);
            if (anim.layerCount > 1) CrossFadeLayerState(anim, 1, layer1State, transitionDuration);
            if (anim.layerCount > 2) CrossFadeLayerState(anim, 2, layer2State, transitionDuration);
        }

        private static void CrossFadeLayerState(Animator anim, int layer, string stateName, float transitionDuration)
        {
            if (string.IsNullOrEmpty(stateName)) return;
            int hash = Animator.StringToHash(stateName);
            if (anim.HasState(layer, hash))
            {
                anim.CrossFadeInFixedTime(hash, transitionDuration, layer);
            }
        }

        private void SetFloatSafe(int hash, bool isValid, float value)
        {
            if (isValid && Manager.Animator != null)
            {
                Manager.Animator.SetFloat(hash, value);
            }
        }
    }
}
