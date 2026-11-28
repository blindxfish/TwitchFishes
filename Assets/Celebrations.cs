using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Random = UnityEngine.Random;

internal enum CelebrationKind { Follow, Sub, Gift, Raid }

internal sealed class CelebrationRequest
{
    public CelebrationKind Kind;
    public string Login = "";
    public string Name = "";
    public int Count;
    public int Months = 1;
    public int Tier = 1;
    public readonly List<string> Followers = new List<string>();
}

/// <summary>Plays follow, sub, gift and raid celebrations one at a time, plus chat blips.</summary>
[DisallowMultipleComponent]
public sealed class Celebrations : MonoBehaviour
{
    private const int MaxQueue = 60;
    private const int MaxParticles = 700;
    private const int MaxVisitors = 30;
    private const float VisitorStay = 45f;
    private static readonly Color Gold = new Color(1f, 0.82f, 0.25f);

    private enum Effect { Confetti, Bubble, Sparkle, Spot }

    private sealed class Particle
    {
        public SpriteRenderer Renderer;
        public Effect Kind;
        public Vector2 Position;
        public Vector2 Velocity;
        public Vector2 Orbit;
        public Vector2 OrbitSpeed;
        public float Age;
        public float Life;
        public float Size;
        public float Angle;
        public float Spin;
        public float Phase;
        public bool Active;
    }

    private readonly Queue<CelebrationRequest> queue = new Queue<CelebrationRequest>();
    private readonly List<Particle> particles = new List<Particle>();
    private readonly List<SpriteRenderer> lasers = new List<SpriteRenderer>();
    private readonly List<Fish> dancers = new List<Fish>();
    private readonly List<Fish> visitors = new List<Fish>();
    private readonly List<KeyValuePair<Fish, float>> leaps = new List<KeyValuePair<Fish, float>>();

    private OverlaySettings settings;
    private Camera view;
    private Water water;
    private Func<string, Fish> spawnVisitor;
    private Func<string, Fish> findFish;

    private CelebrationRequest current;
    private float startedAt;
    private float endsAt;
    private bool disco;
    private float discoLevel;
    private float nextTint;
    private float nextSparkle;

    private int visitorsToSpawn;
    private float nextVisitorAt;
    private string visitorLeaderName = "";
    private Fish visitorLeader;
    private float visitorsLeaveAt = float.PositiveInfinity;

    private AudioSource music;
    private AudioSource blips;
    private AudioClip defaultBlip;
    private string musicKey = "";
    private bool previewing;
    private bool fading;
    private float lastBlip = float.NegativeInfinity;

    private Sprite square;
    private Sprite hanging;
    private Sprite circle;
    private Sprite ring;
    private Sprite star;
    private Sprite[] ballFrames;
    private Transform ball;
    private SpriteRenderer ballRenderer;
    private SpriteRenderer ballString;
    private TextMeshPro title;
    private TextMeshPro subtitle;
    private float bannerIn;
    private float bannerOut;

    internal SoundLibrary Sounds { get; private set; }
    internal string NowPlaying { get; private set; } = "";
    internal int Waiting => queue.Count;
    internal string PreviewKey => previewing && music.isPlaying ? musicKey : "";

    internal void Initialize(OverlaySettings overlay, Water tank, Func<string, Fish> visitorFactory, Func<string, Fish> fishFinder)
    {
        settings = overlay;
        water = tank;
        view = Camera.main;
        spawnVisitor = visitorFactory;
        findFish = fishFinder;
        Sounds = new SoundLibrary(overlay);

        music = gameObject.AddComponent<AudioSource>();
        music.playOnAwake = false;
        blips = gameObject.AddComponent<AudioSource>();
        blips.playOnAwake = false;
        defaultBlip = CreateBlip();
        if (FindAnyObjectByType<AudioListener>() == null)
            gameObject.AddComponent<AudioListener>();

        square = EffectArt.Square(new Vector2(0.5f, 0.5f));
        hanging = EffectArt.Square(new Vector2(0.5f, 1f));
        circle = EffectArt.Circle();
        ring = EffectArt.Ring();
        star = EffectArt.Star();
        ballFrames = EffectArt.DiscoBall(12);
        CreateDiscoBall();
        title = CreateText("Celebration title", 18f, 120);
        subtitle = CreateText("Celebration subtitle", 10f, 121);
        title.enableVertexGradient = true;
        title.colorGradient = new VertexGradient(new Color(1f, 0.95f, 0.6f), new Color(1f, 0.95f, 0.6f), new Color(1f, 0.62f, 0.1f), new Color(1f, 0.62f, 0.1f));
        Fish.Splashed += Splash;
    }

