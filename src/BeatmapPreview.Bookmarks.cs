using System;
using System.Drawing;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        static readonly Color BookmarkColor = Color.FromArgb(48, 227, 255);
        static readonly double[] NoBookmarks = new double[0];
        readonly Rectangle[] _bookmarkButtons = new Rectangle[3];
        double[] _bookmarks = NoBookmarks;
        bool _bookmarkLinesVisible = true;
        double _bookmarkLineOpacity = 1;
        int _bookmarkRevision;
        ToolTip _previewControlsTip;
        string _previewControlsHint = "";
        Point _previewControlsHover = new Point(-1, -1);
        int _previewControlsHoverKey;

        internal event Action BookmarksChanged;
        internal double[] Bookmarks { get { return _bookmarks; } }

        internal void SetBookmarks(double[] times)
        {
            times = times ?? NoBookmarks;
            if (ReferenceEquals(times, _bookmarks)) return;
            _bookmarks = times;
            _bookmarkRevision++;
            InvalidatePatternForHost();
            Invalidate();
        }

        internal void SetBookmarkLineEffect(bool visible, double opacity)
        {
            double value = ClampOpacity(opacity);
            if (_bookmarkLinesVisible == visible && _bookmarkLineOpacity == value) return;
            _bookmarkLinesVisible = visible;
            _bookmarkLineOpacity = value;
            _bookmarkRevision++;
            FirePreviewLayersChanged();
        }

        int BookmarkLowerBound(double time)
        {
            int index = Array.BinarySearch(_bookmarks, time);
            return index < 0 ? ~index : index;
        }

        int CurrentBookmarkIndex()
        {
            int index = BookmarkLowerBound(_judgeTime - .001);
            return index < _bookmarks.Length && Math.Abs(_bookmarks[index] - _judgeTime) <= .001 ? index : -1;
        }

        internal bool ToggleBookmark()
        {
            if (!_has || TimelineEndMs <= 0) return false;
            int current = CurrentBookmarkIndex();
            if (current < 0 && _bookmarks.Length >= BeatmapDoc.MaxBookmarks) return false;
            int index = current >= 0 ? current : BookmarkLowerBound(_judgeTime);
            var next = new double[_bookmarks.Length + (current >= 0 ? -1 : 1)];
            Array.Copy(_bookmarks, 0, next, 0, index);
            if (current >= 0)
                Array.Copy(_bookmarks, index + 1, next, index, next.Length - index);
            else
            {
                next[index] = _judgeTime;
                Array.Copy(_bookmarks, index, next, index + 1, _bookmarks.Length - index);
            }
            SetBookmarks(next);
            if (BookmarksChanged != null) BookmarksChanged();
            return true;
        }

        int AdjacentBookmarkIndex(int direction)
        {
            int index = direction < 0 ? BookmarkLowerBound(_judgeTime - .001) - 1 : BookmarkLowerBound(_judgeTime + .001);
            while (direction > 0 && index < _bookmarks.Length && _bookmarks[index] <= _judgeTime + .001) index++;
            return index >= 0 && index < _bookmarks.Length && _bookmarks[index] <= TimelineEndMs ? index : -1;
        }

        internal bool JumpBookmark(int direction)
        {
            int index = AdjacentBookmarkIndex(direction);
            if (!_has || index < 0) return false;
            SeekJudgeTime(_bookmarks[index], true);
            return true;
        }

        int LayoutBookmarkButtons(int left, int right, int center, int nominalSize)
        {
            int size = Math.Min(nominalSize, Math.Max(0, (right - left - PreviewLayoutPixel(36)) / 3));
            if (size < PreviewLayoutPixel(12)) size = 0;
            for (int i = 0; i < _bookmarkButtons.Length; i++)
                _bookmarkButtons[i] = size == 0 ? Rectangle.Empty : new Rectangle(left + size * i, center - size / 2, size, size);
            return left + size * _bookmarkButtons.Length;
        }

        int BookmarkButtonAt(Point point)
        {
            for (int i = 0; i < _bookmarkButtons.Length; i++) if (_bookmarkButtons[i].Contains(point)) return i;
            return -1;
        }

        bool HandleBookmarkMouseDown(MouseEventArgs e)
        {
            int button = BookmarkButtonAt(e.Location);
            if (button < 0) return false;
            if (e.Button == MouseButtons.Left)
            {
                if (button == 1) ToggleBookmark();
                else JumpBookmark(button - 1);
                UpdatePreviewControlsHover(e.Location);
            }
            return true;
        }

        string BookmarkTooltip(int button)
        {
            if (button == 0) return L.T("跳转至上一个书签", "Go to the previous bookmark");
            if (button == 2) return L.T("跳转至下一个书签", "Go to the next bookmark");
            if (CurrentBookmarkIndex() >= 0) return L.T("删除当前书签", "Remove bookmark");
            return _bookmarks.Length >= BeatmapDoc.MaxBookmarks ? L.T("书签数量已达上限", "Bookmark limit reached") : L.T("添加书签", "Add bookmark");
        }

        void UpdatePreviewControlsHover(Point point)
        {
            _previewControlsHover = point;
            int bookmark = BookmarkButtonAt(point);
            int key = bookmark >= 0 ? bookmark + 1 : 0;
            int leftTrack = LeftTrackAt(point);
            if (leftTrack >= 0)
            {
                Rectangle column = LeftTrackColumn(leftTrack), title = LeftTrackTitle(column);
                if (point.Y < title.Top)
                    for (int slot = 0; slot < 3; slot++)
                        if (LeftTrackButton(column, title, slot).Contains(point)) key = 10 + leftTrack * 3 + slot;
            }
            bool averageScale = DrawsAverageSpeed && GetAverageSpeedMenu().Scale.Contains(point);
            if (averageScale) key = 20;
            bool changed = key != _previewControlsHoverKey;
            _previewControlsHoverKey = key;
            string hint = _has && bookmark >= 0 ? BookmarkTooltip(bookmark) : PlaybackControlTooltip(point);
            if(hint.Length==0)hint=LeftTrackTooltipAt(point);
            if (hint.Length == 0 && (_sliderTrack.Contains(point) || _sliderKnob.Contains(point) || _divLabelRect.Contains(point)))
                hint = L.T("节拍细分", "Beat Snap Divisor");
            if (averageScale) hint = _averageSpeedLog ? L.T("当前：对数｜点击切换为线性", "Logarithmic scale. Click for linear.") : L.T("当前：线性｜点击切换为对数", "Linear scale. Click for logarithmic.");
            if (hint == _previewControlsHint) { if (changed) Invalidate(); return; }
            _previewControlsHint = hint;
            if (_previewControlsTip == null && hint.Length > 0)
                _previewControlsTip = new ToolTip { InitialDelay = 500, ReshowDelay = 500, AutoPopDelay = 3500 };
            if (_previewControlsTip != null)
            {
                _previewControlsTip.Hide(this);
                _previewControlsTip.SetToolTip(this, hint);
            }
            Invalidate();
        }

        void DrawBookmarkControls(Action<Rectangle, int, bool, Color> glyph, Action<Rectangle, bool, bool, bool> surface)
        {
            bool atBookmark = CurrentBookmarkIndex() >= 0;
            for (int i = 0; i < _bookmarkButtons.Length; i++)
            {
                Rectangle r = _bookmarkButtons[i];
                if (r.IsEmpty) continue;
                bool enabled = _has && (i == 1 ? atBookmark || _bookmarks.Length < BeatmapDoc.MaxBookmarks : AdjacentBookmarkIndex(i - 1) >= 0);
                surface(r, enabled, enabled && r.Contains(_previewControlsHover), enabled && i == 1 && atBookmark);
                Color ink = !enabled ? CDisabled : (i == 1 && atBookmark ? BookmarkColor : CBtnText);
                glyph(r, i, atBookmark, ink);
            }
        }

        void DrawTimelineBookmarks(Action<Rectangle, Color> fill)
        {
            int count = BookmarkLowerBound(TimelineEndMs + .001);
            int previous = int.MinValue;
            for (int i = 0; i < count; i++)
            {
                int x = Math.Min(_timeline.Right - 1, TimelineXOf(_bookmarks[i]));
                if (x == previous) continue;
                fill(new Rectangle(x, _timeline.Top + 1, 1, Math.Max(0,_axis.Bottom-_timeline.Top-2)), PlaybackBookmark);
                previous = x;
            }
        }

        internal void DrawGdiBookmarkLines(Graphics g, Rectangle area, double from, double to)
        {
            if (!_bookmarkLinesVisible || _bookmarkLineOpacity <= 0 || _bookmarks.Length == 0 || area.Width < 2) return;
            using (var pen = new Pen(WithLayerOpacity(BookmarkColor, _bookmarkLineOpacity), SubdivisionLineWidthPx))
                for (int i = BookmarkLowerBound(from); i < _bookmarks.Length && _bookmarks[i] <= to; i++)
                {
                    float y = YOf(_bookmarks[i]);
                    g.DrawLine(pen, area.Left + 1, y, area.Right - 1, y);
                }
        }

        void DrawGpuBookmarkLines(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle area, double from, double to)
        {
            if (!_bookmarkLinesVisible || _bookmarkLineOpacity <= 0 || _bookmarks.Length == 0) return;
            float half = SubdivisionLineWidthPx / 2;
            uint ink = PackGpuColor(WithLayerOpacity(BookmarkColor, _bookmarkLineOpacity));
            for (int i = BookmarkLowerBound(from); i < _bookmarks.Length && _bookmarks[i] <= to; i++)
            {
                float y = YOf(_bookmarks[i]);
                GpuNoteBox(viewport, mesh, area.Left + 1, y - half, area.Right - 1, y + half, ink);
            }
        }
    }
}
