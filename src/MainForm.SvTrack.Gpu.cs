using System;
using System.Drawing;
using StutterPro.GpuPreview;

namespace StutterPro
{
    internal sealed partial class MainFormPatternPainter
    {
        const float GpuPatternTitlePixels = BeatmapPreview.PreviewTextPixels;
        int _trackHeaderRevision, _gpuHeaderRevision = -1;
        static readonly PointF[] GpuPatternCircle = BuildGpuPatternCircle();

        struct GpuHeaderButton
        {
            internal PatternHeaderHitTargetForTest Target;
            internal bool Log;
        }

        PatternTrack[] _gpuHeaderTracks;
        BeatmapDoc _gpuHeaderDoc;
        bool _gpuHeaderBaseReady;
        GpuHeaderButton[,] _gpuHeaderButtons;

        internal void PaintGpu(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text,
            PreviewPaintFrame frame, PreviewGeometrySnapshot geometry, PreviewGridSnapshot grid, PreviewLineSnapshot lines)
        {
            bool supported = PreparePatternPaint(frame, geometry, grid, lines);
            Rectangle view = geometry.PatternRect;
            if (view.Width <= 0 || view.Height <= 0) return;
            GpuPatternRect(viewport, mesh, view, _preview.BackgroundSurfaceColor(BeatmapPreview.PatternBgColor));
            if (!supported)
            {
                GpuPatternTitle(viewport, mesh, text, view, _unsupportedMessage, BeatmapPreview.PatternAccentColor, true);
                return;
            }

            PreviewGeometrySnapshot hitGeometry = geometry;
            geometry = BuildHeaderDragPaintGeometry(geometry, System.Diagnostics.Stopwatch.GetTimestamp());
            Rectangle outerClip = mesh.Clip;
            float edge = _preview.PreviewLayoutPixel(1f);
            GpuPatternBorder(viewport, mesh, view, edge, BeatmapPreview.PatternStageEdgeColor);
            int first = _headerDragActive ? 0 : FirstVisibleGpuPatternTrack(geometry, view);
            int end = first;
            while (end < geometry.Tracks.Length && (_headerDragActive || geometry.Tracks[end].Rect.Left - _offset < view.Right))
            {
                PatternTrack track = geometry.Tracks[end++];
                Rectangle painted = LayerDragTrackClip(geometry, track, view);
                if (painted.Width <= 0 || painted.Height <= 0) continue;
                Color fill = track.Visible ? BeatmapPreview.PatternStageColor : BeatmapPreview.PatternHiddenTrackColor;
                if (track.TrackId == _hoverId) fill = BeatmapPreview.PatternTrackHoverColor;
                GpuPatternRect(viewport, mesh, painted, _preview.BackgroundSurfaceColor(fill));
                if (_selectedTrackIds.Contains(track.TrackId)) GpuPatternBorder(viewport, mesh, painted, edge, BeatmapPreview.PatternBarSelectedColor);
            }

            int headerH = geometry.Tracks.Length > 0 ? geometry.Tracks[0].HeaderHeight : 0;
            int bottom = geometry.HScrollBarRect.IsEmpty ? view.Bottom : Math.Min(view.Bottom, geometry.HScrollBarRect.Top);
            Rectangle body = Rectangle.FromLTRB(view.Left, Math.Min(bottom, view.Top + headerH), view.Right, bottom);
            if (body.Width > 0 && body.Height > 0)
            {
                mesh.SetClip(Rectangle.Intersect(outerClip, GpuPatternClip(viewport, body)));
                try
                {
                    _preview.DrawGpuPatternBodyUnderlay(viewport, mesh, body);
                    DrawGpuPatternCurves(viewport, mesh, text, geometry, body, view);
                    DrawGpuPatternDraft(viewport, mesh, geometry, body);
                    _preview.DrawGpuSvRanges(viewport, mesh, OsuReverseBody(geometry), SvRangeTrack.Osu);
                    DrawGpuPatternRangeLabels(viewport, mesh, text, geometry, body, view);
                    DrawGpuBrush(viewport, mesh, body);
                }
                finally { mesh.SetClip(outerClip); }
            }

            // The rows are disjoint from the clipped body. Prepare them after the
            // curve pass so the first paused frame sees the current base-track scale.
            PrepareGpuPatternHeaderStates(hitGeometry);
            BeginHeaderPaint();
            for (int i = first; i < end; i++)
            {
                PatternTrack track = geometry.Tracks[i];
                if (!_headerDragActive) DrawGpuPatternHeader(viewport, mesh, text, track, view);
                else
                {
                    Rectangle clipped = LayerDragTrackClip(geometry, track, view);
                    if (clipped.Width <= 0 || clipped.Height <= 0) continue;
                    mesh.SetClip(Rectangle.Intersect(outerClip, GpuPatternClip(viewport, clipped)));
                    try { DrawGpuPatternHeader(viewport, mesh, text, track, view); }
                    finally { mesh.SetClip(outerClip); }
                }
            }
            if (_headerDragActive && !_headerDragInsertLine.IsEmpty)
                GpuPatternRect(viewport, mesh, Rectangle.Intersect(OffsetGpuPatternRect(_headerDragInsertLine), view),
                    BeatmapPreview.PatternAccentColor);
            if (HasTrackRangeScrollbars())
                DrawTrackRangeScrollbars(geometry, view, delegate(Rectangle bounds, Color color)
                {
                    GpuPatternRect(viewport, mesh, bounds, color);
                });
            DrawGpuPatternScrollbar(viewport, mesh, geometry);
            if (_headerDragActive)
                DrawLayerDeleteGradient(view, delegate(Rectangle bounds, Color color)
                {
                    GpuPatternRect(viewport, mesh, Rectangle.Intersect(bounds, view), color);
                });
        }

