using UnityEngine;

/// <summary>
/// Controls hand animations via Animator clip playback + code-driven finger bone curling.
/// 
/// Architecture:
/// - Animator plays hold clips (holdBag, holdKnife, etc.) via Play() — no parameters needed.
/// - When NOT holding: finger bones are driven by code in LateUpdate:
///   * VR: grip → thumb/middle/ring/pinky curl, trigger → index curl
///   * Gestures override finger pose entirely (point, wave, come, present, headpat, poke)
/// - When HOLDING: the Animator's hold clip drives finger bones, code does not override.
///
/// Replicates old OpenViva's FingerAnimator + HandAnimationSystem with code-driven poses
/// since the new project has no gesture animation clips.
/// </summary>
[DefaultExecutionOrder(200)]
public class HandAnimator : MonoBehaviour
{
    public enum Gesture
    {
        None,
        Point,
        Wave,
        Come,
        PresentRight,
        PresentLeft,
        Headpat,
        HeadpatScrub,
        Poke,
        ThumbsUp,
        Fist,
        Pinch
    }

    [Header("References")]
    public Animator handAnimator;
    public HandGrabSystem grabSystem;
    public bool isLeftHand;

    [Header("Bone Surface Collision")]
    [Tooltip("Enable bone-accurate palm and per-finger conforming against walls, heads, and held items")]
    public bool enableBoneCollision = true;

    [Header("Finger Bones")]
    [Tooltip("5 fingers × 3 bones = 15. Order: thumb(3), index(3), middle(3), ring(3), pinky(3)")]
    public Transform[] fingerBones = new Transform[15];
    public Transform wrist;

    [Header("Pose Blending")]
    public float poseBlendSpeed = 10f;
    [Tooltip("Max curl angle per joint in degrees")]
    public float maxCurlAngle = 90f;
    [Tooltip("Thumb max curl (less than fingers)")]
    public float thumbMaxCurl = 60f;

    [Header("Thumb Curl Opposition")]
    [Tooltip("Thumb 1 pitch angle at full curl in degrees")]
    public float thumb1CurlPitch = -22f;
    [Tooltip("Thumb 1 yaw (opposition) angle at full curl in degrees (sweeps across palm)")]
    public float thumb1CurlYaw = 75f;
    [Tooltip("Thumb 1 roll angle at full curl in degrees")]
    public float thumb1CurlRoll = -28f;
    [Tooltip("Thumb 2 flexion angle at full curl in degrees")]
    public float thumb2CurlFlex = 38f;
    [Tooltip("Thumb 3 flexion angle at full curl in degrees")]
    public float thumb3CurlFlex = 32f;

    [Header("Thumbs Up Calibration")]
    [Tooltip("Thumb 1 pitch in ThumbsUp pose")]
    public float thumbsUpPitch = -18f;
    [Tooltip("Thumb 1 yaw in ThumbsUp pose")]
    public float thumbsUpYaw = 16f;
    [Tooltip("Thumb 1 roll (upward abduction) in ThumbsUp pose")]
    public float thumbsUpRoll = 24f;
    [Tooltip("Thumb 2 pitch in ThumbsUp pose")]
    public float thumbsUpJoint2 = -4f;
    [Tooltip("Thumb 3 pitch in ThumbsUp pose")]
    public float thumbsUpJoint3 = -8f;

    [Header("Finger Convergence")]
    [Tooltip("Degree to which fingers cup/converge inward when curling into a fist")]
    public float fingerConvergence = 1.0f;

    // Current grip/trigger from VR controller (0-1)
    float currentGrip;
    float currentTrigger;
    float targetGrip;
    float targetTrigger;

    // Hold state
    bool isHolding;
    bool isPinchHold;

    // Gesture state
    Gesture currentGesture = Gesture.None;
    float gestureTime;
    float gestureDuration;

    // Gesture blend weights for special thumb/finger poses
    float currentThumbsUpBlend;
    float currentPinchBlend;
    float currentPointBlend;

    // Rest pose (captured at startup)
    Quaternion[] restPose = new Quaternion[15];
    bool hasRestPose;

    // Smoothed finger curls (0=rest, 1=fully curled)
    float[] currentFingerCurls = new float[5];
    float[] targetFingerCurls = new float[5];
    float[] resolvedFingerCurls = new float[5];
    float[] scratchBaseCurls = new float[5];
    HandSurfaceCollision surfaceCollision;

