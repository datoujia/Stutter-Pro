using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace StutterPro
{
    // The mapping tree owns placement and scrolling. A curve is rasterized only
    // when its source or its available width changes.
    sealed class MappingSourcePlot : IDisposable
    {
        SourcePatternOption _source;
        Bitmap _image;

        internal bool SetSource(SourcePatternOption source)
        {
            if (SameSource(_source, source)) return false;
            _source = source;
            Dispose();
            return true;
        }

        static bool SameSource(SourcePatternOption a, SourcePatternOption b)
        {
            if (ReferenceEquals(a, b)) return true;
            return a != null && b != null && a.SheetId == b.SheetId && a.Name == b.Name &&
                a.State == b.State && a.Diagnostic == b.Diagnostic &&
                (a.Fragment == null ? b.Fragment == null : b.Fragment != null && a.Fragment.SourceRevision == b.Fragment.SourceRevision);
        }

        internal void Draw(Graphics graphics, Rectangle bounds)
        {
            if (bounds.Width < Ui.S(120) || bounds.Height < Ui.S(80)) return;
            if (_image == null || _image.Size != bounds.Size)
            {
                Dispose();
                _image = new Bitmap(bounds.Width, bounds.Height);
                using (Graphics image = Graphics.FromImage(_image)) Paint(image, bounds.Size);
            }
            graphics.DrawImageUnscaled(_image, bounds.Location);
        }

        void Paint(Graphics g, Size size)
        {
            g.Clear(Ui.FieldBg);
            using (var border = new Pen(Ui.Border)) g.DrawRectangle(border, 0, 0, size.Width - 1, size.Height - 1);
            string title = L.T("单周期折线图", "Single-Cycle Plot");
            if (_source != null) title += " · " + _source.DisplayName;
            DrawText(g, title, Ui.SmallFont,
                new Rectangle(Ui.S(7), Ui.S(2), size.Width - Ui.S(14), Ui.S(19)), Ui.Text);

            PatternFragmentSnapshot fragment = _source == null ? null : _source.Fragment;
            if (fragment == null || fragment.Status != PatternFragmentStatus.Ok || fragment.Segments.Count == 0)
            {
                string message = L.T("请选择源图案", "Choose a source pattern.");
                if (_source != null)
                    message = _source.State == SourcePatternState.Empty ? L.T("源图案为空", "The source pattern is empty.") :
                        string.IsNullOrEmpty(_source.Diagnostic) ? L.T("无法计算源图案", "Could not calculate the source pattern.") : _source.Diagnostic;
                DrawText(g, message, Ui.SmallFont, new Rectangle(Ui.S(7), Ui.S(23), size.Width - Ui.S(14), size.Height - Ui.S(29)), Ui.Subtle);
                return;
            }

            int rightGutter = Ui.S(37);
            string distanceLabel = L.T("距离", "Distance");
            if (L.IsEnglish) rightGutter = Math.Max(rightGutter, TextRenderer.MeasureText(distanceLabel, Ui.SmallFont).Width + Ui.S(5));
            Rectangle plot = Rectangle.FromLTRB(Ui.S(38), Ui.S(37), size.Width - rightGutter, size.Height - Ui.S(19));
            double maxSv = fragment.BaseSpeed;
            double totalRatio = 0;
            foreach (PatternFragmentRow segment in fragment.Segments)
            {
                maxSv = Math.Max(maxSv, segment.Sv);
                totalRatio += segment.Ratio;
            }

            // Accumulate distance relative to maxSv to keep drawing coordinates finite.
            double totalDistance = 0;
            foreach (PatternFragmentRow segment in fragment.Segments)
                totalDistance += segment.Ratio / totalRatio * (segment.Sv / maxSv);

            Func<double, float> x = ratio => (float)(plot.Left + ratio * plot.Width);
            Func<double, float> y = scale => (float)(plot.Bottom - scale * plot.Height / 1.08);
            using (var grid = new Pen(PreviewCanvas.CGrid))
            {
                for (int i = 0; i <= 2; i++)
                {
                    float gx = x(i * 0.5);
                    float gy = y(i * 0.5);
                    g.DrawLine(grid, gx, plot.Top, gx, plot.Bottom);
                    g.DrawLine(grid, plot.Left, gy, plot.Right, gy);
                    string ratio = i == 1 ? "0.5" : (i / 2).ToString(CultureInfo.InvariantCulture);
                    DrawText(g, ratio, Ui.TinyMono, new Rectangle((int)gx - Ui.S(15), plot.Bottom + 1, Ui.S(30), Ui.S(17)),
                        Ui.Subtle, TextFormatFlags.HorizontalCenter);
                }
            }
            DrawText(g, "SV", Ui.TinyMono, new Rectangle(0, plot.Top - Ui.S(13), plot.Left - Ui.S(4), Ui.S(14)),
                PreviewCanvas.CManual, TextFormatFlags.Right);
            DrawText(g, Fmt(maxSv), Ui.TinyMono, new Rectangle(0, (int)y(1) - Ui.S(6), plot.Left - Ui.S(4), Ui.S(14)),
                Ui.Subtle, TextFormatFlags.Right);
            DrawText(g, distanceLabel, Ui.SmallFont, new Rectangle(plot.Right + Ui.S(4), plot.Top - Ui.S(13), size.Width - plot.Right - Ui.S(5), Ui.S(14)),
                PreviewCanvas.CNew);
            DrawText(g, Fmt(totalDistance * maxSv), Ui.TinyMono, new Rectangle(plot.Right + Ui.S(4), (int)y(1) - Ui.S(6), size.Width - plot.Right - Ui.S(5), Ui.S(14)),
                PreviewCanvas.CNew);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var baseline = new Pen(PreviewCanvas.CBase) { DashStyle = DashStyle.Dash })
            using (var manual = new Pen(PreviewCanvas.CManual, Ui.Sf(1.6f)))
            using (var automatic = new Pen(PreviewCanvas.CAuto, Ui.Sf(1.6f)))
            using (var distance = new Pen(PreviewCanvas.CNew, Ui.Sf(1.6f)))
            {
                float baseY = y(fragment.BaseSpeed / maxSv);
                g.DrawLine(baseline, plot.Left, baseY, plot.Right, baseY);
                double position = 0, travelled = 0;
                float previousY = float.NaN;
                foreach (PatternFragmentRow segment in fragment.Segments)
                {
                    double ratio = segment.Ratio / totalRatio;
                    double speed = segment.Sv / maxSv;
                    float left = x(position), right = x(position + ratio), svY = y(speed);
                    if (!float.IsNaN(previousY)) g.DrawLine(manual, left, previousY, left, svY);
                    g.DrawLine(segment.Kind == PatternFragmentKind.Manual ? manual : automatic, left, svY, right, svY);
                    if (totalDistance > 0)
                        g.DrawLine(distance, left, y(travelled / totalDistance), right,
                            y((travelled + ratio * speed) / totalDistance));
                    previousY = svY;
                    position += ratio;
                    travelled += ratio * speed;
                }
            }
        }

        static string Fmt(double value) { return value.ToString("0.##", CultureInfo.InvariantCulture); }

        static void DrawText(Graphics g, string text, Font font, Rectangle bounds, Color color, TextFormatFlags flags = TextFormatFlags.Left)
        {
            TextRenderer.DrawText(g, text, font, bounds, color, flags | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        public void Dispose()
        {
            if (_image == null) return;
            _image.Dispose();
            _image = null;
        }
    }
}