        internal void PaintGpuLayerDeleteBadge(GpuPreviewViewport viewport, GpuMeshFrame mesh)
        {
            if (!_headerDragActive) return;
            DrawLayerDeleteBadge(delegate(Rectangle bounds, Color color)
            {
                GpuPatternRect(viewport, mesh, bounds, color);
            });
        }

        int FirstVisibleGpuPatternTrack(PreviewGeometrySnapshot geometry, Rectangle view)
        {
            int lo = 0, hi = geometry.Tracks.Length, x = view.Left + _offset;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (geometry.Tracks[mid].Rect.Right <= x) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        void PrepareGpuPatternHeaderStates(PreviewGeometrySnapshot geometry)
        {
            BeatmapDoc doc = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            bool baseReady = _lastBaseScale != null;
            if (ReferenceEquals(_gpuHeaderTracks, geometry.Tracks) && ReferenceEquals(_gpuHeaderDoc, doc) &&
                _gpuHeaderBaseReady == baseReady && _gpuHeaderRevision == _trackHeaderRevision) return;
            _gpuHeaderTracks = geometry.Tracks;
            _gpuHeaderDoc = doc;
            _gpuHeaderBaseReady = baseReady;
            _gpuHeaderRevision = _trackHeaderRevision;
            int count = geometry.Tracks.Length;
            if (_gpuHeaderButtons == null || _gpuHeaderButtons.GetLength(0) != count)
                _gpuHeaderButtons = new GpuHeaderButton[count, 6];
            if (_lastHeaderUpper.Length != count) _lastHeaderUpper = new string[count];
            if (_lastHeaderLower.Length != count) _lastHeaderLower = new string[count];
            for (int i = 0; i < count; i++)
            {
                PatternTrack track = geometry.Tracks[i];
                _lastHeaderUpper[i] = track.Status ?? "";
                _lastHeaderLower[i] = track.FullTitle ?? "";
                CacheGpuHeaderButton(track, PatternHeaderButtonKind.Decrease, track.HeaderDecreaseRect);
                CacheGpuHeaderButton(track, PatternHeaderButtonKind.Drag, track.HeaderDragHandleRect);
                CacheGpuHeaderButton(track, PatternHeaderButtonKind.Increase, track.HeaderIncreaseRect);
                CacheGpuHeaderButton(track, PatternHeaderButtonKind.Visible, track.HeaderVisibleRect);
                CacheGpuHeaderButton(track, PatternHeaderButtonKind.Log, track.HeaderLogRect);
                CacheGpuHeaderButton(track, PatternHeaderButtonKind.NewLayer, track.HeaderNewLayerRect);
            }
        }

        void CacheGpuHeaderButton(PatternTrack track, PatternHeaderButtonKind kind, Rectangle rect)
        {
            var button = new GpuHeaderButton();
            if (rect.Width > 0)
            {
                button.Log = kind == PatternHeaderButtonKind.Log && IsHeaderLogarithmic(track);
                button.Target = new PatternHeaderHitTargetForTest { Kind = kind, Rect = rect,
                    Enabled = HeaderButtonEnabled(track, kind), Tooltip = HeaderTooltip(track, kind, button.Log) };
            }
            _gpuHeaderButtons[track.Index, (int)kind] = button;
        }

        void DrawGpuPatternHeader(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text, PatternTrack track, Rectangle view)
        {
            Rectangle row1 = OffsetGpuPatternRect(track.HeaderRow1Rect), row2 = OffsetGpuPatternRect(track.HeaderRow2Rect);
            Rectangle title = OffsetGpuPatternRect(track.HeaderTitleRect);
            bool selected = _selectedTrackIds.Contains(track.TrackId);
            Color rowFill = selected ? BeatmapPreview.PatternTrackSelectedColor :
                track.TrackId == _hoverId ? BeatmapPreview.PatternTrackHoverColor : BeatmapPreview.PatternStageColor;
            GpuPatternRect(viewport, mesh, row1, rowFill);
            GpuPatternRect(viewport, mesh, row2, rowFill);
            GpuPatternRect(viewport, mesh, title, BeatmapPreview.PatternBgColor);
            float edge = _preview.PreviewLayoutPixel(1f);
            GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(row1.Left, row1.Bottom - edge, row1.Right, row1.Bottom), BeatmapPreview.PatternStageEdgeColor);
            GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(row2.Left, row2.Bottom - edge, row2.Right, row2.Bottom), BeatmapPreview.PatternStageEdgeColor);
            for (int kind = 0; kind < 6; kind++)
            {
                GpuHeaderButton button = _gpuHeaderButtons[track.Index, kind];
                if (button.Target == null) continue;
                _headerHitTargets.Add(button.Target);
                DrawGpuPatternHeaderButton(viewport, mesh, track, button, view);
            }
            GpuPatternTitle(viewport, mesh, text, Rectangle.Intersect(title, view), track.FullTitle,
                BeatmapPreview.PatternTextColor, false);
            if (selected)
            {
                Rectangle previous = mesh.Clip;
                Rectangle header = Rectangle.FromLTRB(row1.Left, row1.Top, row1.Right, title.Bottom);
                mesh.SetClip(Rectangle.Intersect(previous, GpuPatternClip(viewport, header)));
                try { GpuPatternBorder(viewport, mesh, Rectangle.Intersect(OffsetGpuPatternRect(track.Rect), view), edge, BeatmapPreview.PatternBarSelectedColor); }
                finally { mesh.SetClip(previous); }
            }
        }