    public bool HasRestPose => hasRestPose;
    public Quaternion GetRestRotation(int index) =>
        (restPose != null && index >= 0 && index < restPose.Length) ? restPose[index] : Quaternion.identity;

    [Header("Wall Contact Flattening")]
    [Tooltip("How much fingers flatten against a wall (0=normal, 1=fully flat against surface)")]
    [Range(0f, 1f)]
    public float wallContactAmount = 0f;
    float currentWallContact = 0f;
    public float wallFlattenSpeed = 10f;
    [Tooltip("Thumb 1 pitch uncurl angle in degrees (Blender X -0.15 rad = -8.6 deg)")]
    public float thumb1Pitch = -8.6f;
    [Tooltip("Thumb 1 spread/abduction angle in degrees (Blender Z 0.25 rad = 14.3 deg)")]
    public float thumb1Spread = 14.3f;
    [Tooltip("Thumb 3 tip flatten angle in degrees (Blender X -0.1 rad = -5.7 deg)")]
    public float thumb3Pitch = -5.7f;

    [Header("Anatomical Limits (Collision & Wall Flatten)")]
    [Tooltip("Max outward curl past rest pose for fingers 1-4 (0 = strict Blender flat rest pose)")]
    [Range(-0.08f, 0f)]
    public float minFingerExtendCurl = 0f;
    [Tooltip("Max weight toward the Blender flat-thumb pose (thumb1Pitch / thumb1Spread / thumb3Pitch)")]
    [Range(0f, 1f)]
    public float maxThumbRetractWeight = 1f;
    [Tooltip("Max inward curl when collision forces fingers 1-4 to bend innards")]
    [Range(0f, 1f)]
    public float maxFingerCollisionCurl = 0.65f;
    [Tooltip("Max inward curl when collision forces the thumb to bend innards")]
    [Range(0f, 0.85f)]
    public float maxThumbCollisionCurl = 0.55f;

    [Header("Idle Life / Organic Breathing")]
    [Tooltip("Enable subtle organic breathing & micro-motion when idle (feels alive without importing incompatible FBX clips)")]
    public bool enableIdleLife = true;
    public float idleBreathSpeed = 1.6f;
    [Tooltip("Subtle curl variation (0.05 = ~4.5 degrees gentle breathing flexion)")]
    public float idleBreathAmount = 0.06f;

    void Awake()
    {
        if (wrist == null)
            wrist = transform;
        if (handAnimator == null)
            handAnimator = GetComponent<Animator>();
        AutoFindFingerBones();
        SaveRestPose();
    }

    void Start()
    {
        AutoFindFingerBones();
        if (!hasRestPose)
            SaveRestPose();

        EnsureSurfaceCollisionInitialized();
    }

    void EnsureSurfaceCollisionInitialized()
    {
        if (grabSystem == null)
            grabSystem = GetComponentInParent<HandGrabSystem>();

        if (!enableBoneCollision || !hasRestPose) return;

        if (surfaceCollision == null)
            surfaceCollision = GetComponent<HandSurfaceCollision>() ?? gameObject.AddComponent<HandSurfaceCollision>();

        if (surfaceCollision != null && !surfaceCollision.IsInitialized)
            surfaceCollision.Initialize(this, grabSystem);
    }

    void Update()
    {
        // Smooth blend grip/trigger values
        currentGrip = Mathf.MoveTowards(currentGrip, targetGrip, poseBlendSpeed * Time.deltaTime);
        currentTrigger = Mathf.MoveTowards(currentTrigger, targetTrigger, poseBlendSpeed * Time.deltaTime);

        // Advance gesture timer
        if (currentGesture != Gesture.None)
        {
            gestureTime += Time.deltaTime;
            // Auto-expire timed gestures (wave, come)
            if (gestureDuration > 0f && gestureTime >= gestureDuration)
            {
                currentGesture = Gesture.None;
            }
        }

        // Determine target curls for fingers
        if (currentGesture != Gesture.None)
            EvaluateGestureTargets();
        else
            EvaluateGripTriggerTargets();

        // Smooth gesture blend weights
        float targetThumbsUp = (currentGesture == Gesture.ThumbsUp) ? 1f : 0f;
        float targetPinch = (currentGesture == Gesture.Pinch || isPinchHold) ? 1f : 0f;
        float targetPoint = (currentGesture == Gesture.Point || currentGesture == Gesture.Poke) ? 1f : 0f;

        currentThumbsUpBlend = Mathf.MoveTowards(currentThumbsUpBlend, targetThumbsUp, poseBlendSpeed * Time.deltaTime);
        currentPinchBlend = Mathf.MoveTowards(currentPinchBlend, targetPinch, poseBlendSpeed * Time.deltaTime);
        currentPointBlend = Mathf.MoveTowards(currentPointBlend, targetPoint, poseBlendSpeed * Time.deltaTime);

        // Smoothly interpolate current curls towards targets
        for (int i = 0; i < 5; i++)
        {
            currentFingerCurls[i] = Mathf.MoveTowards(currentFingerCurls[i], targetFingerCurls[i], poseBlendSpeed * Time.deltaTime);
        }

        // Smooth blend wall contact flattening
        currentWallContact = Mathf.MoveTowards(currentWallContact, wallContactAmount, wallFlattenSpeed * Time.deltaTime);
    }

