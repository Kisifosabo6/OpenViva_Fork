using UnityEngine;
using UnityEngine.InputSystem;
using Viva.Interaction;

namespace Viva.Minigames.BalloonShooting
{
    /// <summary>
    /// Controls the bowstring LineRenderer, the Draw BlendShape on the bow body,
    /// arrow nocking, and firing for both two-handed VR/physical draw and Desktop quick-draw.
    /// Integrates with upstream's IItemInteractable system.
    /// </summary>
    [ExecuteAlways]
    [DefaultExecutionOrder(30100)]
    [RequireComponent(typeof(Rigidbody))]
    public class BowController : MonoBehaviour, IItemInteractable
    {
        [Header("Bow Parts")]
        [SerializeField] private SkinnedMeshRenderer bowBodyRenderer;
        [SerializeField] private int drawBlendShapeIndex = 0;
        [SerializeField] private LineRenderer stringLine;
        [SerializeField] private LineRenderer nockServingLine;
        [SerializeField] private float servingHalfLength = 0.045f;
        [SerializeField] private Transform stringTop;
        [SerializeField] private Transform stringBottom;
        [SerializeField] private Transform stringNock;
        [SerializeField] private Transform arrowRest;

        [Header("Hold Offset")]
        [SerializeField] private Vector3 holdLocalPosition = Vector3.zero;
        [SerializeField] private Vector3 holdLocalEuler = Vector3.zero;
        [SerializeField] private bool mirrorHoldForRightHand = true;

        [Header("String & Limb Bend")]
        [SerializeField] private float maxDrawDistance = 0.55f;
        [SerializeField] private float minFireDrawRatio = 0.15f;
        [SerializeField] private float tipBendDistance = 0.17f;

        [Header("Arrow & Firing")]
        [SerializeField] private ArrowProjectile arrowPrefab;
        [SerializeField] private float nockSnapRadius = 0.16f;
        [SerializeField] private float nockDisarmRadius = 0.42f;
        [SerializeField] private float nockRearmCooldown = 0.35f;
        [SerializeField] private float arrowRestMirrorCenterY = 0.015f;
        [SerializeField] private Vector3 arrowRestOffset = Vector3.zero;
        [SerializeField] private float minLaunchSpeed = 12f;
        [SerializeField] private float maxLaunchSpeed = 34f;
        [SerializeField] private float desktopDrawSpeed = 1.4f;
        [Header("Audio")]
        [SerializeField] private AudioClip drawClip;
        [SerializeField] private AudioClip releaseClip;
        [SerializeField] private float drawVolume = 0.6f;
        [SerializeField] private float releaseVolume = 0.85f;
        [SerializeField] private float drawMinSpeedPerSec = 0.08f;
        [SerializeField] private float drawRetriggerDelay = 0.22f;
        [SerializeField] private float drawStopGraceTime = 0.08f;
        [SerializeField] private float drawFadeOutSpeed = 8f;

        public InteractionType CurrentType { get; private set; } = InteractionType.Grab;
        public bool IsHeld { get; private set; }
        public HandSide HeldHand { get; private set; } = HandSide.Any;
        public Transform HeldHandTransform { get; private set; }
        public Transform StringNockParent => _stringNockRestParent;

        private Rigidbody _rb;
        private Collider[] _colliders;
        private Outline _outline;
        private Transform _stringNockRestParent;
        private Vector3 _stringNockRestLocalPos;
        private Vector3 _stringTopRestLocalPos;
        private Vector3 _stringBottomRestLocalPos;
        private Vector3 _arrowRestBaseLocalPos;

        private ArrowProjectile _nockedArrow;
        private ArrowProjectile _drawingArrow;
        private Transform _drawingHandTransform;
        private bool _nockedArrowWasSpawned;
        private float _currentDrawRatio;
        private bool _isHandDrawing;
        private bool _isDesktopDrawing;
        private float _nockRearmBlockedUntil;

        private AudioSource _drawAudioSource;
        private float _prevDrawRatio;
        private float _drawStopGraceTimer;
        private float _drawRetriggerBlockedUntil;
        private bool _isDrawSoundPlaying;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _colliders = GetComponentsInChildren<Collider>(true);
            _outline = GetComponent<Outline>();

            if (Application.isPlaying)
            {
                _drawAudioSource = gameObject.AddComponent<AudioSource>();
                _drawAudioSource.playOnAwake = false;
                _drawAudioSource.loop = false;
                _drawAudioSource.spatialBlend = 1f;
                _drawAudioSource.volume = 0f;
            }

            if (stringNock != null)
            {
                _stringNockRestParent = stringNock.parent;
                _stringNockRestLocalPos = stringNock.localPosition;
            }
            if (stringTop != null) _stringTopRestLocalPos = stringTop.localPosition;
            if (stringBottom != null) _stringBottomRestLocalPos = stringBottom.localPosition;
            if (arrowRest != null) _arrowRestBaseLocalPos = arrowRest.localPosition;

