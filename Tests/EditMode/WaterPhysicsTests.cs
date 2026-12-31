using NUnit.Framework;
using UnityEngine;

namespace WaterCore.Tests
{
    public sealed class WaterPhysicsTests
    {
        [Test]
        public void VolumeBudget_SpillAndRecallConserveTotalVolume()
        {
            var budget = new WaterVolumeBudget(1000, .0045f);
            float total = budget.TotalVolume;

            budget.Spill(120);
            Assert.AreEqual(880, budget.BodyParticles);
            Assert.AreEqual(120, budget.SpilledParticles);
            Assert.AreEqual(total, budget.BodyVolume + budget.SpilledVolume, 1e-6f);

            budget.Recall(45);
            Assert.AreEqual(925, budget.BodyParticles);
            Assert.AreEqual(75, budget.SpilledParticles);
            Assert.AreEqual(total, budget.BodyVolume + budget.SpilledVolume, 1e-6f);

            budget.SetSpilledCount(200);
            Assert.AreEqual(800, budget.BodyParticles);
            Assert.AreEqual(200, budget.SpilledParticles);
            Assert.AreEqual(total, budget.BodyVolume + budget.SpilledVolume, 1e-6f);

            Assert.Throws<System.InvalidOperationException>(() => budget.Spill(801));
            Assert.Throws<System.InvalidOperationException>(() => budget.Recall(201));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => budget.SetSpilledCount(-1));
        }

        [Test]
        public void Buoyancy_HalfSubmergedSphere_MatchesArchimedes()
        {
            const float radius = 1f;
            var result = WaterBuoyancy.ComputeSphere(Vector3.zero, radius, 0f, Vector3.zero);

            float halfVolume = .5f * 4f / 3f * Mathf.PI * radius * radius * radius;
            float expectedLift = WaterBuoyancy.WaterDensity * WaterBuoyancy.StandardGravity * halfVolume;

            Assert.AreEqual(.5f, result.SubmergedFraction, 1e-5f);
            Assert.AreEqual(halfVolume, result.DisplacedVolume, 1e-5f);
            Assert.AreEqual(expectedLift, result.BuoyancyForce.y, 1e-2f);
            Assert.AreEqual(0f, result.BuoyancyForce.x, 1e-5f);
            Assert.AreEqual(0f, result.BuoyancyForce.z, 1e-5f);
            Assert.AreEqual(0f, result.DragForce.sqrMagnitude, 1e-8f);
            Assert.AreEqual(0f, result.Torque.sqrMagnitude, 1e-8f);

            var dry = WaterBuoyancy.ComputeSphere(Vector3.zero, radius, -2f, Vector3.zero);
            Assert.AreEqual(0f, dry.SubmergedFraction, 0f);
            Assert.AreEqual(0f, dry.Force.sqrMagnitude, 0f);

            var submerged = WaterBuoyancy.ComputeSphere(Vector3.zero, radius, 2f, Vector3.zero);
            Assert.AreEqual(1f, submerged.SubmergedFraction, 1e-5f);
            Assert.AreEqual(4f / 3f * Mathf.PI, submerged.DisplacedVolume, 1e-4f);
        }

        [Test]
        public void Buoyancy_BoxComputesDisplacementDragAndTorque()
        {
            var half = new Vector3(.5f, .5f, .5f);
            var full = WaterBuoyancy.ComputeBox(Vector3.zero, half, 1f, new Vector3(0f, -2f, 0f),
                Vector3.zero, 1000f, 9.81f, 1f);

            Assert.AreEqual(1f, full.SubmergedFraction, 1e-5f);
            Assert.AreEqual(1f, full.DisplacedVolume, 1e-5f);
            Assert.AreEqual(9810f, full.BuoyancyForce.y, 1e-2f);
            Assert.AreEqual(2000f, full.DragForce.y, 1e-2f);
            Assert.AreEqual(11810f, full.Force.y, 1e-2f);

            var halfSubmerged = WaterBuoyancy.ComputeBox(Vector3.zero, half, 0f, Vector3.zero,
                new Vector3(0f, 0f, .2f));
            float expectedLift = 1000f * 9.81f * .5f;
            Assert.AreEqual(.5f, halfSubmerged.SubmergedFraction, 1e-5f);
            Assert.AreEqual(-.25f, halfSubmerged.CenterOfBuoyancy.y, 1e-5f);
            Assert.AreEqual(expectedLift, halfSubmerged.BuoyancyForce.y, 1e-2f);
            // Lever = centre of buoyancy - centre of mass = (0, -.25, -.2).
            // Cross((0, -.25, -.2), (0, F, 0)) = (.2 * F, 0, 0).
            Assert.AreEqual(.2f * expectedLift, halfSubmerged.Torque.x, 1e-1f);
            Assert.AreEqual(0f, halfSubmerged.Torque.y, 1e-4f);
            Assert.AreEqual(0f, halfSubmerged.Torque.z, 1e-4f);
        }

        [Test]
        public void WavePropagation_StaysWithinOneCellPerStep()
        {
            const int cells = 81;
            const int center = 40;
            const int steps = 10;
            var surface = new LinearWaveSurface1D(cells, .05f, 1f, 9.81f);

            Assert.AreEqual(Mathf.Sqrt(9.81f), surface.WaveSpeed, 1e-4f);
            surface.SetElevation(center - 2, .1f);
            surface.SetElevation(center - 1, .2f);
            surface.SetElevation(center, .3f);
            surface.SetElevation(center + 1, .2f);
            surface.SetElevation(center + 2, .1f);

            float dt = surface.MaxStableTimeStep;
            for (int i = 0; i < steps; i++)
                surface.Step(dt);

            Assert.AreEqual(steps * dt, surface.Time, 1e-5f);
            // After N explicit steps, no elevation can exist more than N cells
            // beyond the initial support.
            int reachable = 2 + steps;
            for (int i = 0; i < cells; i++)
            {
                if (Mathf.Abs(i - center) > reachable)
                    Assert.AreEqual(0f, surface.GetElevation(i), 0f, "Cell " + i + " outran the stencil bound.");
            }
            Assert.Greater(surface.GetElevation(center + reachable), 0f,
                "The disturbance should have reached the stencil boundary.");

            float settled = surface.GetElevation(center);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => surface.Step(dt * 1.01f));
            Assert.AreEqual(settled, surface.GetElevation(center), 0f);
        }

        [Test]
        public void WaveTimeStep_RespectsCourantLimit()
        {
            const float cellSize = .05f;
            const float depth = 4f;
            float speed = WaterWaves.ShallowWaterSpeed(depth);
            float limit = WaterWaves.CourantTimeStep(cellSize, depth);
            Assert.AreEqual(Mathf.Sqrt(9.81f * depth), speed, 1e-4f);
            Assert.AreEqual(.5f * cellSize / speed, limit, 1e-6f);

            var surface = new LinearWaveSurface1D(21, cellSize, depth);
            Assert.AreEqual(limit, surface.MaxStableTimeStep, 1e-6f);
            Assert.DoesNotThrow(() => surface.Step(limit));

            // Long waves approach the shallow-water speed; short waves are slower.
            float longWave = WaterWaves.GravityWaveSpeed(200f, 4f);
            float shortWave = WaterWaves.GravityWaveSpeed(.5f, 4f);
            Assert.AreEqual(speed, longWave, .1f);
            Assert.Less(shortWave, longWave);
        }
    }
}
