using System;
using UnityEngine;

namespace WaterCore
{
    /// <summary>
    /// Describes the world-space density volume that the solver projects particles
    /// into. All dimensions must be positive multiples of four because the compute
    /// kernels process the volume in 4x4x4 tiles.
    /// </summary>
    [Serializable]
    public struct WaterVolumeSettings
    {
        /// <summary>Number of volume cells along X. Must be a positive multiple of four.</summary>
        public int width;

        /// <summary>Number of volume cells along Y. Must be a positive multiple of four.</summary>
        public int height;

        /// <summary>Number of volume cells along Z. Must be a positive multiple of four.</summary>
        public int depth;

        /// <summary>Edge length of one volume cell in metres. Must be positive.</summary>
        public float cellSize;

        /// <summary>World position of the minimum corner of the volume, in metres.</summary>
        public Vector3 origin;

        /// <summary>Creates a volume definition. Call <see cref="Validate"/> before use.</summary>
        public WaterVolumeSettings(int width, int height, int depth, float cellSize, Vector3 origin)
        {
            this.width = width;
            this.height = height;
            this.depth = depth;
            this.cellSize = cellSize;
            this.origin = origin;
        }

        /// <summary>A 128 x 104 x 324 volume with 0.077 m cells, covering roughly 9.9 x 8.0 x 24.9 m.</summary>
        public static WaterVolumeSettings Default
        {
            get
            {
                const int w = 128, h = 104, d = 324;
                const float cell = .077f;
                return new WaterVolumeSettings(w, h, d, cell, new Vector3(-w * cell * .5f, -2.54f, -5.76f));
            }
        }

        /// <summary>Total number of cells in the volume.</summary>
        public int CellCount => width * height * depth;

        /// <summary>World-space size of the volume in metres.</summary>
        public Vector3 Size => new Vector3(width, height, depth) * cellSize;

        /// <summary>Grid dimensions as (width, height, depth, 0) for the compute shader.</summary>
        public Vector4 Grid => new Vector4(width, height, depth, 0f);

        /// <summary>Volume origin packed with the inverse cell size for the compute shader.</summary>
        public Vector4 OriginAndInverseCell => new Vector4(origin.x, origin.y, origin.z, 1f / cellSize);

        /// <summary>Tile grid dimensions as (width/4, height/4, depth/4, 4 * cellSize).</summary>
        public Vector4 TileGrid => new Vector4(width / 4, height / 4, depth / 4, cellSize * 4f);

        /// <summary>True when every dimension is usable by the compute kernels.</summary>
        public bool IsValid =>
            width > 0 && height > 0 && depth > 0 &&
            width % 4 == 0 && height % 4 == 0 && depth % 4 == 0 &&
            cellSize > 0f && !float.IsNaN(cellSize) && !float.IsInfinity(cellSize);

        /// <summary>Throws an <see cref="ArgumentException"/> when the settings cannot be used.</summary>
        public void Validate()
        {
            if (!IsValid)
                throw new ArgumentException(
                    "Water volume dimensions must be positive multiples of four and cellSize must be finite and positive.");
        }
    }
}