    void LateUpdate()
    {
        if (!hasRestPose || fingerBones == null || fingerBones.Length < 15) return;
        if (fingerBones[0] == null) return;

        if (enableBoneCollision && (surfaceCollision == null || !surfaceCollision.IsInitialized))
        {
            EnsureSurfaceCollisionInitialized();
        }

        // When holding a pinch item (or when no AnimatorController drives hold clips), drive procedural grip curl
        // before HandSurfaceCollision wraps fingers onto the held object's colliders
        if (isHolding)
        {
            if (isPinchHold)
            {
                ApplyFingerCurl(0, 0.45f); // thumb
                ApplyFingerCurl(1, 0.50f); // index
                ApplyFingerCurl(2, 0.25f); // middle (relaxed, not closed)
                ApplyFingerCurl(3, 0.20f); // ring (relaxed, not closed)
                ApplyFingerCurl(4, 0.15f); // pinky (relaxed, not closed)
            }
            else if (handAnimator == null || handAnimator.runtimeAnimatorController == null)
            {
                ApplyFingerCurl(0, 0.55f);
                ApplyFingerCurl(1, 0.72f);
                ApplyFingerCurl(2, 0.72f);
                ApplyFingerCurl(3, 0.72f);
                ApplyFingerCurl(4, 0.72f);
            }

            if (enableBoneCollision && surfaceCollision != null && grabSystem != null)
            {
                surfaceCollision.SyncOpenCurlState(currentFingerCurls);
                surfaceCollision.SolveHeldObjectFingers(grabSystem.HeldItemColliders, Time.deltaTime);
            }
            return;
        }

        if (surfaceCollision != null)
        {
            surfaceCollision.ResetHeldState();
        }

        bool hasGesture = currentGesture != Gesture.None;
        bool hasVrInput = currentGrip > 0.01f || currentTrigger > 0.01f;
        bool hasWallContact = currentWallContact > 0.005f;
        bool hasProceduralCurls = hasGesture || hasVrInput || enableIdleLife;

        if (enableBoneCollision && surfaceCollision != null && surfaceCollision.IsInitialized)
        {
            bool isInHeadpat = grabSystem != null && grabSystem.IsInCharacterInteraction;
            surfaceCollision.BeginOpenHandFrame(isInHeadpat, Time.deltaTime);

            for (int f = 0; f < 5; f++)
            {
                float c = hasProceduralCurls ? currentFingerCurls[f] : 0f;
                if (hasWallContact && !isInHeadpat) c = Mathf.Lerp(c, 0f, currentWallContact);
                scratchBaseCurls[f] = c;
            }

            surfaceCollision.SolveOpenHandFingers(scratchBaseCurls, Time.deltaTime, resolvedFingerCurls, out bool anyDeviatesFromDesired);

            if (hasProceduralCurls || anyDeviatesFromDesired)
            {
                for (int f = 0; f < 5; f++)
                {
                    ApplyFingerCurl(f, resolvedFingerCurls[f]);
                }
            }
            return;
        }

        // Legacy fallback when bone collision is disabled
        if (hasProceduralCurls)
        {
            for (int f = 0; f < 5; f++)
            {
                ApplyFingerCurl(f, currentFingerCurls[f]);
            }
        }

        if (hasWallContact)
        {
            ApplyWallFlatten(currentWallContact);
        }
    }

    #region Public API

