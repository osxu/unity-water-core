using System.Runtime.InteropServices;
using UnityEngine;

namespace WaterCore
{
    /// <summary>
    /// A single fluid particle as stored by the GPU solver. The layout matches the
    /// <c>Drop</c> structure in <c>WaterCoreFlow.compute</c> (24 bytes).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct WaterParticle
    {
        /// <summary>World-space position in metres.</summary>
        public Vector3 position;

        /// <summary>World-space velocity in metres per second.</summary>
        public Vector3 velocity;

        /// <summary>Creates a particle with the given position and velocity.</summary>
        public WaterParticle(Vector3 position, Vector3 velocity = default)
        {
            this.position = position;
            this.velocity = velocity;
        }
    }
}
