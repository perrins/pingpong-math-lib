// Minimal stand-in for the parts of UnityEngine the engine scripts use, so the exact
// same source files compile and run as a plain .NET program (no Unity needed).
// Only box colliders are supported, which is enough for a table, net, floor and racket.
// This file is for the test bench only. Do NOT copy it into a Unity project.

using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;

        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }

        public static Vector3 zero { get { return new Vector3(0f, 0f, 0f); } }
        public static Vector3 one { get { return new Vector3(1f, 1f, 1f); } }
        public static Vector3 up { get { return new Vector3(0f, 1f, 0f); } }
        public static Vector3 right { get { return new Vector3(1f, 0f, 0f); } }
        public static Vector3 forward { get { return new Vector3(0f, 0f, 1f); } }

        public float sqrMagnitude { get { return x * x + y * y + z * z; } }
        public float magnitude { get { return MathF.Sqrt(sqrMagnitude); } }

        public Vector3 normalized
        {
            get
            {
                float m = magnitude;
                return m > 1e-5f ? this / m : zero;
            }
        }

        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.x + b.x, a.y + b.y, a.z + b.z); }
        public static Vector3 operator -(Vector3 a, Vector3 b) { return new Vector3(a.x - b.x, a.y - b.y, a.z - b.z); }
        public static Vector3 operator -(Vector3 a) { return new Vector3(-a.x, -a.y, -a.z); }
        public static Vector3 operator *(Vector3 a, float d) { return new Vector3(a.x * d, a.y * d, a.z * d); }
        public static Vector3 operator *(float d, Vector3 a) { return new Vector3(a.x * d, a.y * d, a.z * d); }
        public static Vector3 operator /(Vector3 a, float d) { return new Vector3(a.x / d, a.y / d, a.z / d); }

        public static float Dot(Vector3 a, Vector3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }

        public static Vector3 Cross(Vector3 a, Vector3 b)
        {
            return new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        }

        public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
        {
            t = Mathf.Clamp01(t);
            return a + (b - a) * t;
        }

        public static Vector3 ClampMagnitude(Vector3 v, float max)
        {
            float sqr = v.sqrMagnitude;
            if (sqr > max * max) return v * (max / MathF.Sqrt(sqr));
            return v;
        }

        public override string ToString() { return "(" + x + ", " + y + ", " + z + ")"; }
    }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
    }

    public struct Quaternion
    {
        public float x, y, z, w;

        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }

        public static Quaternion identity { get { return new Quaternion(0f, 0f, 0f, 1f); } }

        public static Quaternion AngleAxis(float degrees, Vector3 axis)
        {
            axis = axis.normalized;
            float half = degrees * Mathf.Deg2Rad * 0.5f;
            float s = MathF.Sin(half);
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, MathF.Cos(half));
        }

        public static Quaternion Inverse(Quaternion q) { return new Quaternion(-q.x, -q.y, -q.z, q.w); }

        public void ToAngleAxis(out float angle, out Vector3 axis)
        {
            float cw = Mathf.Clamp(w, -1f, 1f);
            angle = 2f * MathF.Acos(cw) * Mathf.Rad2Deg;
            float s = MathF.Sqrt(1f - cw * cw);
            axis = s < 1e-6f ? Vector3.right : new Vector3(x / s, y / s, z / s);
        }

        public static Quaternion operator *(Quaternion a, Quaternion b)
        {
            return new Quaternion(
                a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
                a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
                a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
                a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
        }

        public static Vector3 operator *(Quaternion q, Vector3 v)
        {
            Vector3 u = new Vector3(q.x, q.y, q.z);
            Vector3 t = 2f * Vector3.Cross(u, v);
            return v + q.w * t + Vector3.Cross(u, t);
        }
    }

    public static class Mathf
    {
        public const float PI = MathF.PI;
        public const float Deg2Rad = MathF.PI / 180f;
        public const float Rad2Deg = 180f / MathF.PI;

        public static float Clamp(float v, float min, float max) { return v < min ? min : (v > max ? max : v); }
        public static int Clamp(int v, int min, int max) { return v < min ? min : (v > max ? max : v); }
        public static float Clamp01(float v) { return Clamp(v, 0f, 1f); }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * Clamp01(t); }
        public static float Min(float a, float b) { return a < b ? a : b; }
        public static float Max(float a, float b) { return a > b ? a : b; }
        public static int Max(int a, int b) { return a > b ? a : b; }
        public static float Abs(float v) { return MathF.Abs(v); }
        public static float Exp(float v) { return MathF.Exp(v); }
        public static float Sqrt(float v) { return MathF.Sqrt(v); }
        public static int CeilToInt(float v) { return (int)MathF.Ceiling(v); }
    }

    // ---------------------------------------------------------------- attributes

    [AttributeUsage(AttributeTargets.Field)]
    public class RangeAttribute : Attribute
    {
        public readonly float min, max;
        public RangeAttribute(float min, float max) { this.min = min; this.max = max; }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public class TooltipAttribute : Attribute
    {
        public readonly string tooltip;
        public TooltipAttribute(string tooltip) { this.tooltip = tooltip; }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public class TextAreaAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Field)]
    public class HeaderAttribute : Attribute
    {
        public readonly string header;
        public HeaderAttribute(string header) { this.header = header; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public class CreateAssetMenuAttribute : Attribute
    {
        public string menuName { get; set; }
        public string fileName { get; set; }
    }

    [AttributeUsage(AttributeTargets.Method)]
    public class ContextMenuAttribute : Attribute
    {
        public ContextMenuAttribute(string name) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public class DefaultExecutionOrderAttribute : Attribute
    {
        public readonly int order;
        public DefaultExecutionOrderAttribute(int order) { this.order = order; }
    }

    // ---------------------------------------------------------------- objects

    public class Object
    {
        public string name = "";
    }

    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject, new() { return new T(); }
    }

    public class Transform
    {
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public Vector3 localScale = Vector3.one;
    }

    public class GameObject : Object
    {
        public readonly Transform transform = new Transform();
        internal readonly List<Component> components = new List<Component>();

        public GameObject(string name) { this.name = name; }

        public T AddComponent<T>() where T : Component, new()
        {
            T component = new T();
            component.gameObject = this;
            components.Add(component);
            Scene.Register(component);
            return component;
        }

        public T GetComponent<T>() where T : class
        {
            for (int i = 0; i < components.Count; i++)
            {
                T match = components[i] as T;
                if (match != null) return match;
            }
            return null;
        }
    }

    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform { get { return gameObject.transform; } }
        public T GetComponent<T>() where T : class { return gameObject.GetComponent<T>(); }
        public T GetComponentInParent<T>() where T : class { return gameObject.GetComponent<T>(); }
    }

    public class Behaviour : Component
    {
        public bool enabled = true;
    }

    public class MonoBehaviour : Behaviour
    {
    }

    public struct LayerMask
    {
        public int value;
        public static implicit operator int(LayerMask mask) { return mask.value; }
        public static implicit operator LayerMask(int value) { return new LayerMask { value = value }; }
    }

    public enum QueryTriggerInteraction { UseGlobal, Ignore, Collide }

    public static class Time
    {
        public static float fixedDeltaTime = 0.02f;
        public static float time;
        public static float fixedTime;
        public static float deltaTime = 0.02f;
    }

    // ---------------------------------------------------------------- colliders

    public abstract class Collider : Component
    {
        public bool enabled = true;
        public abstract Vector3 ClosestPoint(Vector3 point);
    }

    /// <summary>Oriented box. size is the full extent in the transform's local axes.</summary>
    public class BoxCollider : Collider
    {
        public Vector3 size = Vector3.one;

        public override Vector3 ClosestPoint(Vector3 point)
        {
            Transform t = transform;
            Vector3 local = Quaternion.Inverse(t.rotation) * (point - t.position);
            local.x = Mathf.Clamp(local.x, -size.x * 0.5f, size.x * 0.5f);
            local.y = Mathf.Clamp(local.y, -size.y * 0.5f, size.y * 0.5f);
            local.z = Mathf.Clamp(local.z, -size.z * 0.5f, size.z * 0.5f);
            return t.position + t.rotation * local;
        }
    }

    /// <summary>Exists only so the engine's convex-mesh check compiles.</summary>
    public class MeshCollider : Collider
    {
        public bool convex = true;
        public override Vector3 ClosestPoint(Vector3 point) { return point; }
    }

    public struct RaycastHit
    {
        public Vector3 point;
        public Vector3 normal;
        public float distance;
        public Collider collider;
    }

    public static class Physics
    {
        public static Vector3 gravity = new Vector3(0f, -9.81f, 0f);

        internal static readonly List<Collider> Colliders = new List<Collider>();

        private const float Tolerance = 1e-5f;

        public static void SyncTransforms() { }

        /// <summary>Like Unity: returns the nearest hit and ignores colliders the sphere starts inside.</summary>
        public static bool SphereCast(Vector3 origin, float radius, Vector3 direction, out RaycastHit hit,
            float maxDistance, int layerMask, QueryTriggerInteraction triggers)
        {
            hit = default(RaycastHit);
            bool found = false;
            for (int i = 0; i < Colliders.Count; i++)
            {
                RaycastHit candidate;
                if (!Sweep(Colliders[i], origin, radius, direction, maxDistance, out candidate)) continue;
                if (candidate.distance <= 0f) continue;
                if (found && candidate.distance >= hit.distance) continue;
                hit = candidate;
                found = true;
            }
            return found;
        }

        /// <summary>Like Unity: colliders the sphere starts inside are reported with distance 0.</summary>
        public static int SphereCastNonAlloc(Vector3 origin, float radius, Vector3 direction, RaycastHit[] results,
            float maxDistance, int layerMask, QueryTriggerInteraction triggers)
        {
            int count = 0;
            for (int i = 0; i < Colliders.Count && count < results.Length; i++)
            {
                RaycastHit candidate;
                if (Sweep(Colliders[i], origin, radius, direction, maxDistance, out candidate))
                    results[count++] = candidate;
            }
            return count;
        }

        public static int OverlapSphereNonAlloc(Vector3 position, float radius, Collider[] results,
            int layerMask, QueryTriggerInteraction triggers)
        {
            int count = 0;
            for (int i = 0; i < Colliders.Count && count < results.Length; i++)
            {
                Collider collider = Colliders[i];
                if (!collider.enabled) continue;
                if ((position - collider.ClosestPoint(position)).magnitude <= radius)
                    results[count++] = collider;
            }
            return count;
        }

        // Conservative advancement: step forward by the current gap until touching.
        // Exact for convex shapes.
        private static bool Sweep(Collider collider, Vector3 origin, float radius, Vector3 direction,
            float maxDistance, out RaycastHit hit)
        {
            hit = default(RaycastHit);
            if (!collider.enabled) return false;

            float travelled = 0f;
            for (int i = 0; i < 100; i++)
            {
                Vector3 center = origin + direction * travelled;
                Vector3 closest = collider.ClosestPoint(center);
                Vector3 offset = center - closest;
                float gap = offset.magnitude - radius;
                if (gap <= Tolerance)
                {
                    hit.collider = collider;
                    hit.point = closest;
                    if (i == 0)
                    {
                        hit.distance = 0f;
                        hit.normal = -direction;
                    }
                    else
                    {
                        hit.distance = travelled;
                        hit.normal = offset.normalized;
                    }
                    return true;
                }
                travelled += gap;
                if (travelled > maxDistance) return false;
            }
            return false;
        }
    }

    // ---------------------------------------------------------------- scene driver

    /// <summary>
    /// Replaces Unity's player loop for the test bench: tracks components, calls
    /// Awake/OnEnable when they are added and FixedUpdate in execution order.
    /// </summary>
    public static class Scene
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly List<MonoBehaviour> Behaviours = new List<MonoBehaviour>();
        private static bool _sorted;

        /// <summary>Removes everything and resets the clock.</summary>
        public static void Clear()
        {
            for (int i = 0; i < Behaviours.Count; i++) Call(Behaviours[i], "OnDisable");
            Behaviours.Clear();
            Physics.Colliders.Clear();
            Time.time = 0f;
            Time.fixedTime = 0f;
        }

        internal static void Register(Component component)
        {
            Collider collider = component as Collider;
            if (collider != null) Physics.Colliders.Add(collider);

            MonoBehaviour behaviour = component as MonoBehaviour;
            if (behaviour == null) return;
            Behaviours.Add(behaviour);
            _sorted = false;
            Call(behaviour, "Awake");
            Call(behaviour, "OnEnable");
        }

        /// <summary>Runs one FixedUpdate on every behaviour and advances time.</summary>
        public static void FixedStep()
        {
            if (!_sorted)
            {
                // Stable sort by [DefaultExecutionOrder].
                List<MonoBehaviour> ordered = new List<MonoBehaviour>(Behaviours);
                ordered.Sort((a, b) =>
                {
                    int byOrder = Order(a).CompareTo(Order(b));
                    return byOrder != 0 ? byOrder : Behaviours.IndexOf(a).CompareTo(Behaviours.IndexOf(b));
                });
                Behaviours.Clear();
                Behaviours.AddRange(ordered);
                _sorted = true;
            }

            Time.fixedTime += Time.fixedDeltaTime;
            Time.time = Time.fixedTime;
            for (int i = 0; i < Behaviours.Count; i++)
                if (Behaviours[i].enabled) Call(Behaviours[i], "FixedUpdate");
        }

        private static int Order(MonoBehaviour behaviour)
        {
            DefaultExecutionOrderAttribute attribute =
                behaviour.GetType().GetCustomAttribute<DefaultExecutionOrderAttribute>();
            return attribute != null ? attribute.order : 0;
        }

        private static void Call(MonoBehaviour behaviour, string message)
        {
            MethodInfo method = behaviour.GetType().GetMethod(message, Flags, null, Type.EmptyTypes, null);
            if (method == null) return;
            try
            {
                method.Invoke(behaviour, null);
            }
            catch (TargetInvocationException e)
            {
                throw e.InnerException ?? e;
            }
        }
    }
}