    /// <summary>Set the grip amount (0=open, 1=fist). VR controller input.</summary>
    public void SetGrip(float value)
    {
        targetGrip = Mathf.Clamp01(value);
    }

    /// <summary>Set the trigger/index finger amount (0=extended, 1=curled). VR controller input.</summary>
    public void SetTrigger(float value)
    {
        targetTrigger = Mathf.Clamp01(value);
    }

    /// <summary>Set wall contact amount (0=normal, 1=fully flat against wall).</summary>
    public void SetWallContact(float amount)
    {
        wallContactAmount = Mathf.Clamp01(amount);
    }

    /// <summary>Play the appropriate hold animation for a grabbed item.</summary>
    public void SetHoldPose(GrabbableItem item)
    {
        if (item == null) { ClearHoldPose(); return; }

        isHolding = true;
        isPinchHold = item.IsPinchItem;

        if (handAnimator != null)
        {
            string clipName = GetHoldClipName(item.holdPose);
            if (!string.IsNullOrEmpty(clipName))
                handAnimator.Play(clipName, 0, 0f);
        }
    }

    /// <summary>Directly play a hold clip by name (e.g. holdKnife, holdBag) without needing a GrabbableItem.</summary>
    public void PlayHoldClip(string clipName)
    {
        isHolding = true;
        isPinchHold = false;
        currentGesture = Gesture.None;

        if (handAnimator != null && !string.IsNullOrEmpty(clipName))
            handAnimator.Play(clipName, 0, 0f);
    }

    /// <summary>Return to idle hand pose.</summary>
    public void ClearHoldPose()
    {
        isHolding = false;
        isPinchHold = false;
        currentGesture = Gesture.None;

        if (handAnimator != null)
            handAnimator.Play("handIdle", 0, 0f);
    }

    /// <summary>Start a gesture. Duration=0 means hold until ClearGesture/other gesture.</summary>
    public void PlayGesture(Gesture gesture, float duration = 0f)
    {
        if (isHolding) return; // Can't gesture while holding
        currentGesture = gesture;
        gestureTime = 0f;
        gestureDuration = duration;

        // Play idle animation as base — fingers will be overridden in LateUpdate
        if (handAnimator != null)
            handAnimator.Play("handIdle", 0, 0f);
    }

    /// <summary>Stop current gesture, return to grip/trigger-driven pose.</summary>
    public void ClearGesture()
    {
        currentGesture = Gesture.None;
    }

    /// <summary>Get current gesture.</summary>
    public Gesture CurrentGesture => currentGesture;

    /// <summary>Is the hand currently holding an item?</summary>
    public bool IsHolding => isHolding;

    /// <summary>
    /// Play a momentary pinch pose for a fraction of a second (e.g. for lighting/snuffing a candle),
    /// then auto-release smoothly back to resting pose.
    /// </summary>
    public void PlayPinchMomentary(float duration = 0.35f)
    {
        if (isHolding) return;
        PlayGesture(Gesture.Pinch, duration);
    }

    #endregion

    #region Finger Curling

    /// <summary>Set target finger curls based on VR grip/trigger or organic idle breathing.</summary>
    void EvaluateGripTriggerTargets()
    {
        if (currentGrip > 0.01f || currentTrigger > 0.01f)
        {
            targetFingerCurls[0] = currentGrip * 0.85f;
            targetFingerCurls[1] = currentTrigger;
            targetFingerCurls[2] = currentGrip;
            targetFingerCurls[3] = currentGrip;
            targetFingerCurls[4] = currentGrip;
        }
        else if (enableIdleLife)
        {
            // Organic alive breathing & micro-motion for idle hands
            float t = Time.time * idleBreathSpeed + (isLeftHand ? 0.7f : 0f);
            float[] phaseOffsets = { 0.0f, 0.25f, 0.45f, 0.65f, 0.85f };

            for (int f = 0; f < 5; f++)
            {
                float wave = Mathf.Sin(t + phaseOffsets[f]);
                targetFingerCurls[f] = Mathf.Clamp01(0.02f + (wave * 0.5f + 0.5f) * idleBreathAmount);
            }
        }
        else
        {
            for (int f = 0; f < 5; f++)
            {
                targetFingerCurls[f] = 0f;
            }
        }
    }

