using UnityEngine;

[System.Serializable]
public class SoundCue
{
    public AudioClip[] clips = new AudioClip[0];
    [Range(0f, 1f)] public float minVolume = 0.75f;
    [Range(0f, 1f)] public float maxVolume = 0.9f;
    [Range(0.5f, 2f)] public float minPitch = 0.94f;
    [Range(0.5f, 2f)] public float maxPitch = 1.06f;
    [Range(0f, 1f)] public float spatialBlend = 0.85f;
    public float minDistance = 2f;
    public float maxDistance = 35f;
    public float cooldown = 0.05f;

    public bool HasClip
    {
        get
        {
            if (clips == null || clips.Length == 0) return false;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null) return true;
            return false;
        }
    }

    public AudioClip PickClip()
    {
        if (clips == null || clips.Length == 0) return null;
        if (clips.Length == 1) return clips[0];
        int start = Random.Range(0, clips.Length);
        for (int i = 0; i < clips.Length; i++)
        {
            var clip = clips[(start + i) % clips.Length];
            if (clip != null) return clip;
        }
        return null;
    }

    public float SampleVolume(float scale = 1f)
    {
        float lo = Mathf.Clamp01(Mathf.Min(minVolume, maxVolume));
        float hi = Mathf.Clamp01(Mathf.Max(minVolume, maxVolume));
        return Mathf.Clamp01(Random.Range(lo, hi) * Mathf.Max(0f, scale));
    }

    public float SamplePitch()
    {
        float lo = Mathf.Clamp(Mathf.Min(minPitch, maxPitch), 0.1f, 3f);
        float hi = Mathf.Clamp(Mathf.Max(minPitch, maxPitch), 0.1f, 3f);
        return Random.Range(lo, hi);
    }
}

[CreateAssetMenu(fileName = "SoundLibrary", menuName = "HouseDesignVR/Sound Library")]
public class SoundLibrary : ScriptableObject
{
    [Header("Furniture & Objects")]
    public SoundCue objectGrab = new SoundCue { minVolume = 0.75f, maxVolume = 0.9f, minPitch = 0.94f, maxPitch = 1.06f };
    public SoundCue objectPlace = new SoundCue { minVolume = 0.8f, maxVolume = 0.95f, minPitch = 0.92f, maxPitch = 1.04f };
    public SoundCue objectMoveLoop = new SoundCue { minVolume = 0.35f, maxVolume = 0.45f, minPitch = 0.92f, maxPitch = 1.08f };
    public SoundCue objectImpact = new SoundCue { minVolume = 0.65f, maxVolume = 0.85f, minPitch = 0.9f, maxPitch = 1.05f, cooldown = 0.12f };

    [Header("Room Interactions")]
    public SoundCue wallPaint = new SoundCue { minVolume = 0.65f, maxVolume = 0.8f, minPitch = 0.92f, maxPitch = 1.08f, cooldown = 0.08f };
    public SoundCue pinPlace = new SoundCue { minVolume = 0.7f, maxVolume = 0.85f, minPitch = 0.95f, maxPitch = 1.08f };
    public SoundCue lightToggle = new SoundCue { minVolume = 0.75f, maxVolume = 0.9f, minPitch = 0.96f, maxPitch = 1.04f };
    public SoundCue vrTeleport = new SoundCue { minVolume = 0.65f, maxVolume = 0.8f, minPitch = 0.95f, maxPitch = 1.05f };

    [Header("UI & Ambience")]
    public SoundCue uiClick = new SoundCue { minVolume = 0.6f, maxVolume = 0.7f, minPitch = 0.98f, maxPitch = 1.02f, spatialBlend = 0f };
    public SoundCue ambientRoomTone = new SoundCue { minVolume = 0.08f, maxVolume = 0.08f, minPitch = 1f, maxPitch = 1f, spatialBlend = 0f };
}
