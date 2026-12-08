using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Viva.Characters;
using Viva.Interaction;

/// <summary>
/// Modernized Companion AI for Default.
/// Adapted from legacy Viva project (Doll.cs, Doll.Vision.cs, Doll.Voice.cs)
/// for Unity 6, URP, and the new interaction/movement system.
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
[DefaultExecutionOrder(140)]
public class CharacterAI : MonoBehaviour
{
    public enum CompanionState
    {
        Idle,
        Walking,
        Running,
        Interacting,
        Pulled,
        Falling,
        GettingUp
    }

    public CompanionState CurrentState => currentState;

    public void SetState(CompanionState newState)
    {
        currentState = newState;
    }

    [Header("Navigation & Follow")]
    [Tooltip("Target transform to follow. Defaults to Main Camera if unassigned.")]
    public Transform target;
    [Tooltip("Whether the companion is actively following the target.")]
    public bool isFollowing = true;
    [Tooltip("Distance at which companion stops following.")]
    public float stoppingDistance = 1.8f;
    [Tooltip("Distance beyond which companion runs instead of walks.")]
    public float runDistance = 4.2f;
    [Tooltip("Walking speed in m/s.")]
    public float walkSpeed = 1.5f;
    [Tooltip("Running speed in m/s.")]
    public float runSpeed = 3.2f;
    [Tooltip("Smooth turn speed for facing direction.")]
    public float turnSpeed = 8.0f;

    [Header("Head Tracking (Doll.Vision LookAtBone)")]
    public Transform headBone;
    public Transform neckBone;
    [Tooltip("Enable procedural head-look tracking toward target/camera.")]
    public bool enableHeadTracking = true;
    [Tooltip("Maximum angle (degrees) to rotate head toward target.")]
    public float maxHeadAngle = 40.0f;
    [Tooltip("Maximum neck pitch offset (degrees).")]
    public float maxNeckPitch = 20.0f;
    [Range(0f, 1f)]
    public float lookAtWeight = 1.0f;

    [Header("Face & Blendshapes")]
    public SkinnedMeshRenderer headSMR;
    [Tooltip("Enable procedural eye blinking.")]
    public bool enableBlinking = true;
    public float minBlinkInterval = 2.5f;
    public float maxBlinkInterval = 5.5f;

    [Header("Voice & Audio")]
    public string voiceSetName = "shinobu";
    public AudioSource voiceSource;
    [Tooltip("Enable periodic idle chatter.")]
    public bool enableIdleVoice = true;
    public float minIdleVoiceInterval = 25.0f;
    public float maxIdleVoiceInterval = 50.0f;

    [Header("Voice Clip Pools")]
    public List<AudioClip> greetClips = new List<AudioClip>();
    public List<AudioClip> followClips = new List<AudioClip>();
    public List<AudioClip> stopClips = new List<AudioClip>();
    public List<AudioClip> headpatClips = new List<AudioClip>();
    public List<AudioClip> idleClips = new List<AudioClip>();
    public List<AudioClip> happyClips = new List<AudioClip>();

    [Header("Preview")]
    public bool isPreviewMode = false;

    [Header("Components")]
    [SerializeField] private NavMeshAgent agent;
    [SerializeField] private Animator animator;
    [SerializeField] private CharacterInteractable interactable;
    [SerializeField] private CharacterVoiceController voiceController;

    public CharacterVoiceController VoiceController => voiceController;

    // Animation parameter hashes
    private static readonly int SpeedHash = Animator.StringToHash("speed");
    private static readonly int ForwardSpeedHash = Animator.StringToHash("forwardSpeed");
    private static readonly int SidewaysSpeedHash = Animator.StringToHash("sidewaysSpeed");
    private static readonly int VelocityXHash = Animator.StringToHash("VelocityX");
    private static readonly int SyncLocomotionHappyHash = Animator.StringToHash("sync_locomotion_happy");
    private static readonly int SyncLocomotionAngryHash = Animator.StringToHash("sync_locomotion_angry");
    private static readonly int HeadpatProperHash = Animator.StringToHash("HeadpatProper");
    private static readonly int StandHappyLoopHash = Animator.StringToHash("stand_happy_loop");
    private static readonly int StandAngryLoopHash = Animator.StringToHash("stand_angry_loop");
    private static readonly int StandTiredIdleHash = Animator.StringToHash("stand_tired_idle");
    private static readonly int StandWaitAnnoyedLoopHash = Animator.StringToHash("stand_wait_annoyed_loop");

    // Valid parameter cache to prevent missing parameter errors
    private readonly HashSet<int> validAnimatorParameters = new HashSet<int>();