            if (stringLine != null)
            {
                stringLine.positionCount = 3;
                stringLine.useWorldSpace = false;
            }
            if (nockServingLine != null)
            {
                nockServingLine.positionCount = 3;
                nockServingLine.useWorldSpace = false;
            }
        }

        public bool ExecuteAction(GameObject interactor, HandSide hand, Transform handTransform)
        {
            if (CurrentType == InteractionType.Grab)
            {
                bool mirror = mirrorHoldForRightHand && hand == HandSide.Right;
                Vector3 targetLocalPos = mirror
                    ? new Vector3(-holdLocalPosition.x, holdLocalPosition.y, holdLocalPosition.z)
                    : holdLocalPosition;
                Vector3 targetLocalEuler = mirror
                    ? new Vector3(holdLocalEuler.x, -holdLocalEuler.y, -holdLocalEuler.z)
                    : holdLocalEuler;

                transform.SetParent(handTransform);
                transform.SetLocalPositionAndRotation(targetLocalPos, Quaternion.Euler(targetLocalEuler));

                if (_rb != null)
                {
                    _rb.isKinematic = true;
                    _rb.useGravity = false;
                }

                SetInteractableLayer(false);
                if (_outline != null) _outline.enabled = false;

                IsHeld = true;
                HeldHand = hand;
                HeldHandTransform = handTransform;
                CurrentType = InteractionType.Use;

                return true;
            }

            return CurrentType == InteractionType.Use;
        }

        public void OnDropped(HandSide hand)
        {
            if (_isHandDrawing || _isDesktopDrawing)
            {
                ReleaseDraw();
            }

            IsHeld = false;
            HeldHand = HandSide.Any;
            HeldHandTransform = null;

            transform.SetParent(null);

            if (_rb != null)
            {
                _rb.isKinematic = false;
                _rb.useGravity = true;
            }

            SetInteractableLayer(true);
            CurrentType = InteractionType.Grab;
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            CheckPhysicalArrowNocking();
            HandleDesktopQuickDraw();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
            {
                UpdateStringRenderer();
                return;
            }

            if (_drawingArrow != null)
            {
                if (_drawingArrow.IsHeld && _drawingHandTransform != null)
                {
                    UpdateHandDraw(_drawingHandTransform.position);

                    if (ShouldDisarmPhysicalArrow(_drawingHandTransform.position))
                    {
                        DisarmPhysicalArrow();
                    }
                }
                else
                {
                    ReleaseDraw();
                }
            }

            ApplyArrowRestSide();
            ApplyDrawVisuals(_currentDrawRatio);
            UpdateNockedArrowTransform();
            UpdateStringRenderer();
            UpdateDrawAudio();
        }

        private void ApplyArrowRestSide()
        {
            if (arrowRest == null || !IsHeld) return;

            float sideSign = HeldHand == HandSide.Left ? -1f : 1f;
            float mirroredY = arrowRestMirrorCenterY + ((_arrowRestBaseLocalPos.y + arrowRestOffset.y) - arrowRestMirrorCenterY) * sideSign;
            arrowRest.localPosition = new Vector3(
                _arrowRestBaseLocalPos.x + arrowRestOffset.x,
                mirroredY,
                _arrowRestBaseLocalPos.z + arrowRestOffset.z);
        }

        /// <summary>
        /// Starts a physical/VR draw when the second hand grabs the nock handle.
        /// </summary>
        public void BeginHandDraw(HandSide hand, Transform handTransform)
        {
            _isHandDrawing = true;
            _isDesktopDrawing = false;
            _drawingHandTransform = handTransform;
            EnsureArrowNocked();
        }

        /// <summary>
        /// Updates draw ratio and nock position from the pulling hand's world position.
        /// </summary>
        public void UpdateHandDraw(Vector3 pullingHandWorldPos)
        {
            if (!_isHandDrawing || stringNock == null || _stringNockRestParent == null) return;

            Vector3 restWorldPos = _stringNockRestParent.TransformPoint(_stringNockRestLocalPos);
            Vector3 pullBackDir = -GetAimDirection();
            float pullDist = Vector3.Dot(pullingHandWorldPos - restWorldPos, pullBackDir);
            pullDist = Mathf.Clamp(pullDist, 0f, maxDrawDistance);

            _currentDrawRatio = maxDrawDistance > 0.001f ? pullDist / maxDrawDistance : 0f;
            stringNock.position = restWorldPos + pullBackDir * pullDist;
        }

