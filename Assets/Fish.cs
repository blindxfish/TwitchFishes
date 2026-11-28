using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Random = UnityEngine.Random;

[RequireComponent(typeof(Rigidbody2D), typeof(SpriteRenderer), typeof(BoxCollider2D))]
public class Fish : MonoBehaviour
{
    [SerializeField] private TMP_Text playerNameText;
    [SerializeField] private GameObject scorePrefab;
    [SerializeField, Min(0.1f)] private float swimSpeed = 2.6f;
    [SerializeField, Min(0.1f)] private float chaseSpeed = 7f;
    [SerializeField, Min(0.1f)] private float acceleration = 7f;

    private const float LeapGravity = 30f;
    private const float TurnSeconds = 0.3f;
    private static readonly int WaveSpeed = Shader.PropertyToID("_WaveSpeed");
    private static readonly int RandomSeed = Shader.PropertyToID("_RandomSeed");
    private static readonly List<Fish> active = new List<Fish>();

    /// <summary>Raised with a world position whenever a fish splashes into the water or pops away.</summary>
    public static event Action<Vector2> Splashed;
    public static IReadOnlyList<Fish> Active => active;

    private Rigidbody2D body;
    private SpriteRenderer sprite;
    private Transform visual;
    private BoxCollider2D hitbox;
    private TwitchChat owner;
    private Water water;
    private BoxCollider2D spawnArea;
    private float pace;
    private float fallGravity;
    private float size = 1f;

    // Steering
    private Vector2 heading = Vector2.right;
    private float speed;
    private float direction = 1f;
    private float nextDecision;
    private float burstUntil;
    private float nextBurst;
    private float hoverUntil;
    private float noiseSeed;
    private Vector2? goal;
    private float goalSpeed;

    // Leaps, exits and the drawn pose
    private bool leaping;
    private float leapVelocity;
    private float spin;
    private float spinRate;
    private bool vanishing;
    private float facing = 1f;
    private float facingTarget = 1f;
    private float pitch;

    public string Login { get; private set; }
    public string DisplayName { get; private set; }
    public bool IsSwimming { get; private set; }
    public bool IsRespawning { get; private set; }
    public bool IsVisitor { get; private set; }
    public Vector2 Position => body.position;
    public Vector2 Heading => heading;
    public float CruiseSpeed => swimSpeed * pace;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        hitbox = GetComponent<BoxCollider2D>();
        fallGravity = body.gravityScale;
        noiseSeed = Random.Range(0f, 1000f);