        void DrawGpuPatternHeaderButton(GpuPreviewViewport viewport, GpuMeshFrame mesh, PatternTrack track,
            GpuHeaderButton button, Rectangle view)
        {
            PatternHeaderHitTargetForTest target = button.Target;
            Rectangle rect = OffsetGpuPatternRect(target.Rect);
            rect.Offset(track.LayerDragShift, 0);
            Rectangle clipped = Rectangle.Intersect(rect, view);
            if (clipped.Width <= 0 || clipped.Height <= 0) return;
            if (target.Enabled && _hoverHeaderTrackId == (track.TrackId ?? "") && _hoverHeaderKind == target.Kind)
                GpuPatternRect(viewport, mesh, clipped, BeatmapPreview.PatternTrackHoverColor);
            Rectangle previous = mesh.Clip;
            mesh.SetClip(Rectangle.Intersect(previous, GpuPatternClip(viewport, clipped)));
            try { DrawGpuPatternIcon(viewport, mesh, rect, target.Kind, target.Enabled, track.Visible, button.Log, track.MixedVisibility); }
            finally { mesh.SetClip(previous); }
        }

        void DrawGpuPatternIcon(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle r,
            PatternHeaderButtonKind kind, bool enabled, bool visible, bool log, bool mixed)
        {
            Color ink = enabled ? (kind == PatternHeaderButtonKind.Log && log ? Ui.Accent : BeatmapPreview.PatternTextColor)
                : BeatmapPreview.PatternMutedTextColor;
            float x = r.Left + r.Width / 2f, y = r.Top + r.Height / 2f;
            float s = Math.Min(Math.Min(r.Width, r.Height) / 2f - _preview.PreviewLayoutPixel(1f), _preview.PreviewLayoutPixel(6f));
            if (s <= 0) return;
            float w = _preview.PreviewLayoutPixel(1.25f);
            switch (kind)
            {
                case PatternHeaderButtonKind.Decrease:
                case PatternHeaderButtonKind.Increase:
                    GpuPatternStroke(viewport, mesh, x - s, y, x + s, y, w, ink);
                    if (kind == PatternHeaderButtonKind.Increase) GpuPatternStroke(viewport, mesh, x, y - s, x, y + s, w, ink);
                    break;
                case PatternHeaderButtonKind.Drag:
                    PreviewControlGlyph.DrawGpu(viewport, mesh, r, PreviewControlGlyphKind.Drag, _preview.PreviewLayoutPixel(1f), ink);
                    break;
                case PatternHeaderButtonKind.Visible:
                    VisibilityGlyph.DrawGpu(viewport,mesh,VisibilityGlyph.Fit(r,_preview.PreviewLayoutPixel(20f)),mixed?VisibilityGlyphState.Mixed:visible?VisibilityGlyphState.Open:VisibilityGlyphState.Closed,ink);
                    break;
                case PatternHeaderButtonKind.Log:
                    PreviewControlGlyph.DrawGpu(viewport, mesh, r, log ? PreviewControlGlyphKind.Log : PreviewControlGlyphKind.Linear,
                        _preview.PreviewLayoutPixel(1f), ink);
                    break;
                default:
                    GpuPatternBorder(viewport, mesh, RectangleF.FromLTRB(x - s, y - s, x + s, y + s), w, ink);
                    GpuPatternStroke(viewport, mesh, x - s / 2, y, x + s / 2, y, w, ink);
                    GpuPatternStroke(viewport, mesh, x, y - s / 2, x, y + s / 2, w, ink);
                    break;
            }
        }

