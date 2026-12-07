#if UNITY_EDITOR || UNITY_STANDALONE_WIN

using UnityEngine;

/// <summary>
/// Desktop hand driver with smooth camera acceleration tracking, viewmodel inertia sway,
/// movement bobbing, and authentic PhysX wall collision.
/// 
/// Completely eliminates hand model shaking/jittering when walking or running by synchronizing
/// visual hand transforms directly with camera space in LateUpdate (after character movement and camera rotation).
/// Uses the physical hand Rigidbody to detect wall collisions naturally through PhysX contact resolution,
/// smoothly stopping hands at wall surfaces without teleporting or clipping.
/// </summary>
[DefaultExecutionOrder(100)]
public class DesktopHandDriver : MonoBehaviour
{
    [Header("Camera")]
    public Transform cameraTransform;

    [Header("Hand Systems (Physics Hands in Scene Root)")]
    public HandGrabSystem leftHandGrab;
    public HandGrabSystem rightHandGrab;

    [Header("Wrist Bones (visual mesh follows camera + dynamics via LateUpdate)")]
    public Transform leftWristBone;
    public Transform rightWristBone;

    [Header("Resting Offsets (Camera Space)")]
    [Tooltip("Camera-local position offset for left hand")]
    public Vector3 leftRestOffset = new Vector3(-0.16f, -0.18f, 0.48f);
    [Tooltip("Camera-local position offset for right hand")]
    public Vector3 rightRestOffset = new Vector3(0.16f, -0.18f, 0.48f);
    [Tooltip("Camera-local Euler rotation for left hand")]
    public Vector3 leftRestEuler = new Vector3(7.2f, -106.1f, -55.03f);
    [Tooltip("Camera-local Euler rotation for right hand")]
    public Vector3 rightRestEuler = new Vector3(355.1f, -254.1f, -314.97f);

    [Header("Reach Extension")]
    public float maxExtend = 0.5f;
    public float maxRetract = 0.1f;
    public float scrollStep = 0.04f;
    public float reachSmoothSpeed = 10f;

    [Header("Camera Acceleration & Inertia")]
    [Tooltip("Enable hands smoothly reacting to camera acceleration and deceleration")]
    public bool enableCameraAcceleration = true;
    [Tooltip("How strongly hands lag behind camera linear acceleration (inertia)")]
    public float accelerationInertia = 0.012f;
    [Tooltip("Maximum displacement allowed from linear acceleration")]
    public float maxAccelerationOffset = 0.06f;
    [Tooltip("Spring smoothing speed for acceleration recovery")]
    public float accelerationSmoothSpeed = 12f;

    [Header("Camera Rotational Sway")]
    [Tooltip("Enable hands swaying in response to mouse / camera rotation")]
    public bool enableRotationalSway = true;
    [Tooltip("How much hands translate when looking around")]
    public float swayPositionAmount = 0.0006f;
    [Tooltip("How much hands tilt/rotate when looking around (degrees)")]
    public float swayRotationAmount = 1.0f;
    [Tooltip("Maximum translational sway offset")]
    public float maxSwayOffset = 0.04f;
    [Tooltip("Maximum rotational sway angle in degrees")]
    public float maxSwayAngle = 7f;
    [Tooltip("Smoothing speed for rotational sway")]
    public float swaySmoothSpeed = 14f;

    [Header("Movement Bobbing")]
    [Tooltip("Enable rhythmic hand bobbing while walking and running")]
    public bool enableMovementBobbing = true;
    [Tooltip("Cadence/frequency of walking bob cycle")]
    public float walkBobFrequency = 7.5f;
    [Tooltip("Horizontal bobbing distance")]
    public float bobAmountX = 0.005f;
    [Tooltip("Vertical bobbing distance")]
    public float bobAmountY = 0.007f;
    [Tooltip("Frequency multiplier when running")]
    public float runBobFrequencyMultiplier = 1.35f;
    [Tooltip("Amplitude multiplier when running")]
    public float runBobAmplitudeMultiplier = 1.5f;

    [Header("Wall Collision Blending")]
    [Tooltip("Allow visual hands to stop against walls based on physical hand collision")]
    public bool enableWallCollision = true;
    [Tooltip("Distance threshold (meters) where wall contact begins blending to physical hand")]
    public float wallContactThreshold = 0.02f;
    [Tooltip("Distance range (meters) over which wall blend reaches 100%")]
    public float wallBlendRange = 0.04f;
    [Tooltip("Collision sphere radius for hand obstacle detection (meters)")]
    public float handCollisionRadius = 0.038f;
    [Tooltip("Finger forward reach from wrist to fingertips (meters)")]
    public float fingerForwardReach = 0.115f;
    [Tooltip("Palm thickness when hand presses flat against a surface (meters)")]
    public float palmThickness = 0.020f;
    [Tooltip("Finger width offset to bring visual hands nearly touching surfaces (meters)")]
    public float fingerWidthOffset = 0.018f;

    [Header("Top-Surface & Head Cupping")]
    [Tooltip("Forward pitch (degrees) toward the surface when touching heads or tables from above (positive = fingers tilt downward onto surface)")]
    [Range(-25f, 25f)]
    public float topSurfacePitchDegrees = 12f;
    [Tooltip("How strongly the hand aligns to the head sphere tangent when touching or patting a head")]
    [Range(0f, 1f)]
    public float headCupAlignWeight = 0.75f;

