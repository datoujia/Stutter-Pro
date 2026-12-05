using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;

namespace StutterPro.GpuPreview
{
    internal enum GpuTextStyle { Regular, Bold, Mono, MonoBold }

    // Single-line preview labels use cached Unicode text elements. GDI+ font fallback
    // is confined to a cold glyph; the draw path only emits textured quads.
    internal sealed class GpuTextAtlas : IDisposable
    {
        const int DefaultAtlasSize = 2048;
        const int MaximumFontPixels = 384;
        const int MaximumGlyphs = 8192;
        const int MaximumLabelElements = 256;
        const int MaximumUnicodeLabelUnits = 1024;
        const int MaximumCachedLabels = 512;
        const int MaximumCachedFonts = 32;
        const string Ellipsis = "\u2026";
        static readonly string[] Ascii = BuildAscii();

        struct FontKey : IEquatable<FontKey>
        {
            internal readonly int Pixels;
            internal readonly GpuTextStyle Style;
            internal FontKey(int pixels, GpuTextStyle style) { Pixels = pixels; Style = style; }
            public bool Equals(FontKey other) { return Pixels == other.Pixels && Style == other.Style; }
            public override bool Equals(object obj) { return obj is FontKey && Equals((FontKey)obj); }
            public override int GetHashCode() { return Pixels * 397 ^ (int)Style; }
        }

        struct GlyphKey : IEquatable<GlyphKey>
        {
            internal readonly FontKey Font;
            internal readonly string Element;
            internal readonly int Vector, Width, Height;
            internal GlyphKey(FontKey font, string element)
            { Font = font; Element = element; Vector = Width = Height = 0; }
            internal GlyphKey(int vector, int width, int height)
            { Font = default(FontKey); Element = null; Vector = vector + 1; Width = width; Height = height; }
            public bool Equals(GlyphKey other)
            { return Font.Equals(other.Font) && Element == other.Element && Vector == other.Vector && Width == other.Width && Height == other.Height; }
            public override bool Equals(object obj) { return obj is GlyphKey && Equals((GlyphKey)obj); }
            public override int GetHashCode()
            {
                if (Vector != 0) return ((Vector * 397) ^ Width) * 397 ^ Height;
                return Font.GetHashCode() * 397 ^ Element.GetHashCode();
            }
        }

        struct Glyph
        {
            internal Rectangle Ink;
            internal int OffsetX, OffsetY;
            internal float Advance;
            internal bool NoSpace;
        }

        sealed class UnicodeLabel
        {
            internal string[] Elements;
            internal bool Truncated;
        }

        readonly int _size;
        readonly Dictionary<FontKey, Font> _fonts = new Dictionary<FontKey, Font>();
        readonly Dictionary<GlyphKey, Glyph> _glyphs = new Dictionary<GlyphKey, Glyph>();
        readonly Dictionary<string, UnicodeLabel> _unicode = new Dictionary<string, UnicodeLabel>(StringComparer.Ordinal);
        readonly Glyph[] _label = new Glyph[MaximumLabelElements];
        Bitmap _measureBitmap;
        Graphics _measure;
        StringFormat _format;
        byte[] _pixels, _upload, _raster;
        GpuRenderer _textureOwner;
        GpuTexture _texture;
        Rectangle _dirty;
        int _renderHeight, _cursorX, _cursorY, _shelfHeight;
        bool _allowReset = true, _disposed;

        internal bool Overflowed { get; private set; }
        internal int Generation { get; private set; }
        internal int RasterizationCount { get; private set; }
        internal int TextureCreationCount { get; private set; }
        internal int TextureUpdateCount { get; private set; }

        internal GpuTextAtlas(int atlasSize = DefaultAtlasSize)
        {
            if (atlasSize < 32 || atlasSize > DefaultAtlasSize) throw new ArgumentOutOfRangeException("atlasSize");
            _size = atlasSize;
        }

