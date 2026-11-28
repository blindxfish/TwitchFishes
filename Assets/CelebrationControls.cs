using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using Random = UnityEngine.Random;

// Follow, sub, gift and raid celebrations, chat blips, and their dashboard controls.
public partial class TwitchChat
{
    [Serializable]
    private sealed class CelebrationStatus
    {
        public string alerts;
        public string playing;
        public int waiting;
        public bool follows;
        public bool subs;
        public bool raids;
        public bool chatBlip;
        public bool skipOwn;
        public SoundRow[] sounds;
    }

    [Serializable]
    private sealed class SoundRow
    {
        public string key;
        public string file;
        public string status;
        public float volume;
        public bool previewing;
    }

    private Celebrations celebrations;
    private int visitorCount;

    private void StartCelebrations()
    {
        celebrations = new GameObject("Celebrations").AddComponent<Celebrations>();
        celebrations.Initialize(overlay, water, SpawnVisitor, FindFish);
    }

    private Fish SpawnVisitor(string displayName)
    {
        Fish fish = Instantiate(fishPrefab);
        Sprite appearance = fishSprites.Length == 0 ? null : fishSprites[Random.Range(0, fishSprites.Length)];
        fish.Initialize(this, water, spawnArea, $"visitor:{++visitorCount}", displayName, appearance, visitor: true);
        ApplyFishSize(fish);
        return fish;
    }

    private Fish FindFish(string login) =>
        !string.IsNullOrEmpty(login) && viewers.TryGetValue(login, out Viewer viewer) ? viewer.Fish : null;

    private void HandleAlert(ChannelAlert alert) => Celebrate(alert, force: false);

    private void Celebrate(ChannelAlert alert, bool force)
    {
        var request = new CelebrationRequest { Login = alert.Login ?? "", Name = alert.Name ?? "", Tier = alert.Tier, Months = alert.Months, Count = alert.Count };
        switch (alert.Kind)
        {
            case ChannelAlert.AlertKind.Follow:
                if (!force && !overlay.celebrateFollows)
                    return;
                request.Kind = CelebrationKind.Follow;
                break;
            case ChannelAlert.AlertKind.Subscribe:
                if (!force && !overlay.celebrateSubs)
                    return;
                request.Kind = CelebrationKind.Sub;
                break;
            case ChannelAlert.AlertKind.GiftSubs:
                if (!force && !overlay.celebrateSubs)
                    return;
                request.Kind = CelebrationKind.Gift;
                break;
            case ChannelAlert.AlertKind.Raid:
                if (!force && !overlay.celebrateRaids)
                    return;
                request.Kind = CelebrationKind.Raid;
                break;
            default:
                return;
        }

        // Followers, subscribers and gifters get their own fish; raiders arrive as a visiting school instead.
        if (request.Kind != CelebrationKind.Raid && !alert.Anonymous && !string.IsNullOrEmpty(request.Login))
            EnsureViewer(request.Login, request.Name);
        celebrations.Enqueue(request);
    }

    private CelebrationStatus BuildCelebrationStatus() => new CelebrationStatus
    {
        alerts = rewards.AlertStatus,
        playing = celebrations.NowPlaying,
        waiting = celebrations.Waiting,
        follows = overlay.celebrateFollows,
        subs = overlay.celebrateSubs,
        raids = overlay.celebrateRaids,
        chatBlip = overlay.chatBlip,
        skipOwn = overlay.chatBlipSkipOwn,
        sounds = SoundLibrary.Keys.Select(key =>
        {
            SoundSetting sound = overlay.Sound(key);
            return new SoundRow
            {
                key = key,
                file = sound.fileName,
                status = celebrations.Sounds.StatusOf(key),
                volume = sound.volume,
                previewing = celebrations.PreviewKey == key
            };
        }).ToArray()
    };

    // Returns null when the sound was stored, or a message for the dashboard.
    private string UploadSound(string key, string fileName, byte[] data)
    {
        SoundSetting sound = overlay.Sound(key ?? "");
        if (sound == null)
            return "That sound slot doesn’t exist.";

        string problem = SoundLibrary.Save(sound.key, data, out string extension);
        if (problem != null)
            return problem;

        sound.fileName = CleanFileName(fileName);
        sound.extension = extension;
        sound.revision++;
        SaveOverlay();
        return null;
    }

    private static string CleanFileName(string name)
    {
        string file;
        try { file = Path.GetFileName(name ?? ""); }
        catch (ArgumentException) { file = ""; }
        var clean = new StringBuilder();
        foreach (char character in file.Trim())
            if (!char.IsControl(character) && clean.Length < 60)
                clean.Append(character);
        return clean.Length == 0 ? "sound" : clean.ToString();
    }

    // Returns false for an unknown command. A non-null problem is shown to the streamer.
    private bool ApplyCelebrationCommand(DashboardCommand request, out string problem)
    {
        problem = null;
        SoundSetting sound = overlay.Sound(request.slot ?? "");
        switch (request.command)
        {
            case "celebrate":
                if (request.slot == "follow")
                    overlay.celebrateFollows = request.on;
                else if (request.slot == "sub")
                    overlay.celebrateSubs = request.on;
                else if (request.slot == "raid")
                    overlay.celebrateRaids = request.on;
                else
                    return false;
                break;
            case "chatBlip":
                overlay.chatBlip = request.on;
                break;
            case "chatBlipSkipOwn":
                overlay.chatBlipSkipOwn = request.on;
                break;
            case "soundVolume":
                if (sound == null || !IsFinite(request.value))
                    return false;
                sound.volume = Mathf.Clamp01(request.value);
                break;
            case "soundClear":
                if (sound == null)
                    return false;
                try
                {
                    SoundLibrary.Delete(sound.key);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    problem = "That sound could not be removed. Try again.";
                    return true;
                }
                sound.fileName = "";
                sound.extension = "";
                sound.revision++;
                break;
            case "soundPreview":
                if (sound == null)
                    return false;
                problem = celebrations.Preview(sound.key);
                return true;
            case "testCelebration":
                ChannelAlert test = request.slot switch
                {
                    "follow" => new ChannelAlert { Kind = ChannelAlert.AlertKind.Follow, Login = "demo:follower", Name = "Test follower" },
                    "sub" => new ChannelAlert { Kind = ChannelAlert.AlertKind.Subscribe, Login = "demo:subscriber", Name = "Test subscriber", Months = 3 },
                    "gift" => new ChannelAlert { Kind = ChannelAlert.AlertKind.GiftSubs, Login = "demo:gifter", Name = "Test gifter", Count = 5 },
                    "raid" => new ChannelAlert { Kind = ChannelAlert.AlertKind.Raid, Login = "demo:raider", Name = "Test raider", Count = 12 },
                    _ => null
                };
                if (test == null)
                    return false;
                Celebrate(test, force: true);
                return true;
            default:
                return false;
        }

        MarkOverlayChanged();
        return true;
    }
}
