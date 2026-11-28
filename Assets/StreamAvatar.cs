using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

internal static class AvatarLibrary
{
    public const int MaxImageBytes = 12 * 1024 * 1024;
    private const int MaxImageSide = 4096;
    private static readonly Regex LookIdPattern = new Regex(@"\A[0-9a-f]{12}\z", RegexOptions.CultureInvariant);
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    // Order matters: StreamAvatar indexes sprites by slot position.
    public static readonly string[] Slots = { "idle", "talking", "blink", "talkingBlink" };

    public static bool IsValidLookId(string id) => id != null && LookIdPattern.IsMatch(id);
    public static int SlotIndex(string slot) => Array.IndexOf(Slots, slot);

    public static string NewLookId()
    {
        var bytes = new byte[6];
        using (var random = RandomNumberGenerator.Create())
            random.GetBytes(bytes);
        return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
    }

    public static string CleanName(string name)
    {
        var clean = new StringBuilder();
        foreach (char character in (name ?? "").Trim())
            if (!char.IsControl(character) && clean.Length < 32)
                clean.Append(character);
        return clean.Length == 0 ? "Look" : clean.ToString();
    }

    private static string LookFolder(string lookId) => Path.Combine(OverlaySettings.AvatarFolder, lookId);
    private static string ImagePath(string lookId, string slot) => Path.Combine(LookFolder(lookId), slot + ".png");

    public static bool HasImage(string lookId, string slot) => File.Exists(ImagePath(lookId, slot));

    public static byte[] ReadImage(string lookId, string slot)
    {
        string path = ImagePath(lookId, slot);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public static string SaveImage(string lookId, string slot, byte[] data)
    {
        if (data == null || data.Length < 24 || data.Length > MaxImageBytes || !StartsWith(data, PngSignature))
            return "Choose a PNG image. PNG keeps the transparent background around your avatar.";

        // The IHDR chunk always follows the signature, so the size can be checked before decoding.
        int width = ReadBigEndian(data, 16);
        int height = ReadBigEndian(data, 20);
        if (width <= 0 || height <= 0 || width > MaxImageSide || height > MaxImageSide)
            return $"Use an image up to {MaxImageSide} × {MaxImageSide} pixels.";

        var probe = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!probe.LoadImage(data, true))
                return "That PNG could not be read. Export it again and retry.";
        }
        finally
        {
            Object.Destroy(probe);
        }

        try
        {
            Directory.CreateDirectory(LookFolder(lookId));
            string path = ImagePath(lookId, slot);
            string pending = path + ".tmp";
            File.WriteAllBytes(pending, data);
            if (File.Exists(path))
                File.Replace(pending, path, null);
            else
                File.Move(pending, path);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "The image could not be saved on this device.";
        }
    }

    public static void DeleteImage(string lookId, string slot)
    {
        string path = ImagePath(lookId, slot);
        if (File.Exists(path))
            File.Delete(path);
    }

    public static void DeleteLook(string lookId)
    {
        string folder = LookFolder(lookId);
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    public static Texture2D LoadTexture(string lookId, string slot)
    {
        byte[] data;
        try { data = ReadImage(lookId, slot); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return null; }
        if (data == null)
            return null;

        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true)
        {
            name = $"Avatar {slot}",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear
        };
        if (texture.LoadImage(data, true))
            return texture;

        Object.Destroy(texture);
        return null;
    }

    private static bool StartsWith(byte[] data, byte[] prefix)
    {
        for (int i = 0; i < prefix.Length; i++)
            if (data[i] != prefix[i])
                return false;
        return true;
    }

    private static int ReadBigEndian(byte[] data, int offset) =>
        data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3];
}

[DisallowMultipleComponent]
public sealed class StreamAvatar : MonoBehaviour
{
    private const int Idle = 0, Talking = 1, Blink = 2, TalkingBlink = 3;
    private const int SampleWindow = 1024;
    private const float HopDuration = 0.2f;

    private OverlaySettings settings;
    private Action changed;
    private Camera view;
    private SpriteRenderer body;
    private readonly Sprite[] sprites = new Sprite[AvatarLibrary.Slots.Length];
    private readonly List<Texture2D> textures = new List<Texture2D>();
    private string loadedLook;
    private int loadedRevision = int.MinValue; // forces the first Update to load, even when there is no look

    private AudioClip clip;
    private string recordingDevice;
    private float[] samples = new float[SampleWindow];
    private float restartAt = float.PositiveInfinity;
    private float lastLoud = float.NegativeInfinity;

