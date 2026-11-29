using System;
using System.Collections.Generic;
using UnityEngine;

namespace TableTennisPhysics
{
    /// <summary>Complete physical state of the ball. Spin is angular velocity in rad/s (world space).</summary>
    public struct BallState
    {
        public Vector3 position;
        public Vector3 velocity;
        public Vector3 spin;
    }

    /// <summary>Sent with <see cref="TableTennisBall.Bounced"/> for scoring, audio and effects.</summary>
    public struct BounceInfo
    {
        public TableTennisSurface surface; // null if the collider has no TableTennisSurface
        public TableTennisSurface.Kind kind;
        public Collider collider;
        public Vector3 point;
        public Vector3 normal;
        public float impactSpeed;          // closing speed along the normal, m/s
    }

    /// <summary>
    /// Self-contained table tennis ball simulation: gravity, air drag, Magnus force
    /// (topspin dips, backspin floats, sidespin curves) and spin-aware bounces off
    /// the table, net and rackets.
    ///
    /// Do NOT add a Rigidbody. The ball needs no collider either; if it has one, put
    /// the ball on a layer that is excluded from Collision Mask.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class TableTennisBall : MonoBehaviour
    {
        [Tooltip("Shared settings asset with the realistic/arcade sliders. A default one is created if left empty.")]
        public TableTennisPhysicsSettings settings;

        [Tooltip("Layers the ball collides with.")]
        public LayerMask collisionMask = ~0;

        [Tooltip("Layers used by Predict(). Exclude the racket layer so previews pass through rackets.")]
        public LayerMask predictionMask = ~0;

        [Tooltip("Uncheck to freeze the ball, e.g. while it is held for a serve.")]
        public bool simulate = true;

        /// <summary>Raised on every contact with a surface.</summary>
        public event Action<BounceInfo> Bounced;

        public Vector3 Velocity { get { return _state.velocity; } set { _state.velocity = value; } }

        /// <summary>Angular velocity in rad/s, world space.</summary>
        public Vector3 Spin { get { return _state.spin; } set { _state.spin = value; } }

        public float SpinRpm { get { return _state.spin.magnitude * RadToRpm; } }

        /// <summary>Spin about the axis across the direction of travel, in rpm. Positive is topspin, negative backspin.</summary>
        public float TopspinRpm
        {
            get
            {
                Vector3 forward = _state.velocity;
                forward.y = 0f;
                if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
                Vector3 axis = Vector3.Cross(Vector3.up, forward).normalized;
                return Vector3.Dot(_state.spin, axis) * RadToRpm;
            }
        }

        /// <summary>Spin about the vertical axis in rpm. Positive curves the ball to the right.</summary>
        public float SidespinRpm { get { return _state.spin.y * RadToRpm; } }

        public BallState State { get { return _state; } }

        public const float RpmToRad = Mathf.PI / 30f;
        public const float RadToRpm = 30f / Mathf.PI;

        private const float Skin = 0.001f;        // gap kept between ball and surfaces
        private const float RestSpeed = 0.12f;    // impacts slower than this do not bounce
        private const int MaxBouncesPerStep = 3;

        private struct Contact
        {
            public float time;
            public Vector3 center;
            public Vector3 normal;
            public Vector3 surfaceVelocity;
            public Collider collider;
            public TableTennisSurface surface;
        }

        private BallState _state;
        private Vector3 _renderFrom;
        private LayerMask _activeMask;

        private static readonly RaycastHit[] HitBuffer = new RaycastHit[16];
        private static readonly Collider[] OverlapBuffer = new Collider[16];
        private static readonly Dictionary<Collider, TableTennisSurface> SurfaceCache =
            new Dictionary<Collider, TableTennisSurface>();

        // ------------------------------------------------------------------ public API

        /// <summary>Places the ball and sets it moving. Spin is in rad/s; see <see cref="MakeSpin"/>.</summary>
        public void Launch(Vector3 position, Vector3 velocity, Vector3 spin)
        {
            _state.position = position;
            _state.velocity = velocity;
            _state.spin = spin;
            _renderFrom = position;
            transform.position = position;
            simulate = true;
        }

        /// <summary>
        /// Arcade-style shot: sends the ball from where it is now so that it lands on
        /// targetPoint after flightTime seconds, with the given spin. Positive topspin
        /// dips, negative is backspin. Positive sidespin curves to the right of travel.
        /// Does not check that the path clears the net; use a longer flightTime for more arc.
        /// </summary>
        public void HitToward(Vector3 targetPoint, float flightTime, float topspinRpm, float sidespinRpm = 0f)
        {
            EnsureSettings();
            TableTennisTuning tuning = settings.Current;
            Vector3 spin = MakeSpin(targetPoint - _state.position, topspinRpm, sidespinRpm);
            _state.spin = spin;
            _state.velocity = SolveShot(_state.position, targetPoint, spin, flightTime, tuning);
            ClampState(ref _state, tuning);
            simulate = true;
        }

        /// <summary>
        /// Builds a spin vector from table tennis terms. forward is the direction of travel
        /// (its vertical part is ignored). Positive topspinRpm is topspin, negative is backspin.
        /// Positive sidespinRpm curves the ball to the right of forward.
        /// </summary>
        public static Vector3 MakeSpin(Vector3 forward, float topspinRpm, float sidespinRpm = 0f)
        {
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-8f) forward = Vector3.forward;
            Vector3 topAxis = Vector3.Cross(Vector3.up, forward).normalized;
            return (topAxis * topspinRpm + Vector3.up * sidespinRpm) * RpmToRad;
        }