        static PointF[] BuildGpuPatternCircle()
        {
            var points = new PointF[17];
            for (int i = 0; i < points.Length - 1; i++)
            {
                double angle = i * Math.PI / 8;
                points[i] = new PointF((float)Math.Cos(angle), (float)Math.Sin(angle));
            }
            points[16] = points[0];
            return points;
        }

        static void DrawGpuPatternEllipse(GpuPreviewViewport viewport, GpuMeshFrame mesh, float x, float y,
            float rx, float ry, float width, Color ink, bool fill)
        {
            PointF center = viewport.ClientToRender(new PointF(x, y));
            for (int i = 0; i + 1 < GpuPatternCircle.Length; i++)
            {
                PointF a = GpuPatternCircle[i], b = GpuPatternCircle[i + 1];
                float ax = x + a.X * rx, ay = y + a.Y * ry, bx = x + b.X * rx, by = y + b.Y * ry;
                if (fill)
                {
                    PointF p = viewport.ClientToRender(new PointF(ax, ay)), q = viewport.ClientToRender(new PointF(bx, by));
                    mesh.AddTriangle(center.X, center.Y, p.X, p.Y, q.X, q.Y, GpuPatternInk(ink));
                }
                else GpuPatternStroke(viewport, mesh, ax, ay, bx, by, width, ink);
            }
        }

        void DrawGpuPatternDraft(GpuPreviewViewport viewport, GpuMeshFrame mesh, PreviewGeometrySnapshot geometry, Rectangle body)
        {
            if (_dragMembers != null)
            {
                foreach (Rectangle draft in MultiDraftRects(geometry, body)) DrawGpuPatternDraftRect(viewport, mesh, draft, false);
                return;
            }
            Rectangle rect;
            if (!TryGetDraftRect(geometry, body, out rect)) return;
            DrawGpuPatternDraftRect(viewport, mesh, rect, _creatingBatch || _dragBatch != null);
        }