    [Header("Safety Thresholds")]
    [Tooltip("Maximum allowed distance between physics hand and target before snapping")]
    public float maxDriftDistance = 1.5f;

    [Header("Pause Menu Transition")]
    [Tooltip("Camera-local position offset applied to hands when pause menu is open to keep them out of view")]
    public Vector3 pauseHandOffset = new Vector3(0f, -0.35f, -0.1f);
    [Tooltip("Speed to lower/raise hands when entering/exiting pause menu")]
    public float pauseTransitionSpeed = 8f;
    private float currentPauseBlend = 0f;

    // Offsets & targets
    Vector3 leftCameraOffset;
    Vector3 rightCameraOffset;
    Quaternion leftRotOffset;
    Quaternion rightRotOffset;

    float currentReach;
    float targetReach;
    bool initialized;

    // Camera Kinematics tracking
    Vector3 lastCameraPos;
    Quaternion lastCameraRot;
    Vector3 cameraVelocity;
    Vector3 lastCameraVelocity;
    Vector3 cameraAcceleration;
    Vector3 localAngularVelocity;
    bool firstFrame = true;

    // Smoothed dynamic offsets
    Vector3 currentInertia;
    Vector3 currentSwayPos;
    Vector3 currentSwayRotEuler;
    Vector3 currentBob;
    float bobTimer;
    float bobFade;

    // Cached current dynamic offsets for grab coordinate capture
    Vector3 currentDynamicPosOffset;
    Quaternion currentDynamicRotOffset = Quaternion.identity;

    private static DesktopHandDriver _instance;
    public static DesktopHandDriver Instance
    {
        get
        {
            if (_instance == null) _instance = Object.FindFirstObjectByType<DesktopHandDriver>();
            return _instance;
        }
        private set => _instance = value;
    }

    private Transform leftPinnedTarget;
    private Transform rightPinnedTarget;

    public void SetPinnedTarget(HandGrabSystem hand, Transform target)
    {
        if (hand == leftHandGrab) leftPinnedTarget = target;
        else if (hand == rightHandGrab) rightPinnedTarget = target;
    }

    public void ClearPinnedTarget(HandGrabSystem hand)
    {
        if (hand == leftHandGrab) leftPinnedTarget = null;
        else if (hand == rightHandGrab) rightPinnedTarget = null;
    }

    public Transform GetPinnedTarget(HandGrabSystem hand)
    {
        if (hand == leftHandGrab) return leftPinnedTarget;
        if (hand == rightHandGrab) return rightPinnedTarget;
        return null;
    }

    void Awake()
    {
        Instance = this;
    }

    void Start()
    {
        InitializeDriver();
    }

    public void InitializeDriver()
    {
        if (cameraTransform == null)
        {
            var cam = GetComponentInChildren<Camera>();
            if (cam != null) cameraTransform = cam.transform;
            if (cameraTransform == null) cameraTransform = Camera.main?.transform;
        }

        // Auto-find wrist bones if unassigned
        if (leftWristBone == null)
            leftWristBone = FindChildRecursive(transform, "LeftWrist") ?? FindChildRecursive(transform, "wrist_l");
        if (rightWristBone == null)
            rightWristBone = FindChildRecursive(transform, "RightWrist") ?? FindChildRecursive(transform, "wrist_r");

        // Find child hand bones for visual grip points
        Transform leftHandVisual = FindChildRecursive(leftWristBone, "hand_l") ?? leftWristBone;
        Transform rightHandVisual = FindChildRecursive(rightWristBone, "hand_r") ?? rightWristBone;

        if (leftHandVisual == null && transform.root != null)
        {
            var go = FindChildRecursive(transform.root, "hand_l");
            if (go != null) leftHandVisual = go;
        }
        if (rightHandVisual == null && transform.root != null)
        {
            var go = FindChildRecursive(transform.root, "hand_r");
            if (go != null) rightHandVisual = go;
        }

        // Use calibrated resting camera-space offsets
        leftCameraOffset = leftRestOffset;
        rightCameraOffset = rightRestOffset;
        leftRotOffset = Quaternion.Euler(leftRestEuler);
        rightRotOffset = Quaternion.Euler(rightRestEuler);

        // Ensure standalone physics hands exist in scene root
        EnsurePhysicsHands();

        // Wire grip points to the actual visual hand bones so held items stay locked in the hand
        if (leftHandGrab != null && leftHandVisual != null)
        {
            leftHandGrab.visualGripPoint = leftHandVisual;
            leftHandGrab.gripPoint = leftHandVisual;
            leftHandGrab.visualWristBone = leftWristBone;
            leftHandGrab.handAnimator = EnsureDesktopHandAnimator(leftHandGrab.handAnimator, leftWristBone, true, leftHandGrab);
            leftHandGrab.isKinematicallyDriven = false;
            leftHandGrab.OnItemGrabbed -= OnLeftGrabbed;
            leftHandGrab.OnItemGrabbed += OnLeftGrabbed;
            leftHandGrab.OnItemReleased -= OnLeftReleased;
            leftHandGrab.OnItemReleased += OnLeftReleased;
        }
        if (rightHandGrab != null && rightHandVisual != null)
        {
            rightHandGrab.visualGripPoint = rightHandVisual;
            rightHandGrab.gripPoint = rightHandVisual;
            rightHandGrab.visualWristBone = rightWristBone;
            rightHandGrab.handAnimator = EnsureDesktopHandAnimator(rightHandGrab.handAnimator, rightWristBone, false, rightHandGrab);
            rightHandGrab.isKinematicallyDriven = false;
            rightHandGrab.OnItemGrabbed -= OnRightGrabbed;
            rightHandGrab.OnItemGrabbed += OnRightGrabbed;
            rightHandGrab.OnItemReleased -= OnRightReleased;
            rightHandGrab.OnItemReleased += OnRightReleased;
        }

        if (cameraTransform != null)
        {
            lastCameraPos = cameraTransform.position;
            lastCameraRot = cameraTransform.rotation;
        }

        initialized = true;
    }