        /// <summary>
        /// Releases the string and fires the nocked arrow if drawn past the minimum threshold.
        /// </summary>
        public void ReleaseDraw()
        {
            if (!_isHandDrawing && !_isDesktopDrawing) return;

            StopDrawAudioImmediate();

            if (_currentDrawRatio >= minFireDrawRatio && _nockedArrow != null)
            {
                Vector3 shootDir = GetAimDirection();
                float speed = Mathf.Lerp(minLaunchSpeed, maxLaunchSpeed, _currentDrawRatio);
                _nockedArrow.Launch(shootDir * speed, _colliders);
                _nockedArrow = null;
                PlayClipAtBow(releaseClip, releaseVolume);
            }
            else if (_nockedArrow != null)
            {
                if (_nockedArrowWasSpawned)
                    Destroy(_nockedArrow.gameObject);
                else
                    _nockedArrow.SetNockedState(false);
                _nockedArrow = null;
            }

            _isHandDrawing = false;
            _isDesktopDrawing = false;
            _drawingArrow = null;
            _drawingHandTransform = null;
            _nockedArrowWasSpawned = false;
            _currentDrawRatio = 0f;

            if (stringNock != null && _stringNockRestParent != null)
            {
                stringNock.localPosition = _stringNockRestLocalPos;
            }
        }

        private bool ShouldDisarmPhysicalArrow(Vector3 handWorldPos)
        {
            if (_stringNockRestParent == null) return false;
            Vector3 restWorldPos = _stringNockRestParent.TransformPoint(_stringNockRestLocalPos);
            Vector3 pullBackDir = -GetAimDirection();
            Vector3 delta = handWorldPos - restWorldPos;
            float alongDraw = Vector3.Dot(delta, pullBackDir);
            Vector3 offAxis = delta - pullBackDir * Mathf.Max(0f, alongDraw);
            return offAxis.magnitude > nockDisarmRadius;
        }

        private void DisarmPhysicalArrow()
        {
            if (_drawingArrow != null)
            {
                _drawingArrow.SetNockedState(false);
                _drawingArrow.AttachToHandTransform(_drawingHandTransform);
            }

            _nockedArrow = null;
            _drawingArrow = null;
            _drawingHandTransform = null;
            _isHandDrawing = false;
            _nockedArrowWasSpawned = false;
            _currentDrawRatio = 0f;
            _nockRearmBlockedUntil = Time.time + nockRearmCooldown;

            if (stringNock != null && _stringNockRestParent != null)
            {
                stringNock.localPosition = _stringNockRestLocalPos;
            }
        }

        private void CheckPhysicalArrowNocking()
        {
            if (_isHandDrawing || _isDesktopDrawing || !IsHeld) return;
            if (Time.time < _nockRearmBlockedUntil) return;
            if (stringNock == null) return;

            Vector3 nockWorld = stringNock.position;
            foreach (var arrow in ArrowProjectile.ActiveArrows)
            {
                if (arrow == null || arrow.IsInFlight || !arrow.IsHeld || arrow.HeldHandTransform == null) continue;
                if (arrow.HeldHand == HeldHand) continue;

                float dist = Vector3.Distance(arrow.HeldHandTransform.position, nockWorld);
                if (dist <= nockSnapRadius)
                {
                    _nockedArrow = arrow;
                    _nockedArrowWasSpawned = false;
                    _nockedArrow.transform.SetParent(null, true);
                    _nockedArrow.SetNockedState(true, allowGrabWhileNocked: true);
                    _drawingArrow = arrow;
                    _drawingHandTransform = arrow.HeldHandTransform;
                    _isHandDrawing = true;
                    break;
                }
            }
        }

        private void HandleDesktopQuickDraw()
        {
            if (_isHandDrawing || !IsHeld) return;
            if (Keyboard.current == null) return;

            bool fHeld = Keyboard.current.fKey.isPressed;
            if (fHeld)
            {
                if (!_isDesktopDrawing)
                {
                    _isDesktopDrawing = true;
                    EnsureArrowNocked();
                }

                _currentDrawRatio = Mathf.Clamp01(_currentDrawRatio + desktopDrawSpeed * Time.deltaTime);
                if (stringNock != null && _stringNockRestParent != null)
                {
                    Vector3 restWorldPos = _stringNockRestParent.TransformPoint(_stringNockRestLocalPos);
                    stringNock.position = restWorldPos + (-GetAimDirection()) * (_currentDrawRatio * maxDrawDistance);
                }
            }
            else if (_isDesktopDrawing)
            {
                ReleaseDraw();
            }
        }

        private void EnsureArrowNocked()
        {
            if (_nockedArrow != null || arrowPrefab == null || stringNock == null) return;

            _nockedArrow = Instantiate(arrowPrefab, stringNock.position, Quaternion.LookRotation(GetAimDirection(), transform.up));
            _nockedArrow.MarkAsSpawned();
            _nockedArrow.SetNockedState(true);
            _nockedArrowWasSpawned = true;
        }