        // Call once before emitting a frame. Resizing can reuse glyphs at an already
        // seen pixel size. A full atlas can recycle only between frames, while no
        // current frame references old UVs. One retry prevents perpetual churn when
        // a single frame itself exceeds capacity.
        internal void BeginFrame(int renderHeight)
        {
            CheckAvailable();
            if (renderHeight <= 0) throw new ArgumentOutOfRangeException("renderHeight");
            if (_renderHeight != renderHeight || !Overflowed) _allowReset = true;
            _renderHeight = renderHeight;
            if (Overflowed && _allowReset)
            {
                _allowReset = false;
                _glyphs.Clear();
                _cursorX = _cursorY = _shelfHeight = 0;
                if (_pixels != null)
                {
                    Array.Clear(_pixels, 0, _pixels.Length);
                    _dirty = new Rectangle(0, 0, _size, _size);
                }
                Generation++;
            }
            Overflowed = false;
        }

        internal static int PixelSize(float designPixels, int renderHeight)
        {
            if (float.IsNaN(designPixels) || float.IsInfinity(designPixels) || designPixels <= 0)
                throw new ArgumentOutOfRangeException("designPixels");
            if (renderHeight <= 0) throw new ArgumentOutOfRangeException("renderHeight");
            double pixels = Math.Round(designPixels * (double)renderHeight / 720, MidpointRounding.AwayFromZero);
            return (int)Math.Max(1, Math.Min(MaximumFontPixels, pixels));
        }

        internal SizeF MeasureText(string text, float designPixels, GpuTextStyle style = GpuTextStyle.Regular)
        {
            CheckAvailable();
            var font = new FontKey(PixelSize(designPixels, _renderHeight), style);
            float width;
            bool truncated;
            Resolve(text, font, float.PositiveInfinity, out width, out truncated);
            if (truncated) width += GetGlyph(font, Ellipsis).Advance;
            return new SizeF(width, font.Pixels * 1.25f);
        }

        // x/y are the top-left of the typographic line in render pixels. Return
        // the advance of what was drawn so a caller can place adjacent content.
        internal float AddText(GpuMeshFrame frame, string text, float x, float y, float designPixels, uint rgba,
            float maxWidth = float.PositiveInfinity, GpuTextStyle style = GpuTextStyle.Regular)
        {
            CheckAvailable();
            if (frame == null) throw new ArgumentNullException("frame");
            if (!(maxWidth > 0) || (rgba >> 24) == 0 || frame.Clip.IsEmpty) return 0;
            var font = new FontKey(PixelSize(designPixels, _renderHeight), style);
            float width;
            bool truncated;
            int count = Resolve(text, font, maxWidth, out width, out truncated);
            if (!truncated)
            {
                float position = x;
                for (int i = 0; i < count; i++) position = Emit(frame, _label[i], position, y, rgba);
                return width;
            }

            Glyph ending = GetGlyph(font, Ellipsis);
            float available = maxWidth - ending.Advance;
            if (available < 0) return 0;
            float used = 0;
            for (int i = 0; i < count && used + _label[i].Advance <= available; i++)
            {
                Emit(frame, _label[i], x + used, y, rgba);
                used += _label[i].Advance;
            }
            Emit(frame, ending, x + used, y, rgba);
            return used + ending.Advance;
        }

        // Small vector controls share the existing bounded coverage atlas. Tint,
        // hover and disabled colors do not rasterize a new image. A path is drawn
        // only on a cold size/variant, at final render resolution with alpha AA.
        internal void AddVectorGlyph(GpuMeshFrame frame, int variant, RectangleF bounds, uint rgba,
            Action<Graphics, RectangleF> draw)
        {
            CheckAvailable();
            if (frame == null) throw new ArgumentNullException("frame");
            if (draw == null) throw new ArgumentNullException("draw");
            if (bounds.Width <= 0 || bounds.Height <= 0 || (rgba >> 24) == 0 || frame.Clip.IsEmpty) return;
            int width = Math.Max(1, (int)Math.Round(bounds.Width, MidpointRounding.AwayFromZero));
            int height = Math.Max(1, (int)Math.Round(bounds.Height, MidpointRounding.AwayFromZero));
            if (width > MaximumFontPixels || height > MaximumFontPixels) return;
            var glyphKey = new GlyphKey(variant, width, height);
            Glyph glyph;
            if (!_glyphs.TryGetValue(glyphKey, out glyph))
            {
                if (_glyphs.Count >= MaximumGlyphs) { Overflowed = true; return; }
                glyph = RasterizeVector(width, height, draw);
                _glyphs[glyphKey] = glyph;
            }
            if (glyph.NoSpace) { Overflowed = true; return; }
            Emit(frame, glyph, bounds.Left, bounds.Top, rgba);
        }

