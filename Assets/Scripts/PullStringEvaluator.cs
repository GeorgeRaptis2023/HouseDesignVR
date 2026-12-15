using UnityEngine;

public enum PullStringState
{
    Idle = 0,
    Deadzone = 1,
    Selecting = 2,
    Invalid = 3,
    Cancelling = 4
}

public enum PullBoundState
{
    InRange = 0,
    BelowMin = 1,
    AboveMax = 2
}

/// <summary>
/// Discrete pull-string parameter contract (e.g. Material Finish).
/// </summary>
public interface IPullStringParameter
{
    string Title { get; }
    bool IsDiscrete { get; }
    int OptionCount { get; }
    int CurrentIndex { get; }
    string GetOptionLabel(int index);
    void ApplyPreview(int index);
    void ClearPreview();
    void Commit(int index);
}

/// <summary>
/// Continuous pull-string parameter contract (e.g. Size multiplier 0.5x - 2.0x).
/// </summary>
public interface IContinuousPullParameter
{
    string Title { get; }
    float MinValue { get; }
    float MaxValue { get; }
    float CurrentValue { get; }
    bool TryApplyPreview(float targetValue, out float appliedValue, out bool blocked);
    void ClearPreview();
    void Commit(float value);
}

public struct PullEvaluation
{
    public PullStringState State;
    public float PullDistance;
    public float ForwardProjection;
    public int ActiveRegion;
    public int ReachedRegionCount;
}

public struct ContinuousPullEvaluation
{
    public float RawDistance;
    public float ClampedDistance;
    public float Value;
    public PullBoundState BoundState;
    public Vector3 PullDirection;
    public Vector3 SnappedHandlePosition;
}

public struct AngularSliceEvaluation
{
    /// <summary>Angle in [0, 180], where 90 is straight out perpendicular to the card.</summary>
    public float AngleDegrees;
    /// <summary>True when inside the generous center band around 90 degrees (keep current selection).</summary>
    public bool IsCenterKeep;
    /// <summary>
    /// Signed discrete step away from center:
    /// 0 = keep current; negative (-1..-leftCount) = left/lower half (0..90);
    /// positive (+1..+rightCount) = right/upper half (90..180).
    /// </summary>
    public int StepOffset;
}

public struct ContinuousAngleEvaluation
{
    /// <summary>Angle in [0, 180], where 90 is straight out perpendicular to the card.</summary>
    public float AngleDegrees;
    /// <summary>True when inside the keep-current center band around 90 degrees.</summary>
    public bool IsCenterKeep;
    /// <summary>Continuous value mapped from [0..lowEdge] -> [minValue..0] and [highEdge..180] -> [0..maxValue].</summary>
    public float Value;
}

public struct TripleDiscreteEvaluation
{
    public PullEvaluation Length;
    public AngularSliceEvaluation HorizontalX;
    public AngularSliceEvaluation VerticalY;
    /// <summary>Snap rotation delta in degrees (-180..+180 in 45° steps; 0 = keep current).</summary>
    public float SnapRotationDegrees;
}

/// <summary>
/// Pure math utilities for evaluating discrete & continuous pull-string ranges,
/// forward-push invalid input, and the "seeing the palm" wrist-supination cancel gesture.
/// </summary>
public static class PullStringEvaluator
{
    /// <summary>
    /// Evaluates a discrete pull displacement relative to the business card anchor.
    /// Pushing forward toward/behind the card plane yields Invalid; short pulls yield Deadzone;
    /// pulling past the deadzone steps cleanly through discrete intervals in fixed order.
    /// </summary>
    public static PullEvaluation EvaluateDiscretePull(
        Vector3 anchorPos,
        Vector3 pullOutwardNormal,
        Vector3 handlePos,
        float deadzone,
        float stepSize,
        int optionCount,
        float invalidPushThreshold = 0.025f)
    {
        Vector3 normal = pullOutwardNormal.sqrMagnitude > 0.0001f ? pullOutwardNormal.normalized : Vector3.forward;
        Vector3 delta = handlePos - anchorPos;
        float forwardProj = Vector3.Dot(delta, normal);

        if (forwardProj < -invalidPushThreshold)
        {
            return new PullEvaluation
            {
                State = PullStringState.Invalid,
                PullDistance = 0f,
                ForwardProjection = forwardProj,
                ActiveRegion = -1,
                ReachedRegionCount = 0
            };
        }

        float distance = delta.magnitude;
        if (optionCount <= 0 || stepSize <= 0.0001f || distance < deadzone)
        {
            return new PullEvaluation
            {
                State = PullStringState.Deadzone,
                PullDistance = distance,
                ForwardProjection = forwardProj,
                ActiveRegion = -1,
                ReachedRegionCount = 0
            };
        }

        int rawIndex = Mathf.FloorToInt((distance - deadzone) / stepSize);
        int active = Mathf.Clamp(rawIndex, 0, optionCount - 1);
        int reached = Mathf.Clamp(rawIndex + 1, 1, optionCount);

        return new PullEvaluation
        {
            State = PullStringState.Selecting,
            PullDistance = distance,
            ForwardProjection = forwardProj,
            ActiveRegion = active,
            ReachedRegionCount = reached
        };
    }

