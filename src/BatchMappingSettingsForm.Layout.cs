using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class BatchMappingSettingsForm
    {
        Panel _identityPanel, _ruleViewport, _resultPanel;
        GroupBox _headPanel, _tailPanel;
        TabControl _gradientTabs;
        Label _nameCaption, _sourceCaption, _startCaption, _endCaption;
        Label _periodCaption, _chordCaption, _gridCaption, _millisecondUnit, _snapUnit;
        ToolTip _sourceTip;
        bool _settingsLayoutReady, _settingsLayoutBusy;

        void InitializeResponsiveLayout()
        {
            _gradientTabs = Controls.OfType<TabControl>().FirstOrDefault();
            _identityPanel = new Panel { Dock = DockStyle.Top, BackColor = Ui.CardBg };
            _ruleViewport = new Panel { Dock = DockStyle.Fill, BackColor = Ui.CardBg, AutoScroll = true };
            _resultPanel = new Panel { Dock = DockStyle.Bottom, BackColor = Ui.CardBg };
            foreach (Control c in new Control[] { _nameCaption, _sourceCaption, _startCaption, _endCaption, _name, _source, _start, _end })
                if (c != null) _identityPanel.Controls.Add(c);
            _resultPanel.Controls.AddRange(new Control[] { _summary, _hint, _cancel, _ok });
            _ruleViewport.Controls.AddRange(new Control[] { _headPanel, _tailPanel });
            if (_gradientTabs != null)
            {
                _ruleViewport.Controls.Add(_gradientTabs);
                foreach (TabPage page in _gradientTabs.TabPages)
                { page.AutoScroll = true; page.AutoScrollMinSize = new Size(Ui.S(690), Ui.S(242)); }
            }
            Controls.Add(_ruleViewport); Controls.Add(_resultPanel); Controls.Add(_identityPanel);
            _resultPanel.BringToFront(); _identityPanel.BringToFront(); _ruleViewport.BringToFront();
            _identityPanel.TabIndex = 0; _ruleViewport.TabIndex = 1; _resultPanel.TabIndex = 2;
            _name.TabIndex = 0; if (_source != null) _source.TabIndex = 1; _start.TabIndex = 2; _end.TabIndex = 3;
            _headPanel.TabIndex = 0; _tailPanel.TabIndex = 1; if (_gradientTabs != null) _gradientTabs.TabIndex = 2;
            _byCandidates.TabIndex = 0; _byMilliseconds.TabIndex = 1; _pointPeriod.TabIndex = 2;
            _notes.TabIndex = 3; _lnEnds.TabIndex = 4; _bookmarks.TabIndex = 5;
            for (int i = 0; i < _noteChords.Length; i++) _noteChords[i].TabIndex = 6 + i;
            for (int i = 0; i < 16; i++) _beatGrids[i].TabIndex = 6 + _noteChords.Length + i;
            _millisecondPeriod.TabIndex = 40; _snapNote.TabIndex = 41; _snapTolerance.TabIndex = 42;
            _cancel.TabIndex = 0; _ok.TabIndex = 1;
            foreach (Label label in _headPanel.Controls.OfType<Label>()) label.Visible = false;
            _periodCaption = LayoutCaption(_headPanel, L.T("周期长度", "Period"));
            _chordCaption = LayoutCaption(_headPanel, L.T("押数", "Chord size"));
            _gridCaption = LayoutCaption(_headPanel, L.T("节拍细分", "Beat Snap Divisor"));
            _millisecondUnit = LayoutCaption(_headPanel, "ms");
            _snapUnit = LayoutCaption(_headPanel, L.T("ms 内的 note", "ms tolerance"));
            for (int i = 0; i < _noteChords.Length; i++)
            { _noteChords[i].Text = (i + 1).ToString(); _noteChords[i].CheckAlign = ContentAlignment.MiddleLeft; }
            for (int i = 0; i < _beatGrids.Length; i++)
            { _beatGrids[i].Text = (i + 1).ToString(); _beatGrids[i].CheckAlign = ContentAlignment.MiddleLeft; }
            _lengthLimit.AutoEllipsis = false;
            _hint.AutoEllipsis = false;
            _sourceTip = new ToolTip { InitialDelay = 400, ReshowDelay = 100, AutoPopDelay = 12000,
                BackColor = Ui.PanelBg, ForeColor = Ui.Text, ShowAlways = true };
            ConfigureFullNamePicker(_source);
            ConfigureFullNamePicker(_keyPattern);
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(Ui.S(560), Ui.S(300));
            Ui.ApplyTheme(this);
            _settingsLayoutReady = true;
            int workWidth = Screen.FromControl(this).WorkingArea.Width;
            int workHeight = Screen.FromControl(this).WorkingArea.Height;
            int initialWidth = Math.Min(Ui.S(780), Math.Max(Ui.S(540), workWidth - Ui.S(36)));
            bool initialNarrow = initialWidth < Ui.S(700);
            int initialHeight = IsCompound ? (initialNarrow ? 730 : 600) : (initialNarrow ? 520 : 320);
            if (L.IsEnglish) initialHeight += 30;
            ClientSize = new Size(initialWidth, Math.Min(Ui.S(initialHeight), Math.Max(Ui.S(260), workHeight - Ui.S(70))));
            Resize += delegate { LayoutSettings(); };
            LayoutSettings();
        }

        Label LayoutCaption(Control parent, string value)
        {
            var label = new Label { Text = value, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Ui.Subtle, Font = Ui.UiFont };
            parent.Controls.Add(label); return label;
        }

        void ConfigureFullNamePicker(ComboBox picker)
        {
            if (picker == null) return;
            Action refresh = delegate
            {
                _sourceTip.SetToolTip(picker, picker.Text);
                int longest = picker.Width;
                foreach (object item in picker.Items)
                    longest = Math.Max(longest, TextRenderer.MeasureText(item.ToString(), InputStyle.BoxFont).Width + Ui.S(30));
                picker.DropDownWidth = Math.Min(Screen.FromControl(picker).WorkingArea.Width - Ui.S(24), longest);
            };
            picker.TextChanged += delegate { refresh(); };
            picker.DropDown += delegate { refresh(); };
            picker.GotFocus += delegate { refresh(); };
            refresh();
        }

        static void Place(Control c, int x, int y, int w, int h)
        { if (c != null) c.Bounds = new Rectangle(Ui.S(x), Ui.S(y), Ui.S(Math.Max(0, w)), Ui.S(h)); }

        void LayoutSettings()
        {
            if (!_settingsLayoutReady || _settingsLayoutBusy || IsDisposed) return;
            _settingsLayoutBusy = true;
            Point scroll = _ruleViewport.AutoScrollPosition;
            _ruleViewport.SuspendLayout();
            _ruleViewport.AutoScrollPosition = Point.Empty;
            try
            {
                int logicalWidth = (int)Math.Floor(ClientSize.Width / Ui.Scale);
                bool narrow = logicalWidth < 700;
                int content = Math.Max(300, logicalWidth - 24);
                int numeric = Math.Max(106, (int)Math.Ceiling(TextRenderer.MeasureText("-123456.666667", InputStyle.BoxFont).Width / Ui.Scale) + 16);
                int nameWidth = IsCompound ? Math.Max(120, content - numeric * 2 - 16) : 120;
                int sourceWidth = Math.Max(120, content - nameWidth - numeric * 2 - 24);
                int firstRow = 27, rangeRow = 27;
                if (narrow && !IsCompound)
                {
                    sourceWidth = content - nameWidth - 8;
                    numeric = (content - 8) / 2;
                    rangeRow = 79;
                }
                Place(_nameCaption, 12, 5, nameWidth, 20); Place(_name, 12, firstRow, nameWidth, 22);
                if (!IsCompound)
                {
                    Place(_sourceCaption, 20 + nameWidth, 5, sourceWidth, 20);
                    Place(_source, 20 + nameWidth, firstRow, sourceWidth, 22);
                }
                int startX = narrow && !IsCompound ? 12 : logicalWidth - 20 - numeric * 2;
                Place(_startCaption, startX, rangeRow - 22, numeric, 20); Place(_start, startX, rangeRow, numeric, 22);
                Place(_endCaption, startX + numeric + 8, rangeRow - 22, numeric, 20); Place(_end, startX + numeric + 8, rangeRow, numeric, 22);
                _identityPanel.Height = Ui.S(rangeRow + 34);
                bool feedback = !string.IsNullOrEmpty(_hint.Text);
                _resultPanel.Height = Ui.S(feedback ? 69 : 43);
                Place(_summary, 12, 7, Math.Max(150, logicalWidth - 204), 26);
                Place(_cancel, logicalWidth - 180, 7, 78, 28); Place(_ok, logicalWidth - 90, 7, 78, 28);
                Place(_hint, 12, 37, logicalWidth - 24, 30);
                _hint.Visible = feedback;
                int bodyWidth = content - 18; // reserve the vertical scrollbar so layout never oscillates.
                int headWidth = narrow ? bodyWidth : Math.Max(400, (bodyWidth - 12) * 59 / 100);
                int tailWidth = narrow ? bodyWidth : bodyWidth - headWidth - 12;
                int headHeight = LayoutHead(headWidth);
                int tailHeight = LayoutTail(tailWidth);
                int ruleHeight;
                if (narrow)
                {
                    Place(_headPanel, 12, 4, headWidth, headHeight);
                    Place(_tailPanel, 12, headHeight + 16, tailWidth, tailHeight);
                    ruleHeight = headHeight + tailHeight + 28;
                }
                else
                {
                    int h = Math.Max(headHeight, tailHeight);
                    Place(_headPanel, 12, 4, headWidth, h); Place(_tailPanel, 24 + headWidth, 4, tailWidth, h);
                    ruleHeight = h + 16;
                }
                if (_gradientTabs != null)
                {
                    Place(_gradientTabs, 12, ruleHeight, bodyWidth, 265);
                    ruleHeight += 277;
                }
                _ruleViewport.AutoScrollMinSize = new Size(0, Ui.S(ruleHeight));
                foreach (TextBox input in new[] { _name, _start, _end, _pointPeriod, _millisecondPeriod, _snapTolerance, _tailCorrection, _lengthMs, _lengthMeasures })
                    input.Height = InputStyle.BoxHeight;
            }
            finally
            {
                _ruleViewport.ResumeLayout();
                _ruleViewport.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
                _settingsLayoutBusy = false;
            }
        }

        int LayoutHead(int w)
        {
            bool candidates = _byCandidates.Checked;
            int millisecondX = L.IsEnglish ? 144 : 124;
            Place(_byCandidates, 12, 25, millisecondX - 16, 26);
            Place(_byMilliseconds, millisecondX, 25, 124, 26);
            _periodCaption.Visible = _pointPeriod.Visible = candidates;
            int periodWidth = L.IsEnglish ? 56 : 72;
            Place(_periodCaption, w - 73 - periodWidth, 25, periodWidth, 26);
            Place(_pointPeriod, w - 68, 27, 56, 22);
            foreach (Control c in new Control[] { _notes, _lnEnds, _bookmarks, _chordCaption, _gridCaption }) c.Visible = candidates;
            foreach (CheckBox c in _noteChords) c.Visible = candidates;
            foreach (CheckBox c in _beatGrids) c.Visible = candidates;
            _millisecondPeriod.Visible = _snapNote.Visible = _snapTolerance.Visible = _millisecondUnit.Visible = _snapUnit.Visible = !candidates;
            if (!candidates)
            {
                _periodCaption.Visible = true;
                Place(_periodCaption, 12, 62, 72, 26); Place(_millisecondPeriod, 86, 64, 110, 22); Place(_millisecondUnit, 204, 62, 32, 26);
                Place(_snapNote, 12, 98, 118, 26); Place(_snapTolerance, 140, 100, 74, 22); Place(_snapUnit, 223, 98, Math.Max(95, w - 235), 26);
                return 138;
            }
            Place(_notes, 12, 58, 110, 26); Place(_lnEnds, 126, 58, 137, 26); Place(_bookmarks, w - 124, 58, 112, 26);
            int choicesLeft = L.IsEnglish ? 126 : 86;
            int chordColumns = Math.Max(1, (w - choicesLeft - 14) / 38);
            Place(_chordCaption, 12, 89, choicesLeft - 16, 26);
            for (int i = 0; i < _noteChords.Length; i++) Place(_noteChords[i], choicesLeft + i % chordColumns * 38, 89 + i / chordColumns * 28, 38, 26);
            int gridY = 94 + ((_noteChords.Length + chordColumns - 1) / chordColumns) * 28;
            Place(_gridCaption, 12, gridY, choicesLeft - 16, 26);
            int gridWidth = w - choicesLeft - 12;
            int columns = Math.Max(4, Math.Min(8, gridWidth / (L.IsEnglish ? 40 : 36)));
            int cell = gridWidth / columns;
            for (int i = 0; i < 16; i++) Place(_beatGrids[i], choicesLeft + i % columns * cell, gridY + i / columns * 30, cell, 26);
            return gridY + ((16 + columns - 1) / columns) * 30 + 10;
        }

        int LayoutTail(int w)
        {
            bool fixedLength = _fixedLength.Checked;
            Place(_nextCandidate, 12, 25, Math.Max(112, w / 2 - 12), 26);
            Place(_fixedLength, w / 2 + 4, 25, w / 2 - 16, 26);
            Panel units = (Panel)_milliseconds.Parent;
            units.Visible = fixedLength;
            _lengthLimit.Visible = fixedLength;
            bool offset = _byCandidates.Checked && !fixedLength;
            _tailOffsetLabel.Visible = _tailOffset.Visible = _tailOffsetValue.Visible = offset;
            _correctionLabel.Visible = _tailCorrection.Visible = !fixedLength;
            if (fixedLength)
            {
                Place(units, 12, 61, w - 24, 64);
                int unitWidth = L.IsEnglish ? 83 : 65;
                Place(_milliseconds, 0, 0, unitWidth, 26); Place(_lengthMs, unitWidth + 5, 2, w - unitWidth - 37, 22);
                Place(_measures, 0, 32, unitWidth, 26); Place(_lengthMeasures, unitWidth + 5, 34, w - unitWidth - 37, 22);
                Place(_lengthLimit, 12, 132, w - 24, 42);
                return 184;
            }
            if (offset)
            {
                int offsetSliderX = L.IsEnglish ? 86 : 74;
                Place(_tailOffsetLabel, 12, 63, offsetSliderX - 16, 26);
                int sliderY = ((ThemedTrackBar)_tailOffset).ThumbAlignedTop(_tailOffsetLabel, Ui.S(63));
                _tailOffset.SetBounds(Ui.S(offsetSliderX), sliderY, Ui.S(Math.Max(40, w - offsetSliderX - 68)), Ui.S(26));
                Place(_tailOffsetValue, w - 62, 63, 50, 26);
            }
            int y = offset ? 101 : 63;
            int correctionX = L.IsEnglish ? 112 : 104;
            Place(_correctionLabel, 12, y, correctionX - 20, 26);
            Place(_tailCorrection, correctionX, y + 2, Math.Max(60, w - correctionX - 12), 22);
            return y + 42;
        }
    }
}
