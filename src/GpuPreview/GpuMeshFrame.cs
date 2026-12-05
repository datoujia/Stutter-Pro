using System;
using System.Drawing;

namespace StutterPro.GpuPreview
{
    // One triangle list in painter's order. Consecutive geometry with equal clips
    // shares a batch regardless of whether its triangles are solid or textured.
    internal sealed class GpuMeshFrame
    {
        internal const int MaximumVertices = 524286;
        internal const int MaximumBatches = 16384;
        const float Solid = -1f;
        GpuVertex[] _vertices = new GpuVertex[4096];
        GpuBatch[] _batches = new GpuBatch[32];
        GpuLayer[] _layers = new GpuLayer[4];
        Rectangle _target;
        Rectangle _layerClip, _clipBeforeLayer;
        int _layerFirstBatch;
        float _layerOpacity;
        bool _layerOpen, _forceBatch;
        int _textureSlot;
        internal GpuRasterImage Background { get; private set; }

        internal GpuVertex[] Vertices { get { return _vertices; } }
        internal GpuBatch[] Batches { get { return _batches; } }
        internal GpuLayer[] Layers { get { return _layers; } }
        internal int VertexCount { get; private set; }
        internal int BatchCount { get; private set; }
        internal int LayerCount { get; private set; }
        internal Rectangle Clip { get; private set; }
        internal bool Overflowed { get; private set; }

        internal void Begin(int width, int height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException("width");
            if (height <= 0) throw new ArgumentOutOfRangeException("height");
            _target = new Rectangle(0, 0, width, height);
            Clip = _target;
            VertexCount = 0;
            BatchCount = 0;
            LayerCount = 0;
            _layerOpen = _forceBatch = false;
            Overflowed = false;
            _textureSlot = 0;
            Background = null;
        }

        internal void AddBackground(GpuRasterImage image, float brightness)
        {
            if (image == null) return;
            Background = image;
            float imageRatio = image.Width / (float)image.Height, targetRatio = _target.Width / (float)_target.Height;
            float u0 = 0, u1 = 1, v0 = 0, v1 = 1;
            if (imageRatio > targetRatio) { float span = targetRatio / imageRatio; u0 = (1 - span) / 2; u1 = 1 - u0; }
            else { float span = imageRatio / targetRatio; v0 = (1 - span) / 2; v1 = 1 - v0; }
            uint level = (uint)Math.Round(Math.Max(0, Math.Min(1, brightness)) * 255);
            uint ink = 0xff000000u | level | (level << 8) | (level << 16);
            _textureSlot = 1; _forceBatch = true;
            AddTexturedRect(_target.Left, _target.Top, _target.Right, _target.Bottom, u0, v0, u1, v1, ink);
            _textureSlot = 0; _forceBatch = true;
        }

        internal void BeginLayer(Rectangle renderClip, float opacity)
        {
            if (_layerOpen) throw new InvalidOperationException("GPU layers cannot be nested.");
            if (!(opacity >= 0 && opacity <= 1)) throw new ArgumentOutOfRangeException("opacity");
            _clipBeforeLayer = Clip;
            _layerClip = Rectangle.Intersect(Clip, renderClip);
            if (_layerClip.Width <= 0 || _layerClip.Height <= 0) _layerClip = Rectangle.Empty;
            _layerFirstBatch = BatchCount;
            _layerOpacity = opacity;
            _layerOpen = true;
            _forceBatch = true;
            ResetClip();
        }

        internal void EndLayer()
        {
            if (!_layerOpen) throw new InvalidOperationException("No GPU layer is open.");
            _layerOpen = false;
            _forceBatch = true;
            Clip = _clipBeforeLayer;
            int count = BatchCount - _layerFirstBatch;
            if (count == 0) return;
            // Every stored layer owns at least one batch, so the batch limit also bounds this array.
            if (LayerCount == _layers.Length) Array.Resize(ref _layers, Math.Min(MaximumBatches, _layers.Length * 2));
            _layers[LayerCount++] = new GpuLayer
            {
                FirstBatch = _layerFirstBatch, BatchCount = count,
                ClipLeft = _layerClip.Left, ClipTop = _layerClip.Top,
                ClipRight = _layerClip.Right, ClipBottom = _layerClip.Bottom, Opacity = _layerOpacity
            };
        }

        internal void SetClip(int left, int top, int right, int bottom)
        {
            Rectangle bounds = _layerOpen ? _layerClip : _target;
            left = Math.Max(left, bounds.Left);
            top = Math.Max(top, bounds.Top);
            right = Math.Min(right, bounds.Right);
            bottom = Math.Min(bottom, bounds.Bottom);
            Clip = left < right && top < bottom ? Rectangle.FromLTRB(left, top, right, bottom) : Rectangle.Empty;
        }

        internal void SetClip(Rectangle clip) { SetClip(clip.Left, clip.Top, clip.Right, clip.Bottom); }
        internal void ResetClip() { Clip = _layerOpen ? _layerClip : _target; }

        internal bool AddRect(float left, float top, float right, float bottom, uint rgba)
        {
            if (!Intersects(left, top, right, bottom, rgba)) return true;
            left = Math.Max(left, Clip.Left);
            top = Math.Max(top, Clip.Top);
            right = Math.Min(right, Clip.Right);
            bottom = Math.Min(bottom, Clip.Bottom);
            return AddQuad(Vertex(left, top, rgba), Vertex(right, top, rgba),
                Vertex(left, bottom, rgba), Vertex(right, bottom, rgba));
        }