    private float nextBlink;
    private float blinkUntil;
    private float hopStart = float.NegativeInfinity;
    private bool dragging;
    private Vector2 dragOffset;

    public float Level { get; private set; }
    public bool IsTalking { get; private set; }
    public string MicStatus { get; private set; } = "Starting the microphone…";
    public string LookStatus { get; private set; } = "";

    internal void Initialize(OverlaySettings overlay, Action onChanged)
    {
        settings = overlay;
        changed = onChanged;
        view = Camera.main;
        body = gameObject.AddComponent<SpriteRenderer>();
        body.sortingOrder = 100;
        body.enabled = false;
        nextBlink = Time.unscaledTime + Random.Range(2.5f, 6f);
        StartMicrophone();
    }

    internal void RestartMicrophone() => StartMicrophone();

    private void Update()
    {
        if (settings == null || view == null)
            return;

        AvatarLook look = settings.FindLook(settings.activeLook);
        if (look?.id != loadedLook || (look?.revision ?? -1) != loadedRevision)
            LoadLook(look);

        float now = Time.unscaledTime;
        if (now >= restartAt)
            StartMicrophone();
        else if (clip != null && !Microphone.IsRecording(recordingDevice))
        {
            StopMicrophone();
            MicStatus = "The microphone stopped. Retrying…";
            restartAt = now + 3f;
        }

        float raw = ReadLevel();
        Level = raw >= Level ? raw : Mathf.MoveTowards(Level, raw, Time.unscaledDeltaTime * 1.6f);
        if (clip != null && raw >= settings.micThreshold && settings.micThreshold < 1f)
            lastLoud = now;
        bool talking = now - lastLoud <= settings.micHold;
        if (talking && !IsTalking && settings.avatarBounce)
            hopStart = now;
        IsTalking = talking;

        if (now >= nextBlink)
        {
            blinkUntil = now + 0.14f;
            nextBlink = now + Random.Range(2.5f, 6f);
        }

        body.sprite = PickSprite(IsTalking, now < blinkUntil);
        body.enabled = settings.avatarVisible && body.sprite != null;
        body.flipX = settings.avatarMirror;
        if (!body.enabled)
            dragging = false;

        HandlePointer();
        Place(now);
    }

    private Sprite PickSprite(bool talking, bool blinking)
    {
        if (talking)
            return First(blinking ? sprites[TalkingBlink] : null, sprites[Talking], sprites[Idle]);
        return First(blinking ? sprites[Blink] : null, sprites[Idle]);
    }

    private static Sprite First(params Sprite[] choices)
    {
        foreach (Sprite choice in choices)
            if (choice != null)
                return choice;
        return null;
    }

    private float WorldHeight => settings.avatarHeight * view.orthographicSize * 2f;

    private Vector2 Anchor => view.ViewportToWorldPoint(new Vector3(settings.avatarX, settings.avatarY, 0f));

    private void Place(float now)
    {
        float hop = 0f;
        float progress = (now - hopStart) / HopDuration;
        if (progress >= 0f && progress <= 1f)
            hop = Mathf.Sin(progress * Mathf.PI) * WorldHeight * 0.05f;

        Vector2 anchor = Anchor;
        transform.position = new Vector3(anchor.x, anchor.y + hop, -3f);
        transform.localScale = new Vector3(WorldHeight, WorldHeight, 1f);
    }

    private void HandlePointer()
    {
        if (!Application.isFocused || !body.enabled)
        {
            EndDrag();
            return;
        }

        Vector3 mouse = Input.mousePosition;
        bool inWindow = mouse.x >= 0f && mouse.y >= 0f && mouse.x <= Screen.width && mouse.y <= Screen.height;
        Vector2 pointer = view.ScreenToWorldPoint(mouse);
        Bounds bounds = body.bounds;
        bool over = inWindow && bounds.Contains(new Vector3(pointer.x, pointer.y, bounds.center.z));

        if (over && Input.GetMouseButtonDown(0))
        {
            dragging = true;
            dragOffset = Anchor - pointer;
        }

        if (dragging)
        {
            if (Input.GetMouseButton(0))
            {
                Vector3 target = view.WorldToViewportPoint(pointer + dragOffset);
                settings.avatarX = Mathf.Clamp01(target.x);
                settings.avatarY = Mathf.Clamp(target.y, -0.5f * settings.avatarHeight, 1f - 0.1f * settings.avatarHeight);
            }
            else
                EndDrag();
        }

        float scroll = Input.mouseScrollDelta.y;
        if (over && scroll != 0f)
        {
            settings.avatarHeight = Mathf.Clamp(settings.avatarHeight * Mathf.Pow(1.08f, scroll),
                OverlaySettings.MinAvatarHeight, OverlaySettings.MaxAvatarHeight);
            changed();
        }
    }

