using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Native = StutterPro.GpuPreview.D3D11Native;

namespace StutterPro.GpuPreview
{
    // Pixel bounds in target coordinates, with color packed as 0xAABBGGRR.
    [StructLayout(LayoutKind.Sequential)]
    public struct GpuRect
    {
        public float Left, Top, Right, Bottom;
        public uint Rgba;

        public GpuRect(float left, float top, float right, float bottom, uint rgba)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
            Rgba = rgba;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GpuVertex
    {
        // Physical-pixel X/Y; normalized atlas U/V. Use a negative U on all three solid vertices.
        public float X, Y, U, V;
        public uint Rgba;

        public GpuVertex(float x, float y, float u, float v, uint rgba)
        {
            X = x;
            Y = y;
            U = u;
            V = v;
            Rgba = rgba;
        }
    }

    public struct GpuBatch
    {
        public int FirstVertex, VertexCount;
        public int ClipLeft, ClipTop, ClipRight, ClipBottom;
        public int TextureSlot;

        public GpuBatch(int firstVertex, int vertexCount, int clipLeft, int clipTop, int clipRight, int clipBottom)
        {
            FirstVertex = firstVertex;
            VertexCount = vertexCount;
            ClipLeft = clipLeft;
            ClipTop = clipTop;
            ClipRight = clipRight;
            ClipBottom = clipBottom;
            TextureSlot = 0;
        }
    }

    // Consecutive batches composited as one group. Clip right/bottom are exclusive.
    public struct GpuLayer
    {
        public int FirstBatch, BatchCount;
        public int ClipLeft, ClipTop, ClipRight, ClipBottom;
        public float Opacity;
    }

    public sealed class GpuTexture : IDisposable
    {
        internal GpuRenderer Owner { get; private set; }
        internal IntPtr Resource { get { return resource; } }
        internal IntPtr View { get { return view; } }
        private IntPtr resource, view;

        public int Width { get; private set; }
        public int Height { get; private set; }

        internal GpuTexture(GpuRenderer owner, int width, int height, IntPtr resource, IntPtr view)
        {
            Owner = owner;
            Width = width;
            Height = height;
            this.resource = resource;
            this.view = view;
        }

        public void Dispose()
        {
            GpuRenderer owner = Owner;
            if (owner != null) owner.ReleaseTexture(this);
        }

        internal void ReleaseNative()
        {
            Native.Release(ref view);
            Native.Release(ref resource);
            Owner = null;
        }
    }

    // A thread-owned D3D11 immediate context and bounded queue of GPU completion events.
    public sealed unsafe class GpuRenderer : IDisposable
    {
        private const int InitialInstanceCapacity = 4096;
        private const int InitialMeshCapacity = 4096;
        private const int CompletionTimeoutSeconds = 5;
        private const string ShaderSource = @"
cbuffer TargetTransform : register(b0) { float4 Transform; };
struct Vertex { float4 Position : SV_Position; nointerpolation float4 Color : COLOR; };

Vertex VSMain(float4 bounds : BOUNDS, float4 color : COLOR, uint vertexId : SV_VertexID)
{
    float2 corner = float2(vertexId & 1, vertexId >> 1);
    float2 position = lerp(bounds.xy, bounds.zw, corner);
    Vertex vertex;
    vertex.Position = float4(position * Transform.xy + Transform.zw, 0, 1);
    vertex.Color = color;
    return vertex;
}

float4 PSMain(Vertex vertex) : SV_Target { return vertex.Color; }
";

        private const string MeshShaderSource = @"
cbuffer TargetTransform : register(b0) { float4 Transform; };
Texture2D Atlas : register(t0);
SamplerState AtlasSampler : register(s0);
struct Vertex { float4 Position : SV_Position; float2 UV : TEXCOORD; float4 Color : COLOR; };

Vertex VSMain(float4 positionUv : POSITION, float4 color : COLOR)
{
    Vertex vertex;
    vertex.Position = float4(positionUv.xy * Transform.xy + Transform.zw, 0, 1);
    vertex.UV = positionUv.zw;
    vertex.Color = color;
    return vertex;
}

float4 PSMain(Vertex vertex) : SV_Target
{
    if (vertex.UV.x < 0) return vertex.Color;
    return Atlas.SampleLevel(AtlasSampler, vertex.UV, 0) * vertex.Color;
}
";

        private const string LayerShaderSource = @"
Texture2D<float4> LayerColor : register(t1);

float4 VSMain(uint vertexId : SV_VertexID) : SV_Position
{
    float2 position = float2((vertexId & 1) * 4 - 1.0, 1.0 - (vertexId >> 1) * 4);
    return float4(position, 0, 1);
}

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    return LayerColor.Load(int3(int2(position.xy), 0));
}
";

        private sealed class ShaderCode
        {
            internal readonly byte[] Vertex, Pixel;

            internal ShaderCode(string source, string sourceName)
            {
                Vertex = CompileShader(source, sourceName, "VSMain", "vs_5_0");
                Pixel = CompileShader(source, sourceName, "PSMain", "ps_5_0");
            }
        }

        private static readonly Lazy<ShaderCode> Shaders = new Lazy<ShaderCode>(() => new ShaderCode(ShaderSource, "PreviewRectangles.hlsl"));
        private static readonly Lazy<ShaderCode> MeshShaders = new Lazy<ShaderCode>(() => new ShaderCode(MeshShaderSource, "PreviewMesh.hlsl"));
        private static readonly Lazy<ShaderCode> LayerShaders = new Lazy<ShaderCode>(() => new ShaderCode(LayerShaderSource, "PreviewLayer.hlsl"));

        private readonly int ownerThreadId;
        private readonly IntPtr[] frameQueries;
        private readonly HashSet<GpuTexture> textures = new HashSet<GpuTexture>();
        private int oldestQuery;
        private int outstanding;
        private int instanceCapacity, meshCapacity;
        private bool disposed;
        private bool meshPipelineBound;
        private GpuTexture boundAtlas;

