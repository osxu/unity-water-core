using UnityEngine;
using WaterCore;

namespace WaterCore.Samples
{
    /// <summary>
    /// Minimal driver for the HDRP volume surface sample. Place this component on a
    /// renderer that uses <c>WaterVolume.shader</c> (a screen-covering quad works),
    /// assign a compute shader that declares the kernels in <c>WaterCoreFlow.compute</c>
    /// and a material using <c>WaterVolume.shader</c>, then enter Play mode. The
    /// GameObject's position is used as the pool centre on the container floor.
    /// </summary>
    [RequireComponent(typeof(Renderer))]
    public sealed class WaterPool : MonoBehaviour
    {
        [Tooltip("Compute shader asset using the WaterCoreFlow kernels.")]
        public ComputeShader solver;

        [Tooltip("Material using WaterCore/VolumeSurface.")]
        public Material surfaceMaterial;

        [Tooltip("Camera used to project the screen-space particle field. Defaults to Camera.main.")]
        public Camera viewCamera;

        [Tooltip("Starting fluid volume in fluid units.")]
        public float fluidUnits = 100f;

        public WaterVolumeSettings volume = WaterVolumeSettings.Default;
        public WaterSimulationSettings simulation = WaterSimulationSettings.Default;

        [Header("Optional guided motion")]
        public bool guided;
        public Vector2 guideVelocity;
        [Range(0f, 1f)] public float guideMass = .5f;

        WaterSimulation water;
        Renderer surfaceRenderer;
        Material runtimeMaterial;

        void OnEnable()
        {
            if (solver == null)
            {
                Debug.LogError("WaterPool needs a compute shader using the WaterCoreFlow kernels.", this);
                enabled = false;
                return;
            }
            surfaceRenderer = GetComponent<Renderer>();
            Material source = surfaceMaterial != null ? surfaceMaterial : surfaceRenderer.sharedMaterial;
            if (source == null)
            {
                Debug.LogError("WaterPool needs a surface material.", this);
                enabled = false;
                return;
            }
            runtimeMaterial = new Material(source) { name = source.name + " (Instance)" };
            surfaceRenderer.material = runtimeMaterial;
            water = new WaterSimulation(solver, volume, simulation);
            water.Reset(transform.position, fluidUnits);
        }

        void Update()
        {
            if (water == null) return;
            Camera camera = viewCamera != null ? viewCamera : Camera.main;
            if (camera == null) return;

            WaterDrive drive = guided
                ? new WaterDrive(new Vector2(transform.position.x, transform.position.z), guideVelocity,
                    Vector2.zero, guideMass)
                : WaterDrive.Passive;
            water.Step(drive, Time.deltaTime);
            water.Render(camera, runtimeMaterial, camera.pixelWidth, camera.pixelHeight);
        }

        void OnDisable()
        {
            if (water != null)
            {
                water.Dispose();
                water = null;
            }
            if (runtimeMaterial != null)
            {
                if (Application.isPlaying) Destroy(runtimeMaterial);
                else DestroyImmediate(runtimeMaterial);
                runtimeMaterial = null;
            }
        }

        [ContextMenu("Reset Pool")]
        public void ResetPool()
        {
            if (water != null)
                water.Reset(transform.position, fluidUnits);
        }
    }
}
