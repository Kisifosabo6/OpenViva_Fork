using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

// Class that manages the player
[RequireComponent(typeof(Player))]
public class PlayerManager : MonoBehaviour
{
    public static PlayerManager Instance { get; private set; }

    [SerializeField] private SkinnedMeshRenderer _handSkin;
    [SerializeField] private GameObject _leftHandKB; // PlayerKB's left hand
    [SerializeField] private GameObject _rightHandKB; // PlayerKB's right hand

    public GameObject LeftHandKB => _leftHandKB;
    public GameObject RightHandKB => _rightHandKB;
    private List<PlayerVR_GrabObject> _itemList;

    // Static Events
    public static event Action OnMoveCharaToCamera;

    private ItemIndexes _itemIndexes;
    private Player _player;

    public bool LeftHandOccupied = false;
    public bool RightHandOccupied = false;

    public HapticImpulsePlayer VRLeftHaptics;
    public HapticImpulsePlayer VRRightHaptics;
    public NearFarInteractor VRLeftInteractor;
    public NearFarInteractor VRRightInteractor;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(this);
            return;
        }

        ResolveVRInteractors();
        if (GetComponent<VRLaserController>() == null)
        {
            gameObject.AddComponent<VRLaserController>();
        }
    }

    public void ResolveVRInteractors()
    {
        if (VRLeftInteractor != null && VRRightInteractor != null) return;

        var interactors = GetComponentsInChildren<NearFarInteractor>(true);
        foreach (var interactor in interactors)
        {
            if (interactor == null) continue;
            string hierarchyName = interactor.name + " " + (interactor.transform.parent != null ? interactor.transform.parent.name : string.Empty);
            if (VRLeftInteractor == null && hierarchyName.IndexOf("Left", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                VRLeftInteractor = interactor;
            }
            else if (VRRightInteractor == null && hierarchyName.IndexOf("Right", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                VRRightInteractor = interactor;
            }
        }
    }

    public static void EnsureEventSystemInputModule()
    {
        var es = EventSystem.current != null ? EventSystem.current : FindFirstObjectByType<EventSystem>();
        if (es == null) return;
        EventSystem.current = es;

        var ism = es.GetComponent<InputSystemUIInputModule>();
        var xrm = es.GetComponent<XRUIInputModule>();
        var sim = es.GetComponent<StandaloneInputModule>();

        if (sim != null && sim.enabled)
        {
            sim.enabled = false;
        }

        if (Globals.isDesktopMode)
        {
            if (ism == null) ism = es.gameObject.AddComponent<InputSystemUIInputModule>();
            if (!ism.enabled) ism.enabled = true;
            if (xrm != null && xrm.enabled) xrm.enabled = false;
        }
        else
        {
            if (xrm == null) xrm = es.gameObject.AddComponent<XRUIInputModule>();
            if (!xrm.enabled) xrm.enabled = true;
            if (ism != null && ism.enabled) ism.enabled = false;
        }
    }

    public static void EnsureVRCanvasAndInputModule(GameObject canvasRoot)
    {
        EnsureEventSystemInputModule();

        if (canvasRoot == null || Globals.isDesktopMode) return;

        foreach (var canvas in canvasRoot.GetComponentsInChildren<Canvas>(true))
        {
            if (canvas.renderMode == RenderMode.WorldSpace &&
                canvas.GetComponent<TrackedDeviceGraphicRaycaster>() == null)
            {
                var trackedRaycaster = canvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
                trackedRaycaster.ignoreReversedGraphics = false;
                trackedRaycaster.checkFor2DOcclusion = false;
                trackedRaycaster.checkFor3DOcclusion = false;
            }
        }
    }

    void Start()
    {
        Globals.isDesktopMode = true;

        // Lock the cursor to the center of the screen
        Cursor.lockState = CursorLockMode.Locked;

        _itemIndexes = new ItemIndexes();
        _itemList = new List<PlayerVR_GrabObject>(FindObjectsByType<PlayerVR_GrabObject>(FindObjectsSortMode.None));

        _player = GetComponent<Player>();

        InitializeInputEvents();
    }

    // Check which items are being held in the player's hands, if any
    private GameObject CheckItemInHandsKB(Transform parent)
    {
        List<GameObject> children = new();
        int numElements = 0;

        // Get all child objects of the hand
        foreach (Transform child in parent)
        {
            children.Add(child.gameObject);
            numElements++;
        }

        // Get the last child object, which will be the held item
        GameObject item = children[numElements - 1];

        // Return the item if it has the "Item" tag
        if (item.CompareTag(TagConstants.Item))
        {
            return item;
        }
        else
        {
            return null;
        }
    }

    // Specifically get the index of the item held in each hand
    public int GetItemLeft()
    {
        GameObject item;
        if (Globals.isDesktopMode)
        {
            item = CheckItemInHandsKB(_leftHandKB.transform);
        }
        else
        {
            item = CheckItemInHandsVR(1);
        }

        if (item != null)
        {
            return _itemIndexes.GetItemIndex(item.name);
        }
        return -1;
    }

    public int GetItemRight()
    {
        GameObject item;
        if (Globals.isDesktopMode)
        {
            item = CheckItemInHandsKB(_rightHandKB.transform);
        }
        else
        {
            item = CheckItemInHandsVR(2);
        }
        if (item != null)
        {
            return _itemIndexes.GetItemIndex(item.name);
        }
        return -1;
    }

    // Specifically get the GameObject of the item held in each hand
    public GameObject GetObjectLeft()
    {
        if (Globals.isDesktopMode)
        {
            return CheckItemInHandsKB(_leftHandKB.transform);
        }
        else
        {
            return CheckItemInHandsVR(1);
        }
    }

    public GameObject GetObjectRight()
    {
        if (Globals.isDesktopMode)
        {
            return CheckItemInHandsKB(_rightHandKB.transform);
        }
        else
        {
            return CheckItemInHandsVR(2);
        }
    }

    private GameObject CheckItemInHandsVR(int handedness)
    {
        for (int i = 0; i < _itemList.Count; i++)
        {
            if (_itemList[i].IsGrabbed == handedness)
            {
                return _itemList[i].gameObject;
            }
        }
        return null;
    }

    void RaiseMoveCharaToCamera()
    {
        OnMoveCharaToCamera?.Invoke();
    }

    void RaiseFollowPlayer()
    {
        Globals.RaiseFollowCalled();
    }

    void InitializeInputEvents()
    {
        _player.Controls.Viva.UniversalInteract.performed += context => RaiseMoveCharaToCamera();
        _player.Controls.Viva.ExpressionFollow.performed += context => RaiseFollowPlayer();
    }

    public void HideHands(bool input)
    {
        _handSkin.enabled = !input;
    }
}