        private IntPtr device, context, targetTexture, targetView, stagingTexture;
        private IntPtr swapChain, backBuffer;
        private IntPtr vertexShader, pixelShader, inputLayout, transformBuffer, instanceBuffer, blendState, rasterizerState;
        private IntPtr meshVertexShader, meshPixelShader, meshInputLayout, meshBuffer, meshRasterizerState, meshSampler;
        private IntPtr layerTexture, layerTargetView, layerResourceView, layerVertexShader, layerPixelShader, layerBlendState;
        private IntPtr boundVertexBuffer;

        private Native.CreateBuffer createBuffer;
        private Native.Map map;
        private Native.Unmap unmap;
        private Native.DrawInstanced drawInstanced;
        private Native.DrawVertices drawVertices;
        private Native.SetShader setVertexShader, setPixelShader;
        private Native.SetInputLayout setInputLayout;
        private Native.SetVertexBuffers setVertexBuffers;
        private Native.SetPrimitiveTopology setPrimitiveTopology;
        private Native.SetRasterizerState setRasterizerState;
        private Native.SetScissorRects setScissorRects;
        private Native.SetRenderTargets setRenderTargets;
        private Native.SetBlendState setBlendState;
        private Native.SetObjects setPixelResources, setPixelSamplers;
        private Native.UpdateSubresource updateSubresource;
        private Native.End end;
        private Native.GetData getData;
        private Native.CopyResource copyResource;
        private Native.ClearRenderTargetView clearRenderTargetView;
        private Native.ContextCommand clearState, flush;
        private Native.GetDeviceRemovedReason getDeviceRemovedReason;
        private Native.Present present;

        public int Width { get; private set; }
        public int Height { get; private set; }
        public int MaxOutstanding { get { return frameQueries.Length; } }
        public string AdapterDescription { get; private set; }
        public uint VendorId { get; private set; }
        public uint DeviceId { get; private set; }
        public string DriverVersion { get; private set; }
        public string FeatureLevel { get; private set; }
        public string DeviceType { get { return "Hardware"; } }
        public string RenderTargetFormat { get { return "R8G8B8A8_UNORM"; } }
        public long SubmittedFrames { get; private set; }
        public long CompletedFrames { get; private set; }
        public int OutstandingFrames { get { return outstanding; } }
        public long LastCompletionTimestamp { get; private set; }
        // Set on the owner thread. When enabled, a busy swap chain can skip presentation.
        public bool UseNonBlockingPresent { get; set; }
        public int LastPresentResult { get; private set; }
        public bool LastPresentSkipped
        {
            get { return LastPresentResult == Native.DxgiErrorWasStillDrawing || LastPresentResult == Native.DxgiStatusOccluded; }
        }

        // Use a dedicated, physically sized HWND for flip-model presentation, or zero for offscreen rendering.
        public GpuRenderer(IntPtr hwnd, int width, int height, int maxOutstanding = 3)
        {
            if (width < 1 || width > 16384) throw new ArgumentOutOfRangeException("width");
            if (height < 1 || height > 16384) throw new ArgumentOutOfRangeException("height");
            if (maxOutstanding < 1 || maxOutstanding > 8) throw new ArgumentOutOfRangeException("maxOutstanding");
            Width = width;
            Height = height;
            ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            frameQueries = new IntPtr[maxOutstanding];

            try
            {
                uint requestedLevel = Native.FeatureLevel110;
                uint featureLevel;
                Native.Check(Native.D3D11CreateDevice(IntPtr.Zero, Native.DriverTypeHardware, IntPtr.Zero,
                    Native.CreateDeviceSingleThreaded, &requestedLevel, 1, Native.SdkVersion,
                    out device, out featureLevel, out context), "D3D11CreateDevice(Hardware, 11_0)");
                FeatureLevel = string.Format(CultureInfo.InvariantCulture, "{0}_{1}", featureLevel >> 12, (featureLevel >> 8) & 0xf);
                BindCommands();
                InitializeAdapter(hwnd);
                InitializeTarget();
                InitializePipeline();
                EnsureVertexCapacity(ref instanceBuffer, ref instanceCapacity, InitialInstanceCapacity, sizeof(GpuRect), "rectangle instances");
                BindVertexBuffer(instanceBuffer, (uint)sizeof(GpuRect));

                var queryDesc = new Native.QueryDescription { Query = Native.QueryEvent };
                var createQuery = Native.Bind<Native.CreateQuery>(device, 24);
                for (int i = 0; i < frameQueries.Length; i++)
                    Native.Check(createQuery(device, ref queryDesc, out frameQueries[i]), "CreateQuery(D3D11_QUERY_EVENT)");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void BindCommands()
        {
            createBuffer = Native.Bind<Native.CreateBuffer>(device, 3);
            getDeviceRemovedReason = Native.Bind<Native.GetDeviceRemovedReason>(device, 39);
            setPixelResources = Native.Bind<Native.SetObjects>(context, 8);
            setPixelShader = Native.Bind<Native.SetShader>(context, 9);
            setPixelSamplers = Native.Bind<Native.SetObjects>(context, 10);
            setVertexShader = Native.Bind<Native.SetShader>(context, 11);
            drawVertices = Native.Bind<Native.DrawVertices>(context, 13);
            map = Native.Bind<Native.Map>(context, 14);
            unmap = Native.Bind<Native.Unmap>(context, 15);
            setInputLayout = Native.Bind<Native.SetInputLayout>(context, 17);
            setVertexBuffers = Native.Bind<Native.SetVertexBuffers>(context, 18);
            drawInstanced = Native.Bind<Native.DrawInstanced>(context, 21);
            setPrimitiveTopology = Native.Bind<Native.SetPrimitiveTopology>(context, 24);
            end = Native.Bind<Native.End>(context, 28);
            getData = Native.Bind<Native.GetData>(context, 29);
            setRenderTargets = Native.Bind<Native.SetRenderTargets>(context, 33);
            setBlendState = Native.Bind<Native.SetBlendState>(context, 35);
            setRasterizerState = Native.Bind<Native.SetRasterizerState>(context, 43);
            setScissorRects = Native.Bind<Native.SetScissorRects>(context, 45);
            copyResource = Native.Bind<Native.CopyResource>(context, 47);
            updateSubresource = Native.Bind<Native.UpdateSubresource>(context, 48);
            clearRenderTargetView = Native.Bind<Native.ClearRenderTargetView>(context, 50);
            clearState = Native.Bind<Native.ContextCommand>(context, 110);
            flush = Native.Bind<Native.ContextCommand>(context, 111);
        }

        private void InitializeAdapter(IntPtr hwnd)
        {
            IntPtr dxgiDevice = IntPtr.Zero;
            IntPtr adapter = IntPtr.Zero;
            IntPtr adapter1 = IntPtr.Zero;
            try
            {
                dxgiDevice = Native.QueryInterface(device, Native.DxgiDeviceId, "IDXGIDevice");
                Native.Check(Native.Bind<Native.GetInterface>(dxgiDevice, 7)(dxgiDevice, out adapter), "IDXGIDevice.GetAdapter");
                adapter1 = Native.QueryInterface(adapter, Native.DxgiAdapter1Id, "IDXGIAdapter1");
                Native.AdapterDescription1 desc;
                Native.Check(Native.Bind<Native.GetAdapterDescription>(adapter1, 10)(adapter1, out desc), "IDXGIAdapter1.GetDesc1");
                if ((desc.Flags & Native.DxgiSoftware) != 0)
                    throw new NotSupportedException("DXGI reported a software adapter for the D3D11 device.");

                AdapterDescription = new string((char*)desc.Description, 0, 128).TrimEnd('\0');
                VendorId = desc.VendorId;
                DeviceId = desc.DeviceId;
                var dxgiDeviceId = Native.DxgiDeviceId;
                ulong driverVersion;
                int hr = Native.Bind<Native.CheckInterfaceSupport>(adapter1, 9)(adapter1, ref dxgiDeviceId, out driverVersion);
                DriverVersion = hr == 0
                    ? string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}.{3}", driverVersion >> 48,
                        (driverVersion >> 32) & 0xffff, (driverVersion >> 16) & 0xffff, driverVersion & 0xffff)
                    : "Unavailable (DXGI HRESULT 0x" + hr.ToString("X8", CultureInfo.InvariantCulture) + ")";

                if (hwnd != IntPtr.Zero)
                    InitializeSwapChain(adapter1, hwnd);
            }
            finally
            {
                Native.Release(ref adapter1);
                Native.Release(ref adapter);
                Native.Release(ref dxgiDevice);
            }
        }