    /// <summary>Set target finger curls based on active gesture.</summary>
    void EvaluateGestureTargets()
    {
        switch (currentGesture)
        {
            case Gesture.Point:
            case Gesture.Poke:
                // Index extended (0), others curled (1), thumb wrapped across middle finger
                targetFingerCurls[0] = 0.75f;
                targetFingerCurls[1] = 0f;
                targetFingerCurls[2] = 1f;
                targetFingerCurls[3] = 1f;
                targetFingerCurls[4] = 1f;
                break;

            case Gesture.Wave:
                float wave = Mathf.Sin(gestureTime * 6f) * 0.15f;
                targetFingerCurls[0] = Mathf.Clamp01(0.1f + wave);
                targetFingerCurls[1] = Mathf.Clamp01(0.05f + wave * 0.8f);
                targetFingerCurls[2] = Mathf.Clamp01(0.05f + wave);
                targetFingerCurls[3] = Mathf.Clamp01(0.05f - wave * 0.5f);
                targetFingerCurls[4] = Mathf.Clamp01(0.1f - wave);
                break;

            case Gesture.Come:
                float beck = (Mathf.Sin(gestureTime * 5f) + 1f) * 0.5f;
                targetFingerCurls[0] = 0.4f;
                targetFingerCurls[1] = beck;
                targetFingerCurls[2] = beck * 0.8f;
                targetFingerCurls[3] = 0.65f;
                targetFingerCurls[4] = 0.75f;
                break;

            case Gesture.PresentRight:
            case Gesture.PresentLeft:
                targetFingerCurls[0] = 0.15f;
                targetFingerCurls[1] = 0f;
                targetFingerCurls[2] = 0f;
                targetFingerCurls[3] = 0f;
                targetFingerCurls[4] = 0.05f;
                break;

            case Gesture.Headpat:
                targetFingerCurls[0] = 0.10f;
                targetFingerCurls[1] = 0.16f;
                targetFingerCurls[2] = 0.20f;
                targetFingerCurls[3] = 0.20f;
                targetFingerCurls[4] = 0.22f;
                break;

            case Gesture.HeadpatScrub:
                float scrub = Mathf.Sin(gestureTime * 8f) * 0.08f;
                targetFingerCurls[0] = Mathf.Clamp01(0.08f + scrub);
                targetFingerCurls[1] = Mathf.Clamp01(0.12f + scrub);
                targetFingerCurls[2] = Mathf.Clamp01(0.15f + scrub);
                targetFingerCurls[3] = Mathf.Clamp01(0.15f - scrub);
                targetFingerCurls[4] = Mathf.Clamp01(0.18f - scrub);
                break;

            case Gesture.ThumbsUp:
                // All 4 fingers curled into a fist, thumb extended upright via thumbsUpBlend
                targetFingerCurls[0] = 0f;
                targetFingerCurls[1] = 1f;
                targetFingerCurls[2] = 1f;
                targetFingerCurls[3] = 1f;
                targetFingerCurls[4] = 1f;
                break;

            case Gesture.Fist:
                // All 5 fingers curled tight, thumb wraps over index & middle
                targetFingerCurls[0] = 1f;
                targetFingerCurls[1] = 1f;
                targetFingerCurls[2] = 1f;
                targetFingerCurls[3] = 1f;
                targetFingerCurls[4] = 1f;
                break;

            case Gesture.Pinch:
                // Delicate pinch: thumb & index meet, middle/ring/pinky relaxed open
                targetFingerCurls[0] = 0.5f;
                targetFingerCurls[1] = 0.48f;
                targetFingerCurls[2] = 0.22f;
                targetFingerCurls[3] = 0.18f;
                targetFingerCurls[4] = 0.14f;
                break;
        }
    }