        Glyph RasterizeVector(int width, int height, Action<Graphics, RectangleF> draw)
        {
            using (var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            {
                bitmap.SetResolution(96, 96);
                using (Graphics graphics = Graphics.FromImage(bitmap))
                    draw(graphics, new RectangleF(0, 0, width, height));
                RasterizationCount++;
                CopyRaster(bitmap, width, height);
            }
            var glyph = new Glyph { Advance = width };
            Rectangle ink = FindInk(width, height);
            if (ink.IsEmpty) return glyph;
            Rectangle destination;
            if (!TryPack(ink.Width + 2, ink.Height + 2, out destination))
            {
                glyph.NoSpace = true;
                return glyph;
            }
            CopyInk(ink, width, destination);
            glyph.Ink = new Rectangle(destination.X + 1, destination.Y + 1, ink.Width, ink.Height);
            glyph.OffsetX = ink.Left;
            glyph.OffsetY = ink.Top;
            return glyph;
        }

        int Resolve(string text, FontKey font, float limit, out float width, out bool truncated)
        {
            width = 0;
            truncated = false;
            if (string.IsNullOrEmpty(text)) return 0;
            int length = Math.Min(text.Length, MaximumLabelElements);
            bool ascii = true;
            for (int i = 0; i < length; i++)
            {
                if (text[i] == '\r' || text[i] == '\n') { length = i; break; }
                if (text[i] >= Ascii.Length) { ascii = false; break; }
            }
            UnicodeLabel unicode = ascii ? null : GetUnicodeLabel(text);
            if (!ascii) length = unicode.Elements.Length;
            for (int i = 0; i < length; i++)
            {
                Glyph glyph = GetGlyph(font, ascii ? Ascii[text[i]] : unicode.Elements[i]);
                if (width + glyph.Advance > limit) { truncated = true; return i; }
                _label[i] = glyph;
                width += glyph.Advance;
            }
            truncated = ascii
                ? length == MaximumLabelElements && length < text.Length && text[length] != '\r' && text[length] != '\n'
                : unicode.Truncated;
            return length;
        }

        UnicodeLabel GetUnicodeLabel(string text)
        {
            UnicodeLabel label;
            if (_unicode.TryGetValue(text, out label)) return label;
            int length = Math.Min(text.Length, MaximumUnicodeLabelUnits);
            for (int i = 0; i < length; i++)
                if (text[i] == '\r' || text[i] == '\n') { length = i; break; }
            bool clippedUnits = length == MaximumUnicodeLabelUnits && length < text.Length && text[length] != '\r' && text[length] != '\n';
            if (clippedUnits && char.IsHighSurrogate(text[length - 1])) length--;
            string line = length == text.Length ? text : text.Substring(0, length);
            int[] starts = StringInfo.ParseCombiningCharacters(line);
            int count = Math.Min(starts.Length, MaximumLabelElements);
            label = new UnicodeLabel { Elements = new string[count], Truncated = clippedUnits || starts.Length > count };
            for (int i = 0; i < count; i++)
            {
                int next = i + 1 < starts.Length ? starts[i + 1] : line.Length;
                int units = next - starts[i];
                char first = line[starts[i]];
                label.Elements[i] = units == 1 && first < Ascii.Length ? Ascii[first] : line.Substring(starts[i], units);
            }
            if (text.Length <= MaximumUnicodeLabelUnits)
            {
                if (_unicode.Count == MaximumCachedLabels) _unicode.Clear();
                _unicode.Add(text, label);
            }
            return label;
        }

        Glyph GetGlyph(FontKey font, string element)
        {
            var key = new GlyphKey(font, element);
            Glyph glyph;
            if (!_glyphs.TryGetValue(key, out glyph))
            {
                if (_glyphs.Count == MaximumGlyphs) glyph = new Glyph { Advance = font.Pixels, NoSpace = true };
                else
                {
                    glyph = Rasterize(key);
                    _glyphs.Add(key, glyph);
                }
            }
            if (glyph.NoSpace) Overflowed = true;
            return glyph;
        }

        Font GetFont(FontKey key)
        {
            Font font;
            if (_fonts.TryGetValue(key, out font)) return font;
            if (_fonts.Count == MaximumCachedFonts) DisposeFonts();
            string family = key.Style == GpuTextStyle.Mono || key.Style == GpuTextStyle.MonoBold ? "Consolas" : "Segoe UI";
            FontStyle style = key.Style == GpuTextStyle.Bold || key.Style == GpuTextStyle.MonoBold ? FontStyle.Bold : FontStyle.Regular;
            font = new Font(family, key.Pixels, style, GraphicsUnit.Pixel);
            _fonts.Add(key, font);
            return font;
        }

        void EnsureMeasure()
        {
            if (_measure != null) return;
            _measureBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
            _measureBitmap.SetResolution(96, 96);
            _measure = Graphics.FromImage(_measureBitmap);
            _measure.TextRenderingHint = TextRenderingHint.AntiAlias;
            _format = StringFormat.GenericTypographic;
            _format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        }

        Glyph Rasterize(GlyphKey key)
        {
            EnsureMeasure();
            Font font = GetFont(key.Font);
            string element = key.Element == "\t" ? "    " : key.Element;
            SizeF size = _measure.MeasureString(element, font, PointF.Empty, _format);
            var glyph = new Glyph { Advance = size.Width };
            if (element.Length == 1 && char.IsWhiteSpace(element[0]) || key.Element == "\t") return glyph;
            int pad = Math.Max(2, key.Font.Pixels / 4);
            // Keep a large combining sequence from growing a per-glyph scratch image
            // beyond the atlas. Unsupported/oversized glyphs consume only advance.
            int width = Math.Max(1, (int)Math.Ceiling(size.Width)) + 2 * pad;
            int height = Math.Max(1, (int)Math.Ceiling(size.Height)) + 2 * pad;
            if (width > DefaultAtlasSize || height > DefaultAtlasSize)
            {
                glyph.NoSpace = true;
                return glyph;
            }

            using (var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            {
                bitmap.SetResolution(96, 96);
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
                    graphics.DrawString(element, font, Brushes.White, new PointF(pad, pad), _format);
                }
                RasterizationCount++;
                CopyRaster(bitmap, width, height);
            }

            Rectangle ink = FindInk(width, height);
            if (ink.IsEmpty) return glyph;
            Rectangle destination;
            if (!TryPack(ink.Width + 2, ink.Height + 2, out destination))
            {
                glyph.NoSpace = true;
                return glyph;
            }
            CopyInk(ink, width, destination);
            glyph.Ink = new Rectangle(destination.X + 1, destination.Y + 1, ink.Width, ink.Height);
            glyph.OffsetX = ink.Left - pad;
            glyph.OffsetY = ink.Top - pad;
            return glyph;
        }

        void CopyRaster(Bitmap bitmap, int width, int height)
        {
            int rowBytes = width * 4;
            if (_raster == null || _raster.Length < rowBytes * height) _raster = new byte[rowBytes * height];
            BitmapData locked = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int row = 0; row < height; row++)
                    Marshal.Copy(IntPtr.Add(locked.Scan0, row * locked.Stride), _raster, row * rowBytes, rowBytes);
            }
            finally { bitmap.UnlockBits(locked); }
        }