    internal void Enqueue(CelebrationRequest request)
    {
        if (queue.Count >= MaxQueue && request.Kind == CelebrationKind.Follow)
            return;
        queue.Enqueue(request);
    }

    internal void ChatBlip(bool ownMessage)
    {
        if (settings.chatBlip && !(ownMessage && settings.chatBlipSkipOwn))
            PlayBlip();
    }

    /// <summary>Plays or stops a sound from the dashboard. Returns a message when it can't.</summary>
    internal string Preview(string key)
    {
        if (key == "chat")
        {
            lastBlip = float.NegativeInfinity;
            PlayBlip();
            return null;
        }
        if (current != null)
            return "Wait for the current celebration to finish.";
        if (previewing && music.isPlaying && musicKey == key)
        {
            music.Stop();
            previewing = false;
            return null;
        }

        AudioClip clip = Sounds.Get(key);
        if (clip == null)
            return "Choose a sound for this celebration first.";
        PlayMusic(clip, key);
        previewing = true;
        return null;
    }

    private void Update()
    {
        if (settings == null || view == null || water == null)
            return;

        float now = Time.unscaledTime;
        float dt = Time.unscaledDeltaTime;
        Sounds.Update();

        if (current == null && queue.Count > 0)
            Begin(queue.Dequeue(), now);
        if (current != null)
        {
            Perform(now);
            if (now >= endsAt)
                Finish();
        }

        RunLeaps(now);
        UpdateVisitors(now);
        UpdateParticles(now, dt);
        UpdateDisco(now, dt);
        UpdateBanner(now);
        UpdateMusic(dt);
    }

    private void Begin(CelebrationRequest request, float now)
    {
        if (request.Kind == CelebrationKind.Follow)
        {
            if (request.Followers.Count == 0)
                request.Followers.Add(request.Name);
            // A burst of follows becomes one celebration instead of a long queue.
            while (queue.Count > 0 && queue.Peek().Kind == CelebrationKind.Follow && request.Followers.Count < 50)
                request.Followers.Add(queue.Dequeue().Name);
        }

        current = request;
        startedAt = now;
        string key = request.Kind == CelebrationKind.Follow ? "follow" : request.Kind == CelebrationKind.Raid ? "raid" : "sub";
        AudioClip clip = Sounds.Get(key);
        float shortest = 8f, longest = 20f, fallback = 10f;
        if (request.Kind == CelebrationKind.Follow)
            (shortest, longest, fallback) = (4f, 10f, 5f);
        else if (request.Kind == CelebrationKind.Raid)
            (shortest, longest, fallback) = (12f, 30f, 15f);
        float length = clip != null ? Mathf.Clamp(clip.length, shortest, longest) : fallback;
        endsAt = now + length;
        if (clip != null)
            PlayMusic(clip, key);

        ShowBanner(request, now);
        NowPlaying = Headline(request) + " · " + Subtitle(request);
        Bounds tank = water.Area.bounds;
        switch (request.Kind)
        {
            case CelebrationKind.Follow:
                ScheduleLeaps(now, 0.7f, residentsOnly: false);
                for (int i = 0; i < 26; i++)
                {
                    var start = new Vector2(Random.Range(tank.min.x + 1f, tank.max.x - 1f), tank.min.y + Random.Range(0f, 0.6f));
                    Particle bubble = Spawn(Effect.Bubble, ring, 2, start, new Vector2(0f, Random.Range(1.4f, 2.8f)), 5f, Random.Range(0.2f, 0.45f));
                    if (bubble != null)
                        bubble.Renderer.color = new Color(0.86f, 0.96f, 1f);
                }
                break;
            case CelebrationKind.Sub:
            case CelebrationKind.Gift:
                StartDisco(now);
                Confetti(request.Kind == CelebrationKind.Gift ? 70 + 10 * Mathf.Min(request.Count, 10) : 70);
                dancers.Clear();
                foreach (Fish fish in Fish.Active)
                    if (fish.IsSwimming && !fish.IsVisitor)
                        dancers.Add(fish);
                Fish supporter = findFish(request.Login);
                if (supporter != null)
                    supporter.Leap();
                break;
            case CelebrationKind.Raid:
                StartDisco(now);
                Confetti(110);
                foreach (Fish visitor in visitors)
                    if (visitor != null)
                        visitor.Vanish();
                visitors.Clear();
                visitorLeader = null;
                visitorLeaderName = request.Name;
                visitorsToSpawn = Mathf.Clamp(request.Count, 3, MaxVisitors);
                nextVisitorAt = now + 0.4f;
                visitorsLeaveAt = now + VisitorStay;
                ScheduleLeaps(now + 0.3f, 1.2f, residentsOnly: true);
                break;
        }
    }

