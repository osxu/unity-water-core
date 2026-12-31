using System;
using UnityEngine;

namespace WaterCore
{
    /// <summary>
    /// Tunable parameters for <see cref="WaterSimulation"/> that are independent of
    /// the density volume grid.
    /// </summary>
    [Serializable]
    public struct WaterSimulationSettings
    {
        /// <summary>Maximum number of particles the solver allocates. Defaults to 32768.</summary>
        public int particleCapacity;

        /// <summary>Fluid units represented by a full particle capacity. Defaults to 150 units.</summary>
        public float fluidCapacity;

        /// <summary>Fraction of body particles that may be detached as spray at once. Defaults to 0.06.</summary>
        public float spillFraction;

        /// <summary>Minimum corner of the fluid container. The Y component is the floor plane.</summary>
        public Vector3 boundsMin;

        /// <summary>Maximum corner of the fluid container in metres.</summary>
        public Vector3 boundsMax;

        /// <summary>Maximum number of solver substeps processed per call to <see cref="WaterSimulation.Step"/>.</summary>
        public int maxSubsteps;

        /// <summary>Fixed solver substep in seconds. Defaults to 1/120 s.</summary>
        public float simulationStep;

        /// <summary>Gravity acceleration in metres per second squared. Defaults to 9.81.</summary>
        public float gravity;

        /// <summary>Resolution of the optional wall film grid in cells per metre.</summary>
        public float wallFilmCellsPerMetre;

        /// <summary>Height of the optional wall film grid above the container floor in metres.</summary>
        public float wallFilmHeight;

        /// <summary>Creates settings with values tuned for a roughly 10 x 24 m pool.</summary>
        public static WaterSimulationSettings Default
        {
            get
            {
                return new WaterSimulationSettings
                {
                    particleCapacity = 32768,
                    fluidCapacity = 150f,
                    spillFraction = .06f,
                    boundsMin = new Vector3(-4.55f, 0f, -5.3f),
                    boundsMax = new Vector3(4.55f, 3f, 18.25f),
                    maxSubsteps = 6,
                    simulationStep = 1f / 120f,
                    gravity = 9.81f,
                    wallFilmCellsPerMetre = 20f,
                    wallFilmHeight = 4f
                };
            }
        }

        /// <summary>Throws an <see cref="ArgumentException"/> when a value is outside its usable range.</summary>
        public void Validate()
        {
            if (particleCapacity <= 0)
                throw new ArgumentException("particleCapacity must be positive.");
            if (!(fluidCapacity > 0f) || float.IsInfinity(fluidCapacity))
                throw new ArgumentException("fluidCapacity must be finite and positive.");
            if (spillFraction < 0f || spillFraction > 1f)
                throw new ArgumentException("spillFraction must be between 0 and 1.");
            if (!(boundsMax.x > boundsMin.x) || !(boundsMax.y > boundsMin.y) || !(boundsMax.z > boundsMin.z))
                throw new ArgumentException("boundsMax must be greater than boundsMin on every axis.");
            if (maxSubsteps < 1)
                throw new ArgumentException("maxSubsteps must be at least 1.");
            if (!(simulationStep > 0f) || float.IsInfinity(simulationStep))
                throw new ArgumentException("simulationStep must be finite and positive.");
            if (!(gravity > 0f) || float.IsInfinity(gravity))
                throw new ArgumentException("gravity must be finite and positive.");
            if (!(wallFilmCellsPerMetre > 0f) || !(wallFilmHeight > 0f))
                throw new ArgumentException("Wall film resolution and height must be positive.");
        }
    }
}
