using UnityEngine;

namespace Viva.Minigames.BalloonShooting
{
    /// <summary>
    /// Applies VR-only local alignment offsets directly to LeftWrist and RightWrist
    /// after TrackedPoseDriver updates, so wrist and hand bones rotate together without stretching.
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

        private Quaternion _lastAppliedLeftRot;
        private Quaternion _lastAppliedRightRot;
        private Vector3 _lastAppliedLeftPos;
        private Vector3 _lastAppliedRightPos;
        private bool _hasAppliedLeft;
        private bool _hasAppliedRight;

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

                _hasAppliedLeft = false;
                _hasAppliedRight = false;
                return;
            }

            ApplyToWrist(
                leftWrist,
                Quaternion.Euler(leftBaseEuler) * Quaternion.Euler(leftFineEuler),
                leftPositionOffset,
                ref _lastAppliedLeftRot,
                ref _lastAppliedLeftPos,
                ref _hasAppliedLeft);

            ApplyToWrist(
                rightWrist,
                Quaternion.Euler(rightBaseEuler) * Quaternion.Euler(rightFineEuler),
                rightPositionOffset,
                ref _lastAppliedRightRot,
                ref _lastAppliedRightPos,
                ref _hasAppliedRight);
        }

        private static void ApplyToWrist(
            Transform wrist,
            Quaternion rotOffset,
            Vector3 posOffset,
            ref Quaternion lastAppliedRot,
            ref Vector3 lastAppliedPos,
            ref bool hasApplied)
        {
            if (wrist == null) return;

            // Only apply when TrackedPoseDriver has written a fresh pose (prevents double-applying)
            if (!hasApplied || wrist.localRotation != lastAppliedRot)
            {
                Quaternion controllerRot = wrist.localRotation;
                wrist.localRotation = controllerRot * rotOffset;
                lastAppliedRot = wrist.localRotation;
            }

            if (posOffset != Vector3.zero && (!hasApplied || wrist.localPosition != lastAppliedPos))
            {
                wrist.localPosition += wrist.localRotation * posOffset;
                lastAppliedPos = wrist.localPosition;
            }

            hasApplied = true;
        }
    }
}