        /// <summary>
        /// Simulates ahead from the current state without moving the ball and fills
        /// points with the path (for trajectory previews and AI). Returns the point count.
        /// </summary>
        public int Predict(List<Vector3> points, float duration, float timeStep = 1f / 120f)
        {
            return Predict(_state, points, duration, timeStep);
        }

        /// <summary>
        /// Same as above but starting from any state, e.g. the current state with the spin
        /// removed to see what spin is contributing. Do not call from inside a Bounced handler.
        /// </summary>
        public int Predict(BallState from, List<Vector3> points, float duration, float timeStep = 1f / 120f)
        {
            EnsureSettings();
            points.Clear();
            TableTennisTuning tuning = settings.Current;
            BallState s = from;
            LayerMask liveMask = _activeMask;
            _activeMask = predictionMask;
            points.Add(s.position);
            for (float time = 0f; time < duration; time += timeStep)
            {
                Step(ref s, timeStep, tuning, false, 0f);
                points.Add(s.position);
            }
            _activeMask = liveMask;
            return points.Count;
        }

        /// <summary>
        /// Launch velocity that carries the ball from origin to targetPoint (a point on
        /// the surface) in flightTime seconds, accounting for drag and spin.
        /// </summary>
        public Vector3 SolveShot(Vector3 origin, Vector3 targetPoint, Vector3 spin, float flightTime, TableTennisTuning tuning)
        {
            EnsureSettings();
            flightTime = Mathf.Max(flightTime, 0.05f);
            Vector3 target = targetPoint + Vector3.up * settings.ballRadius;
            Vector3 gravity = Physics.gravity * tuning.gravityScale;
            Vector3 velocity = (target - origin) / flightTime - 0.5f * flightTime * gravity;

            int steps = Mathf.Clamp(Mathf.CeilToInt(flightTime * 120f), 4, 400);
            float dt = flightTime / steps;
            for (int iteration = 0; iteration < 8; iteration++)
            {
                BallState s;
                s.position = origin;
                s.velocity = velocity;
                s.spin = spin;
                for (int i = 0; i < steps; i++)
                {
                    Vector3 before = s.velocity;
                    ApplyAir(ref s, dt, tuning);
                    s.position += (before + s.velocity) * (0.5f * dt);
                }
                Vector3 error = target - s.position;
                if (error.sqrMagnitude < 1e-6f) break;
                velocity += error / flightTime;
            }
            return velocity;
        }

        // ------------------------------------------------------------------ Unity messages

        private void Awake()
        {
            EnsureSettings();
            _state.position = transform.position;
            _renderFrom = transform.position;
        }

        private void FixedUpdate()
        {
            if (!simulate)
            {
                // Follow the transform while frozen so the ball can be carried.
                _state.position = transform.position;
                _renderFrom = _state.position;
                return;
            }

            TableTennisTuning tuning = settings.Current;
            int substeps = Mathf.Max(1, settings.substeps);
            float h = Time.fixedDeltaTime * tuning.simulationSpeed / substeps;

            if (TableTennisSurface.Moving.Count > 0) Physics.SyncTransforms();

            _renderFrom = _state.position;
            _activeMask = collisionMask;
            for (int i = 0; i < substeps; i++)
                Step(ref _state, h, tuning, true, (substeps - i) * h);
        }