    /// <summary>
    /// Computes local rotations for all 3 joints of one finger without mutating scene transforms.
    /// Negative curl on thumb blends toward the calibrated Blender flat-thumb pose (capped by maxThumbRetractWeight);
    /// fingers 1-4 clamp at minFingerExtendCurl (0 = strict flat rest pose).
    /// </summary>
    public void ComputeFingerRotations(int fingerIndex, float curl, out Quaternion q0, out Quaternion q1, out Quaternion q2)
    {
        int baseIndex = fingerIndex * 3;
        q0 = GetRestRotation(baseIndex);
        q1 = GetRestRotation(baseIndex + 1);
        q2 = GetRestRotation(baseIndex + 2);

        if (!hasRestPose || fingerBones == null) return;

        if (fingerIndex == 0)
        {
            if (fingerBones.Length < 3) return;

            if (curl >= 0f)
            {
                ComputeThumbFlexRotations(Mathf.Clamp01(curl), out q0, out q1, out q2);
            }
            else
            {
                float retractWeight = Mathf.Clamp(-curl, 0f, maxThumbRetractWeight);
                ComputeThumbFlexRotations(0f, out Quaternion base0, out Quaternion base1, out Quaternion base2);
                ComputeFlatThumbRotations(out Quaternion flat0, out Quaternion flat1, out Quaternion flat2);
                q0 = Quaternion.Slerp(base0, flat0, retractWeight);
                q1 = Quaternion.Slerp(base1, flat1, retractWeight);
                q2 = Quaternion.Slerp(base2, flat2, retractWeight);
            }
            return;
        }

        // === FINGERS 1 to 4: Index, Middle, Ring, Pinky ===
        // Respect calibrated outward extension limit (default 0 = Blender flat rest pose)
        curl = Mathf.Clamp(curl, minFingerExtendCurl, 1f);
        float posCurl = Mathf.Max(0f, curl);
        for (int j = 0; j < 3; j++)
        {
            int boneIndex = baseIndex + j;
            if (boneIndex >= fingerBones.Length) continue;

            float jointPitchScale = j switch
            {
                0 => 0.72f,
                1 => 1.0f,
                2 => 0.62f,
                _ => 1.0f
            };

            float pitch = maxCurlAngle * jointPitchScale * curl;
            float yaw = 0f;
            float roll = 0f;

            // Convergence / adduction on knuckle (joint 0) only during inward flexion
            if (j == 0 && fingerConvergence > 0.001f && posCurl > 0f)
            {
                float splayAngle = fingerIndex switch
                {
                    1 => -3.5f,  // Index tilts slightly toward middle
                    2 => 0f,     // Middle is center axis
                    3 => 3.0f,   // Ring tilts toward middle
                    4 => 7.5f,   // Pinky tilts toward middle
                    _ => 0f
                };
                roll = (isLeftHand ? splayAngle : -splayAngle) * posCurl * fingerConvergence;
            }

            // Straighten & aim boost for Point gesture on index finger
            if (fingerIndex == 1 && currentPointBlend > 0.001f && j == 0)
            {
                pitch -= 5f * currentPointBlend;
                roll += (isLeftHand ? 3.5f : -3.5f) * currentPointBlend;
            }

            // Precise tip guiding for Pinch on index finger
            if (fingerIndex == 1 && currentPinchBlend > 0.001f && j == 0)
            {
                roll += (isLeftHand ? 5.5f : -5.5f) * currentPinchBlend;
            }

            Quaternion rot = restPose[boneIndex] * Quaternion.Euler(pitch, yaw, roll);
            if (j == 0) q0 = rot;
            else if (j == 1) q1 = rot;
            else q2 = rot;
        }
    }

    void ComputeThumbFlexRotations(float curl, out Quaternion q0, out Quaternion q1, out Quaternion q2)
    {
        float t1Pitch = thumb1CurlPitch * curl;
        float t1Yaw = (isLeftHand ? thumb1CurlYaw : -thumb1CurlYaw) * curl;
        float t1Roll = (isLeftHand ? thumb1CurlRoll : -thumb1CurlRoll) * curl;
        Vector3 t1Euler = new Vector3(t1Pitch, t1Yaw, t1Roll);

        Vector3 t2Euler = new Vector3(thumb2CurlFlex * curl, 0f, 0f);
        Vector3 t3Euler = new Vector3(thumb3CurlFlex * curl, 0f, 0f);

        if (currentThumbsUpBlend > 0.001f)
        {
            Vector3 tu1 = new Vector3(
                thumbsUpPitch,
                isLeftHand ? thumbsUpYaw : -thumbsUpYaw,
                isLeftHand ? thumbsUpRoll : -thumbsUpRoll
            );
            Vector3 tu2 = new Vector3(thumbsUpJoint2, 0f, 0f);
            Vector3 tu3 = new Vector3(thumbsUpJoint3, 0f, 0f);

            t1Euler = Vector3.Lerp(t1Euler, tu1, currentThumbsUpBlend);
            t2Euler = Vector3.Lerp(t2Euler, tu2, currentThumbsUpBlend);
            t3Euler = Vector3.Lerp(t3Euler, tu3, currentThumbsUpBlend);
        }

        if (currentPinchBlend > 0.001f)
        {
            Vector3 p1 = new Vector3(
                -14f,
                isLeftHand ? 50f : -50f,
                isLeftHand ? -14f : 14f
            );
            Vector3 p2 = new Vector3(28f, 0f, 0f);
            Vector3 p3 = new Vector3(24f, 0f, 0f);

            t1Euler = Vector3.Lerp(t1Euler, p1, currentPinchBlend);
            t2Euler = Vector3.Lerp(t2Euler, p2, currentPinchBlend);
            t3Euler = Vector3.Lerp(t3Euler, p3, currentPinchBlend);
        }

        q0 = restPose[0] * Quaternion.Euler(t1Euler);
        q1 = restPose[1] * Quaternion.Euler(t2Euler);
        q2 = restPose[2] * Quaternion.Euler(t3Euler);
    }

