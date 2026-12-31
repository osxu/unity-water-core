using System;

namespace WaterCore
{
    /// <summary>
    /// Tracks fluid volume between the live body and detached spray. Every spill
    /// moves volume to the spray compartment and every recall moves it back, so
    /// the total volume remains constant while particles are flagged or merged.
    /// </summary>
    public sealed class WaterVolumeBudget
    {
        /// <summary>Number of particles represented by the budget.</summary>
        public int TotalParticles { get; }

        /// <summary>Particles currently counted as part of the live body.</summary>
        public int BodyParticles { get; private set; }

        /// <summary>Particles currently flagged as detached spray.</summary>
        public int SpilledParticles { get; private set; }

        /// <summary>Volume represented by one particle, in whatever unit the caller uses.</summary>
        public float ParticleVolume { get; }

        /// <summary>Total volume, equal to BodyVolume + SpilledVolume.</summary>
        public float TotalVolume => TotalParticles * ParticleVolume;

        /// <summary>Volume currently held in the live body.</summary>
        public float BodyVolume => BodyParticles * ParticleVolume;

        /// <summary>Volume currently detached as spray.</summary>
        public float SpilledVolume => SpilledParticles * ParticleVolume;

        /// <summary>Creates a budget with all particles in the live body.</summary>
        public WaterVolumeBudget(int totalParticles, float particleVolume)
        {
            if (totalParticles < 0)
                throw new ArgumentOutOfRangeException(nameof(totalParticles));
            if (!(particleVolume > 0f) || float.IsInfinity(particleVolume))
                throw new ArgumentOutOfRangeException(nameof(particleVolume));
            TotalParticles = totalParticles;
            BodyParticles = totalParticles;
            ParticleVolume = particleVolume;
        }

        /// <summary>Moves <paramref name="count"/> particles from the body to spray.</summary>
        public void Spill(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (count > BodyParticles)
                throw new InvalidOperationException("Cannot spill more particles than the body contains.");
            BodyParticles -= count;
            SpilledParticles += count;
        }

        /// <summary>Moves <paramref name="count"/> particles from spray back into the body.</summary>
        public void Recall(int count)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (count > SpilledParticles)
                throw new InvalidOperationException("Cannot recall more particles than are currently spilled.");
            SpilledParticles -= count;
            BodyParticles += count;
        }

        /// <summary>
        /// Synchronises the spray count with an absolute count reported by the GPU.
        /// The difference is applied as a spill or a recall so total volume is unchanged.
        /// </summary>
        public void SetSpilledCount(int count)
        {
            if (count < 0 || count > TotalParticles)
                throw new ArgumentOutOfRangeException(nameof(count));
            int delta = count - SpilledParticles;
            if (delta > 0)
                Spill(delta);
            else if (delta < 0)
                Recall(-delta);
        }
    }
}
