using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace StutterPro.GpuPreview
{
    // Native ABI and COM slots follow the d3d11.h, d3dcommon.h, dxgi.h and dxgi1_2.h SDK headers.
    internal static unsafe class D3D11Native
    {
        internal const uint DriverTypeHardware = 1;
        internal const uint CreateDeviceSingleThreaded = 1;
        internal const uint FeatureLevel110 = 0xb000;
        internal const uint SdkVersion = 7;
        internal const uint FormatR32G32B32A32Float = 2;
        internal const uint FormatR8G8B8A8Unorm = 28;
        internal const uint BindVertexBuffer = 1;
        internal const uint BindConstantBuffer = 4;
        internal const uint BindShaderResource = 8;
        internal const uint BindRenderTarget = 0x20;
        internal const uint CpuAccessWrite = 0x10000;
        internal const uint CpuAccessRead = 0x20000;
        internal const uint UsageDefault = 0;
        internal const uint UsageImmutable = 1;
        internal const uint UsageDynamic = 2;
        internal const uint UsageStaging = 3;
        internal const uint MapRead = 1;
        internal const uint MapWriteDiscard = 4;
        internal const uint GetDataDoNotFlush = 1;
        internal const uint QueryEvent = 0;
        internal const uint TriangleList = 4;
        internal const uint TriangleStrip = 5;
        internal const uint PerVertexData = 0;
        internal const uint PerInstanceData = 1;
        internal const uint FilterMinMagMipLinear = 0x15;
        internal const uint TextureAddressClamp = 3;
        internal const uint ComparisonNever = 1;
        internal const uint FillSolid = 3;
        internal const uint CullNone = 1;
        internal const uint BlendOne = 2;
        internal const uint BlendSourceAlpha = 5;
        internal const uint BlendInverseSourceAlpha = 6;
        internal const uint BlendConstant = 14;
        internal const uint BlendInverseConstant = 15;
        internal const uint BlendAdd = 1;
        internal const byte ColorWriteAll = 0x0f;
        internal const uint DxgiSoftware = 2;
        internal const uint DxgiUsageRenderTarget = 0x20;
        internal const uint SwapEffectFlipDiscard = 4;
        internal const uint DxgiMakeWindowAssociationNoAltEnter = 2;
        internal const uint PresentDoNotWait = 0x08;
        internal const int DxgiStatusOccluded = 0x087a0001;
        internal const int DxgiErrorWasStillDrawing = unchecked((int)0x887a000a);
        internal const uint CompileOptimizationLevel3 = 1 << 15;

        internal static readonly Guid DxgiDeviceId = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        internal static readonly Guid DxgiAdapter1Id = new Guid("29038f61-3839-4626-91fd-086879011a05");
        internal static readonly Guid DxgiFactory2Id = new Guid("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
        internal static readonly Guid Texture2DId = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("d3d11.dll", ExactSpelling = true)]
        internal static extern int D3D11CreateDevice(IntPtr adapter, uint driverType, IntPtr software,
            uint flags, uint* featureLevels, uint featureLevelCount, uint sdkVersion,
            out IntPtr device, out uint actualFeatureLevel, out IntPtr immediateContext);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("d3dcompiler_47.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
        internal static extern int D3DCompile(byte[] source, UIntPtr sourceSize, string sourceName,
            IntPtr defines, IntPtr include, string entryPoint, string target, uint flags, uint effectFlags,
            out IntPtr code, out IntPtr errors);

        [StructLayout(LayoutKind.Sequential)]
        internal struct BufferDescription
        {
            internal uint ByteWidth, Usage, BindFlags, CpuAccessFlags, MiscFlags, StructureByteStride;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Texture2DDescription
        {
            internal uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality;
            internal uint Usage, BindFlags, CpuAccessFlags, MiscFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SubresourceData
        {
            internal void* Data;
            internal uint RowPitch, SlicePitch;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MappedSubresource
        {
            internal void* Data;
            internal uint RowPitch, DepthPitch;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct InputElement
        {
            internal IntPtr SemanticName;
            internal uint SemanticIndex, Format, InputSlot, AlignedByteOffset, InputSlotClass, InstanceDataStepRate;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RenderTargetBlendDescription
        {
            internal int BlendEnable;
            internal uint SourceBlend, DestinationBlend, BlendOperation;
            internal uint SourceAlphaBlend, DestinationAlphaBlend, AlphaBlendOperation;
            internal byte RenderTargetWriteMask;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BlendDescription
        {
            internal int AlphaToCoverageEnable, IndependentBlendEnable;
            internal RenderTargetBlendDescription Target0;
            // Seven trailing D3D11_RENDER_TARGET_BLEND_DESC records of 32 bytes each.
            internal fixed int OtherTargets[56];
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RasterizerDescription
        {
            internal uint FillMode, CullMode;
            internal int FrontCounterClockwise, DepthBias;
            internal float DepthBiasClamp, SlopeScaledDepthBias;
            internal int DepthClipEnable, ScissorEnable, MultisampleEnable, AntialiasedLineEnable;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Viewport
        {
            internal float TopLeftX, TopLeftY, Width, Height, MinDepth, MaxDepth;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rectangle
        {
            internal int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Box
        {
            internal uint Left, Top, Front, Right, Bottom, Back;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SamplerDescription
        {
            internal uint Filter, AddressU, AddressV, AddressW;
            internal float MipLodBias;
            internal uint MaxAnisotropy, ComparisonFunction;
            internal fixed float BorderColor[4];
            internal float MinLod, MaxLod;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct QueryDescription
        {
            internal uint Query, MiscFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct AdapterDescription1
        {
            internal fixed ushort Description[128];
            internal uint VendorId, DeviceId, SubSystemId, Revision;
            internal UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
            internal uint AdapterLuidLow;
            internal int AdapterLuidHigh;
            internal uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SwapChainDescription1
        {
            internal uint Width, Height, Format;
            internal int Stereo;
            internal uint SampleCount, SampleQuality, BufferUsage, BufferCount, Scaling, SwapEffect, AlphaMode, Flags;
        }

        internal static void Check(int hr, string operation)
        {
            if (hr < 0)
                throw new COMException(operation + " failed (HRESULT 0x" + hr.ToString("X8", CultureInfo.InvariantCulture) + ").", hr);
        }

        internal static T Bind<T>(IntPtr instance, int slot) where T : class
        {
            var function = (*(IntPtr**)instance)[slot];
            return (T)(object)Marshal.GetDelegateForFunctionPointer(function, typeof(T));
        }

        internal static IntPtr QueryInterface(IntPtr instance, Guid iid, string name)
        {
            IntPtr value;
            Check(Marshal.QueryInterface(instance, ref iid, out value), "QueryInterface(" + name + ")");
            return value;
        }

        internal static void Release(ref IntPtr value)
        {
            if (value == IntPtr.Zero) return;
            Marshal.Release(value);
            value = IntPtr.Zero;
        }

        internal delegate int GetInterface(IntPtr self, out IntPtr value);
        internal delegate int GetParent(IntPtr self, ref Guid iid, out IntPtr value);
        internal delegate int GetAdapterDescription(IntPtr self, out AdapterDescription1 value);
        internal delegate int CheckInterfaceSupport(IntPtr self, ref Guid iid, out ulong version);
        internal delegate int MakeWindowAssociation(IntPtr self, IntPtr hwnd, uint flags);
        internal delegate int CreateSwapChainForHwnd(IntPtr self, IntPtr device, IntPtr hwnd, ref SwapChainDescription1 desc,
            IntPtr fullscreenDesc, IntPtr restrictToOutput, out IntPtr swapChain);
        internal delegate int GetSwapChainBuffer(IntPtr self, uint index, ref Guid iid, out IntPtr buffer);
        internal delegate int Present(IntPtr self, uint syncInterval, uint flags);

        internal delegate IntPtr GetBlobPointer(IntPtr self);
        internal delegate UIntPtr GetBlobSize(IntPtr self);
        internal delegate int CreateBuffer(IntPtr self, ref BufferDescription description, SubresourceData* initialData, out IntPtr buffer);
        internal delegate int CreateTexture2D(IntPtr self, ref Texture2DDescription description, SubresourceData* initialData, out IntPtr texture);
        internal delegate int CreateResourceView(IntPtr self, IntPtr resource, IntPtr description, out IntPtr view);
        internal delegate int CreateInputLayout(IntPtr self, InputElement* elements, uint elementCount, void* bytecode, UIntPtr length, out IntPtr layout);
        internal delegate int CreateShader(IntPtr self, void* bytecode, UIntPtr length, IntPtr linkage, out IntPtr shader);
        internal delegate int CreateBlendState(IntPtr self, ref BlendDescription description, out IntPtr state);
        internal delegate int CreateRasterizerState(IntPtr self, ref RasterizerDescription description, out IntPtr state);
        internal delegate int CreateSamplerState(IntPtr self, ref SamplerDescription description, out IntPtr state);
        internal delegate int CreateQuery(IntPtr self, ref QueryDescription description, out IntPtr query);
        internal delegate int GetDeviceRemovedReason(IntPtr self);

        internal delegate void SetObjects(IntPtr self, uint startSlot, uint count, IntPtr* objects);
        internal delegate void SetShader(IntPtr self, IntPtr shader, IntPtr classInstances, uint classInstanceCount);
        internal delegate int Map(IntPtr self, IntPtr resource, uint subresource, uint mapType, uint flags, out MappedSubresource mapped);
        internal delegate void Unmap(IntPtr self, IntPtr resource, uint subresource);
        internal delegate void SetInputLayout(IntPtr self, IntPtr layout);
        internal delegate void SetVertexBuffers(IntPtr self, uint startSlot, uint count, IntPtr* buffers, uint* strides, uint* offsets);
        internal delegate void DrawInstanced(IntPtr self, uint vertexCount, uint instanceCount, uint startVertex, uint startInstance);
        internal delegate void DrawVertices(IntPtr self, uint vertexCount, uint startVertex);
        internal delegate void SetPrimitiveTopology(IntPtr self, uint topology);
        internal delegate void End(IntPtr self, IntPtr query);
        internal delegate int GetData(IntPtr self, IntPtr query, IntPtr data, uint size, uint flags);
        internal delegate void SetRenderTargets(IntPtr self, uint count, IntPtr* views, IntPtr depthStencil);
        internal delegate void SetBlendState(IntPtr self, IntPtr state, float* blendFactor, uint sampleMask);
        internal delegate void SetRasterizerState(IntPtr self, IntPtr state);
        internal delegate void SetViewports(IntPtr self, uint count, Viewport* viewports);
        internal delegate void SetScissorRects(IntPtr self, uint count, Rectangle* rects);
        internal delegate void CopyResource(IntPtr self, IntPtr destination, IntPtr source);
        internal delegate void UpdateSubresource(IntPtr self, IntPtr resource, uint subresource, Box* region,
            void* source, uint rowPitch, uint depthPitch);
        internal delegate void ClearRenderTargetView(IntPtr self, IntPtr view, float* rgba);
        internal delegate void ContextCommand(IntPtr self);
    }
}
