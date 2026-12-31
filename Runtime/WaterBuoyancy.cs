using System;
using UnityEngine;

namespace WaterCore
{
    /// <summary>
    /// Result of a buoyancy query: Archimedes lift, hydrodynamic drag and the
    /// resulting net force and torque about the body's centre of mass.
    /// </summary>
    public readonly struct BuoyancyResult
    {
        /// <summary>Net force: <see cref="BuoyancyForce"/> + <see cref="DragForce"/>.</summary>
        public Vector3 Force { get; }

        /// <summary>Upward Archimedes force at the centre of buoyancy.</summary>
        public Vector3 BuoyancyForce { get; }

        /// <summary>Quadratic drag force opposing linear velocity.</summary>
        public Vector3 DragForce { get; }

        /// <summary>Torque about the body's centre of mass caused by the buoyancy force.</summary>
        public Vector3 Torque { get; }

        /// <summary>Fraction of the body's volume below the water plane, 0 to 1.</summary>
        public float SubmergedFraction { get; }

        /// <summary>Displaced fluid volume in cubic metres.</summary>
        public float DisplacedVolume { get; }

        /// <summary>World-space centre of the displaced volume.</summary>
        public Vector3 CenterOfBuoyancy { get; }

        internal BuoyancyResult(Vector3 buoyancyForce, Vector3 dragForce, Vector3 torque, float submergedFraction,
            float displacedVolume, Vector3 centerOfBuoyancy)
        {
            BuoyancyForce = buoyancyForce;
            DragForce = dragForce;
            Force = buoyancyForce + dragForce;
            Torque = torque;
            SubmergedFraction = submergedFraction;
            DisplacedVolume = displacedVolume;
            CenterOfBuoyancy = centerOfBuoyancy;
        }
    }

    /// <summary>
    /// Analytic buoyancy and drag for spheres and world-axis-aligned boxes. Forces
    /// are returned in newtons and are intended to be applied to a Rigidbody with
    /// AddForce and AddTorque.
    /// </summary>
    public static class WaterBuoyancy
    {
        /// <summary>Density of fresh water in kg/m^3.</summary>
        public const float WaterDensity = 1000f;

        /// <summary>Standard gravity in m/s^2.</summary>
        public const float StandardGravity = 9.81f;

        /// <summary>
        /// Computes the buoyancy and drag on a sphere intersecting the horizontal
        /// plane at <paramref name="waterLevel"/>. The water lies at and below that height.
        /// </summary>
        /// <param name="center">Sphere centre in world space.</param>
        /// <param name="radius">Sphere radius in metres.</param>
        /// <param name="waterLevel">World Y of the flat water surface.</param>
        /// <param name="linearVelocity">Sphere velocity in world space, m/s.</param>
        /// <param name="fluidDensity">Fluid density in kg/m^3.</param>
        /// <param name="gravity">Gravity in m/s^2.</param>
        /// <param name="dragCoefficient">Quadratic drag coefficient.</param>
        public static BuoyancyResult ComputeSphere(Vector3 center, float radius, float waterLevel,
            Vector3 linearVelocity, float fluidDensity = WaterDensity, float gravity = StandardGravity,
            float dragCoefficient = .47f)
        {
            if (!(radius > 0f) || float.IsInfinity(radius))
                throw new ArgumentOutOfRangeException(nameof(radius));
            if (!(fluidDensity > 0f) || float.IsInfinity(fluidDensity))
                throw new ArgumentOutOfRangeException(nameof(fluidDensity));
            if (!(gravity >= 0f) || float.IsInfinity(gravity))
                throw new ArgumentOutOfRangeException(nameof(gravity));
            if (dragCoefficient < 0f || float.IsInfinity(dragCoefficient))
                throw new ArgumentOutOfRangeException(nameof(dragCoefficient));

            float height = Mathf.Clamp(waterLevel - (center.y - radius), 0f, 2f * radius);
            float fullVolume = 4f / 3f * Mathf.PI * radius * radius * radius;
            float capVolume = Mathf.PI * height * height * (3f * radius - height) / 3f;
            float fraction = fullVolume > 0f ? Mathf.Clamp01(capVolume / fullVolume) : 0f;
            float displaced = capVolume;

            Vector3 buoyancy = Vector3.up * (fluidDensity * gravity * displaced);

            float speed = linearVelocity.magnitude;
            Vector3 drag = Vector3.zero;
            if (speed > 1e-6f)
            {
                float area = Mathf.PI * radius * radius;
                drag = -.5f * fluidDensity * dragCoefficient * area * speed * linearVelocity;
            }

            // The resultant buoyancy of a sphere always acts through its centre,
            // so a sphere centred at its mass centre receives no buoyancy torque.
            return new BuoyancyResult(buoyancy, drag, Vector3.zero, fraction, displaced, center);
        }

