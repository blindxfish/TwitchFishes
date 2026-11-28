using System;
using System.IO;
using System.Linq;
using UnityEngine;

// Fish size, background colour, and the streamer avatar, as controlled from the browser dashboard.
public partial class TwitchChat
{
    [Serializable]
    private sealed class AquariumStatus
    {
        public float fishScale;
        public int keyColor;
        public string keyColorName;
    }

    [Serializable]
    private sealed class AvatarStatus
    {
        public bool visible;
        public bool mirror;
        public bool bounce;
        public float height;
        public string activeLook;
        public string detail;
        public LookRow[] looks;
        public string micDevice;
        public string[] micDevices;
        public string micStatus;
        public float threshold;
        public float hold;
    }

    [Serializable]
    private sealed class LookRow
    {
        public string id;
        public string name;
        public int revision;
        public string[] images;
    }

    [Serializable]
    private sealed class LevelStatus
    {
        public float level;
        public float threshold;
        public bool talking;
    }

    [Serializable]
    private sealed class ProblemReply
    {
        public string error;
    }

    private OverlaySettings overlay;
    private StreamAvatar avatar;
    private string overlayError;
    private float overlaySaveAt = float.PositiveInfinity;

    private void StartAppearance()
    {
        try
        {
            overlay = OverlaySettings.Load();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            overlay = new OverlaySettings();
            overlayError = "Saved overlay settings could not be read, so defaults are in use.";
        }

        ApplyKeyColor();
        avatar = new GameObject("Streamer avatar").AddComponent<StreamAvatar>();
        avatar.Initialize(overlay, MarkOverlayChanged);
    }

    private void UpdateAppearance()
    {
        if (Time.unscaledTime >= overlaySaveAt)
            SaveOverlay();
    }

    private void MarkOverlayChanged()
    {
        // Sliders and dragging change settings many times a second, so writes wait for a pause.
        overlaySaveAt = Time.unscaledTime + 0.6f;
    }

    private void SaveOverlay()
    {
        overlaySaveAt = float.PositiveInfinity;
        try
        {
            overlay.Save();
            overlayError = null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            overlayError = "Overlay settings could not be saved on this device.";
        }
    }

    private void FlushOverlay()
    {
        if (overlay != null && !float.IsPositiveInfinity(overlaySaveAt))
            SaveOverlay();
    }

    private void ApplyFishSize(Fish fish) => fish.SetSize(overlay.fishScale);

    private void ApplyKeyColor()
    {
        Camera view = Camera.main;
        if (view != null)
            view.backgroundColor = overlay.KeyColor;
    }

    private AquariumStatus BuildAquariumStatus() => new AquariumStatus
    {
        fishScale = overlay.fishScale,
        keyColor = overlay.keyColor,
        keyColorName = OverlaySettings.KeyColorNames[overlay.keyColor]
    };

    private AvatarStatus BuildAvatarStatus() => new AvatarStatus
    {
        visible = overlay.avatarVisible,
        mirror = overlay.avatarMirror,
        bounce = overlay.avatarBounce,
        height = overlay.avatarHeight,
        activeLook = overlay.activeLook,
        detail = overlayError ?? avatar.LookStatus,
        looks = overlay.looks.Select(look => new LookRow
        {
            id = look.id,
            name = look.name,
            revision = look.revision,
            images = AvatarLibrary.Slots.Where(slot => AvatarLibrary.HasImage(look.id, slot)).ToArray()
        }).ToArray(),
        micDevice = overlay.micDevice,
        micDevices = Microphone.devices,
        micStatus = avatar.MicStatus,
        threshold = overlay.micThreshold,
        hold = overlay.micHold
    };

    private OverlayControlsServer.Reply LevelReply() => new OverlayControlsServer.Reply(200, JsonUtility.ToJson(new LevelStatus
    {
        level = avatar.Level,
        threshold = overlay.micThreshold,
        talking = avatar.IsTalking
    }));

    private static OverlayControlsServer.Reply Problem(string message) =>
        new OverlayControlsServer.Reply(422, JsonUtility.ToJson(new ProblemReply { error = message }));

    private OverlayControlsServer.Reply AvatarImageReply(string lookId, string slot)
    {
        if (overlay.FindLook(lookId) == null || AvatarLibrary.SlotIndex(slot) < 0)
            return new OverlayControlsServer.Reply(404, "{}");
        try
        {
            byte[] image = AvatarLibrary.ReadImage(lookId, slot);
            return image == null ? new OverlayControlsServer.Reply(404, "{}") : new OverlayControlsServer.Reply(image);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new OverlayControlsServer.Reply(404, "{}");
        }
    }