        internal bool AddLine(float x0, float y0, float x1, float y1, float thickness, uint rgba)
        {
            if (!Finite(thickness) || thickness <= 0 || !Finite(x0) || !Finite(y0) || !Finite(x1) || !Finite(y1)) return true;
            double dx = (double)x1 - x0, dy = (double)y1 - y0;
            double length = Math.Sqrt(dx * dx + dy * dy);
            float radius = thickness / 2;
            if (length == 0) return AddRect(x0 - radius, y0 - radius, x0 + radius, y0 + radius, rgba);
            float nx = (float)(-dy * radius / length), ny = (float)(dx * radius / length);
            if (!Intersects(Math.Min(x0, x1) - Math.Abs(nx), Math.Min(y0, y1) - Math.Abs(ny),
                Math.Max(x0, x1) + Math.Abs(nx), Math.Max(y0, y1) + Math.Abs(ny), rgba)) return true;
            return AddQuad(Vertex(x0 + nx, y0 + ny, rgba), Vertex(x1 + nx, y1 + ny, rgba),
                Vertex(x0 - nx, y0 - ny, rgba), Vertex(x1 - nx, y1 - ny, rgba));
        }

        internal bool AddTriangle(float ax, float ay, float bx, float by, float cx, float cy, uint rgba)
        {
            return AddTriangle(ax, ay, rgba, bx, by, rgba, cx, cy, rgba);
        }

        internal bool AddTriangle(float ax, float ay, uint a, float bx, float by, uint b, float cx, float cy, uint c)
        {
            if (!Intersects(Math.Min(ax, Math.Min(bx, cx)), Math.Min(ay, Math.Min(by, cy)),
                Math.Max(ax, Math.Max(bx, cx)), Math.Max(ay, Math.Max(by, cy)), a | b | c)) return true;
            double area = ((double)bx - ax) * ((double)cy - ay) - ((double)cx - ax) * ((double)by - ay);
            if (area == 0) return true;
            int at = Reserve(3);
            if (at < 0) return false;
            _vertices[at] = Vertex(ax, ay, a);
            _vertices[at + 1] = Vertex(bx, by, b);
            _vertices[at + 2] = Vertex(cx, cy, c);
            return true;
        }

        internal bool AddTexturedRect(float left, float top, float right, float bottom,
            float u0, float v0, float u1, float v1, uint rgba)
        {
            if (!Intersects(left, top, right, bottom, rgba) || !ValidUv(u0) || !ValidUv(u1) || !ValidUv(v0) || !ValidUv(v1))
                return true;
            // Adjust UVs for partial CPU clipping so glyph coverage stays anchored.
            float clippedLeft = Math.Max(left, Clip.Left), clippedRight = Math.Min(right, Clip.Right);
            float clippedTop = Math.Max(top, Clip.Top), clippedBottom = Math.Min(bottom, Clip.Bottom);
            float du = u1 - u0, dv = v1 - v0;
            float lu = u0 + du * ((clippedLeft - left) / (right - left));
            float ru = u0 + du * ((clippedRight - left) / (right - left));
            float tv = v0 + dv * ((clippedTop - top) / (bottom - top));
            float bv = v0 + dv * ((clippedBottom - top) / (bottom - top));
            return AddQuad(Vertex(clippedLeft, clippedTop, lu, tv, rgba), Vertex(clippedRight, clippedTop, ru, tv, rgba),
                Vertex(clippedLeft, clippedBottom, lu, bv, rgba), Vertex(clippedRight, clippedBottom, ru, bv, rgba));
        }

        bool Intersects(float left, float top, float right, float bottom, uint rgba)
        {
            return (rgba >> 24) != 0 && !Clip.IsEmpty && Finite(left) && Finite(top) && Finite(right) && Finite(bottom)
                && right > left && bottom > top && left < Clip.Right && right > Clip.Left && top < Clip.Bottom && bottom > Clip.Top;
        }

        static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        static bool ValidUv(float value) { return value >= 0 && value <= 1; }

        bool AddQuad(GpuVertex a, GpuVertex b, GpuVertex c, GpuVertex d)
        {
            int at = Reserve(6);
            if (at < 0) return false;
            _vertices[at] = a;
            _vertices[at + 1] = b;
            _vertices[at + 2] = c;
            _vertices[at + 3] = c;
            _vertices[at + 4] = b;
            _vertices[at + 5] = d;
            return true;
        }

        int Reserve(int count)
        {
            int at = VertexCount;
            int batch = BatchCount - 1;
            bool newBatch = _forceBatch || batch < 0 || _batches[batch].ClipLeft != Clip.Left || _batches[batch].ClipTop != Clip.Top
                || _batches[batch].ClipRight != Clip.Right || _batches[batch].ClipBottom != Clip.Bottom || _batches[batch].TextureSlot != _textureSlot;
            if (at + count > MaximumVertices || (newBatch && BatchCount == MaximumBatches))
            {
                Overflowed = true;
                return -1;
            }
            if (at + count > _vertices.Length)
                Array.Resize(ref _vertices, Math.Min(MaximumVertices, Math.Max(at + count, _vertices.Length * 2)));
            if (newBatch)
            {
                batch = BatchCount++;
                if (BatchCount > _batches.Length) Array.Resize(ref _batches, Math.Min(MaximumBatches, _batches.Length * 2));
                _batches[batch] = new GpuBatch { FirstVertex = at, ClipLeft = Clip.Left, ClipTop = Clip.Top,
                    ClipRight = Clip.Right, ClipBottom = Clip.Bottom, TextureSlot = _textureSlot };
                _forceBatch = false;
            }
            VertexCount += count;
            _batches[batch].VertexCount += count;
            return at;
        }

        static GpuVertex Vertex(float x, float y, uint rgba) { return Vertex(x, y, Solid, 0, rgba); }

        static GpuVertex Vertex(float x, float y, float u, float v, uint rgba)
        {
            return new GpuVertex { X = x, Y = y, U = u, V = v, Rgba = rgba };
        }
    }
}
