using UnityEngine;
#if MAGICACLOTH2
using MagicaCloth2;
#endif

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

        public enum CharacterMoodStatus
        {
            Angry,
            Neutral,
            Happy
        }

        [Header("Mood & State (0 - 120)")]
        [Range(0f, 120f)]
        [SerializeField] private float moodScore = 65f;
        [SerializeField] private bool isTired = false;
        [SerializeField] private float angryThreshold = 40f;
        [SerializeField] private float happyThreshold = 80f;
        [SerializeField] private float properMoodGainPerSec = 8.0f;
        [SerializeField] private float roughMoodLossPerSec = 25.0f;
        [SerializeField] private float tooSlowMoodLossPerSec = 8.0f;
        [SerializeField] private float angryIdleBrushAwaySeconds = 2.0f;

        [Header("Headpat Detection")]
        [Tooltip("Fallback local sphere center on headBone when DollModel.headpatWorldSphere.w == 0")]
        [SerializeField] private Vector3 defaultLocalCenter = new Vector3(0f, 0.095f, 0.01f);
        [Tooltip("Forward world offset applied to DollModel.headpatWorldSphere so it sits over the top of the head")]
        [SerializeField] private float dollSphereForwardOffset = 0.025f;
        [Tooltip("Fallback sphere radius when DollModel.headpatWorldSphere.w == 0")]
        [SerializeField] private float defaultSphereRadius = 0.121875f;
        [Tooltip("Extra radius added to the trigger collider so it extends slightly past any solid head collider")]
        [SerializeField] private float triggerRadiusPadding = 0.04f;
        [Tooltip("Minimum local Y on headBone required to begin a headpat")]
        [SerializeField] private float minEntryLocalY = 0.02f;
        [Tooltip("Extra distance beyond head surface before releasing the headpat (fallback when HandSurfaceCollision is unavailable)")]
        [SerializeField] private float releaseDistanceMargin = 0.06f;
        [Tooltip("Surface contact margin (meters) used with HandSurfaceCollision to detect when the hand leaves the head hitbox")]
        [SerializeField] private float headContactReleaseMargin = 0.035f;
        [Tooltip("Forward tilt (degrees) of the headpat region and deadzone center toward the front of the head")]
        [Range(0f, 60f)]
        [SerializeField] private float headpatRegionForwardAngleDeg = 40f;
        [Tooltip("Distance (meters) beyond the head surface within which KB hand magnetism gently pulls onto the surface")]
        [SerializeField] private float kbMagnetismMargin = 0.045f;
        [Tooltip("Distance (meters) beyond the head surface before KB headpatting releases (absorbs character head nods/leans)")]
        [SerializeField] private float kbReleaseMargin = 0.18f;
        [Tooltip("Vertical lift (meters) above the head sphere surface that cleanly exits KB headpatting")]
        [SerializeField] private float kbLiftReleaseHeight = 0.085f;
        [Tooltip("How strongly (0..1) a KB hand hovering within kbMagnetismMargin is gently pulled onto the head surface")]
        [Range(0f, 1f)]
        [SerializeField] private float kbMagnetismStrength = 0.35f;

        [Header("Blend & Force Tuning")]
        [SerializeField] private float blendInDuration = 0.8f;
        [SerializeField] private float blendOutDuration = 0.4f;
        [SerializeField] private float softPatThreshold = 0.008f;
        [SerializeField] private float roughPatThreshold = 0.075f;
        [SerializeField] private float roughToleranceSeconds = 0.6f;
        [SerializeField] private float properSuccessSeconds = 2.0f;

        [Header("Spine / Neck / Head IK")]
        [SerializeField] private bool enableReceiveIK = true;
        [Tooltip("Seconds over which the hand position is averaged so the head gently gravitates toward the hand instead of bobbing")]
        [SerializeField] private float headTrackSmoothingSeconds = 2.0f;
        [Tooltip("Angular radius (degrees) around the top of the head where the hand is considered 'close enough' without tilting the head")]
        [Range(0f, 60f)]
        [SerializeField] private float headTrackDeadzoneAngleDeg = 45f;
        [Tooltip("Horizontal hand offset from headBone (meters) that counts as over-bending the neck")]
        [SerializeField] private float neckStrainThreshold = 0.18f;
        [Tooltip("Seconds of over-bending the neck before brushing the hand away")]
        [SerializeField] private float neckStrainToleranceSeconds = 0.9f;
        [Tooltip("Seconds of lateral overshoot past head contact before exiting")]
        [SerializeField] private float lateralExitToleranceSeconds = 0.10f;

        private static readonly int HeadpatProperHash = Animator.StringToHash("HeadpatProper");
        private static readonly int HeadpatRoughnessHash = Animator.StringToHash("HeadpatRoughness");

        [Header("Head Surface Collision & Gizmos")]
        [Tooltip("Allow HandSurfaceCollision to collide palm and fingers with this head sphere even outside active headpatting")]
        [SerializeField] private bool enableHeadSurfaceCollision = true;
        [Tooltip("Additional local offset on headBone for the solid head collision sphere (tune visually with Gizmos)")]
        [SerializeField] private Vector3 headCollisionLocalOffset = Vector3.zero;
        [Tooltip("Override radius (meters) for head collision sphere (0 = match HeadSurfaceWorldRadius)")]
        [SerializeField] private float headCollisionRadiusOverride = 0f;
        [SerializeField] private bool drawHeadCollisionGizmo = true;
        [SerializeField] private bool drawGizmoOnlyWhenSelected = true;

        [Header("Debug")]
        [SerializeField] private bool debugLogs = true;

        private SphereCollider headpatZoneCollider;
        private float headSurfaceWorldRadius;
        private Transform headBone;
        private Transform neckBone;
        private Transform chestBone;
        private UnityEngine.AI.NavMeshAgent cachedNavAgent;
        private readonly System.Collections.Generic.List<Collider> ignoredCharacterColliders =
            new System.Collections.Generic.List<Collider>();
        private readonly System.Collections.Generic.List<Collider> ignoredHandColliders =
            new System.Collections.Generic.List<Collider>();

        // Active hand state
        private HandGrabSystem activeHand;
        private HandSurfaceCollision activeHandSurfaceCollision;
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
        private float pendingLoopTransitionAt = -1f;
        private string pendingLoopAnimState;
        private bool hasProperParam;
        private bool hasRoughnessParam;
        private CharacterMoodStatus entryMoodStatus;
        private bool becameAngryDuringSession;
        private bool hasPlayedHappyClimaxThisSession;
        private bool wantsMoreHeadpats;
        private float tooSlowDuration;
        private float angryIdleDuration;
        private float neckStrainTimer;
        private float lateralExitTimer;
        private Vector3 smoothedIkHandPos;
        private Vector3 prevMeasuredHandPos;
        private float lastForceMag;
        private float performanceScore = 100f;
        private string speedFeedback = "Idle";
        private string currentAnimState = "None";

        public float MoodScore
        {
            get => moodScore;
            set => moodScore = Mathf.Clamp(value, 0f, 120f);
        }

        public bool IsTired
        {
            get => isTired;
            set => isTired = value;
        }

        public CharacterMoodStatus MoodStatus => GetMoodStatus(moodScore);
        public float PerformanceScore => performanceScore;
        public float LastForceMag => lastForceMag;
        public float SoftPatThreshold => softPatThreshold;
        public float RoughPatThreshold => roughPatThreshold;
        public string SpeedFeedback => speedFeedback;
        public float HeadpatProperValue => headpatProper;
        public float HeadpatRoughnessValue => headpatRoughness;
        public float RoughnessToleranceRemaining => headpatRoughnessTolerance;
        public float HeadpatProperTotal => headpatProperTotal;
        public string ActiveAnimState => currentAnimState;
        private static readonly System.Collections.Generic.List<HeadpatInteraction> instances =
            new System.Collections.Generic.List<HeadpatInteraction>();
        public static System.Collections.Generic.IReadOnlyList<HeadpatInteraction> Instances => instances;

        public HandGrabSystem ActiveHand => activeHand;
        public bool EnableHeadSurfaceCollision => enableHeadSurfaceCollision && InteractionEnabled;
        public Vector3 HeadCenterWorld => headpatZoneCollider != null
            ? headpatZoneCollider.transform.TransformPoint(headpatZoneCollider.center)
            : (headBone != null ? headBone.position : Vector3.zero);
        public float HeadSurfaceWorldRadius => headSurfaceWorldRadius > 0.001f ? headSurfaceWorldRadius : defaultSphereRadius;
        public Vector3 HeadCollisionCenterWorld => headBone != null
            ? HeadCenterWorld + headBone.TransformVector(headCollisionLocalOffset)
            : HeadCenterWorld;
        private Vector3 HeadpatRegionAxisWorld => GetHeadpatRegionAxis(headBone);

        private Vector3 GetHeadpatRegionAxis(Transform hb)
        {
            return hb != null
                ? Vector3.RotateTowards(hb.up, hb.forward, headpatRegionForwardAngleDeg * Mathf.Deg2Rad, 0f).normalized
                : Vector3.up;
        }
        public float HeadCollisionWorldRadius => headCollisionRadiusOverride > 0.001f
            ? headCollisionRadiusOverride
            : HeadSurfaceWorldRadius;

        private void OnEnable()
        {
            if (!instances.Contains(this)) instances.Add(this);
        }

        private void OnDisable()
        {
            instances.Remove(this);
        }

        public CharacterMoodStatus GetMoodStatus(float score)
        {
            if (score < angryThreshold) return CharacterMoodStatus.Angry;
            if (score < happyThreshold) return CharacterMoodStatus.Neutral;
            return CharacterMoodStatus.Happy;
        }

        public override string InteractionId => "Headpat";
        public override int Priority => 10;
        public override bool IsPhysical => true;

        public override void Initialize(CharacterInteractionManager manager)
        {
            base.Initialize(manager);
            cachedNavAgent = manager != null ? manager.GetComponent<UnityEngine.AI.NavMeshAgent>() : null;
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
                Vector3 worldPos = Manager.transform.TransformPoint(new Vector3(-sphere.x, sphere.y, sphere.z))
                                   + Manager.transform.forward * dollSphereForwardOffset;
                localCenter = headBone.InverseTransformPoint(worldPos);
                worldRadius = sphere.w;
            }
            else if (TryGetMagicaHeadSphere(out Vector3 magicaLocalCenter, out float magicaWorldRadius))
            {
                localCenter = magicaLocalCenter;
                worldRadius = magicaWorldRadius;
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

        private bool TryGetMagicaHeadSphere(out Vector3 localCenter, out float worldRadius)
        {
            localCenter = Vector3.zero;
            worldRadius = 0f;
#if MAGICACLOTH2
            if (headBone == null) return false;

            MagicaSphereCollider[] spheres = headBone.GetComponentsInChildren<MagicaSphereCollider>(true);
            MagicaSphereCollider bestSphere = null;
            float bestRadius = 0.001f;

            for (int i = 0; i < spheres.Length; i++)
            {
                MagicaSphereCollider s = spheres[i];
                if (s == null) continue;
                float r = s.GetSize().x * Mathf.Abs(s.GetScale());
                if (r > bestRadius)
                {
                    bestRadius = r;
                    bestSphere = s;
                }
            }

            if (bestSphere != null)
            {
                Vector3 worldPos = bestSphere.transform.TransformPoint(bestSphere.center);
                localCenter = headBone.InverseTransformPoint(worldPos);
                worldRadius = bestRadius;
                return true;
            }
#endif
            return false;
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
            activeHandSurfaceCollision = hand.GetComponentInChildren<HandSurfaceCollision>(true)
                                         ?? hand.GetComponentInParent<HandSurfaceCollision>();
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
            pendingLoopTransitionAt = -1f;
            pendingLoopAnimState = null;
            entryMoodStatus = MoodStatus;
            becameAngryDuringSession = entryMoodStatus == CharacterMoodStatus.Angry;
            hasPlayedHappyClimaxThisSession = false;
            tooSlowDuration = 0f;
            angryIdleDuration = 0f;
            neckStrainTimer = 0f;
            lateralExitTimer = 0f;
            Transform initTarget = activeHand.EffectiveTargetBone != null ? activeHand.EffectiveTargetBone : activeHand.transform;
            smoothedIkHandPos = initTarget.position;
            prevMeasuredHandPos = initTarget.position;
            lastForceMag = 0f;
            performanceScore = 100f;
            speedFeedback = "Idle";

            string startState;
            if (isTired)
            {
                startState = "stand_tired_headpat_idle_loop";
                switchedToLoop = true;
            }
            else
            {
                startState = entryMoodStatus switch
                {
                    CharacterMoodStatus.Angry => "stand_headpat_angry_start",
                    CharacterMoodStatus.Happy => "stand_headpat_happy_start",
                    _ => "stand_headpat_happy_loop"
                };
                if (entryMoodStatus != CharacterMoodStatus.Happy)
                {
                    switchedToLoop = true;
                }
            }
            CrossFadeAnim3Layer(startState, startState, startState, 0.2f);
            MarkStarted();
        }

        private void StopHeadpat(string endAnimState, float cooldownSeconds)
        {
            if (!IsActive && activeHand == null) return;

            acceptHeadpatsAfterTime = Time.time + cooldownSeconds;
            headpatBlendTarget = 0f;
            headpatBlendDuration = blendOutDuration;
            pendingLoopTransitionAt = -1f;
            pendingLoopAnimState = null;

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
                activeHandSurfaceCollision = null;
            }

            if (debugLogs)
            {
                Debug.Log($"[HeadpatInteraction] StopHeadpat -> '{endAnimState ?? "ReturnToLocomotion"}'");
            }

            if (!string.IsNullOrEmpty(endAnimState))
            {
                string layer1 = endAnimState.Contains("angry") ? "stand_angry_loop" : endAnimState;
                CrossFadeAnim3Layer(endAnimState, layer1, endAnimState, 0.35f);
                pendingReturnToLocomotionAt = Time.time + 1.4f;
            }
            else
            {
                ReturnCharacterToIdle();
            }

            MarkEnded();
        }

        public void ReturnCharacterToIdle()
        {
            string bodyIdle;
            string faceIdle;
            if (isTired)
            {
                bodyIdle = "stand_tired_idle";
                faceIdle = "stand_tired_idle";
            }
            else if (MoodStatus == CharacterMoodStatus.Angry)
            {
                bodyIdle = "stand_angry_loop";
                faceIdle = "stand_angry_idle";
            }
            else if (MoodStatus == CharacterMoodStatus.Neutral)
            {
                bool isCharacterMoving = cachedNavAgent != null && cachedNavAgent.enabled && cachedNavAgent.velocity.sqrMagnitude > 0.04f;
                bodyIdle = isCharacterMoving ? "stand_happy_loop" : "stand_wait_annoyed_loop";
                faceIdle = "stand_wait_annoyed_loop";
            }
            else
            {
                bodyIdle = "stand_happy_loop";
                faceIdle = "stand_happy_idle";
            }

            if (Manager.CharacterAI != null)
            {
                Manager.CharacterAI.ReturnToLocomotion();
            }
            else
            {
                CrossFadeAnim3Layer(bodyIdle, bodyIdle, faceIdle, 0.35f);
            }

            currentAnimState = faceIdle;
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
                bool isCharacterMoving = cachedNavAgent != null && cachedNavAgent.enabled && cachedNavAgent.velocity.sqrMagnitude > 0.04f;
                if (pendingReturnToLocomotionAt > 0f && (Time.time >= pendingReturnToLocomotionAt || isCharacterMoving))
                {
                    pendingReturnToLocomotionAt = -1f;
                    ReturnCharacterToIdle();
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

            if (!switchedToLoop && Time.time - headpatStartTime >= 0.45f)
            {
                switchedToLoop = true;
                CrossFadeAnim3Layer("stand_headpat_happy_loop", "stand_headpat_happy_loop", "stand_headpat_happy_loop", 0.35f);
            }

            if (pendingLoopTransitionAt > 0f && Time.time >= pendingLoopTransitionAt && !string.IsNullOrEmpty(pendingLoopAnimState))
            {
                string nextLoop = pendingLoopAnimState;
                pendingLoopTransitionAt = -1f;
                pendingLoopAnimState = null;
                CrossFadeAnim3Layer(nextLoop, nextLoop, nextLoop, 0.4f);
            }

            RespondToHeadpatForces(dt);
        }

        private bool IsHandOnLeftSide()
        {
            if (activeHand == null || headBone == null || activeHand.EffectiveTargetBone == null) return false;
            Vector3 local = headBone.InverseTransformPoint(activeHand.EffectiveTargetBone.position);
            return local.x < 0f;
        }

        private string GetAngryClimaxState()
        {
            // Randomly pick brush_away or left/right climax_to_cancel based on hand side
            if (Random.value < 0.45f) return "stand_headpat_angry_brush_away";
            return IsHandOnLeftSide() ? "stand_headpat_climax_to_cancel_left" : "stand_headpat_climax_to_cancel_right";
        }

        private string GetEarlyInterruptState()
        {
            if (isTired)
            {
                return null; // Tired just returns to idle/locomotion
            }

            CharacterMoodStatus mood = MoodStatus;
            if (mood == CharacterMoodStatus.Angry || becameAngryDuringSession)
            {
                return headpatRoughness > 0.35f ? "stand_headpat_angry_interrupt" : "stand_headpat_angry_end";
            }
            if (mood == CharacterMoodStatus.Happy)
            {
                wantsMoreHeadpats = !wantsMoreHeadpats;
                if (!wantsMoreHeadpats)
                {
                    return headpatProperTotal > 2.0f && Random.value > 0.5f
                        ? "stand_headpat_satisfaction"
                        : null; // Normal idle
                }
                if (headpatProperTotal > 0.5f && Random.value < 0.4f)
                {
                    return IsHandOnLeftSide() ? "stand_headpat_happy_idle_sad_left" : "stand_headpat_happy_idle_sad_right";
                }
                return "stand_headpat_happy_wanted_more";
            }
            return null;
        }

        private void RespondToHeadpatForces(float dt)
        {
            if (headpatBlend <= 0.001f) return;

            headpatProperCooldownMult = Mathf.Clamp01(headpatProperCooldownMult + dt);
            headpatRoughnessCooldownMult = Mathf.Clamp01(headpatRoughnessCooldownMult + dt * 1.333f);

            // Measure actual position-delta velocity so kinematic VR TrackedPoseDriver hands work identically to Desktop
            Transform handTarget = activeHand.EffectiveTargetBone != null ? activeHand.EffectiveTargetBone : activeHand.transform;
            Vector3 measuredVel = dt > 0.0001f ? (handTarget.position - prevMeasuredHandPos) / dt : Vector3.zero;
            prevMeasuredHandPos = handTarget.position;

            Vector3 rbVel = activeHand.HandVelocity;
            Vector3 activeVel = measuredVel.sqrMagnitude > rbVel.sqrMagnitude ? measuredVel : rbVel;
            Vector3 force = activeVel * headpatBlend;
            force.y = 0f;
            float rawForceMag = force.magnitude / 20.0f;
            float smoothRate = rawForceMag > lastForceMag ? dt * 20f : dt * 8f;
            float forceMag = Mathf.Lerp(lastForceMag, rawForceMag, Mathf.Clamp01(smoothRate));
            lastForceMag = forceMag;

            // Check if the averaged hand position is pulling the neck/head too far laterally/horizontally
            float horizPull = Vector3.ProjectOnPlane(smoothedIkHandPos - headBone.position, Manager.transform.up).magnitude;
            bool isNeckOverBent = headpatBlend >= 0.8f && horizPull > neckStrainThreshold;
            if (isNeckOverBent)
            {
                neckStrainTimer += dt;
                speedFeedback = "Pulling Too Hard!";
                performanceScore = Mathf.MoveTowards(performanceScore, 0f, dt * 40f);
                moodScore = Mathf.Clamp(moodScore - dt * roughMoodLossPerSec, 0f, 120f);
                headpatRoughness = Mathf.Clamp01(headpatRoughness + dt * 1.2f);
                headpatRoughnessCooldownMult = 0f;
                headpatProper = Mathf.Max(headpatProper - dt * 3.0f, 0f);

                if (MoodStatus == CharacterMoodStatus.Angry && !becameAngryDuringSession && !isTired)
                {
                    becameAngryDuringSession = true;
                    hasPlayedHappyClimaxThisSession = false;
                    pendingLoopTransitionAt = -1f;
                    pendingLoopAnimState = null;
                    CrossFadeAnim3Layer("stand_headpat_angry_start", "stand_headpat_angry_start", "stand_headpat_angry_start", 0.35f);
                }

                if (neckStrainTimer >= neckStrainToleranceSeconds)
                {
                    StopHeadpat(GetAngryClimaxState(), 1.2f);
                    return;
                }
            }
            else
            {
                neckStrainTimer = Mathf.Max(0f, neckStrainTimer - dt * 2f);
            }

            if (isNeckOverBent)
            {
                UpdateAnimatorFloats();
                return;
            }

            if (forceMag > roughPatThreshold)
            {
                tooSlowDuration = 0f;
                angryIdleDuration = 0f;
                speedFeedback = "Too Rough!";
                performanceScore = Mathf.MoveTowards(performanceScore, 0f, dt * 45f);
                moodScore = Mathf.Clamp(moodScore - dt * roughMoodLossPerSec, 0f, 120f);

                headpatRoughness += forceMag;
                headpatRoughnessCooldownMult = 0f;
                headpatProperCooldownMult = 1f;
                headpatProper = Mathf.Max(headpatProper - dt * 4.0f * headpatProperCooldownMult, 0f);

                if (MoodStatus == CharacterMoodStatus.Angry && !becameAngryDuringSession && !isTired)
                {
                    becameAngryDuringSession = true;
                    hasPlayedHappyClimaxThisSession = false;
                    pendingLoopTransitionAt = -1f;
                    pendingLoopAnimState = null;
                    CrossFadeAnim3Layer("stand_headpat_angry_start", "stand_headpat_angry_start", "stand_headpat_angry_start", 0.35f);
                }

                // Don't penalize initial contact velocity while still blending in
                if (headpatBlend >= 0.8f)
                {
                    headpatRoughnessTolerance -= dt;
                    if (headpatRoughnessTolerance < 0f)
                    {
                        StopHeadpat(GetAngryClimaxState(), 1.2f);
                        return;
                    }
                }
            }
            else if (forceMag > softPatThreshold)
            {
                tooSlowDuration = 0f;
                angryIdleDuration = 0f;
                speedFeedback = "Just Right";
                performanceScore = Mathf.MoveTowards(performanceScore, 100f, dt * 30f);
                moodScore = Mathf.Clamp(moodScore + dt * properMoodGainPerSec, 0f, 120f);

                headpatProper = Mathf.Min(headpatProper + dt * 2.0f, 1.1f);
                headpatProperCooldownMult = 0f;

                if (headpatProper >= 1.0f)
                {
                    headpatProperTotal += dt;
                    // Fallback if no CharacterVoiceController is present; otherwise stand_headpat_happy_loop
                    // fires HEADPAT_PROPER_SOUND at normalized times 0.05 and 0.45 (matching openviva021).
                    if (headpatProperTotal > 0.4f && Time.time - lastVoiceTime > 3.5f &&
                        Manager.CharacterAI != null && Manager.CharacterAI.VoiceController == null)
                    {
                        lastVoiceTime = Time.time;
                        Manager.CharacterAI.PlayRandomVoice(Manager.CharacterAI.headpatClips);
                    }

                    if (isTired)
                    {
                        if (!hasSucceededThisSession && headpatProperTotal > properSuccessSeconds)
                        {
                            hasSucceededThisSession = true;
                            // Tired stays in stand_tired_headpat_idle_loop -> stand_tired_headpat_proper_loop via HeadpatProper
                            CrossFadeAnim3Layer("stand_tired_headpat_idle_loop", "stand_tired_headpat_idle_loop", "stand_tired_headpat_idle_loop", 0.35f);
                            if (Manager.CharacterAI != null)
                            {
                                Manager.CharacterAI.TriggerHappySmile(4.0f);
                            }
                        }
                    }
                    else
                    {
                        CharacterMoodStatus mood = MoodStatus;

                        // Transition out of Angry -> Neutral/idle once mood actually recovers past angryThreshold
                        if (becameAngryDuringSession && mood != CharacterMoodStatus.Angry)
                        {
                            becameAngryDuringSession = false;
                            hasSucceededThisSession = true;
                            CrossFadeAnim3Layer("stand_headpat_climax_to_happy", "stand_headpat_climax_to_happy", "stand_headpat_climax_to_happy", 0.35f);
                            pendingLoopAnimState = "stand_headpat_happy_loop";
                            pendingLoopTransitionAt = Time.time + 1.1f;
                        }
                        // Climax from happiness once mood reaches Happy and proper petting has lasted long enough
                        else if (!hasPlayedHappyClimaxThisSession && mood == CharacterMoodStatus.Happy &&
                                 headpatProperTotal > properSuccessSeconds && pendingLoopTransitionAt < 0f)
                        {
                            hasPlayedHappyClimaxThisSession = true;
                            hasSucceededThisSession = true;
                            CrossFadeAnim3Layer("stand_headpat_satisfaction", "stand_headpat_satisfaction", "stand_headpat_satisfaction", 0.35f);
                            pendingLoopAnimState = "stand_headpat_happy_loop";
                            pendingLoopTransitionAt = Time.time + 1.2f;

                            if (Manager.CharacterAI != null)
                            {
                                Manager.CharacterAI.TriggerHappySmile(4.0f);
                            }
                        }
                        else if (!hasSucceededThisSession && mood == CharacterMoodStatus.Neutral &&
                                 headpatProperTotal > properSuccessSeconds)
                        {
                            hasSucceededThisSession = true;
                            CrossFadeAnim3Layer("stand_headpat_happy_loop", "stand_headpat_happy_loop", "stand_headpat_happy_loop", 0.35f);

                            if (Manager.CharacterAI != null)
                            {
                                Manager.CharacterAI.TriggerHappySmile(4.0f);
                            }
                        }
                    }
                }
            }
            else
            {
                tooSlowDuration += dt;
                speedFeedback = (headpatProperTotal > 0f || tooSlowDuration > 0.5f) ? "Too Slow" : "Idle";
                performanceScore = Mathf.MoveTowards(performanceScore, 35f, dt * 15f);

                if (tooSlowDuration > 1.2f)
                {
                    moodScore = Mathf.Clamp(moodScore - dt * tooSlowMoodLossPerSec, 0f, 120f);
                }

                // If Angry (e.g. at 0) and player isn't moving/petting properly, brush away
                if (MoodStatus == CharacterMoodStatus.Angry && !isTired && headpatBlend >= 0.8f)
                {
                    angryIdleDuration += dt;
                    if (angryIdleDuration >= angryIdleBrushAwaySeconds)
                    {
                        StopHeadpat(GetAngryClimaxState(), 1.2f);
                        return;
                    }
                }

                headpatProper = Mathf.Max(headpatProper - dt * 4.0f * headpatProperCooldownMult, 0f);
                if (headpatProper == 0f && headpatRoughness == 0f && (headpatProperTotal > 0f || tooSlowDuration > 1.5f))
                {
                    if (Time.time - lastHeadpatIdleSadTime > 3.5f && !isTired && MoodStatus != CharacterMoodStatus.Angry)
                    {
                        lastHeadpatIdleSadTime = Time.time;
                        string sadState = IsHandOnLeftSide() ? "stand_headpat_happy_idle_sad_left" : "stand_headpat_happy_idle_sad_right";
                        CrossFadeAnim3Layer(sadState, sadState, sadState, 0.35f);
                        pendingLoopAnimState = "stand_headpat_happy_loop";
                        pendingLoopTransitionAt = Time.time + 1.5f;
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
            float verticalOffset = Vector3.Dot(sourceTargetBone.position - headCenter, Manager.transform.up);

            bool isKbHand = DesktopHandDriver.Instance != null &&
                            DesktopHandDriver.Instance.isActiveAndEnabled &&
                            (activeHand == DesktopHandDriver.Instance.leftHandGrab ||
                             activeHand == DesktopHandDriver.Instance.rightHandGrab);

            float activeContactMargin = isKbHand ? Mathf.Max(headContactReleaseMargin, kbReleaseMargin) : headContactReleaseMargin;
            float activeFallbackMargin = isKbHand ? Mathf.Max(releaseDistanceMargin, kbReleaseMargin) : releaseDistanceMargin;

            bool hasSurfaceCollision = activeHandSurfaceCollision != null && activeHandSurfaceCollision.IsInitialized;
            bool isTouchingHead = hasSurfaceCollision
                ? activeHandSurfaceCollision.IsTouchingHead(this, activeContactMargin)
                : (currentHeadDistance <= headWorldRadius + activeFallbackMargin);

            bool liftedAboveKb = isKbHand && verticalOffset > headWorldRadius + kbLiftReleaseHeight;

            if ((!isTouchingHead || liftedAboveKb) && (Time.time - headpatStartTime >= 0.12f || headpatBlend >= 0.99f))
            {
                // Exiting from above is clean and immediate; lateral exit has a brief tolerance window
                if (verticalOffset > headWorldRadius * 0.5f)
                {
                    StopHeadpat(GetEarlyInterruptState(), 0.25f);
                    return;
                }

                lateralExitTimer += Time.deltaTime;
                float exitTolerance = isKbHand ? Mathf.Max(lateralExitToleranceSeconds, 0.16f) : lateralExitToleranceSeconds;
                if (lateralExitTimer >= exitTolerance)
                {
                    StopHeadpat(GetEarlyInterruptState(), 0.25f);
                    return;
                }
            }
            else
            {
                lateralExitTimer = 0f;
            }

            // Exit if the player's hand drops well below the head (using upright character up, not tilting headBone.up)
            if (verticalOffset < -0.15f && headpatBlend >= 0.99f)
            {
                StopHeadpat(GetEarlyInterruptState(), 0.25f);
                return;
            }

            Vector3 headToSource = sourceTargetBone.position - headCenter;
            if (headToSource.sqrMagnitude < 0.0001f) headToSource = HeadpatRegionAxisWorld;
            headToSource.Normalize();

            Vector3 regionAxis = HeadpatRegionAxisWorld;
            float upDot = Vector3.Dot(headToSource, regionAxis);

            bool isPenetrating = currentHeadDistance < headWorldRadius;
            bool shouldMagnetizeKb = isKbHand && !isPenetrating && upDot >= 0.25f &&
                                     currentHeadDistance <= headWorldRadius + kbMagnetismMargin;

            // Only push the hand outward if it penetrates inside the head sphere (or pull gently in KB magnetism mode)
            if (!isPenetrating && !shouldMagnetizeKb)
            {
                return;
            }

            // Clamp penetrating projection strictly to the upper/front headpat hemisphere so the hand never clips through the underside
            if (isPenetrating && upDot < 0.25f)
            {
                Vector3 horiz = Vector3.ProjectOnPlane(headToSource, regionAxis);
                if (horiz.sqrMagnitude < 0.0001f) horiz = Manager.transform.forward;
                headToSource = (horiz.normalized * 0.9682f + regionAxis * 0.25f).normalized;
            }

            // Keep the player's natural hand orientation from DesktopHandDriver / VR without flipping
            Vector3 targetBonePos = headCenter + headToSource * headWorldRadius;
            Vector3 targetWristPos = sourceWrist.position + (targetBonePos - sourceTargetBone.position);

            float pullWeight = isPenetrating ? headpatBlend : (headpatBlend * kbMagnetismStrength);
            sourceWrist.position = Vector3.LerpUnclamped(sourceWrist.position, targetWristPos, pullWeight);
        }

        private void ApplyReceiveHeadpatIK()
        {
            Vector3 rawTargetPos = activeHand.EffectiveTargetBone.position;
            float alpha = headTrackSmoothingSeconds > 0.001f ? Mathf.Clamp01(Time.deltaTime / headTrackSmoothingSeconds) : 1f;
            smoothedIkHandPos = Vector3.Lerp(smoothedIkHandPos, rawTargetPos, alpha);

            Vector3 targetPos = smoothedIkHandPos;
            Vector3 rawLocalTargetPos = headBone.InverseTransformPoint(targetPos) * headpatBlend;

            if (rawLocalTargetPos.y < -1.0f)
            {
                StopHeadpat(GetEarlyInterruptState(), 0.25f);
                return;
            }

            Vector3 headCenter = HeadCenterWorld;
            Vector3 toHandFromCenter = targetPos - headCenter;
            float distFromCenter = toHandFromCenter.magnitude;
            if (distFromCenter < 0.0001f) return;

            Vector3 regionAxis = HeadpatRegionAxisWorld;
            Vector3 dirFromCenter = toHandFromCenter / distFromCenter;
            float angleDeg = Vector3.Angle(regionAxis, dirFromCenter);
            float excessDeg = Mathf.Max(0f, angleDeg - headTrackDeadzoneAngleDeg);
            if (excessDeg <= 0.001f)
            {
                // Hand is within the admissible cone at the headpat region — no extra head/neck tilt needed
                return;
            }

            Vector3 effectiveDir = Vector3.RotateTowards(regionAxis, dirFromCenter, excessDeg * Mathf.Deg2Rad, 0f);
            Vector3 effectiveTargetPos = headCenter + effectiveDir * distFromCenter;
            Vector3 localTargetPos = headBone.InverseTransformPoint(effectiveTargetPos) * headpatBlend;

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

            Quaternion targetHeadRot = Quaternion.FromToRotation(regionAxis, effectiveDir) * headBone.rotation;
            headBone.rotation = Quaternion.RotateTowards(
                headBone.rotation,
                Quaternion.LerpUnclamped(headBone.rotation, targetHeadRot, neckBlend),
                50f
            );
        }

        private void SetCharacterCollisionIgnored(Collider primaryHandCollider, bool ignore)
        {
            if (ignore)
            {
                ignoredCharacterColliders.Clear();
                ignoredHandColliders.Clear();
                if (Manager == null || activeHand == null) return;

                foreach (var hc in activeHand.GetComponentsInChildren<Collider>(true))
                {
                    if (hc != null && !hc.isTrigger) ignoredHandColliders.Add(hc);
                }
                if (primaryHandCollider != null && !primaryHandCollider.isTrigger && !ignoredHandColliders.Contains(primaryHandCollider))
                {
                    ignoredHandColliders.Add(primaryHandCollider);
                }

                foreach (var col in Manager.GetComponentsInChildren<Collider>(true))
                {
                    if (col != null && !col.isTrigger)
                    {
                        ignoredCharacterColliders.Add(col);
                        foreach (var hc in ignoredHandColliders)
                        {
                            if (hc != col) Physics.IgnoreCollision(hc, col, true);
                        }
                    }
                }
            }
            else
            {
                foreach (var hc in ignoredHandColliders)
                {
                    if (hc == null) continue;
                    foreach (var col in ignoredCharacterColliders)
                    {
                        if (col != null && hc != col)
                        {
                            Physics.IgnoreCollision(hc, col, false);
                        }
                    }
                }
                ignoredCharacterColliders.Clear();
                ignoredHandColliders.Clear();
            }
        }

        private void CrossFadeAnim3Layer(string layer0State, string layer1State, string layer2State, float transitionDuration)
        {
            currentAnimState = layer0State ?? "None";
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

        private bool TryGetHeadPreviewGeometry(
            out Transform resolvedHeadBone,
            out Vector3 collisionCenter, out float collisionRadius,
            out Vector3 zoneCenter, out float triggerRadius)
        {
            resolvedHeadBone = null;
            collisionCenter = Vector3.zero;
            collisionRadius = defaultSphereRadius;
            zoneCenter = Vector3.zero;
            triggerRadius = defaultSphereRadius + triggerRadiusPadding;

            Transform hb = headBone;
            if (hb == null)
            {
                var mgr = Manager != null ? Manager : GetComponentInParent<CharacterInteractionManager>();
                if (mgr != null && mgr.Animator != null && mgr.Animator.isHuman)
                    hb = mgr.Animator.GetBoneTransform(HumanBodyBones.Head);
                if (hb == null)
                {
                    var ai = GetComponentInParent<CharacterAI>();
                    if (ai != null) hb = ai.headBone;
                }
            }
            if (hb == null) return false;
            resolvedHeadBone = hb;

            if (headpatZoneCollider != null)
            {
                zoneCenter = headpatZoneCollider.transform.TransformPoint(headpatZoneCollider.center);
                float baseR = HeadSurfaceWorldRadius;
                collisionCenter = zoneCenter + hb.TransformVector(headCollisionLocalOffset);
                collisionRadius = headCollisionRadiusOverride > 0.001f ? headCollisionRadiusOverride : baseR;
                triggerRadius = baseR + triggerRadiusPadding;
                return true;
            }

            float s = Mathf.Max(0.0001f, Mathf.Abs(hb.lossyScale.x));
            zoneCenter = hb.TransformPoint(defaultLocalCenter / s);
            collisionCenter = zoneCenter + hb.TransformVector(headCollisionLocalOffset);
            collisionRadius = headCollisionRadiusOverride > 0.001f ? headCollisionRadiusOverride : defaultSphereRadius;
            triggerRadius = defaultSphereRadius + triggerRadiusPadding;
            return true;
        }

        private void OnDrawGizmos()
        {
            if (!drawHeadCollisionGizmo || drawGizmoOnlyWhenSelected) return;
            DrawHeadGizmos(selected: false);
        }

        private void OnDrawGizmosSelected()
        {
            if (!drawHeadCollisionGizmo) return;
            DrawHeadGizmos(selected: true);
        }

        private void DrawHeadGizmos(bool selected)
        {
            if (!TryGetHeadPreviewGeometry(out Transform hb, out Vector3 colCenter, out float colRadius, out Vector3 zoneCenter, out float trigRadius))
                return;

            Color baseCol = IsActive
                ? new Color(0.25f, 1f, 0.45f, 1f)
                : (selected ? new Color(0.15f, 0.9f, 1f, 1f) : new Color(0.15f, 0.9f, 1f, 0.45f));

            Gizmos.color = baseCol;
            Gizmos.DrawWireSphere(colCenter, colRadius);

            Color fillCol = baseCol;
            fillCol.a = selected ? 0.12f : 0.04f;
            Gizmos.color = fillCol;
            Gizmos.DrawSphere(colCenter, colRadius);

            // Draw the 20° forward headpat axis and 45° admissible cone cap on the sphere
            Vector3 regionAxis = GetHeadpatRegionAxis(hb);
            float coneAlpha = selected ? 0.95f : 0.45f;

            if (selected)
            {
                // Reference headBone.up ray so the forward tilt angle is easy to verify
                Gizmos.color = new Color(1f, 1f, 1f, 0.45f);
                Gizmos.DrawLine(colCenter, colCenter + hb.up * colRadius);
            }

            // 20° forward headpat region center axis
            Gizmos.color = new Color(1f, 0.65f, 0.1f, coneAlpha);
            Gizmos.DrawLine(colCenter, colCenter + regionAxis * colRadius);

            // 45° cone cap ring on the head collision sphere
            float coneRad = Mathf.Clamp(headTrackDeadzoneAngleDeg, 0f, 89.9f) * Mathf.Deg2Rad;
            Vector3 capCenter = colCenter + regionAxis * (colRadius * Mathf.Cos(coneRad));
            float capRadius = colRadius * Mathf.Sin(coneRad);

            Vector3 tangentA = Vector3.Cross(regionAxis, hb.right);
            if (tangentA.sqrMagnitude < 0.0001f) tangentA = Vector3.Cross(regionAxis, Vector3.right);
            tangentA.Normalize();
            Vector3 tangentB = Vector3.Cross(regionAxis, tangentA).normalized;

            Gizmos.color = new Color(0.3f, 1f, 0.35f, coneAlpha);
            const int segments = 24;
            Vector3 prevPoint = capCenter + tangentA * capRadius;
            for (int i = 1; i <= segments; i++)
            {
                float angle = (i / (float)segments) * Mathf.PI * 2f;
                Vector3 nextPoint = capCenter + (tangentA * Mathf.Cos(angle) + tangentB * Mathf.Sin(angle)) * capRadius;
                Gizmos.DrawLine(prevPoint, nextPoint);
                prevPoint = nextPoint;
            }

            if (selected)
            {
                // 4 cone boundary rays from sphere center to the cap perimeter
                for (int i = 0; i < 4; i++)
                {
                    float angle = i * (Mathf.PI * 0.5f);
                    Vector3 rimPoint = capCenter + (tangentA * Mathf.Cos(angle) + tangentB * Mathf.Sin(angle)) * capRadius;
                    Gizmos.DrawLine(colCenter, rimPoint);
                }

                // Center crosshair for precise offset alignment
                Gizmos.color = Color.yellow;
                float cross = 0.02f;
                Gizmos.DrawLine(colCenter - Vector3.right * cross, colCenter + Vector3.right * cross);
                Gizmos.DrawLine(colCenter - Vector3.up * cross, colCenter + Vector3.up * cross);
                Gizmos.DrawLine(colCenter - Vector3.forward * cross, colCenter + Vector3.forward * cross);

                // Outer headpat trigger shell
                Gizmos.color = new Color(1f, 0.35f, 0.85f, 0.45f);
                Gizmos.DrawWireSphere(zoneCenter, trigRadius);
            }
        }
    }
}