    /// <summary>
    /// Evaluates a continuous push-and-pull displacement between [minDist, maxDist] mapped to [minValue, maxValue].
    /// Pushing closer than minDist (or behind the card) clamps to minValue (BelowMin) and snaps to minDist;
    /// pulling further than maxDist clamps to maxValue (AboveMax) and snaps to maxDist.
    /// </summary>
    public static ContinuousPullEvaluation EvaluateContinuousPull(
        Vector3 anchorPos,
        Vector3 pullOutwardNormal,
        Vector3 handlePos,
        float minDist,
        float maxDist,
        float minValue,
        float maxValue)
    {
        Vector3 normal = pullOutwardNormal.sqrMagnitude > 0.0001f ? pullOutwardNormal.normalized : Vector3.forward;
        minDist = Mathf.Max(0.01f, minDist);
        maxDist = Mathf.Max(minDist + 0.01f, maxDist);

        Vector3 delta = handlePos - anchorPos;
        float forwardProj = Vector3.Dot(delta, normal);
        float rawDist = delta.magnitude;
        Vector3 dir = rawDist > 0.0004f && forwardProj > 0f ? delta / rawDist : normal;

        // Pushing behind the card plane or closer than minDist clamps cleanly to Min.
        if (forwardProj <= 0f || rawDist <= minDist)
        {
            return new ContinuousPullEvaluation
            {
                RawDistance = forwardProj <= 0f ? forwardProj : rawDist,
                ClampedDistance = minDist,
                Value = minValue,
                BoundState = PullBoundState.BelowMin,
                PullDirection = dir,
                SnappedHandlePosition = anchorPos + dir * minDist
            };
        }

        if (rawDist >= maxDist)
        {
            return new ContinuousPullEvaluation
            {
                RawDistance = rawDist,
                ClampedDistance = maxDist,
                Value = maxValue,
                BoundState = PullBoundState.AboveMax,
                PullDirection = dir,
                SnappedHandlePosition = anchorPos + dir * maxDist
            };
        }

        float t = (rawDist - minDist) / (maxDist - minDist);
        return new ContinuousPullEvaluation
        {
            RawDistance = rawDist,
            ClampedDistance = rawDist,
            Value = Mathf.Lerp(minValue, maxValue, t),
            BoundState = PullBoundState.InRange,
            PullDirection = dir,
            SnappedHandlePosition = handlePos
        };
    }

    /// <summary>
    /// Converts a continuous parameter value in [minValue, maxValue] back to its string distance in [minDist, maxDist].
    /// </summary>
    public static float ValueToDistance(float value, float minDist, float maxDist, float minValue, float maxValue)
    {
        minDist = Mathf.Max(0.01f, minDist);
        maxDist = Mathf.Max(minDist + 0.01f, maxDist);
        if (Mathf.Abs(maxValue - minValue) < 0.0001f) return minDist;
        float t = Mathf.Clamp01((value - minValue) / (maxValue - minValue));
        return Mathf.Lerp(minDist, maxDist, t);
    }