    private void EndDrag()
    {
        if (!dragging)
            return;
        dragging = false;
        changed();
    }

    private void LoadLook(AvatarLook look)
    {
        UnloadLook();
        loadedLook = look?.id;
        loadedRevision = look?.revision ?? -1;
        if (look == null)
        {
            LookStatus = settings.looks.Count == 0 ? "Add a look to show your avatar." : "Choose a look to show your avatar.";
            return;
        }

        Texture2D idle = AvatarLibrary.LoadTexture(look.id, AvatarLibrary.Slots[Idle]);
        if (idle == null)
        {
            LookStatus = $"“{look.name}” needs a mouth-closed image before it can appear.";
            return;
        }

        // Every image in a look shares the idle image's scale, so differently sized frames keep their proportions.
        float pixelsPerUnit = idle.height;
        sprites[Idle] = MakeSprite(idle, pixelsPerUnit);
        for (int slot = 1; slot < sprites.Length; slot++)
        {
            Texture2D texture = AvatarLibrary.LoadTexture(look.id, AvatarLibrary.Slots[slot]);
            if (texture != null)
                sprites[slot] = MakeSprite(texture, pixelsPerUnit);
        }
        LookStatus = "";
    }

    private Sprite MakeSprite(Texture2D texture, float pixelsPerUnit)
    {
        textures.Add(texture);
        return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0f),
            pixelsPerUnit, 0, SpriteMeshType.FullRect);
    }

    private void UnloadLook()
    {
        if (body != null)
            body.sprite = null;
        for (int i = 0; i < sprites.Length; i++)
        {
            if (sprites[i] != null)
                Destroy(sprites[i]);
            sprites[i] = null;
        }
        foreach (Texture2D texture in textures)
            Destroy(texture);
        textures.Clear();
    }

    private void StartMicrophone()
    {
        StopMicrophone();
        restartAt = float.PositiveInfinity;
        string[] devices = Microphone.devices;
        if (devices.Length == 0)
        {
            MicStatus = "No microphone found. Connect one and it will be picked up automatically.";
            restartAt = Time.unscaledTime + 3f;
            return;
        }

        string chosen = settings.micDevice;
        bool missing = !string.IsNullOrEmpty(chosen) && Array.IndexOf(devices, chosen) < 0;
        string device = string.IsNullOrEmpty(chosen) || missing ? null : chosen;

        Microphone.GetDeviceCaps(device, out int minimum, out int maximum);
        int frequency = minimum == 0 && maximum == 0 ? 48000 : Mathf.Clamp(48000, minimum, maximum);
        clip = Microphone.Start(device, true, 1, frequency);
        if (clip == null)
        {
            MicStatus = "The microphone could not start. Check Windows microphone privacy settings. Retrying…";
            restartAt = Time.unscaledTime + 3f;
            return;
        }

        recordingDevice = device;
        if (samples.Length != SampleWindow * clip.channels)
            samples = new float[SampleWindow * clip.channels];
        MicStatus = missing
            ? $"“{chosen}” is unavailable, so the default microphone is in use."
            : $"Listening to {device ?? "the default microphone"}.";
    }

    private void StopMicrophone()
    {
        if (clip != null)
        {
            Microphone.End(recordingDevice);
            Destroy(clip);
        }
        clip = null;
        recordingDevice = null;
        Level = 0f;
    }

    private float ReadLevel()
    {
        if (clip == null)
            return 0f;

        // Read the newest window of samples. GetData wraps around the end of the looping clip.
        int start = Microphone.GetPosition(recordingDevice) - samples.Length / clip.channels;
        if (start < 0)
            start += clip.samples;
        if (!clip.GetData(samples, start))
            return 0f;

        double sum = 0d;
        foreach (float sample in samples)
            sum += sample * sample;
        float rms = Mathf.Sqrt((float)(sum / samples.Length));
        float decibels = 20f * Mathf.Log10(Mathf.Max(rms, 0.000001f));
        return Mathf.InverseLerp(-60f, 0f, decibels);
    }

    private void OnDestroy()
    {
        StopMicrophone();
        UnloadLook();
    }
}