        void DrawGpuPatternDraftRect(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle rect, bool batch)
        {
            Color ink = _draftInvalid ? BeatmapPreview.PatternBarMissingColor : batch ? BatchOutlineColor : BeatmapPreview.PatternBarSelectedColor;
            GpuPatternRect(viewport, mesh, rect, batch ? BatchFillColor : Color.FromArgb(90, ink));
            float w = _preview.PreviewLayoutPixel(2f);
            if (!_draftInvalid) { GpuPatternBorder(viewport, mesh, rect, w, ink); return; }
            float d = w * 3, period = w * 4;
            for (float x = rect.Left; x < rect.Right; x += period)
            {
                float right = Math.Min(x + d, rect.Right);
                GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(x, rect.Top, right, rect.Top + w), ink);
                GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(x, rect.Bottom - w, right, rect.Bottom), ink);
            }
            for (float y = rect.Top; y < rect.Bottom; y += period)
            {
                float bottom = Math.Min(y + d, rect.Bottom);
                GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(rect.Left, y, rect.Left + w, bottom), ink);
                GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(rect.Right - w, y, rect.Right, bottom), ink);
            }
        }

        void DrawGpuPatternScrollbar(GpuPreviewViewport viewport, GpuMeshFrame mesh, PreviewGeometrySnapshot geometry)
        {
            if (!geometry.PatternViewportOperable || geometry.PatternBoundaryReason != PatternBoundaryReason.None) return;
            Rectangle thumb = PatternThumb(geometry);
            if (thumb.Width <= 0 || thumb.Height <= 0) return;
            GpuPatternRect(viewport, mesh, geometry.HScrollBarRect, BeatmapPreview.PatternScrollTrackColor);
            GpuPatternRect(viewport, mesh, thumb, BeatmapPreview.PatternScrollThumbColor);
            GpuPatternBorder(viewport, mesh, thumb, _preview.PreviewLayoutPixel(1f), BeatmapPreview.PatternStageEdgeColor);
        }

        Rectangle OffsetGpuPatternRect(Rectangle rect) { rect.Offset(-_offset, 0); return rect; }

        static void GpuPatternTitle(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text,
            Rectangle area, string label, Color ink, bool centered)
        {
            if (area.Width <= 0 || area.Height <= 0 || string.IsNullOrEmpty(label)) return;
            RectangleF target = GpuPatternTarget(viewport, area);
            float line = GpuTextAtlas.PixelSize(GpuPatternTitlePixels, viewport.TargetHeight) * 1.25f;
            float x = target.Left;
            if (centered) x += Math.Max(0, (target.Width - text.MeasureText(label, GpuPatternTitlePixels).Width) / 2);
            Rectangle old = mesh.Clip;
            mesh.SetClip(Rectangle.Intersect(old, GpuPatternClip(viewport, area)));
            try { text.AddText(mesh, label, x, target.Top + (target.Height - line) / 2, GpuPatternTitlePixels, GpuPatternInk(ink), target.Right - x); }
            finally { mesh.SetClip(old); }
        }

        static Rectangle GpuPatternClip(GpuPreviewViewport viewport, Rectangle area)
        {
            RectangleF t = GpuPatternTarget(viewport, area);
            return Rectangle.FromLTRB((int)Math.Round(t.Left), (int)Math.Round(t.Top), (int)Math.Round(t.Right), (int)Math.Round(t.Bottom));
        }

        static RectangleF GpuPatternTarget(GpuPreviewViewport viewport, RectangleF area)
        {
            PointF a = viewport.ClientToRender(new PointF(area.Left, area.Top)), b = viewport.ClientToRender(new PointF(area.Right, area.Bottom));
            return RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y);
        }

        static void GpuPatternRect(GpuPreviewViewport viewport, GpuMeshFrame mesh, RectangleF area, Color ink)
        {
            RectangleF target = GpuPatternTarget(viewport, area);
            mesh.AddRect(target.Left, target.Top, target.Right, target.Bottom, GpuPatternInk(ink));
        }

        static void GpuPatternBorder(GpuPreviewViewport viewport, GpuMeshFrame mesh, RectangleF area, float w, Color ink)
        {
            if (area.Width <= 0 || area.Height <= 0) return;
            w = Math.Min(w, Math.Min(area.Width, area.Height) / 2);
            GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(area.Left, area.Top, area.Right, area.Top + w), ink);
            GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(area.Left, area.Bottom - w, area.Right, area.Bottom), ink);
            GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(area.Left, area.Top + w, area.Left + w, area.Bottom - w), ink);
            GpuPatternRect(viewport, mesh, RectangleF.FromLTRB(area.Right - w, area.Top + w, area.Right, area.Bottom - w), ink);
        }

        static void GpuPatternStroke(GpuPreviewViewport viewport, GpuMeshFrame mesh, float x0, float y0, float x1, float y1, float width, Color ink)
        {
            PointF a = viewport.ClientToRender(new PointF(x0, y0)), b = viewport.ClientToRender(new PointF(x1, y1));
            mesh.AddLine(a.X, a.Y, b.X, b.Y, width * viewport.TargetHeight / viewport.ClientSize.Height, GpuPatternInk(ink));
        }

        static uint GpuPatternInk(Color c) { return (uint)(c.R | c.G << 8 | c.B << 16 | c.A << 24); }
    }
}