        // Draw the fish on a child so it can tilt, turn and leap without rotating its collider or name label.
        SpriteRenderer root = GetComponent<SpriteRenderer>();
        visual = new GameObject("Body").transform;
        visual.SetParent(transform, false);
        sprite = visual.gameObject.AddComponent<SpriteRenderer>();
        sprite.sprite = root.sprite;
        sprite.sharedMaterial = root.sharedMaterial;
        sprite.color = root.color;
        sprite.sortingLayerID = root.sortingLayerID;
        sprite.sortingOrder = root.sortingOrder;
        root.enabled = false;
    }

    private void OnEnable() => active.Add(this);
    private void OnDisable() => active.Remove(this);

    public void Initialize(TwitchChat manager, Water tank, BoxCollider2D spawn, string login, string displayName, Sprite appearance,
        bool visitor = false)
    {
        owner = manager;
        water = tank;
        spawnArea = spawn;
        IsVisitor = visitor;
        Login = login;
        SetDisplayName(displayName);
        if (appearance != null)
            sprite.sprite = appearance;

        var wave = new MaterialPropertyBlock();
        sprite.GetPropertyBlock(wave);
        wave.SetFloat(WaveSpeed, Random.Range(4.5f, 7f));
        wave.SetFloat(RandomSeed, Random.Range(0f, 20f));
        sprite.SetPropertyBlock(wave);
        pace = Random.Range(0.75f, 1.25f);
        DropIntoTank();
    }

    public void SetSize(float scale)
    {
        size = scale;
        transform.localScale = new Vector3(scale, scale, 1f);
        // Counter-scale the label so names stay readable however small the fish gets.
        playerNameText.transform.localScale = new Vector3(1f / scale, 1f / scale, 1f);
    }

    public void SetDisplayName(string displayName)
    {
        DisplayName = displayName;
        gameObject.name = string.IsNullOrEmpty(displayName) ? "Visitor fish" : displayName;
        playerNameText.text = displayName;
    }

    public void SetTint(Color color) => sprite.color = color;

    /// <summary>Steer toward a point (for celebrations and schools) until <see cref="ReleaseGoal"/>.</summary>
    public void SwimTo(Vector2 point, float maxSpeed)
    {
        goal = point;
        goalSpeed = maxSpeed;
    }

    public void ReleaseGoal() => goal = null;

    /// <summary>Jump out of the water in an arc, sometimes with a flip, and splash back in.</summary>
    public void Leap()
    {
        if (!IsSwimming || leaping || vanishing || water == null)
            return;

        float surface = water.Area.bounds.max.y;
        float rise = Mathf.Max(0.4f, surface - body.position.y) + Random.Range(0.8f, 1.7f) * Mathf.Max(size, 0.5f);
        leapVelocity = Mathf.Sqrt(2f * LeapGravity * rise);
        float airtime = 2f * leapVelocity / LeapGravity;
        spinRate = Random.value < 0.5f ? 360f / airtime * (facing >= 0f ? -1f : 1f) : 0f;
        leaping = true;
    }

    /// <summary>Pop away in a burst of bubbles, then remove the fish.</summary>
    public void Vanish()
    {
        if (vanishing)
            return;
        vanishing = true;
        StartCoroutine(PopAway());
    }

    private void DropIntoTank()
    {
        Bounds bounds = spawnArea.bounds;
        body.position = new Vector2(Random.Range(bounds.min.x, bounds.max.x), Random.Range(bounds.min.y, bounds.max.y));
        body.linearVelocity = Vector2.zero;
        body.gravityScale = fallGravity;
        body.simulated = true;
        IsSwimming = false;
        IsRespawning = false;
        leaping = false;
        spin = 0f;
        direction = Random.value < 0.5f ? -1f : 1f;
        facing = facingTarget = direction;
        sprite.enabled = true;
        playerNameText.enabled = true;
    }

    private void FixedUpdate()
    {
        if (!IsSwimming || vanishing)
            return;

        float dt = Time.fixedDeltaTime;
        float now = Time.fixedTime;
        Vector2 position = body.position;
        Bounds bounds = water.Area.bounds;
        Vector2 margin = new Vector2(0.7f, 0.55f) * size;
        var lower = (Vector2)bounds.min + margin;
        var upper = (Vector2)bounds.max - margin;

        if (leaping)
        {
            ContinueLeap(position, lower, upper, dt);
            return;
        }

        Vector2 desired;
        float desiredSpeed;
        float turnRate;
        fishFood food = goal.HasValue ? null : water.FindClosestFood(position);
        if (goal.HasValue)
        {
            Vector2 offset = goal.Value - position;
            float distance = offset.magnitude;
            desired = distance > 0.05f ? offset / distance : heading;
            desiredSpeed = Mathf.Min(goalSpeed, distance * 2.5f);
            turnRate = 400f;
        }
        else if (food != null)
        {
            Vector2 offset = (Vector2)food.transform.position - position;
            desired = offset.sqrMagnitude > 0.0001f ? offset.normalized : heading;
            desiredSpeed = chaseSpeed * pace;
            turnRate = 520f;
        }
        else
        {
            desired = Wander(now, position, lower, upper);
            desiredSpeed = PickCruiseSpeed(now);
            turnRate = now < burstUntil ? 160f : 90f;
        }

        Vector2 crowd = Separation(position);
        if (crowd != Vector2.zero)
            desired = (desired + crowd * (food != null ? 0.3f : 1f)).normalized;

        heading = Steer(heading, desired, turnRate * dt);
        // Real fish dart with a tail beat, then glide: speed up quickly and slow down gently.
        float rate = desiredSpeed > speed ? acceleration * 1.6f : acceleration * 0.45f;
        speed = Mathf.MoveTowards(speed, desiredSpeed, rate * dt);

        Vector2 nextPosition = position + heading * (speed * dt);
        nextPosition.x = Mathf.Clamp(nextPosition.x, lower.x, upper.x);
        nextPosition.y = Mathf.Clamp(nextPosition.y, lower.y, upper.y);
        body.linearVelocity = (nextPosition - position) / dt;
    }

    private Vector2 Wander(float now, Vector2 position, Vector2 lower, Vector2 upper)
    {
        if (now >= nextDecision)
        {
            nextDecision = now + Random.Range(3f, 9f);
            if (Random.value < 0.3f)
                direction = -direction;
        }

        float room = 1.6f * size + 0.6f;
        if (position.x <= lower.x + room && direction < 0f)
            direction = 1f;
        else if (position.x >= upper.x - room && direction > 0f)
            direction = -1f;

        // Drift up and down smoothly, mostly swimming level, and stay off the surface and the floor.
        float climb = (Mathf.PerlinNoise(noiseSeed, now * 0.22f) - 0.5f) * 1.2f;
        float edge = Mathf.Min(0.8f, (upper.y - lower.y) * 0.25f);
        if (position.y < lower.y + edge)
            climb = Mathf.Max(climb, 0.35f);
        else if (position.y > upper.y - edge)
            climb = Mathf.Min(climb, -0.35f);
        return new Vector2(direction, climb).normalized;
    }

    private float PickCruiseSpeed(float now)
    {
        float cruise = swimSpeed * pace;
        if (now < hoverUntil)
            return cruise * 0.12f;

        if (now >= nextBurst)
        {
            if (Random.value < 0.12f)
            {
                hoverUntil = now + Random.Range(1.2f, 3f);
                nextBurst = hoverUntil + Random.Range(0.2f, 0.8f);
                return cruise * 0.12f;
            }
            burstUntil = now + Random.Range(0.25f, 0.55f);
            nextBurst = now + Random.Range(1.1f, 3.2f);
        }
        return now < burstUntil ? cruise * 1.8f : cruise * 0.7f;
    }

    private Vector2 Separation(Vector2 position)
    {
        float radius = 1.1f * size + 0.3f;
        Vector2 push = Vector2.zero;
        foreach (Fish other in active)
        {
            if (other == this || !other.IsSwimming)
                continue;
            Vector2 away = position - other.body.position;
            float distance = away.magnitude;
            if (distance < radius && distance > 0.0001f)
                push += away / distance * (1f - distance / radius);
        }
        return push;
    }

    private static Vector2 Steer(Vector2 from, Vector2 to, float maxDegrees)
    {
        float current = Mathf.Atan2(from.y, from.x) * Mathf.Rad2Deg;
        float target = Mathf.Atan2(to.y, to.x) * Mathf.Rad2Deg;
        float angle = Mathf.MoveTowardsAngle(current, target, maxDegrees) * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
    }

    private void ContinueLeap(Vector2 position, Vector2 lower, Vector2 upper, float dt)
    {
        leapVelocity -= LeapGravity * dt;
        spin += spinRate * dt;
        float drift = (heading.x >= 0f ? 1f : -1f) * Mathf.Max(speed, 1f) * 0.6f;
        Vector2 next = position + new Vector2(drift, leapVelocity) * dt;
        next.x = Mathf.Clamp(next.x, lower.x, upper.x);
        body.linearVelocity = (next - position) / dt;

        if (leapVelocity < 0f && next.y <= upper.y)
        {
            leaping = false;
            spin = Mathf.DeltaAngle(0f, spin);
            speed = Mathf.Min(speed, swimSpeed * pace);
            heading = new Vector2(drift >= 0f ? 1f : -1f, -0.5f).normalized;
            Splashed?.Invoke(new Vector2(position.x, water.Area.bounds.max.y));
        }
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        Vector2 velocity = body.simulated ? body.linearVelocity : Vector2.zero;
        float targetPitch;
        if (!IsSwimming)
            targetPitch = Mathf.Clamp(Mathf.Atan2(velocity.y, Mathf.Abs(velocity.x) + 1f) * Mathf.Rad2Deg, -70f, 30f);
        else if (leaping)
            targetPitch = Mathf.Clamp(Mathf.Atan2(velocity.y, Mathf.Abs(velocity.x) + 2f) * Mathf.Rad2Deg, -60f, 60f);
        else
        {
            if (Mathf.Abs(velocity.x) > 0.2f)
                facingTarget = Mathf.Sign(velocity.x);
            targetPitch = Mathf.Clamp(Mathf.Atan2(velocity.y, Mathf.Abs(velocity.x) + 0.8f) * Mathf.Rad2Deg, -30f, 30f);
        }

        // Turning around squeezes the fish through its side view instead of snapping it to face the other way.
        facing = Mathf.MoveTowards(facing, facingTarget, dt * 2f / TurnSeconds);
        pitch = Mathf.LerpAngle(pitch, targetPitch, 1f - Mathf.Exp(-7f * dt));
        if (!leaping)
            spin = Mathf.MoveTowardsAngle(spin, 0f, 540f * dt);

        float side = facing >= 0f ? 1f : -1f;
        float cruise = Mathf.Max(swimSpeed * pace, 0.1f);
        float stretch = 1f + Mathf.Clamp01((speed - cruise) / cruise) * 0.06f;
        float bob = IsSwimming && !leaping ? Mathf.Sin(Time.time * 2.1f + noiseSeed) * 0.04f : 0f;
        visual.localScale = new Vector3(Mathf.Max(Mathf.Abs(facing), 0.08f) * side * stretch, 1f / stretch, 1f);
        visual.localPosition = new Vector3(0f, bob, 0f);
        visual.localRotation = Quaternion.Euler(0f, 0f, pitch * side + spin);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (IsRespawning || water == null)
            return;

        if (other == water.Area)
        {
            if (IsSwimming)
                return;

            // Keep some of the dive so the fish glides in rather than stopping dead at the surface.
            IsSwimming = true;
            body.gravityScale = 0f;
            heading = new Vector2(direction, -0.7f).normalized;
            speed = Mathf.Min(body.linearVelocity.magnitude * 0.35f, chaseSpeed * pace);
            nextDecision = Time.fixedTime + Random.Range(2f, 6f);
            Splashed?.Invoke(new Vector2(body.position.x, water.Area.bounds.max.y));
        }
        else if (other.TryGetComponent(out fishFood food) && food.TryConsume())
        {
            owner.AddScore(this, 1);
            if (!IsVisitor)
                ShowScore("+1", new Color(0.48f, 1f, 0.72f));
        }
    }

    public void Eaten()
    {
        if (IsRespawning)
            return;

        IsRespawning = true;
        IsSwimming = false;
        leaping = false;
        goal = null;
        body.simulated = false;
        sprite.enabled = false;
        playerNameText.enabled = false;
        owner.AddScore(this, -25);
        ShowScore("−25", new Color(1f, 0.51f, 0.43f));
        StartCoroutine(Respawn());
    }

    private IEnumerator Respawn()
    {
        yield return new WaitForSeconds(3f);
        DropIntoTank();
    }

    private IEnumerator PopAway()
    {
        body.linearVelocity = Vector2.zero;
        Splashed?.Invoke(body.position);
        Vector3 start = transform.localScale;
        for (float time = 0f; time < 0.35f; time += Time.deltaTime)
        {
            transform.localScale = start * (1f - time / 0.35f);
            yield return null;
        }
        Destroy(gameObject);
    }

    private void ShowScore(string change, Color color)
    {
        var position = transform.position + new Vector3(0f, hitbox.size.y * 0.5f * size + 0.2f, -0.1f);
        var effect = Instantiate(scorePrefab, position, Quaternion.identity).GetComponent<TMP_Text>();
        effect.richText = false;
        effect.text = $"{DisplayName} {change}";
        effect.color = color;
        Destroy(effect.gameObject, 2f);
        StartCoroutine(FloatAndFade(effect, position, color));
    }

    private IEnumerator FloatAndFade(TMP_Text effect, Vector3 origin, Color color)
    {
        const float duration = 1.8f;
        for (float time = 0f; time < duration && effect != null; time += Time.deltaTime)
        {
            float progress = time / duration;
            effect.transform.position = origin + Vector3.up * (1.1f * progress);
            color.a = 1f - progress * progress;
            effect.color = color;
            yield return null;
        }
        if (effect != null)
            Destroy(effect.gameObject);
    }
}