        private void Update()
        {
            if (!simulate) return;

            // Smooth the rendered position between physics steps and roll the mesh with the spin.
            float alpha = Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime);
            transform.position = Vector3.Lerp(_renderFrom, _state.position, alpha);

            float spinSpeed = _state.spin.magnitude;
            if (spinSpeed > 0.01f)
            {
                float degrees = spinSpeed * Mathf.Rad2Deg * Time.deltaTime * settings.Current.simulationSpeed;
                transform.rotation = Quaternion.AngleAxis(degrees, _state.spin / spinSpeed) * transform.rotation;
            }
        }

        // ------------------------------------------------------------------ simulation

        private void EnsureSettings()
        {
            if (settings == null) settings = ScriptableObject.CreateInstance<TableTennisPhysicsSettings>();
        }

        /// <summary>Gravity, drag, Magnus force and spin decay over dt.</summary>
        private void ApplyAir(ref BallState s, float dt, TableTennisTuning tuning)
        {
            Vector3 acceleration = Physics.gravity * tuning.gravityScale;
            float speed = s.velocity.magnitude;
            if (speed > 1e-4f)
            {
                float k = settings.AeroFactor;

                // Drag: opposes motion, grows with speed squared.
                acceleration -= s.velocity * (k * settings.dragCoefficient * tuning.dragScale * speed);

                // Magnus: perpendicular to both spin axis and velocity. Topspin pushes down.
                Vector3 spinCrossVelocity = Vector3.Cross(s.spin, s.velocity);
                float crossMagnitude = spinCrossVelocity.magnitude;
                if (crossMagnitude > 1e-6f)
                {
                    // Spin ratio: surface speed of the ball relative to its flight speed.
                    float spinRatio = settings.ballRadius * (crossMagnitude / speed) / speed;
                    float liftCoefficient = spinRatio / (2f * spinRatio + 1f);
                    acceleration += spinCrossVelocity *
                        (k * liftCoefficient * tuning.magnusScale * speed * speed / crossMagnitude);
                }
            }
            s.velocity += acceleration * dt;
            s.spin *= Mathf.Exp(-tuning.spinDecay * dt);
        }

        /// <summary>
        /// Advances one substep. timeToFrameEnd is how much simulated time is left in the
        /// current FixedUpdate at the start of this step; it is used to place moving
        /// rackets where they were at that moment.
        /// </summary>
        private void Step(ref BallState s, float dt, TableTennisTuning tuning, bool live, float timeToFrameEnd)
        {
            // Move with the average of the velocity before and after this step's forces.
            // That makes free flight second-order accurate, so results barely depend on step size.
            Vector3 velocityBefore = s.velocity;
            ApplyAir(ref s, dt, tuning);
            Vector3 velocityAfter = s.velocity;
            Vector3 velocityGain = velocityAfter - velocityBefore;
            s.velocity = velocityBefore + 0.5f * velocityGain;
            bool freeFlight = true;

            float remaining = dt;
            for (int bounce = 0; bounce < MaxBouncesPerStep && remaining > 1e-6f; bounce++)
            {
                Contact contact;
                float tau = timeToFrameEnd - (dt - remaining);
                if (!FindContact(ref s, remaining, live, tau, out contact))
                {
                    s.position += s.velocity * remaining;
                    remaining = 0f;
                    break;
                }
                s.position = contact.center;
                remaining -= contact.time;

                if (freeFlight)
                {
                    // Bounce with the velocity the ball has at the moment of impact, then
                    // apply the rest of this step's acceleration afterwards.
                    freeFlight = false;
                    float fraction = Mathf.Clamp01(contact.time / dt);
                    s.velocity = velocityBefore + velocityGain * fraction;
                    ResolveContact(ref s, ref contact, tuning, live);
                    s.velocity += velocityGain * (1f - fraction);
                }
                else
                {
                    ResolveContact(ref s, ref contact, tuning, live);
                }
            }
            if (freeFlight) s.velocity = velocityAfter;

            Depenetrate(ref s, tuning, live);
        }

        private bool FindContact(ref BallState s, float duration, bool live, float tau, out Contact best)
        {
            best = default(Contact);
            best.time = float.MaxValue;
            float radius = settings.ballRadius;

            // Sweep along the ball's own motion against everything that stands still.
            Vector3 displacement = s.velocity * duration;
            float distance = displacement.magnitude;
            if (distance > 1e-7f)
            {
                Vector3 direction = displacement / distance;
                RaycastHit hit;
                if (Physics.SphereCast(s.position, radius, direction, out hit, distance + Skin,
                        _activeMask, QueryTriggerInteraction.Ignore))
                {
                    TableTennisSurface surface = SurfaceOf(hit.collider);
                    bool handledAsMoving = live && surface != null && surface.trackMotion;
                    if (!handledAsMoving)
                    {
                        float travel = Mathf.Clamp(hit.distance - Skin, 0f, distance);
                        best.time = duration * travel / distance;
                        best.center = s.position + direction * travel;
                        best.normal = hit.normal;
                        best.collider = hit.collider;
                        best.surface = surface;
                        best.surfaceVelocity = Vector3.zero;
                    }
                }
            }

            // Sweep against each moving racket in the racket's own frame, so a fast
            // swing cannot pass through the ball between steps.
            if (live)
            {
                List<TableTennisSurface> moving = TableTennisSurface.Moving;
                for (int m = 0; m < moving.Count; m++)
                {
                    TableTennisSurface surface = moving[m];
                    Vector3 surfaceVelocity = surface.PointVelocity(s.position);
                    Vector3 origin = s.position + surfaceVelocity * tau;
                    Vector3 relative = (s.velocity - surfaceVelocity) * duration;
                    float relativeDistance = relative.magnitude;
                    if (relativeDistance < 1e-7f) continue;
                    Vector3 direction = relative / relativeDistance;

                    int count = Physics.SphereCastNonAlloc(origin, radius, direction, HitBuffer,
                        relativeDistance + Skin, _activeMask, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < count; i++)
                    {
                        RaycastHit hit = HitBuffer[i];
                        if (hit.distance <= 0f) continue; // already overlapping; Depenetrate handles it
                        if (SurfaceOf(hit.collider) != surface) continue;

                        float travel = Mathf.Clamp(hit.distance - Skin, 0f, relativeDistance);
                        float time = duration * travel / relativeDistance;
                        if (time >= best.time) continue;

                        best.time = time;
                        // Convert from the racket's frame back to the world at the moment of impact.
                        best.center = origin + direction * travel - surfaceVelocity * (tau - time);
                        best.normal = hit.normal;
                        best.collider = hit.collider;
                        best.surface = surface;
                        best.surfaceVelocity = surfaceVelocity;
                    }
                }
            }

            return best.time != float.MaxValue;
        }

        /// <summary>
        /// Bounce with friction. The contact point either slides (friction limited by
        /// the surface's grip) or grips (the ball leaves rolling), which is what makes
        /// topspin kick forward and backspin check up.
        /// </summary>
        private bool ResolveContact(ref BallState s, ref Contact contact, TableTennisTuning tuning, bool live)
        {
            TableTennisSurface surface = contact.surface;
            TableTennisSurface.Kind kind = surface != null ? surface.kind : TableTennisSurface.Kind.Floor;

            float restitution, friction;
            float spinEffect = 1f, spinScale = 1f, power = 1f;
            switch (kind)
            {
                case TableTennisSurface.Kind.Table:
                    restitution = tuning.tableRestitution;
                    friction = tuning.tableFriction;
                    spinEffect = tuning.spinBounceEffect;
                    break;
                case TableTennisSurface.Kind.Net:
                    restitution = tuning.netRestitution;
                    friction = tuning.netFriction;
                    break;
                case TableTennisSurface.Kind.Racket:
                    restitution = tuning.racketRestitution;
                    friction = tuning.racketFriction;
                    spinScale = tuning.racketSpinScale;
                    power = tuning.racketPowerScale;
                    break;
                case TableTennisSurface.Kind.Custom:
                    restitution = surface.customRestitution;
                    friction = surface.customFriction;
                    break;
                default:
                    restitution = tuning.floorRestitution;
                    friction = tuning.floorFriction;
                    break;
            }

            Vector3 normal = contact.normal;
            Vector3 relativeVelocity = s.velocity - contact.surfaceVelocity;
            float normalSpeed = Vector3.Dot(relativeVelocity, normal);
            if (normalSpeed >= 0f) return false; // already separating

            float impactSpeed = -normalSpeed;
            if (impactSpeed < RestSpeed) restitution = 0f;

            float radius = settings.ballRadius;
            float normalImpulse = (1f + restitution) * impactSpeed; // per unit mass

            // Velocity of the ball's contact point across the surface: sliding of the
            // centre plus the surface speed of the spinning ball.
            Vector3 slideVelocity = relativeVelocity - normalSpeed * normal;
            Vector3 spinSurfaceVelocity = Vector3.Cross(s.spin, -radius * normal);

            Vector3 realChange = FrictionChange(slideVelocity + spinSurfaceVelocity, normalImpulse, friction);
            Vector3 noSpinChange = FrictionChange(slideVelocity, normalImpulse, friction);
            Vector3 tangentChange = noSpinChange + spinEffect * (realChange - noSpinChange);

            s.velocity += normalImpulse * normal + tangentChange;

            // The same friction impulse acts at the contact point and torques the ball
            // (thin hollow sphere: I = 2/3 m r^2).
            s.spin += Vector3.Cross(normal, realChange) * (-1.5f / radius * spinScale);

            if (kind == TableTennisSurface.Kind.Racket)
            {
                s.velocity *= power;

                if (live && tuning.aimAssist > 0f && surface.aimTarget != null && impactSpeed > 0.5f)
                {
                    Vector3 target = surface.aimTarget.position;
                    Vector3 toTarget = target - s.position;
                    toTarget.y = 0f;
                    Vector3 horizontalVelocity = s.velocity;
                    horizontalVelocity.y = 0f;
                    float pace = Mathf.Max(horizontalVelocity.magnitude, 2.5f);
                    float flightTime = Mathf.Clamp(toTarget.magnitude / pace, 0.3f, 1.5f);
                    Vector3 assisted = SolveShot(s.position, target, s.spin, flightTime, tuning);
                    s.velocity = Vector3.Lerp(s.velocity, assisted, tuning.aimAssist);
                }
            }

            ClampState(ref s, tuning);

            if (live && Bounced != null)
            {
                BounceInfo info;
                info.surface = surface;
                info.kind = kind;
                info.collider = contact.collider;
                info.point = s.position - normal * radius;
                info.normal = normal;
                info.impactSpeed = impactSpeed;
                Bounced(info);
            }
            return true;
        }

        /// <summary>
        /// Change in ball velocity from friction, given the velocity of its contact point
        /// across the surface. Sliding friction is capped at friction * normalImpulse;
        /// removing 2/5 of the contact speed is exactly enough to make a hollow ball grip.
        /// </summary>
        private static Vector3 FrictionChange(Vector3 contactVelocity, float normalImpulse, float friction)
        {
            float speed = contactVelocity.magnitude;
            if (speed < 1e-6f) return Vector3.zero;
            float change = Mathf.Min(0.4f * speed, friction * normalImpulse);
            return contactVelocity * (-change / speed);
        }

        /// <summary>Pushes the ball out of anything it ended up inside (e.g. a racket that moved onto it).</summary>
        private void Depenetrate(ref BallState s, TableTennisTuning tuning, bool live)
        {
            float radius = settings.ballRadius;
            int count = Physics.OverlapSphereNonAlloc(s.position, radius, OverlapBuffer,
                _activeMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider collider = OverlapBuffer[i];
                MeshCollider mesh = collider as MeshCollider;
                if (mesh != null && !mesh.convex) continue; // ClosestPoint needs a convex shape

                Vector3 closest = collider.ClosestPoint(s.position);
                Vector3 offset = s.position - closest;
                float distance = offset.magnitude;
                if (distance < 1e-6f || distance >= radius) continue;

                Contact contact = default(Contact);
                contact.normal = offset / distance;
                contact.collider = collider;
                contact.surface = SurfaceOf(collider);
                contact.surfaceVelocity = live && contact.surface != null
                    ? contact.surface.PointVelocity(closest)
                    : Vector3.zero;

                s.position = closest + contact.normal * (radius + Skin);
                ResolveContact(ref s, ref contact, tuning, live);
            }
        }

        private static void ClampState(ref BallState s, TableTennisTuning tuning)
        {
            s.velocity = Vector3.ClampMagnitude(s.velocity, tuning.maxSpeed);
            s.spin = Vector3.ClampMagnitude(s.spin, tuning.maxSpinRpm * RpmToRad);
        }

        /// <summary>
        /// Forgets which surface each collider belongs to. Surfaces call this when they are
        /// enabled or disabled, so one added to an object the ball has already touched is picked up.
        /// </summary>
        public static void ClearSurfaceCache()
        {
            SurfaceCache.Clear();
        }

        private static TableTennisSurface SurfaceOf(Collider collider)
        {
            TableTennisSurface surface;
            if (!SurfaceCache.TryGetValue(collider, out surface))
            {
                surface = collider.GetComponentInParent<TableTennisSurface>();
                SurfaceCache[collider] = surface;
            }
            return surface;
        }
    }
}