    private void Perform(float now)
    {
        if (disco && now >= nextTint)
        {
            nextTint = now + 0.22f;
            int index = 0;
            foreach (Fish fish in Fish.Active)
                fish.SetTint(Color.Lerp(Color.white, DiscoColor(index++ * 0.13f + now * 0.5f), 0.55f));
        }

        if (dancers.Count == 0)
            return;
        if (now > endsAt - 0.8f)
        {
            ReleaseDancers();
            return;
        }

        // Sub celebrations turn the aquarium into a carousel around the middle of the tank.
        dancers.RemoveAll(fish => fish == null || !fish.IsSwimming);
        Bounds tank = water.Area.bounds;
        float turn = (now - startedAt) * 0.35f;
        for (int i = 0; i < dancers.Count; i++)
        {
            float angle = turn + i * Mathf.PI * 2f / dancers.Count;
            var spot = (Vector2)tank.center + new Vector2(Mathf.Cos(angle) * tank.extents.x * 0.62f, Mathf.Sin(angle) * tank.extents.y * 0.45f);
            dancers[i].SwimTo(spot, dancers[i].CruiseSpeed * 3.2f);
        }
    }

    private void Finish()
    {
        ReleaseDancers();
        if (disco)
        {
            disco = false;
            foreach (Fish fish in Fish.Active)
                fish.SetTint(Color.white);
        }
        if (!previewing && music.isPlaying)
            fading = true;
        current = null;
        NowPlaying = "";
    }

    private void ReleaseDancers()
    {
        foreach (Fish fish in dancers)
            if (fish != null)
                fish.ReleaseGoal();
        dancers.Clear();
    }

    private void ScheduleLeaps(float start, float spread, bool residentsOnly)
    {
        foreach (Fish fish in Fish.Active)
            if (!residentsOnly || !fish.IsVisitor)
                leaps.Add(new KeyValuePair<Fish, float>(fish, start + Random.Range(0f, spread)));
    }

    private void RunLeaps(float now)
    {
        for (int i = leaps.Count - 1; i >= 0; i--)
        {
            if (leaps[i].Value > now)
                continue;
            if (leaps[i].Key != null)
                leaps[i].Key.Leap();
            leaps.RemoveAt(i);
        }
    }

    private void UpdateVisitors(float now)
    {
        if (visitorsToSpawn > 0 && now >= nextVisitorAt)
        {
            Fish fish = spawnVisitor(visitorLeader == null ? visitorLeaderName : "");
            if (fish != null)
            {
                visitors.Add(fish);
                if (visitorLeader == null)
                    visitorLeader = fish;
            }
            visitorsToSpawn--;
            nextVisitorAt = now + 0.09f;
        }

        visitors.RemoveAll(fish => fish == null);
        if (visitors.Count == 0)
        {
            visitorLeader = null;
            return;
        }

        // Raiders leave one at a time after a while, the leader last.
        if (visitorsToSpawn == 0 && now >= visitorsLeaveAt && now >= nextVisitorAt)
        {
            visitors[visitors.Count - 1].Vanish();
            visitors.RemoveAt(visitors.Count - 1);
            nextVisitorAt = now + 0.12f;
        }

        if (visitorLeader == null || !visitorLeader.IsSwimming)
            return;

        // The raid party follows its leader in a loose school.
        Vector2 lead = visitorLeader.Position;
        float behind = visitorLeader.Heading.x >= 0f ? -1f : 1f;
        float spacing = Mathf.Max(settings.fishScale, 0.4f);
        for (int i = 1; i < visitors.Count; i++)
        {
            Fish follower = visitors[i];
            if (!follower.IsSwimming)
                continue;
            int slot = i - 1;
            int row = slot / 3 + 1;
            int lane = slot % 3 - 1;
            var offset = new Vector2(behind * row * 1.1f, lane * 0.7f + Mathf.Sin(now * 1.7f + i) * 0.2f) * spacing;
            follower.SwimTo(lead + offset, follower.CruiseSpeed * 3f);
        }
    }

