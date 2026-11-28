using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

/// <summary>Stores the streamer's celebration and chat sounds on disk and loads them as audio clips.</summary>
internal sealed class SoundLibrary : IDisposable
{
    public const int MaxBytes = 25 * 1024 * 1024;
    public static readonly string[] Keys = { "follow", "sub", "raid", "chat" };
    private static readonly string[] Extensions = { ".mp3", ".ogg", ".wav" };

    private sealed class Entry
    {
        public AudioClip Clip;
        public int Revision = int.MinValue;
        public UnityWebRequest Loading;
        public string Status = "";
    }

    private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
    private readonly OverlaySettings settings;

    public SoundLibrary(OverlaySettings overlay)
    {
        settings = overlay;
        foreach (string key in Keys)
            entries[key] = new Entry();
    }

    private static string Folder => Path.Combine(Application.persistentDataPath, "sounds");

    public static bool IsKey(string key) => Array.IndexOf(Keys, key) >= 0;

    public AudioClip Get(string key) => entries.TryGetValue(key, out Entry entry) ? entry.Clip : null;

    public string StatusOf(string key) => entries.TryGetValue(key, out Entry entry) ? entry.Status : "";

    public void Update()
    {
        foreach (string key in Keys)
        {
            Entry entry = entries[key];
            SoundSetting sound = settings.Sound(key);
            if (sound != null && sound.revision != entry.Revision)
                StartLoading(key, entry, sound);
            if (entry.Loading != null && entry.Loading.isDone)
                FinishLoading(entry, sound);
        }
    }

    private void StartLoading(string key, Entry entry, SoundSetting sound)
    {
        CancelLoading(entry);
        DestroyClip(entry);
        entry.Revision = sound.revision;
        if (string.IsNullOrEmpty(sound.fileName))
        {
            entry.Status = "";
            return;
        }

        string path = Path.Combine(Folder, key + sound.extension);
        if (!File.Exists(path))
        {
            entry.Status = "The sound file is missing. Choose it again.";
            return;
        }

        AudioType type = sound.extension switch
        {
            ".mp3" => AudioType.MPEG,
            ".ogg" => AudioType.OGGVORBIS,
            _ => AudioType.WAV
        };
        entry.Loading = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type);
        ((DownloadHandlerAudioClip)entry.Loading.downloadHandler).streamAudio = false;
        entry.Loading.SendWebRequest();
        entry.Status = "Loading…";
    }

    private static void FinishLoading(Entry entry, SoundSetting sound)
    {
        UnityWebRequest request = entry.Loading;
        entry.Loading = null;
        AudioClip clip = null;
        if (request.result == UnityWebRequest.Result.Success)
        {
            try { clip = DownloadHandlerAudioClip.GetContent(request); }
            catch (Exception) { clip = null; }
        }
        request.Dispose();

        if (clip == null || clip.length <= 0f || clip.loadState == AudioDataLoadState.Failed)
        {
            if (clip != null)
                Object.Destroy(clip);
            entry.Status = "This file can’t be played. Use an MP3, OGG (Vorbis), or WAV file.";
            return;
        }

        clip.name = sound.fileName;
        entry.Clip = clip;
        int seconds = Mathf.RoundToInt(clip.length);
        entry.Status = $"{seconds / 60}:{seconds % 60:00}";
    }

    /// <summary>Saves an uploaded sound. Returns null and the file extension when it was stored, or a message for the dashboard.</summary>
    public static string Save(string key, byte[] data, out string extension)
    {
        extension = Detect(data);
        if (extension == null)
            return "Choose an MP3, OGG, or WAV file.";

        try
        {
            Directory.CreateDirectory(Folder);
            Delete(key);
            string path = Path.Combine(Folder, key + extension);
            string pending = path + ".tmp";
            File.WriteAllBytes(pending, data);
            File.Move(pending, path);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "The sound could not be saved on this device.";
        }
    }

    public static void Delete(string key)
    {
        foreach (string extension in Extensions)
        {
            string path = Path.Combine(Folder, key + extension);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    public static bool IsKnownExtension(string extension) => Array.IndexOf(Extensions, extension) >= 0;

    private static string Detect(byte[] data)
    {
        if (data == null || data.Length < 12 || data.Length > MaxBytes)
            return null;
        if (data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' && data[8] == 'W' && data[9] == 'A' && data[10] == 'V' && data[11] == 'E')
            return ".wav";
        if (data[0] == 'O' && data[1] == 'g' && data[2] == 'g' && data[3] == 'S')
            return ".ogg";
        if ((data[0] == 'I' && data[1] == 'D' && data[2] == '3') || (data[0] == 0xFF && (data[1] & 0xE0) == 0xE0))
            return ".mp3";
        return null;
    }

    private static void CancelLoading(Entry entry)
    {
        if (entry.Loading == null)
            return;
        entry.Loading.Abort();
        entry.Loading.Dispose();
        entry.Loading = null;
    }

    private static void DestroyClip(Entry entry)
    {
        if (entry.Clip != null)
            Object.Destroy(entry.Clip);
        entry.Clip = null;
    }

    public void Dispose()
    {
        foreach (Entry entry in entries.Values)
        {
            CancelLoading(entry);
            DestroyClip(entry);
        }
    }
}