        private void InitializeSwapChain(IntPtr adapter, IntPtr hwnd)
        {
            IntPtr factory = IntPtr.Zero;
            try
            {
                var factoryId = Native.DxgiFactory2Id;
                Native.Check(Native.Bind<Native.GetParent>(adapter, 6)(adapter, ref factoryId, out factory), "IDXGIAdapter.GetParent(IDXGIFactory2)");
                var desc = new Native.SwapChainDescription1
                {
                    Width = (uint)Width,
                    Height = (uint)Height,
                    Format = Native.FormatR8G8B8A8Unorm,
                    SampleCount = 1,
                    BufferUsage = Native.DxgiUsageRenderTarget,
                    BufferCount = 2,
                    SwapEffect = Native.SwapEffectFlipDiscard
                };
                Native.Check(Native.Bind<Native.CreateSwapChainForHwnd>(factory, 15)(factory, device, hwnd, ref desc,
                    IntPtr.Zero, IntPtr.Zero, out swapChain), "IDXGIFactory2.CreateSwapChainForHwnd");
                Native.Check(Native.Bind<Native.MakeWindowAssociation>(factory, 8)(factory, hwnd, Native.DxgiMakeWindowAssociationNoAltEnter),
                    "IDXGIFactory.MakeWindowAssociation(NO_ALT_ENTER)");
                var bufferId = Native.Texture2DId;
                Native.Check(Native.Bind<Native.GetSwapChainBuffer>(swapChain, 9)(swapChain, 0, ref bufferId, out backBuffer), "IDXGISwapChain.GetBuffer");
                present = Native.Bind<Native.Present>(swapChain, 8);
            }
            finally
            {
                Native.Release(ref factory);
            }
        }

        private static Native.Texture2DDescription GetTextureDescription(int width, int height)
        {
            return new Native.Texture2DDescription
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Native.FormatR8G8B8A8Unorm,
                SampleCount = 1
            };
        }

        private void InitializeTarget()
        {
            var desc = GetTextureDescription(Width, Height);
            desc.Usage = Native.UsageDefault;
            desc.BindFlags = Native.BindRenderTarget;
            Native.Check(Native.Bind<Native.CreateTexture2D>(device, 5)(device, ref desc, null, out targetTexture), "CreateTexture2D(render target)");
            Native.Check(Native.Bind<Native.CreateResourceView>(device, 9)(device, targetTexture, IntPtr.Zero, out targetView), "CreateRenderTargetView");
        }

        private void InitializePipeline()
        {
            CreatePipelineShaders(Shaders.Value, "BOUNDS", true, out vertexShader, out pixelShader, out inputLayout);

            float* transform = stackalloc float[4];
            transform[0] = 2f / Width;
            transform[1] = -2f / Height;
            transform[2] = -1f;
            transform[3] = 1f;
            var transformDesc = new Native.BufferDescription { ByteWidth = 16, Usage = Native.UsageImmutable, BindFlags = Native.BindConstantBuffer };
            var transformData = new Native.SubresourceData { Data = transform };
            Native.Check(createBuffer(device, ref transformDesc, &transformData, out transformBuffer), "CreateBuffer(target transform)");

            CreateBlendState(Native.BlendSourceAlpha, Native.BlendInverseSourceAlpha, Native.BlendOne,
                Native.BlendInverseSourceAlpha, out blendState);
            CreateRasterizer(false, out rasterizerState);

            var viewport = new Native.Viewport { Width = Width, Height = Height, MaxDepth = 1f };
            Native.Bind<Native.SetViewports>(context, 44)(context, 1, &viewport);
            setRasterizerState(context, rasterizerState);
            setBlendState(context, blendState, null, uint.MaxValue);
            BindRenderTarget(targetView);
            setPrimitiveTopology(context, Native.TriangleStrip);
            setInputLayout(context, inputLayout);
            setVertexShader(context, vertexShader, IntPtr.Zero, 0);
            setPixelShader(context, pixelShader, IntPtr.Zero, 0);
            var vertexConstants = transformBuffer;
            Native.Bind<Native.SetObjects>(context, 7)(context, 0, 1, &vertexConstants);
        }

