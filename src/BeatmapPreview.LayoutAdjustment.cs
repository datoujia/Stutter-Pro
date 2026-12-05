using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using StutterPro.GpuPreview;
using LayoutKeys = System.Windows.Forms.Keys;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        PreviewWidthSettings _widthSettings;
        PreviewWidthSettings WidthSettings { get { return _widthSettings ?? (_widthSettings = PreviewWidthSettings.Load()); } }
        string _layoutDocumentKey = "";
        bool _layoutAdjustmentActive, _layoutDragging, _layoutReleasing;
        PreviewWidthSettings _layoutBefore;
        string _layoutSelectedKey = "";
        int _layoutStartScreenX, _layoutStartWidth;
        LayoutBoundary _layoutTarget;
        int[] _layoutTrackStarts = new int[1];
        int _layoutWidthRevision;
        int _layoutTrackCacheWidth = -1, _layoutTrackCacheRevision = -1;
        string[] _layoutTrackCacheIds;
        ContextMenuStrip _layoutMenu;
        bool StageGeometryTooSmall { get { return _stage.Height < 8 || ClientSize.Height < 96; } }

        internal event EventHandler LayoutAdjustmentChanged;

        internal bool LayoutAdjustmentActive
        {
            get { return _layoutAdjustmentActive; }
            set
            {
                if (_layoutAdjustmentActive == value) return;
                CancelLayoutAdjustmentGesture();
                // Existing edit drafts finish through their own cancellation paths.
                if (value) { CancelSvRangeDrag(); EndNotePointer(true); ClearPatternTransient(); ResetDragStates(); }
                _layoutAdjustmentActive = value;
                _layoutSelectedKey = "";
                Cursor = Cursors.Default;
                Invalidate();
                if (LayoutAdjustmentChanged != null) LayoutAdjustmentChanged(this, EventArgs.Empty);
            }
        }
        internal string LayoutWidthsSaveError { get { return WidthSettings.LastError; } }
        internal void SetLayoutDocumentKey(string key)
        {
            key = key ?? "";
            if (_layoutDocumentKey == key) return;
            CancelLayoutAdjustmentGesture();
            _layoutDocumentKey = key;
            _layoutSelectedKey = "";
            RefreshLayoutWidths();
        }
        internal void CancelLayoutAdjustmentGesture()
        {
            bool ownedCapture = _layoutDragging;
            bool wasAdjusting = ownedCapture || _layoutBefore != null;
            if (_layoutBefore != null) { _widthSettings = _layoutBefore; _layoutBefore = null; RefreshLayoutWidths(); }
            _layoutDragging = false;
            _layoutTarget = null;
            if (ownedCapture && Capture && !_layoutReleasing)
            {
                _layoutReleasing = true;
                try { Capture = false; } finally { _layoutReleasing = false; }
            }
            if (wasAdjusting) UiActivity.Busy = false;
            Invalidate();
        }
        void RefreshLayoutWidths()
        {
            _layoutWidthRevision++;
            _patternGeometryRevision++;
            _patternForceDynamic = true;
            RecalcLayout();
            Invalidate();
        }
        int LayoutWidth(string type, int original, double minimum, double maximum)
        {
            double factor = WidthSettings.Get(PreviewWidthSettings.TypeKey(type));
            if (factor == 1) return original; // Preserve old default rounding, including W/2.
            return Math.Max(1, (int)Math.Round(Math.Max(PreviewLayoutPixel((float)minimum),
                Math.Min(PreviewLayoutPixel((float)maximum), original * factor))));
        }
        string LayoutTrackType(int index) { return index == 0 ? "osu" : "user"; }
        string LayoutTrackId(int index)
        {
            return _hostPatternTrackIds != null && index < _hostPatternTrackIds.Length
                ? _hostPatternTrackIds[index] ?? "" : (index == 0 ? "base" : "layer" + index.ToString(CultureInfo.InvariantCulture));
        }
        string LayoutTrackKey(int index)
        {
            if (_layoutDocumentKey.Length == 0) return PreviewWidthSettings.TypeKey(LayoutTrackType(index));
            return PreviewWidthSettings.TrackKey(_layoutDocumentKey, LayoutTrackType(index) + ":" + LayoutTrackId(index));
        }
        int LayoutTrackCount
        {
            get { return _hostPatternTrackIds != null ? _hostPatternTrackIds.Length : Math.Max(0, _patternTrackCountForTest < 0 ? 1 : _patternTrackCountForTest); }
        }
        void BuildLayoutTrackWidths(int originalWidth)
        {
            int count = LayoutTrackCount;
            if (_layoutTrackStarts.Length == count + 1 && _layoutTrackCacheWidth == originalWidth
                && _layoutTrackCacheRevision == _layoutWidthRevision && ReferenceEquals(_layoutTrackCacheIds, _hostPatternTrackIds)) return;
            _layoutTrackCacheWidth = originalWidth; _layoutTrackCacheRevision = _layoutWidthRevision; _layoutTrackCacheIds = _hostPatternTrackIds;
            if (_layoutTrackStarts.Length != count + 1) _layoutTrackStarts = new int[count + 1];
            _layoutTrackStarts[0] = 0;
            double sum = 0;
            for (int i = 0; i < count; i++)
            {
                double factor = WidthSettings.Get(PreviewWidthSettings.TypeKey(LayoutTrackType(i)));
                double individual;
                if (_layoutDocumentKey.Length > 0 && WidthSettings.Values.TryGetValue(LayoutTrackKey(i), out individual)) factor = individual;
                double width = factor == 1 ? originalWidth : Math.Max(PreviewLayoutPixel(48f), Math.Min(PreviewLayoutPixel(320f), originalWidth * factor));
                sum += Math.Max(1, width);
                _layoutTrackStarts[i + 1] = Math.Max(_layoutTrackStarts[i] + 1, (int)Math.Round(sum));
            }
        }
        int LayoutTrackStart(int index) { return index >= 0 && index < _layoutTrackStarts.Length ? _layoutTrackStarts[index] : 0; }
        int LayoutTrackWidth(int index)
        {
            return index >= 0 && index + 1 < _layoutTrackStarts.Length
                ? _layoutTrackStarts[index + 1] - _layoutTrackStarts[index] : Math.Max(1, _defaultLaneWidth);
        }

        sealed class LayoutBoundary
        {
            internal string Key, Type, Name;
            internal int X, Width, Original, Track = -1;
            internal Rectangle Clip;
        }
        void AddLayoutBoundary(List<LayoutBoundary> list, string type, string name, Rectangle bounds, int original)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            list.Add(new LayoutBoundary { Key = PreviewWidthSettings.TypeKey(type), Type = type, Name = name,
                X = bounds.Right, Width = bounds.Width, Original = Math.Max(1, original), Clip = bounds });
        }
        List<LayoutBoundary> LayoutBoundaries()
        {
            var list = new List<LayoutBoundary>();
            if (!_has) return list;
            int w = Math.Max(1, _defaultLaneWidth);
            if (_overviewVisible) AddLayoutBoundary(list, "overview", L.T("概览", "Overview"), _progress, Math.Max(1, PreviewLayoutPixel(48)));
            if (LeftSvDrawing)
            {
                AddLayoutBoundary(list, "bpm", "BPM", _redColumn, w);
                AddLayoutBoundary(list, "output", L.T("输出 SV", "Output SV"), _greenColumn, w);
            }
            if (_stage.Width > 0 && (_notesHeadsVisible || _averageSpeedVisible)) AddLayoutBoundary(list, "note", "Note", _stage, 4 * w);
            AddGapBoundary(list, "gapOverview", L.T("概览间距", "Overview gap"), _progress, _tempo.Width > 0 ? _tempo.Left : _stage.Left);
            AddGapBoundary(list, "gapFinal", L.T("最终效果间距", "Output gap"), _tempo, _stage.Width > 0 ? _stage.Left : _patternLayoutLeft);
            AddGapBoundary(list, "gapNote", L.T("Note 间距", "Note gap"), _stage, _patternLayoutLeft);
            if (RightSvDrawing && !_patternRect.IsEmpty)
            {
                var painter = _patternPainter as MainFormPatternPainter;
                int offset = painter == null ? 0 : painter.ScrollOffset;
                for (int i = 0; i < LayoutTrackCount; i++)
                {
                    string name = _hostPatternTrackTitles != null && i < _hostPatternTrackTitles.Length ? _hostPatternTrackTitles[i] : LayoutTrackId(i);
                    list.Add(new LayoutBoundary { Key = LayoutTrackKey(i), Type = LayoutTrackType(i), Name = name,
                        X = _patternRect.Left + LayoutTrackStart(i + 1) - offset, Width = LayoutTrackWidth(i),
                        Original = w, Track = i, Clip = _patternRect });
                }
            }
            return list;
        }
        void AddGapBoundary(List<LayoutBoundary> list, string type, string name, Rectangle before, int nextLeft)
        {
            if (before.Width <= 0 || nextLeft <= before.Right) return;
            int width = nextLeft - before.Right;
            list.Add(new LayoutBoundary { Key = PreviewWidthSettings.TypeKey(type), Type = type, Name = name,
                X = before.Right + width / 2, Width = width, Original = Math.Max(1, _defaultLaneWidth / 2),
                Clip = new Rectangle(before.Right, before.Top, width, before.Height) });
        }
        LayoutBoundary LayoutHit(Point point)
        {
            LayoutBoundary result = null; int nearest = int.MaxValue;
            foreach (LayoutBoundary boundary in LayoutBoundaries())
            {
                int radius = Math.Max(3, PreviewLayoutPixel(3));
                if (point.Y < boundary.Clip.Top || point.Y >= boundary.Clip.Bottom || boundary.X < boundary.Clip.Left || boundary.X > boundary.Clip.Right) continue;
                int distance = Math.Abs(point.X - boundary.X);
                if (distance <= radius && distance < nearest) { nearest = distance; result = boundary; }
            }
            return result;
        }
        bool LayoutPointerDown(MouseEventArgs e)
        {
            if (!_layoutAdjustmentActive) return false;
            if (_layoutDragging && e.Button == MouseButtons.Right) { CancelLayoutAdjustmentGesture(); return true; }
            LayoutBoundary hit = LayoutHit(e.Location);
            if (hit == null)
            {
                if (_axis.Contains(e.Location) && _layoutBefore != null) CommitLayoutAdjustment();
                return !_axis.Contains(e.Location); // Playback stays available; editing and zoom do not.
            }
            Focus();
            _layoutSelectedKey = hit.Key;
            if (e.Button == MouseButtons.Right) { ShowLayoutMenu(hit, e.Location); return true; }
            if (e.Button != MouseButtons.Left) return true;
            if (e.Clicks >= 2) { ResetLayoutBoundary(hit); return true; }
            if (_layoutBefore != null) CommitLayoutAdjustment();
            _layoutBefore = WidthSettings.Copy();
            _layoutTarget = hit;
            _layoutStartScreenX = PointToScreen(e.Location).X;
            _layoutStartWidth = hit.Width;
            _layoutDragging = true;
            UiActivity.Busy = true;
            Capture = true;
            Invalidate();
            return true;
        }
        bool LayoutPointerMove(MouseEventArgs e)
        {
            if (!_layoutAdjustmentActive) return false;
            if (_layoutDragging)
            {
                int factor = _layoutTarget.Type.StartsWith("gap", StringComparison.Ordinal) ? 2 : 1;
                SetLayoutBoundaryWidth(_layoutTarget, _layoutStartWidth + factor * (PointToScreen(e.Location).X - _layoutStartScreenX));
                Cursor = Cursors.SizeWE;
                return true;
            }
            if (_axis.Contains(e.Location)) return false;
            LayoutBoundary hit = LayoutHit(e.Location);
            string key = hit == null ? "" : hit.Key;
            if (_layoutSelectedKey != key && _layoutBefore == null) { _layoutSelectedKey = key; Invalidate(); }
            Cursor = hit == null ? Cursors.Default : Cursors.SizeWE;
            return true;
        }
        bool LayoutPointerUp(MouseEventArgs e)
        {
            if (!_layoutDragging) return false;
            if (e.Button == MouseButtons.Left)
            {
                int factor = _layoutTarget.Type.StartsWith("gap", StringComparison.Ordinal) ? 2 : 1;
                SetLayoutBoundaryWidth(_layoutTarget, _layoutStartWidth + factor * (PointToScreen(e.Location).X - _layoutStartScreenX));
                CommitLayoutAdjustment();
            }
            else CancelLayoutAdjustmentGesture();
            return true;
        }
        void SetLayoutBoundaryWidth(LayoutBoundary target, int width)
        {
            double minimum = target.Type.StartsWith("gap", StringComparison.Ordinal) ? 4 : target.Type == "overview" ? 16 : target.Type == "note" ? Math.Max(160, _keys * 12) : 48;
            double maximum = target.Type.StartsWith("gap", StringComparison.Ordinal) ? 160 : target.Type == "overview" ? 144 : target.Type == "note" ? 960 : 320;
            width = (int)Math.Round(Math.Max(PreviewLayoutPixel((float)minimum), Math.Min(PreviewLayoutPixel((float)maximum), width)));
            WidthSettings.Set(target.Key, width / (double)Math.Max(1, target.Original));
            RefreshLayoutWidths();
        }
        void CommitLayoutAdjustment()
        {
            _layoutBefore = null; _layoutDragging = false; _layoutTarget = null;
            _layoutReleasing = true;
            try { Capture = false; } finally { _layoutReleasing = false; }
            UiActivity.Busy = false;
            WidthSettings.Save();
            Invalidate();
        }
        void ResetLayoutBoundary(LayoutBoundary boundary)
        {
            CancelLayoutAdjustmentGesture(); WidthSettings.Values.Remove(boundary.Key);
            RefreshLayoutWidths(); WidthSettings.Save(); _layoutSelectedKey = boundary.Key;
        }
        internal void ResetLayoutWidths()
        {
            CancelLayoutAdjustmentGesture(); WidthSettings.Values.Clear(); RefreshLayoutWidths(); WidthSettings.Save();
        }
        void DisposeLayoutAdjustment()
        {
            CancelLayoutAdjustmentGesture();
            if (_layoutMenu != null) { _layoutMenu.Dispose(); _layoutMenu = null; }
        }
        void ShowLayoutMenu(LayoutBoundary target, Point location)
        {
            CancelLayoutAdjustmentGesture();
            if (_layoutMenu != null) _layoutMenu.Dispose();
            _layoutMenu = new ContextMenuStrip(); _layoutMenu.Font = Ui.UiFont;
            _layoutMenu.Items.Add(L.T("恢复此项默认", "Reset to default"), null, delegate { ResetLayoutBoundary(target); });
            if (target.Track >= 0)
            {
                _layoutMenu.Items.Add(L.T("设为同类轨默认宽度", "Set as default width for this track type"), null, delegate
                {
                    WidthSettings.Set(PreviewWidthSettings.TypeKey(target.Type), target.Width / (double)target.Original);
                    WidthSettings.Values.Remove(target.Key); RefreshLayoutWidths(); WidthSettings.Save();
                });
                _layoutMenu.Items.Add(L.T("恢复此类默认宽度", "Reset default width for this track type"), null, delegate
                {
                    WidthSettings.Values.Remove(PreviewWidthSettings.TypeKey(target.Type));
                    string prefix = PreviewWidthSettings.TrackKey(_layoutDocumentKey, target.Type + ":");
                    foreach (string key in new List<string>(WidthSettings.Values.Keys)) if (key.StartsWith(prefix, StringComparison.Ordinal)) WidthSettings.Values.Remove(key);
                    RefreshLayoutWidths(); WidthSettings.Save();
                });
            }
            _layoutMenu.Items.Add(L.T("恢复全部轨道与间距", "Reset all track widths and gaps"), null, delegate { ResetLayoutWidths(); });
            _layoutMenu.Show(this, location);
        }
        bool HandleLayoutAdjustmentKey(LayoutKeys keys)
        {
            if (!_layoutAdjustmentActive || !Focused) return false;
            LayoutKeys key = keys & LayoutKeys.KeyCode;
            if (key == LayoutKeys.Escape)
            {
                if (_layoutBefore != null) CancelLayoutAdjustmentGesture(); else LayoutAdjustmentActive = false;
                return true;
            }
            if (key == LayoutKeys.Enter) { if (_layoutBefore != null) CommitLayoutAdjustment(); return true; }
            List<LayoutBoundary> boundaries = LayoutBoundaries();
            if (boundaries.Count == 0) return false;
            int index = boundaries.FindIndex(delegate(LayoutBoundary b) { return b.Key == _layoutSelectedKey; });
            if (key == LayoutKeys.Tab || key == LayoutKeys.PageDown || key == LayoutKeys.PageUp)
            {
                if (_layoutBefore != null) CommitLayoutAdjustment();
                int direction = (keys & LayoutKeys.Shift) != 0 || key == LayoutKeys.PageUp ? -1 : 1;
                index = (index + direction + boundaries.Count) % boundaries.Count;
                _layoutSelectedKey = boundaries[index].Key;
                var painter = _patternPainter as MainFormPatternPainter;
                if (painter != null && boundaries[index].Track >= 0) painter.EnsureLayoutTrackVisible(boundaries[index].Track);
                Invalidate(); return true;
            }
            if (index < 0) index = 0;
            LayoutBoundary target = boundaries[index]; _layoutSelectedKey = target.Key;
            if (key == LayoutKeys.Home) { ResetLayoutBoundary(target); return true; }
            if (key == LayoutKeys.Left || key == LayoutKeys.Right)
            {
                if (_layoutBefore == null) _layoutBefore = WidthSettings.Copy();
                int delta = Math.Max(1, Ui.S((keys & LayoutKeys.Shift) != 0 ? 10 : 1));
                SetLayoutBoundaryWidth(target, target.Width + (key == LayoutKeys.Left ? -delta : delta));
                return true;
            }
            return false;
        }
        string LayoutBoundaryLabel(LayoutBoundary b)
        {
            string suffix = _layoutBefore == null ? L.T("  拖动 · 双击复位", "  Drag · Double-click to reset") : L.T("  Enter提交 · Esc取消", "  Enter to apply · Esc to cancel");
            if (WidthSettings.LastError.Length > 0) suffix += L.T("  保存失败", "  Save failed");
            return (b.Name ?? L.T("轨道", "Tracks")) + "  " + b.Width.ToString(CultureInfo.InvariantCulture) + " px" + suffix;
        }
        void DrawLayoutAdjustment(Graphics g)
        {
            if (!_layoutAdjustmentActive) return;
            foreach (LayoutBoundary b in LayoutBoundaries())
            {
                if (b.X < b.Clip.Left || b.X > b.Clip.Right || b.X < 0 || b.X >= Width) continue;
                bool selected = b.Key == _layoutSelectedKey;
                using (var pen = new Pen(Color.FromArgb(selected ? 240 : 110, 49, 221, 191), selected ? 2 : 1))
                    g.DrawLine(pen, b.X - 1, b.Clip.Top, b.X - 1, b.Clip.Bottom - 1);
                if (selected)
                {
                    var label = new Rectangle(Math.Max(0, Math.Min(Width - PreviewLayoutPixel(280), b.X - PreviewLayoutPixel(100))), Math.Max(0, b.Clip.Top - PreviewLayoutPixel(24)), Math.Min(Width, PreviewLayoutPixel(280)), PreviewLayoutPixel(24));
                    using (var brush = new SolidBrush(Color.FromArgb(235, 26, 44, 48))) g.FillRectangle(brush, label);
                    DrawPreviewText(g, LayoutBoundaryLabel(b), label, Color.FromArgb(117, 255, 224), false, StringAlignment.Near);
                }
            }
        }
        void DrawGpuLayoutAdjustment(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text)
        {
            if (!_layoutAdjustmentActive) return;
            foreach (LayoutBoundary b in LayoutBoundaries())
            {
                if (b.X < b.Clip.Left || b.X > b.Clip.Right || b.X < 0 || b.X >= Width) continue;
                bool selected = b.Key == _layoutSelectedKey;
                GpuChromeRect(viewport, mesh, new Rectangle(b.X - (selected ? 2 : 1), b.Clip.Top, selected ? 2 : 1, b.Clip.Height), Color.FromArgb(selected ? 240 : 110, 49, 221, 191));
                if (selected)
                {
                    var label = new Rectangle(Math.Max(0, Math.Min(Width - PreviewLayoutPixel(280), b.X - PreviewLayoutPixel(100))), Math.Max(0, b.Clip.Top - PreviewLayoutPixel(24)), Math.Min(Width, PreviewLayoutPixel(280)), PreviewLayoutPixel(24));
                    GpuChromeRect(viewport, mesh, label, Color.FromArgb(235, 26, 44, 48));
                    GpuChromeLabel(viewport, mesh, text, label, LayoutBoundaryLabel(b), PreviewTextPixels, Color.FromArgb(117, 255, 224), GpuTextStyle.Regular, false);
                }
            }
        }
    }
}
