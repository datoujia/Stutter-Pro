using System;
using System.Drawing;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        static readonly Color NoteSelectionColor = Color.FromArgb(125, 224, 255);
        static readonly Color NoteDraftColor = Color.FromArgb(100, 111, 230, 246);
        static readonly Color NoteBoxColor = Color.FromArgb(48, 91, 174, 250);
        readonly PointF[] _noteOverlayHeadScratch = new PointF[4], _noteOverlayTailScratch = new PointF[3];

        bool HasNoteOverlay { get { return _noteCapture || _noteSelection.Count > 0; } }

        void DrawNoteEditorOverlayGdi(Graphics g)
        {
            if (!HasNoteOverlay) return;
            using (var selection = new SolidBrush(NoteSelectionColor))
            using (var draft = new SolidBrush(NoteDraftColor))
            using (var box = new SolidBrush(NoteBoxColor))
            using (var pen = new Pen(NoteSelectionColor, Math.Max(1, PreviewLayoutPixel(1.5f))))
            {
                var state = g.Save();
                g.SetClip(NoteEditArea(), System.Drawing.Drawing2D.CombineMode.Intersect);
                DrawNoteEditorOverlay((rect, color) => g.FillRectangle(color == NoteSelectionColor ? selection : color == NoteDraftColor ? draft : box, rect),
                    (points, color, stroke) => { if (stroke) g.DrawPolygon(pen, points); else g.FillPolygon(color == NoteSelectionColor ? selection : draft, points); });
                g.Restore(state);
            }
        }

        void DrawNoteEditorOverlayGpu(GpuPreviewViewport viewport, GpuMeshFrame mesh)
        {
            if (!HasNoteOverlay) return;
            Rectangle previous = mesh.Clip;
            mesh.SetClip(Rectangle.Intersect(previous, GpuRegionRenderClip(viewport, NoteEditArea())));
            DrawNoteEditorOverlay((rect, color) => GpuNoteBox(viewport, mesh, rect.Left, rect.Top, rect.Right, rect.Bottom, PackGpuColor(color)),
                (points, color, stroke) => DrawGpuNoteOverlayPolygon(viewport, mesh, points, color, stroke));
            mesh.SetClip(previous);
        }

        void DrawGpuNoteOverlayPolygon(GpuPreviewViewport viewport, GpuMeshFrame mesh, PointF[] points, Color color, bool stroke)
        {
            uint ink = PackGpuColor(color);
            PointF first = viewport.ClientToRender(points[0]);
            PointF previous = first;
            for (int i = 1; i < points.Length; i++)
            {
                PointF next = viewport.ClientToRender(points[i]);
                if (stroke) mesh.AddLine(previous.X, previous.Y, next.X, next.Y, PreviewLayoutPixel(1.5f), ink);
                else if (i > 1) mesh.AddTriangle(first.X, first.Y, previous.X, previous.Y, next.X, next.Y, ink);
                previous = next;
            }
            if (stroke) mesh.AddLine(previous.X, previous.Y, first.X, first.Y, PreviewLayoutPixel(1.5f), ink);
        }

        void DrawNoteEditorOverlay(Action<RectangleF, Color> paint, Action<PointF[], Color, bool> polygon)
        {
            Rectangle area = NoteEditArea();
            if (area.IsEmpty) return;
            Action<RectangleF, Color> fill = (rect, color) =>
            {
                RectangleF clipped = RectangleF.Intersect(rect, area);
                if (clipped.Width > 0 && clipped.Height > 0) paint(clipped, color);
            };
            if (_noteCapture) UpdateNoteDraft();
            if (_noteGesture == NoteGesture.Box && _noteMoved)
            {
                RectangleF box = NoteBox();
                fill(box, NoteBoxColor);
                StrokeNoteOverlay(box, fill);
            }
            if (_noteGesture == NoteGesture.Create)
            {
                DrawNoteOverlayShape(ShapeOfNote(_noteAnchorLane, Math.Min(_noteAnchorStart, _noteEndpoint),
                    Math.Max(_noteAnchorStart, _noteEndpoint), true), true, false, RectangleF.Empty, fill, polygon);
                return;
            }
            if (_noteSelection.Count == 0) return;
            bool translate = _noteMoved && _noteGesture == NoteGesture.Move;
            bool resize = _noteMoved && (_noteGesture == NoteGesture.ResizeHead || _noteGesture == NoteGesture.ResizeTail);
            if (resize)
            {
                DrawNoteOverlayDraft(DraftForNote(_noteAnchorObject), fill, polygon);
                return;
            }
            if (_noteSelection.Count <= 64)
            {
                foreach (OsuHitObject note in _noteSelection) DrawSelectedNoteOverlay(note, translate, fill, polygon);
                return;
            }
            EnsureNoteEditIndex();
            double shift = translate ? _noteTimeDelta : 0;
            double from = TimeAtY(area.Bottom + NoteDrawHeight + SubdivisionLineWidthPx + 2) - shift;
            double to = TimeAtY(area.Top - 2) - shift;
            int budget = MaximumGpuFrameNotes;
            Action<OsuHitObject> draw = note =>
            {
                if (_noteSelection.Contains(note)) DrawSelectedNoteOverlay(note, translate, fill, polygon);
            };
            foreach (NoteLaneIndex lane in _noteLanes)
                budget = lane.Visit(from, to, budget, draw);
        }

        void DrawSelectedNoteOverlay(OsuHitObject note, bool translate, Action<RectangleF, Color> fill, Action<PointF[], Color, bool> polygon)
        {
            if (translate)
            {
                DrawNoteOverlayDraft(DraftForNote(note), fill, polygon);
                return;
            }
            NoteShape shape = ShapeOfNote(note.Column, note.Time, note.EndTime, false);
            RectangleF tailHandle = shape.Tail;
            float shortening = HoldShorteningPixels(NoteDrawHeight);
            if (shortening > 0 && note.IsLong)
            {
                float head = NoteBottomY(note.Time), tail = NoteBottomY(note.EndTime);
                if (ShortenVisualHold(head, shortening, ref tail))
                {
                    if (shape.Body.Width > 0)
                        shape.Body = new RectangleF(shape.Body.Left, tail, shape.Body.Width, Math.Max(1f, head - tail));
                    shape.Tail.Offset(0, shortening);
                }
                else
                {
                    shape.Body = RectangleF.Empty;
                    shape.Tail = RectangleF.Empty;
                }
            }
            DrawNoteOverlayShape(shape, false, _noteSelection.Count == 1 && note.IsLong, tailHandle, fill, polygon);
        }

        void DrawNoteOverlayDraft(NoteEditValue draft, Action<RectangleF, Color> fill, Action<PointF[], Color, bool> polygon)
        {
            if (draft.Lane < 0 || draft.Lane >= _keys || draft.Start < 0 || draft.End < 0) return;
            DrawNoteOverlayShape(ShapeOfNote(draft.Lane, Math.Min(draft.Start, draft.End), Math.Max(draft.Start, draft.End), true),
                true, false, RectangleF.Empty, fill, polygon);
        }

        void DrawNoteOverlayShape(NoteShape shape, bool draft, bool handles, RectangleF tailHandle,
            Action<RectangleF, Color> fill, Action<PointF[], Color, bool> polygon)
        {
            PointF[] head = null, tail = null;
            if (shape.Head.Width > 0)
            {
                head = _noteOverlayHeadScratch;
                WriteNoteHeadPolygon(head, shape.Head.Left, shape.Head.Bottom, shape.Head.Width, shape.Head.Height);
            }
            if (shape.Tail.Width > 0)
            {
                tail = _noteOverlayTailScratch;
                tail[0] = new PointF(shape.Tail.Left, shape.Tail.Bottom);
                tail[1] = new PointF(shape.Tail.Right, shape.Tail.Bottom);
                tail[2] = new PointF(shape.Tail.Left + shape.Tail.Width / 2, shape.Tail.Top);
            }
            if (draft)
            {
                fill(shape.Body, NoteDraftColor);
                if (head != null) polygon(head, NoteDraftColor, false);
                if (tail != null) polygon(tail, NoteDraftColor, false);
            }
            StrokeNoteOverlay(shape.Body, fill);
            if (head != null) polygon(head, NoteSelectionColor, true);
            if (tail != null) polygon(tail, NoteSelectionColor, true);
            if (handles || draft)
            {
                DrawNoteEndpointHandle(draft ? shape.Tail : tailHandle, fill);
                if (handles) DrawNoteEndpointHandle(shape.Head, fill);
            }
        }

        void DrawNoteEndpointHandle(RectangleF rect, Action<RectangleF, Color> fill)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return;
            float size = Math.Min(rect.Height, PreviewLayoutPixel(4));
            fill(new RectangleF(rect.Left + (rect.Width - size) / 2, rect.Bottom - size, size, size), NoteSelectionColor);
        }

        void StrokeNoteOverlay(RectangleF rect, Action<RectangleF, Color> fill)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return;
            float edge = Math.Min(Math.Min(rect.Width, rect.Height) / 2, Math.Max(1, PreviewLayoutPixel(1.5f)));
            fill(new RectangleF(rect.Left, rect.Top, rect.Width, edge), NoteSelectionColor);
            fill(new RectangleF(rect.Left, rect.Bottom - edge, rect.Width, edge), NoteSelectionColor);
            fill(new RectangleF(rect.Left, rect.Top + edge, edge, rect.Height - 2 * edge), NoteSelectionColor);
            fill(new RectangleF(rect.Right - edge, rect.Top + edge, edge, rect.Height - 2 * edge), NoteSelectionColor);
        }
    }
}