    public void ComputeFlatThumbRotations(out Quaternion flat0, out Quaternion flat1, out Quaternion flat2)
    {
        float thumbZ = isLeftHand ? thumb1Spread : -thumb1Spread;
        flat0 = restPose[0] * Quaternion.Euler(thumb1Pitch, 0f, thumbZ);
        flat1 = restPose[1];
        flat2 = restPose[2] * Quaternion.Euler(thumb3Pitch, 0f, 0f);
    }

    /// <summary>Apply smoothed curl to one finger (3 joints) with anatomical joint progression, thumb opposition, and palm convergence.</summary>
    void ApplyFingerCurl(int fingerIndex, float curl)
    {
        if (fingerBones == null) return;
        ComputeFingerRotations(fingerIndex, curl, out Quaternion q0, out Quaternion q1, out Quaternion q2);

        int baseIndex = fingerIndex * 3;
        if (baseIndex < fingerBones.Length && fingerBones[baseIndex] != null)
            fingerBones[baseIndex].localRotation = q0;
        if (baseIndex + 1 < fingerBones.Length && fingerBones[baseIndex + 1] != null)
            fingerBones[baseIndex + 1].localRotation = q1;
        if (baseIndex + 2 < fingerBones.Length && fingerBones[baseIndex + 2] != null)
            fingerBones[baseIndex + 2].localRotation = q2;
    }

    /// <summary>Flatten and extend fingers against a wall surface to prevent clipping (matching Blender reference pose).</summary>
    void ApplyWallFlatten(float weight)
    {
        // 1. Index, Middle, Ring, Pinky (fingers 1 to 4):
        // In Blender, 0,0,0 rotation corresponds to the flat rest pose.
        // Slerp from current curl towards the flat rest pose!
        for (int f = 1; f < 5; f++)
        {
            for (int j = 0; j < 3; j++)
            {
                int boneIndex = f * 3 + j;
                if (boneIndex >= fingerBones.Length || fingerBones[boneIndex] == null) continue;

                fingerBones[boneIndex].localRotation = Quaternion.Slerp(fingerBones[boneIndex].localRotation, restPose[boneIndex], weight);
            }
        }

        // 2. Thumb (finger 0) with user's exact Blender reference pose:
        // thumb1_l: X -0.15 rad (-8.6 deg), Z +0.25 rad (+14.3 deg)
        // thumb1_r: X -0.15 rad (-8.6 deg), Z -0.25 rad (-14.3 deg)
        // thumb2: 0, 0, 0
        // thumb3: X -0.1 rad (-5.7 deg)
        if (fingerBones.Length >= 3 && fingerBones[0] != null && fingerBones[1] != null && fingerBones[2] != null)
        {
            ComputeFlatThumbRotations(out Quaternion flatThumb1, out Quaternion flatThumb2, out Quaternion flatThumb3);
            fingerBones[0].localRotation = Quaternion.Slerp(fingerBones[0].localRotation, flatThumb1, weight);
            fingerBones[1].localRotation = Quaternion.Slerp(fingerBones[1].localRotation, flatThumb2, weight);
            fingerBones[2].localRotation = Quaternion.Slerp(fingerBones[2].localRotation, flatThumb3, weight);
        }
    }

    #endregion

    #region Utility

