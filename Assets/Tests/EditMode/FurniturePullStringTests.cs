using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class FurniturePullStringTests
{
    private static Type FindType(string name)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(name);
            if (type != null) return type;
        }
        throw new Exception("Missing type " + name);
    }

    private static object EvaluatePull(
        Vector3 anchor, Vector3 outward, Vector3 handle,
        float deadzone = 0.08f, float step = 0.085f, int options = 4, float invalidThreshold = 0.025f)
    {
        var evaluator = FindType("PullStringEvaluator");
        var method = evaluator.GetMethod("EvaluateDiscretePull", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(method);
        return method.Invoke(null, new object[] { anchor, outward, handle, deadzone, step, options, invalidThreshold });
    }

    private static bool EvaluatePalmCancel(
        Quaternion initialRot, Quaternion currentRot, Vector3 handPos, Vector3 headPos,
        bool wasCancelling = false, float enterAngle = 105f, float exitAngle = 82f)
    {
        var evaluator = FindType("PullStringEvaluator");
        var method = evaluator.GetMethod("EvaluatePalmCancel", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(method);
        return (bool)method.Invoke(null, new object[] { initialRot, currentRot, handPos, headPos, wasCancelling, enterAngle, exitAngle });
    }

    [Test]
    public void DiscretePullDeadzoneRegionsAndRetraction()
    {
        Vector3 anchor = Vector3.zero;
        Vector3 outward = Vector3.back; // Card front faces -Z toward player
        var evalType = FindType("PullEvaluation");
        var stateField = evalType.GetField("State");
        var activeField = evalType.GetField("ActiveRegion");
        var reachedField = evalType.GetField("ReachedRegionCount");

        // Short pull inside deadzone (< 0.08m): no selection, 0 markers visible
        object dead = EvaluatePull(anchor, outward, outward * 0.05f);
        Assert.AreEqual("Deadzone", stateField.GetValue(dead).ToString());
        Assert.AreEqual(-1, (int)activeField.GetValue(dead));
        Assert.AreEqual(0, (int)reachedField.GetValue(dead));

        // Region 0 (0.08 .. 0.165): Original
        object r0 = EvaluatePull(anchor, outward, outward * 0.10f);
        Assert.AreEqual("Selecting", stateField.GetValue(r0).ToString());
        Assert.AreEqual(0, (int)activeField.GetValue(r0));
        Assert.AreEqual(1, (int)reachedField.GetValue(r0));

        // Region 1 (0.165 .. 0.25): Matte
        object r1 = EvaluatePull(anchor, outward, outward * 0.18f);
        Assert.AreEqual("Selecting", stateField.GetValue(r1).ToString());
        Assert.AreEqual(1, (int)activeField.GetValue(r1));
        Assert.AreEqual(2, (int)reachedField.GetValue(r1));

        // Region 2 (0.25 .. 0.335): Gloss
        object r2 = EvaluatePull(anchor, outward, outward * 0.27f);
        Assert.AreEqual(2, (int)activeField.GetValue(r2));
        Assert.AreEqual(3, (int)reachedField.GetValue(r2));

        // Region 3 (0.335+): Metal, clamped to 4 regions even when pulled further
        object r3 = EvaluatePull(anchor, outward, outward * 0.55f);
        Assert.AreEqual(3, (int)activeField.GetValue(r3));
        Assert.AreEqual(4, (int)reachedField.GetValue(r3));

        // Retracting back to region 0 reduces visible region count back to 1
        object backToR0 = EvaluatePull(anchor, outward, outward * 0.11f);
        Assert.AreEqual(0, (int)activeField.GetValue(backToR0));
        Assert.AreEqual(1, (int)reachedField.GetValue(backToR0));
    }

    [Test]
    public void PushingForwardIntoCardIsInvalid()
    {
        Vector3 anchor = Vector3.zero;
        Vector3 outward = Vector3.back;
        var evalType = FindType("PullEvaluation");
        var stateField = evalType.GetField("State");
        var activeField = evalType.GetField("ActiveRegion");
        var reachedField = evalType.GetField("ReachedRegionCount");

        // Pushing +0.05m into the card (+Z, opposite of outward -Z) -> Invalid
        object pushed = EvaluatePull(anchor, outward, Vector3.forward * 0.05f);
        Assert.AreEqual("Invalid", stateField.GetValue(pushed).ToString());
        Assert.AreEqual(-1, (int)activeField.GetValue(pushed));
        Assert.AreEqual(0, (int)reachedField.GetValue(pushed));

        // Pushing diagonally into/behind the card plane -> still Invalid
        object pushedDiag = EvaluatePull(anchor, outward, new Vector3(0.20f, 0f, 0.06f));
        Assert.AreEqual("Invalid", stateField.GetValue(pushedDiag).ToString());
    }

    [Test]
    public void PalmCancelTriggersOnSupinationAndIgnoresNormalHold()
    {
        Vector3 headPos = new Vector3(0f, 1.6f, 0f);
        Vector3 handPos = new Vector3(0.15f, 1.25f, 0.35f);
        Quaternion initial = Quaternion.identity; // Holding right controller naturally forward (+Z), thumb up (+Y), palm left (-X)

        // Natural hold: not cancelling
        Assert.IsFalse(EvaluatePalmCancel(initial, initial, handPos, headPos, false));

        // Moving hand off to the right without twisting wrist: still not cancelling
        Assert.IsFalse(EvaluatePalmCancel(initial, initial, new Vector3(0.55f, 1.25f, 0.35f), headPos, false));

        // Slight wrist roll (45° supination): still not cancelling
        Quaternion slightTwist = Quaternion.AngleAxis(-45f, Vector3.forward);
        Assert.IsFalse(EvaluatePalmCancel(initial, slightTwist, handPos, headPos, false));

        // Rotating right wrist ~110° supination ("seeing the palm"): arms cancel!
        Quaternion palmVisible = Quaternion.AngleAxis(-110f, Vector3.forward);
        Assert.IsTrue(EvaluatePalmCancel(initial, palmVisible, handPos, headPos, false));

        // Rotating back toward natural hold (20°): clears cancel!
        Quaternion returned = Quaternion.AngleAxis(-20f, Vector3.forward);
        Assert.IsFalse(EvaluatePalmCancel(initial, returned, handPos, headPos, true));
    }

    [Test]
    public void ContinuousPullMapsRangeClampsBoundsAndSnaps()
    {
        var evaluator = FindType("PullStringEvaluator");
        var evalMethod = evaluator.GetMethod("EvaluateContinuousPull", BindingFlags.Public | BindingFlags.Static);
        var toDistMethod = evaluator.GetMethod("ValueToDistance", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(evalMethod);
        Assert.IsNotNull(toDistMethod);

        var evalType = FindType("ContinuousPullEvaluation");
        var valField = evalType.GetField("Value");
        var boundField = evalType.GetField("BoundState");
        var clampDistField = evalType.GetField("ClampedDistance");
        var snapField = evalType.GetField("SnappedHandlePosition");

        Vector3 anchor = Vector3.zero;
        Vector3 outward = Vector3.back;
        float minDist = 0.10f, maxDist = 1.05f, minVal = 0.5f, maxVal = 2.0f;

        // Round-trip: ValueToDistance(1.0x) -> EvaluateContinuousPull -> 1.0x InRange
        float dist1x = (float)toDistMethod.Invoke(null, new object[] { 1.0f, minDist, maxDist, minVal, maxVal });
        Assert.AreEqual(0.4167f, dist1x, 0.005f);
        object at1x = evalMethod.Invoke(null, new object[] { anchor, outward, outward * dist1x, minDist, maxDist, minVal, maxVal });
        Assert.AreEqual(1.0f, (float)valField.GetValue(at1x), 0.001f);
        Assert.AreEqual("InRange", boundField.GetValue(at1x).ToString());

        // Round-trip: ValueToDistance(1.5x) -> EvaluateContinuousPull -> 1.5x InRange
        float dist15x = (float)toDistMethod.Invoke(null, new object[] { 1.5f, minDist, maxDist, minVal, maxVal });
        object at15x = evalMethod.Invoke(null, new object[] { anchor, outward, outward * dist15x, minDist, maxDist, minVal, maxVal });
        Assert.AreEqual(1.5f, (float)valField.GetValue(at15x), 0.001f);
        Assert.AreEqual("InRange", boundField.GetValue(at15x).ToString());

        // Exceeding Max (> 1.05m): clamps to 2.0x, AboveMax, snaps to maxDist
        object overMax = evalMethod.Invoke(null, new object[] { anchor, outward, outward * 1.45f, minDist, maxDist, minVal, maxVal });
        Assert.AreEqual(2.0f, (float)valField.GetValue(overMax), 0.001f);
        Assert.AreEqual("AboveMax", boundField.GetValue(overMax).ToString());
        Assert.AreEqual(maxDist, (float)clampDistField.GetValue(overMax), 0.001f);
        Assert.AreEqual(maxDist, Vector3.Distance(anchor, (Vector3)snapField.GetValue(overMax)), 0.001f);

        // Below Min (< 0.10m): clamps to 0.5x, BelowMin, snaps to minDist
        object underMin = evalMethod.Invoke(null, new object[] { anchor, outward, outward * 0.04f, minDist, maxDist, minVal, maxVal });
        Assert.AreEqual(0.5f, (float)valField.GetValue(underMin), 0.001f);
        Assert.AreEqual("BelowMin", boundField.GetValue(underMin).ToString());
        Assert.AreEqual(minDist, (float)clampDistField.GetValue(underMin), 0.001f);
        Assert.AreEqual(minDist, Vector3.Distance(anchor, (Vector3)snapField.GetValue(underMin)), 0.001f);

        // Pushing past/behind card plane: clamps to 0.5x, BelowMin, snaps to minDist on outward side
        object behindCard = evalMethod.Invoke(null, new object[] { anchor, outward, Vector3.forward * 0.12f, minDist, maxDist, minVal, maxVal });
        Assert.AreEqual(0.5f, (float)valField.GetValue(behindCard), 0.001f);
        Assert.AreEqual("BelowMin", boundField.GetValue(behindCard).ToString());
        Assert.AreEqual(outward * minDist, (Vector3)snapField.GetValue(behindCard));
    }

    [Test]
    public void TripleDiscreteEvaluatesAllThreeAxesAndRotationIntervals()
    {
        var evaluator = FindType("PullStringEvaluator");
        var tripleMethod = evaluator.GetMethod("EvaluateTripleDiscretePull", BindingFlags.Public | BindingFlags.Static);
        var dirMethod = evaluator.GetMethod("DirectionFromAxisAngle", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(tripleMethod);
        Assert.IsNotNull(dirMethod);

        var tripleType = FindType("TripleDiscreteEvaluation");
        var lengthField = tripleType.GetField("Length");
        var xField = tripleType.GetField("HorizontalX");
        var yField = tripleType.GetField("VerticalY");
        var rotField = tripleType.GetField("SnapRotationDegrees");

        var pullEvalType = FindType("PullEvaluation");
        var stateField = pullEvalType.GetField("State");
        var activeField = pullEvalType.GetField("ActiveRegion");

        var angType = FindType("AngularSliceEvaluation");
        var angleField = angType.GetField("AngleDegrees");
        var centerField = angType.GetField("IsCenterKeep");
        var stepField = angType.GetField("StepOffset");

        Vector3 anchor = Vector3.zero;
        Vector3 right = Vector3.right;
        Vector3 up = Vector3.up;
        Vector3 outward = Vector3.back;

        // 1. Inside length deadzone -> neutral angles and 0° rotation
        object dead = tripleMethod.Invoke(null, new object[] { anchor, right, up, outward, outward * 0.04f + right * 0.04f, 0.08f, 0.085f, 4, 4, 4, 24f, 0.025f });
        Assert.AreEqual("Deadzone", stateField.GetValue(lengthField.GetValue(dead)).ToString());
        Assert.AreEqual(0f, (float)rotField.GetValue(dead), 0.001f);

        // 2. Pulled straight out into region 1 (Matte), within generous 90° center band -> Keep model & 0° rot
        object straight = tripleMethod.Invoke(null, new object[] { anchor, right, up, outward, outward * 0.20f + right * 0.03f, 0.08f, 0.085f, 4, 4, 4, 24f, 0.025f });
        Assert.AreEqual(1, (int)activeField.GetValue(lengthField.GetValue(straight)));
        Assert.IsTrue((bool)centerField.GetValue(xField.GetValue(straight)));
        Assert.IsTrue((bool)centerField.GetValue(yField.GetValue(straight)));
        Assert.AreEqual(0f, (float)rotField.GetValue(straight), 0.001f);

        // 3. Multi-axis pull: pulled far right (angleX ~ 155°, step +3) and down (angleY ~ 40°, step -2 -> L 90°)
        Vector3 dirRight = (Vector3)dirMethod.Invoke(null, new object[] { 155f, right, outward });
        Vector3 dirDown = (Vector3)dirMethod.Invoke(null, new object[] { 40f, up, outward });
        Vector3 combinedHandle = new Vector3(dirRight.x, dirDown.y, outward.z * 0.55f).normalized * 0.28f;
        object multi = tripleMethod.Invoke(null, new object[] { anchor, right, up, outward, combinedHandle, 0.08f, 0.085f, 4, 4, 4, 24f, 0.025f });
        Assert.AreEqual("Selecting", stateField.GetValue(lengthField.GetValue(multi)).ToString());
        Assert.Greater((int)stepField.GetValue(xField.GetValue(multi)), 0);
        Assert.Less((float)rotField.GetValue(multi), 0f); // 0..90° rotates left (negative Y)

        // 4. Steep upward pull (angleY near 175°) -> rotate right +180°
        Vector3 upHandle = ((Vector3)dirMethod.Invoke(null, new object[] { 175f, up, outward })) * 0.20f;
        object rotRight180 = tripleMethod.Invoke(null, new object[] { anchor, right, up, outward, upHandle, 0.08f, 0.085f, 4, 4, 4, 24f, 0.025f });
        Assert.AreEqual(180f, (float)rotField.GetValue(rotRight180), 0.001f);
        Assert.AreEqual(175f, (float)angleField.GetValue(yField.GetValue(rotRight180)), 0.5f);

        // 5. Steep downward pull (angleY near 5°) -> rotate left -180°
        Vector3 downHandle = ((Vector3)dirMethod.Invoke(null, new object[] { 5f, up, outward })) * 0.20f;
        object rotLeft180 = tripleMethod.Invoke(null, new object[] { anchor, right, up, outward, downHandle, 0.08f, 0.085f, 4, 4, 4, 24f, 0.025f });
        Assert.AreEqual(-180f, (float)rotField.GetValue(rotLeft180), 0.001f);
        Assert.AreEqual(5f, (float)angleField.GetValue(yField.GetValue(rotLeft180)), 0.5f);
    }

    [Test]
    public void ContinuousAngleAndMultiTearCardMeshesAreValid()
    {
        var evaluator = FindType("PullStringEvaluator");
        var contAngMethod = evaluator.GetMethod("EvaluateContinuousAxisAngle", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(contAngMethod);

        var angType = FindType("ContinuousAngleEvaluation");
        var valField = angType.GetField("Value");
        var keepField = angType.GetField("IsCenterKeep");

        // Straight out (90°) -> keep center (0°)
        object center = contAngMethod.Invoke(null, new object[] { 0f, 1f, -180f, 180f, 14f });
        Assert.IsTrue((bool)keepField.GetValue(center));
        Assert.AreEqual(0f, (float)valField.GetValue(center), 0.001f);

        // Full left (0°) -> -180°
        object fullLeft = contAngMethod.Invoke(null, new object[] { -1f, 0f, -180f, 180f, 14f });
        Assert.IsFalse((bool)keepField.GetValue(fullLeft));
        Assert.AreEqual(-180f, (float)valField.GetValue(fullLeft), 0.5f);

        // Full right (180°) -> +180°
        object fullRight = contAngMethod.Invoke(null, new object[] { 1f, 0f, -180f, 180f, 14f });
        Assert.IsFalse((bool)keepField.GetValue(fullRight));
        Assert.AreEqual(180f, (float)valField.GetValue(fullRight), 0.5f);

        // DualCardMesh & PlusCardMesh geometry checks
        var meshesType = FindType("FurnitureHandleMeshes");
        var dual = (Mesh)meshesType.GetMethod("CreateBusinessCardMesh").Invoke(null, new object[] { 0.42f, 0.16f, 0.010f, 0.003f, 0.016f, 6 });
        var plus = (Mesh)meshesType.GetMethod("CreatePlusCardMesh").Invoke(null, new object[] { 0.38f, 0.34f, 0.156f, 0.148f, 0.010f });
        try
        {
            Assert.AreEqual(0.42f, dual.bounds.size.x, 0.001f);
            Assert.AreEqual(0.16f, dual.bounds.size.y, 0.001f);

            Assert.Greater(plus.vertexCount, 60);
            Assert.Greater(plus.triangles.Length, 100);
            Assert.AreEqual(0.38f, plus.bounds.size.x, 0.001f);
            Assert.AreEqual(0.34f, plus.bounds.size.y, 0.001f);
            Assert.AreEqual(0.010f, plus.bounds.size.z, 0.001f);
            foreach (var n in plus.normals)
            {
                Assert.IsFalse(float.IsNaN(n.x) || float.IsNaN(n.y) || float.IsNaN(n.z));
                Assert.Greater(n.sqrMagnitude, 0.9f);
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(dual);
            UnityEngine.Object.DestroyImmediate(plus);
        }
    }

    [Test]
    public void HslToRgbAndDirectContinuousAngleMapColorAxes()
    {
        var evaluator = FindType("PullStringEvaluator");
        var hslMethod = evaluator.GetMethod("HslToRgb", BindingFlags.Public | BindingFlags.Static);
        var directMethod = evaluator.GetMethod("EvaluateContinuousAxisAngleDirect", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(hslMethod);
        Assert.IsNotNull(directMethod);

        var angType = FindType("ContinuousAngleEvaluation");
        var valField = angType.GetField("Value");

        // Primary colors at L = 0.5, S = 1.0
        Color red = (Color)hslMethod.Invoke(null, new object[] { 0f, 1f, 0.5f });
        Color green = (Color)hslMethod.Invoke(null, new object[] { 120f, 1f, 0.5f });
        Color blue = (Color)hslMethod.Invoke(null, new object[] { 240f, 1f, 0.5f });
        Color black = (Color)hslMethod.Invoke(null, new object[] { 180f, 1f, 0f });
        Color white = (Color)hslMethod.Invoke(null, new object[] { 180f, 1f, 1f });
        Color gray = (Color)hslMethod.Invoke(null, new object[] { 90f, 0f, 0.5f });

        Assert.AreEqual(1f, red.r, 0.01f); Assert.AreEqual(0f, red.g, 0.01f); Assert.AreEqual(0f, red.b, 0.01f);
        Assert.AreEqual(0f, green.r, 0.01f); Assert.AreEqual(1f, green.g, 0.01f); Assert.AreEqual(0f, green.b, 0.01f);
        Assert.AreEqual(0f, blue.r, 0.01f); Assert.AreEqual(0f, blue.g, 0.01f); Assert.AreEqual(1f, blue.b, 0.01f);
        Assert.AreEqual(Color.black, black);
        Assert.AreEqual(Color.white, white);
        Assert.AreEqual(0.5f, gray.r, 0.01f); Assert.AreEqual(0.5f, gray.g, 0.01f); Assert.AreEqual(0.5f, gray.b, 0.01f);

        // Direct angle: 0° -> min, 90° -> mid, 180° -> max
        object hueMid = directMethod.Invoke(null, new object[] { 0f, 1f, 0f, 360f });
        object lumLow = directMethod.Invoke(null, new object[] { -1f, 0f, 0f, 1f });
        object lumMid = directMethod.Invoke(null, new object[] { 0f, 1f, 0f, 1f });
        object lumHigh = directMethod.Invoke(null, new object[] { 1f, 0f, 0f, 1f });
        Assert.AreEqual(180f, (float)valField.GetValue(hueMid), 0.5f);
        Assert.AreEqual(0f, (float)valField.GetValue(lumLow), 0.01f);
        Assert.AreEqual(0.5f, (float)valField.GetValue(lumMid), 0.01f);
        Assert.AreEqual(1f, (float)valField.GetValue(lumHigh), 0.01f);
    }

    [Test]
    public void ConeAngleEvaluatesSymmetricallyRegardlessOfDirection()
    {
        var evaluator = FindType("PullStringEvaluator");
        var coneMethod = evaluator.GetMethod("EvaluateConeAngle", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(coneMethod);

        var angType = FindType("AngularSliceEvaluation");
        var angleField = angType.GetField("AngleDegrees");
        var keepField = angType.GetField("IsCenterKeep");
        var stepField = angType.GetField("StepOffset");

        Vector3 outward = Vector3.back;

        // Straight out and small tilt inside 20° deadzone -> Keep (step 0)
        object straight = coneMethod.Invoke(null, new object[] { outward, outward, 5, 20f });
        Assert.IsTrue((bool)keepField.GetValue(straight));
        Assert.AreEqual(0, (int)stepField.GetValue(straight));

        // 45° tilt in ALL 4 directions (left, right, up, down) must yield the exact same angle & step!
        Vector3 tiltLeft = (outward + Vector3.left).normalized;
        Vector3 tiltRight = (outward + Vector3.right).normalized;
        Vector3 tiltUp = (outward + Vector3.up).normalized;
        Vector3 tiltDown = (outward + Vector3.down).normalized;

        object l = coneMethod.Invoke(null, new object[] { outward, tiltLeft, 5, 20f });
        object r = coneMethod.Invoke(null, new object[] { outward, tiltRight, 5, 20f });
        object u = coneMethod.Invoke(null, new object[] { outward, tiltUp, 5, 20f });
        object d = coneMethod.Invoke(null, new object[] { outward, tiltDown, 5, 20f });

        int expectedStep = (int)stepField.GetValue(l);
        Assert.Greater(expectedStep, 0);
        Assert.AreEqual(45f, (float)angleField.GetValue(l), 0.5f);
        Assert.AreEqual(expectedStep, (int)stepField.GetValue(r));
        Assert.AreEqual(expectedStep, (int)stepField.GetValue(u));
        Assert.AreEqual(expectedStep, (int)stepField.GetValue(d));

        // 90° perpendicular tilt -> final option (step 5)
        object steep = coneMethod.Invoke(null, new object[] { outward, Vector3.right, 5, 20f });
        Assert.AreEqual(5, (int)stepField.GetValue(steep));
        Assert.AreEqual(90f, (float)angleField.GetValue(steep), 0.5f);
    }

    [Test]
    public void ProceduralMeshesHaveValidGeometryAndProportions()
    {
        var meshesType = FindType("FurnitureHandleMeshes");

        var card = (Mesh)meshesType.GetMethod("CreateBusinessCardMesh").Invoke(null, new object[] { 0.28f, 0.16f, 0.010f, 0.003f, 0.016f, 6 });
        var drop = (Mesh)meshesType.GetMethod("CreateTeardropMesh").Invoke(null, new object[] { 0.085f, 0.028f, 24, 20 });
        var sphere = (Mesh)meshesType.GetMethod("CreateSphereMesh").Invoke(null, new object[] { 0.009f, 14, 10 });
        var pad = (Mesh)meshesType.GetMethod("CreateAnchorPadMesh").Invoke(null, new object[] { 0.022f, 0.003f, 20 });
        try
        {
            // Business card proportions (~1.75:1 width:height, thin along Z)
            Assert.Greater(card.vertexCount, 20);
            Assert.Greater(card.triangles.Length, 30);
            Assert.AreEqual(0.28f, card.bounds.size.x, 0.001f);
            Assert.AreEqual(0.16f, card.bounds.size.y, 0.001f);
            Assert.AreEqual(0.010f, card.bounds.size.z, 0.001f);
            Assert.AreEqual(1.75f, card.bounds.size.x / card.bounds.size.y, 0.02f);

            // Teardrop has pointed tip at z = 0 and rounded bulb extending to z = 0.085
            Assert.Greater(drop.vertexCount, 100);
            Assert.Greater(drop.triangles.Length, 200);
            Assert.AreEqual(0f, drop.bounds.min.z, 0.001f);
            Assert.AreEqual(0.085f, drop.bounds.max.z, 0.001f);
            Assert.Greater(drop.bounds.size.z, drop.bounds.size.x);
            foreach (var n in drop.normals)
            {
                Assert.IsFalse(float.IsNaN(n.x) || float.IsNaN(n.y) || float.IsNaN(n.z));
                Assert.Greater(n.sqrMagnitude, 0.5f);
            }

            // Separator sphere and anchor pad are valid non-empty meshes
            Assert.Greater(sphere.vertexCount, 20);
            Assert.Greater(sphere.triangles.Length, 30);
            Assert.Greater(pad.vertexCount, 20);
            Assert.Greater(pad.triangles.Length, 30);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(card);
            UnityEngine.Object.DestroyImmediate(drop);
            UnityEngine.Object.DestroyImmediate(sphere);
            UnityEngine.Object.DestroyImmediate(pad);
        }
    }

    [Test]
    public void PinDDCFinishYAxisMapsAllFourFinishes()
    {
        var evaluator = FindType("PullStringEvaluator");
        var evalAngle = evaluator.GetMethod("EvaluateAxisAngle", BindingFlags.Public | BindingFlags.Static);
        var resolveFinish = evaluator.GetMethod("ResolveFinishFromYStep", BindingFlags.Public | BindingFlags.Static);
        var dirMethod = evaluator.GetMethod("DirectionFromAxisAngle", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(evalAngle);
        Assert.IsNotNull(resolveFinish);

        int downCount = (int)evaluator.GetField("FinishArcDownCount", BindingFlags.Public | BindingFlags.Static).GetRawConstantValue();
        int upCount = (int)evaluator.GetField("FinishArcUpCount", BindingFlags.Public | BindingFlags.Static).GetRawConstantValue();
        var stepField = FindType("AngularSliceEvaluation").GetField("StepOffset");

        int EvalFinishAtAngle(float angleDeg)
        {
            Vector3 d = (Vector3)dirMethod.Invoke(null, new object[] { angleDeg, Vector3.up, Vector3.back });
            object res = evalAngle.Invoke(null, new object[] { Vector3.Dot(d, Vector3.up), Vector3.Dot(d, Vector3.back), downCount, upCount, 24f });
            return (int)resolveFinish.Invoke(null, new object[] { (int)stepField.GetValue(res) });
        }

        // Straight out (90°) -> Original (0)
        Assert.AreEqual(0, EvalFinishAtAngle(90f));
        // Downward (< 66°) -> Matte (1)
        Assert.AreEqual(1, EvalFinishAtAngle(30f));
        // Upper slice 1 (114°..147°) -> Gloss (2)
        Assert.AreEqual(2, EvalFinishAtAngle(130f));
        // Upper slice 2 (147°..180°) -> Metal (3)
        Assert.AreEqual(3, EvalFinishAtAngle(170f));
    }

    [Test]
    public void PinRecordSanitizeNoteAndPrefabChecks()
    {
        var pinsType = FindType("SharedScenePins");
        var sanitize = pinsType.GetMethod("TrySanitizePinNote", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(sanitize);

        // Empty note is allowed
        object[] emptyArgs = { "   ", null, null };
        Assert.IsTrue((bool)sanitize.Invoke(null, emptyArgs));
        Assert.AreEqual(string.Empty, (string)emptyArgs[1]);

        // Control chars are replaced and trimmed
        object[] cleanArgs = { "  Pick\ta\nchair  ", null, null };
        Assert.IsTrue((bool)sanitize.Invoke(null, cleanArgs));
        Assert.AreEqual("Pick a chair", (string)cleanArgs[1]);

        // Over 120 chars rejected
        object[] longArgs = { new string('x', 121), null, null };
        Assert.IsFalse((bool)sanitize.Invoke(null, longArgs));

        // PinRecord prefab helpers and equality
        var recordType = pinsType.GetNestedType("PinRecord", BindingFlags.Public);
        Assert.IsNotNull(recordType);
        object recA = Activator.CreateInstance(recordType);
        object recB = Activator.CreateInstance(recordType);
        Assert.IsFalse((bool)recordType.GetProperty("HasPrefabs").GetValue(recA));
        Assert.IsTrue((bool)recordType.GetMethod("Equals", new[] { recordType }).Invoke(recA, new[] { recB }));

        // Ring beacon mesh geometry validity
        var pinTargetType = FindType("ScenePinTarget");
        var ringMesh = (Mesh)pinTargetType.GetMethod("CreateRingMesh", BindingFlags.Public | BindingFlags.Static)
            .Invoke(null, new object[] { 0.24f, 0.32f, 0.008f, 36 });
        try
        {
            Assert.Greater(ringMesh.vertexCount, 100);
            Assert.Greater(ringMesh.triangles.Length, 200);
            Assert.AreEqual(0.64f, ringMesh.bounds.size.x, 0.02f);
            Assert.AreEqual(0.64f, ringMesh.bounds.size.z, 0.02f);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(ringMesh);
        }
    }

    [Test]
    public void PinFurniturePoseGroundsUprightAndIgnoresPinCollider()
    {
        var pinsType = FindType("SharedScenePins");
        var entryType = FindType("FurnitureCatalog+Entry");
        var pinTargetType = FindType("ScenePinTarget");
        Assert.IsNotNull(entryType);

        // Create a catalog entry representing a 1x1x1m box centered at y=0.5m
        var entry = Activator.CreateInstance(entryType, new object[]
        {
            "chair_01", "Chair 01", "Chairs", null, null, null,
            new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(0.8f, 1.0f, 0.8f)),
            Vector3.one
        });

        var computePose = pinsType.GetMethod("ComputeFurniturePose", BindingFlags.Public | BindingFlags.Static);
        var isClear = pinsType.GetMethod("IsFurniturePoseClear", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(computePose);
        Assert.IsNotNull(isClear);

        Vector3 pinPos = new Vector3(120f, 0f, 120f);
        object[] poseArgs = { entry, pinPos, Vector3.up, 45f, Vector3.zero, Quaternion.identity };
        computePose.Invoke(null, poseArgs);
        Vector3 outPos = (Vector3)poseArgs[4];
        Quaternion outRot = (Quaternion)poseArgs[5];

        Assert.AreEqual(120f, outPos.x, 0.001f);
        Assert.AreEqual(0.03f, outPos.y, 0.001f);
        Assert.AreEqual(120f, outPos.z, 0.001f);
        Assert.AreEqual(45f, outRot.eulerAngles.y, 0.1f);

        // Place a ScenePinTarget collider right at pinPos -> IsFurniturePoseClear must ignore it
        var pinGo = new GameObject("TestPinBeacon");
        GameObject blocker = null;
        try
        {
            pinGo.transform.position = pinPos;
            pinGo.AddComponent(pinTargetType);
            var cap = pinGo.AddComponent<CapsuleCollider>();
            cap.radius = 0.22f;
            cap.height = 0.48f;
            cap.center = new Vector3(0f, 0.22f, 0f);
            Physics.SyncTransforms();

            var overlaps = new Collider[32];
            bool clearWithPinOnly = (bool)isClear.Invoke(null, new object[] { entry, outPos, outRot, overlaps, null });
            Assert.IsTrue(clearWithPinOnly);

            // Add a real solid obstacle right inside the footprint -> must be blocked
            blocker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            blocker.transform.position = pinPos + new Vector3(0f, 0.5f, 0f);
            Physics.SyncTransforms();

            bool clearWithBlocker = (bool)isClear.Invoke(null, new object[] { entry, outPos, outRot, overlaps, null });
            Assert.IsFalse(clearWithBlocker);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(pinGo);
            if (blocker != null) UnityEngine.Object.DestroyImmediate(blocker);
        }
    }

    [Test]
    public void DiscreteStepSizeScalesDownWithinMaxPullSpan()
    {
        var evaluator = FindType("PullStringEvaluator");
        var computeStep = evaluator.GetMethod("ComputeDiscreteStepSize", BindingFlags.Public | BindingFlags.Static);
        var evalPull = evaluator.GetMethod("EvaluateDiscretePull", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(computeStep);

        var evalType = FindType("PullEvaluation");
        var activeField = evalType.GetField("ActiveRegion");

        // Small option counts keep default 0.085m step
        float step4 = (float)computeStep.Invoke(null, new object[] { 4, 0.085f, 0.60f });
        Assert.AreEqual(0.085f, step4, 0.0001f);

        // 10 items (None + 9 categories) scales down to 0.06m so total span == 0.60m
        float step10 = (float)computeStep.Invoke(null, new object[] { 10, 0.085f, 0.60f });
        Assert.AreEqual(0.06f, step10, 0.0001f);

        // 52 items (Kitchen) scales down so all 52 options fit inside 0.60m past deadzone
        float step52 = (float)computeStep.Invoke(null, new object[] { 52, 0.085f, 0.60f });
        Assert.LessOrEqual(step52 * 52, 0.601f);
        Assert.Greater(step52, 0.005f);

        // Pulling to deadzone + 0.60m reaches the final region (51) cleanly
        object lastEval = evalPull.Invoke(null, new object[]
        {
            Vector3.zero, Vector3.back, Vector3.back * (0.08f + 0.60f), 0.08f, step52, 52, 0.025f
        });
        Assert.AreEqual(51, (int)activeField.GetValue(lastEval));
    }

    [Test]
    public void PinRecordCategoryResolutionSupportsAllCategoryItems()
    {
        var pinsType = FindType("SharedScenePins");
        var recordType = pinsType.GetNestedType("PinRecord", BindingFlags.Public);
        var catalogType = FindType("FurnitureCatalog");
        var entryType = FindType("FurnitureCatalog+Entry");

        var catalog = ScriptableObject.CreateInstance(catalogType);
        try
        {
            var entryListType = typeof(System.Collections.Generic.List<>).MakeGenericType(entryType);
            var entries = (System.Collections.IList)Activator.CreateInstance(entryListType);
            entries.Add(Activator.CreateInstance(entryType, new object[] { "c1", "Chair 1", "Chairs", null, null, null, new Bounds(Vector3.zero, Vector3.one), Vector3.one }));
            entries.Add(Activator.CreateInstance(entryType, new object[] { "c2", "Chair 2", "Chairs", null, null, null, new Bounds(Vector3.zero, Vector3.one), Vector3.one }));
            entries.Add(Activator.CreateInstance(entryType, new object[] { "t1", "Table 1", "Tables", null, null, null, new Bounds(Vector3.zero, Vector3.one), Vector3.one }));
            catalogType.GetMethod("Configure").Invoke(catalog, new object[] { entries, "v1" });

            // CollectCatalogCategories yields sorted unique categories
            var cats = new System.Collections.Generic.List<string>();
            pinsType.GetMethod("CollectCatalogCategories", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { catalog, cats });
            Assert.AreEqual(2, cats.Count);
            Assert.AreEqual("Chairs", cats[0]);
            Assert.AreEqual("Tables", cats[1]);

            // Empty pin -> HasPrefabs = false, count = 0
            object rec = Activator.CreateInstance(recordType);
            var getCount = pinsType.GetMethod("GetPinPrefabCount", BindingFlags.Public | BindingFlags.Static);
            var allows = pinsType.GetMethod("PinAllowsPrefab", BindingFlags.Public | BindingFlags.Static);
            Assert.IsFalse((bool)recordType.GetProperty("HasPrefabs").GetValue(rec));
            Assert.AreEqual(0, (int)getCount.Invoke(null, new object[] { rec, catalog }));

            // Assigning SelectedCategory = "Chairs" resolves all Chairs dynamically
            var fs64Type = FindType("Unity.Collections.FixedString64Bytes");
            recordType.GetField("SelectedCategory").SetValue(rec, Activator.CreateInstance(fs64Type, new object[] { "Chairs" }));
            Assert.IsTrue((bool)recordType.GetProperty("HasPrefabs").GetValue(rec));
            Assert.AreEqual(2, (int)getCount.Invoke(null, new object[] { rec, catalog }));
            Assert.IsTrue((bool)allows.Invoke(null, new object[] { rec, "c1", catalog }));
            Assert.IsTrue((bool)allows.Invoke(null, new object[] { rec, "c2", catalog }));
            Assert.IsFalse((bool)allows.Invoke(null, new object[] { rec, "t1", catalog }));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(catalog);
        }
    }

    [Test]
    public void AxisAngleLimitsClampAndScaleDiscreteAndContinuousRanges()
    {
        var evaluator = FindType("PullStringEvaluator");
        var discreteLimit = evaluator.GetMethod("EvaluateAxisAngleWithLimit", BindingFlags.Public | BindingFlags.Static);
        var sliceLimit = evaluator.GetMethod("SliceCenterAngleWithLimit", BindingFlags.Public | BindingFlags.Static);
        var contLimit = evaluator.GetMethod("EvaluateContinuousAxisAngleWithLimit", BindingFlags.Public | BindingFlags.Static);
        var directLimit = evaluator.GetMethod("EvaluateContinuousAxisAngleDirectWithLimit", BindingFlags.Public | BindingFlags.Static);
        var dirMethod = evaluator.GetMethod("DirectionFromAxisAngle", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(discreteLimit);
        Assert.IsNotNull(sliceLimit);
        Assert.IsNotNull(contLimit);
        Assert.IsNotNull(directLimit);

        var angType = FindType("AngularSliceEvaluation");
        var angStep = angType.GetField("StepOffset");
        var angDeg = angType.GetField("AngleDegrees");

        var contType = FindType("ContinuousAngleEvaluation");
        var contVal = contType.GetField("Value");
        var contDeg = contType.GetField("AngleDegrees");

        // With maxHalfAngle = 50° (active arc [40°, 140°]) and centerHalf = 20° ([70°, 110°]):
        // Pulling to 140° (+50° right) hits outermost right slice (+2 of 2) and clamps past 140°.
        Vector3 dir140 = (Vector3)dirMethod.Invoke(null, new object[] { 140f, Vector3.right, Vector3.back });
        object d140 = discreteLimit.Invoke(null, new object[] { Vector3.Dot(dir140, Vector3.right), Vector3.Dot(dir140, Vector3.back), 2, 2, 20f, 50f });
        Assert.AreEqual(2, (int)angStep.GetValue(d140));
        Assert.AreEqual(140f, (float)angDeg.GetValue(d140), 0.5f);

        Vector3 dir170 = (Vector3)dirMethod.Invoke(null, new object[] { 170f, Vector3.right, Vector3.back });
        object d170 = discreteLimit.Invoke(null, new object[] { Vector3.Dot(dir170, Vector3.right), Vector3.Dot(dir170, Vector3.back), 2, 2, 20f, 50f });
        Assert.AreEqual(2, (int)angStep.GetValue(d170));
        Assert.AreEqual(140f, (float)angDeg.GetValue(d170), 0.5f);

        // Slice centers stay inside [40°, 140°]
        float leftOuterMid = (float)sliceLimit.Invoke(null, new object[] { -2, 2, 2, 20f, 50f });
        float rightOuterMid = (float)sliceLimit.Invoke(null, new object[] { 2, 2, 2, 20f, 50f });
        Assert.AreEqual(47.5f, leftOuterMid, 0.2f);
        Assert.AreEqual(132.5f, rightOuterMid, 0.2f);

        // Continuous rotation reaches full +180° at 150° when maxHalfAngle = 60° ([30°, 150°])
        Vector3 dir150 = (Vector3)dirMethod.Invoke(null, new object[] { 150f, Vector3.right, Vector3.back });
        object c150 = contLimit.Invoke(null, new object[] { Vector3.Dot(dir150, Vector3.right), Vector3.Dot(dir150, Vector3.back), -180f, 180f, 14f, 60f });
        Assert.AreEqual(180f, (float)contVal.GetValue(c150), 0.5f);
        Assert.AreEqual(150f, (float)contDeg.GetValue(c150), 0.5f);

        // Direct continuous (CCC Hue/Lum) reaches 0 at 30° and 360 at 150° when maxHalfAngle = 60°
        Vector3 dir30 = (Vector3)dirMethod.Invoke(null, new object[] { 30f, Vector3.right, Vector3.back });
        object h30 = directLimit.Invoke(null, new object[] { Vector3.Dot(dir30, Vector3.right), Vector3.Dot(dir30, Vector3.back), 0f, 360f, 60f });
        object h150 = directLimit.Invoke(null, new object[] { Vector3.Dot(dir150, Vector3.right), Vector3.Dot(dir150, Vector3.back), 0f, 360f, 60f });
        Assert.AreEqual(0f, (float)contVal.GetValue(h30), 0.5f);
        Assert.AreEqual(360f, (float)contVal.GetValue(h150), 0.5f);
    }

    [Test]
    public void TripleDiscreteWithCustomLimitsEvaluatesAllThreeAxes()
    {
        var evaluator = FindType("PullStringEvaluator");
        var tripleWithLimits = evaluator.GetMethod("EvaluateTripleDiscretePullWithLimits", BindingFlags.Public | BindingFlags.Static);
        var dirMethod = evaluator.GetMethod("DirectionFromAxisAngle", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(tripleWithLimits);

        var tripleType = FindType("TripleDiscreteEvaluation");
        var lengthField = tripleType.GetField("Length");
        var xField = tripleType.GetField("HorizontalX");
        var yField = tripleType.GetField("VerticalY");
        var rotField = tripleType.GetField("SnapRotationDegrees");
        var activeField = FindType("PullEvaluation").GetField("ActiveRegion");
        var stepField = FindType("AngularSliceEvaluation").GetField("StepOffset");

        // Horizontal limit 55° ([35°..145°]), Vertical limit 50° ([40°..140°])
        // Pulling to 145° right and 40° down at 0.27m hits Length region 2, max X (+3), and min Y (-4 -> -180°)
        Vector3 dirX = (Vector3)dirMethod.Invoke(null, new object[] { 145f, Vector3.right, Vector3.back });
        Vector3 dirY = (Vector3)dirMethod.Invoke(null, new object[] { 40f, Vector3.up, Vector3.back });
        float outMag = 0.20f;
        Vector3 combined = Vector3.back * outMag
            + Vector3.right * (outMag * (dirX.x / Mathf.Max(0.001f, -dirX.z)))
            + Vector3.up * (outMag * (dirY.y / Mathf.Max(0.001f, -dirY.z)));

        object res = tripleWithLimits.Invoke(null, new object[]
        {
            Vector3.zero, Vector3.right, Vector3.up, Vector3.back, combined,
            0.08f, 0.085f, 4, 3, 3, 20f, 0.025f, 55f, 50f
        });

        Assert.GreaterOrEqual((int)activeField.GetValue(lengthField.GetValue(res)), 2);
        Assert.AreEqual(3, (int)stepField.GetValue(xField.GetValue(res)));
        Assert.AreEqual(-4, (int)stepField.GetValue(yField.GetValue(res)));
        Assert.AreEqual(-180f, (float)rotField.GetValue(res), 0.001f);
    }

    [Test]
    public void ContinuousRecededOffsetPreventsValueJumpOnRegrab()
    {
        var evaluator = FindType("PullStringEvaluator");
        var toDist = evaluator.GetMethod("ValueToDistance", BindingFlags.Public | BindingFlags.Static);
        var evalCont = evaluator.GetMethod("EvaluateContinuousPull", BindingFlags.Public | BindingFlags.Static);
        var offsetMethod = evaluator.GetMethod("ComputeRecededEvalOffset", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(offsetMethod);

        var valField = FindType("ContinuousPullEvaluation").GetField("Value");
        float minD = 0.10f, maxD = 1.05f, minV = 0.5f, maxV = 2.0f;
        Vector3 spawnAnchor = Vector3.zero;
        Vector3 cardForward = Vector3.forward;
        Vector3 cardOutward = Vector3.back;

        foreach (float recedeMult in new[] { 1.0f, 0.5f, 0.0f })
        {
            // Initial grab at 1.0x
            float initDist = (float)toDist.Invoke(null, new object[] { 1.0f, minD, maxD, minV, maxV });
            float recedeDist = initDist * recedeMult;
            float recededOffset = (float)offsetMethod.Invoke(null, new object[] { initDist, recedeDist });
            Vector3 visualAnchor = spawnAnchor + cardForward * recedeDist;
            Vector3 evalAnchor1 = spawnAnchor + cardForward * initDist;

            // User pulls to 1.5x and releases; teardrop suspends at finalPos
            float dist15 = (float)toDist.Invoke(null, new object[] { 1.5f, minD, maxD, minV, maxV });
            Vector3 finalPos = evalAnchor1 + cardOutward * dist15;

            // Re-grab: reconstruct evalAnchor from visualAnchor + cardForward * recededOffset -> must still read 1.5x!
            Vector3 evalAnchor2 = visualAnchor + cardForward * recededOffset;
            object regrabEval = evalCont.Invoke(null, new object[] { evalAnchor2, cardOutward, finalPos, minD, maxD, minV, maxV });
            Assert.AreEqual(1.5f, (float)valField.GetValue(regrabEval), 0.002f, "Re-grab jumped with recedeMult=" + recedeMult);
        }
    }

    [Test]
    public void HandProximityToTeardropGatesGrabPriority()
    {
        var evaluator = FindType("PullStringEvaluator");
        var proxMethod = evaluator.GetMethod("IsHandWithinTearProximity", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(proxMethod);

        Vector3 tip = new Vector3(0f, 1.2f, 0.4f);
        Vector3 fwd = Vector3.back;
        float tearLen = 0.085f;
        float radius = 0.14f;

        // Near teardrop tip or bulb -> true (blocks furniture grab behind tear)
        Assert.IsTrue((bool)proxMethod.Invoke(null, new object[] { tip + Vector3.right * 0.08f, tip, fwd, tearLen, radius }));
        Assert.IsTrue((bool)proxMethod.Invoke(null, new object[] { tip + fwd * (tearLen * 0.55f) + Vector3.up * 0.10f, tip, fwd, tearLen, radius }));

        // Away from teardrop (e.g. reaching for furniture to the side) -> false (allows furniture grab)
        Assert.IsFalse((bool)proxMethod.Invoke(null, new object[] { tip + Vector3.right * 0.35f, tip, fwd, tearLen, radius }));
        Assert.IsFalse((bool)proxMethod.Invoke(null, new object[] { tip + Vector3.up * 0.25f, tip, fwd, tearLen, radius }));
    }

    [Test]
    public void CardSpawnYawOrbitsAroundPlayerAndFacesHead()
    {
        var evaluator = FindType("PullStringEvaluator");
        var poseMethod = evaluator.GetMethod("ComputeCardSpawnPose", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(poseMethod);

        Vector3 headPos = new Vector3(1f, 1.6f, 2f);
        Vector3 aimForward = Vector3.forward;
        float dist = 0.40f;
        float below = 0.35f;

        // Default +45° orbits 45° to the right around the head and keeps card front (-Z) facing the head
        Pose rightPose = (Pose)poseMethod.Invoke(null, new object[] { headPos, aimForward, dist, below, 45f, 0f, false, 35f });
        Vector3 flatDelta = Vector3.ProjectOnPlane(rightPose.position - headPos, Vector3.up);
        Assert.AreEqual(dist, flatDelta.magnitude, 0.0005f);
        Assert.AreEqual(dist * Mathf.Sin(45f * Mathf.Deg2Rad), flatDelta.x, 0.0005f);
        Assert.AreEqual(dist * Mathf.Cos(45f * Mathf.Deg2Rad), flatDelta.z, 0.0005f);
        Assert.AreEqual(headPos.y - below, rightPose.position.y, 0.0005f);
        Vector3 cardFrontToHead = (headPos - rightPose.position).normalized;
        Assert.Greater(Vector3.Dot(-rightPose.forward, cardFrontToHead), 0.999f);

        // -45° orbits 45° to the left
        Pose leftPose = (Pose)poseMethod.Invoke(null, new object[] { headPos, aimForward, dist, below, -45f, 0f, false, 35f });
        Vector3 leftFlat = Vector3.ProjectOnPlane(leftPose.position - headPos, Vector3.up);
        Assert.AreEqual(-dist * Mathf.Sin(45f * Mathf.Deg2Rad), leftFlat.x, 0.0005f);
        Assert.AreEqual(dist * Mathf.Cos(45f * Mathf.Deg2Rad), leftFlat.z, 0.0005f);

        // Fixed pitch also rotates card yaw to face back toward player at +45°
        Pose fixedPose = (Pose)poseMethod.Invoke(null, new object[] { headPos, aimForward, dist, below, 45f, 0f, true, 35f });
        Vector3 fixedFlatFwd = Vector3.ProjectOnPlane(fixedPose.forward, Vector3.up).normalized;
        Assert.Greater(Vector3.Dot(fixedFlatFwd, flatDelta.normalized), 0.999f);
    }
}
