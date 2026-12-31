# Water Core

A small, render-pipeline-agnostic water simulation package for Unity. It contains a GPU position-based fluid solver, density-volume projection, wall and floor wetness fields, analytic buoyancy and linear wave helpers.

MIT licensed. No game content, paid assets, UI or audio.

## Requirements

- Unity 6000.0 or newer
- A GPU with compute shader support
- The optional HDRP sample additionally requires High Definition Render Pipeline 17.6

## Installation

### Git URL

In Unity, open **Window > Package Manager**, choose **+ > Add package from git URL**, and enter:

```
https://github.com/osxu/unity-water-core.git
```

### Local copy

Copy this folder into an existing Unity project (for example `Packages/unity-water-core` or `Assets/unity-water-core`) or add it by path through **Add package from disk**.

## Quick start

1. Reference `Runtime/Shaders/WaterCoreFlow.compute` from a serialized `ComputeShader` field so Unity includes it in builds.
2. Create a simulation with a density volume and container bounds.
3. Reset, step, and optionally render and read back.

```csharp
using UnityEngine;
using WaterCore;

public sealed class WaterExample : MonoBehaviour
{
    public ComputeShader solver;
    public Camera viewCamera;
    public Material surfaceMaterial;

    WaterSimulation water;

    void OnEnable()
    {
        water = new WaterSimulation(solver, WaterVolumeSettings.Default, WaterSimulationSettings.Default);
        water.Reset(transform.position, 100f); // fluid units; 150 fills 32768 particles
    }

    void Update()
    {
        water.Step(WaterDrive.Passive, Time.deltaTime);

        // Optional: refresh screen-space and wall-film fields and bind the material.
        if (viewCamera != null && surfaceMaterial != null)
            water.Render(viewCamera, surfaceMaterial, viewCamera.pixelWidth, viewCamera.pixelHeight);
    }

    void OnDisable()
    {
        water?.Dispose();
        water = null;
    }
}
```

`WaterSimulation.Step` only updates the solver and the 3D density volume (`water.VolumeTexture`). The optional `Render` call refreshes the screen-space particle field, wall film and floor buffers and binds them to a material using these names:

- `_LiquidVolume` (3D texture), `_VolumeOrigin`, `_VolumeGrid`
- `_WaterField`, `_WallFilm`, `_FloorSpill`, `_FilmGrid`, `_FilmZMin`
- `_Viewport`, `_BoundsMin`, `_BoundsMax`, `_FloorY`

## Package layout

- `Runtime/WaterSimulation.cs` - solver driver, buffer ownership, optional screen/wall projection, async readbacks.
- `Runtime/WaterSimulationSettings.cs` - particle capacity, container bounds, gravity, fixed substep.
- `Runtime/WaterVolumeSettings.cs` - density grid dimensions, cell size and world origin.
- `Runtime/WaterVolumeBudget.cs` - body/spray particle ledger with conserved total volume.
- `Runtime/WaterMotion.cs` - guided-pool drive and motion helpers.
- `Runtime/WaterBuoyancy.cs` - Archimedes buoyancy, quadratic drag and torque for spheres and axis-aligned boxes.
- `Runtime/WaterWaves.cs` - shallow-water speed, finite-depth gravity-wave speed, Courant limit and a 1D linear wave surface.
- `Runtime/Shaders/WaterCoreFlow.compute` - GPU PBF solver, volume projection, wall film and screen field kernels.
- `Tests/EditMode` - conservation, buoyancy and wave propagation tests.
- `Samples~/HDRPVolumeSurface` - optional HDRP volume raymarch shader and sample driver.

## Volume and fluid units

A `WaterVolumeBudget` tracks particles between the live body and detached spray. Spilling and recalling only move volume between those compartments, so `BodyVolume + SpilledVolume` stays equal to `TotalVolume`. `ReadSpillCount` on a simulation synchronises the ledger with the GPU spill count. Fluid units map linearly to particle counts through `particleCapacity` and `fluidCapacity` in `WaterSimulationSettings`; use `ParticlesForFluid` to convert.

Volume grid dimensions must be positive multiples of four and `cellSize` must be positive; `WaterVolumeSettings.Validate` checks this. Container bounds may use either symmetric or offset X/Z walls; wall film coordinates are derived from `boundsMin` and `boundsMax`.

## HDRP sample

In **Package Manager**, select **Water Core**, open **Samples**, and import **HDRP Volume Surface**. The sample includes `WaterVolume.shader`, `WaterSurface.hlsl` and `WaterPool.cs`:

1. Create a material using `WaterCore/VolumeSurface`.
2. Create a quad or other renderer using that material and add `WaterPool` to the same GameObject.
3. Assign the compute shader and the material, set the camera (or tag one `MainCamera`), and enter Play mode. Place the GameObject at the pool centre on the container floor and adjust the serialized settings for your scene.

The sample shader is HDRP-only. The core runtime, compute shader and tests have no render-pipeline dependency.

## Tests

The EditMode tests cover volume conservation across spill/recall, half-submerged sphere buoyancy, box buoyancy/drag/torque, wave propagation bounds and the shallow-water Courant limit.

To run package tests, add the package to a project's manifest `testables` list, then run **Window > General > Test Runner > EditMode**, or from the command line:

```
Unity.exe -batchmode -projectPath <project> -runTests -testPlatform EditMode -testFilter WaterCore.Tests -testResults results.xml -logFile test.log
```

The manifest needs:

```json
{
  "dependencies": {
    "com.osxu.water-core": "file:../../unity-water-core"
  },
  "testables": ["com.osxu.water-core"]
}
```

## Limitations

- The solver is GPU-only and needs a compute-capable graphics API.
- The optional screen-space projection is a renderer helper, not a full water shading pipeline; bring your own material or start from the HDRP sample.
- Buoyancy uses a flat water plane and analytic sphere/box volumes; it does not sample the 3D density volume for per-fragment forces.
- Wall film assumes vertical side walls at `boundsMin.x` and `boundsMax.x`.

## License

MIT. See `LICENSE`.