    /// <summary>
    /// Detects whether the user has rotated their right hand to "see their palm" (~90°-120° wrist supination)
    /// to cancel the active pull, with hysteresis to prevent flickering near the cutoff.
    /// </summary>
    public static bool EvaluatePalmCancel(
        Quaternion initialHandRotation,
        Quaternion currentHandRotation,
        Vector3 handPosition,
        Vector3 headPosition,
        bool wasCancelling,
        float enterSupinationAngle = 105f,
        float exitSupinationAngle = 82f)
    {
        // In Unity's OpenXR/XRI right-controller frame:
        // +Z = forward (aim), +Y = thumb/top, +X = back of hand, -X = palm normal.
        Vector3 palmDir = -(currentHandRotation * Vector3.right);
        Vector3 toHead = headPosition - handPosition;
        float palmUpDot = Vector3.Dot(palmDir, Vector3.up);
        float palmHeadDot = toHead.sqrMagnitude > 0.0001f ? Vector3.Dot(palmDir, toHead.normalized) : 0f;

        // Relative wrist roll around the forearm (+Z) axis independent of arm pitch/yaw.
        // In Unity's left-handed frame, right-hand supination (palm turning from left -> up -> face)
        // rotates +Y toward +X, producing a NEGATIVE signed angle around +Z.
        Vector3 initialFwd = initialHandRotation * Vector3.forward;
        Vector3 currentFwd = currentHandRotation * Vector3.forward;
        Quaternion alignFwd = Quaternion.FromToRotation(initialFwd, currentFwd);
        Vector3 alignedInitialUp = alignFwd * (initialHandRotation * Vector3.up);
        Vector3 currentUp = currentHandRotation * Vector3.up;
        float signedRoll = Vector3.SignedAngle(alignedInitialUp, currentUp, currentFwd);
        float supinationDegrees = -signedRoll;

        // Require substantial palm-up alignment + minimum wrist supination so casual 35°-45° wrist tilt
        // never false-triggers cancel.
        float upDotThreshold = wasCancelling ? 0.70f : 0.85f;
        float headDotThreshold = wasCancelling ? 0.42f : 0.55f;
        float minPalmSupination = wasCancelling ? 60f : 75f;
        float rollThreshold = wasCancelling ? exitSupinationAngle : enterSupinationAngle;
        float fullInvertThreshold = wasCancelling ? 130f : 150f;

        bool palmFacingEyes = palmUpDot >= upDotThreshold && palmHeadDot >= headDotThreshold && supinationDegrees >= minPalmSupination;
        bool wristSupinated = supinationDegrees >= rollThreshold;
        bool fullyInverted = Mathf.Abs(signedRoll) >= fullInvertThreshold;

        return palmFacingEyes || wristSupinated || fullyInverted;
    }

    /// <summary>
    /// Computes the distance along the string for separator sphere i (0-based).
    /// Sphere i marks the entry boundary of discrete region i.
    /// </summary>
    public static float BoundaryDistance(int regionIndex, float deadzone, float stepSize)
    {
        return deadzone + regionIndex * stepSize;
    }

    /// <summary>
    /// Computes the distance along the string for floating label i, centered inside region i
    /// (clamped to the current pull distance for the furthest reached region).
    /// </summary>
    public static float RegionLabelDistance(int regionIndex, float pullDistance, float deadzone, float stepSize)
    {
        float start = BoundaryDistance(regionIndex, deadzone, stepSize);
        float end = Mathf.Min(pullDistance, start + stepSize);
        return (start + Mathf.Max(start, end)) * 0.5f;
    }

    /// <summary>
    /// Maps an angle in [0, 180] (with 90° straight out perpendicular to the card) into a generous center
    /// keep-current band [90 - centerHalfAngle, 90 + centerHalfAngle], with leftCount discrete slices
    /// across [0, 90 - centerHalfAngle] (step offsets -1..-leftCount moving away from 90° toward 0°)
    /// and rightCount discrete slices across [90 + centerHalfAngle, 180] (step offsets +1..+rightCount moving toward 180°).
    /// </summary>
    public static AngularSliceEvaluation EvaluateAxisAngle(
        float localAxisCoord,
        float localOutwardCoord,
        int leftCount,
        int rightCount,
        float centerHalfAngle = 24f)
    {
        return EvaluateAxisAngleWithLimit(localAxisCoord, localOutwardCoord, leftCount, rightCount, centerHalfAngle, 90f);
    }