    private void StartDisco(float now)
    {
        disco = true;
        nextTint = now;
        Bounds tank = water.Area.bounds;
        for (int i = 0; i < 22; i++)
        {
            Particle spot = Spawn(Effect.Spot, circle, -1, tank.center, Vector2.zero, endsAt - now, Random.Range(0.35f, 0.7f));
            if (spot == null)
                break;
            spot.Orbit = new Vector2(Random.Range(0.3f, 0.95f) * tank.extents.x, Random.Range(0.5f, 3.2f));
            spot.OrbitSpeed = new Vector2(Random.Range(0.25f, 0.7f), Random.Range(0.4f, 1.1f));
        }
    }

    private void Confetti(int count)
    {
        Rect area = ViewRect;
        for (int i = 0; i < count; i++)
        {
            bool left = i % 2 == 0;
            var origin = new Vector2(left ? area.xMin + 1f : area.xMax - 1f, area.yMin + 1f);
            float angle = Random.Range(58f, 80f) * Mathf.Deg2Rad;
            Vector2 velocity = new Vector2(Mathf.Cos(angle) * (left ? 1f : -1f), Mathf.Sin(angle)) * Random.Range(15f, 25f);
            Particle piece = Spawn(Effect.Confetti, square, 115, origin, velocity, Random.Range(3.2f, 4.5f), Random.Range(0.22f, 0.34f));
            if (piece == null)
                return;
            piece.Spin = Random.Range(-540f, 540f);
            float pick = Random.value;
            piece.Renderer.color = pick < 0.15f ? Color.white : pick < 0.3f ? Gold : DiscoColor(Random.value);
        }
    }

    private void Splash(Vector2 point)
    {
        for (int i = 0; i < 6; i++)
        {
            var velocity = new Vector2(Random.Range(-1.2f, 1.2f), Random.Range(0.5f, 2.2f));
            Particle bubble = Spawn(Effect.Bubble, ring, 2, point, velocity, Random.Range(0.5f, 0.9f), Random.Range(0.12f, 0.24f));
            if (bubble != null)
                bubble.Renderer.color = new Color(0.86f, 0.96f, 1f);
        }
    }

    private Particle Spawn(Effect kind, Sprite art, int order, Vector2 position, Vector2 velocity, float life, float size)
    {
        Particle particle = particles.Find(candidate => !candidate.Active);
        if (particle == null)
        {
            if (particles.Count >= MaxParticles)
                return null;
            var renderer = new GameObject("Effect").AddComponent<SpriteRenderer>();
            renderer.transform.SetParent(transform, false);
            particle = new Particle { Renderer = renderer };
            particles.Add(particle);
        }

        particle.Active = true;
        particle.Kind = kind;
        particle.Position = position;
        particle.Velocity = velocity;
        particle.Age = 0f;
        particle.Life = life;
        particle.Size = size;
        particle.Angle = 0f;
        particle.Spin = 0f;
        particle.Phase = Random.value * Mathf.PI * 2f;
        particle.Renderer.sprite = art;
        particle.Renderer.sortingOrder = order;
        particle.Renderer.color = Color.white;
        particle.Renderer.transform.rotation = Quaternion.identity;
        particle.Renderer.gameObject.SetActive(true);
        return particle;
    }