    // Returns null when the image was stored, or a message for the dashboard.
    private string UploadAvatarImage(string lookId, string slot, byte[] image)
    {
        AvatarLook look = overlay.FindLook(lookId);
        if (look == null || AvatarLibrary.SlotIndex(slot) < 0)
            return "That look no longer exists. Pick a look and try again.";

        string problem = AvatarLibrary.SaveImage(look.id, slot, image);
        if (problem != null)
            return problem;

        look.revision++;
        SaveOverlay();
        return null;
    }

    // Returns false for an unknown command. A non-null problem is shown to the streamer.
    private bool ApplyAppearanceCommand(DashboardCommand request, out string problem)
    {
        problem = null;
        AvatarLook look = overlay.FindLook(request.lookId);
        switch (request.command)
        {
            case "setFishSize":
                if (!IsFinite(request.value))
                    return false;
                overlay.fishScale = Mathf.Clamp(request.value, OverlaySettings.MinFishScale, OverlaySettings.MaxFishScale);
                foreach (Viewer viewer in viewers.Values)
                    if (viewer.Fish != null)
                        ApplyFishSize(viewer.Fish);
                break;
            case "setKeyColor":
                if (request.action < 0 || request.action >= OverlaySettings.KeyColorNames.Length)
                    return false;
                overlay.keyColor = request.action;
                ApplyKeyColor();
                break;
            case "avatarVisible":
                overlay.avatarVisible = request.on;
                break;
            case "avatarMirror":
                overlay.avatarMirror = request.on;
                break;
            case "avatarBounce":
                overlay.avatarBounce = request.on;
                break;
            case "avatarSize":
                if (!IsFinite(request.value))
                    return false;
                overlay.avatarHeight = Mathf.Clamp(request.value, OverlaySettings.MinAvatarHeight, OverlaySettings.MaxAvatarHeight);
                break;
            case "avatarResetPosition":
                var defaults = new OverlaySettings();
                overlay.avatarX = defaults.avatarX;
                overlay.avatarY = defaults.avatarY;
                overlay.avatarHeight = defaults.avatarHeight;
                break;
            case "avatarAddLook":
                if (overlay.looks.Count >= OverlaySettings.MaxLooks)
                {
                    problem = $"You can keep up to {OverlaySettings.MaxLooks} looks. Delete one to add another.";
                    return true;
                }
                overlay.looks.Add(new AvatarLook { id = AvatarLibrary.NewLookId(), name = $"Look {overlay.looks.Count + 1}" });
                if (overlay.FindLook(overlay.activeLook) == null)
                    overlay.activeLook = overlay.looks[overlay.looks.Count - 1].id;
                break;
            case "avatarUseLook":
                if (look == null)
                    return false;
                overlay.activeLook = look.id;
                break;
            case "avatarRenameLook":
                if (look == null)
                    return false;
                look.name = AvatarLibrary.CleanName(request.name);
                break;
            case "avatarDeleteLook":
                if (look == null)
                    return false;
                try
                {
                    AvatarLibrary.DeleteLook(look.id);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    problem = "The look’s images could not be deleted. Close any program using them and try again.";
                    return true;
                }
                overlay.looks.Remove(look);
                if (overlay.activeLook == look.id)
                    overlay.activeLook = overlay.looks.Count > 0 ? overlay.looks[0].id : "";
                break;
            case "avatarClearImage":
                if (look == null || AvatarLibrary.SlotIndex(request.slot) < 0)
                    return false;
                try
                {
                    AvatarLibrary.DeleteImage(look.id, request.slot);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    problem = "That image could not be removed. Try again.";
                    return true;
                }
                look.revision++;
                break;
            case "avatarMicDevice":
                if (!string.IsNullOrEmpty(request.device) && Array.IndexOf(Microphone.devices, request.device) < 0)
                {
                    problem = "That microphone is no longer connected.";
                    return true;
                }
                overlay.micDevice = request.device ?? "";
                avatar.RestartMicrophone();
                break;
            case "avatarThreshold":
                if (!IsFinite(request.value))
                    return false;
                overlay.micThreshold = Mathf.Clamp01(request.value);
                break;
            case "avatarHold":
                if (!IsFinite(request.value))
                    return false;
                overlay.micHold = Mathf.Clamp(request.value, 0f, 1.5f);
                break;
            default:
                return ApplyCelebrationCommand(request, out problem);
        }

        MarkOverlayChanged();
        return true;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