        private void UpdateNockedArrowTransform()
        {
            if (_nockedArrow == null || stringNock == null) return;

            Vector3 aimDir = GetAimDirection();
            _nockedArrow.transform.position = stringNock.position;
            _nockedArrow.transform.rotation = Quaternion.LookRotation(aimDir, transform.up);
        }

        private Vector3 GetAimDirection()
        {
            if (arrowRest != null && stringNock != null)
            {
                Vector3 delta = arrowRest.position - stringNock.position;
                if (delta.sqrMagnitude > 0.0001f) return delta.normalized;
            }
            return transform.forward;
        }

        private void ApplyDrawVisuals(float ratio)
        {
            if (bowBodyRenderer != null && bowBodyRenderer.sharedMesh != null &&
                drawBlendShapeIndex >= 0 && drawBlendShapeIndex < bowBodyRenderer.sharedMesh.blendShapeCount)
            {
                bowBodyRenderer.SetBlendShapeWeight(drawBlendShapeIndex, ratio * 100f);
            }

            Vector3 localBend = new(0f, 0f, -tipBendDistance * ratio);
            if (stringTop != null)
            {
                stringTop.localPosition = _stringTopRestLocalPos + localBend;
            }
            if (stringBottom != null)
            {
                stringBottom.localPosition = _stringBottomRestLocalPos + localBend;
            }
        }

        private void UpdateStringRenderer()
        {
            if (stringTop == null || stringNock == null || stringBottom == null) return;

            if (stringLine != null)
            {
                stringLine.SetPosition(0, transform.InverseTransformPoint(stringTop.position));
                stringLine.SetPosition(1, transform.InverseTransformPoint(stringNock.position));
                stringLine.SetPosition(2, transform.InverseTransformPoint(stringBottom.position));
            }

            if (nockServingLine != null)
            {
                Vector3 topDir = (stringTop.position - stringNock.position).normalized;
                Vector3 botDir = (stringBottom.position - stringNock.position).normalized;
                nockServingLine.SetPosition(0, transform.InverseTransformPoint(stringNock.position + topDir * servingHalfLength));
                nockServingLine.SetPosition(1, transform.InverseTransformPoint(stringNock.position));
                nockServingLine.SetPosition(2, transform.InverseTransformPoint(stringNock.position + botDir * servingHalfLength));
            }
        }

        private void SetInteractableLayer(bool interactable)
        {
            int layer = LayerMask.NameToLayer(interactable ? "Interactable" : "Default");
            if (layer >= 0)
            {
                gameObject.layer = layer;
            }
        }

        private void UpdateDrawAudio()
        {
            if (_drawAudioSource == null || drawClip == null) return;

            float dt = Time.deltaTime;
            float drawSpeed = dt > 0.0001f ? (_currentDrawRatio - _prevDrawRatio) / dt : 0f;
            _prevDrawRatio = _currentDrawRatio;

            bool activelyPulling = (_isHandDrawing || _isDesktopDrawing) &&
                                   _currentDrawRatio < 0.98f &&
                                   drawSpeed > drawMinSpeedPerSec;

            if (activelyPulling)
            {
                _drawStopGraceTimer = drawStopGraceTime;

                if (!_isDrawSoundPlaying && Time.time >= _drawRetriggerBlockedUntil)
                {
                    _drawAudioSource.clip = drawClip;
                    _drawAudioSource.volume = drawVolume;
                    _drawAudioSource.Play();
                    _isDrawSoundPlaying = true;
                }
                else if (_isDrawSoundPlaying)
                {
                    _drawAudioSource.volume = Mathf.MoveTowards(_drawAudioSource.volume, drawVolume, drawFadeOutSpeed * dt);
                }
            }
            else if (_isDrawSoundPlaying)
            {
                _drawStopGraceTimer -= dt;
                if (_drawStopGraceTimer <= 0f || _currentDrawRatio >= 0.98f || (!_isHandDrawing && !_isDesktopDrawing))
                {
                    _drawAudioSource.volume = Mathf.MoveTowards(_drawAudioSource.volume, 0f, drawFadeOutSpeed * dt);
                    if (_drawAudioSource.volume <= 0.001f || !_drawAudioSource.isPlaying)
                    {
                        StopDrawAudioImmediate();
                        _drawRetriggerBlockedUntil = Time.time + drawRetriggerDelay;
                    }
                }
            }
        }

        private void StopDrawAudioImmediate()
        {
            if (_drawAudioSource != null)
            {
                _drawAudioSource.Stop();
                _drawAudioSource.volume = 0f;
            }
            _isDrawSoundPlaying = false;
            _drawStopGraceTimer = 0f;
        }

        private void PlayClipAtBow(AudioClip clip, float volume)
        {
            if (clip == null) return;
            AudioSource.PlayClipAtPoint(clip, transform.position, volume);
        }
    }
}