    /// <summary>
    /// Maps an angle inside [90 - maxHalfAngle, 90 + maxHalfAngle] (with 90° straight out)
    /// into a center keep-current band and discrete left/right slices, clamping angles past the limit.
    /// </summary>
    public static AngularSliceEvaluation EvaluateAxisAngleWithLimit(
        float localAxisCoord,
        float localOutwardCoord,
        int leftCount,
        int rightCount,
        float centerHalfAngle,
        float maxHalfAngle)
    {
        float limit = Mathf.Clamp(maxHalfAngle, 15f, 90f);
        float minEdge = 90f - limit;
        float maxEdge = 90f + limit;

        float outClamped = Mathf.Max(0f, localOutwardCoord);
        float rawAngle = (outClamped <= 0.00001f && Mathf.Abs(localAxisCoord) <= 0.00001f)
            ? 90f
            : Mathf.Clamp(Mathf.Atan2(outClamped, -localAxisCoord) * Mathf.Rad2Deg, 0f, 180f);
        float angle = Mathf.Clamp(rawAngle, minEdge, maxEdge);

        float safeCenterHalf = Mathf.Clamp(centerHalfAngle, 2f, Mathf.Max(2f, limit - 2f));
        float lowEdge = 90f - safeCenterHalf;
        float highEdge = 90f + safeCenterHalf;

        if (angle >= lowEdge && angle <= highEdge)
        {
            return new AngularSliceEvaluation
            {
                AngleDegrees = angle,
                IsCenterKeep = true,
                StepOffset = 0
            };
        }

        if (angle < lowEdge)
        {
            if (leftCount <= 0)
            {
                return new AngularSliceEvaluation { AngleDegrees = angle, IsCenterKeep = true, StepOffset = 0 };
            }
            float span = Mathf.Max(1f, lowEdge - minEdge);
            float distFromCenter = lowEdge - angle;
            int step = Mathf.Clamp(Mathf.FloorToInt(distFromCenter / (span / leftCount)) + 1, 1, leftCount);
            return new AngularSliceEvaluation
            {
                AngleDegrees = angle,
                IsCenterKeep = false,
                StepOffset = -step
            };
        }
        else
        {
            if (rightCount <= 0)
            {
                return new AngularSliceEvaluation { AngleDegrees = angle, IsCenterKeep = true, StepOffset = 0 };
            }
            float span = Mathf.Max(1f, maxEdge - highEdge);
            float distFromCenter = angle - highEdge;
            int step = Mathf.Clamp(Mathf.FloorToInt(distFromCenter / (span / rightCount)) + 1, 1, rightCount);
            return new AngularSliceEvaluation
            {
                AngleDegrees = angle,
                IsCenterKeep = false,
                StepOffset = step
            };
        }
    }

    /// <summary>
    /// Computes the virtual anchor offset behind the visual card anchor when a continuous string's
    /// card recede is smaller than the current value's pull distance. Preserving this offset across
    /// repeated grabs of a suspended handle prevents any value jump on re-grab.
    /// </summary>
    public static float ComputeRecededEvalOffset(float initDist, float recedeDist)
    {
        return Mathf.Max(0f, initDist - Mathf.Max(0f, recedeDist));
    }

    /// <summary>
    /// Returns true when the hand is within <paramref name="proximityRadius"/> of a teardrop handle's
    /// tip or bulb center, used both to initiate direct pulls and to prioritize string grabs over furniture behind the card.
    /// </summary>
    public static bool IsHandWithinTearProximity(
        Vector3 handPos,
        Vector3 teardropTipPos,
        Vector3 teardropForward,
        float teardropLength,
        float proximityRadius)
    {
        if (proximityRadius <= 0f) return false;
        Vector3 dir = teardropForward.sqrMagnitude > 0.0001f ? teardropForward.normalized : Vector3.back;
        Vector3 bulbCenter = teardropTipPos + dir * (teardropLength * 0.55f);
        float dist = Mathf.Min(Vector3.Distance(handPos, bulbCenter), Vector3.Distance(handPos, teardropTipPos));
        return dist <= proximityRadius;
    }

    /// <summary>
    /// Evaluates all three discrete dimensions of the DDD (Triple Discrete) tear:
    /// Length -> Material Finish, Horizontal X angle (0..180) -> Furniture Model offset,
    /// Vertical Y angle (0..180) -> Snap Rotation (-180..+180 in 45° steps).
    /// Angles only activate once pulled past the short deadzone (and not Invalid).
    /// </summary>
    public static TripleDiscreteEvaluation EvaluateTripleDiscretePull(
        Vector3 anchorPos,
        Vector3 cardRight,
        Vector3 cardUp,
        Vector3 pullOutwardNormal,
        Vector3 handlePos,
        float deadzone,
        float stepSize,
        int lengthOptionCount,
        int xLeftCount,
        int xRightCount,
        float centerHalfAngle = 24f,
        float invalidPushThreshold = 0.025f)
    {
        return EvaluateTripleDiscretePullWithLimits(
            anchorPos, cardRight, cardUp, pullOutwardNormal, handlePos,
            deadzone, stepSize, lengthOptionCount, xLeftCount, xRightCount,
            centerHalfAngle, invalidPushThreshold, 90f, 90f);
    }