        /// <summary>
        /// Computes buoyancy and quadratic drag for a box whose faces are aligned
        /// with the world axes. When partially submerged, the centre of buoyancy is
        /// placed halfway up the submerged slab, producing a righting torque about a
        /// displaced centre of mass.
        /// </summary>
        /// <param name="center">Geometric centre of the box in world space.</param>
        /// <param name="halfExtents">Half width, half height and half depth in metres.</param>
        /// <param name="waterLevel">World Y of the flat water surface.</param>
        /// <param name="linearVelocity">Box velocity in world space, m/s.</param>
        /// <param name="centerOfMassOffset">Body centre of mass relative to the geometric centre.</param>
        /// <param name="fluidDensity">Fluid density in kg/m^3.</param>
        /// <param name="gravity">Gravity in m/s^2.</param>
        /// <param name="dragCoefficient">Quadratic drag coefficient.</param>
        public static BuoyancyResult ComputeBox(Vector3 center, Vector3 halfExtents, float waterLevel,
            Vector3 linearVelocity, Vector3 centerOfMassOffset = default, float fluidDensity = WaterDensity,
            float gravity = StandardGravity, float dragCoefficient = 1.05f)
        {
            if (!(halfExtents.x > 0f) || !(halfExtents.y > 0f) || !(halfExtents.z > 0f) ||
                float.IsInfinity(halfExtents.x) || float.IsInfinity(halfExtents.y) || float.IsInfinity(halfExtents.z))
                throw new ArgumentOutOfRangeException(nameof(halfExtents));
            if (!(fluidDensity > 0f) || float.IsInfinity(fluidDensity))
                throw new ArgumentOutOfRangeException(nameof(fluidDensity));
            if (!(gravity >= 0f) || float.IsInfinity(gravity))
                throw new ArgumentOutOfRangeException(nameof(gravity));
            if (dragCoefficient < 0f || float.IsInfinity(dragCoefficient))
                throw new ArgumentOutOfRangeException(nameof(dragCoefficient));

            float fullHeight = 2f * halfExtents.y;
            float bottom = center.y - halfExtents.y;
            float submergedHeight = Mathf.Clamp(waterLevel - bottom, 0f, fullHeight);
            float fraction = submergedHeight / fullHeight;
            float fullVolume = 8f * halfExtents.x * halfExtents.y * halfExtents.z;
            float displaced = fullVolume * fraction;

            Vector3 centerOfBuoyancy = new Vector3(center.x, bottom + submergedHeight * .5f, center.z);
            Vector3 buoyancy = Vector3.up * (fluidDensity * gravity * displaced);

            float speed = linearVelocity.magnitude;
            Vector3 drag = Vector3.zero;
            if (speed > 1e-6f)
            {
                // Projected area normal to each world axis.
                float areaX = 4f * halfExtents.y * halfExtents.z;
                float areaY = 4f * halfExtents.x * halfExtents.z;
                float areaZ = 4f * halfExtents.x * halfExtents.y;
                Vector3 area = new Vector3(areaX, areaY, areaZ);
                drag = -.5f * fluidDensity * dragCoefficient * speed * Vector3.Scale(area, linearVelocity);
            }

            Vector3 lever = centerOfBuoyancy - (center + centerOfMassOffset);
            Vector3 torque = Vector3.Cross(lever, buoyancy);
            return new BuoyancyResult(buoyancy, drag, torque, fraction, displaced, centerOfBuoyancy);
        }
    }
}
