using UnityEngine;

namespace Viva.Minigames.BalloonShooting
{
    /// <summary>
    /// Applies VR-only local alignment offsets and adaptive micro-jitter smoothing
    /// directly to LeftWrist and RightWrist after TrackedPoseDriver updates,
    /// so wrist, hand mesh, and held items move together without wobble.
    /// </summary>
    [DefaultExecutionOrder(30000)]
    public class VRHandAlignment : MonoBehaviour
    {
        [Header("Wrist Transforms (Driven by TrackedPoseDriver in VR)")]
        [SerializeField] private Transform leftWrist;
        [SerializeField] private Transform rightWrist;

        [Header("Base VR Bone Alignment (T-Pose -> Controller Forward)")]
        [SerializeField] private Vector3 leftBaseEuler = new(0f, -90f, -90f);
        [SerializeField] private Vector3 rightBaseEuler = new(0f, 90f, 90f);

        [Header("Fine-Tune Offset (Controller Space, No Gimbal Lock)")]
        [SerializeField] private Vector3 leftFineEuler = Vector3.zero;
        [SerializeField] private Vector3 rightFineEuler = Vector3.zero;
        [SerializeField] private Vector3 leftPositionOffset = Vector3.zero;
        [SerializeField] private Vector3 rightPositionOffset = Vector3.zero;

        [Header("Adaptive Jitter Smoothing")]
        [SerializeField] private bool enableSmoothing = true;
        [SerializeField] private float steadyPositionLerp = 14f;
        [SerializeField] private float steadyRotationLerp = 16f;
        [SerializeField] private float fastMoveThreshold = 0.04f;

        private struct WristFilterState
        {
            public bool initialized;
            public Vector3 lastRawPos;
            public Quaternion lastRawRot;
            public Vector3 smoothedPos;
            public Quaternion smoothedRot;
            public Vector3 lastAppliedPos;
            public Quaternion lastAppliedRot;
        }

        private WristFilterState _leftState;
        private WristFilterState _rightState;

        private void OnEnable()
        {
            Application.onBeforeRender += ApplyAlignment;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= ApplyAlignment;
        }

        private void LateUpdate()
        {
            ApplyAlignment();
        }

        private void ApplyAlignment()
        {
            if (Globals.isDesktopMode)
            {
                // XRInputModalityManager deactivates LeftWrist/RightWrist when no VR controller is tracked;
                // keep them active in KB mode so held items parented to handTarget_l/r remain visible.
                if (leftWrist != null && !leftWrist.gameObject.activeSelf) leftWrist.gameObject.SetActive(true);
                if (rightWrist != null && !rightWrist.gameObject.activeSelf) rightWrist.gameObject.SetActive(true);

                _leftState.initialized = false;
                _rightState.initialized = false;
                return;
            }

            ApplyToWrist(
                leftWrist,
                Quaternion.Euler(leftBaseEuler) * Quaternion.Euler(leftFineEuler),
                leftPositionOffset,
                ref _leftState);

            ApplyToWrist(
                rightWrist,
                Quaternion.Euler(rightBaseEuler) * Quaternion.Euler(rightFineEuler),
                rightPositionOffset,
                ref _rightState);
        }

        private void ApplyToWrist(
            Transform wrist,
            Quaternion rotOffset,
            Vector3 posOffset,
            ref WristFilterState state)
        {
            if (wrist == null) return;

            bool tpdWroteNewPose = !state.initialized ||
                                   wrist.localRotation != state.lastAppliedRot ||
                                   wrist.localPosition != state.lastAppliedPos;

            if (tpdWroteNewPose)
            {
                Vector3 rawPos = wrist.localPosition;
                Quaternion rawRot = wrist.localRotation;

                if (!state.initialized || !enableSmoothing)
                {
                    state.smoothedPos = rawPos;
                    state.smoothedRot = rawRot;
                }
                else
                {
                    float dt = Mathf.Max(Time.deltaTime, 0.001f);
                    float moveDelta = Vector3.Distance(rawPos, state.lastRawPos);
                    float fastFactor = Mathf.Clamp01(moveDelta / Mathf.Max(fastMoveThreshold, 0.001f));

                    float posT = Mathf.Lerp(1f - Mathf.Exp(-steadyPositionLerp * dt), 1f, fastFactor);
                    float rotT = Mathf.Lerp(1f - Mathf.Exp(-steadyRotationLerp * dt), 1f, fastFactor);

                    state.smoothedPos = Vector3.Lerp(state.smoothedPos, rawPos, posT);
                    state.smoothedRot = Quaternion.Slerp(state.smoothedRot, rawRot, rotT);
                }

                state.lastRawPos = rawPos;
                state.lastRawRot = rawRot;
                state.initialized = true;
            }

            Quaternion finalRot = state.smoothedRot * rotOffset;
            Vector3 finalPos = state.smoothedPos + (posOffset != Vector3.zero ? finalRot * posOffset : Vector3.zero);

            wrist.localRotation = finalRot;
            wrist.localPosition = finalPos;

            state.lastAppliedRot = finalRot;
            state.lastAppliedPos = finalPos;
        }
    }
}