    public static TripleDiscreteEvaluation EvaluateTripleDiscretePullWithLimits(
        Vector3 anchorPos,
        Vector3 cardRight,
        Vector3 cardUp,
        Vector3 pullOutwardNormal,
        Vector3 handlePos,
        float deadzone,
        float stepSize,
        int lengthOptionCount,
        int xLeftCount,
        int xRightCount,
        float centerHalfAngle,
        float invalidPushThreshold,
        float horizontalMaxAngle,
        float verticalMaxAngle)
    {
        PullEvaluation lengthEval = EvaluateDiscretePull(
            anchorPos, pullOutwardNormal, handlePos,
            deadzone, stepSize, lengthOptionCount, invalidPushThreshold);

        if (lengthEval.State != PullStringState.Selecting)
        {
            var neutral = new AngularSliceEvaluation { AngleDegrees = 90f, IsCenterKeep = true, StepOffset = 0 };
            return new TripleDiscreteEvaluation
            {
                Length = lengthEval,
                HorizontalX = neutral,
                VerticalY = neutral,
                SnapRotationDegrees = 0f
            };
        }

        Vector3 right = cardRight.sqrMagnitude > 0.0001f ? cardRight.normalized : Vector3.right;
        Vector3 up = cardUp.sqrMagnitude > 0.0001f ? cardUp.normalized : Vector3.up;
        Vector3 outward = pullOutwardNormal.sqrMagnitude > 0.0001f ? pullOutwardNormal.normalized : Vector3.back;
        Vector3 delta = handlePos - anchorPos;

        float localX = Vector3.Dot(delta, right);
        float localY = Vector3.Dot(delta, up);
        float localOut = Vector3.Dot(delta, outward);

        // X angle: left -> 90° straight out -> right -> furniture models
        AngularSliceEvaluation xEval = EvaluateAxisAngleWithLimit(localX, localOut, xLeftCount, xRightCount, centerHalfAngle, horizontalMaxAngle);

        // Y angle: lower half -> rotate left up to 180° in 45° intervals (-45,-90,-135,-180);
        //          upper half -> rotate right up to 180° in 45° intervals (+45,+90,+135,+180).
        AngularSliceEvaluation yEval = EvaluateAxisAngleWithLimit(localY, localOut, 4, 4, centerHalfAngle, verticalMaxAngle);
        float snapRot = yEval.StepOffset * 45f;

        return new TripleDiscreteEvaluation
        {
            Length = lengthEval,
            HorizontalX = xEval,
            VerticalY = yEval,
            SnapRotationDegrees = snapRot
        };
    }

    /// <summary>
    /// Computes the center angle in [0, 180] for a given signed step offset (-leftCount..-1, 0, +1..+rightCount)
    /// so radial arc floating labels sit cleanly in the middle of each angular slice.
    /// </summary>
    public static float SliceCenterAngle(int stepOffset, int leftCount, int rightCount, float centerHalfAngle = 24f)
    {
        return SliceCenterAngleWithLimit(stepOffset, leftCount, rightCount, centerHalfAngle, 90f);
    }

    public static float SliceCenterAngleWithLimit(int stepOffset, int leftCount, int rightCount, float centerHalfAngle, float maxHalfAngle)
    {
        if (stepOffset == 0) return 90f;
        float limit = Mathf.Clamp(maxHalfAngle, 15f, 90f);
        float minEdge = 90f - limit;
        float maxEdge = 90f + limit;
        float safeCenterHalf = Mathf.Clamp(centerHalfAngle, 2f, Mathf.Max(2f, limit - 2f));
        float lowEdge = 90f - safeCenterHalf;
        float highEdge = 90f + safeCenterHalf;

        if (stepOffset < 0 && leftCount > 0)
        {
            float sliceWidth = Mathf.Max(1f, lowEdge - minEdge) / leftCount;
            return lowEdge - (Mathf.Abs(stepOffset) - 0.5f) * sliceWidth;
        }
        if (stepOffset > 0 && rightCount > 0)
        {
            float sliceWidth = Mathf.Max(1f, maxEdge - highEdge) / rightCount;
            return highEdge + (stepOffset - 0.5f) * sliceWidth;
        }
        return 90f;
    }

