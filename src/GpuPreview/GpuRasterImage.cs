using System;

namespace StutterPro.GpuPreview
{
    internal sealed class GpuRasterImage : IDisposable
    {
        internal readonly int Width, Height;
        internal readonly byte[] Rgba;
        GpuTexture _texture;
        GpuRenderer _failedRenderer;
        internal int UploadCount { get; private set; }
        internal GpuRasterImage(int width, int height, byte[] rgba) { Width = width; Height = height; Rgba = rgba; }
        internal GpuTexture Synchronize(GpuRenderer renderer)
        {
            if (ReferenceEquals(renderer, _failedRenderer)) return null;
            if (_texture != null && ReferenceEquals(_texture.Owner, renderer)) return _texture;
            if (_texture != null) { _texture.Dispose(); _texture = null; }
            try { _texture = renderer.CreateTextureRgba(Width, Height, Rgba); _failedRenderer = null; UploadCount++; return _texture; }
            catch (Exception) { _failedRenderer = renderer; return null; }
        }
        public void Dispose()
        {
            if (_texture != null) { _texture.Dispose(); _texture = null; }
            _failedRenderer = null;
        }
    }
}