    // Internal state
    private CompanionState currentState = CompanionState.Idle;
    private float currentAnimSpeed = 0f;
    private float currentForwardSpeed = 0f;
    private float currentSidewaysSpeed = 0f;
    private float locomotionCyclePhase = 0f;
    private bool switchedFromAnnoyedIdle = false;
    private Viva.Characters.Interactions.HeadpatInteraction cachedHeadpat;
    private Vector3 lastPosition = Vector3.zero;
    private Vector3 smoothedVelocity = Vector3.zero;
    private Quaternion lastHeadRot = Quaternion.identity;
    private Quaternion lastHeadDelta = Quaternion.identity;
    private float smoothedLookWeight = 0f;
    private Vector3 smoothedLookPoint = Vector3.zero;
    private bool hasSmoothedLookPoint = false;
    private Transform leftEyeBone;
    private Transform rightEyeBone;
    private HandGrabSystem[] cachedHands;
    private float nextHandCacheTime = 0f;
    private readonly Dictionary<HandGrabSystem, Vector3> prevHandPositions = new Dictionary<HandGrabSystem, Vector3>();
    private float nextBlinkTime = 0f;
    private float nextIdleVoiceTime = 0f;
    private float nextRepathTime = 0f;
    private Vector3 lastSampledDestination = Vector3.zero;
    private bool isBlinking = false;
    private float blinkAmount = 0f;
    private float happyTimer = 0f;

    /// <summary>
    /// Returns true if the companion is actively moving horizontally.
    /// </summary>
    public bool IsMoving => smoothedVelocity.sqrMagnitude > 0.01f;

    /// <summary>
    /// Current smoothed world velocity.
    /// </summary>
    public Vector3 CurrentVelocity => smoothedVelocity;

    // BlendShape cache indices
    private List<int> eyelidBSIndices = new List<int>();
    private List<int> smileBSIndices = new List<int>();

    private void Awake()
    {
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (agent != null)
        {
            agent.agentTypeID = 0;
            agent.enabled = false;
        }
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator != null)
        {
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.applyRootMotion = false;
        }
        if (interactable == null) interactable = GetComponent<CharacterInteractable>();

        if (!TryGetComponent<CharacterPhysicalReaction>(out _))
        {
            gameObject.AddComponent<CharacterPhysicalReaction>();
        }

        CacheAnimatorParameters();
        SetupAudioSource();
        SetupVoiceController();
        SetupNavAgent();
        AutoDetectBones();
        CacheBlendShapes();
        LoadVoiceClipsIfEmpty();
        EnsureMeshRenderersActiveAndUpdated();

