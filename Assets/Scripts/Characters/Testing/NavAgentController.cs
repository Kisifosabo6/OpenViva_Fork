using NaughtyAttributes;
using System.Collections;
using UnityEngine;
using UnityEngine.AI;

public class NavAgentController : MonoBehaviour
{
    private static readonly int VelocityXHash = Animator.StringToHash("VelocityX");
    private static readonly int SpeedHash = Animator.StringToHash("speed");
    private static readonly int ForwardSpeedHash = Animator.StringToHash("forwardSpeed");
    private static readonly int SidewaysSpeedHash = Animator.StringToHash("sidewaysSpeed");
    private static readonly int SyncLocomotionHappyHash = Animator.StringToHash("sync_locomotion_happy");
    private static readonly int SyncLocomotionAngryHash = Animator.StringToHash("sync_locomotion_angry");
    private static readonly int StandWaitAnnoyedLoopHash = Animator.StringToHash("stand_wait_annoyed_loop");
    private static readonly int StandTiredIdleHash = Animator.StringToHash("stand_tired_idle");
    [Header("Settings")]
    public float turnSpeed = 5;

    [Header("Follow Settings")]
    [Tooltip("The Transform this agent should follow")]
    public Transform target;
    [Tooltip("When true, follow the target. When false, idle")]
    public bool isFollowing = false;
    [Tooltip("How often (in seconds) the agent checks the target's position")]
    public float updateInterval = 0.3f;
    [Tooltip("How far the target must move before a new path is calculated")]
    public float movementThreshold = 0.5f;

    [Header("Raycast Settings")]
    public float maxRayDistance = 1000f;
    public LayerMask groundLayer = ~0;

    [Header("NavMesh Sampling")]
    [Tooltip("How far to search for a valid NavMesh point")]
    public float maxSampleDistance = 5f;
    public int navMeshAreaMask = NavMesh.AllAreas;

    [Header("Debug")]
    public Vector3 startingCoords;
    [SerializeField] private Camera _cam;

    private NavMeshAgent _agent;
    private Animator _animator;
    private bool _hasVelocityXParam;
    private bool _hasSpeedParam;
    private bool _hasForwardSpeedParam;
    private bool _hasSidewaysSpeedParam;
    private bool _hasSyncHappyParam;
    private bool _hasSyncAngryParam;
    private RuntimeAnimatorController _cachedController;
    private Vector3[] _cornerBuffer = new Vector3[64];
    private Vector3 _smoothedVelocity;
    private float _currentForwardSpeed;
    private float _currentSidewaysSpeed;
    private float _currentAnimSpeed;
    private float _locomotionCyclePhase;
    private bool _switchedFromAnnoyedIdle;

    private Vector3 _lastTargetPosition;
    private Coroutine _behaviorCoroutine;