    public void AutoFindFingerBones()
    {
        if (fingerBones == null || fingerBones.Length < 15)
            fingerBones = new Transform[15];

        bool missingAny = false;
        for (int i = 0; i < 15; i++)
        {
            if (fingerBones[i] == null) { missingAny = true; break; }
        }

        if (missingAny)
        {
            Transform searchRoot = wrist != null ? wrist : transform;

            // 1. Try standard character armature convention (e.g. thumb1_l, index2_l)
            string suffix = isLeftHand ? "_l" : "_r";
            string[] fingers = new string[] { "thumb", "index", "middle", "ring", "pinky" };
            int idx = 0;
            for (int f = 0; f < fingers.Length; f++)
            {
                for (int b = 1; b <= 3; b++)
                {
                    string bName = $"{fingers[f]}{b}{suffix}";
                    Transform bone = FindRecursive(searchRoot, bName);
                    if (bone != null)
                        fingerBones[idx] = bone;
                    idx++;
                }
            }

            // 2. Fallback to Unity XR / OpenXR controller armature convention (e.g. L_IndexProximal, L_ThumbDistal)
            bool stillMissing = false;
            for (int i = 0; i < 15; i++)
            {
                if (fingerBones[i] == null) { stillMissing = true; break; }
            }

            if (stillMissing)
            {
                string pfx = isLeftHand ? "L_" : "R_";
                string[] xriFingers = new string[] { "Thumb", "Index", "Middle", "Ring", "Little" };
                string[] stages = new string[] { "Proximal", "Intermediate", "Distal" };

                int xriIdx = 0;
                for (int f = 0; f < xriFingers.Length; f++)
                {
                    for (int s = 0; s < stages.Length; s++)
                    {
                        string bName = $"{pfx}{xriFingers[f]}{stages[s]}";
                        if (xriFingers[f] == "Thumb")
                        {
                            if (s == 1) bName = $"{pfx}ThumbDistal";
                            else if (s == 2) bName = $"{pfx}ThumbTip";
                        }
                        Transform bone = FindRecursive(searchRoot, bName);
                        if (bone != null)
                            fingerBones[xriIdx] = bone;
                        xriIdx++;
                    }
                }
            }
        }
    }

    Transform FindRecursive(Transform root, string targetName)
    {
        if (root.name.Equals(targetName, System.StringComparison.OrdinalIgnoreCase))
            return root;
        foreach (Transform child in root)
        {
            Transform found = FindRecursive(child, targetName);
            if (found != null) return found;
        }
        return null;
    }

    void SaveRestPose()
    {
        if (fingerBones == null || fingerBones.Length < 15) return;
        bool allPresent = true;
        for (int i = 0; i < 15; i++)
        {
            if (fingerBones[i] != null)
                restPose[i] = fingerBones[i].localRotation;
            else
                allPresent = false;
        }
        hasRestPose = allPresent;
    }

    string GetHoldClipName(GrabbableItem.HoldPose pose)
    {
        return pose switch
        {
            GrabbableItem.HoldPose.Bag => "holdBag",
            GrabbableItem.HoldPose.RubberDucky => "holdRubberDucky",
            GrabbableItem.HoldPose.Peach => "holdPeach",
            GrabbableItem.HoldPose.Strawberry => "holdStrawberry",
            GrabbableItem.HoldPose.Cantaloupe => "holdCantaloupe",
            GrabbableItem.HoldPose.Blueberry => "holdBlueberry",
            GrabbableItem.HoldPose.Wheat => "holdWheat",
            GrabbableItem.HoldPose.Flashlight => "holdFlashlight",
            GrabbableItem.HoldPose.Egg => "holdEgg",
            GrabbableItem.HoldPose.FlourJar => "holdFlourJar",
            GrabbableItem.HoldPose.Knife => "holdKnife",
            GrabbableItem.HoldPose.Lantern => "holdLantern",
            GrabbableItem.HoldPose.MilkCanister => "holdMilkCanister",
            GrabbableItem.HoldPose.MixingBowl => "holdMixingBowl",
            GrabbableItem.HoldPose.MixingSpoon => "holdMixingSpoon",
            GrabbableItem.HoldPose.Mortar => "holdMortar",
            GrabbableItem.HoldPose.Pestle => "holdPestle",
            GrabbableItem.HoldPose.Pot => "holdPot",
            GrabbableItem.HoldPose.Soap => "holdSoap",
            GrabbableItem.HoldPose.Towel => "holdTowel",
            _ => "holdFlashlight"
        };
    }

    #endregion
}
