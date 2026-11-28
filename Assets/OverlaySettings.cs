using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[Serializable]
internal sealed class AvatarLook
{
    public string id = "";
    public string name = "";
    public int revision;
}

[Serializable]
internal sealed class SoundSetting
{
    public string key = "";
    public string fileName = "";
    public string extension = "";
    public int revision;
    public float volume = 0.8f;
}

[Serializable]
internal sealed class OverlaySettings
{
    public const float MinFishScale = 0.3f;
    public const float MaxFishScale = 1.5f;
    public const float MinAvatarHeight = 0.08f;
    public const float MaxAvatarHeight = 1f;
    public const int MaxLooks = 24;

    public static readonly string[] KeyColorNames = { "Green", "Blue", "Magenta" };
    private static readonly Color[] KeyColors = { new Color(0f, 1f, 0f), new Color(0f, 0f, 1f), new Color(1f, 0f, 1f) };

    public float fishScale = 0.6f;
    public int keyColor;

    public bool avatarVisible = true;
    public bool avatarMirror;
    public bool avatarBounce = true;
    public float avatarX = 0.86f;
    public float avatarY;
    public float avatarHeight = 0.38f;
    public string activeLook = "";
    public List<AvatarLook> looks = new List<AvatarLook>();

    public string micDevice = "";
    public float micThreshold = 0.35f;
    public float micHold = 0.2f;

    public bool celebrateFollows = true;
    public bool celebrateSubs = true;
    public bool celebrateRaids = true;
    public bool chatBlip = true;
    public bool chatBlipSkipOwn = true;
    public List<SoundSetting> sounds = DefaultSounds();

    public static string FilePath => Path.Combine(Application.persistentDataPath, "overlay-settings.json");
    public static string AvatarFolder => Path.Combine(Application.persistentDataPath, "avatar");

    public Color KeyColor => KeyColors[Mathf.Clamp(keyColor, 0, KeyColors.Length - 1)];

    public static OverlaySettings Load()
    {
        OverlaySettings settings = File.Exists(FilePath)
            ? JsonUtility.FromJson<OverlaySettings>(File.ReadAllText(FilePath)) ?? new OverlaySettings()
            : new OverlaySettings();
        settings.Sanitize();
        return settings;
    }

    public void Save() => TwitchSettings.SaveLocalJson(FilePath, JsonUtility.ToJson(this, true));

    public SoundSetting Sound(string key) => sounds.Find(sound => sound.key == key);

    public AvatarLook FindLook(string id) =>
        string.IsNullOrEmpty(id) ? null : looks.Find(look => look.id == id);

    private void Sanitize()
    {
        fishScale = Mathf.Clamp(Finite(fishScale, 0.6f), MinFishScale, MaxFishScale);
        keyColor = Mathf.Clamp(keyColor, 0, KeyColors.Length - 1);
        avatarX = Mathf.Clamp01(Finite(avatarX, 0.86f));
        avatarY = Mathf.Clamp(Finite(avatarY, 0f), -0.5f, 1f);
        avatarHeight = Mathf.Clamp(Finite(avatarHeight, 0.38f), MinAvatarHeight, MaxAvatarHeight);
        micThreshold = Mathf.Clamp01(Finite(micThreshold, 0.35f));
        micHold = Mathf.Clamp(Finite(micHold, 0.2f), 0f, 1.5f);
        micDevice ??= "";
        looks ??= new List<AvatarLook>();
        looks.RemoveAll(look => look == null || !AvatarLibrary.IsValidLookId(look.id));
        if (looks.Count > MaxLooks)
            looks.RemoveRange(MaxLooks, looks.Count - MaxLooks);
        foreach (AvatarLook look in looks)
            look.name = AvatarLibrary.CleanName(look.name);
        if (FindLook(activeLook) == null)
            activeLook = looks.Count > 0 ? looks[0].id : "";

        sounds ??= new List<SoundSetting>();
        sounds.RemoveAll(sound => sound == null || !SoundLibrary.IsKey(sound.key));
        foreach (string key in SoundLibrary.Keys)
        {
            SoundSetting sound = Sound(key);
            if (sound == null)
                sounds.Add(sound = DefaultSound(key));
            sound.volume = Mathf.Clamp01(Finite(sound.volume, 0.8f));
            sound.fileName ??= "";
            if (!SoundLibrary.IsKnownExtension(sound.extension))
            {
                sound.fileName = "";
                sound.extension = "";
            }
        }
    }

    private static List<SoundSetting> DefaultSounds()
    {
        var defaults = new List<SoundSetting>();
        foreach (string key in SoundLibrary.Keys)
            defaults.Add(DefaultSound(key));
        return defaults;
    }

    private static SoundSetting DefaultSound(string key) => new SoundSetting { key = key, volume = key == "chat" ? 0.45f : 0.8f };

    private static float Finite(float value, float fallback) => float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
}