    HandAnimator EnsureDesktopHandAnimator(HandAnimator existing, Transform wristBone, bool isLeft, HandGrabSystem grab)
    {
        if (existing == null && wristBone != null)
            existing = wristBone.GetComponent<HandAnimator>() ?? wristBone.GetComponentInChildren<HandAnimator>();

        if (existing == null && wristBone != null)
        {
            existing = wristBone.gameObject.AddComponent<HandAnimator>();
            existing.isLeftHand = isLeft;
            existing.wrist = wristBone;
            existing.handAnimator = wristBone.GetComponentInParent<Animator>();
            existing.enableIdleLife = true;
            existing.AutoFindFingerBones();
        }

        if (existing != null)
            existing.grabSystem = grab;

        return existing;
    }

    void EnsurePhysicsHands()
    {
        if (leftHandGrab == null)
        {
            var existingL = GameObject.Find("PhysicsHand_L");
            if (existingL != null)
                leftHandGrab = existingL.GetComponent<HandGrabSystem>();
            if (leftHandGrab == null)
                leftHandGrab = CreatePhysicsHand("PhysicsHand_L", true, leftRestOffset, leftRotOffset);
        }

        if (rightHandGrab == null)
        {
            var existingR = GameObject.Find("PhysicsHand_R");
            if (existingR != null)
                rightHandGrab = existingR.GetComponent<HandGrabSystem>();
            if (rightHandGrab == null)
                rightHandGrab = CreatePhysicsHand("PhysicsHand_R", false, rightRestOffset, rightRotOffset);
        }

        // Configure physics hands for smooth PhysX dynamic collision
        ConfigurePhysicsHand(leftHandGrab);
        ConfigurePhysicsHand(rightHandGrab);

        // Ignore collision between left and right hand
        if (leftHandGrab != null && rightHandGrab != null &&
            leftHandGrab.handCollider != null && rightHandGrab.handCollider != null)
        {
            Physics.IgnoreCollision(leftHandGrab.handCollider, rightHandGrab.handCollider, true);
        }

        // Ignore collision with all colliders on player
        IgnorePlayerColliders(leftHandGrab);
        IgnorePlayerColliders(rightHandGrab);
    }

    void ConfigurePhysicsHand(HandGrabSystem hand)
    {
        if (hand == null || hand.HandRigidbody == null) return;
        hand.isKinematicallyDriven = false;
        hand.HandRigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        hand.HandRigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        hand.HandRigidbody.mass = 6f;
        hand.HandRigidbody.linearDamping = 4f;
        hand.HandRigidbody.angularDamping = 25f;
        hand.HandRigidbody.maxAngularVelocity = 64f;
        hand.teleportThreshold = maxDriftDistance;

        // Upgrade collider to elongated BoxCollider matching openviva021 (covering palm and fingers)
        var sphere = hand.GetComponent<SphereCollider>();
        var box = hand.GetComponent<BoxCollider>();
        if (box == null)
        {
            if (sphere != null) Destroy(sphere);
            box = hand.gameObject.AddComponent<BoxCollider>();
        }
        else if (sphere != null)
        {
            Destroy(sphere);
        }
        // Palm and fingers extend along local Y (15cm length, 6cm width, 4cm thickness)
        box.size = new Vector3(0.06f, 0.15f, 0.04f);
        box.center = new Vector3(0f, 0.075f, 0f);
        box.isTrigger = false;
        hand.handCollider = box;
    }

    HandGrabSystem CreatePhysicsHand(string name, bool isLeft, Vector3 localOffset, Quaternion localRot)
    {
        var go = new GameObject(name);
        go.transform.SetParent(null); // Independent root object

        Vector3 spawnPos = cameraTransform != null ? cameraTransform.TransformPoint(localOffset) : Vector3.zero;
        Quaternion spawnRot = cameraTransform != null ? cameraTransform.rotation * localRot : Quaternion.identity;
        go.transform.position = spawnPos;
        go.transform.rotation = spawnRot;

        var rb = go.AddComponent<Rigidbody>();
        rb.mass = 6f;
        rb.useGravity = false;
        rb.isKinematic = false;
        rb.linearDamping = 4f;
        rb.angularDamping = 25f;
        rb.maxAngularVelocity = 64f;
        rb.maxDepenetrationVelocity = 0.001f;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        var boxCol = go.AddComponent<BoxCollider>();
        boxCol.size = new Vector3(0.06f, 0.15f, 0.04f);
        boxCol.center = new Vector3(0f, 0.075f, 0f);
        boxCol.isTrigger = false;

        var grab = go.AddComponent<HandGrabSystem>();
        grab.isLeftHand = isLeft;
        grab.gripPoint = go.transform;
        grab.handCollider = boxCol;
        grab.isKinematicallyDriven = false;
        grab.teleportThreshold = maxDriftDistance;

        return grab;
    }