        Rectangle FindInk(int width, int height)
        {
            int left = width, top = height, right = 0, bottom = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    if (_raster[(y * width + x) * 4 + 3] == 0) continue;
                    left = Math.Min(left, x); top = Math.Min(top, y);
                    right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
                }
            return right > left && bottom > top ? Rectangle.FromLTRB(left, top, right, bottom) : Rectangle.Empty;
        }

        bool TryPack(int width, int height, out Rectangle destination)
        {
            destination = Rectangle.Empty;
            if (width > _size || height > _size) return false;
            int x = _cursorX, y = _cursorY, shelf = _shelfHeight;
            if (x + width > _size) { x = 0; y += shelf; shelf = 0; }
            if (y + height > _size) return false;
            destination = new Rectangle(x, y, width, height);
            _cursorX = x + width;
            _cursorY = y;
            _shelfHeight = Math.Max(shelf, height);
            return true;
        }

        void CopyInk(Rectangle ink, int stridePixels, Rectangle destination)
        {
            if (_pixels == null) _pixels = new byte[_size * _size * 4];
            for (int y = 0; y < destination.Height; y++)
                for (int x = 0; x < destination.Width; x++)
                {
                    int to = ((destination.Y + y) * _size + destination.X + x) * 4;
                    _pixels[to] = _pixels[to + 1] = _pixels[to + 2] = 255;
                    // White, transparent gutters prevent dark or neighboring ink
                    // when sampling with the backend's linear clamp sampler.
                    if (x > 0 && x <= ink.Width && y > 0 && y <= ink.Height)
                        _pixels[to + 3] = _raster[((ink.Y + y - 1) * stridePixels + ink.X + x - 1) * 4 + 3];
                }
            _dirty = _dirty.IsEmpty ? destination : Rectangle.Union(_dirty, destination);
        }

        float Emit(GpuMeshFrame frame, Glyph glyph, float x, float y, uint rgba)
        {
            if (!glyph.Ink.IsEmpty)
            {
                float left = x + glyph.OffsetX, top = y + glyph.OffsetY;
                float scale = 1f / _size;
                frame.AddTexturedRect(left, top, left + glyph.Ink.Width, top + glyph.Ink.Height,
                    glyph.Ink.Left * scale, glyph.Ink.Top * scale, glyph.Ink.Right * scale, glyph.Ink.Bottom * scale, rgba);
            }
            return x + glyph.Advance;
        }

        // Once after building the frame, before submitting it to this renderer. One
        // texture per renderer, no upload when all glyphs were present. The CPU cache
        // survives window/renderer recreation and is reuploaded to the new device.
        internal GpuTexture Synchronize(GpuRenderer renderer)
        {
            CheckAvailable();
            if (renderer == null) throw new ArgumentNullException("renderer");
            if (_pixels == null) return null;
            if (!ReferenceEquals(renderer, _textureOwner)) ReleaseTexture();
            if (_texture == null)
            {
                _texture = renderer.CreateTextureRgba(_size, _size, _pixels);
                _textureOwner = renderer;
                TextureCreationCount++;
            }
            else if (!_dirty.IsEmpty)
            {
                int rowPitch = _dirty.Width * 4;
                if (_upload == null || _upload.Length < rowPitch * _dirty.Height) _upload = new byte[rowPitch * _dirty.Height];
                for (int row = 0; row < _dirty.Height; row++)
                    Buffer.BlockCopy(_pixels, ((_dirty.Y + row) * _size + _dirty.X) * 4, _upload, row * rowPitch, rowPitch);
                renderer.UpdateTextureRgba(_texture, _dirty.X, _dirty.Y, _dirty.Width, _dirty.Height, _upload, rowPitch);
                TextureUpdateCount++;
            }
            _dirty = Rectangle.Empty;
            return _texture;
        }

        internal void ReleaseTexture()
        {
            if (_texture != null) _texture.Dispose();
            _texture = null;
            _textureOwner = null;
        }

        void DisposeFonts()
        {
            foreach (Font font in _fonts.Values) font.Dispose();
            _fonts.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            ReleaseTexture();
            DisposeFonts();
            if (_format != null) _format.Dispose();
            if (_measure != null) _measure.Dispose();
            if (_measureBitmap != null) _measureBitmap.Dispose();
            _pixels = _upload = _raster = null;
            _glyphs.Clear();
            _unicode.Clear();
            _disposed = true;
        }

        void CheckAvailable()
        {
            if (_disposed) throw new ObjectDisposedException("GpuTextAtlas");
        }

        static string[] BuildAscii()
        {
            string[] result = new string[128];
            for (int i = 0; i < result.Length; i++) result[i] = ((char)i).ToString();
            return result;
        }
    }
}