    /// <summary>
    /// Evaluates a continuous angular axis in [0, 180] (used by DC tear for smooth rotation -180..+180)
    /// with a keep-current center deadzone around 90 degrees.
    /// </summary>
    public static ContinuousAngleEvaluation EvaluateContinuousAxisAngle(
        float localAxisCoord,
        float localOutwardCoord,
        float minValue = -180f,
        float maxValue = 180f,
        float centerHalfAngle = 14f)
    {
        return EvaluateContinuousAxisAngleWithLimit(localAxisCoord, localOutwardCoord, minValue, maxValue, centerHalfAngle, 90f);
    }

    public static ContinuousAngleEvaluation EvaluateContinuousAxisAngleWithLimit(
        float localAxisCoord,
        float localOutwardCoord,
        float minValue,
        float maxValue,
        float centerHalfAngle,
        float maxHalfAngle)
    {
        float limit = Mathf.Clamp(maxHalfAngle, 15f, 90f);
        float minEdge = 90f - limit;
        float maxEdge = 90f + limit;

        float outClamped = Mathf.Max(0f, localOutwardCoord);
        float rawAngle = (outClamped <= 0.00001f && Mathf.Abs(localAxisCoord) <= 0.00001f)
            ? 90f
            : Mathf.Clamp(Mathf.Atan2(outClamped, -localAxisCoord) * Mathf.Rad2Deg, 0f, 180f);
        float angle = Mathf.Clamp(rawAngle, minEdge, maxEdge);

        float safeCenterHalf = Mathf.Clamp(centerHalfAngle, 2f, Mathf.Max(2f, limit - 2f));
        float lowEdge = 90f - safeCenterHalf;
        float highEdge = 90f + safeCenterHalf;

        if (angle >= lowEdge && angle <= highEdge)
        {
            return new ContinuousAngleEvaluation
            {
                AngleDegrees = angle,
                IsCenterKeep = true,
                Value = 0f
            };
        }

        if (angle < lowEdge)
        {
            float t = Mathf.Clamp01((lowEdge - angle) / Mathf.Max(1f, lowEdge - minEdge));
            return new ContinuousAngleEvaluation
            {
                AngleDegrees = angle,
                IsCenterKeep = false,
                Value = Mathf.Lerp(0f, minValue, t)
            };
        }
        else
        {
            float t = Mathf.Clamp01((angle - highEdge) / Mathf.Max(1f, maxEdge - highEdge));
            return new ContinuousAngleEvaluation
            {
                AngleDegrees = angle,
                IsCenterKeep = false,
                Value = Mathf.Lerp(0f, maxValue, t)
            };
        }
    }

    /// <summary>
    /// Evaluates a continuous angular axis in [0, 180] directly across [minValue, maxValue]
    /// with no center flat-spot (ideal for CCC color picking: X -> Hue 0..360, Y -> Luminance 0..1).
    /// </summary>
    public static ContinuousAngleEvaluation EvaluateContinuousAxisAngleDirect(
        float localAxisCoord,
        float localOutwardCoord,
        float minValue,
        float maxValue)
    {
        return EvaluateContinuousAxisAngleDirectWithLimit(localAxisCoord, localOutwardCoord, minValue, maxValue, 90f);
    }

    public static ContinuousAngleEvaluation EvaluateContinuousAxisAngleDirectWithLimit(
        float localAxisCoord,
        float localOutwardCoord,
        float minValue,
        float maxValue,
        float maxHalfAngle)
    {
        float limit = Mathf.Clamp(maxHalfAngle, 15f, 90f);
        float minEdge = 90f - limit;
        float maxEdge = 90f + limit;

        float outClamped = Mathf.Max(0f, localOutwardCoord);
        float rawAngle = (outClamped <= 0.00001f && Mathf.Abs(localAxisCoord) <= 0.00001f)
            ? 90f
            : Mathf.Clamp(Mathf.Atan2(outClamped, -localAxisCoord) * Mathf.Rad2Deg, 0f, 180f);
        float angle = Mathf.Clamp(rawAngle, minEdge, maxEdge);

        float t = Mathf.Clamp01((angle - minEdge) / Mathf.Max(1f, maxEdge - minEdge));
        return new ContinuousAngleEvaluation
        {
            AngleDegrees = angle,
            IsCenterKeep = false,
            Value = Mathf.Lerp(minValue, maxValue, t)
        };
    }

