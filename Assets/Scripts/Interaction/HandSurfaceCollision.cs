using System;
using UnityEngine;
using Viva.Characters.Interactions;

/// <summary>
/// Runtime bone-accurate palm and per-finger surface collision solver.
/// Uses skeletal finger and wrist geometry (no extra rigidbody colliders on fingers)
/// so open hands drape over walls, tables, and character heads while held items stop
/// fingers from clipping through the grabbed object's colliders.
/// Curl direction (innards vs outwards) is latched from the initial hit angle and strictly
/// obeys HandAnimator's calibrated anatomical extension/retraction limits.
/// </summary>
[DisallowMultipleComponent]
public class HandSurfaceCollision : MonoBehaviour
{
    private enum FingerContactMode
    {
        None,
        ExtendOutward,
        CurlInward
    }

    [Header("Palm Surface Depenetration")]
    [Tooltip("Push the wrist out of solid obstacles when the bone palm penetrates walls or tables.")]
    public bool enablePalmDepenetration = true;
    [Tooltip("Maximum wrist push-out offset (meters) applied to keep the palm out of obstacles.")]
    public float palmMaxPushDistance = 0.25f;

    [Header("Per-Finger Probe Radii (meters)")]
    public float fingerProbeRadius = 0.0085f;
    public float thumbProbeRadius = 0.010f;

    [Header("Head Cupping Magnetism (VR & KB)")]
    [Tooltip("Curl open fingers inward to gently cup a head sphere when fingertips are within this distance (meters) of the head surface")]
    public bool enableHeadFingerMagnetism = true;
    [Tooltip("Maximum distance (meters) from fingertip to head surface where finger-cupping magnetism engages")]
    public float headFingerMagnetismDistance = 0.045f;
    [Tooltip("Maximum inward curl weight (0..1) applied by head-cupping magnetism so fingers cup naturally without clenching")]
    [Range(0f, 1f)]
    public float headFingerMagnetismMaxCurl = 0.55f;

    [Header("Contact Angle Behavior")]
    [Tooltip("Dot(palmOutNormal, hitNormal) below this latches outward flattening (negative = palm faces surface)")]
    [Range(-0.85f, 0.1f)]
    public float palmExtendMinCos = -0.25f;
    [Tooltip("Seconds a finger must stay clear of contact before re-evaluating its initial hit direction")]
    public float contactUnlockDelay = 0.08f;

    [Header("Smoothing")]
    public float openCurlSpeed = 28f;
    public float relaxCurlSpeed = 12f;
    public float heldOpenSpeed = 26f;
    public float heldRelaxSpeed = 14f;
    public int searchSteps = 8;

    [Header("Debug")]
    public bool drawDebugGizmos = true;

    private HandAnimator handAnimator;
    private HandGrabSystem grabSystem;
    private Transform wristBone;
    private bool initialized;

    // Calibrated in wristBone local space
    private Vector3 localPalmCenter;
    private Vector3 localKnuckleCenter;
    private Vector3 localPalmNormal = Vector3.up;
    private Quaternion localPalmRot = Quaternion.identity;
    private Vector3 localPalmSize = new Vector3(0.08f, 0.026f, 0.085f);
    private float palmThicknessWorld = 0.026f;
    private float handBroadphaseRadius = 0.18f;

    // Extrapolated tip offset in fingerBones[f*3 + 2] local space
    private readonly Vector3[] localTipOffsets = new Vector3[5];

    // Pre-allocated collision scratch (zero per-frame GC)
    private static readonly Collider[] overlapBuffer = new Collider[24];
    private readonly Collider[] nearbyColliders = new Collider[24];
    private int nearbyColliderCount;
    private readonly HeadpatInteraction[] nearbyHeads = new HeadpatInteraction[8];
    private int nearbyHeadCount;

    // Layer mask ignoring layer 2 ("Ignore Raycast")
    private const int CollisionLayerMask = ~(1 << 2);

    // Temporal smoothing & latched hit-angle state
    private Vector3 smoothedPalmPush;
    private readonly float[] currentOpenCurls = new float[5];
    private bool hasOpenCurlState;
    private readonly FingerContactMode[] latchedModes = new FingerContactMode[5];
    private readonly float[] noContactTimers = new float[5];

    private readonly float[] heldUncurlFactors = new float[5];
    private readonly bool[] hasLastHeldApplied = new bool[15];
    private readonly Quaternion[] lastHeldAppliedRot = new Quaternion[15];
    private readonly Quaternion[] cachedHoldBaseRot = new Quaternion[15];

    // Debug visualization
    private readonly Vector3[] debugLastProbes = new Vector3[15];
    private readonly bool[] debugProbeHit = new bool[15];

    public bool IsInitialized => initialized;
    public Vector3 LocalPalmNormal => localPalmNormal;
    public Vector3 LocalPalmForward => localPalmRot * Vector3.forward;