    void IgnorePlayerColliders(HandGrabSystem hand)
    {
        if (hand == null || hand.handCollider == null) return;
        var playerColliders = GetComponentsInChildren<Collider>(true);
        foreach (var pCol in playerColliders)
        {
            if (pCol != null && pCol != hand.handCollider)
                Physics.IgnoreCollision(pCol, hand.handCollider, true);
        }
    }

    void OnDestroy()
    {
        if (leftHandGrab != null)
        {
            leftHandGrab.OnItemGrabbed -= OnLeftGrabbed;
            leftHandGrab.OnItemReleased -= OnLeftReleased;
        }
        if (rightHandGrab != null)
        {
            rightHandGrab.OnItemGrabbed -= OnRightGrabbed;
            rightHandGrab.OnItemReleased -= OnRightReleased;
        }
    }

    void FixedUpdate()
    {
        if (!initialized || cameraTransform == null) return;
        if (!Globals.isDesktopMode) return;

        // Keep offsets in sync with Inspector values for live tweaking
        leftCameraOffset = leftRestOffset;
        rightCameraOffset = rightRestOffset;
        leftRotOffset = Quaternion.Euler(leftRestEuler);
        rightRotOffset = Quaternion.Euler(rightRestEuler);

        Vector3 activePauseOffset = pauseHandOffset * currentPauseBlend;

        // Keep targets updated in FixedUpdate and pass camera velocity for smooth physics tracking
        UpdateHandTargetFixed(leftHandGrab, leftCameraOffset + activePauseOffset, leftRotOffset);
        UpdateHandTargetFixed(rightHandGrab, rightCameraOffset + activePauseOffset, rightRotOffset);
    }

    void UpdateHandTargetFixed(HandGrabSystem hand, Vector3 camOffset, Quaternion rotOffset)
    {
        if (hand == null) return;

        hand.CameraVelocity = cameraVelocity;

        Transform pinned = (hand == leftHandGrab) ? leftPinnedTarget : rightPinnedTarget;
        if (pinned != null)
        {
            // If pinned to a door handle, visual bone is pinned in UpdateHand,
            // but physical hand must follow camera/player to pull the door joint!
            if (pinned.GetComponentInParent<PhysicsDoorHandle>() == null)
            {
                Vector3 camPos = cameraTransform != null ? cameraTransform.position : transform.position;
                Vector3 toCam = (camPos - pinned.position).normalized;
                hand.TargetPosition = pinned.position + toCam * 0.08f;
                hand.TargetRotation = cameraTransform != null ? cameraTransform.rotation * rotOffset : rotOffset;
                return;
            }
        }

        if (hand.FrozenLocalPos.HasValue)
        {
            hand.TargetPosition = cameraTransform.TransformPoint(hand.FrozenLocalPos.Value + currentDynamicPosOffset);
            hand.TargetRotation = cameraTransform.rotation * hand.FrozenLocalRot * currentDynamicRotOffset;
        }
        else
        {
            Vector3 targetPos = cameraTransform.TransformPoint(camOffset + currentDynamicPosOffset);
            targetPos += cameraTransform.forward * currentReach;
            hand.TargetPosition = targetPos;
            hand.TargetRotation = cameraTransform.rotation * rotOffset * currentDynamicRotOffset;
        }
    }

    /// <summary>
    /// Executes after PlayerController.LateUpdate and Animator.
    /// Smoothly positions visual wrist bones in camera space with camera acceleration inertia,
    /// viewmodel look sway, and walk bobbing. Blends naturally with physical hand when hitting walls.
    /// </summary>
    void LateUpdate()
    {
        if (!initialized || cameraTransform == null) return;
        if (!Globals.isDesktopMode) return;

        float dt = Time.deltaTime;
        if (dt <= 0.00001f) return;

        // Smoothly blend hands between gameplay rest pose and lowered pause-menu pose
        float targetPauseBlend = Globals.isMenuOpen ? 1f : 0f;
        currentPauseBlend = Mathf.MoveTowards(currentPauseBlend, targetPauseBlend, pauseTransitionSpeed * dt);

        if (Globals.isMenuOpen)
        {
            // Dampen dynamic sway, inertia, and reach extension smoothly to zero during pause
            currentDynamicPosOffset = Vector3.Lerp(currentDynamicPosOffset, Vector3.zero, 12f * dt);
            currentDynamicRotOffset = Quaternion.Slerp(currentDynamicRotOffset, Quaternion.identity, 12f * dt);
            currentReach = Mathf.Lerp(currentReach, 0f, 12f * dt);
        }
        else
        {
            // 1. Calculate camera kinematics (velocity, acceleration, angular velocity)
            UpdateCameraKinematics(dt);

            // 2. Calculate dynamic camera-space offsets (inertia, sway, bobbing)
            currentDynamicPosOffset = CalculateDynamicOffset(dt);
            currentDynamicRotOffset = CalculateDynamicRotationOffset(dt);

            // 3. Smooth reach extension from mouse scroll
            currentReach = Mathf.Lerp(currentReach, targetReach, reachSmoothSpeed * dt);
        }

        Vector3 activePauseOffset = pauseHandOffset * currentPauseBlend;

        // 4. Update visual hands and synchronize with physics
        UpdateHand(leftWristBone, leftHandGrab, leftCameraOffset + activePauseOffset, leftRotOffset, currentDynamicPosOffset, currentDynamicRotOffset);
        UpdateHand(rightWristBone, rightHandGrab, rightCameraOffset + activePauseOffset, rightRotOffset, currentDynamicPosOffset, currentDynamicRotOffset);
    }