        private void CreatePipelineShaders(ShaderCode shader, string semantic, bool instanced,
            out IntPtr vs, out IntPtr ps, out IntPtr layout)
        {
            layout = IntPtr.Zero;
            CreateShaderPair(shader, out vs, out ps);
            fixed (byte* vertex = shader.Vertex)
            {
                var vertexLength = (UIntPtr)(uint)shader.Vertex.Length;
                uint slotClass = instanced ? Native.PerInstanceData : Native.PerVertexData;
                uint stepRate = instanced ? 1u : 0u;
                Native.InputElement* elements = stackalloc Native.InputElement[2];
                elements[0] = new Native.InputElement { Format = Native.FormatR32G32B32A32Float, InputSlotClass = slotClass, InstanceDataStepRate = stepRate };
                elements[1] = new Native.InputElement { Format = Native.FormatR8G8B8A8Unorm, AlignedByteOffset = 16, InputSlotClass = slotClass, InstanceDataStepRate = stepRate };
                try
                {
                    elements[0].SemanticName = Marshal.StringToHGlobalAnsi(semantic);
                    elements[1].SemanticName = Marshal.StringToHGlobalAnsi("COLOR");
                    Native.Check(Native.Bind<Native.CreateInputLayout>(device, 11)(device, elements, 2, vertex, vertexLength, out layout), "CreateInputLayout");
                }
                finally
                {
                    Marshal.FreeHGlobal(elements[0].SemanticName);
                    Marshal.FreeHGlobal(elements[1].SemanticName);
                }
            }
        }

        private void CreateShaderPair(ShaderCode shader, out IntPtr vs, out IntPtr ps)
        {
            vs = ps = IntPtr.Zero;
            fixed (byte* vertex = shader.Vertex, pixel = shader.Pixel)
            {
                Native.Check(Native.Bind<Native.CreateShader>(device, 12)(device, vertex, (UIntPtr)(uint)shader.Vertex.Length,
                    IntPtr.Zero, out vs), "CreateVertexShader");
                Native.Check(Native.Bind<Native.CreateShader>(device, 15)(device, pixel, (UIntPtr)(uint)shader.Pixel.Length,
                    IntPtr.Zero, out ps), "CreatePixelShader");
            }
        }

        private void CreateBlendState(uint source, uint destination, uint sourceAlpha, uint destinationAlpha, out IntPtr state)
        {
            var desc = new Native.BlendDescription();
            desc.Target0 = new Native.RenderTargetBlendDescription
            {
                BlendEnable = 1,
                SourceBlend = source,
                DestinationBlend = destination,
                BlendOperation = Native.BlendAdd,
                SourceAlphaBlend = sourceAlpha,
                DestinationAlphaBlend = destinationAlpha,
                AlphaBlendOperation = Native.BlendAdd,
                RenderTargetWriteMask = Native.ColorWriteAll
            };
            Native.Check(Native.Bind<Native.CreateBlendState>(device, 20)(device, ref desc, out state), "CreateBlendState");
        }

        private void BindRenderTarget(IntPtr view)
        {
            setRenderTargets(context, 1, &view, IntPtr.Zero);
        }

        private void CreateRasterizer(bool scissor, out IntPtr state)
        {
            var desc = new Native.RasterizerDescription
            {
                FillMode = Native.FillSolid, CullMode = Native.CullNone, DepthClipEnable = 1, ScissorEnable = scissor ? 1 : 0
            };
            Native.Check(Native.Bind<Native.CreateRasterizerState>(device, 22)(device, ref desc, out state), "CreateRasterizerState");
        }

        private void InitializeMeshPipeline()
        {
            if (meshSampler != IntPtr.Zero) return;
            try
            {
                CreatePipelineShaders(MeshShaders.Value, "POSITION", false, out meshVertexShader, out meshPixelShader, out meshInputLayout);
                CreateRasterizer(true, out meshRasterizerState);
                var samplerDesc = new Native.SamplerDescription
                {
                    Filter = Native.FilterMinMagMipLinear,
                    AddressU = Native.TextureAddressClamp,
                    AddressV = Native.TextureAddressClamp,
                    AddressW = Native.TextureAddressClamp,
                    MaxAnisotropy = 1,
                    ComparisonFunction = Native.ComparisonNever
                };
                Native.Check(Native.Bind<Native.CreateSamplerState>(device, 23)(device, ref samplerDesc, out meshSampler), "CreateSamplerState");
            }
            catch
            {
                ReleaseMeshPipeline();
                throw;
            }
        }

        private void ReleaseMeshPipeline()
        {
            Native.Release(ref meshSampler);
            Native.Release(ref meshRasterizerState);
            Native.Release(ref meshInputLayout);
            Native.Release(ref meshPixelShader);
            Native.Release(ref meshVertexShader);
        }

