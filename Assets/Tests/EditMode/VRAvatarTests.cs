using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class VRAvatarTests
{
    private static System.Type FindType(string name)
    {
        foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(name);
            if (type != null) return type;
        }
        throw new System.Exception("Missing type: " + name);
    }

    [Test]
    public void TwoBoneIKMaintainsExactSegmentLengthsAndPoleDirection()
    {
        var mathType = FindType("VRAvatarIKMath");
        var solve = mathType.GetMethod("SolveTwoBoneIK", BindingFlags.Public | BindingFlags.Static);

        Vector3 shoulder = new Vector3(0.2f, 1.4f, 0f);
        Vector3 target = new Vector3(0.25f, 1.25f, 0.38f);
        float upperLen = 0.28f;
        float lowerLen = 0.26f;
        Vector3 pole = new Vector3(0.6f, -0.5f, -0.6f).normalized;

        object[] args = { shoulder, target, upperLen, lowerLen, pole, Vector3.zero, Vector3.zero };
        bool ok = (bool)solve.Invoke(null, args);
        Vector3 elbow = (Vector3)args[5];
        Vector3 clampedTarget = (Vector3)args[6];

        Assert.IsTrue(ok);
        Assert.AreEqual(upperLen, Vector3.Distance(shoulder, elbow), 0.001f);
        Assert.AreEqual(lowerLen, Vector3.Distance(elbow, clampedTarget), 0.001f);
        Assert.AreEqual(0f, Vector3.Distance(target, clampedTarget), 0.001f);

        Vector3 midpoint = (shoulder + clampedTarget) * 0.5f;
        Assert.Greater(Vector3.Dot(elbow - midpoint, pole), 0f, "Elbow should bend toward the pole hint.");
    }

    [Test]
    public void TwoBoneIKClampsOverextendedAndRejectsInvalidInputs()
    {
        var mathType = FindType("VRAvatarIKMath");
        var solve = mathType.GetMethod("SolveTwoBoneIK", BindingFlags.Public | BindingFlags.Static);

        Vector3 shoulder = Vector3.zero;
        Vector3 farTarget = new Vector3(0f, 0f, 3f);
        float upperLen = 0.30f;
        float lowerLen = 0.25f;

        object[] farArgs = { shoulder, farTarget, upperLen, lowerLen, Vector3.down, Vector3.zero, Vector3.zero };
        Assert.IsTrue((bool)solve.Invoke(null, farArgs));
        Vector3 elbow = (Vector3)farArgs[5];
        Vector3 clamped = (Vector3)farArgs[6];
        Assert.LessOrEqual(Vector3.Distance(shoulder, clamped), upperLen + lowerLen);
        Assert.AreEqual(upperLen, Vector3.Distance(shoulder, elbow), 0.002f);
        Assert.AreEqual(lowerLen, Vector3.Distance(elbow, clamped), 0.002f);

        // Zero-distance target should not produce NaN.
        object[] zeroArgs = { shoulder, shoulder, upperLen, lowerLen, Vector3.back, Vector3.zero, Vector3.zero };
        Assert.IsTrue((bool)solve.Invoke(null, zeroArgs));
        Assert.IsFalse(float.IsNaN(((Vector3)zeroArgs[5]).x));

        // NaN target returns false.
        object[] nanArgs = { shoulder, new Vector3(float.NaN, 0f, 0f), upperLen, lowerLen, Vector3.back, Vector3.zero, Vector3.zero };
        Assert.IsFalse((bool)solve.Invoke(null, nanArgs));
    }

    [Test]
    public void TorsoSolverGroundsRootToFloorAndAppliesYawDeadzone()
    {
        var mathType = FindType("VRAvatarIKMath");
        var solveTorso = mathType.GetMethod("SolveTorsoPose", BindingFlags.Public | BindingFlags.Static);

        // First frame snaps directly to head yaw (90 deg) and grounds root at y = 0.
        Pose headFacingRight = new Pose(new Vector3(1.2f, 1.65f, -0.5f), Quaternion.Euler(0f, 90f, 0f));
        object first = solveTorso.Invoke(null, new object[] { headFacingRight, 0f, false, 0.016f, 22f, 8f, 0.06f, 0.75f, 2.2f });
        var solutionType = first.GetType();

        Vector3 rootPos = (Vector3)solutionType.GetField("RootPosition").GetValue(first);
        float yaw1 = (float)solutionType.GetField("BodyYaw").GetValue(first);
        float eyeHeight = (float)solutionType.GetField("EyeHeight").GetValue(first);

        Assert.AreEqual(0f, rootPos.y, 0.0001f);
        Assert.AreEqual(90f, yaw1, 0.01f);
        Assert.AreEqual(1.65f, eyeHeight, 0.0001f);

        // Turning head +12 deg (inside 22 deg deadzone) keeps torso yaw steady.
        Pose headSlightTurn = new Pose(headFacingRight.position, Quaternion.Euler(0f, 102f, 0f));
        object second = solveTorso.Invoke(null, new object[] { headSlightTurn, yaw1, true, 0.1f, 22f, 8f, 0.06f, 0.75f, 2.2f });
        float yaw2 = (float)solutionType.GetField("BodyYaw").GetValue(second);
        Assert.AreEqual(yaw1, yaw2, 0.01f);

        // Turning head +60 deg (outside deadzone) rotates torso toward head yaw.
        Pose headBigTurn = new Pose(headFacingRight.position, Quaternion.Euler(0f, 150f, 0f));
        object third = solveTorso.Invoke(null, new object[] { headBigTurn, yaw2, true, 0.25f, 22f, 8f, 0.06f, 0.75f, 2.2f });
        float yaw3 = (float)solutionType.GetField("BodyYaw").GetValue(third);
        Assert.Greater(Mathf.DeltaAngle(yaw2, yaw3), 5f);

        // Extreme downward pitch stays finite and clamps eye height.
        Pose headLookingDown = new Pose(new Vector3(0f, 0.3f, 0f), Quaternion.Euler(89f, 45f, 0f));
        object fourth = solveTorso.Invoke(null, new object[] { headLookingDown, yaw3, true, 0.016f, 22f, 8f, 0.06f, 0.75f, 2.2f });
        float yaw4 = (float)solutionType.GetField("BodyYaw").GetValue(fourth);
        float clampedHeight = (float)solutionType.GetField("EyeHeight").GetValue(fourth);
        Assert.IsFalse(float.IsNaN(yaw4));
        Assert.AreEqual(0.75f, clampedHeight, 0.0001f);
    }

    [Test]
    public void ProceduralAvatarHasZeroCollidersAndRespectsVisibilityModes()
    {
        var applierType = FindType("ProceduralVRAvatarApplier");
        var snapshotType = FindType("VRBodyPoseSnapshot");
        var visibilityType = FindType("VRAvatarVisibilityMode");

        var rig = new GameObject("TestRigRoot");
        var slot = new GameObject("AvatarModelSlot");
        slot.transform.SetParent(rig.transform, false);

        try
        {
            var applier = slot.AddComponent(applierType);
            applierType.GetMethod("Initialize").Invoke(applier, new object[] { rig.transform, slot.transform });

            Assert.IsTrue((bool)applierType.GetProperty("IsBuilt").GetValue(applier));
            Assert.AreEqual(0, rig.GetComponentsInChildren<Collider>(true).Length, "Avatar must never leave colliders that could block PC raycasts.");

            // Build a valid 3-point snapshot and apply it.
            object snapshot = System.Activator.CreateInstance(snapshotType);
            snapshotType.GetField("HasHead").SetValue(snapshot, true);
            snapshotType.GetField("Head").SetValue(snapshot, new Pose(new Vector3(0f, 1.6f, 0f), Quaternion.identity));
            snapshotType.GetField("HasLeftHand").SetValue(snapshot, true);
            snapshotType.GetField("LeftHand").SetValue(snapshot, new Pose(new Vector3(-0.3f, 1.2f, 0.35f), Quaternion.identity));
            snapshotType.GetField("HasRightHand").SetValue(snapshot, true);
            snapshotType.GetField("RightHand").SetValue(snapshot, new Pose(new Vector3(0.3f, 1.2f, 0.35f), Quaternion.identity));

            applierType.GetMethod("ApplyPose").Invoke(applier, new object[] { snapshot, 0.016f });

            var setVis = applierType.GetMethod("SetVisibility");
            object remoteOnly = System.Enum.Parse(visibilityType, "RemoteOnly");
            object hideHeadOnOwner = System.Enum.Parse(visibilityType, "HideHeadOnOwner");

            // RemoteOnly + owner -> all renderers disabled.
            setVis.Invoke(applier, new object[] { remoteOnly, true });
            var renderers = rig.GetComponentsInChildren<Renderer>(true);
            Assert.Greater(renderers.Length, 0);
            foreach (var r in renderers) Assert.IsFalse(r.enabled, "Owner should not see avatar in RemoteOnly mode.");

            // RemoteOnly + remote (PC Host) -> all renderers enabled.
            setVis.Invoke(applier, new object[] { remoteOnly, false });
            foreach (var r in renderers) Assert.IsTrue(r.enabled, "Remote peer (PC Host) should see all avatar renderers.");

            // HideHeadOnOwner + owner -> head hidden, body visible.
            setVis.Invoke(applier, new object[] { hideHeadOnOwner, true });
            int enabledCount = 0;
            int disabledCount = 0;
            foreach (var r in renderers)
            {
                if (r.enabled) enabledCount++;
                else disabledCount++;
            }
            Assert.Greater(enabledCount, 0, "Body renderers should be visible in HideHeadOnOwner mode.");
            Assert.Greater(disabledCount, 0, "Head renderers should be hidden in HideHeadOnOwner mode.");

            applierType.GetMethod("Cleanup").Invoke(applier, null);
        }
        finally
        {
            Object.DestroyImmediate(rig);
        }
    }

    [Test]
    public void OpenXRToUnityPoseConversionFlipsZAndPreservesUnitQuaternion()
    {
        var oxrMath = FindType("OpenXRBodyMath");
        var toPose = oxrMath.GetMethod("ToUnityPose", BindingFlags.Public | BindingFlags.Static);

        // Right-handed OpenXR (1, 2, -3) -> Unity (1, 2, +3); +90 deg around Y in RH is -90 deg in LH.
        Quaternion rhRot = Quaternion.AngleAxis(90f, Vector3.up);
        Pose unityPose = (Pose)toPose.Invoke(null, new object[] { 1f, 2f, -3f, rhRot.x, rhRot.y, rhRot.z, rhRot.w });

        Assert.AreEqual(1f, unityPose.position.x, 0.0001f);
        Assert.AreEqual(2f, unityPose.position.y, 0.0001f);
        Assert.AreEqual(3f, unityPose.position.z, 0.0001f);

        float qLen = Mathf.Sqrt(
            unityPose.rotation.x * unityPose.rotation.x +
            unityPose.rotation.y * unityPose.rotation.y +
            unityPose.rotation.z * unityPose.rotation.z +
            unityPose.rotation.w * unityPose.rotation.w);
        Assert.AreEqual(1f, qLen, 0.0001f);
        Assert.AreEqual(-rhRot.y, unityPose.rotation.y, 0.0001f);
    }

    [Test]
    public void VRBodyNetFrameConvertsMergesAndInterpolatesFullBody()
    {
        var snapshotType = FindType("VRBodyPoseSnapshot");
        var fidelityType = FindType("VRBodyPoseFidelity");
        var frameType = FindType("VRBodyNetFrame");

        object fullFidelity = System.Enum.Parse(fidelityType, "FullBodyTracked");

        object snapA = System.Activator.CreateInstance(snapshotType);
        snapshotType.GetField("Fidelity").SetValue(snapA, fullFidelity);
        snapshotType.GetField("HasHead").SetValue(snapA, true);
        snapshotType.GetField("Head").SetValue(snapA, new Pose(new Vector3(0f, 1.65f, 0f), Quaternion.identity));
        snapshotType.GetField("HasHips").SetValue(snapA, true);
        snapshotType.GetField("Hips").SetValue(snapA, new Pose(new Vector3(0f, 0.90f, 0f), Quaternion.identity));
        snapshotType.GetField("HasLeftElbow").SetValue(snapA, true);
        snapshotType.GetField("LeftElbow").SetValue(snapA, new Pose(new Vector3(-0.35f, 1.20f, 0f), Quaternion.identity));
        snapshotType.GetField("HasLeftFoot").SetValue(snapA, true);
        snapshotType.GetField("LeftFoot").SetValue(snapA, new Pose(new Vector3(-0.12f, 0.04f, 0f), Quaternion.identity));

        object snapB = System.Activator.CreateInstance(snapshotType);
        snapshotType.GetField("Fidelity").SetValue(snapB, fullFidelity);
        snapshotType.GetField("HasHead").SetValue(snapB, true);
        snapshotType.GetField("Head").SetValue(snapB, new Pose(new Vector3(0f, 1.45f, 0f), Quaternion.identity));
        snapshotType.GetField("HasHips").SetValue(snapB, true);
        snapshotType.GetField("Hips").SetValue(snapB, new Pose(new Vector3(0f, 0.70f, 0f), Quaternion.identity));
        snapshotType.GetField("HasLeftElbow").SetValue(snapB, true);
        snapshotType.GetField("LeftElbow").SetValue(snapB, new Pose(new Vector3(-0.55f, 1.40f, 0f), Quaternion.identity));
        snapshotType.GetField("HasLeftFoot").SetValue(snapB, true);
        snapshotType.GetField("LeftFoot").SetValue(snapB, new Pose(new Vector3(-0.12f, 0.14f, 0.20f), Quaternion.identity));

        var fromSnap = frameType.GetMethod("FromSnapshot", BindingFlags.Public | BindingFlags.Static);
        object frameA = fromSnap.Invoke(null, new[] { snapA });
        object frameB = fromSnap.Invoke(null, new[] { snapB });

        Assert.IsTrue((bool)frameType.GetProperty("IsTracked").GetValue(frameA));
        Assert.IsTrue((bool)frameType.GetMethod("IsSignificantlyDifferentFrom").Invoke(frameB, new object[] { frameA, 0.005f, 1.0f }));

        object mid = frameType.GetMethod("Lerp", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { frameA, frameB, 0.5f });
        object merged = System.Activator.CreateInstance(snapshotType);
        object[] mergeArgs = { merged };
        frameType.GetMethod("MergeIntoSnapshot").Invoke(mid, mergeArgs);
        merged = mergeArgs[0];

        Assert.IsTrue((bool)snapshotType.GetField("HasHips").GetValue(merged));
        Pose mergedHips = (Pose)snapshotType.GetField("Hips").GetValue(merged);
        Pose mergedFoot = (Pose)snapshotType.GetField("LeftFoot").GetValue(merged);
        Assert.AreEqual(0.80f, mergedHips.position.y, 0.001f);
        Assert.AreEqual(0.09f, mergedFoot.position.y, 0.001f);
        Assert.AreEqual(0.10f, mergedFoot.position.z, 0.001f);
    }

    [Test]
    public void MetaQuestBodySourceFallsBackWhenDisabledAndSimulatesFullBody()
    {
        var questType = FindType("MetaQuestBodyPoseSource");
        var snapshotType = FindType("VRBodyPoseSnapshot");

        var rig = new GameObject("TestQuestRig");
        try
        {
            var quest = rig.AddComponent(questType);

            // Default in EditMode without Quest 3: not available -> Phase 1 fallback.
            Assert.IsFalse((bool)questType.GetProperty("IsAvailable").GetValue(quest));

            // Turn on desktop simulator -> becomes available and outputs FullBodyTracked joints.
            questType.GetProperty("SimulateWithoutHeadset").SetValue(quest, true);
            Assert.IsTrue((bool)questType.GetProperty("IsAvailable").GetValue(quest));

            object[] sampleArgs = { rig.transform, System.Activator.CreateInstance(snapshotType) };
            bool ok = (bool)questType.GetMethod("TrySamplePose").Invoke(quest, sampleArgs);
            Assert.IsTrue(ok);

            object snap = sampleArgs[1];
            Assert.IsTrue((bool)snapshotType.GetField("HasHips").GetValue(snap));
            Assert.IsTrue((bool)snapshotType.GetField("HasLeftElbow").GetValue(snap));
            Assert.IsTrue((bool)snapshotType.GetField("HasLeftFoot").GetValue(snap));
            Assert.IsTrue((bool)snapshotType.GetField("HasRightFoot").GetValue(snap));

            // Master off switch immediately disables tracking even while simulator is checked.
            questType.GetProperty("EnableQuestBodyTracking").SetValue(quest, false);
            Assert.IsFalse((bool)questType.GetProperty("IsAvailable").GetValue(quest));
        }
        finally
        {
            Object.DestroyImmediate(rig);
        }
    }
}
