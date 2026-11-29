using System.Collections.Generic;
using UnityEngine;

namespace TableTennisPhysics
{
    /// <summary>
    /// Put this on any GameObject with a Collider (or on a parent of the colliders)
    /// to tell the ball what it is hitting. Colliders without one are treated as floor.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class TableTennisSurface : MonoBehaviour
    {
        public enum Kind { Table, Net, Racket, Floor, Custom }

        public Kind kind = Kind.Table;

        [Tooltip("Used only when Kind is Custom.")]
        [Range(0f, 1.2f)] public float customRestitution = 0.8f;
        [Tooltip("Used only when Kind is Custom.")]
        [Range(0f, 2f)] public float customFriction = 0.4f;

        [Tooltip("Measure this object's movement so a swing adds speed and spin to the ball. Turn on for rackets.")]
        public bool trackMotion = false;

        [Tooltip("Smooths the measured movement. Leave at 0 for scripted or mouse-driven bats; use 0.3 to 0.5 for a VR controller, whose tracking jitters from frame to frame.")]
        [Range(0f, 0.9f)] public float velocitySmoothing = 0f;

        [Tooltip("Rackets only. Point on the opponent's side that aim assist steers shots toward.")]
        public Transform aimTarget;

        /// <summary>All enabled surfaces with trackMotion on.</summary>
        public static readonly List<TableTennisSurface> Moving = new List<TableTennisSurface>();

        private const float MaxTrackedSpeed = 40f;

        private Vector3 _linearVelocity;
        private Vector3 _angularVelocity;
        private Vector3 _prevPosition;
        private Quaternion _prevRotation;
        private bool _registered;

        private void Reset()
        {
            trackMotion = kind == Kind.Racket;
        }

        private void OnEnable()
        {
            TableTennisBall.ClearSurfaceCache();
            _prevPosition = transform.position;
            _prevRotation = transform.rotation;
            _linearVelocity = Vector3.zero;
            _angularVelocity = Vector3.zero;
            if (trackMotion)
            {
                Moving.Add(this);
                _registered = true;
            }
        }

        private void OnDisable()
        {
            TableTennisBall.ClearSurfaceCache();
            if (_registered)
            {
                Moving.Remove(this);
                _registered = false;
            }
        }

        private void FixedUpdate()
        {
            if (trackMotion != _registered)
            {
                if (trackMotion) Moving.Add(this); else Moving.Remove(this);
                _registered = trackMotion;
            }
            if (!trackMotion) return;

            float dt = Time.fixedDeltaTime;
            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;

            Vector3 previousLinear = _linearVelocity;
            Vector3 previousAngular = _angularVelocity;
            _linearVelocity = Vector3.ClampMagnitude((position - _prevPosition) / dt, MaxTrackedSpeed);

            Quaternion delta = rotation * Quaternion.Inverse(_prevRotation);
            float angle;
            Vector3 axis;
            delta.ToAngleAxis(out angle, out axis);
            if (angle > 180f) angle -= 360f;
            if (Mathf.Abs(angle) < 0.001f || float.IsNaN(axis.x) || float.IsInfinity(axis.x))
                _angularVelocity = Vector3.zero;
            else
                _angularVelocity = axis * (angle * Mathf.Deg2Rad / dt);

            if (velocitySmoothing > 0f)
            {
                _linearVelocity = Vector3.Lerp(_linearVelocity, previousLinear, velocitySmoothing);
                _angularVelocity = Vector3.Lerp(_angularVelocity, previousAngular, velocitySmoothing);
            }

            _prevPosition = position;
            _prevRotation = rotation;
        }

        /// <summary>Velocity of this surface at a world point, including rotation.</summary>
        public Vector3 PointVelocity(Vector3 worldPoint)
        {
            if (!trackMotion) return Vector3.zero;
            Vector3 v = _linearVelocity + Vector3.Cross(_angularVelocity, worldPoint - transform.position);
            return Vector3.ClampMagnitude(v, MaxTrackedSpeed);
        }

        /// <summary>Call after teleporting a tracked surface so the jump is not read as a swing.</summary>
        public void ResetMotion()
        {
            _prevPosition = transform.position;
            _prevRotation = transform.rotation;
            _linearVelocity = Vector3.zero;
            _angularVelocity = Vector3.zero;
        }
    }
}
