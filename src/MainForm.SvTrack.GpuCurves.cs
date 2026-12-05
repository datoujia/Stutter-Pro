using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    internal sealed partial class MainFormPatternPainter
    {
        const float GpuCurveLabelPixels = BeatmapPreview.PreviewTextPixels;
        static readonly uint GpuCurveGreen = GpuCurveRgba(BeatmapPreview.TempoGreenColor);
        static readonly uint GpuCurveFill = GpuCurveRgba(BeatmapPreview.WithLayerOpacity(BeatmapPreview.TempoGreenColor, 0.20));
        static readonly uint GpuCurveMutedFill = GpuCurveRgba(BeatmapPreview.WithLayerOpacity(BeatmapPreview.TempoGreenColor, 0.20 * 0.5));
        static readonly uint GpuCurveMutedGreen = GpuCurveRgba(BeatmapPreview.WithLayerOpacity(BeatmapPreview.TempoGreenColor, 0.5));
        static readonly uint GpuCurveSelected = GpuCurveRgba(BeatmapPreview.PatternBarSelectedColor);
        static readonly PointF[] GpuCurveCircle = BuildGpuCurveCircle();
        SvTrackScale[] _gpuCurveTrackScales = new SvTrackScale[0];
        GpuCurveRangeWords[] _gpuCurveRangeWords = new GpuCurveRangeWords[0];

        sealed class GpuCurveRangeWords
        {
            internal double Min, Max;
            internal Size MinSize, MaxSize;
            internal float FontPixels;
            internal readonly TrackRangeLabelLayout Layout = new TrackRangeLabelLayout();
        }

        struct GpuCurveMap
        {
            internal readonly float X, Y, Design, LabelHeight;
            readonly GpuPreviewViewport _viewport;

            internal GpuCurveMap(GpuPreviewViewport viewport)
            {
                _viewport = viewport;
                PointF scale = viewport.ClientToRender(new PointF(1, 1));
                X = scale.X;
                Y = scale.Y;
                Design = (float)viewport.LayoutScale;
                LabelHeight = GpuTextAtlas.PixelSize(GpuCurveLabelPixels, viewport.TargetHeight) * 1.25f;
            }

            internal float Width(float designPixels) { return Math.Max(1, designPixels * Design) / Y; }

            internal Rectangle Clip(Rectangle client)
            {
                // Same edge transform as the preview regions. Each shared boundary has one pixel edge.
                PointF a = _viewport.ClientToRender(new PointF(client.Left, client.Top));
                PointF b = _viewport.ClientToRender(new PointF(client.Right, client.Bottom));
                return Rectangle.FromLTRB((int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(b.X), (int)Math.Round(b.Y));
            }
        }

        void DrawGpuPatternCurves(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text,
            PreviewGeometrySnapshot geometry, Rectangle body, Rectangle view)
        {
            _lastBaseProjection = null;
            _lastBaseScale = null;
            _lastBaseOneX = -1;
            _lastBaseOneXVisible = false;
            body = Rectangle.Intersect(body, view);
            if (geometry == null || geometry.Tracks == null || body.Width <= 0 || body.Height <= 0)
            {
                _lastBaseCurveSegments.Clear();
                return;
            }

            int trackCount = geometry.Tracks.Length;
            if (_gpuCurveTrackScales.Length < trackCount)
                Array.Resize(ref _gpuCurveTrackScales, Math.Max(trackCount, _gpuCurveTrackScales.Length * 2));
            Array.Clear(_gpuCurveTrackScales, 0, trackCount);
            var map = new GpuCurveMap(viewport);
            Rectangle originalClip = mesh.Clip;
            try
            {
                if (!DrawGpuBaseCurve(mesh, map, geometry, body, originalClip)) _lastBaseCurveSegments.Clear();
                foreach (PatternTrack track in geometry.Tracks)
                {
                    if (track == null || !track.IsGroup) continue;
                    OsuSvProjection projection;
                    SvTrackScale scale;
                    if (!TryBuildGroupCurve(track, body, out projection, out scale)) continue;
                    _gpuCurveTrackScales[track.Index] = scale;
                    DrawGpuReadOnlyCurve(mesh, map, geometry, body, originalClip, track, projection, scale);
                }
                if (geometry.Bars == null) return;
                PreviewBarSnapshot pendingOutline = null;
                Rectangle batchBounds = Rectangle.Empty;
                Rectangle batchClip = Rectangle.Empty;
                Rectangle batchTrackClip = Rectangle.Empty;
                for (int i = 0; i < geometry.BarCount; i++)
                {
                    PreviewBarSnapshot bar = geometry.Bars[i];
                    if (bar == null) continue;
                    if (pendingOutline != null && bar.Kind != PreviewMappingBarKind.BatchMember)
                    {
                        DrawGpuBatchOutline(mesh, map, pendingOutline, batchBounds, batchClip, batchTrackClip, originalClip);
                        pendingOutline = null;
                    }
                    if (!bar.Visible || bar.TrackIndex < 0 || bar.TrackIndex >= trackCount) continue;
                    PatternTrack track = geometry.Tracks[bar.TrackIndex];
                    if (track == null || track.Kind != PatternTrackKind.Layer) continue;
                    if (_gpuCurveTrackScales[bar.TrackIndex] == null && bar.TrackScale != null)
                        _gpuCurveTrackScales[bar.TrackIndex] = bar.TrackScale;
                    if (bar.Rect.IsEmpty) continue;
                    Rectangle trackClip = LayerDragTrackClip(geometry, track, body);
                    if (trackClip.Width <= 0 || trackClip.Height <= 0) continue;
                    Rectangle rect = bar.Rect;
                    rect.Offset(track.LayerDragShift - _offset, 0);
                    Rectangle visible = Rectangle.Intersect(rect, trackClip);
                    if (visible.Width > 0 && visible.Height > 0)
                    {
                        if (bar.Kind == PreviewMappingBarKind.BatchOuter)
                        {
                            batchBounds = rect;
                            batchClip = Rectangle.Intersect(originalClip, map.Clip(visible));
                            batchTrackClip = trackClip;
                            mesh.SetClip(batchClip);
                            DrawGeneratedGpuFill(mesh, map, bar, rect, visible, bar.DrawOpacity * 0.20);
                            pendingOutline = track.LayerDragShift == 0 ? bar : bar.ShiftedForLayerDrag(track.LayerDragShift);
                            continue;
                        }
                        if (track.LayerDragShift != 0) bar = bar.ShiftedForLayerDrag(track.LayerDragShift);
                        DrawGpuCurveBar(mesh, text, map, bar, rect, visible, trackClip, originalClip);
                    }
                }
                if (pendingOutline != null) DrawGpuBatchOutline(mesh, map, pendingOutline, batchBounds, batchClip, batchTrackClip, originalClip);
            }
            finally { mesh.SetClip(originalClip); }
        }

        void DrawGpuBatchOutline(GpuMeshFrame mesh, GpuCurveMap map, PreviewBarSnapshot outer, Rectangle bounds,
            Rectangle clip, Rectangle trackClip, Rectangle originalClip)
        {
            bool selected = IsMappingMarked(outer);
            float width = map.Width(selected ? 2 : 1);
            uint ink = selected ? GpuCurveSelected : GpuCurveRgba(BatchOutlineInk(outer, false));
            mesh.SetClip(clip);
            float middleTop = Math.Min(bounds.Bottom, bounds.Top + width);
            float middleBottom = Math.Max(middleTop, bounds.Bottom - width);
            float leftEdge = Math.Min(bounds.Right, bounds.Left + width);
            float rightEdge = Math.Max(leftEdge, bounds.Right - width);
            if (!selected && outer.IsCompound && outer.State != PreviewBarSourceState.Invalid)
            {
                double opacity = outer.DrawOpacity;
                DrawGeneratedGpuEdge(mesh, map, outer, bounds, clip, bounds.Left, bounds.Top, bounds.Right, middleTop, opacity);
                DrawGeneratedGpuEdge(mesh, map, outer, bounds, clip, bounds.Left, middleBottom, bounds.Right, bounds.Bottom, opacity);
                DrawGeneratedGpuEdge(mesh, map, outer, bounds, clip, bounds.Left, middleTop, leftEdge, middleBottom, opacity);
                DrawGeneratedGpuEdge(mesh, map, outer, bounds, clip, rightEdge, middleTop, bounds.Right, middleBottom, opacity);
            }
            else
            {
                GpuCurveRect(mesh, map, bounds.Left, bounds.Top, bounds.Right, middleTop, ink);
                GpuCurveRect(mesh, map, bounds.Left, middleBottom, bounds.Right, bounds.Bottom, ink);
                GpuCurveRect(mesh, map, bounds.Left, middleTop, leftEdge, middleBottom, ink);
                GpuCurveRect(mesh, map, rightEdge, middleTop, bounds.Right, middleBottom, ink);
            }
            if (selected && ShowMappingHandles(outer))
            {
                mesh.SetClip(Rectangle.Intersect(originalClip, map.Clip(trackClip)));
                float radius = 5f * map.Design / map.Y;
                GpuCurveHandle(mesh, map, outer.HeadHandleRect, trackClip, radius);
                GpuCurveHandle(mesh, map, outer.TailHandleRect, trackClip, radius);
            }
        }

        void DrawGeneratedGpuEdge(GpuMeshFrame mesh, GpuCurveMap map, PreviewBarSnapshot bar, Rectangle bounds,
            Rectangle clip, float left, float top, float right, float bottom, double opacity)
        {
            var edge = Rectangle.FromLTRB((int)Math.Round(left * map.X), (int)Math.Round(top * map.Y),
                (int)Math.Round(right * map.X), (int)Math.Round(bottom * map.Y));
            mesh.SetClip(Rectangle.Intersect(clip, edge));
            DrawGeneratedGpuFill(mesh, map, bar, bounds, bounds, opacity);
        }

        void DrawGeneratedGpuFill(GpuMeshFrame mesh, GpuCurveMap map, PreviewBarSnapshot bar,
            Rectangle bounds, Rectangle visible, double opacity)
        {
            Color orange = BeatmapPreview.WithLayerOpacity(BatchOutlineColor, opacity);
            if (!bar.IsCompound || bar.State == PreviewBarSourceState.Invalid)
            {
                Color color = bar.IsCompound
                    ? BeatmapPreview.WithLayerOpacity(BeatmapPreview.PatternBarMissingColor, opacity) : orange;
                GpuCurveRect(mesh, map, visible.Left, visible.Top, visible.Right, visible.Bottom, GpuCurveRgba(color));
                return;
            }
            Color green = BeatmapPreview.WithLayerOpacity(BeatmapPreview.TempoGreenColor, opacity);
            uint a = GpuCurveRgba(orange), b = GpuCurveRgba(green), c = GpuCurveRgba(GradientCenter(orange, green));
            float l = bounds.Left * map.X, r = bounds.Right * map.X, t = bounds.Top * map.Y, d = bounds.Bottom * map.Y;
            float x = (l + r) * 0.5f, y = (t + d) * 0.5f;
            mesh.AddTriangle(l, t, a, r, t, b, x, y, c);
            mesh.AddTriangle(r, t, b, r, d, a, x, y, c);
            mesh.AddTriangle(r, d, a, l, d, b, x, y, c);
            mesh.AddTriangle(l, d, b, l, t, a, x, y, c);
        }

        bool DrawGpuBaseCurve(GpuMeshFrame mesh, GpuCurveMap map, PreviewGeometrySnapshot geometry, Rectangle body, Rectangle originalClip)
        {
            if (geometry.Tracks.Length == 0) return false;
            PatternTrack track = geometry.Tracks[0];
            if (track == null || !track.Visible || track.Kind != PatternTrackKind.OsuBase) return false;
            OsuSvProjection projection;
            SvTrackScale scale;
            if (!TryBuildBaseForGeometry(geometry, body, out projection, out scale)) return false;
            _lastBaseProjection = projection;
            _lastBaseScale = scale;
            return DrawGpuReadOnlyCurve(mesh, map, geometry, body, originalClip, track, projection, scale);
        }

        bool DrawGpuReadOnlyCurve(GpuMeshFrame mesh, GpuCurveMap map, PreviewGeometrySnapshot geometry, Rectangle body,
            Rectangle originalClip, PatternTrack track, OsuSvProjection projection, SvTrackScale scale)
        {
            Rectangle trackRect = GpuCurveTrackRect(track);
            Rectangle clip = LayerDragTrackClip(geometry, track, body);
            if (clip.Width < 2 || clip.Height <= 0) return false;
            bool baseTrack = track.Kind == PatternTrackKind.OsuBase;
            mesh.SetClip(Rectangle.Intersect(originalClip, map.Clip(clip)));
            int left = trackRect.Left + 1, right = Math.Max(left, trackRect.Right - 2);
            float stroke = map.Width(1.25f);
            int previousX = 0, used = 0;
            for (int i = 0; i < projection.Segments.Count; i++)
            {
                OsuSvCurveSegment seg = projection.Segments[i];
                if (seg == null) continue;
                int x = GpuCurveX(left, right, scale.MapNormalized(seg.Sv));
                int startY = (int)Math.Round(_preview.YOf(seg.StartMs));
                int endY = (int)Math.Round(_preview.YOf(seg.EndMs));
                // Both vertical legs meet the transition at this exact projected StartMs.
                if (used > 0) GpuCurveHorizontal(mesh, map, previousX, x, startY, stroke, GpuCurveGreen);
                GpuCurveVertical(mesh, map, x, endY, startY, stroke, GpuCurveGreen);
                if (baseTrack)
                {
                    if (used == _lastBaseCurveSegments.Count) _lastBaseCurveSegments.Add(new BaseCurveTestSegment());
                    BaseCurveTestSegment diagnostic = _lastBaseCurveSegments[used];
                    diagnostic.StartMs = seg.StartMs;
                    diagnostic.EndMs = seg.EndMs;
                    diagnostic.Sv = seg.Sv;
                    diagnostic.X = x;
                    diagnostic.YStart = startY;
                    diagnostic.YEnd = endY;
                    diagnostic.HorizontalY = startY;
                }
                used++;
                previousX = x;
            }
            if (baseTrack && used < _lastBaseCurveSegments.Count) _lastBaseCurveSegments.RemoveRange(used, _lastBaseCurveSegments.Count - used);
            double one = scale.MapNormalized(1.0);
            if (one >= 0 && one <= 1)
            {
                int x = GpuCurveX(left, right, one);
                if (baseTrack) { _lastBaseOneX = x; _lastBaseOneXVisible = true; }
                GpuCurveDash(mesh, map, true, x, clip.Top + 1, clip.Bottom - 1, clip, map.Width(1), GpuCurveGreen);
            }
            return true;
        }

        void DrawGpuCurveBar(GpuMeshFrame mesh, GpuTextAtlas text, GpuCurveMap map, PreviewBarSnapshot bar,
            Rectangle rect, Rectangle visible, Rectangle trackClip, Rectangle originalClip)
        {
            Rectangle outer = Rectangle.Intersect(originalClip, map.Clip(trackClip));
            Rectangle inner = Rectangle.Intersect(outer, map.Clip(visible));
            if (inner.Width <= 0 || inner.Height <= 0) return;
            mesh.SetClip(inner);
            bool selected = IsMappingMarked(bar);
            double opacity = bar.StyleOpacity;
            bool missing = bar.State == PreviewBarSourceState.Missing || bar.State == PreviewBarSourceState.Invalid
                || bar.State == PreviewBarSourceState.MapCycle;
            uint fill;
            if (missing) fill = GpuCurveRgba(BeatmapPreview.WithLayerOpacity(BeatmapPreview.PatternBarFillColor, opacity));
            else if (bar.GradientFallback) fill = GpuCurveRgba(BeatmapPreview.WithLayerOpacity(Color.Gold, 0.20 * opacity));
            else if (bar.Kind == PreviewMappingBarKind.BatchMember)
                fill = GpuCurveRgba(BeatmapPreview.WithLayerOpacity(MappingBarFillColor, opacity));
            else fill = opacity == 1.0 ? GpuCurveFill : GpuCurveMutedFill;
            GpuCurveRect(mesh, map, visible.Left, visible.Top, visible.Right, visible.Bottom, fill);
            float borderWidth = map.Width(selected ? 2f : 1f);
            Color border = missing ? BeatmapPreview.PatternBarMissingColor
                : bar.GradientFallback ? Color.Gold : BeatmapPreview.PatternBarBorderColor;
            GpuCurveBorder(mesh, map, visible, borderWidth, missing,
                GpuCurveRgba(BeatmapPreview.WithLayerOpacity(border, opacity)));
            DrawGpuBarSteps(mesh, map, bar, rect, visible, opacity);
            if (selected)
            {
                GpuCurveBorder(mesh, map, visible, borderWidth, false, GpuCurveSelected);
                if (ShowMappingHandles(bar))
                {
                    mesh.SetClip(outer);
                    float radius = 5f * map.Design / map.Y;
                    GpuCurveHandle(mesh, map, bar.HeadHandleRect, trackClip, radius);
                    GpuCurveHandle(mesh, map, bar.TailHandleRect, trackClip, radius);
                    mesh.SetClip(inner);
                }
            }
            if (!string.IsNullOrEmpty(bar.StatusText) && visible.Height * map.Y >= 10 * map.Design)
                GpuCurveBarLabel(mesh, text, map, visible, bar.StatusText, opacity);
        }

        void DrawGpuBarSteps(GpuMeshFrame mesh, GpuCurveMap map, PreviewBarSnapshot bar, Rectangle rect, Rectangle clip, double opacity)
        {
            if (bar.Curve == null || !(bar.CurveScaleMax > 0) || clip.Width < 2 || clip.Height < 2) return;
            IList<SvBarCurveSegment> segments = bar.Curve.Segments;
            if (segments == null || segments.Count == 0) return;
            int left = rect.Left, right = Math.Max(left, rect.Right - 1);
            float stroke = map.Width(1.25f);
            uint ink = bar.Kind == PreviewMappingBarKind.BatchMember
                ? GpuCurveRgba(BeatmapPreview.WithLayerOpacity(BeatmapPreview.TempoGreenColor, opacity))
                : (opacity == 1.0 ? GpuCurveGreen : GpuCurveMutedGreen);
            double from = _preview.TimeAtY(clip.Bottom + stroke), to = _preview.TimeAtY(clip.Top - stroke);
            int first = GpuCurveFirstVisible(segments, from);
            int previousX = first > 0 ? GpuCurveBarX(bar, left, right, segments[first - 1].Sv) : int.MinValue;
            for (int i = first; i < segments.Count; i++)
            {
                SvBarCurveSegment seg = segments[i];
                if (seg.StartMs > to) break;
                int x = GpuCurveBarX(bar, left, right, seg.Sv);
                float startY = (float)Math.Round(_preview.YOf(seg.StartMs));
                float endY = (float)Math.Round(_preview.YOf(seg.EndMs));
                if (previousX != int.MinValue) GpuCurveHorizontal(mesh, map, previousX, x, startY, stroke, ink);
                GpuCurveVertical(mesh, map, x, Math.Max(clip.Top - stroke, endY), Math.Min(clip.Bottom + stroke, startY), stroke, ink);
                previousX = x;
            }
            if (bar.Curve.AverageSv > 0)
            {
                int x = GpuCurveBarX(bar, left, right, bar.Curve.AverageSv);
                float top = (float)Math.Round(_preview.YOf(bar.Curve.EndMs));
                float bottom = (float)Math.Round(_preview.YOf(bar.Curve.StartMs));
                GpuCurveDash(mesh, map, true, x, top, bottom, clip, stroke, ink);
            }
        }

        static int GpuCurveFirstVisible(IList<SvBarCurveSegment> segments, double time)
        {
            int lo = 0, hi = segments.Count;
            while (lo < hi)
            {
                int middle = lo + (hi - lo) / 2;
                if (segments[middle].EndMs < time) lo = middle + 1;
                else hi = middle;
            }
            return lo;
        }

        static int GpuCurveBarX(PreviewBarSnapshot bar, int left, int right, double sv)
        {
            return GpuCurveX(left, right, bar.TrackScale == null ? sv / bar.CurveScaleMax : bar.TrackScale.MapNormalized(sv));
        }

        static int GpuCurveX(int left, int right, double normalized)
        {
            return left + (int)Math.Round((right - left) * Math.Max(0, Math.Min(1, normalized)));
        }

        Rectangle GpuCurveTrackRect(PatternTrack track)
        {
            Rectangle rect = track.Rect;
            rect.Offset(-_offset, 0);
            return rect;
        }

        void DrawGpuPatternRangeLabels(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text,
            PreviewGeometrySnapshot geometry, Rectangle body, Rectangle view)
        {
            _lastTrackRangeLabels.Clear();
            body = Rectangle.Intersect(body, view);
            if (geometry == null || geometry.Tracks == null || body.Width <= 0 || body.Height <= 0) return;
            int count = geometry.Tracks.Length;
            if (_gpuCurveRangeWords.Length < count)
                Array.Resize(ref _gpuCurveRangeWords, Math.Max(count, _gpuCurveRangeWords.Length * 2));

            var map = new GpuCurveMap(viewport);
            Rectangle originalClip = mesh.Clip;
            Font numberFont = _preview.PreviewNumberFont;
            int row = _preview.PreviewLayoutPixel(14);
            int inset = _preview.PreviewLayoutPixel(3);
            int gap = _preview.PreviewLayoutPixel(4);
            int rightTop = geometry.JudgeY - row - _preview.PreviewLayoutPixel(2);
            uint ink = GpuCurveRgba(BeatmapPreview.PatternMutedTextColor);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    PatternTrack track = geometry.Tracks[i];
                    if (track == null || !track.Visible) continue;
                    SvTrackScale scale = track.Kind == PatternTrackKind.OsuBase ? _lastBaseScale
                        : i < _gpuCurveTrackScales.Length ? _gpuCurveTrackScales[i] : null;
                    if (scale == null || !(scale.MaxSv > 0)) continue;
                    Rectangle rect = GpuCurveTrackRect(track);
                    Rectangle clip = LayerDragTrackClip(geometry, track, body);
                    if (clip.Width <= 0 || clip.Height <= 0) continue;
                    int left = rect.Left + inset;
                    int right = rect.Right - inset;
                    if (right <= left) continue;

                    GpuCurveRangeWords words = _gpuCurveRangeWords[i];
                    if (words == null) _gpuCurveRangeWords[i] = words = new GpuCurveRangeWords();
                    TrackRangeLabelLayout layout = words.Layout;
                    if (words.Min != scale.MinSv || words.Max != scale.MaxSv || layout.MaxText.Length == 0
                        || Math.Abs(words.FontPixels - numberFont.Size) > .001f)
                    {
                        words.Min = scale.MinSv;
                        words.Max = scale.MaxSv;
                        layout.MinText = scale.MinSv.ToString("0.00", CultureInfo.InvariantCulture);
                        layout.MaxText = scale.MaxSv.ToString("0.00", CultureInfo.InvariantCulture);
                        words.FontPixels = numberFont.Size;
                        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
                        words.MinSize = TextRenderer.MeasureText(layout.MinText, numberFont, Size.Empty, flags);
                        words.MaxSize = TextRenderer.MeasureText(layout.MaxText, numberFont, Size.Empty, flags);
                    }

                    int maxX = Math.Max(left, right - words.MaxSize.Width);
                    bool stacked = left + words.MinSize.Width + gap > maxX;
                    int leftTop = stacked ? rightTop - row : rightTop;
                    layout.TrackId = track.TrackId ?? "";
                    layout.Stacked = stacked;
                    layout.Valid = leftTop >= body.Top && rightTop + row <= body.Bottom;
                    layout.MinRect = new Rectangle(left, leftTop, words.MinSize.Width + 1, row);
                    layout.MaxRect = new Rectangle(maxX, rightTop, words.MaxSize.Width + 1, row);
                    _lastTrackRangeLabels.Add(layout);
                    if (!layout.Valid) continue;

                    mesh.SetClip(Rectangle.Intersect(originalClip, map.Clip(clip)));
                    float minY = leftTop * map.Y + (row * map.Y - map.LabelHeight) / 2;
                    float maxY = rightTop * map.Y + (row * map.Y - map.LabelHeight) / 2;
                    float maxTextX = layout.MaxRect.Right * map.X - text.MeasureText(layout.MaxText, GpuCurveLabelPixels, GpuTextStyle.Mono).Width;
                    text.AddText(mesh, layout.MinText, left * map.X, minY, GpuCurveLabelPixels, ink,
                        layout.MinRect.Width * map.X, GpuTextStyle.Mono);
                    text.AddText(mesh, layout.MaxText, maxTextX, maxY, GpuCurveLabelPixels, ink,
                        layout.MaxRect.Width * map.X, GpuTextStyle.Mono);
                }
            }
            finally { mesh.SetClip(originalClip); }
        }

        static Rectangle GpuCurveClientLabel(GpuCurveMap map, float left, float top, float right, float bottom)
        {
            return Rectangle.FromLTRB((int)Math.Floor(left / map.X), (int)Math.Floor(top / map.Y),
                (int)Math.Ceiling(right / map.X), (int)Math.Ceiling(bottom / map.Y));
        }

        static void GpuCurveBarLabel(GpuMeshFrame mesh, GpuTextAtlas text, GpuCurveMap map, Rectangle rect, string label, double opacity)
        {
            float width = rect.Width * map.X;
            float textWidth = text.MeasureText(label, GpuCurveLabelPixels).Width;
            float left = rect.Left * map.X + Math.Max(0, (width - textWidth) * 0.5f);
            float top = rect.Top * map.Y + (rect.Height * map.Y - map.LabelHeight) * 0.5f;
            uint ink = GpuCurveRgba(BeatmapPreview.WithLayerOpacity(BeatmapPreview.PatternBarTextColor, opacity));
            text.AddText(mesh, label, left, top, GpuCurveLabelPixels, ink, rect.Right * map.X - left);
        }

        static void GpuCurveRect(GpuMeshFrame mesh, GpuCurveMap map, float left, float top, float right, float bottom, uint ink)
        {
            mesh.AddRect(left * map.X, top * map.Y, right * map.X, bottom * map.Y, ink);
        }

        static void GpuCurveHorizontal(GpuMeshFrame mesh, GpuCurveMap map, float x0, float x1, float y, float width, uint ink)
        {
            float half = width * 0.5f;
            GpuCurveRect(mesh, map, Math.Min(x0, x1) - half, y - half, Math.Max(x0, x1) + half, y + half, ink);
        }

        static void GpuCurveVertical(GpuMeshFrame mesh, GpuCurveMap map, float x, float y0, float y1, float width, uint ink)
        {
            float half = width * 0.5f;
            GpuCurveRect(mesh, map, x - half, Math.Min(y0, y1) - half, x + half, Math.Max(y0, y1) + half, ink);
        }

        static void GpuCurveDash(GpuMeshFrame mesh, GpuCurveMap map, bool vertical, float axis, float start, float end,
            Rectangle clip, float width, uint ink)
        {
            float first = Math.Max(start, vertical ? clip.Top : clip.Left);
            float last = Math.Min(end, vertical ? clip.Bottom : clip.Right);
            if (!(last > first)) return;
            float period = 4 * width, length = 3 * width, half = 0.5f * width;
            // Start at the first visible dash, retaining the phase of the original curve.
            float dash = first - (float)(((double)first - start) % period);
            for (; dash < last; dash += period)
            {
                float a = Math.Max(first, dash), b = Math.Min(last, dash + length);
                if (vertical) GpuCurveRect(mesh, map, axis - half, a, axis + half, b, ink);
                else GpuCurveRect(mesh, map, a, axis - half, b, axis + half, ink);
            }
        }

        static void GpuCurveBorder(GpuMeshFrame mesh, GpuCurveMap map, Rectangle rect, float width, bool dashed, uint ink)
        {
            if (dashed)
            {
                GpuCurveDash(mesh, map, false, rect.Top, rect.Left, rect.Right, rect, width, ink);
                GpuCurveDash(mesh, map, false, rect.Bottom - 1, rect.Left, rect.Right, rect, width, ink);
                GpuCurveDash(mesh, map, true, rect.Left, rect.Top, rect.Bottom, rect, width, ink);
                GpuCurveDash(mesh, map, true, rect.Right - 1, rect.Top, rect.Bottom, rect, width, ink);
                return;
            }
            GpuCurveHorizontal(mesh, map, rect.Left, rect.Right - 1, rect.Top, width, ink);
            GpuCurveHorizontal(mesh, map, rect.Left, rect.Right - 1, rect.Bottom - 1, width, ink);
            GpuCurveVertical(mesh, map, rect.Left, rect.Top, rect.Bottom - 1, width, ink);
            GpuCurveVertical(mesh, map, rect.Right - 1, rect.Top, rect.Bottom - 1, width, ink);
        }

        void GpuCurveHandle(GpuMeshFrame mesh, GpuCurveMap map, Rectangle rect, Rectangle clip, float radius)
        {
            if (rect.IsEmpty) return;
            Point center = new Point(rect.Left + rect.Width / 2 - _offset, rect.Top + rect.Height / 2);
            if (!clip.Contains(center)) return;
            float x = center.X * map.X, y = center.Y * map.Y;
            float rx = radius * map.X, ry = radius * map.Y;
            for (int i = 0; i < GpuCurveCircle.Length - 1; i++)
            {
                PointF a = GpuCurveCircle[i], b = GpuCurveCircle[i + 1];
                mesh.AddTriangle(x, y, x + rx * a.X, y + ry * a.Y, x + rx * b.X, y + ry * b.Y, GpuCurveSelected);
            }
        }

        static PointF[] BuildGpuCurveCircle()
        {
            var points = new PointF[13];
            for (int i = 0; i < points.Length - 1; i++)
            {
                double angle = i * Math.PI / 6;
                points[i] = new PointF((float)Math.Cos(angle), (float)Math.Sin(angle));
            }
            points[points.Length - 1] = points[0];
            return points;
        }

        static uint GpuCurveRgba(Color c)
        {
            return (uint)(c.R | c.G << 8 | c.B << 16 | c.A << 24);
        }
    }
}