    /// <summary>
    /// Returns true if the hand's palm, knuckles, or any finger is currently touching
    /// (or within <paramref name="extraMargin"/> meters of) the given character's head collision sphere.
    /// </summary>
    public bool IsTouchingHead(HeadpatInteraction head, float extraMargin = 0.035f)
    {
        if (!initialized || wristBone == null || head == null) return false;

        Vector3 hc = head.HeadCollisionCenterWorld;
        float hr = head.HeadCollisionWorldRadius + extraMargin;

        float palmProbeR = Mathf.Clamp(palmThicknessWorld * 0.5f, 0.010f, 0.022f);
        Vector3 palmWorld = wristBone.TransformPoint(localPalmCenter);
        float palmLimit = hr + palmProbeR;
        if ((palmWorld - hc).sqrMagnitude <= palmLimit * palmLimit) return true;

        float knuckleProbeR = Mathf.Clamp(palmThicknessWorld * 0.45f, 0.009f, 0.020f);
        Vector3 knuckleWorld = wristBone.TransformPoint(localKnuckleCenter);
        float knuckleLimit = hr + knuckleProbeR;
        if ((knuckleWorld - hc).sqrMagnitude <= knuckleLimit * knuckleLimit) return true;

        Transform[] bones = handAnimator != null ? handAnimator.fingerBones : null;
        if (bones == null || bones.Length < 15) return false;

        for (int f = 0; f < 5; f++)
        {
            float probeR = (f == 0) ? thumbProbeRadius : fingerProbeRadius;
            float fingerLimitSq = (hr + probeR) * (hr + probeR);

            Transform mid = bones[f * 3 + 1];
            if (mid != null && (mid.position - hc).sqrMagnitude <= fingerLimitSq) return true;

            Transform distal = bones[f * 3 + 2];
            if (distal != null)
            {
                Vector3 tipPos = distal.TransformPoint(localTipOffsets[f]);
                if ((tipPos - hc).sqrMagnitude <= fingerLimitSq) return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Measures wrist, knuckles, palm normal, and fingertip reach from the real rig bones,
    /// then aligns HandGrabSystem's palm collider to the measured palm box.
    /// </summary>
    public void Initialize(HandAnimator anim, HandGrabSystem grab)
    {
        handAnimator = anim;
        grabSystem = grab;

        if (handAnimator == null || !handAnimator.HasRestPose ||
            handAnimator.fingerBones == null || handAnimator.fingerBones.Length < 15)
        {
            return;
        }

        wristBone = handAnimator.wrist != null
            ? handAnimator.wrist
            : (handAnimator.fingerBones[3] != null ? handAnimator.fingerBones[3].parent : handAnimator.transform);

        if (wristBone == null) return;

        // Collect available finger MCP knuckle positions in wrist local space
        Vector3 knuckleSum = Vector3.zero;
        int knuckleCount = 0;
        Vector3 firstKnuckleLocal = Vector3.zero;
        Vector3 lastKnuckleLocal = Vector3.zero;

        int[] knuckleIndices = { 3, 6, 9, 12 }; // index1, middle1, ring1, pinky1
        for (int i = 0; i < knuckleIndices.Length; i++)
        {
            Transform k = handAnimator.fingerBones[knuckleIndices[i]];
            if (k == null) continue;
            Vector3 kLocal = wristBone.InverseTransformPoint(k.position);
            if (knuckleCount == 0) firstKnuckleLocal = kLocal;
            lastKnuckleLocal = kLocal;
            knuckleSum += kLocal;
            knuckleCount++;
        }

        if (knuckleCount == 0) return;

        localKnuckleCenter = knuckleSum / knuckleCount;
        localPalmCenter = localKnuckleCenter * 0.55f;

        float wristScale = EstimateUniformScale(wristBone.lossyScale);
        float invScale = 1f / Mathf.Max(0.0001f, wristScale);

        float rawLen = localKnuckleCenter.magnitude;
        float palmLenLocal = Mathf.Max(rawLen, 0.04f * invScale);
        Vector3 fwdDirLocal = rawLen > 1e-5f ? localKnuckleCenter / rawLen : Vector3.forward;

        Vector3 sideSpan = knuckleCount >= 2 ? (lastKnuckleLocal - firstKnuckleLocal) : Vector3.right * (0.06f * invScale);
        Vector3 sideProj = Vector3.ProjectOnPlane(sideSpan, fwdDirLocal);
        Vector3 sideDirLocal = sideProj.sqrMagnitude > 1e-6f ? sideProj.normalized : Vector3.right;
        float palmWidthLocal = Mathf.Max(sideProj.magnitude + 0.024f * invScale, 0.055f * invScale);

        Vector3 normalDirLocal = Vector3.Cross(fwdDirLocal, sideDirLocal);
        normalDirLocal = normalDirLocal.sqrMagnitude > 1e-6f ? normalDirLocal.normalized : Vector3.up;

        // Self-calibrate palm outward normal sign using pure FK test on index (fallback middle)
        int testFinger = (handAnimator.fingerBones[3] != null && handAnimator.fingerBones[4] != null && handAnimator.fingerBones[5] != null) ? 1 : 2;
        if (handAnimator.fingerBones[testFinger * 3] != null &&
            handAnimator.fingerBones[testFinger * 3 + 1] != null &&
            handAnimator.fingerBones[testFinger * 3 + 2] != null)
        {
            Quaternion r0 = handAnimator.GetRestRotation(testFinger * 3);
            Quaternion r1 = handAnimator.GetRestRotation(testFinger * 3 + 1);
            Quaternion r2 = handAnimator.GetRestRotation(testFinger * 3 + 2);
            handAnimator.ComputeFingerRotations(testFinger, 0.5f, out Quaternion c0, out Quaternion c1, out Quaternion c2);

            if (EvaluateFingerBonePositions(testFinger, r0, r1, r2, Vector3.zero, out _, out _, out Vector3 restJoint2World) &&
                EvaluateFingerBonePositions(testFinger, c0, c1, c2, Vector3.zero, out _, out _, out Vector3 curledJoint2World))
            {
                Vector3 curlDeltaLocal = wristBone.InverseTransformVector(curledJoint2World - restJoint2World);
                if (Vector3.Dot(normalDirLocal, curlDeltaLocal) < 0f)
                {
                    normalDirLocal = -normalDirLocal;
                }
            }
        }

        localPalmNormal = normalDirLocal;
        localPalmRot = Quaternion.LookRotation(fwdDirLocal, localPalmNormal);
        palmThicknessWorld = 0.026f;
        localPalmSize = new Vector3(palmWidthLocal, palmThicknessWorld * invScale, palmLenLocal);

        // Compute distal tip offsets and overall reach in world meters
        float maxReachWorld = 0f;
        Vector3 palmWorldNow = wristBone.TransformPoint(localKnuckleCenter);

        for (int f = 0; f < 5; f++)
        {
            Transform b1 = handAnimator.fingerBones[f * 3 + 1];
            Transform b2 = handAnimator.fingerBones[f * 3 + 2];
            if (b1 != null && b2 != null)
            {
                Vector3 seg = b2.position - b1.position;
                float segLen = seg.magnitude;
                float tipLen = Mathf.Clamp(segLen * (f == 0 ? 0.90f : 0.85f), 0.014f, 0.032f);
                Vector3 tipDir = segLen > 1e-4f ? (seg / segLen) : wristBone.TransformDirection(fwdDirLocal);
                Vector3 worldTipOffset = tipDir * tipLen;
                localTipOffsets[f] = b2.InverseTransformVector(worldTipOffset);

                Vector3 tipWorld = b2.position + worldTipOffset;
                maxReachWorld = Mathf.Max(maxReachWorld, Vector3.Distance(palmWorldNow, tipWorld));
            }
            else
            {
                localTipOffsets[f] = Vector3.zero;
            }
        }

        handBroadphaseRadius = Mathf.Max(0.18f, maxReachWorld + 0.08f);
        initialized = true;

        if (grabSystem != null)
        {
            grabSystem.SyncPalmColliderToBones(wristBone, localPalmCenter, localPalmRot, localPalmSize);
        }
    }

    public void ResetHeldState()
    {
        for (int f = 0; f < 5; f++) heldUncurlFactors[f] = 0f;
        for (int i = 0; i < 15; i++) hasLastHeldApplied[i] = false;
    }

    public void SyncOpenCurlState(float[] curls)
    {
        if (curls == null || curls.Length < 5) return;
        for (int f = 0; f < 5; f++)
        {
            currentOpenCurls[f] = curls[f];
            latchedModes[f] = FingerContactMode.None;
            noContactTimers[f] = 0f;
        }
        hasOpenCurlState = true;
    }

    /// <summary>
    /// Performs one shared broadphase overlap around the knuckles and, when not holding or
    /// actively headpatting, nudges the visual wrist out of any surface the palm penetrates.
    /// </summary>
    public void BeginOpenHandFrame(bool isInHeadpat, float dt)
    {
        if (!initialized || wristBone == null) return;

        Vector3 knuckleWorld = wristBone.TransformPoint(localKnuckleCenter);
        RefreshNearbyColliders(knuckleWorld);

        if (!enablePalmDepenetration)
        {
            smoothedPalmPush = Vector3.zero;
            return;
        }

        Vector3 targetPush = Vector3.zero;
        if ((!isInHeadpat && nearbyColliderCount > 0) || nearbyHeadCount > 0)
        {
            Vector3 palmWorld = wristBone.TransformPoint(localPalmCenter);
            Vector3 palmOutNormal = wristBone.TransformDirection(localPalmNormal).normalized;
            float palmProbeR = Mathf.Clamp(palmThicknessWorld * 0.5f, 0.010f, 0.022f);
            float knuckleProbeR = Mathf.Clamp(palmThicknessWorld * 0.45f, 0.009f, 0.020f);

            float maxDepth = 0f;
            Vector3 bestNormal = Vector3.zero;

            if (!isInHeadpat)
            {
                for (int c = 0; c < nearbyColliderCount; c++)
                {
                    Collider col = nearbyColliders[c];
                    if (EvaluateColliderPenetration(col, palmWorld, palmProbeR, palmWorld, knuckleWorld, palmOutNormal, out float d1, out Vector3 n1) &&
                        d1 > maxDepth)
                    {
                        maxDepth = d1;
                        bestNormal = n1;
                    }
                    if (EvaluateColliderPenetration(col, knuckleWorld, knuckleProbeR, palmWorld, knuckleWorld, palmOutNormal, out float d2, out Vector3 n2) &&
                        d2 > maxDepth)
                    {
                        maxDepth = d2;
                        bestNormal = n2;
                    }
                }
            }

            for (int h = 0; h < nearbyHeadCount; h++)
            {
                HeadpatInteraction hp = nearbyHeads[h];
                Vector3 hc = hp.HeadCollisionCenterWorld;
                float hr = hp.HeadCollisionWorldRadius;
                TestHeadSphere(palmWorld, hc, hr + palmProbeR, ref maxDepth, ref bestNormal);
                TestHeadSphere(knuckleWorld, hc, hr + knuckleProbeR, ref maxDepth, ref bestNormal);
            }

            if (maxDepth > 0.0005f)
            {
                float clampedDepth = Mathf.Min(maxDepth, palmMaxPushDistance);
                targetPush = bestNormal * clampedDepth;
            }
        }

        float speed = targetPush.sqrMagnitude > smoothedPalmPush.sqrMagnitude ? 35f : 18f;
        smoothedPalmPush = Vector3.Lerp(smoothedPalmPush, targetPush, 1f - Mathf.Exp(-speed * Mathf.Max(dt, 0.0001f)));

        if (smoothedPalmPush.sqrMagnitude > 1e-8f)
        {
            Transform pushTarget = (grabSystem != null && grabSystem.isKinematicallyDriven && grabSystem.visualWristBone != null)
                ? grabSystem.visualWristBone
                : wristBone;
            pushTarget.position += smoothedPalmPush;
        }
    }

    /// <summary>
    /// Solves each open finger's curl independently using the latched contact angle at hit start
    /// (palm-angled hits extend toward Blender limits; head-on/knuckle hits flex naturally innards).
    /// </summary>
    public void SolveOpenHandFingers(float[] desiredCurls, float dt, float[] resolvedCurls, out bool anyDeviatesFromDesired)
    {
        anyDeviatesFromDesired = false;
        if (desiredCurls == null || desiredCurls.Length < 5 || resolvedCurls == null || resolvedCurls.Length < 5)
        {
            return;
        }

        if (!hasOpenCurlState)
        {
            SyncOpenCurlState(desiredCurls);
        }

        if (!initialized || handAnimator == null || wristBone == null)
        {
            for (int f = 0; f < 5; f++)
            {
                currentOpenCurls[f] = desiredCurls[f];
                resolvedCurls[f] = desiredCurls[f];
                latchedModes[f] = FingerContactMode.None;
            }
            return;
        }

        HeadpatInteraction activeHeadpat = FindActiveHeadpatForHand();
        bool hasObstacles = nearbyColliderCount > 0 || nearbyHeadCount > 0 || activeHeadpat != null;

        if (!hasObstacles)
        {
            float relaxStep = relaxCurlSpeed * dt;
            for (int f = 0; f < 5; f++)
            {
                noContactTimers[f] += dt;
                if (noContactTimers[f] >= contactUnlockDelay)
                {
                    latchedModes[f] = FingerContactMode.None;
                }
                currentOpenCurls[f] = Mathf.MoveTowards(currentOpenCurls[f], desiredCurls[f], relaxStep);
                resolvedCurls[f] = currentOpenCurls[f];
                if (Mathf.Abs(currentOpenCurls[f] - desiredCurls[f]) > 0.002f) anyDeviatesFromDesired = true;
                ClearDebugProbes(f);
            }
            return;
        }

        Vector3 palmWorld = wristBone.TransformPoint(localPalmCenter);
        Vector3 palmOutNormal = wristBone.TransformDirection(localPalmNormal).normalized;
        Vector3 fallbackFwd = wristBone.TransformDirection(localPalmRot * Vector3.forward).normalized;
        int steps = Mathf.Max(1, searchSteps);

        for (int f = 0; f < 5; f++)
        {
            float baseCurl = desiredCurls[f];
            float targetCurl = baseCurl;
            float radius = f == 0 ? thumbProbeRadius : fingerProbeRadius;

            Transform b0 = handAnimator.fingerBones[f * 3];
            Vector3 knucklePos = b0 != null ? b0.position : palmWorld;

            handAnimator.ComputeFingerRotations(f, baseCurl, out Quaternion q0, out Quaternion q1, out Quaternion q2);
            if (EvaluateFingerBonePositions(f, q0, q1, q2, localTipOffsets[f], out Vector3 p1, out Vector3 p2, out Vector3 pTip))
            {
                float basePen = MeasureOpenFingerPenetration(
                    f, p1, p2, pTip, radius, palmWorld, knucklePos, palmOutNormal, activeHeadpat, out Vector3 contactNormal);

                if (basePen <= 0.0005f)
                {
                    noContactTimers[f] += dt;
                    if (noContactTimers[f] >= contactUnlockDelay)
                    {
                        latchedModes[f] = FingerContactMode.None;
                    }

                    bool magnetized = false;
                    if (enableHeadFingerMagnetism && (nearbyHeadCount > 0 || activeHeadpat != null) &&
                        TrySolveHeadCuppingMagnetism(f, baseCurl, pTip, radius, palmWorld, knucklePos, palmOutNormal, activeHeadpat, steps, out float cupCurl))
                    {
                        targetCurl = cupCurl;
                        magnetized = true;
                    }

                    RecordDebugProbes(f, p1, p2, pTip, magnetized);
                }
                else
                {
                    noContactTimers[f] = 0f;

                    float dotPalm = Vector3.Dot(palmOutNormal, contactNormal);
                    Vector3 fingerVec = pTip - knucklePos;
                    Vector3 fingerAxis = fingerVec.sqrMagnitude > 1e-6f ? fingerVec.normalized : fallbackFwd;
                    float dotFinger = Vector3.Dot(fingerAxis, contactNormal);

                    if (latchedModes[f] == FingerContactMode.None)
                    {
                        latchedModes[f] = ChooseInitialContactMode(
                            f, baseCurl, pTip, palmOutNormal, contactNormal, dotPalm, dotFinger, activeHeadpat);
                    }

                    bool searchClearedOrReduced = SearchLatchedDirection(
                        f, latchedModes[f], baseCurl, basePen, radius, palmWorld, knucklePos, palmOutNormal, activeHeadpat, steps,
                        out float bestCurl, out float bestPen);

                    // Only re-latch on extreme wrist inversion while stuck in contact
                    if (!searchClearedOrReduced)
                    {
                        FingerContactMode? inverted = CheckOppositeHysteresis(latchedModes[f], dotPalm);
                        if (inverted.HasValue && SearchLatchedDirection(
                                f, inverted.Value, baseCurl, basePen, radius, palmWorld, knucklePos, palmOutNormal, activeHeadpat, steps,
                                out float altCurl, out float altPen) &&
                            altPen < bestPen - 0.0008f)
                        {
                            latchedModes[f] = inverted.Value;
                            bestCurl = altCurl;
                            searchClearedOrReduced = true;
                        }
                    }

                    if (searchClearedOrReduced)
                    {
                        targetCurl = bestCurl;
                    }

                    RecordDebugProbes(f, p1, p2, pTip, true);
                }
            }

            bool isPushingAway = Mathf.Abs(targetCurl - baseCurl) > 0.002f &&
                                 Mathf.Abs(targetCurl - baseCurl) >= Mathf.Abs(currentOpenCurls[f] - baseCurl);
            float blendSpeed = isPushingAway ? openCurlSpeed : relaxCurlSpeed;

            currentOpenCurls[f] = Mathf.MoveTowards(currentOpenCurls[f], targetCurl, blendSpeed * dt);
            resolvedCurls[f] = currentOpenCurls[f];

            if (Mathf.Abs(currentOpenCurls[f] - desiredCurls[f]) > 0.002f)
            {
                anyDeviatesFromDesired = true;
            }
        }
    }

    private FingerContactMode ChooseInitialContactMode(
        int fingerIndex, float baseCurl, Vector3 baseTipWorld,
        Vector3 palmOutNormal, Vector3 contactNormal, float dotPalm, float dotFinger,
        HeadpatInteraction activeHeadpat)
    {
        if (activeHeadpat != null && dotPalm < 0.25f)
        {
            return FingerContactMode.ExtendOutward;
        }

        if (fingerIndex == 0)
        {
            // Thumb moves across/out rather than planarly with fingers 1-4; compare feasible FK motion too
            float inTest = Mathf.Min(Mathf.Max(baseCurl, 0f) + 0.15f, handAnimator.maxThumbCollisionCurl);
            float outTest = Mathf.Max(baseCurl - 0.15f, -handAnimator.maxThumbRetractWeight);

            float dotIn = EvaluateCandidateTipDot(0, inTest, baseTipWorld, contactNormal);
            float dotOut = EvaluateCandidateTipDot(0, outTest, baseTipWorld, contactNormal);

            if (dotPalm < palmExtendMinCos)
            {
                return dotOut > -0.15f ? FingerContactMode.ExtendOutward : FingerContactMode.CurlInward;
            }
            if (dotPalm > 0.15f || dotFinger < -0.25f)
            {
                return dotIn >= dotOut - 0.05f ? FingerContactMode.CurlInward : FingerContactMode.ExtendOutward;
            }
            return dotIn > dotOut + 0.08f ? FingerContactMode.CurlInward : FingerContactMode.ExtendOutward;
        }

        // Fingers 1-4: palm-facing approach flattens to rest pose; head-on or knuckle-first approach flexes innards
        if (dotPalm < palmExtendMinCos)
        {
            return FingerContactMode.ExtendOutward;
        }

        if (dotPalm > 0.15f || dotFinger < -0.20f)
        {
            return FingerContactMode.CurlInward;
        }

        // Sideways/neutral zone: check which curl direction actually moves the tip out of the hit normal
        float fInTest = Mathf.Min(Mathf.Max(baseCurl, 0f) + 0.15f, handAnimator.maxFingerCollisionCurl);
        float fDotIn = EvaluateCandidateTipDot(fingerIndex, fInTest, baseTipWorld, contactNormal);
        return fDotIn > 0.20f ? FingerContactMode.CurlInward : FingerContactMode.ExtendOutward;
    }

    private float EvaluateCandidateTipDot(int fingerIndex, float testCurl, Vector3 baseTipWorld, Vector3 contactNormal)
    {
        handAnimator.ComputeFingerRotations(fingerIndex, testCurl, out Quaternion q0, out Quaternion q1, out Quaternion q2);
        if (!EvaluateFingerBonePositions(fingerIndex, q0, q1, q2, localTipOffsets[fingerIndex], out _, out _, out Vector3 testTip))
        {
            return -1f;
        }
        Vector3 delta = testTip - baseTipWorld;
        return delta.sqrMagnitude > 1e-7f ? Vector3.Dot(delta.normalized, contactNormal) : -1f;
    }

    private FingerContactMode? CheckOppositeHysteresis(FingerContactMode current, float dotPalm)
    {
        if (current == FingerContactMode.ExtendOutward && dotPalm > 0.45f)
        {
            return FingerContactMode.CurlInward;
        }
        if (current == FingerContactMode.CurlInward && dotPalm < -0.55f)
        {
            return FingerContactMode.ExtendOutward;
        }
        return null;
    }

    private bool SearchLatchedDirection(
        int fingerIndex, FingerContactMode mode, float baseCurl, float basePen, float radius,
        Vector3 palmWorld, Vector3 knucklePos, Vector3 palmOutNormal, HeadpatInteraction activeHeadpat, int steps,
        out float bestCurl, out float bestPen)
    {
        float extremeCurl;
        if (mode == FingerContactMode.ExtendOutward)
        {
            float extendLimit = fingerIndex == 0 ? -handAnimator.maxThumbRetractWeight : handAnimator.minFingerExtendCurl;
            extremeCurl = Mathf.Min(baseCurl, extendLimit);
        }
        else
        {
            float inwardLimit = fingerIndex == 0 ? handAnimator.maxThumbCollisionCurl : handAnimator.maxFingerCollisionCurl;
            extremeCurl = Mathf.Max(baseCurl, inwardLimit);
        }

        bestCurl = baseCurl;
        bestPen = basePen;

        if (Mathf.Abs(extremeCurl - baseCurl) <= 0.002f)
        {
            return false;
        }

        for (int s = 1; s <= steps; s++)
        {
            float cand = Mathf.Lerp(baseCurl, extremeCurl, (float)s / steps);
            handAnimator.ComputeFingerRotations(fingerIndex, cand, out Quaternion cq0, out Quaternion cq1, out Quaternion cq2);
            if (!EvaluateFingerBonePositions(fingerIndex, cq0, cq1, cq2, localTipOffsets[fingerIndex], out Vector3 cp1, out Vector3 cp2, out Vector3 cpTip))
            {
                break;
            }

            float pen = MeasureOpenFingerPenetration(
                fingerIndex, cp1, cp2, cpTip, radius, palmWorld, knucklePos, palmOutNormal, activeHeadpat, out _);

            if (pen <= 0.0005f)
            {
                bestCurl = cand;
                bestPen = 0f;
                return true;
            }
            if (pen < bestPen)
            {
                bestPen = pen;
                bestCurl = cand;
            }
        }

        return bestPen < basePen - 0.0008f;
    }

    private bool TrySolveHeadCuppingMagnetism(
        int fingerIndex, float baseCurl, Vector3 baseTipWorld, float radius,
        Vector3 palmWorld, Vector3 knucklePos, Vector3 palmOutNormal,
        HeadpatInteraction activeHeadpat, int steps, out float cupCurl)
    {
        cupCurl = baseCurl;
        HeadpatInteraction closestHead = null;
        float bestGap = float.MaxValue;

        for (int h = 0; h < nearbyHeadCount; h++)
        {
            HeadpatInteraction hp = nearbyHeads[h];
            if (hp == null) continue;
            float gap = Vector3.Distance(baseTipWorld, hp.HeadCollisionCenterWorld) - (hp.HeadCollisionWorldRadius + radius);
            if (gap < bestGap)
            {
                bestGap = gap;
                closestHead = hp;
            }
        }

        if (activeHeadpat != null)
        {
            float gap = Vector3.Distance(baseTipWorld, activeHeadpat.HeadCollisionCenterWorld) - (activeHeadpat.HeadCollisionWorldRadius + radius);
            if (gap < bestGap)
            {
                bestGap = gap;
                closestHead = activeHeadpat;
            }
        }

        if (closestHead == null || bestGap <= 0.001f || bestGap > headFingerMagnetismDistance)
        {
            return false;
        }

        Vector3 hc = closestHead.HeadCollisionCenterWorld;
        float combinedR = closestHead.HeadCollisionWorldRadius + radius;

        // Only cup when the palm is oriented toward the head (not back-of-hand)
        Vector3 toHead = hc - palmWorld;
        if (toHead.sqrMagnitude > 1e-6f && Vector3.Dot(palmOutNormal, toHead.normalized) < 0.1f)
        {
            return false;
        }

        float inwardLimit = fingerIndex == 0 ? handAnimator.maxThumbCollisionCurl : handAnimator.maxFingerCollisionCurl;
        float maxCurl = Mathf.Min(inwardLimit, Mathf.Max(baseCurl, headFingerMagnetismMaxCurl));
        if (maxCurl <= baseCurl + 0.005f)
        {
            return false;
        }

        float prevCurl = baseCurl;
        float bestCurl = baseCurl;
        float minGap = bestGap;

        for (int s = 1; s <= steps; s++)
        {
            float cand = Mathf.Lerp(baseCurl, maxCurl, (float)s / steps);
            handAnimator.ComputeFingerRotations(fingerIndex, cand, out Quaternion cq0, out Quaternion cq1, out Quaternion cq2);
            if (!EvaluateFingerBonePositions(fingerIndex, cq0, cq1, cq2, localTipOffsets[fingerIndex], out Vector3 cp1, out Vector3 cp2, out Vector3 cpTip))
            {
                break;
            }

            float pen = MeasureOpenFingerPenetration(
                fingerIndex, cp1, cp2, cpTip, radius, palmWorld, knucklePos, palmOutNormal, activeHeadpat, out _);
            if (pen > 0.0005f)
            {
                bestCurl = s == 1 ? Mathf.Lerp(prevCurl, cand, 0.4f) : prevCurl;
                break;
            }

            float gap = Vector3.Distance(cpTip, hc) - combinedR;
            if (gap < minGap)
            {
                minGap = gap;
                bestCurl = cand;
            }
            prevCurl = cand;
        }

        if (bestCurl > baseCurl + 0.005f)
        {
            cupCurl = bestCurl;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Conforms fingers while holding an item so fingers stop on the held item's colliders
    /// instead of crushing through the object's surface, bounded by HandAnimator's limits.
    /// </summary>
    public void SolveHeldObjectFingers(Collider[] itemColliders, float dt)
    {
        if (!initialized || handAnimator == null || !handAnimator.HasRestPose ||
            handAnimator.fingerBones == null || handAnimator.fingerBones.Length < 15 ||
            itemColliders == null || itemColliders.Length == 0)
        {
            ResetHeldState();
            return;
        }

        bool hasValidCollider = false;
        for (int i = 0; i < itemColliders.Length; i++)
        {
            if (!ShouldIgnoreHeldCollider(itemColliders[i]))
            {
                hasValidCollider = true;
                break;
            }
        }
        if (!hasValidCollider)
        {
            ResetHeldState();
            return;
        }

        int steps = Mathf.Max(1, searchSteps);

        for (int f = 0; f < 5; f++)
        {
            int idx0 = f * 3;
            int idx1 = idx0 + 1;
            int idx2 = idx0 + 2;
            Transform b0 = handAnimator.fingerBones[idx0];
            Transform b1 = handAnimator.fingerBones[idx1];
            Transform b2 = handAnimator.fingerBones[idx2];
            if (b0 == null || b1 == null || b2 == null || b0.parent == null) continue;

            SyncHeldBaseRotation(idx0, b0.localRotation);
            SyncHeldBaseRotation(idx1, b1.localRotation);
            SyncHeldBaseRotation(idx2, b2.localRotation);

            Quaternion base0 = cachedHoldBaseRot[idx0];
            Quaternion base1 = cachedHoldBaseRot[idx1];
            Quaternion base2 = cachedHoldBaseRot[idx2];
            Quaternion rest0 = handAnimator.GetRestRotation(idx0);
            Quaternion rest1 = handAnimator.GetRestRotation(idx1);
            Quaternion rest2 = handAnimator.GetRestRotation(idx2);

            float extCurl = f == 0 ? -handAnimator.maxThumbRetractWeight : handAnimator.minFingerExtendCurl;
            float maxU = (f == 0 && handAnimator.maxThumbRetractWeight > 0.001f) ? 1.35f : (handAnimator.minFingerExtendCurl < -0.001f ? 1.15f : 1.0f);
            handAnimator.ComputeFingerRotations(f, extCurl, out Quaternion ext0, out Quaternion ext1, out Quaternion ext2);

            float radius = f == 0 ? thumbProbeRadius : fingerProbeRadius;
            float targetU = 0f;

            if (EvaluateFingerBonePositions(f, base0, base1, base2, localTipOffsets[f], out Vector3 p1, out Vector3 p2, out Vector3 pTip))
            {
                float basePen = MeasureHeldFingerPenetration(p1, p2, pTip, radius, itemColliders, out float baseTie);
                RecordDebugProbes(f, p1, p2, pTip, basePen > 0.0005f);

                if (basePen > 0.0005f)
                {
                    float bestU = 0f;
                    float bestPen = basePen;
                    float bestTie = baseTie;

                    for (int s = 1; s <= steps; s++)
                    {
                        float candU = Mathf.Lerp(0f, maxU, (float)s / steps);
                        InterpolateHeldPose(base0, base1, base2, rest0, rest1, rest2, ext0, ext1, ext2, maxU, candU, out Quaternion q0, out Quaternion q1, out Quaternion q2);

                        if (!EvaluateFingerBonePositions(f, q0, q1, q2, localTipOffsets[f], out Vector3 cp1, out Vector3 cp2, out Vector3 cpTip))
                        {
                            break;
                        }

                        float pen = MeasureHeldFingerPenetration(cp1, cp2, cpTip, radius, itemColliders, out float tie);
                        if (pen <= 0.0005f)
                        {
                            bestU = candU;
                            bestPen = 0f;
                            break;
                        }
                        if (pen < bestPen - 0.0002f || (Mathf.Abs(pen - bestPen) <= 0.0002f && tie > bestTie))
                        {
                            bestPen = pen;
                            bestTie = tie;
                            bestU = candU;
                        }
                    }

                    targetU = bestU;
                }
            }

            float speed = targetU > heldUncurlFactors[f] ? heldOpenSpeed : heldRelaxSpeed;
            heldUncurlFactors[f] = Mathf.MoveTowards(heldUncurlFactors[f], targetU, speed * dt);

            InterpolateHeldPose(base0, base1, base2, rest0, rest1, rest2, ext0, ext1, ext2, maxU, heldUncurlFactors[f], out Quaternion out0, out Quaternion out1, out Quaternion out2);
            b0.localRotation = out0;
            b1.localRotation = out1;
            b2.localRotation = out2;

            lastHeldAppliedRot[idx0] = out0;
            lastHeldAppliedRot[idx1] = out1;
            lastHeldAppliedRot[idx2] = out2;
            hasLastHeldApplied[idx0] = true;
            hasLastHeldApplied[idx1] = true;
            hasLastHeldApplied[idx2] = true;
        }
    }

    private void SyncHeldBaseRotation(int boneIdx, Quaternion currentLocalRot)
    {
        if (!hasLastHeldApplied[boneIdx] || Quaternion.Angle(currentLocalRot, lastHeldAppliedRot[boneIdx]) > 0.05f)
        {
            cachedHoldBaseRot[boneIdx] = currentLocalRot;
        }
    }

    private static void InterpolateHeldPose(
        Quaternion b0, Quaternion b1, Quaternion b2,
        Quaternion r0, Quaternion r1, Quaternion r2,
        Quaternion e0, Quaternion e1, Quaternion e2,
        float maxU, float u,
        out Quaternion q0, out Quaternion q1, out Quaternion q2)
    {
        if (u <= 0f)
        {
            q0 = b0; q1 = b1; q2 = b2;
        }
        else if (u <= 1f || maxU <= 1.001f)
        {
            float t = Mathf.Clamp01(u);
            q0 = Quaternion.Slerp(b0, r0, t);
            q1 = Quaternion.Slerp(b1, r1, t);
            q2 = Quaternion.Slerp(b2, r2, t);
        }
        else
        {
            float t = Mathf.Clamp01((u - 1f) / (maxU - 1f));
            q0 = Quaternion.Slerp(r0, e0, t);
            q1 = Quaternion.Slerp(r1, e1, t);
            q2 = Quaternion.Slerp(r2, e2, t);
        }
    }

    private void RefreshNearbyColliders(Vector3 centerWorld)
    {
        int count = Physics.OverlapSphereNonAlloc(centerWorld, handBroadphaseRadius, overlapBuffer, CollisionLayerMask, QueryTriggerInteraction.Ignore);
        nearbyColliderCount = 0;

        Transform selfRoot = transform.root;
        Transform grabRoot = grabSystem != null ? grabSystem.transform.root : selfRoot;

        for (int i = 0; i < count; i++)
        {
            Collider col = overlapBuffer[i];
            if (col == null || !col.enabled || col.isTrigger) continue;

            Transform colRoot = col.transform.root;
            if (colRoot == selfRoot || colRoot == grabRoot) continue;

            if (nearbyColliderCount < nearbyColliders.Length)
            {
                nearbyColliders[nearbyColliderCount++] = col;
            }
        }

        nearbyHeadCount = 0;
        var allHeads = HeadpatInteraction.Instances;
        for (int i = 0; i < allHeads.Count; i++)
        {
            HeadpatInteraction hp = allHeads[i];
            if (hp == null || !hp.EnableHeadSurfaceCollision) continue;

            float maxDist = hp.HeadCollisionWorldRadius + handBroadphaseRadius;
            if ((hp.HeadCollisionCenterWorld - centerWorld).sqrMagnitude <= maxDist * maxDist &&
                nearbyHeadCount < nearbyHeads.Length)
            {
                nearbyHeads[nearbyHeadCount++] = hp;
            }
        }
    }

    private HeadpatInteraction FindActiveHeadpatForHand()
    {
        if (grabSystem == null) return null;
        var all = HeadpatInteraction.Instances;
        for (int i = 0; i < all.Count; i++)
        {
            HeadpatInteraction hp = all[i];
            if (hp != null && hp.IsActive && hp.ActiveHand == grabSystem)
            {
                return hp;
            }
        }
        return null;
    }

    private float MeasureOpenFingerPenetration(
        int fingerIndex, Vector3 p1, Vector3 p2, Vector3 pTip, float radius,
        Vector3 palmWorld, Vector3 knucklePos, Vector3 palmOutNormal,
        HeadpatInteraction activeHeadpat, out Vector3 worstNormal)
    {
        float maxPen = 0f;
        worstNormal = -palmOutNormal;

        for (int c = 0; c < nearbyColliderCount; c++)
        {
            Collider col = nearbyColliders[c];
            if (EvaluateColliderPenetration(col, p1, radius, palmWorld, knucklePos, palmOutNormal, out float d1, out Vector3 n1) && d1 > maxPen)
            {
                maxPen = d1; worstNormal = n1;
            }
            if (EvaluateColliderPenetration(col, p2, radius, palmWorld, knucklePos, palmOutNormal, out float d2, out Vector3 n2) && d2 > maxPen)
            {
                maxPen = d2; worstNormal = n2;
            }
            if (EvaluateColliderPenetration(col, pTip, radius, palmWorld, knucklePos, palmOutNormal, out float d3, out Vector3 n3) && d3 > maxPen)
            {
                maxPen = d3; worstNormal = n3;
            }
        }

        bool activeCovered = false;
        for (int h = 0; h < nearbyHeadCount; h++)
        {
            HeadpatInteraction hp = nearbyHeads[h];
            if (hp == activeHeadpat) activeCovered = true;

            Vector3 hc = hp.HeadCollisionCenterWorld;
            float hr = hp.HeadCollisionWorldRadius + radius;
            TestHeadSphere(p1, hc, hr, ref maxPen, ref worstNormal);
            TestHeadSphere(p2, hc, hr, ref maxPen, ref worstNormal);
            TestHeadSphere(pTip, hc, hr, ref maxPen, ref worstNormal);
        }

        if (activeHeadpat != null && !activeCovered)
        {
            Vector3 hc = activeHeadpat.HeadCollisionCenterWorld;
            float hr = activeHeadpat.HeadCollisionWorldRadius + radius;

            TestHeadSphere(p1, hc, hr, ref maxPen, ref worstNormal);
            TestHeadSphere(p2, hc, hr, ref maxPen, ref worstNormal);
            TestHeadSphere(pTip, hc, hr, ref maxPen, ref worstNormal);
        }

        return maxPen;
    }

    private static void TestHeadSphere(Vector3 pt, Vector3 sphereCenter, float combinedRadius, ref float maxPen, ref Vector3 worstNormal)
    {
        Vector3 diff = pt - sphereCenter;
        float sqr = diff.sqrMagnitude;
        if (sqr >= combinedRadius * combinedRadius) return;

        float dist = Mathf.Sqrt(sqr);
        float pen = combinedRadius - dist;
        if (pen > maxPen)
        {
            maxPen = pen;
            worstNormal = dist > 1e-5f ? (diff / dist) : Vector3.up;
        }
    }

    private float MeasureHeldFingerPenetration(Vector3 p1, Vector3 p2, Vector3 pTip, float radius, Collider[] itemColliders, out float boundsEscapeMetric)
    {
        float maxPen = 0f;
        float bestEscape = 0f;

        for (int i = 0; i < itemColliders.Length; i++)
        {
            Collider col = itemColliders[i];
            if (ShouldIgnoreHeldCollider(col)) continue;

            TestHeldPoint(col, p1, radius, ref maxPen, ref bestEscape);
            TestHeldPoint(col, p2, radius, ref maxPen, ref bestEscape);
            TestHeldPoint(col, pTip, radius, ref maxPen, ref bestEscape);
        }

        boundsEscapeMetric = bestEscape;
        return maxPen;
    }

    private static void TestHeldPoint(Collider col, Vector3 pt, float radius, ref float maxPen, ref float bestEscape)
    {
        Vector3 closest = SupportsClosestPoint(col) ? col.ClosestPoint(pt) : col.bounds.ClosestPoint(pt);
        float dist = Vector3.Distance(pt, closest);
        if (dist >= radius) return;

        float pen = radius - dist;
        float centerDist = Vector3.Distance(pt, col.bounds.center);
        if (pen > maxPen)
        {
            maxPen = pen;
            bestEscape = centerDist;
        }
        else if (Mathf.Approximately(pen, maxPen))
        {
            bestEscape = Mathf.Max(bestEscape, centerDist);
        }
    }

    private static bool EvaluateColliderPenetration(
        Collider col, Vector3 point, float radius,
        Vector3 palmWorld, Vector3 knucklePos, Vector3 palmOutNormal,
        out float penDepth, out Vector3 pushOutNormal)
    {
        penDepth = 0f;
        pushOutNormal = Vector3.zero;
        if (col == null || !col.enabled || col.isTrigger) return false;

        if (SupportsClosestPoint(col))
        {
            Vector3 closest = col.ClosestPoint(point);
            Vector3 diff = point - closest;
            float sqr = diff.sqrMagnitude;
            if (sqr > 1e-7f)
            {
                float dist = Mathf.Sqrt(sqr);
                if (dist >= radius) return false;
                penDepth = radius - dist;
                pushOutNormal = diff / dist;
                return true;
            }

            // Point lies strictly inside the convex/primitive collider; probe entry face
            Vector3 dorsumOutside = point - palmOutNormal * Mathf.Max(0.08f, radius * 6f);
            Vector3 palmOutside = point + palmOutNormal * Mathf.Max(0.08f, radius * 6f);
            if (TryRaycastCollider(col, dorsumOutside, point, out RaycastHit hit) ||
                TryRaycastCollider(col, knucklePos, point, out hit) ||
                TryRaycastCollider(col, palmWorld, point, out hit) ||
                TryRaycastCollider(col, palmOutside, point, out hit))
            {
                penDepth = radius + Vector3.Distance(hit.point, point);
                pushOutNormal = hit.normal;
                return true;
            }

            penDepth = radius + 0.05f;
            pushOutNormal = -palmOutNormal;
            return true;
        }

        // Non-convex MeshCollider / TerrainCollider: probe with Collider.Raycast along anatomical axes
        float rayBack = Mathf.Max(0.08f, radius * 6f);
        float bestDepth = 0f;
        Vector3 bestNorm = Vector3.zero;

        EvaluateMeshRay(col, point - palmOutNormal * rayBack, point + palmOutNormal * radius, point, radius, ref bestDepth, ref bestNorm);
        EvaluateMeshRay(col, point + palmOutNormal * rayBack, point - palmOutNormal * radius, point, radius, ref bestDepth, ref bestNorm);

        Vector3 knuckleToPt = point - knucklePos;
        if (knuckleToPt.sqrMagnitude > 1e-6f)
        {
            Vector3 dir = knuckleToPt.normalized;
            EvaluateMeshRay(col, knucklePos, point + dir * radius, point, radius, ref bestDepth, ref bestNorm);
        }

        Vector3 palmToPt = point - palmWorld;
        if (palmToPt.sqrMagnitude > 1e-6f)
        {
            Vector3 dir = palmToPt.normalized;
            EvaluateMeshRay(col, palmWorld, point + dir * radius, point, radius, ref bestDepth, ref bestNorm);
        }

        if (bestDepth > 0.0005f)
        {
            penDepth = bestDepth;
            pushOutNormal = bestNorm;
            return true;
        }
        return false;
    }

    private static void EvaluateMeshRay(
        Collider col, Vector3 origin, Vector3 endPoint, Vector3 point, float radius,
        ref float bestDepth, ref Vector3 bestNormal)
    {
        Vector3 delta = endPoint - origin;
        float len = delta.magnitude;
        if (len < 1e-4f) return;

        if (col.Raycast(new Ray(origin, delta / len), out RaycastHit hit, len))
        {
            float signedDist = Vector3.Dot(point - hit.point, hit.normal);
            float pen = radius - signedDist;
            if (pen > bestDepth)
            {
                bestDepth = pen;
                bestNormal = hit.normal;
            }
        }
    }

    private static bool TryRaycastCollider(Collider col, Vector3 origin, Vector3 target, out RaycastHit hit)
    {
        Vector3 delta = target - origin;
        float dist = delta.magnitude;
        if (dist < 1e-4f)
        {
            hit = default;
            return false;
        }
        return col.Raycast(new Ray(origin, delta / dist), out hit, dist);
    }

    private static bool SupportsClosestPoint(Collider col)
    {
        return col is BoxCollider ||
               col is SphereCollider ||
               col is CapsuleCollider ||
               (col is MeshCollider mc && mc.convex);
    }

    private static bool ShouldIgnoreHeldCollider(Collider col)
    {
        return col == null || !col.enabled || !col.gameObject.activeInHierarchy || col.isTrigger;
    }

    private bool EvaluateFingerBonePositions(
        int fingerIndex, Quaternion q0, Quaternion q1, Quaternion q2, Vector3 tipLocalOffset,
        out Vector3 p1, out Vector3 p2, out Vector3 pTip)
    {
        p1 = p2 = pTip = Vector3.zero;
        int idx0 = fingerIndex * 3;
        Transform b0 = handAnimator.fingerBones[idx0];
        Transform b1 = handAnimator.fingerBones[idx0 + 1];
        Transform b2 = handAnimator.fingerBones[idx0 + 2];
        if (b0 == null || b1 == null || b2 == null || b0.parent == null) return false;

        Matrix4x4 m0 = b0.parent.localToWorldMatrix * Matrix4x4.TRS(b0.localPosition, q0, b0.localScale);
        p1 = m0.MultiplyPoint3x4(b1.localPosition);

        Matrix4x4 m1Parent = b1.parent == b0 ? m0 : m0 * (b0.worldToLocalMatrix * b1.parent.localToWorldMatrix);
        Matrix4x4 m1 = m1Parent * Matrix4x4.TRS(b1.localPosition, q1, b1.localScale);
        p2 = m1.MultiplyPoint3x4(b2.localPosition);

        Matrix4x4 m2Parent = b2.parent == b1 ? m1 : m1 * (b1.worldToLocalMatrix * b2.parent.localToWorldMatrix);
        Matrix4x4 m2 = m2Parent * Matrix4x4.TRS(b2.localPosition, q2, b2.localScale);
        pTip = m2.MultiplyPoint3x4(tipLocalOffset);
        return true;
    }

    private static float EstimateUniformScale(Vector3 lossyScale)
    {
        return (Mathf.Abs(lossyScale.x) + Mathf.Abs(lossyScale.y) + Mathf.Abs(lossyScale.z)) / 3f;
    }

    private void ClearDebugProbes(int fingerIndex)
    {
        int baseIdx = fingerIndex * 3;
        debugProbeHit[baseIdx] = false;
        debugProbeHit[baseIdx + 1] = false;
        debugProbeHit[baseIdx + 2] = false;
    }

    private void RecordDebugProbes(int fingerIndex, Vector3 p1, Vector3 p2, Vector3 pTip, bool hit)
    {
        int baseIdx = fingerIndex * 3;
        debugLastProbes[baseIdx] = p1;
        debugLastProbes[baseIdx + 1] = p2;
        debugLastProbes[baseIdx + 2] = pTip;
        debugProbeHit[baseIdx] = hit;
        debugProbeHit[baseIdx + 1] = hit;
        debugProbeHit[baseIdx + 2] = hit;
    }

    private void OnDrawGizmosSelected()
    {
        if (!drawDebugGizmos || !initialized || wristBone == null) return;

        Matrix4x4 prevMatrix = Gizmos.matrix;
        Gizmos.color = new Color(0.15f, 0.85f, 1f, 0.85f);
        Gizmos.matrix = wristBone.localToWorldMatrix * Matrix4x4.TRS(localPalmCenter, localPalmRot, Vector3.one);
        Gizmos.DrawWireCube(Vector3.zero, localPalmSize);
        Gizmos.matrix = prevMatrix;

        // Draw palm outward normal arrow
        Vector3 palmWorld = wristBone.TransformPoint(localPalmCenter);
        Vector3 palmNormWorld = wristBone.TransformDirection(localPalmNormal).normalized;
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(palmWorld, palmWorld + palmNormWorld * 0.04f);

        for (int f = 0; f < 5; f++)
        {
            float r = f == 0 ? thumbProbeRadius : fingerProbeRadius;
            for (int j = 0; j < 3; j++)
            {
                int idx = f * 3 + j;
                Vector3 pos = debugLastProbes[idx];
                if (pos == Vector3.zero) continue;
                Gizmos.color = debugProbeHit[idx] ? new Color(1f, 0.25f, 0.2f, 0.9f) : new Color(0.25f, 1f, 0.45f, 0.65f);
                Gizmos.DrawWireSphere(pos, r);
            }
        }
    }
}
