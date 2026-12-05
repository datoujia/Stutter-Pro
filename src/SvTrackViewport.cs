using System;
using System.Drawing;

namespace StutterPro
{
    // Display-only scale and thumb math shared by both SV regions.
    internal static class SvTrackViewport
    {
        internal static bool TryBuild(double min, double max, bool log, double factor, double pan, out SvTrackScale scale)
        {
            if (!log) min = 0;
            double upper = max * factor;
            if (factor < 1 && upper > min && pan > 0)
            {
                if (log)
                {
                    double span = Math.Log(upper) - Math.Log(min);
                    double shift = (Math.Log(max) - Math.Log(upper)) * pan;
                    min = Math.Exp(Math.Log(min) + shift);
                    upper = pan == 1 ? max : Math.Exp(Math.Log(min) + span);
                }
                else
                {
                    double shift = (max - upper) * pan;
                    min += shift;
                    upper = pan == 1 ? max : upper + shift;
                }
            }
            string error;
            return SvTrackScale.TryCreate(min, upper, log, out scale, out error);
        }

        internal static bool TryScrollbar(Rectangle title, int bottom, int edge, int height, double min, double max,
            bool log, double factor, double pan, out Rectangle row, out Rectangle rail, out Rectangle thumb)
        {
            row = rail = thumb = Rectangle.Empty;
            if (factor >= 1 || !(max > 0) || title.Width <= edge * 2 + 1 || height <= edge * 2 ||
                title.Bottom + height > bottom) return false;
            double fraction = factor;
            if (log)
            {
                double minLog = Math.Log(min), maxLog = Math.Log(max);
                if (!(maxLog > minLog) || !(max * factor > min)) return false;
                fraction = (Math.Log(max * factor) - minLog) / (maxLog - minLog);
            }
            row = new Rectangle(title.Left, title.Bottom, title.Width, height);
            rail = Rectangle.Inflate(row, -edge, -edge);
            int width = Math.Max(1, Math.Min(rail.Width - 1, (int)Math.Round(rail.Width * fraction)));
            int travel = rail.Width - width;
            thumb = new Rectangle(rail.Left + (int)Math.Round(pan * travel), rail.Top, width, rail.Height);
            return true;
        }
    }
}
