using NUnit.Framework;
using UnityEngine;

public class SoundEffectsTests
{
    private static System.Type Type(string name)
    {
        foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(name);
            if (type != null) return type;
        }
        throw new System.Exception("Missing type " + name);
    }

    [Test]
    public void SoundCueHandlesEmptyAndNullClipsSafely()
    {
        var cueType = Type("SoundCue");
        var cue = System.Activator.CreateInstance(cueType);

        Assert.IsFalse((bool)cueType.GetProperty("HasClip").GetValue(cue));
        Assert.IsNull(cueType.GetMethod("PickClip").Invoke(cue, null));

        cueType.GetField("clips").SetValue(cue, new AudioClip[] { null, null });
        Assert.IsFalse((bool)cueType.GetProperty("HasClip").GetValue(cue));
        Assert.IsNull(cueType.GetMethod("PickClip").Invoke(cue, null));
    }

    [Test]
    public void SoundCueSamplesClampedVolumeAndPitch()
    {
        var cueType = Type("SoundCue");
        var cue = System.Activator.CreateInstance(cueType);
        cueType.GetField("minVolume").SetValue(cue, 0.4f);
        cueType.GetField("maxVolume").SetValue(cue, 0.8f);
        cueType.GetField("minPitch").SetValue(cue, 0.9f);
        cueType.GetField("maxPitch").SetValue(cue, 1.1f);

        float vol = (float)cueType.GetMethod("SampleVolume").Invoke(cue, new object[] { 0.5f });
        Assert.GreaterOrEqual(vol, 0.2f - 0.0001f);
        Assert.LessOrEqual(vol, 0.4f + 0.0001f);

        float pitch = (float)cueType.GetMethod("SamplePitch").Invoke(cue, null);
        Assert.GreaterOrEqual(pitch, 0.9f - 0.0001f);
        Assert.LessOrEqual(pitch, 1.1f + 0.0001f);
    }

    [Test]
    public void MoveLoopGainClampsStationaryAndMaxSpeed()
    {
        var method = Type("SoundEffectsManager").GetMethod("ComputeMoveLoopGain");
        Assert.AreEqual(0f, (float)method.Invoke(null, new object[] { 0f, 0.1f, 2.1f }), 0.0001f);
        Assert.AreEqual(0f, (float)method.Invoke(null, new object[] { 0.05f, 0.1f, 2.1f }), 0.0001f);
        Assert.AreEqual(0.5f, (float)method.Invoke(null, new object[] { 1.1f, 0.1f, 2.1f }), 0.0001f);
        Assert.AreEqual(1f, (float)method.Invoke(null, new object[] { 5f, 0.1f, 2.1f }), 0.0001f);
        Assert.AreEqual(0f, (float)method.Invoke(null, new object[] { float.NaN, 0.1f, 2.1f }), 0.0001f);
    }

    [Test]
    public void SoundEffectsManagerCooldownRejectsRapidReplays()
    {
        var mgrType = Type("SoundEffectsManager");
        var cueType = Type("SoundCue");
        var go = new GameObject("TestAudioManager");
        var clip = AudioClip.Create("TestClip", 64, 1, 44100, false);
        try
        {
            var mgr = go.AddComponent(mgrType);
            var cue = System.Activator.CreateInstance(cueType);
            cueType.GetField("clips").SetValue(cue, new[] { clip });
            cueType.GetField("cooldown").SetValue(cue, 0.2f);

            var canPlay = mgrType.GetMethod("CanPlay");
            var recordPlay = mgrType.GetMethod("RecordPlay");

            Assert.IsTrue((bool)canPlay.Invoke(mgr, new object[] { cue, 10.0 }));
            recordPlay.Invoke(mgr, new object[] { cue, 10.0 });
            Assert.IsFalse((bool)canPlay.Invoke(mgr, new object[] { cue, 10.1 }));
            Assert.IsTrue((bool)canPlay.Invoke(mgr, new object[] { cue, 10.25 }));
        }
        finally
        {
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(clip);
        }
    }
}