    private void UpdateParticles(float now, float dt)
    {
        Bounds tank = water.Area.bounds;
        foreach (Particle particle in particles)
        {
            if (!particle.Active)
                continue;

            particle.Age += dt;
            if (particle.Kind == Effect.Spot && !disco && particle.Life > particle.Age + 0.4f)
                particle.Life = particle.Age + 0.4f;
            if (particle.Age >= particle.Life)
            {
                particle.Active = false;
                particle.Renderer.gameObject.SetActive(false);
                continue;
            }

            float remaining = particle.Life - particle.Age;
            float shrink = Mathf.Clamp01(remaining / 0.4f);
            Vector2 scale = Vector2.one * particle.Size;
            float z = -4f;
            switch (particle.Kind)
            {
                case Effect.Confetti:
                    particle.Velocity += Vector2.down * (13f * dt);
                    particle.Velocity *= 1f / (1f + 0.9f * dt);
                    particle.Velocity.x += Mathf.Sin(particle.Age * 5f + particle.Phase) * 2.5f * dt;
                    particle.Position += particle.Velocity * dt;
                    particle.Angle += particle.Spin * dt;
                    // Flipping through its edge makes a flat square read as paper.
                    float flip = Mathf.Max(Mathf.Abs(Mathf.Cos(particle.Age * 9f + particle.Phase)), 0.15f);
                    scale = new Vector2(particle.Size, particle.Size * 0.6f * flip) * shrink;
                    break;
                case Effect.Bubble:
                    particle.Velocity.y = Mathf.MoveTowards(particle.Velocity.y, 2.6f, 3f * dt);
                    particle.Velocity.x = Mathf.MoveTowards(particle.Velocity.x, 0f, 2f * dt);
                    particle.Position += particle.Velocity * dt + new Vector2(Mathf.Sin(particle.Age * 6f + particle.Phase) * 0.4f * dt, 0f);
                    if (particle.Position.y > tank.max.y && remaining > 0.12f)
                        particle.Life = particle.Age + 0.12f;
                    // Bubbles pop: they swell a little in their last moment.
                    scale *= remaining < 0.12f ? 1.35f : Mathf.Clamp01(particle.Age / 0.15f);
                    z = -1f;
                    break;
                case Effect.Sparkle:
                    particle.Angle += 160f * dt;
                    scale *= Mathf.Sin(Mathf.PI * particle.Age / particle.Life);
                    z = -5.5f;
                    break;
                case Effect.Spot:
                    particle.Position = (Vector2)tank.center + new Vector2(0f, 1.6f) + new Vector2(
                        particle.Orbit.x * Mathf.Sin(particle.OrbitSpeed.x * now + particle.Phase),
                        particle.Orbit.y * Mathf.Sin(particle.OrbitSpeed.y * now + particle.Phase * 1.3f) - 1.4f);
                    particle.Renderer.color = DiscoColor(particle.Phase / (Mathf.PI * 2f) + now * 0.3f);
                    scale *= Mathf.Min(shrink, Mathf.Clamp01(particle.Age / 0.4f)) * (1f + Mathf.Sin(now * 5f + particle.Phase) * 0.15f);
                    z = 1f;
                    break;
            }

            Transform target = particle.Renderer.transform;
            target.position = new Vector3(particle.Position.x, particle.Position.y, z);
            target.localScale = new Vector3(scale.x, scale.y, 1f);
            target.rotation = Quaternion.Euler(0f, 0f, particle.Angle);
        }
    }

    private void CreateDiscoBall()
    {
        ball = new GameObject("Disco ball").transform;
        ball.SetParent(transform, false);
        ballRenderer = ball.gameObject.AddComponent<SpriteRenderer>();
        ballRenderer.sortingOrder = 110;
        ballString = new GameObject("Disco ball string").AddComponent<SpriteRenderer>();
        ballString.transform.SetParent(transform, false);
        ballString.sprite = hanging;
        ballString.color = new Color(0.75f, 0.75f, 0.8f);
        ballString.sortingOrder = 109;
        for (int i = 0; i < 4; i++)
        {
            var laser = new GameObject("Disco laser").AddComponent<SpriteRenderer>();
            laser.transform.SetParent(transform, false);
            laser.sprite = hanging;
            laser.sortingOrder = 108;
            lasers.Add(laser);
        }
        SetDiscoVisible(false);
    }

    private void SetDiscoVisible(bool visible)
    {
        ball.gameObject.SetActive(visible);
        ballString.gameObject.SetActive(visible);
        foreach (SpriteRenderer laser in lasers)
            laser.gameObject.SetActive(false);
    }

