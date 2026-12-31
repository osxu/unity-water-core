using System;
using UnityEngine;

namespace WaterCore
{
    /// <summary>
    /// Characteristic wave speeds and stable time-step limits for shallow-water
    /// and gravity-wave motion.
    /// </summary>
    public static class WaterWaves
    {
        /// <summary>Returns the shallow-water wave speed sqrt(g * depth) in m/s.</summary>
        public static float ShallowWaterSpeed(float depth, float gravity = WaterBuoyancy.StandardGravity)
        {
            if (depth < 0f || float.IsInfinity(depth))
                throw new ArgumentOutOfRangeException(nameof(depth));
            if (!(gravity > 0f) || float.IsInfinity(gravity))
                throw new ArgumentOutOfRangeException(nameof(gravity));
            return Mathf.Sqrt(gravity * depth);
        }

        /// <summary>
        /// Returns the phase speed of a linear gravity wave of the given wavelength,
        /// including finite-depth dispersion: sqrt(g / k * tanh(k * depth)).
        /// </summary>
        public static float GravityWaveSpeed(float wavelength, float depth,
            float gravity = WaterBuoyancy.StandardGravity)
        {
            if (!(wavelength > 0f) || float.IsInfinity(wavelength))
                throw new ArgumentOutOfRangeException(nameof(wavelength));
            if (depth < 0f || float.IsInfinity(depth))
                throw new ArgumentOutOfRangeException(nameof(depth));
            if (!(gravity > 0f) || float.IsInfinity(gravity))
                throw new ArgumentOutOfRangeException(nameof(gravity));
            if (depth == 0f) return 0f;
            float k = 2f * Mathf.PI / wavelength;
            return Mathf.Sqrt(gravity / k * (float)Math.Tanh(k * depth));
        }

        /// <summary>
        /// Returns a stable explicit time step for a grid of <paramref name="cellSize"/>
        /// using the shallow-water speed and a Courant number (0, 1].
        /// </summary>
        public static float CourantTimeStep(float cellSize, float depth,
            float gravity = WaterBuoyancy.StandardGravity, float courant = .5f)
        {
            if (!(cellSize > 0f) || float.IsInfinity(cellSize))
                throw new ArgumentOutOfRangeException(nameof(cellSize));
            if (!(courant > 0f) || courant > 1f)
                throw new ArgumentOutOfRangeException(nameof(courant));
            float speed = ShallowWaterSpeed(depth, gravity);
            if (speed == 0f) return float.PositiveInfinity;
            return courant * cellSize / speed;
        }
    }

    /// <summary>
    /// Explicit one-dimensional linear wave surface: eta_tt = c^2 eta_xx with
    /// c = sqrt(g * restDepth), zero elevation at both boundaries. One time step
    /// propagates information by at most one cell, which gives the solver a strict
    /// propagation bound of one cell per step (cellSize / dt in m/s).
    /// </summary>
    public sealed class LinearWaveSurface1D
    {
        float[] current, previous, next;
        readonly float cellSize, restDepth, gravity, waveSpeed, maxStableTimeStep;

        /// <summary>Number of cells in the surface.</summary>
        public int CellCount => current.Length;

        /// <summary>Cell spacing in metres.</summary>
        public float CellSize => cellSize;

        /// <summary>Resting water depth in metres.</summary>
        public float RestDepth => restDepth;

        /// <summary>Gravity acceleration in m/s^2.</summary>
        public float Gravity => gravity;

        /// <summary>Shallow-water wave speed sqrt(g * restDepth) in m/s.</summary>
        public float WaveSpeed => waveSpeed;

        /// <summary>Largest time step accepted by <see cref="Step"/> in seconds.</summary>
        public float MaxStableTimeStep => maxStableTimeStep;

        /// <summary>Simulated time in seconds.</summary>
        public float Time { get; private set; }