    void UpdateCameraKinematics(float dt)
    {
        Vector3 currentCamPos = cameraTransform.position;
        Quaternion currentCamRot = cameraTransform.rotation;

        if (firstFrame)
        {
            lastCameraPos = currentCamPos;
            lastCameraRot = currentCamRot;
            cameraVelocity = Vector3.zero;
            lastCameraVelocity = Vector3.zero;
            cameraAcceleration = Vector3.zero;
            localAngularVelocity = Vector3.zero;
            firstFrame = false;
            return;
        }

        // Camera world velocity with responsive smoothing
        Vector3 rawVelocity = (currentCamPos - lastCameraPos) / dt;
        cameraVelocity = Vector3.Lerp(cameraVelocity, rawVelocity, Mathf.Clamp01(25f * dt));

        // Camera world acceleration with responsive smoothing
        Vector3 rawAcceleration = (cameraVelocity - lastCameraVelocity) / dt;
        cameraAcceleration = Vector3.Lerp(cameraAcceleration, rawAcceleration, Mathf.Clamp01(20f * dt));

        // Angular velocity in camera-local space
        Quaternion deltaRot = Quaternion.Inverse(lastCameraRot) * currentCamRot;
        deltaRot.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f) angle -= 360f;
        Vector3 rawAngVel = axis * (angle * Mathf.Deg2Rad / dt);
        if (float.IsNaN(rawAngVel.x) || float.IsInfinity(rawAngVel.x)) rawAngVel = Vector3.zero;
        localAngularVelocity = Vector3.Lerp(localAngularVelocity, rawAngVel, Mathf.Clamp01(25f * dt));

