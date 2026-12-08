using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Climbing;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets;

/// <summary>
/// Manages VR side-button (grip) laser activation on each hand for UI and distant
/// IInteractable interaction, and disables XRI teleportation ("rubberband + area")
/// mechanics so they do not interfere with normal VR movement and interaction.
/// </summary>
public class VRLaserController : MonoBehaviour
{
    public static VRLaserController Instance { get; private set; }

    [Header("Laser Settings")]
    [SerializeField] private float laserMaxDistance = 6f;

    private Player _player;
    private PlayerVR_GrabController _vrGrabController;
    private bool _leftSideHeld;
    private bool _rightSideHeld;
    private bool _inputsBound;
    private bool _teleportDisabled;

    public bool IsLeftLaserActive => !Globals.isDesktopMode && _leftSideHeld && !IsHandBusy(true);
    public bool IsRightLaserActive => !Globals.isDesktopMode && _rightSideHeld && !IsHandBusy(false);

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Destroy(this);
            return;
        }

        _player = GetComponent<Player>() ?? FindFirstObjectByType<Player>();
    }

    private void Start()
    {
        _vrGrabController = GetComponentInChildren<PlayerVR_GrabController>(true)
                         ?? FindFirstObjectByType<PlayerVR_GrabController>();

        DisableTeleportationSystem();
        ConfigureLaserVisuals();
        BindInputs();
    }

    private void OnEnable()
    {
        BindInputs();
    }

    private void OnDisable()
    {
        UnbindInputs();
    }

    private void Update()
    {
        if (!_teleportDisabled)
        {
            DisableTeleportationSystem();
        }

        if (Globals.isDesktopMode)
        {
            SetInteractorFarCasting(true, false);
            SetInteractorFarCasting(false, false);
            return;
        }

        if (PlayerManager.Instance != null)
        {
            PlayerManager.Instance.ResolveVRInteractors();
        }

        SetInteractorFarCasting(true, IsLeftLaserActive);
        SetInteractorFarCasting(false, IsRightLaserActive);
    }

    public bool IsLaserActive(bool isLeft) => isLeft ? IsLeftLaserActive : IsRightLaserActive;

    public bool TryGetLaserRay(bool isLeft, out Ray ray)
    {
        ray = default;
        if (PlayerManager.Instance == null) return false;

        NearFarInteractor interactor = isLeft
            ? PlayerManager.Instance.VRLeftInteractor
            : PlayerManager.Instance.VRRightInteractor;

        if (interactor == null) return false;

        Transform origin = interactor.curveOrigin != null ? interactor.curveOrigin : interactor.transform;
        ray = new Ray(origin.position, origin.forward);
        return true;
    }

    public bool IsHoveringUI(bool isLeft)
    {
        if (PlayerManager.Instance == null) return false;

        NearFarInteractor interactor = isLeft
            ? PlayerManager.Instance.VRLeftInteractor
            : PlayerManager.Instance.VRRightInteractor;

        if (interactor == null) return false;

        return interactor.TryGetCurrentUIRaycastResult(out var result) && result.isValid;
    }

    public float LaserMaxDistance => laserMaxDistance;

    private bool IsHandBusy(bool isLeft)
    {
        if (_vrGrabController == null)
        {
            _vrGrabController = GetComponentInChildren<PlayerVR_GrabController>(true)
                             ?? FindFirstObjectByType<PlayerVR_GrabController>();
        }
        if (_vrGrabController == null) return false;

        HandGrabSystem hand = isLeft ? _vrGrabController.leftHandGrab : _vrGrabController.rightHandGrab;
        return hand != null && hand.IsHolding;
    }

    private void SetInteractorFarCasting(bool isLeft, bool active)
    {
        if (PlayerManager.Instance == null) return;

        NearFarInteractor interactor = isLeft
            ? PlayerManager.Instance.VRLeftInteractor
            : PlayerManager.Instance.VRRightInteractor;

        if (interactor != null && interactor.enableFarCasting != active)
        {
            interactor.enableFarCasting = active;
        }
    }

    /// <summary>
    /// Configures the NearFarInteractor line visuals to render as a straight laser
    /// rather than a bent/curved rubberband arc.
    /// </summary>
    public void ConfigureLaserVisuals()
    {
        if (PlayerManager.Instance == null) return;
        PlayerManager.Instance.ResolveVRInteractors();

        ConfigureSingleVisual(PlayerManager.Instance.VRLeftInteractor);
        ConfigureSingleVisual(PlayerManager.Instance.VRRightInteractor);
    }

    private static void ConfigureSingleVisual(NearFarInteractor interactor)
    {
        if (interactor == null) return;

        var visual = interactor.GetComponentInChildren<CurveVisualController>(true);
        if (visual != null)
        {
            visual.extendLineToEmptyHit = true;
            if (visual.noValidHitProperties != null)
            {
                visual.noValidHitProperties.smoothlyCurveLine = false;
                visual.noValidHitProperties.lineBendRatio = 0f;
            }
        }

        // Render the laser LineRenderer on the NoPost layer so NoPostCamVR draws it
        // after opaque NoPost objects (like the pause book) rather than behind them.
        int noPostLayer = LayerMask.NameToLayer("NoPost");
        if (noPostLayer >= 0)
        {
            foreach (var lr in interactor.GetComponentsInChildren<LineRenderer>(true))
            {
                lr.gameObject.layer = noPostLayer;
            }

            // Ensure CurveInteractionCaster includes NoPost in its raycastMask so
            // TrackedDeviceGraphicRaycaster does not skip NoPost UI elements (e.g. LeftPage).
            foreach (var caster in interactor.GetComponentsInChildren<CurveInteractionCaster>(true))
            {
                caster.raycastMask |= (1 << noPostLayer);
            }
        }
    }

    /// <summary>
    /// Disables XRI VR Template teleportation components (Teleport Interactors,
    /// TeleportationProviders, TeleportationAreas/Anchors) so thumbstick movement
    /// never triggers the curved rubberband teleport arc.
    /// </summary>
    public void DisableTeleportationSystem()
    {
        var actionManagers = FindObjectsByType<ControllerInputActionManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var manager in actionManagers)
        {
            if (manager == null) continue;
            // Disable teleport without toggling smoothMotionEnabled, which would disable Turn/SnapTurn on the right controller.
            manager.teleportEnabled = false;
        }

        var rayInteractors = FindObjectsByType<XRRayInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var ray in rayInteractors)
        {
            if (ray != null && ray.name.IndexOf("Teleport", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ray.enabled = false;
                ray.gameObject.SetActive(false);
            }
        }

        var providers = FindObjectsByType<TeleportationProvider>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var p in providers)
        {
            if (p != null) p.enabled = false;
        }

        var climbInteractors = FindObjectsByType<ClimbTeleportInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var ci in climbInteractors)
        {
            if (ci != null)
            {
                ci.enabled = false;
                ci.gameObject.SetActive(false);
            }
        }

        var areas = FindObjectsByType<TeleportationArea>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var area in areas)
        {
            if (area != null) area.enabled = false;
        }

        var anchors = FindObjectsByType<TeleportationAnchor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var anchor in anchors)
        {
            if (anchor != null) anchor.enabled = false;
        }

        _teleportDisabled = true;
    }

    private void BindInputs()
    {
        if (_inputsBound) return;
        if (_player == null) _player = GetComponent<Player>() ?? FindFirstObjectByType<Player>();
        if (_player == null || _player.Controls == null) return;

        _player.Controls.Viva.VRLeftDrop.started += OnLeftSidePressed;
        _player.Controls.Viva.VRLeftDrop.canceled += OnLeftSideReleased;
        _player.Controls.Viva.VRRightDrop.started += OnRightSidePressed;
        _player.Controls.Viva.VRRightDrop.canceled += OnRightSideReleased;
        _inputsBound = true;
    }

    private void UnbindInputs()
    {
        if (!_inputsBound || _player == null || _player.Controls == null) return;

        _player.Controls.Viva.VRLeftDrop.started -= OnLeftSidePressed;
        _player.Controls.Viva.VRLeftDrop.canceled -= OnLeftSideReleased;
        _player.Controls.Viva.VRRightDrop.started -= OnRightSidePressed;
        _player.Controls.Viva.VRRightDrop.canceled -= OnRightSideReleased;
        _inputsBound = false;
    }

    private void OnLeftSidePressed(UnityEngine.InputSystem.InputAction.CallbackContext ctx) => _leftSideHeld = true;
    private void OnLeftSideReleased(UnityEngine.InputSystem.InputAction.CallbackContext ctx) => _leftSideHeld = false;
    private void OnRightSidePressed(UnityEngine.InputSystem.InputAction.CallbackContext ctx) => _rightSideHeld = true;
    private void OnRightSideReleased(UnityEngine.InputSystem.InputAction.CallbackContext ctx) => _rightSideHeld = false;
}