    private void UpdateDisco(float now, float dt)
    {
        float previous = discoLevel;
        discoLevel = Mathf.MoveTowards(discoLevel, disco ? 1f : 0f, dt / 0.9f);
        if (discoLevel <= 0f)
        {
            if (previous > 0f)
                SetDiscoVisible(false);
            return;
        }
        if (previous <= 0f)
            SetDiscoVisible(true);

        // The ball drops in from above the window, turns, and throws lasers and sparkles.
        Rect area = ViewRect;
        float drop = Mathf.SmoothStep(0f, 1f, discoLevel);
        var hang = new Vector2(water.Area.bounds.center.x, Mathf.Lerp(area.yMax + 2.5f, area.yMax - 3.4f, drop));
        ball.position = new Vector3(hang.x, hang.y, -5f);
        ball.localScale = new Vector3(2.6f, 2.6f, 1f);
        ballRenderer.sprite = ballFrames[Mathf.FloorToInt(now * 10f) % ballFrames.Length];
        float top = area.yMax + 3f;
        ballString.transform.position = new Vector3(hang.x, top, -5f);
        ballString.transform.localScale = new Vector3(0.06f, Mathf.Max(top - hang.y - 1.2f, 0f), 1f);

        bool beams = disco && discoLevel >= 1f;
        float reach = hang.y - water.Area.bounds.min.y;
        for (int i = 0; i < lasers.Count; i++)
        {
            SpriteRenderer laser = lasers[i];
            laser.gameObject.SetActive(beams);
            if (!beams)
                continue;
            float sweep = Mathf.Sin(now * 1.1f + i * 1.7f) * 38f;
            laser.transform.position = new Vector3(hang.x, hang.y, -4.5f);
            laser.transform.rotation = Quaternion.Euler(0f, 0f, sweep);
            laser.transform.localScale = new Vector3(0.08f, reach / Mathf.Cos(sweep * Mathf.Deg2Rad), 1f);
            laser.color = DiscoColor(i * 0.25f + now * 0.4f);
        }

        if (disco && now >= nextSparkle)
        {
            nextSparkle = now + 0.12f;
            Vector2 point = hang + Random.insideUnitCircle * 1.4f;
            Particle sparkle = Spawn(Effect.Sparkle, star, 112, point, Vector2.zero, 0.45f, Random.Range(0.5f, 0.9f));
            if (sparkle != null)
                sparkle.Renderer.color = Random.value < 0.5f ? Color.white : Gold;
        }
    }

    private TextMeshPro CreateText(string name, float fontSize, int order)
    {
        var text = new GameObject(name).AddComponent<TextMeshPro>();
        text.transform.SetParent(transform, false);
        text.richText = false;
        text.fontSize = fontSize;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(44f, 4f);
        text.outlineWidth = 0.22f;
        text.outlineColor = new Color32(24, 12, 48, 255);
        text.sortingOrder = order;
        text.gameObject.SetActive(false);
        return text;
    }

    private void ShowBanner(CelebrationRequest request, float now)
    {
        title.text = Headline(request);
        subtitle.text = Subtitle(request);
        bannerIn = now;
        bannerOut = endsAt - 0.35f;
        float surface = water.Area.bounds.max.y;
        float middle = water.Area.bounds.center.x;
        title.transform.position = new Vector3(middle, surface + 3.3f, -6f);
        subtitle.transform.position = new Vector3(middle, surface + 1.7f, -6f);
        title.gameObject.SetActive(true);
        subtitle.gameObject.SetActive(true);
    }