        if (!TryGetComponent<Viva.Characters.Interactions.CharacterInteractionManager>(out _))
        {
            gameObject.AddComponent<Viva.Characters.Interactions.CharacterInteractionManager>();
        }
    }

    public void EnsureMeshRenderersActiveAndUpdated()
    {
        foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            smr.updateWhenOffscreen = true;
            if (smr.localBounds.size.sqrMagnitude < 0.01f && smr.sharedMesh != null)
            {
                smr.localBounds = smr.sharedMesh.bounds;
            }
        }
    }

    private void Start()
    {
        lastPosition = transform.position;
        smoothedVelocity = Vector3.zero;

        if (!isPreviewMode)
        {
            TrySnapToNavMesh();
        }

        UpdateTargetReference();
        EnsureMeshRenderersActiveAndUpdated();

        InitializeLocomotionAnimation();

        nextBlinkTime = Time.time + Random.Range(minBlinkInterval, maxBlinkInterval);
        nextIdleVoiceTime = Time.time + Random.Range(minIdleVoiceInterval, maxIdleVoiceInterval);

        if (!isPreviewMode)
        {
            // Friendly greet on spawn
            SpeakFromPoolOrLine(greetClips, VoiceLine.GIGGLE);
        }
    }

    public void RefreshFaceSetup()
    {
        AutoDetectBones();
        CacheBlendShapes();
        EnsureMeshRenderersActiveAndUpdated();
        if (TryGetComponent<Viva.Characters.Interactions.CharacterInteractionManager>(out var interactionMgr))
        {
            interactionMgr.RefreshInteractions();
        }
    }

    public void InitializeLocomotionAnimation()
    {
        if (animator == null) return;
        animator.Play("stand_happy_loop", 0, 0f);
        if (animator.layerCount > 1)
        {
            animator.Play("stand_happy_loop", 1, 0f);
        }
        if (animator.layerCount > 2)
        {
            animator.Play("stand_happy_idle", 2, 0f);
        }
    }

    private void OnEnable()
    {
        Globals.OnFollowCalled += HandleFollowHotkey;
        PlayerManager.OnMoveCharaToCamera += HandleMoveCharaToCamera;
        EnsureMeshRenderersActiveAndUpdated();
    }

    private void OnDisable()
    {
        Globals.OnFollowCalled -= HandleFollowHotkey;
        PlayerManager.OnMoveCharaToCamera -= HandleMoveCharaToCamera;
    }

    private void SetupAudioSource()
    {
        if (voiceSource == null)
        {
            voiceSource = GetComponent<AudioSource>();
            if (voiceSource == null)
            {
                voiceSource = gameObject.AddComponent<AudioSource>();
            }
        }
        voiceSource.spatialBlend = 1.0f; // 3D audio
        voiceSource.minDistance = 1.0f;
        voiceSource.maxDistance = 25.0f;
        voiceSource.rolloffMode = AudioRolloffMode.Linear;
        voiceSource.playOnAwake = false;
    }

    private void SetupVoiceController()
    {
        if (voiceController == null)
        {
            voiceController = GetComponent<CharacterVoiceController>();
            if (voiceController == null)
            {
                voiceController = gameObject.AddComponent<CharacterVoiceController>();
            }
        }
        voiceController.isPreviewMode = isPreviewMode;
        voiceController.Initialize(voiceSource, animator, voiceSetName);
    }

    public void SetVoiceSet(string setName)
    {
        if (string.IsNullOrEmpty(setName)) return;
        voiceSetName = setName;
        if (voiceController == null)
        {
            SetupVoiceController();
        }
        else
        {
            voiceController.SetVoiceSet(setName);
        }
    }

    private void SetupNavAgent()
    {
        if (agent != null)
        {
            agent.agentTypeID = 0;
            agent.speed = walkSpeed;
            agent.stoppingDistance = stoppingDistance;
            agent.radius = 0.3f;
            agent.height = 1.2f;
            agent.acceleration = 10f;
            agent.angularSpeed = 360f;
            agent.updateRotation = false; // Custom smooth rotation
            agent.autoBraking = true;
            agent.enabled = false;
        }
    }

    public bool TrySnapToNavMesh()
    {
        Vector3 searchPos = transform.position;
        if (searchPos.sqrMagnitude < 1f && target != null)
        {
            searchPos = target.position;
        }

        if (NavMesh.SamplePosition(searchPos, out NavMeshHit hit, 15.0f, NavMesh.AllAreas))
        {
            transform.position = hit.position;
            lastPosition = hit.position;
            smoothedVelocity = Vector3.zero;
            if (agent != null)
            {
                agent.agentTypeID = 0;
                agent.enabled = true;
                if (agent.isOnNavMesh)
                {
                    agent.Warp(hit.position);
                }
            }
            return true;
        }
        else if (target != null && NavMesh.SamplePosition(target.position, out NavMeshHit targetHit, 15.0f, NavMesh.AllAreas))
        {
            transform.position = targetHit.position;
            lastPosition = targetHit.position;
            smoothedVelocity = Vector3.zero;
            if (agent != null)
            {
                agent.agentTypeID = 0;
                agent.enabled = true;
                if (agent.isOnNavMesh)
                {
                    agent.Warp(targetHit.position);
                }
            }
            return true;
        }
        else
        {
            Debug.LogWarning($"[CharacterAI] Could not find NavMesh within 15m of {transform.position}");
            if (agent != null)
            {
                agent.agentTypeID = 0;
                agent.enabled = false;
            }
            return false;
        }
    }

    private void CacheAnimatorParameters()
    {
        validAnimatorParameters.Clear();
        if (animator != null && animator.runtimeAnimatorController != null)
        {
            foreach (var p in animator.parameters)
            {
                validAnimatorParameters.Add(p.nameHash);
            }
        }
    }

    private void SetAnimatorFloat(int hash, float val)
    {
        if (animator != null && validAnimatorParameters.Contains(hash))
        {
            animator.SetFloat(hash, val);
        }
    }

    private void AutoDetectBones()
    {
        if (animator != null && animator.isHuman)
        {
            if (headBone == null) headBone = animator.GetBoneTransform(HumanBodyBones.Head);
            if (neckBone == null) neckBone = animator.GetBoneTransform(HumanBodyBones.Neck);
            if (leftEyeBone == null) leftEyeBone = animator.GetBoneTransform(HumanBodyBones.LeftEye);
            if (rightEyeBone == null) rightEyeBone = animator.GetBoneTransform(HumanBodyBones.RightEye);
        }

        if (headBone == null)
        {
            // Search by name
            Transform[] allChildren = GetComponentsInChildren<Transform>();
            foreach (Transform t in allChildren)
            {
                if (headBone == null && t.name.ToLower().Contains("head")) headBone = t;
                if (neckBone == null && t.name.ToLower().Contains("neck")) neckBone = t;
            }
        }

        if (headSMR == null)
        {
            SkinnedMeshRenderer[] smrs = GetComponentsInChildren<SkinnedMeshRenderer>();
            foreach (var smr in smrs)
            {
                if (smr.name.ToLower().Contains("head") || (smr.sharedMesh != null && smr.sharedMesh.name.ToLower().Contains("head")))
                {
                    headSMR = smr;
                    break;
                }
            }
        }
    }

    private void CacheBlendShapes()
    {
        eyelidBSIndices.Clear();
        smileBSIndices.Clear();

        if (headSMR == null || headSMR.sharedMesh == null) return;

        Mesh mesh = headSMR.sharedMesh;
        int count = mesh.blendShapeCount;
        for (int i = 0; i < count; i++)
        {
            string bsName = mesh.GetBlendShapeName(i).ToLowerInvariant();
            if ((bsName.Contains("uppereyelid") || bsName.Contains("eyeblink") || bsName.Contains("blink")) &&
                !bsName.Contains("happy"))
            {
                eyelidBSIndices.Add(i);
            }
            if (bsName.Contains("smile") || bsName.Contains("happy") || bsName.Contains("joy"))
            {
                smileBSIndices.Add(i);
            }
        }
    }

    private void LoadVoiceClipsIfEmpty()
    {
        if (greetClips.Count == 0 || followClips.Count == 0 || headpatClips.Count == 0)
        {
            AudioClip[] loaded = Resources.LoadAll<AudioClip>("Voices/Default");
            if (loaded != null && loaded.Length > 0)
            {
                foreach (AudioClip clip in loaded)
                {
                    string n = clip.name.ToLowerInvariant();
                    if (n.Contains("giggle") || n.Contains("confident") || n.Contains("ecstatic"))
                        greetClips.Add(clip);
                    if (n.Contains("giggle") || n.Contains("win") || n.Contains("yummy") || n.Contains("relief"))
                        followClips.Add(clip);
                    if (n.Contains("stop") || n.Contains("refuse") || n.Contains("confused") || n.Contains("troubled"))
                        stopClips.Add(clip);
                    if (n.Contains("headpat") || n.Contains("kissedhappy"))
                        headpatClips.Add(clip);
                    if (n.Contains("humming") || n.Contains("yawn") || n.Contains("miscidle"))
                        idleClips.Add(clip);
                    if (n.Contains("laugh") || n.Contains("giggle") || n.Contains("peace"))
                        happyClips.Add(clip);
                }
            }
        }
    }

    private void Update()
    {
        if (isPreviewMode)
        {
            UpdateBlinking();
            UpdateFacialExpressions();
            return;
        }
        UpdateTargetReference();
        UpdateNavigationAndMovement();
        UpdateAnimations();
        UpdateBlinking();
        UpdateIdleChatter();
        UpdateFacialExpressions();
    }

    private void OnDrawGizmosSelected()
    {
        var col = GetComponent<BoxCollider>();
        if (col != null)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireCube(col.bounds.center, col.bounds.size);
        }

        Gizmos.color = Color.green;
        Gizmos.DrawSphere(transform.position, 0.05f);

        var smrs = GetComponentsInChildren<SkinnedMeshRenderer>();
        foreach (var smr in smrs)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(smr.bounds.center, smr.bounds.size);
            Gizmos.color = Color.red;
            Gizmos.DrawLine(transform.position, smr.bounds.center);
        }
    }

    private void LateUpdate()
    {
        if (isPreviewMode) return;
        if (enableHeadTracking)
        {
            UpdateHeadTracking();
        }
    }

    public void UpdateTargetReference()
    {
        if (Camera.main != null)
        {
            // If target is unassigned, inactive in hierarchy, or points to an obsolete camera while mode switched
            if (target == null || !target.gameObject.activeInHierarchy ||
                (target.GetComponent<Camera>() != null && target != Camera.main.transform) ||
                (!Globals.isDesktopMode && target.name.Contains("KB")))
            {
                target = Camera.main.transform;
            }
        }
    }

    private void UpdateNavigationAndMovement()
    {
        if (agent == null) return;
        if (currentState == CompanionState.Falling || currentState == CompanionState.GettingUp || currentState == CompanionState.Pulled) return;

        if (!agent.enabled || !agent.isOnNavMesh)
        {
            TrySnapToNavMesh();
            if (!agent.enabled || !agent.isOnNavMesh) return;
        }

        if (isFollowing && target != null)
        {
            // Calculate horizontal distance ignoring height offset (e.g. camera at eye level)
            float horizontalDist = Vector2.Distance(
                new Vector2(transform.position.x, transform.position.z),
                new Vector2(target.position.x, target.position.z)
            );

            if (horizontalDist > stoppingDistance)
            {
                agent.isStopped = false;

                // Dynamically adjust speed based on distance
                if (horizontalDist > runDistance)
                {
                    agent.speed = runSpeed;
                    currentState = CompanionState.Running;
                }
                else
                {
                    agent.speed = walkSpeed;
                    currentState = CompanionState.Walking;
                }

                // Rate-limited repath check to prevent canceling in-flight paths every frame
                if (!agent.pathPending && Time.time >= nextRepathTime)
                {
                    Vector3 groundSearchPos = new Vector3(target.position.x, transform.position.y, target.position.z);
                    Vector3 dest = target.position;
                    if (NavMesh.SamplePosition(groundSearchPos, out NavMeshHit hit, 5.0f, NavMesh.AllAreas))
                    {
                        dest = hit.position;
                    }
                    else if (NavMesh.SamplePosition(target.position, out NavMeshHit targetHit, 5.0f, NavMesh.AllAreas))
                    {
                        dest = targetHit.position;
                    }

                    if (Vector3.SqrMagnitude(dest - lastSampledDestination) > 0.25f || !agent.hasPath)
                    {
                        lastSampledDestination = dest;
                        agent.SetDestination(dest);
                    }

                    nextRepathTime = Time.time + 0.25f;
                }
            }
            else
            {
                if (!agent.isStopped)
                {
                    agent.isStopped = true;
                    agent.ResetPath();
                }
                currentState = CompanionState.Idle;
            }
        }
        else if (!isFollowing)
        {
            if (agent.hasPath && agent.remainingDistance <= agent.stoppingDistance)
            {
                agent.isStopped = true;
                currentState = CompanionState.Idle;
            }
        }

        // Custom smooth rotation toward movement direction or desired path direction
        Vector3 moveDir = Vector3.zero;
        if (agent.hasPath && !agent.isStopped && agent.desiredVelocity.sqrMagnitude > 0.04f)
        {
            moveDir = agent.desiredVelocity;
        }
        else if (smoothedVelocity.sqrMagnitude > 0.04f)
        {
            moveDir = smoothedVelocity;
        }

        if (moveDir.sqrMagnitude > 0.04f)
        {
            moveDir.y = 0f;
            Quaternion targetRot = Quaternion.LookRotation(moveDir.normalized);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSpeed * Time.deltaTime);
        }
        else if (currentState == CompanionState.Idle && target != null)
        {
            // Gently face player if close enough
            Vector3 toTarget = (target.position - transform.position);
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude > 0.1f && toTarget.sqrMagnitude < 25f)
            {
                Quaternion targetRot = Quaternion.LookRotation(toTarget.normalized);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 2.0f * Time.deltaTime);
            }
        }
    }

    private void UpdateAnimations()
    {
        if (animator == null) return;
        if (currentState == CompanionState.Falling || currentState == CompanionState.GettingUp) return;

        // 1. Calculate actual transform-based velocity
        Vector3 positionDelta = transform.position - lastPosition;
        lastPosition = transform.position;

        float dt = Time.deltaTime;
        Vector3 measuredVelocity = dt > 0.0001f ? positionDelta / dt : Vector3.zero;
        measuredVelocity.y = 0f; // Focus on horizontal motion

        // 2. Query NavMeshAgent velocity if active
        Vector3 agentVelocity = Vector3.zero;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agentVelocity = agent.velocity;
            agentVelocity.y = 0f;
        }

        // 3. Choose the most active velocity (handles NavMesh pathing, physics, or direct transform moves)
        Vector3 activeVelocity = (agentVelocity.sqrMagnitude > measuredVelocity.sqrMagnitude) ? agentVelocity : measuredVelocity;

        // Smooth velocity to prevent jitter
        smoothedVelocity = Vector3.Lerp(smoothedVelocity, activeVelocity, 12f * Time.deltaTime);

        float currentSpeed = smoothedVelocity.magnitude;
        bool isMoving = currentSpeed > 0.08f;

        float targetForwardSpeed = 0f;
        float targetSidewaysSpeed = 0f;
        float targetSpeed = 0f;

        if (isMoving)
        {
            // Convert to character local space
            Vector3 localVel = transform.InverseTransformDirection(smoothedVelocity);

            // Normalized locomotion axes [-1, 1] scaled by walkSpeed
            targetForwardSpeed = Mathf.Clamp(localVel.z / walkSpeed, -1f, 1f);
            targetSidewaysSpeed = Mathf.Clamp(localVel.x / walkSpeed, -1f, 1f);

            // Responsive forward bias: if character is moving primarily forward, ensure a prominent walk animation
            if (targetForwardSpeed > 0.15f)
            {
                targetForwardSpeed = Mathf.Max(targetForwardSpeed, 0.7f);
            }

            // Determine speed parameter for outer blend tree (1 = walk, 3 = run; or 1..2 for stand_tired_idle)
            int currentLayer0Hash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            if (currentLayer0Hash == StandTiredIdleHash)
            {
                targetSpeed = Mathf.Clamp(1f + currentSpeed / walkSpeed, 1f, 2f);
            }
            else if (currentState == CompanionState.Running || currentSpeed > walkSpeed * 1.15f)
            {
                targetSpeed = Mathf.Lerp(1f, 3f, Mathf.InverseLerp(walkSpeed, runSpeed, currentSpeed));
            }
            else
            {
                targetSpeed = Mathf.Clamp(currentSpeed / walkSpeed, 0.7f, 1.3f);
            }
        }

        currentForwardSpeed = Mathf.Lerp(currentForwardSpeed, targetForwardSpeed, 12f * Time.deltaTime);
        currentSidewaysSpeed = Mathf.Lerp(currentSidewaysSpeed, targetSidewaysSpeed, 12f * Time.deltaTime);
        currentAnimSpeed = Mathf.Lerp(currentAnimSpeed, targetSpeed, 12f * Time.deltaTime);

        SetAnimatorFloat(ForwardSpeedHash, currentForwardSpeed);
        SetAnimatorFloat(SidewaysSpeedHash, currentSidewaysSpeed);
        SetAnimatorFloat(SpeedHash, currentAnimSpeed);

        float cycleRate = isMoving ? Mathf.Max(0.8f, currentAnimSpeed) : 0.4f;
        locomotionCyclePhase = (locomotionCyclePhase + Time.deltaTime * cycleRate) % 1f;
        SetAnimatorFloat(SyncLocomotionHappyHash, locomotionCyclePhase);
        SetAnimatorFloat(SyncLocomotionAngryHash, locomotionCyclePhase);

        // Backward compatibility for existing VelocityX blend trees (only if parameter exists)
        SetAnimatorFloat(VelocityXHash, isMoving ? 1f : 0f);

        if (cachedHeadpat == null)
        {
            cachedHeadpat = GetComponent<Viva.Characters.Interactions.HeadpatInteraction>();
        }

        bool isHeadpatActive = cachedHeadpat != null && cachedHeadpat.IsActive;
        if (!isHeadpatActive && !animator.IsInTransition(0))
        {
            int stateHash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            if (isMoving)
            {
                if (stateHash != StandHappyLoopHash && stateHash != StandAngryLoopHash && stateHash != StandTiredIdleHash)
                {
                    if (stateHash == StandWaitAnnoyedLoopHash)
                    {
                        switchedFromAnnoyedIdle = true;
                    }

                    string moveState = "stand_happy_loop";
                    if (cachedHeadpat != null)
                    {
                        if (cachedHeadpat.IsTired) moveState = "stand_tired_idle";
                        else if (cachedHeadpat.MoodStatus == Viva.Characters.Interactions.HeadpatInteraction.CharacterMoodStatus.Angry) moveState = "stand_angry_loop";
                    }

                    animator.CrossFadeInFixedTime(moveState, 0.2f, 0);
                    if (animator.layerCount > 1)
                    {
                        animator.CrossFadeInFixedTime(moveState, 0.2f, 1);
                    }
                }
            }
            else if (switchedFromAnnoyedIdle)
            {
                switchedFromAnnoyedIdle = false;
                animator.CrossFadeInFixedTime("stand_wait_annoyed_loop", 0.25f, 0);
                if (animator.layerCount > 1)
                {
                    animator.CrossFadeInFixedTime("stand_wait_annoyed_loop", 0.25f, 1);
                }
            }
        }
    }

    /// <summary>
    /// Head, neck, and eye tracking adapted from legacy Doll.Vision LookAtBone.
    /// Prioritizes an approaching hand within reach in the forward FOV cone, otherwise tracks the player camera.
    /// </summary>
    private void UpdateHeadTracking()
    {
        if (headBone == null) return;
        if (currentState == CompanionState.Falling || currentState == CompanionState.GettingUp) return;

        bool inView = ResolveLookTarget(out Vector3 desiredLookPos);
        float targetWeight = inView ? lookAtWeight : 0f;
        smoothedLookWeight = Mathf.MoveTowards(smoothedLookWeight, targetWeight, 3.0f * Time.deltaTime);

        if (smoothedLookWeight <= 0.001f)
        {
            hasSmoothedLookPoint = false;
            lastHeadDelta = Quaternion.Slerp(lastHeadDelta, Quaternion.identity, Time.deltaTime * 6f);
            return;
        }

        if (!hasSmoothedLookPoint)
        {
            smoothedLookPoint = desiredLookPos;
            hasSmoothedLookPoint = true;
        }
        else
        {
            smoothedLookPoint = Vector3.Lerp(smoothedLookPoint, desiredLookPos, Mathf.Clamp01(Time.deltaTime * 10f));
        }

        Vector3 eyesToTarget = smoothedLookPoint - headBone.position;
        if (eyesToTarget.sqrMagnitude < 0.0001f) return;

        float smoothEase = EaseInOutCubic(smoothedLookWeight);

        // 1. Rotate neck slightly toward target pitch
        if (neckBone != null)
        {
            Vector3 neckEuler = neckBone.localEulerAngles;
            float pitchOffset = Mathf.Atan2(-eyesToTarget.y, Mathf.Sqrt(eyesToTarget.x * eyesToTarget.x + eyesToTarget.z * eyesToTarget.z)) * Mathf.Rad2Deg;
            pitchOffset = Mathf.Clamp(pitchOffset * 0.25f, -maxNeckPitch, maxNeckPitch);
            neckEuler.x += pitchOffset;
            neckBone.localEulerAngles = Vector3.LerpUnclamped(neckBone.localEulerAngles, neckEuler, smoothEase * 0.4f);
        }

        // 2. Rotate head using axis-independent world delta from character forward (works on both Dolls and Humanoid .viva)
        Quaternion cachedHeadRot = headBone.rotation;
        Quaternion rawDelta = Quaternion.FromToRotation(transform.forward, eyesToTarget.normalized);
        rawDelta.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f) angle -= 360f;
        angle = Mathf.Clamp(angle, -maxHeadAngle, maxHeadAngle);
        Quaternion clampedDelta = axis.sqrMagnitude > 0.0001f
            ? Quaternion.AngleAxis(angle, axis)
            : Quaternion.identity;

        lastHeadDelta = Quaternion.Slerp(lastHeadDelta, clampedDelta, Mathf.Clamp01(Time.deltaTime * 8f));
        Quaternion targetHeadRot = lastHeadDelta * cachedHeadRot;
        headBone.rotation = Quaternion.Slerp(cachedHeadRot, targetHeadRot, smoothEase * 0.85f);

        // 3. Eye tracking (if Humanoid eye bones exist)
        UpdateEyeTracking(smoothedLookPoint, smoothEase);
    }

    private bool ResolveLookTarget(out Vector3 lookPos)
    {
        lookPos = Vector3.zero;
        Vector3 headPos = headBone.position;
        Vector3 forward = transform.forward;

        // Refresh hand cache periodically
        if (cachedHands == null || Time.time >= nextHandCacheTime)
        {
            cachedHands = FindObjectsByType<HandGrabSystem>(FindObjectsSortMode.None);
            nextHandCacheTime = Time.time + 2.0f;
        }

        // Prioritize an approaching/nearby hand in front of the character (within 1.2m)
        HandGrabSystem bestHand = null;
        Vector3 bestHandPos = Vector3.zero;
        float bestScore = 0f;
        float dt = Mathf.Max(0.0001f, Time.deltaTime);

        if (cachedHands != null)
        {
            foreach (var hand in cachedHands)
            {
                if (hand == null || !hand.isActiveAndEnabled || hand.IsHolding) continue;
                Transform t = hand.EffectiveTargetBone != null ? hand.EffectiveTargetBone : hand.transform;
                Vector3 pos = t.position;

                prevHandPositions.TryGetValue(hand, out Vector3 prevPos);
                prevHandPositions[hand] = pos;
                float speed = prevPos != Vector3.zero ? Vector3.Distance(pos, prevPos) / dt : 0f;

                Vector3 toHand = pos - headPos;
                float dist = toHand.magnitude;
                if (dist > 1.2f) continue;

                Vector3 flatDir = toHand;
                flatDir.y = 0f;
                if (flatDir.sqrMagnitude > 0.0001f && Vector3.Angle(forward, flatDir) >= 85.0f) continue;

                // Focus on hands that are moving toward/near the head or very close (<0.6m)
                if (speed > 0.15f || dist < 0.6f)
                {
                    float score = (1.2f - dist) + speed * 0.5f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestHand = hand;
                        bestHandPos = pos;
                    }
                }
            }
        }

        if (bestHand != null)
        {
            lookPos = bestHandPos;
            return true;
        }

        // Otherwise track the player camera if within the forward 85-degree FOV cone
        if (target == null) return false;
        Vector3 eyesToCam = target.position - headPos;
        Vector3 flatCamDir = eyesToCam;
        flatCamDir.y = 0f;
        if (Vector3.Angle(forward, flatCamDir) < 85.0f && eyesToCam.sqrMagnitude < 64.0f)
        {
            lookPos = target.position;
            return true;
        }
        return false;
    }

    private void UpdateEyeTracking(Vector3 worldLookPos, float weight)
    {
        if (leftEyeBone == null && rightEyeBone == null) return;

        RotateEyeBone(leftEyeBone, worldLookPos, weight);
        RotateEyeBone(rightEyeBone, worldLookPos, weight);
    }

    private static void RotateEyeBone(Transform eye, Vector3 worldLookPos, float weight)
    {
        if (eye == null || eye.parent == null) return;
        Vector3 dir = (worldLookPos - eye.position).normalized;
        if (dir.sqrMagnitude < 0.0001f) return;

        Quaternion targetWorld = Quaternion.LookRotation(dir, eye.parent.up);
        Quaternion clamped = Quaternion.RotateTowards(eye.rotation, targetWorld, 18f);
        eye.rotation = Quaternion.Slerp(eye.rotation, clamped, weight * 0.7f);
    }

    private void UpdateBlinking()
    {
        if (!enableBlinking || headSMR == null || eyelidBSIndices.Count == 0) return;

        if (!isBlinking && Time.time >= nextBlinkTime)
        {
            isBlinking = true;
            blinkAmount = 0f;
            StartCoroutine(BlinkRoutine());
        }
    }

    private IEnumerator BlinkRoutine()
    {
        // Close eyes
        float t = 0f;
        while (t < 0.08f)
        {
            if (!enableBlinking) { isBlinking = false; yield break; }
            t += Time.deltaTime;
            blinkAmount = Mathf.Clamp01(t / 0.08f);
            SetEyelidWeight(blinkAmount * 100f);
            yield return null;
        }

        // Open eyes
        t = 0f;
        while (t < 0.12f)
        {
            if (!enableBlinking) { isBlinking = false; yield break; }
            t += Time.deltaTime;
            blinkAmount = 1f - Mathf.Clamp01(t / 0.12f);
            SetEyelidWeight(blinkAmount * 100f);
            yield return null;
        }

        SetEyelidWeight(0f);
        isBlinking = false;
        nextBlinkTime = Time.time + Random.Range(minBlinkInterval, maxBlinkInterval);
    }

    private void SetEyelidWeight(float weight)
    {
        if (headSMR == null) return;
        foreach (int idx in eyelidBSIndices)
        {
            headSMR.SetBlendShapeWeight(idx, weight);
        }
    }

    private void UpdateFacialExpressions()
    {
        if (headSMR == null || smileBSIndices.Count == 0) return;

        if (happyTimer > 0f)
        {
            happyTimer -= Time.deltaTime;
            float smileWeight = Mathf.Clamp01(happyTimer) * 80f;
            foreach (int idx in smileBSIndices)
            {
                headSMR.SetBlendShapeWeight(idx, smileWeight);
            }
        }
    }

    private void UpdateIdleChatter()
    {
        if (!enableIdleVoice || (voiceSource != null && voiceSource.isPlaying) || currentState != CompanionState.Idle) return;

        if (Time.time >= nextIdleVoiceTime)
        {
            nextIdleVoiceTime = Time.time + Random.Range(minIdleVoiceInterval, maxIdleVoiceInterval);
            SpeakFromPoolOrLine(idleClips, VoiceLine.MISC_IDLE);
        }
    }

    #region Command & Interaction Handling

    public void ReceiveCommand(string commandID)
    {
        Debug.Log($"[CharacterAI] Received command: {commandID}");

        switch (commandID)
        {
            case "Follow":
                SetFollowing(true);
                SpeakFromPoolOrLine(followClips, VoiceLine.WIN);
                break;

            case "Stop":
                SetFollowing(false);
                SpeakFromPoolOrLine(stopClips, VoiceLine.STOP);
                break;

            case "Wave":
                TriggerWave();
                break;

            case "Headpat":
                TriggerHeadpat();
                SpeakFromPoolOrLine(headpatClips, VoiceLine.HEADPAT_HAPPY);
                break;

            case "Knockdown":
            case "Push":
                if (TryGetComponent<CharacterPhysicalReaction>(out var physReact))
                {
                    physReact.TriggerKnockdown();
                }
                break;

            default:
                Debug.LogWarning($"[CharacterAI] Unhandled command: {commandID}");
                break;
        }
    }

    public void SetFollowing(bool follow)
    {
        isFollowing = follow;
        if (!isFollowing && agent != null && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.ResetPath();
        }
    }

    public void ToggleFollowing()
    {
        SetFollowing(!isFollowing);
        if (isFollowing)
        {
            SpeakFromPoolOrLine(followClips, VoiceLine.WIN);
        }
        else
        {
            SpeakFromPoolOrLine(stopClips, VoiceLine.STOP);
        }
    }

    public void TriggerWave()
    {
        if (animator != null)
        {
            animator.CrossFadeInFixedTime("stand_wave_happy_right", 0.2f);
            StartCoroutine(ResetWaveRoutine());
        }
    }

    private IEnumerator ResetWaveRoutine()
    {
        yield return new WaitForSeconds(2.5f);
        ReturnToLocomotion();
    }

    public void TriggerHappySmile(float duration = 3.5f)
    {
        happyTimer = Mathf.Max(happyTimer, duration);
    }

    public void TriggerHeadpat()
    {
        happyTimer = 3.5f;
        if (animator != null)
        {
            SetAnimatorFloat(HeadpatProperHash, 1.0f);
            animator.CrossFadeInFixedTime("stand_headpat_happy_proper_loop", 0.2f);
            StartCoroutine(ResetHeadpatRoutine());
        }
    }

    private IEnumerator ResetHeadpatRoutine()
    {
        yield return new WaitForSeconds(3.0f);
        if (animator != null)
        {
            SetAnimatorFloat(HeadpatProperHash, 0f);
        }
        ReturnToLocomotion();
    }

    public void ReturnToLocomotion()
    {
        if (animator == null) return;

        string legsState = "stand_happy_loop";
        string torsoState = "stand_happy_loop";
        string faceState = "stand_happy_idle";

        var headpat = GetComponent<Viva.Characters.Interactions.HeadpatInteraction>();
        if (headpat != null)
        {
            if (headpat.IsTired)
            {
                legsState = "stand_tired_idle";
                torsoState = "stand_tired_idle";
                faceState = "stand_tired_idle";
            }
            else if (headpat.MoodStatus == Viva.Characters.Interactions.HeadpatInteraction.CharacterMoodStatus.Angry)
            {
                legsState = "stand_angry_loop";
                torsoState = "stand_angry_loop";
                faceState = "stand_angry_idle";
            }
            else if (headpat.MoodStatus == Viva.Characters.Interactions.HeadpatInteraction.CharacterMoodStatus.Neutral)
            {
                bool movingNow = smoothedVelocity.sqrMagnitude > 0.01f || (agent != null && agent.enabled && agent.velocity.sqrMagnitude > 0.01f);
                legsState = movingNow ? "stand_happy_loop" : "stand_wait_annoyed_loop";
                torsoState = movingNow ? "stand_happy_loop" : "stand_wait_annoyed_loop";
                faceState = "stand_wait_annoyed_loop";
                switchedFromAnnoyedIdle = movingNow;
            }
        }

        animator.CrossFadeInFixedTime(legsState, 0.35f, 0);
        if (animator.layerCount > 1)
        {
            animator.CrossFadeInFixedTime(torsoState, 0.35f, 1);
        }
        if (animator.layerCount > 2)
        {
            animator.CrossFadeInFixedTime(faceState, 0.35f, 2);
        }
    }

    private void HandleFollowHotkey()
    {
        ToggleFollowing();
    }

    private void HandleMoveCharaToCamera()
    {
        if (Camera.main == null || agent == null || !agent.enabled || !agent.isOnNavMesh) return;

        Ray ray = new Ray(Camera.main.transform.position, Camera.main.transform.forward);
        if (Physics.Raycast(ray, out RaycastHit hit, 100f))
        {
            if (NavMesh.SamplePosition(hit.point, out NavMeshHit navHit, 4f, NavMesh.AllAreas))
            {
                isFollowing = false;
                agent.isStopped = false;
                agent.SetDestination(navHit.position);
                SpeakFromPoolOrLine(followClips, VoiceLine.WIN);
            }
        }
    }

    #endregion

    #region Voice Helper Methods

    public void SpeakFromPoolOrLine(List<AudioClip> pool, VoiceLine fallbackLine)
    {
        if (pool != null && pool.Count > 0)
        {
            PlayRandomVoice(pool);
            return;
        }
        voiceController?.Speak(fallbackLine);
    }

    public void Speak(VoiceLine line, bool bindToCurrentAnim = false)
    {
        voiceController?.Speak(line, bindToCurrentAnim);
    }

    public void PlayVoice(AudioClip clip)
    {
        if (clip == null || voiceSource == null) return;
        voiceSource.Stop();
        voiceSource.clip = clip;
        voiceSource.Play();
    }

    public void PlayRandomVoice(List<AudioClip> pool)
    {
        if (pool == null || pool.Count == 0 || voiceSource == null) return;
        AudioClip chosen = pool[Random.Range(0, pool.Count)];
        PlayVoice(chosen);
    }

    #endregion

    private static float EaseInOutCubic(float t)
    {
        return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f;
    }
}