        private void InitializeLayerPipeline()
        {
            if (layerBlendState != IntPtr.Zero) return;
            try
            {
                CreateShaderPair(LayerShaders.Value, out layerVertexShader, out layerPixelShader);
                var desc = GetTextureDescription(Width, Height);
                desc.BindFlags = Native.BindRenderTarget | Native.BindShaderResource;
                Native.Check(Native.Bind<Native.CreateTexture2D>(device, 5)(device, ref desc, null, out layerTexture), "CreateTexture2D(layer scratch)");
                Native.Check(Native.Bind<Native.CreateResourceView>(device, 9)(device, layerTexture, IntPtr.Zero, out layerTargetView),
                    "CreateRenderTargetView(layer scratch)");
                Native.Check(Native.Bind<Native.CreateResourceView>(device, 7)(device, layerTexture, IntPtr.Zero, out layerResourceView),
                    "CreateShaderResourceView(layer scratch)");
                CreateBlendState(Native.BlendConstant, Native.BlendInverseConstant, Native.BlendConstant,
                    Native.BlendInverseConstant, out layerBlendState);
            }
            catch
            {
                ReleaseLayerPipeline();
                throw;
            }
        }

        private void ReleaseLayerPipeline()
        {
            Native.Release(ref layerBlendState);
            Native.Release(ref layerResourceView);
            Native.Release(ref layerTargetView);
            Native.Release(ref layerTexture);
            Native.Release(ref layerPixelShader);
            Native.Release(ref layerVertexShader);
        }

        private void BindMeshPipeline(bool mesh)
        {
            if (meshPipelineBound == mesh) return;
            setRasterizerState(context, mesh ? meshRasterizerState : rasterizerState);
            setPrimitiveTopology(context, mesh ? Native.TriangleList : Native.TriangleStrip);
            setInputLayout(context, mesh ? meshInputLayout : inputLayout);
            setVertexShader(context, mesh ? meshVertexShader : vertexShader, IntPtr.Zero, 0);
            setPixelShader(context, mesh ? meshPixelShader : pixelShader, IntPtr.Zero, 0);
            var sampler = mesh ? meshSampler : IntPtr.Zero;
            setPixelSamplers(context, 0, 1, &sampler);
            if (!mesh) BindAtlas(null);
            meshPipelineBound = mesh;
        }

        private void BindAtlas(GpuTexture atlas)
        {
            if (ReferenceEquals(boundAtlas, atlas)) return;
            IntPtr view = atlas == null ? IntPtr.Zero : atlas.View;
            setPixelResources(context, 0, 1, &view);
            boundAtlas = atlas;
        }

        private void EnsureVertexCapacity(ref IntPtr buffer, ref int capacity, int count, int stride, string label)
        {
            if (count <= capacity) return;
            int maxCount = int.MaxValue / stride;
            if (count > maxCount) throw new ArgumentOutOfRangeException("count");
            int doubledCapacity = capacity <= maxCount / 2 ? capacity * 2 : maxCount;
            int newCapacity = Math.Max(count, doubledCapacity);
            var description = new Native.BufferDescription
            {
                ByteWidth = (uint)(newCapacity * stride),
                Usage = Native.UsageDynamic,
                BindFlags = Native.BindVertexBuffer,
                CpuAccessFlags = Native.CpuAccessWrite
            };
            IntPtr newBuffer;
            Native.Check(createBuffer(device, ref description, null, out newBuffer), "CreateBuffer(" + label + ")");
            Native.Release(ref buffer);
            buffer = newBuffer;
            capacity = newCapacity;
        }

        private void BindVertexBuffer(IntPtr buffer, uint stride)
        {
            if (boundVertexBuffer == buffer) return;
            uint offset = 0;
            setVertexBuffers(context, 0, 1, &buffer, &stride, &offset);
            boundVertexBuffer = buffer;
        }

        private void UploadVertexData(IntPtr buffer, void* source, int capacityBytes, int bytes)
        {
            Native.MappedSubresource mapped;
            Native.Check(map(context, buffer, 0, Native.MapWriteDiscard, 0, out mapped), "Map(vertex buffer)");
            try
            {
                Buffer.MemoryCopy(source, mapped.Data, capacityBytes, bytes);
            }
            finally
            {
                unmap(context, buffer, 0);
            }
        }

        public GpuTexture CreateTextureRgba(int width, int height, byte[] rgba)
        {
            CheckAvailable();
            if (width < 1 || width > 16384) throw new ArgumentOutOfRangeException("width");
            if (height < 1 || height > 16384) throw new ArgumentOutOfRangeException("height");
            int rowPitch = width * 4;
            ValidateTextureData(width, height, rgba, rowPitch);

            var desc = GetTextureDescription(width, height);
            desc.Usage = Native.UsageDefault;
            desc.BindFlags = Native.BindShaderResource;
            IntPtr resource = IntPtr.Zero;
            IntPtr view = IntPtr.Zero;
            try
            {
                fixed (byte* data = rgba)
                {
                    var initialData = new Native.SubresourceData { Data = data, RowPitch = (uint)rowPitch };
                    Native.Check(Native.Bind<Native.CreateTexture2D>(device, 5)(device, ref desc, &initialData, out resource), "CreateTexture2D(atlas)");
                }
                Native.Check(Native.Bind<Native.CreateResourceView>(device, 7)(device, resource, IntPtr.Zero, out view), "CreateShaderResourceView(atlas)");
                var texture = new GpuTexture(this, width, height, resource, view);
                textures.Add(texture);
                resource = view = IntPtr.Zero;
                return texture;
            }
            finally
            {
                Native.Release(ref view);
                Native.Release(ref resource);
            }
        }

        public void UpdateTextureRgba(GpuTexture tex, int x, int y, int width, int height, byte[] rgba, int rowPitch)
        {
            CheckAvailable();
            ValidateTexture(tex, "tex");
            if (x < 0 || x >= tex.Width) throw new ArgumentOutOfRangeException("x");
            if (y < 0 || y >= tex.Height) throw new ArgumentOutOfRangeException("y");
            if (width < 1 || width > tex.Width - x) throw new ArgumentOutOfRangeException("width");
            if (height < 1 || height > tex.Height - y) throw new ArgumentOutOfRangeException("height");
            ValidateTextureData(width, height, rgba, rowPitch);

            if (ReferenceEquals(boundAtlas, tex)) BindAtlas(null);
            var region = new Native.Box { Left = (uint)x, Top = (uint)y, Right = (uint)(x + width), Bottom = (uint)(y + height), Back = 1 };
            fixed (byte* data = rgba)
                updateSubresource(context, tex.Resource, 0, &region, data, (uint)rowPitch, 0);
        }

