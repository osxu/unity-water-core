using UnityEngine;

namespace WaterCore
{
    /// <summary>
    /// Describes how an external guide body drives a guided pool. Leave
    /// <see cref="Guided"/> false (the default struct) for a passive pool.
    /// </summary>
    public readonly struct WaterDrive
    {
        /// <summary>True when the pool should follow the guide position and velocity.</summary>
        public bool Guided { get; }

        /// <summary>Guide position on the XZ floor plane.</summary>
        public Vector2 Center { get; }

        /// <summary>Guide horizontal velocity in metres per second.</summary>
        public Vector2 Velocity { get; }

        /// <summary>Compensation steering vector produced by <see cref="WaterMotion.Steering"/>.</summary>
        public Vector2 Steering { get; }

        /// <summary>Body mass fraction in the range 0 to 1, used to scale the response.</summary>
        public float MassFraction { get; }

        /// <summary>A passive pool that is only affected by pressure, gravity and friction.</summary>
        public static WaterDrive Passive => default;

        /// <summary>Creates a guided drive for a pool centred at <paramref name="center"/>.</summary>
        public WaterDrive(Vector2 center, Vector2 velocity, Vector2 steering = default, float massFraction = .5f)
        {
            Guided = true;
            Center = center;
            Velocity = velocity;
            Steering = steering;
            MassFraction = Mathf.Clamp01(massFraction);
        }
    }

    /// <summary>
    /// Motion helpers used by the solver and available to gameplay code that
    /// accelerates or steers a guided water body.
    /// </summary>
    public static class WaterMotion
    {
        /// <summary>Returns the default guide speed, 9 m/s when surging and 5 m/s otherwise.</summary>
        public static float Speed(bool surge) => surge ? 9f : 5f;

        /// <summary>Exponential approach of a velocity toward a target velocity.</summary>
        public static Vector2 Accelerate(Vector2 velocity, Vector2 target, float mass, float dt) =>
            Vector2.Lerp(velocity, target, 1 - Mathf.Exp(-dt * Mathf.Lerp(12, 6, Mathf.Clamp01(mass))));

        /// <summary>
        /// Returns the per-mass response vector (steering response, cohesion reach,
        /// splash strength) packed for the solver.
        /// </summary>
        public static Vector4 Response(float mass)
        {
            mass = Mathf.Clamp01(mass);
            return new Vector4(Mathf.Lerp(6.2f, 4.2f, mass), Mathf.Lerp(.56f, 1f, mass), Mathf.Lerp(.68f, 1f, mass), 0f);
        }

        /// <summary>Returns 0 to 1 settling strength from the time the pool has been quiet.</summary>
        public static float Settling(float quiet) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.12f, .88f, quiet));

        /// <summary>
        /// Computes the bounded steering compensation needed to keep a guide body
        /// on its intended path without cancelling the pool's free momentum.
        /// </summary>
        public static Vector2 Steering(Vector2 prior, Vector2 speed, Vector2 actual, float response, float dt)
        {
            if (dt <= 0 || (actual - speed).sqrMagnitude > .01f) return Vector2.zero;
            return Vector2.ClampMagnitude((speed - prior) * (.56f / (response * dt)), 7f);
        }
    }
}