    void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
        _animator = GetComponent<Animator>();
        CacheAnimatorParams();
    }

    private void CacheAnimatorParams()
    {
        _hasVelocityXParam = false;
        _hasSpeedParam = false;
        _hasForwardSpeedParam = false;
        _hasSidewaysSpeedParam = false;
        _hasSyncHappyParam = false;
        _hasSyncAngryParam = false;
        _cachedController = _animator != null ? _animator.runtimeAnimatorController : null;
        if (_cachedController == null) return;
        foreach (var p in _animator.parameters)
        {
            if (p.nameHash == VelocityXHash) _hasVelocityXParam = true;
            else if (p.nameHash == SpeedHash) _hasSpeedParam = true;
            else if (p.nameHash == ForwardSpeedHash) _hasForwardSpeedParam = true;
            else if (p.nameHash == SidewaysSpeedHash) _hasSidewaysSpeedParam = true;
            else if (p.nameHash == SyncLocomotionHappyHash) _hasSyncHappyParam = true;
            else if (p.nameHash == SyncLocomotionAngryHash) _hasSyncAngryParam = true;
        }
    }

    void Start()
    {
        _cam = Camera.main;

        if (_cam == null)
            Debug.LogError("No Main Camera found! Make sure your camera is tagged as 'MainCamera'.");
    }

    void FixedUpdate()
    {
        if (_animator != null && _agent != null)
        {
            if (_animator.runtimeAnimatorController != _cachedController)
            {
                CacheAnimatorParams();
            }

            Vector3 agentVel = _agent.velocity;
            agentVel.y = 0f;
            float dt = Time.fixedDeltaTime;
            _smoothedVelocity = Vector3.Lerp(_smoothedVelocity, agentVel, 12f * dt);

            float currentSpeed = _smoothedVelocity.magnitude;
            bool isMoving = currentSpeed > 0.08f;

            float refWalkSpeed = _agent.speed > 0.1f ? _agent.speed : 1.5f;
            float targetForwardSpeed = 0f;
            float targetSidewaysSpeed = 0f;
            float targetSpeed = 0f;

            if (isMoving)
            {
                Vector3 localVel = transform.InverseTransformDirection(_smoothedVelocity);
                targetForwardSpeed = Mathf.Clamp(localVel.z / refWalkSpeed, -1f, 1f);
                targetSidewaysSpeed = Mathf.Clamp(localVel.x / refWalkSpeed, -1f, 1f);

                if (targetForwardSpeed > 0.15f)
                {
                    targetForwardSpeed = Mathf.Max(targetForwardSpeed, 0.7f);
                }

                bool isTiredState = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash == StandTiredIdleHash;
                targetSpeed = isTiredState
                    ? Mathf.Clamp(1f + currentSpeed / refWalkSpeed, 1f, 2f)
                    : Mathf.Clamp(currentSpeed / refWalkSpeed, 0.7f, 1.3f);
            }

            _currentForwardSpeed = Mathf.Lerp(_currentForwardSpeed, targetForwardSpeed, 12f * dt);
            _currentSidewaysSpeed = Mathf.Lerp(_currentSidewaysSpeed, targetSidewaysSpeed, 12f * dt);
            _currentAnimSpeed = Mathf.Lerp(_currentAnimSpeed, targetSpeed, 12f * dt);

            if (_hasForwardSpeedParam) _animator.SetFloat(ForwardSpeedHash, _currentForwardSpeed);
            if (_hasSidewaysSpeedParam) _animator.SetFloat(SidewaysSpeedHash, _currentSidewaysSpeed);
            if (_hasSpeedParam) _animator.SetFloat(SpeedHash, _currentAnimSpeed);

            // If body is in a static mood idle (e.g. Neutral -> stand_wait_annoyed_loop),
            // crossfade legs & torso to stand_happy_loop while walking, preserving Layer 2 (face) mood expression.
            if (isMoving && !_animator.IsInTransition(0) &&
                _animator.GetCurrentAnimatorStateInfo(0).shortNameHash == StandWaitAnnoyedLoopHash)
            {
                _switchedFromAnnoyedIdle = true;
                _animator.CrossFadeInFixedTime("stand_happy_loop", 0.2f, 0);
                if (_animator.layerCount > 1)
                {
                    _animator.CrossFadeInFixedTime("stand_happy_loop", 0.2f, 1);
                }
            }
            else if (!isMoving && _switchedFromAnnoyedIdle && !_animator.IsInTransition(0))
            {
                _switchedFromAnnoyedIdle = false;
                _animator.CrossFadeInFixedTime("stand_wait_annoyed_loop", 0.25f, 0);
                if (_animator.layerCount > 1)
                {
                    _animator.CrossFadeInFixedTime("stand_wait_annoyed_loop", 0.25f, 1);
                }
            }

            if (_hasSyncHappyParam || _hasSyncAngryParam)
            {
                float cycleRate = isMoving ? Mathf.Max(0.8f, _currentAnimSpeed) : 0.4f;
                _locomotionCyclePhase = (_locomotionCyclePhase + dt * cycleRate) % 1f;
                if (_hasSyncHappyParam) _animator.SetFloat(SyncLocomotionHappyHash, _locomotionCyclePhase);
                if (_hasSyncAngryParam) _animator.SetFloat(SyncLocomotionAngryHash, _locomotionCyclePhase);
            }

            float velocityX = isMoving ? 1f : 0f;
            if (_hasVelocityXParam)
            {
                _animator.SetFloat(VelocityXHash, velocityX);
            }

            if (velocityX > 0.1f && !_agent.pathPending)
            {
                FaceTarget(GetNextPathpoint());
            }
        }
    }

    private void OnEnable()
    {
        PlayerManager.OnMoveCharaToCamera += MoveAgentToCameraLookPoint;

        _behaviorCoroutine = StartCoroutine(AgentBehaviorRoutine());

        Globals.OnFollowCalled += ToggleFollowing;
    }

    private void OnDestroy()
    {
        PlayerManager.OnMoveCharaToCamera -= MoveAgentToCameraLookPoint;

        if (_behaviorCoroutine != null)
        {
            StopCoroutine(_behaviorCoroutine);
        }

        Globals.OnFollowCalled -= ToggleFollowing;
    }

    private IEnumerator AgentBehaviorRoutine()
    {
        WaitForSeconds wait = new(updateInterval);
        float sqrThreshold = movementThreshold * movementThreshold;

        while (true)
        {
            if (isFollowing && target != null)
            {
                // Unpause if the agent was previously explicitly stopped
                if (_agent.isStopped && _agent.isOnNavMesh)
                {
                    _agent.isStopped = false;
                }

                // Only recalculate path if target has moved significantly
                if ((target.position - _lastTargetPosition).sqrMagnitude > sqrThreshold)
                {
                    if (_agent.isOnNavMesh)
                    {
                        _agent.SetDestination(target.position);
                        _lastTargetPosition = target.position;

                        Debug.Log($"--- FOLLOWING {target.gameObject.name} with position {target.position}");
                    }
                }
            }

            yield return wait;
        }
    }

    [Button("Toggle Follow Target", EButtonEnableMode.Playmode)]
    public void ToggleFollowing()
    {
        isFollowing = !isFollowing;
        if (!isFollowing)
        {
            IdleInPlace();
        }
    }

    [Button("Idle In Place", EButtonEnableMode.Playmode)]
    public void IdleInPlace()
    {
        isFollowing = false;

        if (_agent.isOnNavMesh)
        {
            _agent.ResetPath();
            _agent.velocity = Vector3.zero;
        }
    }

    [Button("Move To Start Position", EButtonEnableMode.Playmode)]
    public void MoveToStart()
    {
        isFollowing = false;

        if (_agent.isOnNavMesh)
        {
            _agent.SetDestination(startingCoords);
        }
    }

    private void MoveAgentToCameraLookPoint()
    {
        isFollowing = false;

        _cam = GetActiveMainCamera();

        if (_cam == null) return;

        // Ray from camera center in the direction its facing
        Ray ray = new(_cam.transform.position, _cam.transform.forward);

        if (Physics.Raycast(ray, out RaycastHit hit, maxRayDistance, groundLayer))
        {
            Vector3 targetPoint = hit.point;

            // Find the nearest valid point on the NavMesh
            if (NavMesh.SamplePosition(targetPoint, out NavMeshHit navHit, maxSampleDistance, navMeshAreaMask))
            {
                if (_agent.isOnNavMesh)
                {
                    _agent.SetDestination(navHit.position);
                }
                Debug.DrawLine(targetPoint, navHit.position, Color.green, 2f); // Visual feedback
            }
            else
            {
                Debug.LogWarning("No NavMesh point found near the raycast hit. Increase maxSampleDistance or check your NavMesh bake!");

                // Try the raw hit point anyway
                if (_agent.isOnNavMesh)
                {
                    _agent.SetDestination(targetPoint);
                }
            }
        }
        else
        {
            Debug.Log("Raycast did not hit anything on the selected layers!");
        }
    }

    protected Vector3 GetNextPathpoint()
    {
        NavMeshPath path = _agent.path;

        int cornerCount = path.GetCornersNonAlloc(_cornerBuffer);

        if (cornerCount < 2)
        {
            return _agent.destination;
        }

        for (int i = 0; i < cornerCount; i++)
        {
            if (Vector3.Distance(_agent.transform.position, _cornerBuffer[i]) < 1)
            {
                if (i + 1 < cornerCount)
                {
                    return _cornerBuffer[i + 1];
                }

                break;
            }
        }

        return _agent.destination;
    }

    public void FaceTarget(Vector3 target)
    {
        Quaternion targetRotation = Quaternion.LookRotation(target - transform.position);

        Vector3 currentEulerAngles = transform.rotation.eulerAngles;

        float yRotation = Mathf.LerpAngle(currentEulerAngles.y, targetRotation.eulerAngles.y, turnSpeed * Time.deltaTime);

        transform.rotation = Quaternion.Euler(currentEulerAngles.x, yRotation, currentEulerAngles.z);
    }

    private Camera GetActiveMainCamera()
    {
        Camera cam = Camera.main;
        if (cam != null && cam.isActiveAndEnabled)
            return cam;

        foreach (Camera c in Camera.allCameras)
        {
            if (c.CompareTag(TagConstants.MainCamera) && c.isActiveAndEnabled)
                return c;
        }
        return null;
    }
}