        private static void ValidateTextureData(int width, int height, byte[] rgba, int rowPitch)
        {
            if (rgba == null) throw new ArgumentNullException("rgba");
            int rowBytes = width * 4;
            if (rowPitch < rowBytes) throw new ArgumentOutOfRangeException("rowPitch");
            if (rgba.Length < (long)(height - 1) * rowPitch + rowBytes)
                throw new ArgumentException("RGBA source is shorter than the requested texture area.", "rgba");
        }

        private void ValidateTexture(GpuTexture texture, string parameterName)
        {
            if (texture == null) throw new ArgumentNullException(parameterName);
            if (texture.Owner == null) throw new ObjectDisposedException("GpuTexture");
            if (!ReferenceEquals(texture.Owner, this))
                throw new ArgumentException("The texture belongs to another GPU renderer.", parameterName);
        }

        internal void ReleaseTexture(GpuTexture texture)
        {
            CheckThread();
            if (ReferenceEquals(boundAtlas, texture)) BindAtlas(null);
            textures.Remove(texture);
            texture.ReleaseNative();
        }

        // Submits a clear and one ordered instanced batch. Full queues consume the oldest completion first.
        public void Draw(GpuRect[] rects, int count, uint clearRgba)
        {
            CheckAvailable();
            if (rects == null) throw new ArgumentNullException("rects");
            if (count < 0 || count > rects.Length) throw new ArgumentOutOfRangeException("count");
            if (outstanding == frameQueries.Length) WaitForFrame();

            if (count != 0)
            {
                EnsureVertexCapacity(ref instanceBuffer, ref instanceCapacity, count, sizeof(GpuRect), "rectangle instances");
                fixed (GpuRect* source = rects)
                    UploadVertexData(instanceBuffer, source, instanceCapacity * sizeof(GpuRect), count * sizeof(GpuRect));
                BindMeshPipeline(false);
                BindVertexBuffer(instanceBuffer, (uint)sizeof(GpuRect));
            }

            ClearTarget(targetView, clearRgba);
            if (count != 0) drawInstanced(context, 4, (uint)count, 0, 0);
            SubmitFrame();
        }

        // Ordered triangle-list batches. Clip right and bottom are exclusive. Null atlas is for solid geometry.
        public void DrawMesh(GpuVertex[] vertices, int vertexCount, GpuBatch[] batches, int batchCount, GpuTexture atlas, uint clearRgba)
        {
            DrawMesh(vertices, vertexCount, batches, batchCount, atlas, clearRgba, null, 0);
        }

        public void DrawMesh(GpuVertex[] vertices, int vertexCount, GpuBatch[] batches, int batchCount, GpuTexture atlas,
            uint clearRgba, GpuLayer[] layers, int layerCount)
        {
            DrawMesh(vertices, vertexCount, batches, batchCount, atlas, clearRgba, layers, layerCount, null);
        }

        internal void DrawMesh(GpuMeshFrame frame, GpuTexture atlas, uint clearRgba)
        {
            GpuTexture background = frame.Background == null ? null : frame.Background.Synchronize(this);
            DrawMesh(frame.Vertices, frame.VertexCount, frame.Batches, frame.BatchCount, atlas, clearRgba,
                frame.Layers, frame.LayerCount, background);
        }

        GpuTexture _drawAtlas, _drawBackground;
        void DrawMesh(GpuVertex[] vertices, int vertexCount, GpuBatch[] batches, int batchCount, GpuTexture atlas,
            uint clearRgba, GpuLayer[] layers, int layerCount, GpuTexture background)
        {
            CheckAvailable();
            if (vertices == null) throw new ArgumentNullException("vertices");
            if (batches == null) throw new ArgumentNullException("batches");
            if (vertexCount < 0 || vertexCount > vertices.Length) throw new ArgumentOutOfRangeException("vertexCount");
            if (batchCount < 0 || batchCount > batches.Length) throw new ArgumentOutOfRangeException("batchCount");
            if (layerCount < 0 || layerCount > (layers == null ? 0 : layers.Length)) throw new ArgumentOutOfRangeException("layerCount");
            if (atlas != null) ValidateTexture(atlas, "atlas");
            _drawAtlas = atlas;
            _drawBackground = background;

            bool hasTriangles = false;
            for (int i = 0; i < batchCount; i++)
            {
                GpuBatch batch = batches[i];
                if (batch.FirstVertex < 0 || batch.FirstVertex > vertexCount || batch.VertexCount < 0 ||
                    batch.VertexCount > vertexCount - batch.FirstVertex || batch.VertexCount % 3 != 0)
                    throw new ArgumentException("Each batch must reference a triangle-list range within the submitted vertices.", "batches");
                hasTriangles |= batch.VertexCount != 0;
            }

            var targetClip = new Native.Rectangle { Right = Width, Bottom = Height };
            bool hasPartialLayer = ValidateLayers(layers, layerCount, batchCount, targetClip);
            if (outstanding == frameQueries.Length) WaitForFrame();
            if (hasPartialLayer) InitializeLayerPipeline();
            if (hasTriangles || hasPartialLayer) InitializeMeshPipeline();
            if (hasTriangles)
            {
                EnsureVertexCapacity(ref meshBuffer, ref meshCapacity, Math.Max(InitialMeshCapacity, vertexCount), sizeof(GpuVertex), "mesh vertices");
                fixed (GpuVertex* source = vertices)
                    UploadVertexData(meshBuffer, source, meshCapacity * sizeof(GpuVertex), vertexCount * sizeof(GpuVertex));
                BindVertexBuffer(meshBuffer, (uint)sizeof(GpuVertex));
            }
            if (hasTriangles || hasPartialLayer)
            {
                BindMeshPipeline(true);
                BindAtlas(atlas);
            }

            ClearTarget(targetView, clearRgba);
            int nextBatch = 0;
            for (int i = 0; i < layerCount; i++)
            {
                GpuLayer layer = layers[i];
                DrawMeshBatches(batches, nextBatch, layer.FirstBatch, targetClip);
                nextBatch = layer.FirstBatch + layer.BatchCount;
                if (layer.BatchCount == 0 || layer.Opacity <= 0) continue;
                var clip = ClipTo(targetClip, layer.ClipLeft, layer.ClipTop, layer.ClipRight, layer.ClipBottom);
                if (IsEmpty(clip)) continue;
                if (layer.Opacity >= 1) DrawMeshBatches(batches, layer.FirstBatch, nextBatch, clip);
                else DrawMeshLayer(batches, layer, clip, clearRgba);
            }
            DrawMeshBatches(batches, nextBatch, batchCount, targetClip);
            SubmitFrame();
        }