        lastCameraPos = currentCamPos;
        lastCameraRot = currentCamRot;
        lastCameraVelocity = cameraVelocity;
    }

    Vector3 CalculateDynamicOffset(float dt)
    {
        Vector3 totalOffset = Vector3.zero;

        // 1. Camera Linear Acceleration Inertia
        if (enableCameraAcceleration)
        {
            Vector3 localAccel = cameraTransform.InverseTransformDirection(cameraAcceleration);

            Vector3 targetInertia = new Vector3(
                -localAccel.x * accelerationInertia,
                -localAccel.y * (accelerationInertia * 0.8f),
                -localAccel.z * accelerationInertia
            );

            targetInertia = Vector3.ClampMagnitude(targetInertia, maxAccelerationOffset);
            currentInertia = Vector3.Lerp(currentInertia, targetInertia, Mathf.Clamp01(accelerationSmoothSpeed * dt));
            totalOffset += currentInertia;
        }
        else
        {
            currentInertia = Vector3.zero;
        }

        // 2. Rotational Look Sway (position shift from mouse aim)
        if (enableRotationalSway)
        {
            Vector3 targetSway = new Vector3(
                -localAngularVelocity.y * swayPositionAmount,
                localAngularVelocity.x * (swayPositionAmount * 0.7f),
                0f
            );

            targetSway = Vector3.ClampMagnitude(targetSway, maxSwayOffset);
            currentSwayPos = Vector3.Lerp(currentSwayPos, targetSway, Mathf.Clamp01(swaySmoothSpeed * dt));
            totalOffset += currentSwayPos;
        }
        else
        {
            currentSwayPos = Vector3.zero;
        }

        // 3. Movement Bobbing (synchronized with walking and running cadence)
        if (enableMovementBobbing)
        {
            Vector3 localVel = cameraTransform.InverseTransformDirection(cameraVelocity);
            float horizontalSpeed = new Vector2(localVel.x, localVel.z).magnitude;

            if (horizontalSpeed > 0.2f)
            {
                bool isRunning = horizontalSpeed > 3.2f;
                float freq = walkBobFrequency * (isRunning ? runBobFrequencyMultiplier : 1.0f);
                float ampX = bobAmountX * (isRunning ? runBobAmplitudeMultiplier : 1.0f);
                float ampY = bobAmountY * (isRunning ? runBobAmplitudeMultiplier : 1.0f);

                bobTimer += dt * freq;
                Vector3 targetBob = new Vector3(
                    Mathf.Cos(bobTimer) * ampX,
                    Mathf.Abs(Mathf.Sin(bobTimer)) * ampY,
                    0f
                );

                bobFade = Mathf.MoveTowards(bobFade, 1f, dt * 6f);
                currentBob = Vector3.Lerp(currentBob, targetBob * bobFade, Mathf.Clamp01(12f * dt));
            }
            else
            {
                bobFade = Mathf.MoveTowards(bobFade, 0f, dt * 6f);
                currentBob = Vector3.Lerp(currentBob, Vector3.zero, Mathf.Clamp01(12f * dt));
            }

            totalOffset += currentBob;
        }
        else
        {
            currentBob = Vector3.zero;
        }

        return totalOffset;
    }

    Quaternion CalculateDynamicRotationOffset(float dt)
    {
        if (!enableRotationalSway) return Quaternion.identity;

        float targetPitch = -localAngularVelocity.x * (swayRotationAmount * 0.6f);
        float targetYaw = -localAngularVelocity.y * (swayRotationAmount * 0.5f);
        float targetRoll = localAngularVelocity.y * (swayRotationAmount * 0.8f);

        targetPitch = Mathf.Clamp(targetPitch, -maxSwayAngle, maxSwayAngle);
        targetYaw = Mathf.Clamp(targetYaw, -maxSwayAngle, maxSwayAngle);
        targetRoll = Mathf.Clamp(targetRoll, -maxSwayAngle, maxSwayAngle);

        Vector3 targetEuler = new Vector3(targetPitch, targetYaw, targetRoll);
        currentSwayRotEuler = Vector3.Lerp(currentSwayRotEuler, targetEuler, Mathf.Clamp01(swaySmoothSpeed * dt));

        return Quaternion.Euler(currentSwayRotEuler);
    }

    bool IsIgnoredCollider(Collider col)
    {
        if (col == null || col.isTrigger) return true;
        if (col.CompareTag("Player")) return true;
        if (leftHandGrab != null && col == leftHandGrab.handCollider) return true;
        if (rightHandGrab != null && col == rightHandGrab.handCollider) return true;
        if (leftHandGrab != null && leftHandGrab.HeldItem != null && col.transform.IsChildOf(leftHandGrab.HeldItem.transform)) return true;
        if (rightHandGrab != null && rightHandGrab.HeldItem != null && col.transform.IsChildOf(rightHandGrab.HeldItem.transform)) return true;
        if (col.GetComponentInParent<CharacterController>() != null) return true;
        if (col.GetComponentInParent<CharacterAI>() != null) return true;
        if (col.GetComponentInParent<CharacterInteractable>() != null) return true;
        if (col.transform.IsChildOf(transform)) return true;
        return false;
    }

    void UpdateHand(Transform bone, HandGrabSystem hand, Vector3 camOffset, Quaternion rotOffset, Vector3 dynamicPosOffset, Quaternion dynamicRotOffset)
    {
        if (bone == null || hand == null || cameraTransform == null) return;

        Transform pinned = (hand == leftHandGrab) ? leftPinnedTarget : rightPinnedTarget;
        if (pinned != null)
        {
            Vector3 toCam = (cameraTransform.position - pinned.position).normalized;
            bone.position = pinned.position + toCam * 0.08f;
            bone.rotation = cameraTransform.rotation * rotOffset;
            return;
        }

        // 1. Calculate ideal camera-space target position and rotation
        Vector3 localPos;
        Quaternion localRot;

        if (hand.FrozenLocalPos.HasValue)
        {
            localPos = hand.FrozenLocalPos.Value + dynamicPosOffset;
            localRot = hand.FrozenLocalRot * dynamicRotOffset;
        }
        else
        {
            localPos = camOffset + dynamicPosOffset + Vector3.forward * currentReach;
            localRot = rotOffset * dynamicRotOffset;
        }

        Vector3 targetWorldPos = cameraTransform.TransformPoint(localPos);
        Quaternion expectedRot = cameraTransform.rotation * localRot;
        Vector3 expectedPos = targetWorldPos;

        // 2. Obstacle / Wall avoidance from player shoulder towards target:
        // Clamps target position in front of walls and accounts for forward finger length so fingers NEVER clip!
        Vector3 nearestHitNormal = Vector3.zero;
        bool hitObstacle = false;
        float hitWallPenetration = 0f;
        bool touchingHead = false;
        Vector3 headCupNormal = Vector3.up;
        float headCupProximity = 0f;

        if (enableWallCollision)
        {
            Vector3 shoulderOrigin = cameraTransform.position;
            shoulderOrigin += cameraTransform.right * (camOffset.x * 0.6f) + cameraTransform.up * (camOffset.y * 0.6f);

            Vector3 toTarget = targetWorldPos - shoulderOrigin;
            float targetDist = toTarget.magnitude;

            if (targetDist > 0.02f)
            {
                Vector3 rayDir = toTarget / targetDist;
                int layerMask = ~LayerMask.GetMask("Ignore Raycast");

                // Cast through the full reach of the hand including fingertips
                var hits = Physics.SphereCastAll(shoulderOrigin, handCollisionRadius, rayDir, targetDist + fingerForwardReach, layerMask, QueryTriggerInteraction.Ignore);
                float nearestHitDist = float.MaxValue;
                Vector3 nearestHitPoint = Vector3.zero;

                if (hits != null && hits.Length > 0)
                {
                    foreach (var h in hits)
                    {
                        if (IsIgnoredCollider(h.collider)) continue;
                        if (h.distance < nearestHitDist)
                        {
                            nearestHitDist = h.distance;
                            nearestHitNormal = h.normal;
                            nearestHitPoint = h.point;
                            hitObstacle = true;
                        }
                    }
                }

                if (hitObstacle)
                {
                    // Calculate how much fingertips extend past the obstacle surface
                    float reachAhead = (targetDist + fingerForwardReach) - nearestHitDist;
                    hitWallPenetration = Mathf.Clamp01(reachAhead / fingerForwardReach);

                    // When hand stands up against a wall, effective forward reach from wrist is palm thickness,
                    // allowing the palm to physically touch the wall instead of floating in mid-air
                    float effectiveReach = Mathf.Lerp(fingerForwardReach, palmThickness, hitWallPenetration);

                    float clampedDist = Mathf.Max(0.04f, nearestHitDist - effectiveReach + fingerWidthOffset);
                    expectedPos = shoulderOrigin + rayDir * clampedDist;

                    // When colliding down on a table or upward-facing surface (normal pointing up)
                    if (nearestHitNormal.y > 0.5f)
                    {
                        // The table surface is at nearestHitPoint.y.
                        // Bring the hand down close to the tabletop so it nearly touches the surface.
                        float targetTableY = nearestHitPoint.y + fingerWidthOffset;
                        if (expectedPos.y > targetTableY)
                        {
                            expectedPos.y = Mathf.Lerp(expectedPos.y, targetTableY, hitWallPenetration);
                        }
                        else
                        {
                            expectedPos.y = Mathf.Max(expectedPos.y, targetTableY);
                        }
                    }
                }
            }

            // Clamp expectedPos outside nearby character head spheres so Desktop hands don't telescope inside heads
            if (!hand.IsHolding)
            {
                var heads = Viva.Characters.Interactions.HeadpatInteraction.Instances;
                Vector3 palmFwd = expectedRot * Vector3.forward;
                Vector3 palmApprox = expectedPos + palmFwd * 0.045f;

                if (hand.IsInCharacterInteraction)
                {
                    for (int i = 0; i < heads.Count; i++)
                    {
                        var hp = heads[i];
                        if (hp != null && hp.IsActive && hp.ActiveHand == hand)
                        {
                            Vector3 diff = palmApprox - hp.HeadCollisionCenterWorld;
                            headCupNormal = diff.sqrMagnitude > 0.0001f ? diff.normalized : Vector3.up;
                            touchingHead = true;
                            headCupProximity = 1f;
                            break;
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < heads.Count; i++)
                    {
                        var hp = heads[i];
                        if (hp == null || !hp.EnableHeadSurfaceCollision) continue;

                        Vector3 hc = hp.HeadCollisionCenterWorld;
                        float minRadius = hp.HeadCollisionWorldRadius + (palmThickness * 0.35f);
                        Vector3 diff = palmApprox - hc;
                        float dist = diff.magnitude;
                        if (dist < minRadius + 0.025f)
                        {
                            Vector3 pushNorm = dist > 0.0001f ? (diff / dist) : Vector3.up;
                            touchingHead = true;
                            headCupNormal = pushNorm;
                            headCupProximity = Mathf.Max(headCupProximity, Mathf.Clamp01(1f - (dist - minRadius) / 0.025f));

                            if (dist < minRadius)
                            {
                                float pushDist = minRadius - dist;
                                expectedPos += pushNorm * pushDist;
                                palmApprox = expectedPos + palmFwd * 0.045f;
                                nearestHitNormal = pushNorm;
                                hitObstacle = true;
                                hitWallPenetration = Mathf.Max(hitWallPenetration, Mathf.Clamp01(pushDist / Mathf.Max(0.01f, fingerForwardReach)));
                            }
                        }
                    }
                }
            }
        }

        Vector3 physicsPos = hand.transform.position;

        // Keep target position and camera velocity updated on physics hand
        hand.TargetPosition = expectedPos;
        hand.TargetRotation = expectedRot;
        hand.CameraVelocity = cameraVelocity;

        // 3. Measure physical deflection (how much PhysX has stopped the hand against an obstacle)
        float driftSqr = (physicsPos - expectedPos).sqrMagnitude;

        // Distance snap trigger: If physics hand has separated by more than maxDriftDistance, snap it!
        // Never gets stuck behind pillars, corners, or geometry when walking away!
        if (driftSqr > maxDriftDistance * maxDriftDistance)
        {
            hand.transform.position = expectedPos;
            hand.transform.rotation = expectedRot;
            if (hand.HandRigidbody != null)
            {
                hand.HandRigidbody.position = expectedPos;
                hand.HandRigidbody.rotation = expectedRot;
                hand.HandRigidbody.linearVelocity = cameraVelocity;
                hand.HandRigidbody.angularVelocity = Vector3.zero;
            }
            physicsPos = expectedPos;
            driftSqr = 0f;
        }

        // 4. Smooth visual placement & wall/table/head-conforming rotation:
        Vector3 finalPos = expectedPos;
        Quaternion finalRot = expectedRot;

        if (touchingHead && headCupAlignWeight > 0.001f)
        {
            Vector3 surfUp = Vector3.Slerp(Vector3.up, headCupNormal, 0.75f).normalized;
            expectedRot = AlignPalmToSurface(bone, expectedRot, surfUp, topSurfacePitchDegrees, headCupAlignWeight * headCupProximity);
            finalRot = expectedRot;
        }
        // If touching a wall or table, conform the hand to the surface (matching openviva021)
        else if (hitObstacle && nearestHitNormal.sqrMagnitude > 0.01f && hitWallPenetration > 0.01f)
        {
            if (nearestHitNormal.y > 0.35f)
            {
                // Colliding from above with a surface/table: align palm flat onto surface with gentle forward cup pitch
                float flatBlend = Mathf.Clamp01(Mathf.Max(0.25f, hitWallPenetration * 1.35f));
                expectedRot = AlignPalmToSurface(bone, expectedRot, nearestHitNormal.normalized, topSurfacePitchDegrees, flatBlend);
                finalRot = expectedRot;
            }
            else
            {
                // On a vertical wall surface, pitch tilt fingers UP along the wall surface (up to 55 degrees)
                Vector3 wallUp = Vector3.ProjectOnPlane(Vector3.up, nearestHitNormal).normalized;
                if (wallUp.sqrMagnitude < 0.01f)
                    wallUp = Vector3.ProjectOnPlane(cameraTransform.up, nearestHitNormal).normalized;

                Vector3 tiltAxis = -Vector3.Cross(nearestHitNormal, wallUp).normalized;

                if (tiltAxis.sqrMagnitude > 0.01f)
                {
                    float tiltAngle = Mathf.Lerp(0f, 55f, hitWallPenetration);
                    Quaternion wallPitch = Quaternion.AngleAxis(tiltAngle, tiltAxis);
                    expectedRot = wallPitch * expectedRot;
                    finalRot = expectedRot;
                }
            }
        }

        if (enableWallCollision && driftSqr > 0.0004f) // > 2cm deflection
        {
            float driftDist = Mathf.Sqrt(driftSqr);
            float blend = Mathf.Clamp01((driftDist - 0.02f) / 0.06f);

            finalPos = Vector3.Lerp(expectedPos, physicsPos, blend);
            finalRot = Quaternion.Slerp(expectedRot, hand.transform.rotation, blend);
        }

        // 5. Set visual wrist bone directly
        bone.position = finalPos;
        bone.rotation = finalRot;

        // Update finger flattening on HandAnimator to prevent clipping
        var handAnim = bone.GetComponent<HandAnimator>() ?? bone.GetComponentInChildren<HandAnimator>();
        if (handAnim != null)
        {
            handAnim.SetWallContact(hitWallPenetration);
        }

        // Ensure child hand bone (hand_l/hand_r) stays locked at wrist origin
        for (int i = 0; i < bone.childCount; i++)
        {
            var child = bone.GetChild(i);
            if (child.name.StartsWith("hand_"))
            {
                child.localPosition = Vector3.zero;
                child.localRotation = Quaternion.identity;
                var rogueRb = child.GetComponent<Rigidbody>();
                if (rogueRb != null) Destroy(rogueRb);
            }
        }
    }

    static Quaternion AlignPalmToSurface(Transform wristBone, Quaternion baseRot, Vector3 surfaceNormal, float cupPitchDeg, float blend)
    {
        if (wristBone == null || blend <= 0.0001f) return baseRot;
        var handSurf = wristBone.GetComponent<HandSurfaceCollision>() ?? wristBone.GetComponentInChildren<HandSurfaceCollision>();
        if (handSurf == null || !handSurf.IsInitialized) return baseRot;

        Vector3 palmOut = (baseRot * handSurf.LocalPalmNormal).normalized;
        Vector3 palmFwd = (baseRot * handSurf.LocalPalmForward).normalized;

        Quaternion align = Quaternion.FromToRotation(palmOut, -surfaceNormal);
        Vector3 alignedFwd = align * palmFwd;
        Vector3 lateralAxis = Vector3.Cross(surfaceNormal, alignedFwd);
        Quaternion cupTilt = lateralAxis.sqrMagnitude > 1e-5f
            ? Quaternion.AngleAxis(cupPitchDeg, lateralAxis.normalized)
            : Quaternion.identity;

        Quaternion targetRot = cupTilt * align * baseRot;
        return Quaternion.Slerp(baseRot, targetRot, Mathf.Clamp01(blend));
    }

    #region Reach Controls (called by PlayerKB_GrabController)

    public void ExtendHands()
    {
        targetReach = Mathf.Min(targetReach + scrollStep, maxExtend);
    }

    public void RetractHands()
    {
        targetReach = Mathf.Max(targetReach - scrollStep, -maxRetract);
    }

    #endregion

    #region Freeze-to-Head

    [Tooltip("Freeze hand position in camera space when holding item")]
    public bool freezeHandOnGrab = false;

    void OnLeftGrabbed(GrabbableItem item)
    {
        if (!freezeHandOnGrab) return;
        if (leftHandGrab == null || cameraTransform == null || leftWristBone == null) return;
        Vector3 baseLocal = cameraTransform.InverseTransformPoint(leftWristBone.position) - currentDynamicPosOffset;
        Quaternion baseRot = Quaternion.Inverse(cameraTransform.rotation) * leftWristBone.rotation * Quaternion.Inverse(currentDynamicRotOffset);
        leftHandGrab.FrozenLocalPos = baseLocal;
        leftHandGrab.FrozenLocalRot = baseRot;
    }

    void OnLeftReleased(GrabbableItem item)
    {
        if (leftHandGrab != null)
            leftHandGrab.FrozenLocalPos = null;
    }

    void OnRightGrabbed(GrabbableItem item)
    {
        if (!freezeHandOnGrab) return;
        if (rightHandGrab == null || cameraTransform == null || rightWristBone == null) return;
        Vector3 baseLocal = cameraTransform.InverseTransformPoint(rightWristBone.position) - currentDynamicPosOffset;
        Quaternion baseRot = Quaternion.Inverse(cameraTransform.rotation) * rightWristBone.rotation * Quaternion.Inverse(currentDynamicRotOffset);
        rightHandGrab.FrozenLocalPos = baseLocal;
        rightHandGrab.FrozenLocalRot = baseRot;
    }

    void OnRightReleased(GrabbableItem item)
    {
        if (rightHandGrab != null)
            rightHandGrab.FrozenLocalPos = null;
    }

    #endregion

    static Transform FindChildRecursive(Transform parent, string name)
    {
        if (parent == null) return null;
        if (parent.name.Equals(name, System.StringComparison.OrdinalIgnoreCase)) return parent;
        foreach (Transform child in parent)
        {
            var found = FindChildRecursive(child, name);
            if (found != null) return found;
        }
        return null;
    }
}

#endif