    /// <summary>
    /// Converts Hue [0..360], Saturation [0..1], and Lightness/Luminance [0..1] (HSL) to Unity RGB Color.
    /// L = 0 -> black, L = 0.5 -> pure vivid color, L = 1 -> white.
    /// </summary>
    public static Color HslToRgb(float hueDegrees, float saturation, float lightness)
    {
        float h = ((hueDegrees % 360f) + 360f) % 360f;
        float s = Mathf.Clamp01(saturation);
        float l = Mathf.Clamp01(lightness);

        float c = (1f - Mathf.Abs(2f * l - 1f)) * s;
        float x = c * (1f - Mathf.Abs((h / 60f) % 2f - 1f));
        float m = l - c * 0.5f;

        float r1, g1, b1;
        if (h < 60f)       { r1 = c; g1 = x; b1 = 0f; }
        else if (h < 120f) { r1 = x; g1 = c; b1 = 0f; }
        else if (h < 180f) { r1 = 0f; g1 = c; b1 = x; }
        else if (h < 240f) { r1 = 0f; g1 = x; b1 = c; }
        else if (h < 300f) { r1 = x; g1 = 0f; b1 = c; }
        else               { r1 = c; g1 = 0f; b1 = x; }

        return new Color(r1 + m, g1 + m, b1 + m, 1f);
    }

    /// <summary>
    /// Evaluates a symmetric 3D cone angle in [0, 90] between the pulled string and the card's
    /// straight-out starting normal (0° = straight out, 90° = parallel to card surface).
    /// Direction-independent in 3D: tilting left, right, up, down, or diagonally by the same angle
    /// selects the exact same discrete option (1..optionCount); within centerDeadzoneDegrees returns 0 (keep).
    /// </summary>
    public static AngularSliceEvaluation EvaluateConeAngle(
        Vector3 pullOutwardNormal,
        Vector3 pullDirection,
        int optionCount,
        float centerDeadzoneDegrees = 20f)
    {
        return EvaluateConeAngleWithLimit(pullOutwardNormal, pullDirection, optionCount, centerDeadzoneDegrees, 90f);
    }

    public static AngularSliceEvaluation EvaluateConeAngleWithLimit(
        Vector3 pullOutwardNormal,
        Vector3 pullDirection,
        int optionCount,
        float centerDeadzoneDegrees,
        float maxTiltAngle)
    {
        Vector3 normal = pullOutwardNormal.sqrMagnitude > 0.0001f ? pullOutwardNormal.normalized : Vector3.back;
        Vector3 dir = pullDirection.sqrMagnitude > 0.0001f ? pullDirection.normalized : normal;

        float limit = Mathf.Clamp(maxTiltAngle, 15f, 90f);
        float tilt = Mathf.Clamp(Vector3.Angle(normal, dir), 0f, limit);
        float deadzone = Mathf.Clamp(centerDeadzoneDegrees, 2f, Mathf.Max(2f, limit - 2f));

        if (optionCount <= 0 || tilt <= deadzone)
        {
            return new AngularSliceEvaluation
            {
                AngleDegrees = tilt,
                IsCenterKeep = true,
                StepOffset = 0
            };
        }

        float span = Mathf.Max(1f, limit - deadzone);
        float sliceWidth = span / optionCount;
        int step = Mathf.Clamp(Mathf.FloorToInt((tilt - deadzone) / sliceWidth) + 1, 1, optionCount);
        return new AngularSliceEvaluation
        {
            AngleDegrees = tilt,
            IsCenterKeep = false,
            StepOffset = step
        };
    }

    /// <summary>
    /// Computes the center tilt angle (in degrees away from straight-out, [deadzone..maxTilt]) for a 1-based cone step.
    /// </summary>
    public static float ConeSliceCenterTilt(int step, int optionCount, float centerDeadzoneDegrees = 20f)
    {
        return ConeSliceCenterTiltWithLimit(step, optionCount, centerDeadzoneDegrees, 90f);
    }

    public static float ConeSliceCenterTiltWithLimit(int step, int optionCount, float centerDeadzoneDegrees, float maxTiltAngle)
    {
        if (step <= 0 || optionCount <= 0) return 0f;
        float limit = Mathf.Clamp(maxTiltAngle, 15f, 90f);
        float deadzone = Mathf.Clamp(centerDeadzoneDegrees, 2f, Mathf.Max(2f, limit - 2f));
        float sliceWidth = Mathf.Max(1f, limit - deadzone) / optionCount;
        return deadzone + (Mathf.Clamp(step, 1, optionCount) - 0.5f) * sliceWidth;
    }