        private static bool ValidateLayers(GpuLayer[] layers, int layerCount, int batchCount, Native.Rectangle targetClip)
        {
            int previousEnd = 0;
            bool hasPartialLayer = false;
            for (int i = 0; i < layerCount; i++)
            {
                GpuLayer layer = layers[i];
                if (layer.FirstBatch < previousEnd || layer.FirstBatch > batchCount || layer.BatchCount < 0 ||
                    layer.BatchCount > batchCount - layer.FirstBatch || !(layer.Opacity >= 0 && layer.Opacity <= 1))
                    throw new ArgumentException("Layers must cover ordered, non-overlapping batch ranges with opacity between zero and one.", "layers");
                previousEnd = layer.FirstBatch + layer.BatchCount;
                if (layer.BatchCount != 0 && layer.Opacity > 0 && layer.Opacity < 1 &&
                    !IsEmpty(ClipTo(targetClip, layer.ClipLeft, layer.ClipTop, layer.ClipRight, layer.ClipBottom))) hasPartialLayer = true;
            }
            return hasPartialLayer;
        }

        private static Native.Rectangle ClipTo(Native.Rectangle bounds, int left, int top, int right, int bottom)
        {
            return new Native.Rectangle
            {
                Left = Math.Max(bounds.Left, left), Top = Math.Max(bounds.Top, top),
                Right = Math.Min(bounds.Right, right), Bottom = Math.Min(bounds.Bottom, bottom)
            };
        }

        private static bool IsEmpty(Native.Rectangle clip)
        {
            return clip.Left >= clip.Right || clip.Top >= clip.Bottom;
        }

        private void DrawMeshBatches(GpuBatch[] batches, int first, int end, Native.Rectangle bounds)
        {
            for (int i = first; i < end; i++)
            {
                GpuBatch batch = batches[i];
                if (batch.VertexCount == 0) continue;
                if (batch.TextureSlot == 1 && _drawBackground == null) continue;
                BindAtlas(batch.TextureSlot == 1 ? _drawBackground : _drawAtlas);
                var clip = ClipTo(bounds, batch.ClipLeft, batch.ClipTop, batch.ClipRight, batch.ClipBottom);
                if (IsEmpty(clip)) continue;
                setScissorRects(context, 1, &clip);
                drawVertices(context, (uint)batch.VertexCount, (uint)batch.FirstVertex);
            }
        }

        private void DrawMeshLayer(GpuBatch[] batches, GpuLayer layer, Native.Rectangle clip, uint clearRgba)
        {
            BindRenderTarget(layerTargetView);
            ClearTarget(layerTargetView, clearRgba | 0xff000000u);
            DrawMeshBatches(batches, layer.FirstBatch, layer.FirstBatch + layer.BatchCount, clip);

            // Switch away from scratch RTV before sampling it. Atlas stays on t0 throughout.
            BindRenderTarget(targetView);
            IntPtr resource = layerResourceView;
            setPixelResources(context, 1, 1, &resource);
            setInputLayout(context, IntPtr.Zero);
            setVertexShader(context, layerVertexShader, IntPtr.Zero, 0);
            setPixelShader(context, layerPixelShader, IntPtr.Zero, 0);
            float* factor = stackalloc float[4];
            factor[0] = factor[1] = factor[2] = factor[3] = layer.Opacity;
            setBlendState(context, layerBlendState, factor, uint.MaxValue);
            setScissorRects(context, 1, &clip);
            drawVertices(context, 3, 0);

            resource = IntPtr.Zero;
            setPixelResources(context, 1, 1, &resource);
            setBlendState(context, blendState, null, uint.MaxValue);
            setInputLayout(context, meshInputLayout);
            setVertexShader(context, meshVertexShader, IntPtr.Zero, 0);
            setPixelShader(context, meshPixelShader, IntPtr.Zero, 0);
        }

        private void ClearTarget(IntPtr view, uint clearRgba)
        {
            float* color = stackalloc float[4];
            const float unit = 1f / 255;
            color[0] = (clearRgba & 0xff) * unit;
            color[1] = ((clearRgba >> 8) & 0xff) * unit;
            color[2] = ((clearRgba >> 16) & 0xff) * unit;
            color[3] = (clearRgba >> 24) * unit;
            clearRenderTargetView(context, view, color);
        }

        private void SubmitFrame()
        {
            if (backBuffer != IntPtr.Zero) copyResource(context, backBuffer, targetTexture);

            int queryIndex = (oldestQuery + outstanding) % frameQueries.Length;
            end(context, frameQueries[queryIndex]);
            outstanding++;
            SubmittedFrames++;
            if (swapChain != IntPtr.Zero)
            {
                uint flags = UseNonBlockingPresent ? Native.PresentDoNotWait : 0;
                LastPresentResult = present(swapChain, 0, flags);
                // The offscreen draw and its event remain valid when DXGI skips presentation.
                if (!LastPresentSkipped) Native.Check(LastPresentResult, "IDXGISwapChain.Present");
            }
            // Polling uses DONOTFLUSH, so explicitly submit even small/offscreen batches.
            flush(context);
        }

