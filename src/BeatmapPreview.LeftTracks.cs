using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        sealed class LeftTrackRange
        {
            internal double Min = 1, Max = 2, Factor = 1, Pan;
            internal bool Log;
            internal SvTrackScale Scale;
            internal string Low = "", High = "";

            internal void Refresh()
            {
                if (!SvTrackViewport.TryBuild(Min, Max, Log, Factor, Pan, out Scale))
                {
                    Factor = 1;
                    Pan = 0;
                    SvTrackViewport.TryBuild(Min, Max, Log, Factor, Pan, out Scale);
                }
                Low = FormatBound(Scale.MinSv);
                High = FormatBound(Scale.MaxSv);
            }

            static string FormatBound(double value)
            {
                return value.ToString(value >= 10000 || (value > 0 && value < .01) ? "0.#e+0" : "0.00", CultureInfo.InvariantCulture);
            }
        }

        readonly LeftTrackRange[] _leftTrackRanges = { new LeftTrackRange(), new LeftTrackRange() };
        int _leftBpmGeneration = -1;
        double _leftExplicitBpm = double.NaN, _leftReferenceBpm;
        CompositeResult _leftOutputExtent;
        int _leftRangeDrag = -1, _leftRangeGrab, _leftSvRangeRevision;

        void ResetLeftTrackRanges()
        {
            _leftBpmGeneration = -1;
            _leftOutputExtent = null;
            foreach (LeftTrackRange range in _leftTrackRanges)
            {
                range.Log = false;
                range.Min = range.Factor = 1;
                range.Max = 2;
                range.Pan = 0;
                range.Refresh();
            }
            _leftSvRangeRevision++;
        }

        void EnsureLeftTrackScales()
        {
            if (_leftBpmGeneration != _chartGeneration || _leftExplicitBpm != _baseBpm)
            {
                _leftBpmGeneration = _chartGeneration;
                _leftExplicitBpm = _baseBpm;
                _leftReferenceBpm = EffectiveBaseBpm;
                if (!(_leftReferenceBpm > 0) || double.IsInfinity(_leftReferenceBpm)) _leftReferenceBpm = 120;
                LeftTrackRange bpm = _leftTrackRanges[0];
                bpm.Min = _leftReferenceBpm;
                bpm.Max = _leftReferenceBpm * 2;
                if (_chart != null)
                    foreach (OsuTimingPoint point in _chart.UninheritedPoints)
                        if (point.Bpm > 0 && !double.IsInfinity(point.Bpm))
                        {
                            bpm.Min = Math.Min(bpm.Min, point.Bpm);
                            bpm.Max = Math.Max(bpm.Max, point.Bpm);
                        }
                bpm.Refresh();
            }

            LeftTrackRange output = _leftTrackRanges[1];
            if (output.Scale != null && ReferenceEquals(_leftOutputExtent, _svFinalPreview)) return;
            _leftOutputExtent = _svFinalPreview;
            output.Max = 2;
            output.Min = double.PositiveInfinity;
            if (_svFinalPreview != null)
            {
                var events = _svFinalPreview.EffectiveEvents;
                if (events.Count == 0 || events[0].TimeMs > 0) output.Min = 1;
                foreach (CompositeEvent item in events)
                    if (item.Sv > 0 && !double.IsInfinity(item.Sv))
                    {
                        output.Min = Math.Min(output.Min, item.Sv);
                        output.Max = Math.Max(output.Max, item.Sv);
                    }
            }
            if (double.IsInfinity(output.Min)) output.Min = 1;
            output.Refresh();
        }

        internal int OutputSvXForDisplay(double value)
        {
            EnsureLeftTrackScales();
            return LeftTrackX(1, value, _greenColumn);
        }

        int LeftTrackX(int index, double value, Rectangle column)
        {
            double fraction = Math.Max(0, Math.Min(1, _leftTrackRanges[index].Scale.MapNormalized(value)));
            int offset = (int)Math.Round(fraction * Math.Max(0, column.Width - 1));
            return index == 0 ? column.Right - 1 - offset : column.Left + offset;
        }

        bool LeftReferenceInRange(int index, double value)
        {
            SvTrackScale scale = _leftTrackRanges[index].Scale;
            return value >= scale.MinSv && value <= scale.MaxSv;
        }

        Rectangle LeftTrackColumn(int index) { return index == 0 ? _redColumn : _greenColumn; }

        Rectangle LeftTrackTitle(Rectangle column)
        {
            int row = Math.Max(1, Math.Min(PreviewLayoutPixel(16), column.Height / 12));
            return new Rectangle(column.Left, column.Top + row, column.Width, row);
        }

        static Rectangle LeftTrackButton(Rectangle column, Rectangle title, int index)
        {
            int left = column.Left + column.Width * index / 3;
            return Rectangle.FromLTRB(left, column.Top, column.Left + column.Width * (index + 1) / 3, title.Top);
        }

        bool TryLeftTrackScrollbar(int index, out Rectangle row, out Rectangle rail, out Rectangle thumb)
        {
            LeftTrackRange range = _leftTrackRanges[index];
            Rectangle column = LeftTrackColumn(index);
            return SvTrackViewport.TryScrollbar(LeftTrackTitle(column), column.Bottom, PreviewLayoutPixel(2),
                PreviewLayoutPixel(11), range.Min, range.Max, range.Log, range.Factor,
                index == 0 ? 1 - range.Pan : range.Pan, out row, out rail, out thumb);
        }

        int LeftTrackAt(Point p)
        {
            if (!_has || !LeftSvDrawing) return -1;
            return _redColumn.Contains(p) ? 0 : _greenColumn.Contains(p) ? 1 : -1;
        }

        string LeftTrackTooltipAt(Point p)
        {
            int index = LeftTrackAt(p);
            if (index < 0) return "";
            Rectangle column = LeftTrackColumn(index), title = LeftTrackTitle(column);
            if (p.Y < title.Top)
            {
                if (LeftTrackButton(column, title, 0).Contains(p)) return L.T("缩小", "Zoom out");
                if (LeftTrackButton(column, title, 2).Contains(p)) return L.T("放大", "Zoom in");
                return _leftTrackRanges[index].Log ? L.T("当前：对数｜切换为线性", "Logarithmic scale. Switch to linear.") : L.T("当前：线性｜切换为对数", "Linear scale. Switch to logarithmic.");
            }
            Rectangle row, rail, thumb;
            return TryLeftTrackScrollbar(index, out row, out rail, out thumb) && row.Contains(p) ? L.T("平移本轨量程", "Pan this track's range") : "";
        }

        bool HandleLeftTrackMouseDown(MouseEventArgs e)
        {
            int index = LeftTrackAt(e.Location);
            if (index < 0) return false;
            EnsureLeftTrackScales();
            Rectangle column = LeftTrackColumn(index), title = LeftTrackTitle(column);
            if (e.Y < title.Top)
            {
                if (e.Button == MouseButtons.Left)
                {
                    int button = LeftTrackButton(column, title, 0).Contains(e.Location) ? 0 :
                        LeftTrackButton(column, title, 2).Contains(e.Location) ? 2 : 1;
                    AdjustLeftTrack(index, button);
                    UpdatePreviewControlsHover(e.Location);
                }
                return true;
            }
            if (title.Contains(e.Location)) return true;
            Rectangle row, rail, thumb;
            if (!TryLeftTrackScrollbar(index, out row, out rail, out thumb) || !row.Contains(e.Location)) return false;
            if (e.Button == MouseButtons.Left)
            {
                _leftRangeDrag = index;
                _leftRangeGrab = thumb.Contains(e.Location) ? e.X - thumb.Left : thumb.Width / 2;
                Capture = true;
                MoveLeftTrackScrollbar(e.X);
            }
            return true;
        }

        void AdjustLeftTrack(int index, int button)
        {
            LeftTrackRange range = _leftTrackRanges[index];
            bool log = button == 1 ? !range.Log : range.Log;
            double factor = button == 1 ? range.Factor : Math.Max(.25, Math.Min(16, range.Factor * (button == 0 ? 1.25 : .8)));
            double pan = factor < 1 ? range.Pan : 0;
            SvTrackScale scale;
            if (!SvTrackViewport.TryBuild(range.Min, range.Max, log, factor, pan, out scale))
            {
                if (button != 1) return;
                factor = 1;
                pan = 0;
            }
            range.Log = log;
            range.Factor = factor;
            range.Pan = pan;
            RefreshLeftTrackRange(range);
        }

        bool HandleLeftTrackWheel(Point point, int delta)
        {
            int index = LeftTrackAt(point);
            if (index < 0) return false;
            Rectangle row, rail, thumb;
            if (!TryLeftTrackScrollbar(index, out row, out rail, out thumb) || !row.Contains(point)) return false;
            SetLeftTrackPan(index, _leftTrackRanges[index].Pan + delta / 120.0 * (index == 0 ? .1 : -.1));
            return true;
        }

        bool MoveLeftTrackScrollbar(int x)
        {
            if (_leftRangeDrag < 0) return false;
            Rectangle row, rail, thumb;
            if (LeftSvDrawing && TryLeftTrackScrollbar(_leftRangeDrag, out row, out rail, out thumb))
            {
                double position = (x - _leftRangeGrab - rail.Left) / (double)(rail.Width - thumb.Width);
                SetLeftTrackPan(_leftRangeDrag, _leftRangeDrag == 0 ? 1 - position : position);
            }
            return true;
        }

        void SetLeftTrackPan(int index, double pan)
        {
            LeftTrackRange range = _leftTrackRanges[index];
            pan = Math.Max(0, Math.Min(1, pan));
            if (range.Pan == pan) return;
            range.Pan = pan;
            RefreshLeftTrackRange(range);
        }

        void RefreshLeftTrackRange(LeftTrackRange range)
        {
            range.Refresh();
            _leftSvRangeRevision++;
            Invalidate(_tempo);
        }

        void DrawLeftTrackChrome(Action<Rectangle, Color> fill, Action<Rectangle, string, bool, bool> label,
            Action<Rectangle, bool> scale)
        {
            for (int i = 0; i < _leftTrackRanges.Length; i++)
            {
                Rectangle column = LeftTrackColumn(i), title = LeftTrackTitle(column);
                LeftTrackRange range = _leftTrackRanges[i];
                fill(Rectangle.FromLTRB(column.Left, column.Top, column.Right, title.Top), PatternStageColor);
                fill(title, PatternBgColor);
                fill(new Rectangle(column.Left, title.Top - 1, column.Width, 1), PatternStageEdgeColor);
                for (int slot = 0; slot < 3; slot++)
                {
                    Rectangle button = LeftTrackButton(column, title, slot);
                    if (button.Contains(_previewControlsHover)) fill(button, PatternTrackHoverColor);
                    if (slot == 1) scale(button, range.Log);
                    else label(button, slot == 0 ? "−" : "+", true, false);
                }
                string output = title.Width < PreviewLayoutPixel(54) ? "SV Out" : "Output SV";
                label(title, i == 0 ? "BPM" : L.T("输出SV", output), false, false);
                Rectangle row, rail, thumb;
                if (TryLeftTrackScrollbar(i, out row, out rail, out thumb))
                {
                    fill(row, PatternStageColor);
                    fill(rail, PatternHiddenTrackColor);
                    fill(thumb, PatternMutedTextColor);
                }
                else row = title;

                int y = _judgeY - PreviewLayoutPixel(17);
                if (y < row.Bottom) continue;
                int pad = PreviewLayoutPixel(2), height = PreviewLayoutPixel(14);
                int width = Math.Max(0, column.Width / 2 - pad);
                label(new Rectangle(column.Left + pad, y, width, height), i == 0 ? range.High : range.Low, false, true);
                label(new Rectangle(column.Right - width - pad, y, width, height), i == 0 ? range.Low : range.High, true, true);
            }
        }

        void DrawGdiLeftTrackChrome(Graphics g)
        {
            DrawLeftTrackChrome(delegate(Rectangle rect, Color color)
            {
                if (!rect.IsEmpty)
                    using (var brush = new SolidBrush(color)) g.FillRectangle(brush, rect);
            }, delegate(Rectangle rect, string text, bool align, bool muted)
            {
                DrawPreviewText(g, text, rect, muted ? PatternMutedTextColor : PatternTextColor, muted,
                    align ? (muted ? StringAlignment.Far : StringAlignment.Center) : StringAlignment.Near);
            }, delegate(Rectangle rect, bool log)
            {
                PreviewControlGlyph.Draw(g, rect, log ? PreviewControlGlyphKind.Log : PreviewControlGlyphKind.Linear,
                    PreviewLayoutPixel(1f), log ? Ui.Accent : PatternTextColor);
            });
        }

        void DrawGpuLeftTrackChrome(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text)
        {
            DrawLeftTrackChrome(delegate(Rectangle rect, Color ink) { GpuChromeRect(viewport, mesh, rect, ink); },
                delegate(Rectangle rect, string value, bool align, bool muted)
                {
                    if (align && muted)
                    {
                        float width = text.MeasureText(value, PreviewTextPixels, GpuTextStyle.Mono).Width * viewport.ClientSize.Width / viewport.TargetWidth;
                        int inset = Math.Max(0, rect.Width - (int)Math.Ceiling(width));
                        rect.X += inset;
                        rect.Width -= inset;
                    }
                    GpuChromeLabel(viewport, mesh, text, rect, value, PreviewTextPixels,
                        muted ? PatternMutedTextColor : PatternTextColor, muted ? GpuTextStyle.Mono : GpuTextStyle.Regular, align && !muted);
                }, delegate(Rectangle rect, bool log)
                {
                    PreviewControlGlyph.DrawGpu(viewport, mesh, rect, log ? PreviewControlGlyphKind.Log : PreviewControlGlyphKind.Linear,
                        PreviewLayoutPixel(1f), log ? Ui.Accent : PatternTextColor);
                });
        }
    }
}
