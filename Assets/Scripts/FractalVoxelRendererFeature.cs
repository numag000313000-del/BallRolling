using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public class FractalVoxelRendererFeature : ScriptableRendererFeature
{
    [System.Serializable]
    public class Settings
    {
        public ComputeShader raymarchCompute;
        public Shader compositeShader;

        [Header("Geometry & LOD")]
        [Range(0.2f, 1.0f)] public float voxelSize = 0.25f;
        [Range(150f, 3000f)] public float maxDistance = 1200f;
        [Range(40f, 400f)] public float lodDistance = 120f;
        [Range(2, 6)] public int fractalIterations = 4;

        [Header("Direct Lighting & GI (Photon-style)")]
        [Range(4f, 32f)] public float shadowSharpness = 16f;
        public bool enableGI = true;
        [Range(0.2f, 3.0f)] public float giIntensity = 1.1f;
        [Range(0.05f, 0.5f)] public float temporalBlend = 0.14f;
        [Range(0, 4)] public int atrousIterations = 2;

        [Header("Atmosphere, Volumetrics & Sharpening")]
        public bool renderSky = true;
        [Range(0.0002f, 0.005f)] public float fogDensity = 0.0012f;
        [Range(0f, 2.5f)] public float volumetricIntensity = 0.85f;
        [Range(0f, 1.0f)] public float sharpenStrength = 0.45f;
    }

    public Settings settings = new Settings();
    private FractalVoxelRenderPass renderPass;
    private Material compositeMaterial;

    public override void Create()
    {
        if (settings.compositeShader != null)
        {
            compositeMaterial = CoreUtils.CreateEngineMaterial(settings.compositeShader);
        }
        renderPass = new FractalVoxelRenderPass(settings, compositeMaterial)
        {
            renderPassEvent = RenderPassEvent.AfterRenderingSkybox
        };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (settings.raymarchCompute == null || settings.compositeShader == null) return;

        if (compositeMaterial == null)
        {
            compositeMaterial = CoreUtils.CreateEngineMaterial(settings.compositeShader);
            renderPass.SetMaterial(compositeMaterial);
        }

        CameraType camType = renderingData.cameraData.cameraType;
        if (camType == CameraType.Preview || camType == CameraType.Reflection) return;

        renderer.EnqueuePass(renderPass);
    }

    protected override void Dispose(bool disposing)
    {
        renderPass?.Dispose();
        CoreUtils.Destroy(compositeMaterial);
    }

    private class CameraHistory
    {
        public RTHandle historyA;
        public RTHandle historyB;
        public RTHandle normalDepthA;
        public RTHandle normalDepthB;
        public Matrix4x4 prevViewProj;
        public Matrix4x4 prevInvViewProj;
        public int frameIndex;
        public bool valid;

        public void Release()
        {
            historyA?.Release();
            historyB?.Release();
            normalDepthA?.Release();
            normalDepthB?.Release();
            historyA = null;
            historyB = null;
            normalDepthA = null;
            normalDepthB = null;
            valid = false;
        }
    }

    private class FractalVoxelRenderPass : ScriptableRenderPass
    {
        private readonly Settings settings;
        private Material compositeMaterial;
        private readonly Dictionary<int, CameraHistory> histories = new Dictionary<int, CameraHistory>();

        // Texture IDs
        private static readonly int DirectAOOutId = Shader.PropertyToID("_DirectAOOut");
        private static readonly int RawGIOutId = Shader.PropertyToID("_RawGIOut");
        private static readonly int AlbedoOutId = Shader.PropertyToID("_AlbedoOut");
        private static readonly int NormalDepthOutId = Shader.PropertyToID("_NormalDepthOut");
        private static readonly int ResultDepthOutId = Shader.PropertyToID("_ResultDepthOut");

        private static readonly int RawGIInId = Shader.PropertyToID("_RawGIIn");
        private static readonly int NormalDepthInId = Shader.PropertyToID("_NormalDepthIn");
        private static readonly int PrevHistoryInId = Shader.PropertyToID("_PrevHistoryIn");
        private static readonly int PrevNormalDepthInId = Shader.PropertyToID("_PrevNormalDepthIn");
        private static readonly int HistoryOutId = Shader.PropertyToID("_HistoryOut");

        private static readonly int FilterInId = Shader.PropertyToID("_FilterIn");
        private static readonly int FilterOutId = Shader.PropertyToID("_FilterOut");

        private static readonly int DirectAOInId = Shader.PropertyToID("_DirectAOIn");
        private static readonly int AlbedoInId = Shader.PropertyToID("_AlbedoIn");
        private static readonly int PreSharpColorOutId = Shader.PropertyToID("_PreSharpColorOut");
        private static readonly int PreSharpColorInId = Shader.PropertyToID("_PreSharpColorIn");
        private static readonly int ResultColorOutId = Shader.PropertyToID("_ResultColorOut");

        private static readonly int VoxelColorTexId = Shader.PropertyToID("_VoxelColorTex");
        private static readonly int VoxelDepthTexId = Shader.PropertyToID("_VoxelDepthTex");

        // Uniform IDs
        private static readonly int GpuViewProjId = Shader.PropertyToID("_GpuViewProj");
        private static readonly int InvViewProjId = Shader.PropertyToID("_InvViewProj");
        private static readonly int PrevViewProjId = Shader.PropertyToID("_PrevViewProj");
        private static readonly int PrevInvViewProjId = Shader.PropertyToID("_PrevInvViewProj");
        private static readonly int ScreenSizeId = Shader.PropertyToID("_ScreenSize");
        private static readonly int SunDirId = Shader.PropertyToID("_SunDir");
        private static readonly int VoxelSizeId = Shader.PropertyToID("_VoxelSize");
        private static readonly int MaxDistanceId = Shader.PropertyToID("_MaxDistance");
        private static readonly int LodDistanceId = Shader.PropertyToID("_LodDistance");
        private static readonly int FractalIterationsId = Shader.PropertyToID("_FractalIterations");
        private static readonly int FrameIndexId = Shader.PropertyToID("_FrameIndex");
        private static readonly int ResetHistoryId = Shader.PropertyToID("_ResetHistory");
        private static readonly int EnableGIId = Shader.PropertyToID("_EnableGI");
        private static readonly int GIIntensityId = Shader.PropertyToID("_GIIntensity");
        private static readonly int TemporalBlendId = Shader.PropertyToID("_TemporalBlend");
        private static readonly int FogDensityId = Shader.PropertyToID("_FogDensity");
        private static readonly int VolumetricIntensityId = Shader.PropertyToID("_VolumetricIntensity");
        private static readonly int ShadowSharpnessId = Shader.PropertyToID("_ShadowSharpness");
        private static readonly int SharpenStrengthId = Shader.PropertyToID("_SharpenStrength");
        private static readonly int RenderSkyId = Shader.PropertyToID("_RenderSky");
        private static readonly int TimeSecId = Shader.PropertyToID("_TimeSec");
        private static readonly int StepSizeId = Shader.PropertyToID("_StepSize");

        private class RaymarchPassData
        {
            public ComputeShader cs;
            public int kernel;
            public TextureHandle directAO;
            public TextureHandle rawGI;
            public TextureHandle albedoTex;
            public TextureHandle normalDepth;
            public TextureHandle depthTex;
            public int width;
            public int height;
            public Matrix4x4 gpuViewProj;
            public Matrix4x4 invViewProj;
            public Vector4 screenSize;
            public Vector4 sunDir;
            public float voxelSize;
            public float maxDistance;
            public float lodDistance;
            public int fractalIterations;
            public int frameIndex;
            public int enableGI;
            public float giIntensity;
            public float shadowSharpness;
            public float timeSec;
        }

        private class TemporalPassData
        {
            public ComputeShader cs;
            public int kernel;
            public TextureHandle rawGI;
            public TextureHandle currNormalDepth;
            public TextureHandle prevHistory;
            public TextureHandle prevNormalDepth;
            public TextureHandle currHistory;
            public int width;
            public int height;
            public Matrix4x4 invViewProj;
            public Matrix4x4 prevViewProj;
            public Matrix4x4 prevInvViewProj;
            public Vector4 screenSize;
            public float voxelSize;
            public int resetHistory;
            public float temporalBlend;
        }

        private class AtrousPassData
        {
            public ComputeShader cs;
            public int kernel;
            public TextureHandle inputTex;
            public TextureHandle normalDepth;
            public TextureHandle outputTex;
            public int width;
            public int height;
            public Vector4 screenSize;
            public float voxelSize;
            public int stepSize;
        }

        private class ResolvePassData
        {
            public ComputeShader cs;
            public int kernel;
            public TextureHandle directAO;
            public TextureHandle giIn;
            public TextureHandle albedoIn;
            public TextureHandle preSharpOut;
            public int width;
            public int height;
            public Matrix4x4 invViewProj;
            public Vector4 screenSize;
            public Vector4 sunDir;
            public int frameIndex;
            public float fogDensity;
            public float volumetricIntensity;
            public int renderSky;
            public float timeSec;
            public int fractalIterations;
        }

        private class CASPassData
        {
            public ComputeShader cs;
            public int kernel;
            public TextureHandle inputTex;
            public TextureHandle outputTex;
            public int width;
            public int height;
            public Vector4 screenSize;
            public float sharpenStrength;
        }

        private class CompositePassData
        {
            public Material material;
            public TextureHandle colorTex;
            public TextureHandle depthTex;
        }

        public FractalVoxelRenderPass(Settings settings, Material material)
        {
            this.settings = settings;
            this.compositeMaterial = material;
        }

        public void SetMaterial(Material material) => compositeMaterial = material;

        public void Dispose()
        {
            foreach (var kv in histories)
            {
                kv.Value.Release();
            }
            histories.Clear();
        }

        private CameraHistory GetOrCreateHistory(int camId, int width, int height)
        {
            if (!histories.TryGetValue(camId, out CameraHistory hist))
            {
                hist = new CameraHistory();
                histories.Add(camId, hist);
            }

            var rtDesc = new RenderTextureDescriptor(width, height, GraphicsFormat.R16G16B16A16_SFloat, 0)
            {
                dimension = TextureDimension.Tex2D,
                msaaSamples = 1,
                enableRandomWrite = true
            };

            bool reallocated = false;
            reallocated |= RenderingUtils.ReAllocateHandleIfNeeded(ref hist.historyA, rtDesc, FilterMode.Point, TextureWrapMode.Clamp, name: $"FractalGIHistoryA_{camId}");
            reallocated |= RenderingUtils.ReAllocateHandleIfNeeded(ref hist.historyB, rtDesc, FilterMode.Point, TextureWrapMode.Clamp, name: $"FractalGIHistoryB_{camId}");
            reallocated |= RenderingUtils.ReAllocateHandleIfNeeded(ref hist.normalDepthA, rtDesc, FilterMode.Point, TextureWrapMode.Clamp, name: $"FractalNDA_{camId}");
            reallocated |= RenderingUtils.ReAllocateHandleIfNeeded(ref hist.normalDepthB, rtDesc, FilterMode.Point, TextureWrapMode.Clamp, name: $"FractalNDB_{camId}");

            if (reallocated)
            {
                hist.valid = false;
            }

            return hist;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (settings.raymarchCompute == null || compositeMaterial == null) return;

            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();

            int width = cameraData.cameraTargetDescriptor.width;
            int height = cameraData.cameraTargetDescriptor.height;
            if (width <= 0 || height <= 0) return;

            int camId = cameraData.camera.GetInstanceID();
            CameraHistory hist = GetOrCreateHistory(camId, width, height);

            bool ping = (hist.frameIndex & 1) == 0;
            TextureHandle prevHistory = renderGraph.ImportTexture(ping ? hist.historyA : hist.historyB);
            TextureHandle currHistory = renderGraph.ImportTexture(ping ? hist.historyB : hist.historyA);
            TextureHandle prevND = renderGraph.ImportTexture(ping ? hist.normalDepthA : hist.normalDepthB);
            TextureHandle currND = renderGraph.ImportTexture(ping ? hist.normalDepthB : hist.normalDepthA);

            var rgbaDesc = new TextureDesc(width, height)
            {
                format = GraphicsFormat.R16G16B16A16_SFloat,
                enableRandomWrite = true,
                clearBuffer = false
            };
            var depthDesc = new TextureDesc(width, height)
            {
                format = GraphicsFormat.R32_SFloat,
                enableRandomWrite = true,
                clearBuffer = false,
                name = "FractalVoxelDepth"
            };

            rgbaDesc.name = "FractalDirectAO";
            TextureHandle directAO = renderGraph.CreateTexture(rgbaDesc);
            rgbaDesc.name = "FractalRawGI";
            TextureHandle rawGI = renderGraph.CreateTexture(rgbaDesc);
            rgbaDesc.name = "FractalAlbedo";
            TextureHandle albedoTex = renderGraph.CreateTexture(rgbaDesc);
            rgbaDesc.name = "FractalPreSharpColor";
            TextureHandle preSharpTex = renderGraph.CreateTexture(rgbaDesc);
            rgbaDesc.name = "FractalFinalColor";
            TextureHandle finalColorTex = renderGraph.CreateTexture(rgbaDesc);
            TextureHandle depthTex = renderGraph.CreateTexture(depthDesc);

            Matrix4x4 view = cameraData.GetViewMatrix();
            Matrix4x4 proj = cameraData.GetProjectionMatrix();
            Matrix4x4 gpuProj = GL.GetGPUProjectionMatrix(proj, false);
            Matrix4x4 viewProj = proj * view;
            Matrix4x4 invViewProj = viewProj.inverse;
            Vector4 screenSize = new Vector4(width, height, 1.0f / width, 1.0f / height);

            Vector3 sunDir = RenderSettings.sun != null
                ? -RenderSettings.sun.transform.forward
                : new Vector3(0.4f, 0.8f, 0.3f).normalized;
            float timeSec = UnityEngine.Application.isPlaying ? Time.time : Time.realtimeSinceStartup;

            // Pass 1: Primary Raymarch + Crisp Direct + High-Freq AO + 1spp GI
            using (var builder = renderGraph.AddComputePass<RaymarchPassData>("Fractal Raymarch (Crisp Direct + GI)", out var data))
            {
                data.cs = settings.raymarchCompute;
                data.kernel = settings.raymarchCompute.FindKernel("CSRaymarch");
                data.directAO = directAO;
                data.rawGI = rawGI;
                data.albedoTex = albedoTex;
                data.normalDepth = currND;
                data.depthTex = depthTex;
                data.width = width;
                data.height = height;
                data.gpuViewProj = gpuProj * view;
                data.invViewProj = invViewProj;
                data.screenSize = screenSize;
                data.sunDir = sunDir;
                data.voxelSize = settings.voxelSize;
                data.maxDistance = settings.maxDistance;
                data.lodDistance = settings.lodDistance;
                data.fractalIterations = settings.fractalIterations;
                data.frameIndex = hist.frameIndex;
                data.enableGI = settings.enableGI ? 1 : 0;
                data.giIntensity = settings.giIntensity;
                data.shadowSharpness = settings.shadowSharpness;
                data.timeSec = timeSec;

                builder.UseTexture(directAO, AccessFlags.Write);
                builder.UseTexture(rawGI, AccessFlags.Write);
                builder.UseTexture(albedoTex, AccessFlags.Write);
                builder.UseTexture(currND, AccessFlags.Write);
                builder.UseTexture(depthTex, AccessFlags.Write);
                builder.SetGlobalTextureAfterPass(depthTex, VoxelDepthTexId);

                builder.SetRenderFunc((RaymarchPassData d, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    cmd.SetComputeTextureParam(d.cs, d.kernel, DirectAOOutId, d.directAO);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, RawGIOutId, d.rawGI);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, AlbedoOutId, d.albedoTex);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, NormalDepthOutId, d.normalDepth);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, ResultDepthOutId, d.depthTex);

                    cmd.SetComputeMatrixParam(d.cs, GpuViewProjId, d.gpuViewProj);
                    cmd.SetComputeMatrixParam(d.cs, InvViewProjId, d.invViewProj);
                    cmd.SetComputeVectorParam(d.cs, ScreenSizeId, d.screenSize);
                    cmd.SetComputeVectorParam(d.cs, SunDirId, d.sunDir);
                    cmd.SetComputeFloatParam(d.cs, VoxelSizeId, d.voxelSize);
                    cmd.SetComputeFloatParam(d.cs, MaxDistanceId, d.maxDistance);
                    cmd.SetComputeFloatParam(d.cs, LodDistanceId, d.lodDistance);
                    cmd.SetComputeIntParam(d.cs, FractalIterationsId, d.fractalIterations);
                    cmd.SetComputeIntParam(d.cs, FrameIndexId, d.frameIndex);
                    cmd.SetComputeIntParam(d.cs, EnableGIId, d.enableGI);
                    cmd.SetComputeFloatParam(d.cs, GIIntensityId, d.giIntensity);
                    cmd.SetComputeFloatParam(d.cs, ShadowSharpnessId, d.shadowSharpness);
                    cmd.SetComputeFloatParam(d.cs, TimeSecId, d.timeSec);

                    cmd.DispatchCompute(d.cs, d.kernel, (d.width + 7) / 8, (d.height + 7) / 8, 1);
                });
            }

            // Pass 2: Temporal Reprojection (GI Only)
            using (var builder = renderGraph.AddComputePass<TemporalPassData>("Fractal Temporal GI", out var data))
            {
                data.cs = settings.raymarchCompute;
                data.kernel = settings.raymarchCompute.FindKernel("CSTemporal");
                data.rawGI = rawGI;
                data.currNormalDepth = currND;
                data.prevHistory = prevHistory;
                data.prevNormalDepth = prevND;
                data.currHistory = currHistory;
                data.width = width;
                data.height = height;
                data.invViewProj = invViewProj;
                data.prevViewProj = hist.valid ? hist.prevViewProj : viewProj;
                data.prevInvViewProj = hist.valid ? hist.prevInvViewProj : invViewProj;
                data.screenSize = screenSize;
                data.voxelSize = settings.voxelSize;
                data.resetHistory = hist.valid ? 0 : 1;
                data.temporalBlend = settings.temporalBlend;

                builder.UseTexture(rawGI, AccessFlags.Read);
                builder.UseTexture(currND, AccessFlags.Read);
                builder.UseTexture(prevHistory, AccessFlags.Read);
                builder.UseTexture(prevND, AccessFlags.Read);
                builder.UseTexture(currHistory, AccessFlags.Write);

                builder.SetRenderFunc((TemporalPassData d, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    cmd.SetComputeTextureParam(d.cs, d.kernel, RawGIInId, d.rawGI);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, NormalDepthInId, d.currNormalDepth);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, PrevHistoryInId, d.prevHistory);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, PrevNormalDepthInId, d.prevNormalDepth);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, HistoryOutId, d.currHistory);

                    cmd.SetComputeMatrixParam(d.cs, InvViewProjId, d.invViewProj);
                    cmd.SetComputeMatrixParam(d.cs, PrevViewProjId, d.prevViewProj);
                    cmd.SetComputeMatrixParam(d.cs, PrevInvViewProjId, d.prevInvViewProj);
                    cmd.SetComputeVectorParam(d.cs, ScreenSizeId, d.screenSize);
                    cmd.SetComputeFloatParam(d.cs, VoxelSizeId, d.voxelSize);
                    cmd.SetComputeIntParam(d.cs, ResetHistoryId, d.resetHistory);
                    cmd.SetComputeFloatParam(d.cs, TemporalBlendId, d.temporalBlend);

                    cmd.DispatchCompute(d.cs, d.kernel, (d.width + 7) / 8, (d.height + 7) / 8, 1);
                });
            }

            // Pass 3: A-Trous Spatial Denoising (GI Only)
            TextureHandle denoisedGI = currHistory;
            int atrousCount = Mathf.Clamp(settings.atrousIterations, 0, 4);

            if (atrousCount > 0)
            {
                rgbaDesc.name = "FractalAtrousA";
                TextureHandle atrousA = renderGraph.CreateTexture(rgbaDesc);
                rgbaDesc.name = "FractalAtrousB";
                TextureHandle atrousB = renderGraph.CreateTexture(rgbaDesc);

                TextureHandle src = currHistory;
                for (int i = 0; i < atrousCount; i++)
                {
                    TextureHandle dst = (i & 1) == 0 ? atrousA : atrousB;
                    int step = 1 << i;

                    using (var builder = renderGraph.AddComputePass<AtrousPassData>($"Fractal GI A-Trous Step {step}", out var data))
                    {
                        data.cs = settings.raymarchCompute;
                        data.kernel = settings.raymarchCompute.FindKernel("CSAtrous");
                        data.inputTex = src;
                        data.normalDepth = currND;
                        data.outputTex = dst;
                        data.width = width;
                        data.height = height;
                        data.screenSize = screenSize;
                        data.voxelSize = settings.voxelSize;
                        data.stepSize = step;

                        builder.UseTexture(src, AccessFlags.Read);
                        builder.UseTexture(currND, AccessFlags.Read);
                        builder.UseTexture(dst, AccessFlags.Write);

                        builder.SetRenderFunc((AtrousPassData d, ComputeGraphContext ctx) =>
                        {
                            var cmd = ctx.cmd;
                            cmd.SetComputeTextureParam(d.cs, d.kernel, FilterInId, d.inputTex);
                            cmd.SetComputeTextureParam(d.cs, d.kernel, NormalDepthInId, d.normalDepth);
                            cmd.SetComputeTextureParam(d.cs, d.kernel, FilterOutId, d.outputTex);
                            cmd.SetComputeVectorParam(d.cs, ScreenSizeId, d.screenSize);
                            cmd.SetComputeFloatParam(d.cs, VoxelSizeId, d.voxelSize);
                            cmd.SetComputeIntParam(d.cs, StepSizeId, d.stepSize);

                            cmd.DispatchCompute(d.cs, d.kernel, (d.width + 7) / 8, (d.height + 7) / 8, 1);
                        });
                    }

                    src = dst;
                }
                denoisedGI = src;
            }

            // Pass 4: Resolve (Crisp Direct + Denoised GI * AO + Volumetrics + Sky)
            using (var builder = renderGraph.AddComputePass<ResolvePassData>("Fractal Photon Resolve", out var data))
            {
                data.cs = settings.raymarchCompute;
                data.kernel = settings.raymarchCompute.FindKernel("CSResolve");
                data.directAO = directAO;
                data.giIn = denoisedGI;
                data.albedoIn = albedoTex;
                data.preSharpOut = preSharpTex;
                data.width = width;
                data.height = height;
                data.invViewProj = invViewProj;
                data.screenSize = screenSize;
                data.sunDir = sunDir;
                data.frameIndex = hist.frameIndex;
                data.fogDensity = settings.fogDensity;
                data.volumetricIntensity = settings.volumetricIntensity;
                data.renderSky = settings.renderSky ? 1 : 0;
                data.timeSec = timeSec;
                data.fractalIterations = settings.fractalIterations;

                builder.UseTexture(directAO, AccessFlags.Read);
                builder.UseTexture(denoisedGI, AccessFlags.Read);
                builder.UseTexture(albedoTex, AccessFlags.Read);
                builder.UseTexture(preSharpTex, AccessFlags.Write);

                builder.SetRenderFunc((ResolvePassData d, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    cmd.SetComputeTextureParam(d.cs, d.kernel, DirectAOInId, d.directAO);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, FilterInId, d.giIn);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, AlbedoInId, d.albedoIn);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, PreSharpColorOutId, d.preSharpOut);

                    cmd.SetComputeMatrixParam(d.cs, InvViewProjId, d.invViewProj);
                    cmd.SetComputeVectorParam(d.cs, ScreenSizeId, d.screenSize);
                    cmd.SetComputeVectorParam(d.cs, SunDirId, d.sunDir);
                    cmd.SetComputeIntParam(d.cs, FrameIndexId, d.frameIndex);
                    cmd.SetComputeFloatParam(d.cs, FogDensityId, d.fogDensity);
                    cmd.SetComputeFloatParam(d.cs, VolumetricIntensityId, d.volumetricIntensity);
                    cmd.SetComputeIntParam(d.cs, RenderSkyId, d.renderSky);
                    cmd.SetComputeFloatParam(d.cs, TimeSecId, d.timeSec);
                    cmd.SetComputeIntParam(d.cs, FractalIterationsId, d.fractalIterations);

                    cmd.DispatchCompute(d.cs, d.kernel, (d.width + 7) / 8, (d.height + 7) / 8, 1);
                });
            }

            // Pass 5: Contrast Adaptive Sharpening (CAS)
            using (var builder = renderGraph.AddComputePass<CASPassData>("Fractal CAS Sharpen", out var data))
            {
                data.cs = settings.raymarchCompute;
                data.kernel = settings.raymarchCompute.FindKernel("CSCAS");
                data.inputTex = preSharpTex;
                data.outputTex = finalColorTex;
                data.width = width;
                data.height = height;
                data.screenSize = screenSize;
                data.sharpenStrength = settings.sharpenStrength;

                builder.UseTexture(preSharpTex, AccessFlags.Read);
                builder.UseTexture(finalColorTex, AccessFlags.Write);
                builder.SetGlobalTextureAfterPass(finalColorTex, VoxelColorTexId);

                builder.SetRenderFunc((CASPassData d, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    cmd.SetComputeTextureParam(d.cs, d.kernel, PreSharpColorInId, d.inputTex);
                    cmd.SetComputeTextureParam(d.cs, d.kernel, ResultColorOutId, d.outputTex);
                    cmd.SetComputeVectorParam(d.cs, ScreenSizeId, d.screenSize);
                    cmd.SetComputeFloatParam(d.cs, SharpenStrengthId, d.sharpenStrength);

                    cmd.DispatchCompute(d.cs, d.kernel, (d.width + 7) / 8, (d.height + 7) / 8, 1);
                });
            }

            // Pass 6: Composite Color & SV_Depth into URP Scene
            using (var builder = renderGraph.AddRasterRenderPass<CompositePassData>("Fractal Voxel Composite", out var data))
            {
                data.material = compositeMaterial;
                data.colorTex = finalColorTex;
                data.depthTex = depthTex;

                builder.UseTexture(finalColorTex, AccessFlags.Read);
                builder.UseTexture(depthTex, AccessFlags.Read);
                builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.Write);
                builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.ReadWrite);

                builder.SetRenderFunc((CompositePassData d, RasterGraphContext ctx) =>
                {
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, 0, MeshTopology.Triangles, 3, 1);
                });
            }

            hist.prevViewProj = viewProj;
            hist.prevInvViewProj = invViewProj;
            hist.frameIndex++;
            hist.valid = true;
        }
    }
}