        public bool TryCompleteFrame(out long completionTimestamp)
        {
            CheckAvailable();
            completionTimestamp = 0;
            if (outstanding == 0 || !IsQueryComplete(frameQueries[oldestQuery])) return false;
            completionTimestamp = ConsumeCompletedFrame();
            return true;
        }

        public long WaitForFrame()
        {
            CheckAvailable();
            if (outstanding == 0) throw new InvalidOperationException("No submitted GPU frame is pending.");
            WaitForQuery(frameQueries[oldestQuery]);
            return ConsumeCompletedFrame();
        }

        public void Drain()
        {
            CheckAvailable();
            while (outstanding != 0) WaitForFrame();
        }

        private bool IsQueryComplete(IntPtr query)
        {
            int result = getData(context, query, IntPtr.Zero, 0, Native.GetDataDoNotFlush);
            Native.Check(result, "GetData(D3D11_QUERY_EVENT)");
            return result == 0;
        }

        private void WaitForQuery(IntPtr query)
        {
            long started = Stopwatch.GetTimestamp();
            long yieldAfter = Stopwatch.Frequency / 4000;
            long sleepAfter = Stopwatch.Frequency / 500;
            long timeout = Stopwatch.Frequency * CompletionTimeoutSeconds;
            while (!IsQueryComplete(query))
            {
                long elapsed = Stopwatch.GetTimestamp() - started;
                if (elapsed >= timeout)
                {
                    Native.Check(getDeviceRemovedReason(device), "GetDeviceRemovedReason");
                    throw new TimeoutException("D3D11 completion event did not signal in five seconds.");
                }
                if (elapsed >= sleepAfter) Thread.Sleep(1);
                else if (elapsed >= yieldAfter) Thread.Yield();
                else Thread.SpinWait(32);
            }
        }

        private long ConsumeCompletedFrame()
        {
            LastCompletionTimestamp = Stopwatch.GetTimestamp();
            oldestQuery = (oldestQuery + 1) % frameQueries.Length;
            outstanding--;
            CompletedFrames++;
            return LastCompletionTimestamp;
        }

        public byte[] ReadbackRgba()
        {
            Drain();
            if (CompletedFrames == 0) throw new InvalidOperationException("Draw a GPU frame before readback.");
            if (stagingTexture == IntPtr.Zero)
            {
                var desc = GetTextureDescription(Width, Height);
                desc.Usage = Native.UsageStaging;
                desc.CpuAccessFlags = Native.CpuAccessRead;
                Native.Check(Native.Bind<Native.CreateTexture2D>(device, 5)(device, ref desc, null, out stagingTexture), "CreateTexture2D(readback)");
            }
            copyResource(context, stagingTexture, targetTexture);
            end(context, frameQueries[0]);
            flush(context);
            WaitForQuery(frameQueries[0]);

            int rowBytes = Width * 4;
            byte[] pixels = new byte[rowBytes * Height];
            Native.MappedSubresource mapped;
            Native.Check(map(context, stagingTexture, 0, Native.MapRead, 0, out mapped), "Map(readback)");
            try
            {
                for (int row = 0; row < Height; row++)
                    Marshal.Copy((IntPtr)((byte*)mapped.Data + row * mapped.RowPitch), pixels, row * rowBytes, rowBytes);
            }
            finally
            {
                unmap(context, stagingTexture, 0);
            }
            return pixels;
        }

        private static byte[] CompileShader(string shaderSource, string sourceName, string entryPoint, string target)
        {
            byte[] source = Encoding.ASCII.GetBytes(shaderSource);
            IntPtr code = IntPtr.Zero;
            IntPtr errors = IntPtr.Zero;
            try
            {
                int result = Native.D3DCompile(source, (UIntPtr)(uint)source.Length, sourceName, IntPtr.Zero, IntPtr.Zero,
                    entryPoint, target, Native.CompileOptimizationLevel3, 0, out code, out errors);
                if (result < 0)
                {
                    string diagnostics = errors == IntPtr.Zero ? string.Empty : Marshal.PtrToStringAnsi(Native.Bind<Native.GetBlobPointer>(errors, 3)(errors));
                    Native.Check(result, "D3DCompile(" + target + ") " + diagnostics);
                }
                var buffer = Native.Bind<Native.GetBlobPointer>(code, 3)(code);
                int size = checked((int)Native.Bind<Native.GetBlobSize>(code, 4)(code).ToUInt64());
                var bytecode = new byte[size];
                Marshal.Copy(buffer, bytecode, 0, size);
                return bytecode;
            }
            finally
            {
                Native.Release(ref errors);
                Native.Release(ref code);
            }
        }

        private void CheckThread()
        {
            if (ownerThreadId != Thread.CurrentThread.ManagedThreadId)
                throw new InvalidOperationException("Use the GPU renderer on the thread that owns its D3D11 immediate context.");
        }

        private void CheckAvailable()
        {
            CheckThread();
            if (disposed) throw new ObjectDisposedException("GpuRenderer");
        }

        public void Dispose()
        {
            CheckThread();
            if (disposed) return;
            disposed = true;
            if (clearState != null) clearState(context);
            boundAtlas = null;
            foreach (var texture in textures) texture.ReleaseNative();
            textures.Clear();
            ReleaseLayerPipeline();
            ReleaseMeshPipeline();
            Native.Release(ref meshBuffer);
            for (int i = 0; i < frameQueries.Length; i++) Native.Release(ref frameQueries[i]);
            Native.Release(ref rasterizerState);
            Native.Release(ref blendState);
            Native.Release(ref instanceBuffer);
            Native.Release(ref transformBuffer);
            Native.Release(ref inputLayout);
            Native.Release(ref pixelShader);
            Native.Release(ref vertexShader);
            Native.Release(ref targetView);
            Native.Release(ref targetTexture);
            Native.Release(ref stagingTexture);
            Native.Release(ref backBuffer);
            Native.Release(ref swapChain);
            if (flush != null) flush(context);
            Native.Release(ref context);
            Native.Release(ref device);
        }
    }
}
