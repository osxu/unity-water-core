using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace WaterCore
{
    /// <summary>
    /// GPU position-based fluid solver and density-volume projector. The solver
    /// owns all graphics buffers and steps particles, spills and optional screen-space
    /// and wall-film projections. It has no render-pipeline dependency; rendering is
    /// provided separately by a material or sample that consumes the exposed buffers.
    /// </summary>
    public sealed class WaterSimulation : IDisposable
    {
        /// <summary>Number of hash buckets used by the spatial neighbour grid.</summary>
        public const int HashSize = 262144;

        const int ThreadsPerGroup = 128;

        readonly ComputeShader flow;
        readonly WaterVolumeSettings volumeSettings;
        readonly WaterSimulationSettings settings;
        readonly Vector3 boundsMin, boundsMax;

        readonly GraphicsBuffer particles, heads, links, pressure, acceleration;
        readonly GraphicsBuffer spilled, spillCount, ripples, foam;
        readonly GraphicsBuffer density, tiles, floorFilm;
        readonly GraphicsBuffer wallAccum, wallFilm;
        readonly RenderTexture volume;
        readonly WaterParticle[] seed;
        readonly Vector4[] obstacles = new Vector4[4];
        readonly int filmWidth, filmHeight;
        readonly Vector4 filmGrid;

        GraphicsBuffer nearestDepth, optical, aeration, horizontal, waterField;

        readonly int resetHashKernel, binKernel, pressureKernel, forcesKernel, moveKernel;
        readonly int clearVolumeKernel, depositVolumeKernel, smoothVolumeKernel;
        readonly int clearFilmKernel, smoothFilmKernel;
        readonly int clearScreenKernel, depositKernel, smoothXKernel, smoothYKernel;

        int activeParticles, bodyParticles, groups, revision, spillLimit;
        int screenWidth, screenHeight;
        float remaining, quietTime;
        bool screenBound, disposed;
        WaterVolumeBudget budget;

        /// <summary>Volume grid definition in use.</summary>
        public WaterVolumeSettings VolumeSettings => volumeSettings;

        /// <summary>Simulation parameters in use.</summary>
        public WaterSimulationSettings SimulationSettings => settings;

        /// <summary>Minimum corner of the fluid container in metres.</summary>
        public Vector3 BoundsMin => boundsMin;

        /// <summary>Maximum corner of the fluid container in metres.</summary>
        public Vector3 BoundsMax => boundsMax;

        /// <summary>Number of particles currently simulated.</summary>
        public int ActiveParticles => activeParticles;

        /// <summary>Particle index threshold below which live body water is solved.</summary>
        public int BodyParticles => bodyParticles;

        /// <summary>Maximum number of particles that may be flagged as spilled.</summary>
        public int SpillLimit => spillLimit;

        /// <summary>Volume accounting for the live body and detached spray.</summary>
        public WaterVolumeBudget Budget => budget;

        /// <summary>3D RGHalf texture holding filtered density in R and agitation in G.</summary>
        public Texture VolumeTexture => volume;

        /// <summary>World-space origin of the density volume.</summary>
        public Vector3 VolumeOrigin => volumeSettings.origin;

        /// <summary>World-space size of the density volume.</summary>
        public Vector3 VolumeSize => volumeSettings.Size;

        /// <summary>Tile grid packed for the compute shader.</summary>
        public Vector4 TileGrid => volumeSettings.TileGrid;

        /// <summary>Tile occupancy flags produced while projecting particles.</summary>
        public GraphicsBuffer OccupiedTiles => tiles;

        /// <summary>Wall film buffer: per cell density, agitation, depth and wetness.</summary>
        public GraphicsBuffer WallFilm => wallFilm;

        /// <summary>Floor cell buffer: puddle, ripple, contact and wetness counts.</summary>
        public GraphicsBuffer FloorSpill => floorFilm;

        /// <summary>Screen-space filtered particle field, available after <see cref="Render"/>.</summary>
        public GraphicsBuffer WaterField => waterField;

        /// <summary>
        /// Creates a simulation from a compute shader that declares the kernels in
        /// <c>WaterCoreFlow.compute</c>. The shader is cloned so multiple simulations
        /// can use the same asset with independent parameters.
        /// </summary>
        public WaterSimulation(ComputeShader solver, WaterVolumeSettings volumeSettings,
            WaterSimulationSettings settings)
        {
            if (solver == null)
                throw new ArgumentNullException(nameof(solver));
            volumeSettings.Validate();
            settings.Validate();

            this.volumeSettings = volumeSettings;
            this.settings = settings;
            boundsMin = settings.boundsMin;
            boundsMax = settings.boundsMax;

            flow = UnityEngine.Object.Instantiate(solver);
            flow.name = solver.name + " (Instance)";

            int cells = volumeSettings.CellCount;
            volume = new RenderTexture(volumeSettings.width, volumeSettings.height, 0, RenderTextureFormat.RGHalf)
            {
                name = "WaterCore Density Volume",
                dimension = TextureDimension.Tex3D,
                volumeDepth = volumeSettings.depth,
                enableRandomWrite = true,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            volume.Create();

            seed = new WaterParticle[settings.particleCapacity];
            particles = MakeBuffer(settings.particleCapacity, 24, "WaterCore Particles");
            heads = MakeBuffer(HashSize, 4, "WaterCore Hash Heads");
            links = MakeBuffer(settings.particleCapacity, 4, "WaterCore Hash Links");
            pressure = MakeBuffer(settings.particleCapacity, 4, "WaterCore Pressure");
            acceleration = MakeBuffer(settings.particleCapacity, 16, "WaterCore Acceleration");
            spilled = MakeBuffer(settings.particleCapacity, 4, "WaterCore Spilled");
            spillCount = MakeBuffer(1, 4, "WaterCore Spill Count");
            ripples = MakeBuffer(settings.particleCapacity, 12, "WaterCore Ripples");
            foam = MakeBuffer(settings.particleCapacity, 4, "WaterCore Foam");
            density = MakeBuffer(cells, 8, "WaterCore Volume Accumulation");
            tiles = MakeBuffer(Math.Max(1, cells / 64), 4, "WaterCore Occupied Tiles");
            floorFilm = MakeBuffer(volumeSettings.width * volumeSettings.depth, 16, "WaterCore Floor");
            floorFilm.SetData(new Vector4[volumeSettings.width * volumeSettings.depth]);

            int cellsPerMetre = Mathf.Max(1, Mathf.RoundToInt(settings.wallFilmCellsPerMetre));
            filmWidth = Mathf.CeilToInt((boundsMax.z - boundsMin.z) * cellsPerMetre) + 1;
            filmHeight = Mathf.CeilToInt(settings.wallFilmHeight * cellsPerMetre) + 1;
            float wallX = Mathf.Max(Mathf.Abs(boundsMin.x), Mathf.Abs(boundsMax.x));
            filmGrid = new Vector4(filmWidth, filmHeight, cellsPerMetre, wallX);
            wallAccum = MakeBuffer(filmWidth * filmHeight * 2, 12, "WaterCore Wall Accumulation");
            wallFilm = MakeBuffer(filmWidth * filmHeight * 2, 16, "WaterCore Wall Film");
            wallFilm.SetData(new Vector4[filmWidth * filmHeight * 2]);

            resetHashKernel = flow.FindKernel("ResetHash");
            binKernel = flow.FindKernel("Bin");
            pressureKernel = flow.FindKernel("Pressure");
            forcesKernel = flow.FindKernel("Forces");
            moveKernel = flow.FindKernel("Move");
            clearVolumeKernel = flow.FindKernel("ClearVolume");
            depositVolumeKernel = flow.FindKernel("DepositVolumeOnly");
            smoothVolumeKernel = flow.FindKernel("SmoothVolume");
            clearFilmKernel = flow.FindKernel("ClearFilm");
            smoothFilmKernel = flow.FindKernel("SmoothFilm");
            clearScreenKernel = flow.FindKernel("Clear");
            depositKernel = flow.FindKernel("Deposit");
            smoothXKernel = flow.FindKernel("SmoothX");
            smoothYKernel = flow.FindKernel("SmoothY");

            flow.SetBuffer(resetHashKernel, "heads", heads);
            foreach (int kernel in new[] { binKernel, pressureKernel, forcesKernel })
            {
                flow.SetBuffer(kernel, "heads", heads);
                flow.SetBuffer(kernel, "links", links);
                flow.SetBuffer(kernel, "particles", particles);
            }
            foreach (int kernel in new[] { pressureKernel, forcesKernel, moveKernel })
                flow.SetBuffer(kernel, "pressure", pressure);
            foreach (int kernel in new[] { forcesKernel, moveKernel })
                flow.SetBuffer(kernel, "acceleration", acceleration);
            flow.SetBuffer(forcesKernel, "spilled", spilled);
            flow.SetBuffer(moveKernel, "particles", particles);
            flow.SetBuffer(moveKernel, "spilled", spilled);
            flow.SetBuffer(moveKernel, "spillCount", spillCount);
            flow.SetBuffer(moveKernel, "mergeRipples", ripples);
            flow.SetBuffer(moveKernel, "foam", foam);
            flow.SetBuffer(moveKernel, "depositFoam", foam);

            foreach (int kernel in new[] { clearVolumeKernel, depositVolumeKernel, smoothVolumeKernel })
            {
                flow.SetBuffer(kernel, "volumeAccum", density);
                flow.SetBuffer(kernel, "occupiedTiles", tiles);
            }
            flow.SetBuffer(clearVolumeKernel, "floorSpill", floorFilm);
            flow.SetBuffer(depositVolumeKernel, "floorSpill", floorFilm);
            flow.SetBuffer(depositVolumeKernel, "particles", particles);
            flow.SetBuffer(depositVolumeKernel, "depositFoam", foam);
            flow.SetBuffer(depositVolumeKernel, "depositSpilled", spilled);
            flow.SetBuffer(depositVolumeKernel, "depositRipples", ripples);
            flow.SetTexture(smoothVolumeKernel, "liquidVolume", volume);

            flow.SetBuffer(clearFilmKernel, "wallAccum", wallAccum);
            flow.SetBuffer(smoothFilmKernel, "wallAccum", wallAccum);
            flow.SetBuffer(smoothFilmKernel, "wallFilm", wallFilm);
            flow.SetBuffer(depositKernel, "wallAccum", wallAccum);
            flow.SetBuffer(depositKernel, "particles", particles);
            flow.SetBuffer(depositKernel, "depositFoam", foam);
            flow.SetBuffer(depositKernel, "pressure", pressure);

            flow.SetVector("volumeOrigin", volumeSettings.OriginAndInverseCell);
            flow.SetVector("volumeGrid", volumeSettings.Grid);
            flow.SetVector("filmGrid", filmGrid);
            flow.SetFloat("filmZMin", boundsMin.z);
            flow.SetFloat("gravity", settings.gravity);
            flow.SetFloat("guidance", 0f);
            flow.SetInt("returning", 0);
            flow.SetFloat("recallStrength", 0f);
            flow.SetInt("activeParticles", 0);
            flow.SetInt("body", 0);
            flow.SetInt("spillLimit", 0);
            activeParticles = 0;
            bodyParticles = 0;
            groups = 0;
            revision = 0;
            budget = new WaterVolumeBudget(0, FluidUnitsPerParticle);
            ClearObstacleDefaults();
        }

        static GraphicsBuffer MakeBuffer(int count, int stride, string name)
        {
            return new GraphicsBuffer(GraphicsBuffer.Target.Structured, Math.Max(1, count), stride)
            {
                name = name
            };
        }

        float FluidUnitsPerParticle => settings.fluidCapacity / settings.particleCapacity;

        /// <summary>Converts fluid units to a clamped particle count using the configured capacity.</summary>
        public int ParticlesForFluid(float fluidUnits)
        {
            if (float.IsNaN(fluidUnits) || float.IsInfinity(fluidUnits))
                throw new ArgumentOutOfRangeException(nameof(fluidUnits));
            return Mathf.Clamp(Mathf.RoundToInt(settings.particleCapacity * fluidUnits / settings.fluidCapacity),
                0, settings.particleCapacity);
        }

        /// <summary>
        /// Resets the pool at <paramref name="center"/> (the pool centre on the floor
        /// plane) with a particle count matching <paramref name="fluidUnits"/>.
        /// </summary>
        public void Reset(Vector3 center, float fluidUnits)
        {
            ThrowIfDisposed();
            if (float.IsNaN(fluidUnits) || float.IsInfinity(fluidUnits))
                throw new ArgumentOutOfRangeException(nameof(fluidUnits));
            ResetParticles(center, ParticlesForFluid(fluidUnits));
        }

        /// <summary>
        /// Resets the pool with an explicit particle count. The count is clamped to
        /// the configured particle capacity.
        /// </summary>
        public void ResetParticles(Vector3 center, int particleCount)
        {
            ThrowIfDisposed();
            activeParticles = Mathf.Clamp(particleCount, 0, settings.particleCapacity);
            bodyParticles = activeParticles;
            groups = (activeParticles + ThreadsPerGroup - 1) / ThreadsPerGroup;
            spillLimit = Mathf.FloorToInt(bodyParticles * settings.spillFraction);
            remaining = quietTime = 0f;
            revision++;
            budget = new WaterVolumeBudget(activeParticles, FluidUnitsPerParticle);

            float fluidFraction = settings.particleCapacity > 0
                ? (float)activeParticles / settings.particleCapacity
                : 0f;
            float radius = Mathf.Lerp(.67f, 1.24f, Mathf.Sqrt(Mathf.Clamp01(fluidFraction)));
            for (int i = 0; i < activeParticles; i++)
            {
                float angle = i / 8 * 2.399963f + i % 8 * .09f;
                float r = radius * Mathf.Sqrt((i + .5f) / Mathf.Max(1, activeParticles));
                seed[i] = new WaterParticle
                {
                    position = new Vector3(
                        Mathf.Clamp(center.x + Mathf.Cos(angle) * r, boundsMin.x + .015f, boundsMax.x - .015f),
                        center.y + .025f + .036f * (i % 8),
                        Mathf.Clamp(center.z + Mathf.Sin(angle) * r, boundsMin.z + .015f, boundsMax.z - .015f)),
                    velocity = Vector3.zero
                };
            }

            if (activeParticles > 0)
                particles.SetData(seed, 0, 0, activeParticles);
            spilled.SetData(new uint[settings.particleCapacity]);
            pressure.SetData(new float[settings.particleCapacity]);
            foam.SetData(new float[settings.particleCapacity]);
            ripples.SetData(new Vector3[settings.particleCapacity]);
            spillCount.SetData(new uint[1]);

            flow.SetInt("activeParticles", activeParticles);
            flow.SetInt("body", bodyParticles);
            flow.SetInt("spillLimit", spillLimit);
            flow.SetInt("returning", 0);
            flow.SetFloat("recallStrength", 0f);
        }

        /// <summary>
        /// Sets the active body to the particle count matching <paramref name="fluidUnits"/>.
        /// Particles above this threshold are treated as detached spray.
        /// </summary>
        public void SetBodyFluid(float fluidUnits)
        {
            if (float.IsNaN(fluidUnits) || float.IsInfinity(fluidUnits))
                throw new ArgumentOutOfRangeException(nameof(fluidUnits));
            SetBodyParticles(ParticlesForFluid(fluidUnits));
        }

        /// <summary>Sets the particle index threshold below which particles are live body water.</summary>
        public void SetBodyParticles(int count)
        {
            ThrowIfDisposed();
            bodyParticles = Mathf.Clamp(count, 0, activeParticles);
            spillLimit = Mathf.FloorToInt(bodyParticles * settings.spillFraction);
            flow.SetInt("body", bodyParticles);
            flow.SetInt("spillLimit", spillLimit);
        }

        /// <summary>Enables or disables attraction of detached spray back into the body.</summary>
        public void SetRecall(bool active, float strength = 1f)
        {
            ThrowIfDisposed();
            flow.SetInt("returning", active ? 1 : 0);
            flow.SetFloat("recallStrength", active ? Mathf.Clamp01(strength) : 0f);
        }

        /// <summary>
        /// Sets up to four vertical cylindrical obstacles. Each vector is (x, z, radius, 0)
        /// in world metres. Missing entries disable the corresponding slot.
        /// </summary>
        public void SetObstacles(Vector4[] obstacles)
        {
            ThrowIfDisposed();
            if (obstacles == null)
                throw new ArgumentNullException(nameof(obstacles));
            if (obstacles.Length > 4)
                throw new ArgumentException("At most four obstacles are supported.", nameof(obstacles));
            for (int i = 0; i < 4; i++)
                this.obstacles[i] = i < obstacles.Length ? obstacles[i] : DummyObstacle(i);
            flow.SetVectorArray("posts", this.obstacles);
        }

        static Vector4 DummyObstacle(int index) => new Vector4(10000f + index, 10000f, 0f, 0f);

        void ClearObstacleDefaults()
        {
            for (int i = 0; i < 4; i++)
                obstacles[i] = DummyObstacle(i);
            flow.SetVectorArray("posts", obstacles);
        }

        /// <summary>
        /// Advances the simulation by <paramref name="frameTime"/> seconds, running at
        /// most the configured number of fixed substeps and refreshing the density,
        /// floor and wetness fields.
        /// </summary>
        public void Step(in WaterDrive drive, float frameTime)
        {
            ThrowIfDisposed();
            if (!(frameTime > 0f) || float.IsInfinity(frameTime))
                return;

            float frame = Mathf.Min(frameTime, .05f);
            float step = settings.simulationStep;
            quietTime = drive.Velocity.sqrMagnitude < .09f ? quietTime + frame : 0f;

            flow.SetVector("guide", new Vector4(drive.Center.x, drive.Center.y, 0f, 0f));
            flow.SetVector("drive", new Vector4(drive.Velocity.x, drive.Velocity.y, WaterMotion.Settling(quietTime), 0f));
            flow.SetVector("steering", new Vector4(drive.Steering.x, drive.Steering.y, 0f, 0f));
            flow.SetVector("massResponse", WaterMotion.Response(drive.MassFraction));
            flow.SetFloat("guidance", drive.Guided ? 1f : 0f);
            flow.SetFloat("dt", step);

            remaining = Mathf.Min(remaining + frame, step * settings.maxSubsteps);
            float epsilon = step * 1e-4f;
            while (remaining + epsilon >= step)
            {
                if (groups > 0)
                {
                    flow.Dispatch(resetHashKernel, HashSize / ThreadsPerGroup, 1, 1);
                    flow.Dispatch(binKernel, groups, 1, 1);
                    flow.Dispatch(pressureKernel, groups, 1, 1);
                    flow.Dispatch(forcesKernel, groups, 1, 1);
                    flow.Dispatch(moveKernel, groups, 1, 1);
                }
                remaining -= step;
            }
            if (remaining < 0f) remaining = 0f;

            flow.SetFloat("filmDeltaTime", frame);
            flow.Dispatch(clearVolumeKernel, volumeSettings.width / 4, volumeSettings.height / 4,
                volumeSettings.depth / 4);
            if (groups > 0)
                flow.Dispatch(depositVolumeKernel, groups, 1, 1);
            flow.Dispatch(smoothVolumeKernel, volumeSettings.width / 4, volumeSettings.height / 4,
                volumeSettings.depth / 4);
        }

        /// <summary>
        /// Refreshes the optional screen-space particle field and wall film, then binds
        /// all water resources to <paramref name="material"/>. Call after <see cref="Step"/>.
        /// The screen path is only required by shaders that consume <see cref="WaterField"/>
        /// or <see cref="WallFilm"/>; the density volume is always up to date after Step.
        /// </summary>
        public void Render(Camera camera, Material material, int width, int height)
        {
            ThrowIfDisposed();
            if (camera == null)
                throw new ArgumentNullException(nameof(camera));
            if (material == null)
                throw new ArgumentNullException(nameof(material));
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width));

            EnsureScreenSpace(width, height);

            Transform view = camera.transform;
            float focal = height * .5f / Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f);
            flow.SetVector("viewport", new Vector4(width, height, focal, 0f));
            flow.SetVector("eyeOrigin", view.position);
            flow.SetVector("viewRight", view.right);
            flow.SetVector("viewUp", view.up);
            flow.SetVector("viewForward", view.forward);

            int sx = (width + 7) / 8;
            int sy = (height + 7) / 8;
            flow.Dispatch(clearScreenKernel, sx, sy, 1);
            flow.Dispatch(clearFilmKernel, (filmWidth + 7) / 8, (filmHeight + 7) / 8, 2);
            if (groups > 0)
                flow.Dispatch(depositKernel, groups, 1, 1);
            flow.Dispatch(smoothFilmKernel, (filmWidth + 7) / 8, (filmHeight + 7) / 8, 2);
            flow.Dispatch(smoothXKernel, sx, sy, 1);
            flow.Dispatch(smoothYKernel, sx, sy, 1);

            material.SetVector("_Viewport", new Vector4(width, height, focal, 0f));
            material.SetTexture("_LiquidVolume", volume);
            material.SetBuffer("_WaterField", waterField);
            material.SetBuffer("_WallFilm", wallFilm);
            material.SetBuffer("_FloorSpill", floorFilm);
            material.SetVector("_VolumeOrigin", volumeSettings.OriginAndInverseCell);
            material.SetVector("_VolumeGrid", volumeSettings.Grid);
            material.SetVector("_FilmGrid", filmGrid);
            material.SetVector("_BoundsMin", boundsMin);
            material.SetVector("_BoundsMax", boundsMax);
            material.SetFloat("_FilmZMin", boundsMin.z);
            material.SetFloat("_FloorY", boundsMin.y);
        }

        void EnsureScreenSpace(int width, int height)
        {
            if (screenBound && width == screenWidth && height == screenHeight)
                return;

            DisposeScreenBuffers();
            screenWidth = width;
            screenHeight = height;
            int pixels = width * height;
            nearestDepth = MakeBuffer(pixels, 4, "WaterCore Nearest Depth");
            optical = MakeBuffer(pixels, 4, "WaterCore Optical Depth");
            aeration = MakeBuffer(pixels, 4, "WaterCore Aeration");
            horizontal = MakeBuffer(pixels, 16, "WaterCore Horizontal Field");
            waterField = MakeBuffer(pixels, 16, "WaterCore Water Field");

            foreach (int kernel in new[] { clearScreenKernel, depositKernel, smoothXKernel, smoothYKernel })
                flow.SetBuffer(kernel, "nearestDepth", nearestDepth);
            flow.SetBuffer(clearScreenKernel, "optical", optical);
            flow.SetBuffer(depositKernel, "optical", optical);
            flow.SetBuffer(smoothXKernel, "optical", optical);
            flow.SetBuffer(smoothYKernel, "optical", optical);

            flow.SetBuffer(clearScreenKernel, "aeration", aeration);
            flow.SetBuffer(depositKernel, "aeration", aeration);
            flow.SetBuffer(smoothXKernel, "aeration", aeration);
            flow.SetBuffer(smoothYKernel, "aeration", aeration);

            flow.SetBuffer(smoothXKernel, "horizontal", horizontal);
            flow.SetBuffer(smoothXKernel, "waterField", waterField);
            flow.SetBuffer(smoothYKernel, "horizontal", horizontal);
            flow.SetBuffer(smoothYKernel, "waterField", waterField);
            screenBound = true;
        }

        void DisposeScreenBuffers()
        {
            nearestDepth?.Dispose();
            optical?.Dispose();
            aeration?.Dispose();
            horizontal?.Dispose();
            waterField?.Dispose();
            nearestDepth = optical = aeration = horizontal = waterField = null;
            screenBound = false;
        }

        /// <summary>
        /// Requests an asynchronous readback of the active particle positions and
        /// velocities. The callback receives a default array when there are no active
        /// particles or the readback fails. Requests from superseded resets are ignored.
        /// </summary>
        public void ReadParticles(Action<NativeArray<WaterParticle>> completed)
        {
            ThrowIfDisposed();
            if (completed == null)
                throw new ArgumentNullException(nameof(completed));
            if (activeParticles == 0)
            {
                completed(default);
                return;
            }
            int requestRevision = revision;
            AsyncGPUReadback.Request(particles, activeParticles * 24, 0, request =>
            {
                if (disposed || requestRevision != revision) return;
                completed(request.hasError ? default : request.GetData<WaterParticle>());
            });
        }

        /// <summary>
        /// Requests an asynchronous readback of the number of particles currently
        /// flagged as spilled. The reported count also synchronises <see cref="Budget"/>.
        /// </summary>
        public void ReadSpillCount(Action<int> completed)
        {
            ThrowIfDisposed();
            if (completed == null)
                throw new ArgumentNullException(nameof(completed));
            int requestRevision = revision;
            AsyncGPUReadback.Request(spillCount, 4, 0, request =>
            {
                if (disposed || requestRevision != revision) return;
                if (request.hasError)
                {
                    completed(-1);
                    return;
                }
                int count = (int)request.GetData<uint>()[0];
                if (count >= 0 && count <= budget.TotalParticles)
                    budget.SetSpilledCount(count);
                completed(count);
            });
        }

        void ThrowIfDisposed()
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(WaterSimulation));
        }

        /// <summary>Releases every graphics resource owned by the simulation.</summary>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            DisposeScreenBuffers();
            foreach (var buffer in new[]
                     {
                         particles, heads, links, pressure, acceleration, spilled, spillCount, ripples, foam,
                         density, tiles, floorFilm, wallAccum, wallFilm
                     })
                buffer?.Dispose();
            if (volume != null)
            {
                volume.Release();
                DestroyObject(volume);
            }
            if (flow != null)
                DestroyObject(flow);
        }

        static void DestroyObject(UnityEngine.Object target)
        {
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(target);
            else
                UnityEngine.Object.DestroyImmediate(target);
        }
    }
}