    private void UpdateBanner(float now)
    {
        if (!title.gameObject.activeSelf)
            return;

        float leave = Mathf.Clamp01((now - bannerOut) / 0.35f);
        if (leave >= 1f)
        {
            title.gameObject.SetActive(false);
            subtitle.gameObject.SetActive(false);
            return;
        }

        float age = now - bannerIn;
        float exit = 1f - leave * leave;
        float pulse = 1f + Mathf.Sin(age * 6f) * 0.025f;
        title.transform.localScale = Vector3.one * (EaseOutBack(Mathf.Clamp01(age / 0.4f)) * exit * pulse);
        title.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Sin(age * 2.3f) * 2.5f);
        subtitle.transform.localScale = Vector3.one * (EaseOutBack(Mathf.Clamp01((age - 0.12f) / 0.4f)) * exit);
    }

    private static string Headline(CelebrationRequest request)
    {
        switch (request.Kind)
        {
            case CelebrationKind.Follow:
                return request.Followers.Count > 1 ? $"{request.Followers.Count} NEW FOLLOWERS" : "NEW FOLLOWER";
            case CelebrationKind.Sub:
                return request.Months > 1 ? "RESUB!" : "NEW SUB!";
            case CelebrationKind.Gift:
                return "GIFT SUBS!";
            default:
                return "RAID!";
        }
    }

    private static string Subtitle(CelebrationRequest request)
    {
        string name = Shorten(request.Name);
        switch (request.Kind)
        {
            case CelebrationKind.Follow:
                if (request.Followers.Count <= 1)
                    return name;
                int shown = Mathf.Min(3, request.Followers.Count);
                string names = string.Join(", ", request.Followers.GetRange(0, shown).ConvertAll(Shorten));
                return request.Followers.Count > shown ? $"{names} and {request.Followers.Count - shown} more" : names;
            case CelebrationKind.Sub:
                string tier = request.Tier > 1 ? $" · Tier {request.Tier}" : "";
                return request.Months > 1 ? $"{name}{tier} · {request.Months} months" : name + tier;
            case CelebrationKind.Gift:
                return $"{name} gifted {request.Count} sub{(request.Count == 1 ? "" : "s")}";
            default:
                return $"{name} brought {request.Count} raider{(request.Count == 1 ? "" : "s")}";
        }
    }

    private static string Shorten(string name)
    {
        name = string.IsNullOrWhiteSpace(name) ? "Someone" : name.Trim();
        return name.Length > 25 ? name.Substring(0, 24) + "…" : name;
    }

    private void PlayMusic(AudioClip clip, string key)
    {
        music.Stop();
        music.clip = clip;
        music.loop = false;
        musicKey = key;
        previewing = false;
        fading = false;
        music.volume = settings.Sound(key).volume;
        music.Play();
    }

    private void UpdateMusic(float dt)
    {
        if (!music.isPlaying)
        {
            previewing = false;
            fading = false;
            return;
        }
        if (fading)
        {
            music.volume = Mathf.MoveTowards(music.volume, 0f, dt / 1.2f);
            if (music.volume <= 0.001f)
            {
                music.Stop();
                fading = false;
            }
        }
        else
            music.volume = settings.Sound(musicKey)?.volume ?? music.volume;
    }

    private void PlayBlip()
    {
        float now = Time.unscaledTime;
        if (now - lastBlip < 0.08f)
            return;
        lastBlip = now;
        AudioClip custom = Sounds.Get("chat");
        blips.pitch = custom != null ? 1f : Random.Range(0.94f, 1.08f);
        blips.PlayOneShot(custom != null ? custom : defaultBlip, settings.Sound("chat").volume);
    }

    // A short rising "bloop" so chat is audible without any sound files.
    private static AudioClip CreateBlip()
    {
        const int rate = 44100;
        const float seconds = 0.09f;
        int length = Mathf.RoundToInt(rate * seconds);
        var data = new float[length];
        double phase = 0d;
        for (int i = 0; i < length; i++)
        {
            float time = i / (float)rate;
            phase += 2d * Math.PI * Mathf.Lerp(1250f, 1900f, time / seconds) / rate;
            float envelope = Mathf.Min(1f, time / 0.004f) * Mathf.Exp(-time * 38f);
            data[i] = (float)Math.Sin(phase) * envelope * 0.45f;
        }
        AudioClip clip = AudioClip.Create("Chat blip", length, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // Bright colours that skip the hues near the chroma key, so effects never turn see-through in OBS.
    private Color DiscoColor(float hue)
    {
        const float band = 0.14f;
        float key = settings.keyColor switch { 1 => 2f / 3f, 2 => 5f / 6f, _ => 1f / 3f };
        float shifted = Mathf.Repeat(key + band + Mathf.Repeat(hue, 1f) * (1f - 2f * band), 1f);
        return Color.HSVToRGB(shifted, 0.85f, 1f);
    }

    private Rect ViewRect
    {
        get
        {
            float height = view.orthographicSize * 2f;
            float width = height * view.aspect;
            Vector3 middle = view.transform.position;
            return new Rect(middle.x - width / 2f, middle.y - height / 2f, width, height);
        }
    }

    private static float EaseOutBack(float t)
    {
        const float overshoot = 1.70158f;
        float shifted = t - 1f;
        return 1f + (overshoot + 1f) * shifted * shifted * shifted + overshoot * shifted * shifted;
    }

    private void OnDestroy()
    {
        Fish.Splashed -= Splash;
        Sounds?.Dispose();
    }
}