    /// <summary>
    /// Converts a [0, 180] angle on an axis plane (axisDir, outwardDir) to a unit 3D direction vector.
    /// 0° -> -axisDir, 90° -> +outwardDir, 180° -> +axisDir.
    /// </summary>
    public static Vector3 DirectionFromAxisAngle(float angleDegrees, Vector3 axisDir, Vector3 outwardDir)
    {
        float rad = Mathf.Clamp(angleDegrees, 0f, 180f) * Mathf.Deg2Rad;
        return (-Mathf.Cos(rad) * axisDir + Mathf.Sin(rad) * outwardDir).normalized;
    }

    /// <summary>
    /// Default maximum pull span (in meters past deadzone) for a discrete D-string so even
    /// large category lists remain comfortably reachable in one arm pull.
    /// </summary>
    public const float DefaultMaxDiscretePullSpan = 0.60f;

    /// <summary>
    /// Computes the per-option discrete step size for a D-string: preserves defaultStep for small
    /// lists and scales smoothly down when optionCount * defaultStep exceeds maxPullSpan.
    /// </summary>
    public static float ComputeDiscreteStepSize(int optionCount, float defaultStep, float maxPullSpan = DefaultMaxDiscretePullSpan)
    {
        if (optionCount <= 0) return Mathf.Max(0.004f, defaultStep);
        float span = Mathf.Max(0.05f, maxPullSpan);
        return Mathf.Max(0.004f, Mathf.Min(defaultStep, span / optionCount));
    }

    /// <summary>
    /// Slice counts for the Pin DDC vertical Finish Y-arc:
    /// Step 0 (center keep) -> Original (0), Step -1 (down) -> Matte (1),
    /// Step +1 (up 1) -> Gloss (2), Step +2 (up 2) -> Metal (3).
    /// </summary>
    public const int FinishArcDownCount = 1;
    public const int FinishArcUpCount = 2;

    /// <summary>
    /// Maps a signed discrete step offset on the vertical Finish Y-arc to a NetworkFurnitureCustomizer Finish index.
    /// </summary>
    public static int ResolveFinishFromYStep(int stepOffset)
    {
        switch (stepOffset)
        {
            case -1: return 1; // Matte
            case 1: return 2;  // Gloss
            case 2: return 3;  // Metal
            default: return 0; // Original (center keep)
        }
    }

    /// <summary>
    /// Computes the world-space spawn position and rotation for the VR customization card around the player's head.
    /// <paramref name="yawAngleOffsetDegrees"/> orbits the card horizontally around the head relative to
    /// <paramref name="flatForward"/> (+45° = 45° to the right, -45° = 45° to the left) while keeping the
    /// card's front face (-Z) oriented back toward the player.
    /// </summary>
    public static Pose ComputeCardSpawnPose(
        Vector3 headPos,
        Vector3 flatForward,
        float forwardDistance,
        float heightBelowHead,
        float yawAngleOffsetDegrees,
        float pitchAngleOffsetDegrees,
        bool useFixedPitch,
        float fixedPitchAngleDegrees)
    {
        Vector3 baseDir = Vector3.ProjectOnPlane(flatForward, Vector3.up);
        if (baseDir.sqrMagnitude < 0.0001f) baseDir = Vector3.forward;
        baseDir.Normalize();

        Vector3 spawnDir = Mathf.Abs(yawAngleOffsetDegrees) > 0.001f
            ? (Quaternion.AngleAxis(yawAngleOffsetDegrees, Vector3.up) * baseDir).normalized
            : baseDir;

        Vector3 cardPos = headPos + spawnDir * forwardDistance + Vector3.down * heightBelowHead;

        Quaternion flatYaw = Quaternion.LookRotation(spawnDir, Vector3.up);
        Quaternion cardRot;
        if (useFixedPitch)
        {
            cardRot = flatYaw * Quaternion.Euler(fixedPitchAngleDegrees, 0f, 0f);
        }
        else
        {
            Vector3 headToCard = cardPos - headPos;
            Quaternion baseRot = headToCard.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(headToCard.normalized, Vector3.up)
                : flatYaw;
            cardRot = Mathf.Abs(pitchAngleOffsetDegrees) > 0.001f
                ? baseRot * Quaternion.Euler(pitchAngleOffsetDegrees, 0f, 0f)
                : baseRot;
        }

        return new Pose(cardPos, cardRot);
    }
}