        /// <summary>Creates a flat zero-elevation surface with <paramref name="cellCount"/> cells.</summary>
        public LinearWaveSurface1D(int cellCount, float cellSize, float restDepth,
            float gravity = WaterBuoyancy.StandardGravity)
        {
            if (cellCount < 3)
                throw new ArgumentOutOfRangeException(nameof(cellCount));
            if (!(cellSize > 0f) || float.IsInfinity(cellSize))
                throw new ArgumentOutOfRangeException(nameof(cellSize));
            if (!(restDepth > 0f) || float.IsInfinity(restDepth))
                throw new ArgumentOutOfRangeException(nameof(restDepth));
            if (!(gravity > 0f) || float.IsInfinity(gravity))
                throw new ArgumentOutOfRangeException(nameof(gravity));

            this.cellSize = cellSize;
            this.restDepth = restDepth;
            this.gravity = gravity;
            current = new float[cellCount];
            previous = new float[cellCount];
            next = new float[cellCount];
            waveSpeed = WaterWaves.ShallowWaterSpeed(restDepth, gravity);
            maxStableTimeStep = WaterWaves.CourantTimeStep(cellSize, restDepth, gravity);
        }

        /// <summary>Returns the surface elevation at <paramref name="index"/> in metres.</summary>
        public float GetElevation(int index)
        {
            if (index < 0 || index >= current.Length)
                throw new ArgumentOutOfRangeException(nameof(index));
            return current[index];
        }

        /// <summary>Sets the surface elevation at <paramref name="index"/> in metres.</summary>
        public void SetElevation(int index, float elevation)
        {
            if (index < 0 || index >= current.Length)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (index == 0 || index == current.Length - 1)
                throw new ArgumentException("Boundary cells are fixed at zero elevation.", nameof(index));
            current[index] = elevation;
            previous[index] = elevation;
        }

        /// <summary>Adds a Gaussian bump of <paramref name="amplitude"/> metres to the surface.</summary>
        public void AddBump(int centerIndex, float amplitude, float sigmaCells)
        {
            if (centerIndex <= 0 || centerIndex >= current.Length - 1)
                throw new ArgumentOutOfRangeException(nameof(centerIndex));
            if (!(sigmaCells > 0f))
                throw new ArgumentOutOfRangeException(nameof(sigmaCells));
            int radius = Mathf.CeilToInt(sigmaCells * 4f);
            for (int i = Mathf.Max(1, centerIndex - radius); i <= Mathf.Min(current.Length - 2, centerIndex + radius); i++)
            {
                float d = (i - centerIndex) / sigmaCells;
                float value = amplitude * Mathf.Exp(-.5f * d * d);
                current[i] += value;
                previous[i] = current[i];
            }
        }

        /// <summary>Clears the surface and resets simulated time to zero.</summary>
        public void Reset()
        {
            Array.Clear(current, 0, current.Length);
            Array.Clear(previous, 0, previous.Length);
            Array.Clear(next, 0, next.Length);
            Time = 0f;
        }

        /// <summary>
        /// Advances the surface by <paramref name="dt"/> seconds. Throws when
        /// <paramref name="dt"/> exceeds <see cref="MaxStableTimeStep"/>.
        /// </summary>
        public void Step(float dt)
        {
            if (!(dt > 0f) || float.IsInfinity(dt))
                throw new ArgumentOutOfRangeException(nameof(dt));
            if (dt > maxStableTimeStep + 1e-7f)
                throw new ArgumentOutOfRangeException(nameof(dt),
                    "Time step exceeds the Courant limit of " + maxStableTimeStep + " seconds.");

            float courant = waveSpeed * dt / cellSize;
            float factor = courant * courant;
            for (int i = 1; i < current.Length - 1; i++)
                next[i] = 2f * current[i] - previous[i] + factor * (current[i - 1] - 2f * current[i] + current[i + 1]);
            next[0] = 0f;
            next[current.Length - 1] = 0f;

            // Rotate arrays: previous <- current, current <- next, next <- old previous.
            var oldPrevious = previous;
            previous = current;
            current = next;
            next = oldPrevious; // overwritten in full on the next step
            Time += dt;
        }
    }
}
