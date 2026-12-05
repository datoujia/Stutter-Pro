using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        const int MaximumAverageSpeedSpans = 8192;
        const double DefaultSpeedLimit = 1;
        const bool DefaultSpeedColumns = true;
        static readonly Color[] SpeedBandColors = { Color.LimeGreen, Color.Gold, Color.OrangeRed };
        static readonly int[] SpeedAxisBands = { 2, 1, 0, 0, 1, 2 };
        static readonly Color SpeedMenuBackground = Color.FromArgb(31, 39, 50);
        static readonly Color SpeedMenuButton = Color.FromArgb(52, 75, 99);

        bool _averageSpeedVisible, _averageSpeedLog;
        bool _averageSpeedColumns = DefaultSpeedColumns;
        bool _averageSpeedTails = true;
        List<NoteLineInfo> _averageSpeedNotePoints;
        int _averageSpeedNotesGeneration = -1;
        double _averageSpeedOpacity = 1;
        SpeedRange _averageSpeedLeft = new SpeedRange(0, DefaultSpeedLimit);
        SpeedRange _averageSpeedRight = new SpeedRange(0, DefaultSpeedLimit);
        PreviewDistanceMap _averageSpeedMap;
        bool _averageSpeedMapReady;
        SpeedMenu _averageSpeedMenu;
        Bitmap _averageSpeedMenuSurface;
        TextBox _averageSpeedEditor;
        int _averageSpeedEditField = -1;
        readonly List<SpeedBlock> _averageSpeedBlocks = new List<SpeedBlock>();

        internal event Action AverageSpeedSettingsChanged;
        internal bool AverageSpeedColumns { get { return _averageSpeedColumns; } }
        internal bool AverageSpeedTails { get { return _averageSpeedTails; } }
        internal bool AverageSpeedVisible { get { return _averageSpeedVisible; } }
        bool DrawsAverageSpeed { get { return _has && _averageSpeedVisible && _averageSpeedOpacity > 0; } }

        struct SpeedBlock
        {
            internal RectangleF Bounds;
            internal int Band;
        }

        struct SpeedTick
        {
            internal int X;
            internal string Label;
        }

        struct SpeedRange
        {
            internal readonly double Inner, Outer;
            readonly double _width, _logWidth;

            internal SpeedRange(double inner, double outer)
            {
                Inner = inner;
                Outer = outer;
                _width = outer - inner;
                _logWidth = Math.Log(1 + _width);
            }

            internal double Fraction(double magnitude, bool log)
            {
                if (magnitude <= Inner) return 0;
                if (magnitude >= Outer) return 1;
                double delta = magnitude - Inner;
                return log && _width >= 1e-6 ? Math.Log(1 + delta) / _logWidth : delta / _width;
            }

            internal double Magnitude(double fraction, bool log)
            {
                if (fraction == 1) return Outer;
                return Inner + (log && _width >= 1e-6
                    ? Math.Exp(fraction * _logWidth) - 1 : fraction * _width);
            }
        }

        sealed class SpeedMenu
        {
            internal Rectangle Stage, Bounds, Scale;
            internal int RowHeight, LabelWidth;
            internal string ScaleLabel;
            internal readonly Rectangle[] Fields = new Rectangle[4];
            internal readonly string[] FieldLabels = new string[4];
            internal readonly List<SpeedTick> Ticks = new List<SpeedTick>(7);
        }

        internal void SetAverageSpeedEffect(bool visible, double opacity)
        {
            opacity = ClampOpacity(opacity);
            if (_averageSpeedVisible == visible && _averageSpeedOpacity == opacity) return;
            _averageSpeedVisible = visible;
            _averageSpeedOpacity = opacity;
            if (!DrawsAverageSpeed) FinishAverageSpeedEdit(false);
            RecalcLayout();
            FirePreviewLayersChanged();
        }

        internal void SelectAverageSpeedColumns(bool columns)
        {
            if (!_has || _averageSpeedColumns == columns) return;
            _averageSpeedColumns = columns;
            AverageSpeedStyleChanged();
        }

        internal void SelectAverageSpeedTails(bool tails)
        {
            if (!_has || _averageSpeedTails == tails) return;
            _averageSpeedTails = tails;
            AverageSpeedStyleChanged();
        }

        void AverageSpeedStyleChanged()
        {
            _averageSpeedMenu = null;
            _lastDynamicSignature = long.MinValue;
            Invalidate(_stage);
            if (AverageSpeedSettingsChanged != null) AverageSpeedSettingsChanged();
        }

        internal string SerializeAverageSpeedSettings()
        {
            string tails = _averageSpeedTails ? "" : ";speeddevtails=0";
            if (_averageSpeedColumns == DefaultSpeedColumns && !_averageSpeedLog &&
                _averageSpeedLeft.Outer == DefaultSpeedLimit && _averageSpeedLeft.Inner == 0 &&
                _averageSpeedRight.Outer == DefaultSpeedLimit && _averageSpeedRight.Inner == 0) return tails;
            return ";speeddev=" + (_averageSpeedColumns ? "1" : "0") + ":" + (_averageSpeedLog ? "1" : "0") + ":" +
                _averageSpeedLeft.Outer.ToString("R", CultureInfo.InvariantCulture) + ":" +
                _averageSpeedLeft.Inner.ToString("R", CultureInfo.InvariantCulture) + ":" +
                _averageSpeedRight.Inner.ToString("R", CultureInfo.InvariantCulture) + ":" +
                _averageSpeedRight.Outer.ToString("R", CultureInfo.InvariantCulture) + tails;
        }

        internal void ApplyAverageSpeedSettings(string value, bool includeTails = true)
        {
            FinishAverageSpeedEdit(false);
            string[] fields = string.IsNullOrEmpty(value) ? new string[0] : value.Split(':');
            bool known = fields.Length == 6;
            double leftOuter = DefaultSpeedLimit, rightOuter = DefaultSpeedLimit;
            double leftInner = 0, rightInner = 0;
            if (known)
            {
                double valueRead;
                if (TrySpeedLimit(fields[2], out valueRead) && valueRead > 0) leftOuter = valueRead;
                if (TrySpeedLimit(fields[5], out valueRead) && valueRead > 0) rightOuter = valueRead;
                if (TrySpeedLimit(fields[3], out valueRead) && valueRead < leftOuter) leftInner = valueRead;
                if (TrySpeedLimit(fields[4], out valueRead) && valueRead < rightOuter) rightInner = valueRead;
            }
            _averageSpeedColumns = known && (fields[0] == "0" || fields[0] == "1")
                ? fields[0] == "1" : DefaultSpeedColumns;
            _averageSpeedLog = known && fields[1] == "1";
            _averageSpeedTails = includeTails;
            _averageSpeedLeft = new SpeedRange(leftInner, leftOuter);
            _averageSpeedRight = new SpeedRange(rightInner, rightOuter);
            _averageSpeedMenu = null;
            _lastDynamicSignature = long.MinValue;
            Invalidate(_stage);
        }

        internal static bool TrySpeedLimit(string text, out double magnitude)
        {
            string number = (text ?? "").Trim().Replace('−', '-');
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out magnitude)) return false;
            magnitude = Math.Abs(magnitude);
            return !double.IsNaN(magnitude) && !double.IsInfinity(magnitude);
        }

        void InvalidateAverageSpeedMap()
        {
            _averageSpeedMapReady = false;
            _averageSpeedMap = null;
            if (DrawsAverageSpeed)
            {
                _lastDynamicSignature = long.MinValue;
                Invalidate(_stage);
            }
        }

        PreviewDistanceMap AverageSpeedMap()
        {
            if (_distanceMode) return _distanceMap;
            if (!_averageSpeedMapReady)
            {
                _averageSpeedMap = PreviewDistanceMap.Build(_chart, _svFinalPreview, EffectiveBaseBpm);
                _averageSpeedMapReady = true;
            }
            return _averageSpeedMap;
        }

        internal static double AverageSpeedDeviation(PreviewDistanceMap map, double start, double end)
        {
            return map == null || end <= start ? 0 : map.At(start).DeltaAt(end) / (end - start) - 1;
        }

        static string FormatSpeedValue(double value)
        {
            double magnitude = Math.Abs(value);
            return value.ToString(magnitude >= 1000 || (magnitude > 0 && magnitude < .0001) ? "G3" : "0.####",
                CultureInfo.InvariantCulture);
        }

        float SpeedBandEdge(int index) { return _stage.Left + _stage.Width * (index / 6f); }

        SpeedMenu GetAverageSpeedMenu()
        {
            int row = PreviewLayoutPixel(22);
            if (_averageSpeedMenu != null && _averageSpeedMenu.Stage == _stage && _averageSpeedMenu.RowHeight == row)
                return _averageSpeedMenu;
            int center = _stage.Left + _stage.Width / 2;
            int width = Math.Min(_stage.Width / 5, PreviewLayoutPixel(62));
            int height = row + PreviewLayoutPixel(19);
            var menu = new SpeedMenu
            {
                Stage = _stage, RowHeight = row,
                Bounds = new Rectangle(_stage.Left, _stage.Top, _stage.Width, Math.Min(height, _stage.Height)),
                Scale = new Rectangle(center - width / 2, _stage.Top + 1, width, row - 2),
                LabelWidth = Math.Max(1, Math.Min(PreviewLayoutPixel(66), _stage.Width / 8)),
                ScaleLabel = _averageSpeedLog ? L.T("对数", "Log") : L.T("线性", "Linear")
            };
            int leftMiddle = (_stage.Left + menu.Scale.Left) / 2;
            int rightMiddle = (menu.Scale.Right + _stage.Right) / 2;
            menu.Fields[0] = Rectangle.FromLTRB(_stage.Left, _stage.Top, leftMiddle, _stage.Top + row);
            menu.Fields[1] = Rectangle.FromLTRB(leftMiddle, _stage.Top, menu.Scale.Left, _stage.Top + row);
            menu.Fields[2] = Rectangle.FromLTRB(menu.Scale.Right, _stage.Top, rightMiddle, _stage.Top + row);
            menu.Fields[3] = Rectangle.FromLTRB(rightMiddle, _stage.Top, _stage.Right, _stage.Top + row);
            for (int i = 0; i < menu.Fields.Length; i++)
                menu.FieldLabels[i] = FormatSpeedValue(SpeedFieldValue(i));
            for (int i = 0; i <= 6; i++)
            {
                int fromCenter = i - 3;
                double ratio = Math.Abs(fromCenter) / 3.0;
                SpeedRange range = fromCenter < 0 ? _averageSpeedLeft : _averageSpeedRight;
                double value = fromCenter == 0 ? 0 : Math.Sign(fromCenter) * range.Magnitude(ratio, _averageSpeedLog);
                int x = Math.Min(_stage.Right - 1, (int)Math.Round(SpeedBandEdge(i)));
                menu.Ticks.Add(new SpeedTick { X = x, Label = value.ToString("G3", CultureInfo.InvariantCulture) });
            }
            _averageSpeedMenu = menu;
            return menu;
        }

        float SpeedX(double value)
        {
            SpeedRange range = value < 0 ? _averageSpeedLeft : _averageSpeedRight;
            double fraction = range.Fraction(Math.Abs(value), _averageSpeedLog);
            double half = _stage.Width / 2.0;
            return (float)(_stage.Left + half + (value < 0 ? -1 : 1) * fraction * half);
        }

        List<NoteLineInfo> AverageSpeedNotePoints()
        {
            EnsureNoteLines();
            if (!_averageSpeedTails) return _noteLines;
            if (_averageSpeedNotesGeneration == _chartGeneration) return _averageSpeedNotePoints;
            EnsureNoteTailLines();
            var points = new List<NoteLineInfo>(_noteLines.Count + _noteTailLines.Count);
            int head = 0, tail = 0;
            while (head < _noteLines.Count || tail < _noteTailLines.Count)
            {
                if (tail == _noteTailLines.Count || (head < _noteLines.Count && _noteLines[head].Time < _noteTailLines[tail].Time))
                    points.Add(_noteLines[head++]);
                else if (head == _noteLines.Count || _noteTailLines[tail].Time < _noteLines[head].Time)
                    points.Add(_noteTailLines[tail++]);
                else { points.Add(_noteLines[head++]); tail++; }
            }
            _averageSpeedNotesGeneration = _chartGeneration;
            _averageSpeedNotePoints = points;
            return points;
        }

        void BuildAverageSpeedBlocks(SpeedMenu menu)
        {
            _averageSpeedBlocks.Clear();
            List<NoteLineInfo> points = AverageSpeedNotePoints();
            if (points.Count < 2 || menu.Bounds.Bottom >= _stage.Bottom) return;
            int first = Math.Max(0, FirstLineAtOrAfter(points, TimeAtY(_stage.Bottom)) - 1);
            int end = Math.Min(points.Count - 1, FirstLineAtOrAfter(points, TimeAtY(menu.Bounds.Bottom)));
            int stride = Math.Max(1, (end - first + MaximumAverageSpeedSpans - 1) / MaximumAverageSpeedSpans);
            PreviewDistanceMap map = AverageSpeedMap();
            float center = _stage.Left + _stage.Width / 2f;
            float priorX = center;
            float thickness = Math.Max(1f, PreviewLayoutPixel(1.5f));
            for (int i = first; i < end; i += stride)
            {
                double start = points[i].Time;
                double stop = points[i + 1].Time;
                float lower = YOf(start);
                float upper = YOf(stop);
                float x = SpeedX(AverageSpeedDeviation(map, start, stop));
                if (_averageSpeedColumns)
                    AddSpeedBands(center, x, upper, lower, menu.Bounds.Bottom);
                else
                {
                    if (i > first && stride == 1)
                        AddSpeedBands(priorX, x, lower - thickness / 2, lower + thickness / 2, menu.Bounds.Bottom);
                    AddSpeedBands(x - thickness / 2, x + thickness / 2, upper, lower, menu.Bounds.Bottom);
                }
                priorX = x;
            }
        }

        void AddSpeedBands(float a, float b, float top, float bottom, int bodyTop)
        {
            top = Math.Max(top, bodyTop);
            bottom = Math.Min(bottom, _stage.Bottom);
            if (bottom <= top) return;
            float left = Math.Min(a, b), right = Math.Max(a, b);
            if (right <= left) return;
            AddSpeedBlock(left, right, top, bottom, _stage.Left, SpeedBandEdge(1), 2);
            AddSpeedBlock(left, right, top, bottom, SpeedBandEdge(1), SpeedBandEdge(2), 1);
            AddSpeedBlock(left, right, top, bottom, SpeedBandEdge(2), SpeedBandEdge(4), 0);
            AddSpeedBlock(left, right, top, bottom, SpeedBandEdge(4), SpeedBandEdge(5), 1);
            AddSpeedBlock(left, right, top, bottom, SpeedBandEdge(5), _stage.Right, 2);
        }

        void AddSpeedBlock(float left, float right, float top, float bottom, float bandLeft, float bandRight, int band)
        {
            left = Math.Max(left, bandLeft);
            right = Math.Min(right, bandRight);
            if (right > left)
                _averageSpeedBlocks.Add(new SpeedBlock { Bounds = RectangleF.FromLTRB(left, top, right, bottom), Band = band });
        }

        Color SpeedBlockColor(int band)
        {
            return WithLayerOpacity(SpeedBandColors[band], _averageSpeedOpacity * (_averageSpeedColumns ? .72 : 1));
        }

        void DrawAverageSpeedGdi(Graphics g)
        {
            if (!DrawsAverageSpeed) return;
            SpeedMenu menu = GetAverageSpeedMenu();
            BuildAverageSpeedBlocks(menu);
            using (var green = new SolidBrush(SpeedBlockColor(0)))
            using (var yellow = new SolidBrush(SpeedBlockColor(1)))
            using (var red = new SolidBrush(SpeedBlockColor(2)))
                foreach (SpeedBlock block in _averageSpeedBlocks)
                    g.FillRectangle(block.Band == 0 ? green : block.Band == 1 ? yellow : red, block.Bounds);
            DrawSvEffect(g, menu.Bounds, _averageSpeedOpacity, ref _averageSpeedMenuSurface, DrawAverageSpeedMenuGdi);
        }

        void DrawAverageSpeedMenuGdi(Graphics g)
        {
            SpeedMenu menu = GetAverageSpeedMenu();
            using (var background = new SolidBrush(SpeedMenuBackground)) g.FillRectangle(background, menu.Bounds);
            using (var button = new SolidBrush(_previewControlsHoverKey == 20 ? Ui.HoverBg : Ui.ButtonBg))
                FillRound(g, button, menu.Scale, PreviewLayoutPixel(4));
            for (int i = 0; i < SpeedAxisBands.Length; i++)
                using (var band = new SolidBrush(SpeedBandColors[SpeedAxisBands[i]]))
                    g.FillRectangle(band, SpeedBandStrip(menu, i));
            using (var axis = new Pen(CText))
            {
                foreach (SpeedTick tick in menu.Ticks)
                    g.DrawLine(axis, tick.X, menu.Bounds.Bottom - PreviewLayoutPixel(5), tick.X, menu.Bounds.Bottom - 1);
            }
            for (int i = 0; i < menu.Fields.Length; i++)
                DrawPreviewText(g, menu.FieldLabels[i], menu.Fields[i], CText, true, StringAlignment.Center);
            PreviewControlGlyph.Draw(g, menu.Scale, _averageSpeedLog ? PreviewControlGlyphKind.Log : PreviewControlGlyphKind.Linear,
                PreviewLayoutPixel(1f), _averageSpeedLog ? Ui.Accent : CText);
            foreach (SpeedTick tick in menu.Ticks)
                DrawPreviewText(g, tick.Label, SpeedTickLabel(menu, tick), CAxisText, true, StringAlignment.Center);
        }

        Rectangle SpeedBandStrip(SpeedMenu menu, int band)
        {
            int left = (int)Math.Round(SpeedBandEdge(band)), right = (int)Math.Round(SpeedBandEdge(band + 1));
            return Rectangle.FromLTRB(left, menu.Bounds.Bottom - PreviewLayoutPixel(3), right, menu.Bounds.Bottom);
        }

        Rectangle SpeedTickLabel(SpeedMenu menu, SpeedTick tick)
        {
            int x = Math.Max(menu.Bounds.Left, Math.Min(menu.Bounds.Right - menu.LabelWidth, tick.X - menu.LabelWidth / 2));
            return new Rectangle(x, menu.Bounds.Top + menu.RowHeight, Math.Min(menu.LabelWidth, menu.Bounds.Width),
                Math.Max(0, menu.Bounds.Height - menu.RowHeight - PreviewLayoutPixel(5)));
        }

        void DrawAverageSpeedGpu(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text)
        {
            if (!DrawsAverageSpeed) return;
            SpeedMenu menu = GetAverageSpeedMenu();
            BuildAverageSpeedBlocks(menu);
            uint green = PackGpuColor(SpeedBlockColor(0)), yellow = PackGpuColor(SpeedBlockColor(1)), red = PackGpuColor(SpeedBlockColor(2));
            foreach (SpeedBlock block in _averageSpeedBlocks)
            {
                RectangleF bounds = block.Bounds;
                GpuNoteBox(viewport, mesh, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom,
                    block.Band == 0 ? green : block.Band == 1 ? yellow : red);
            }
            bool grouped = _averageSpeedOpacity < 1;
            if (grouped) mesh.BeginLayer(GpuRegionRenderClip(viewport, menu.Bounds), (float)_averageSpeedOpacity);
            try
            {
                GpuChromeRect(viewport, mesh, menu.Bounds, SpeedMenuBackground);
                GpuChromeRound(viewport, mesh, menu.Scale, PreviewLayoutPixel(4),
                    _previewControlsHoverKey == 20 ? Ui.HoverBg : Ui.ButtonBg);
                for (int i = 0; i < menu.Fields.Length; i++)
                    GpuChromeLabel(viewport, mesh, text, menu.Fields[i], menu.FieldLabels[i], GpuChromeTinyText,
                        CText, GpuTextStyle.Mono, true);
                PreviewControlGlyph.DrawGpu(viewport, mesh, menu.Scale,
                    _averageSpeedLog ? PreviewControlGlyphKind.Log : PreviewControlGlyphKind.Linear,
                    PreviewLayoutPixel(1f), _averageSpeedLog ? Ui.Accent : CText);
                int bottom = menu.Bounds.Bottom;
                for (int i = 0; i < SpeedAxisBands.Length; i++)
                    GpuChromeRect(viewport, mesh, SpeedBandStrip(menu, i), SpeedBandColors[SpeedAxisBands[i]]);
                foreach (SpeedTick tick in menu.Ticks)
                {
                    GpuChromeRect(viewport, mesh, new Rectangle(tick.X, bottom - PreviewLayoutPixel(5), 1, PreviewLayoutPixel(5)), CText);
                    GpuChromeLabel(viewport, mesh, text, SpeedTickLabel(menu, tick), tick.Label, GpuChromeTinyText, CAxisText, GpuTextStyle.Mono, true);
                }
            }
            finally { if (grouped) mesh.EndLayer(); }
        }

        bool HandleAverageSpeedMouseDown(MouseEventArgs e)
        {
            if (!DrawsAverageSpeed || e.Button != MouseButtons.Left) return false;
            SpeedMenu menu = GetAverageSpeedMenu();
            if (!menu.Bounds.Contains(e.Location)) return false;
            if (menu.Scale.Contains(e.Location))
            {
                FinishAverageSpeedEdit(true);
                _averageSpeedLog = !_averageSpeedLog;
                AverageSpeedStyleChanged();
            }
            else
                for (int i = 0; i < menu.Fields.Length; i++)
                    if (menu.Fields[i].Contains(e.Location)) { BeginAverageSpeedEdit(i); break; }
            return true;
        }

        double SpeedFieldValue(int field)
        {
            switch (field)
            {
                case 0: return -_averageSpeedLeft.Outer;
                case 1: return -_averageSpeedLeft.Inner;
                case 2: return _averageSpeedRight.Inner;
                default: return _averageSpeedRight.Outer;
            }
        }

        void BeginAverageSpeedEdit(int field)
        {
            FinishAverageSpeedEdit(true);
            if (_averageSpeedEditor == null)
            {
                _averageSpeedEditor = InlineEditor.Create(() => FinishAverageSpeedEdit(true), () => FinishAverageSpeedEdit(false));
                InputStyle.Apply(_averageSpeedEditor);
                _averageSpeedEditor.Leave += delegate { FinishAverageSpeedEdit(true); };
                Controls.Add(_averageSpeedEditor);
            }
            _averageSpeedEditField = field;
            string scaleSide = field <= 1 ? L.T("左侧", "left") : L.T("右侧", "right");
            string boundary = field == 1 || field == 2 ? L.T("内边界", "inner bound") : L.T("外边界", "outer bound");
            _averageSpeedEditor.AccessibleName = string.Format(L.T("平均速度偏差{0}{1}", "Average speed deviation, {0} {1}"), scaleSide, boundary);
            _averageSpeedEditor.Text = SpeedFieldValue(field).ToString("R", CultureInfo.InvariantCulture);
            PositionAverageSpeedEditor();
            _averageSpeedEditor.Visible = true;
            _averageSpeedEditor.BringToFront();
            _averageSpeedEditor.Focus();
            _averageSpeedEditor.SelectAll();
        }

        void PositionAverageSpeedEditor()
        {
            if (_averageSpeedEditor == null || _averageSpeedEditField < 0) return;
            SpeedMenu menu = GetAverageSpeedMenu();
            Rectangle bounds = menu.Fields[_averageSpeedEditField];
            _averageSpeedEditor.SetBounds(bounds.Left, bounds.Top, bounds.Width, InputStyle.BoxHeight);
        }

        void FinishAverageSpeedEdit(bool commit)
        {
            int field = _averageSpeedEditField;
            if (_averageSpeedEditor == null || field < 0) return;
            _averageSpeedEditField = -1;
            double limit = 0;
            bool accepted = commit && TrySpeedLimit(_averageSpeedEditor.Text, out limit);
            _averageSpeedEditor.Hide();
            if (!accepted || limit == Math.Abs(SpeedFieldValue(field))) return;
            bool left = field <= 1;
            bool innerField = field == 1 || field == 2;
            SpeedRange prior = left ? _averageSpeedLeft : _averageSpeedRight;
            double inner = innerField ? limit : prior.Inner;
            double outer = innerField ? prior.Outer : limit;
            if (inner >= outer) return;
            if (left) _averageSpeedLeft = new SpeedRange(inner, outer);
            else _averageSpeedRight = new SpeedRange(inner, outer);
            AverageSpeedStyleChanged();
        }
    }
}
