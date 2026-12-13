using System.Collections.Generic;
using UnityEngine;
using Viva.Interaction;

namespace Viva.Minigames.BalloonShooting
{
    /// <summary>
    /// Adds VR left-hand hover outline highlighting alongside upstream's right-hand TargetOutlineManager,
    /// without modifying upstream scripts.
    /// </summary>
    public class VRLeftHandHighlight : MonoBehaviour
    {
        [SerializeField] private SmartTargetDetector detector;
        [SerializeField] private Color outlineColor = new(0.6f, 0.9f, 1f, 1f);
        [SerializeField] private float outlineWidth = 5f;
        [SerializeField] private float scanInterval = 0.05f;
        [SerializeField] private float proximityRadius = 0.22f;
        [SerializeField] private LayerMask interactableLayer = 1 << 9;

        private readonly Dictionary<GameObject, Outline> _outlineCache = new();
        private readonly Collider[] _overlapBuffer = new Collider[16];
        private GameObject _currentTarget;
        private float _timer;

        private void Awake()
        {
            if (detector == null) detector = GetComponent<SmartTargetDetector>();
        }

        private void OnDisable()
        {
            ClearCurrent();
        }

        private void Update()
        {
            if (Globals.isDesktopMode || detector == null)
            {
                ClearCurrent();
                return;
            }

            _timer += Time.deltaTime;
            if (_timer < scanInterval) return;
            _timer = 0f;

            GameObject nextTarget = FindLeftHandTarget();
            if (nextTarget == _currentTarget) return;

            ClearCurrent();
            if (nextTarget != null)
            {
                ApplyOutline(nextTarget);
            }
        }

        private GameObject FindLeftHandTarget()
        {
            // 1. Prefer direct proximity to leftHandTransform (handTarget_l)
            if (detector.leftHandTransform != null)
            {
                Vector3 handPos = detector.leftHandTransform.position;
                int count = Physics.OverlapSphereNonAlloc(handPos, proximityRadius, _overlapBuffer, interactableLayer);
                GameObject closest = null;
                float bestSqr = float.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    Collider col = _overlapBuffer[i];
                    if (col == null) continue;
                    var interactable = col.GetComponentInParent<IItemInteractable>();
                    if (interactable == null) continue;

                    Vector3 closestPt = col.ClosestPoint(handPos);
                    float sqr = (closestPt - handPos).sqrMagnitude;
                    if (sqr < bestSqr)
                    {
                        bestSqr = sqr;
                        closest = ((Component)interactable).gameObject;
                    }
                }
                if (closest != null) return closest;
            }

            // 2. Fallback to SmartTargetDetector's left-hand raycast
            IPointerSource leftPtr = detector.GetActivePointer(HandSide.Left);
            return detector.PerformCast(leftPtr);
        }

        private void ApplyOutline(GameObject target)
        {
            if (!_outlineCache.TryGetValue(target, out Outline outline) || outline == null)
            {
                if (!target.TryGetComponent(out outline))
                {
                    outline = target.AddComponent<Outline>();
                }
                _outlineCache[target] = outline;
            }

            outline.OutlineColor = outlineColor;
            outline.OutlineWidth = outlineWidth;
            outline.enabled = true;
            _currentTarget = target;
        }

        private void ClearCurrent()
        {
            if (_currentTarget == null) return;

            // Do not disable if right hand's SmartTargetDetector is currently highlighting the same object
            if (detector == null || detector.CurrentTarget != _currentTarget)
            {
                if (_outlineCache.TryGetValue(_currentTarget, out Outline outline) && outline != null)
                {
                    outline.enabled = false;
                }
            }
            _currentTarget = null;
        }
    }
}
