using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class BatchMappingSettingsForm : Form
    {
        const int CandidateRows = 61;
        const int RuleAreaExtra = 65 + CandidateRows;
        const int FormWidth = 734;
        const int SourceRowHeight = 29;
        readonly OsuChart _chart;
        readonly SvBatchSettings _displayedSettings;
        readonly CheckBox[] _noteChords;
        IList<double> _candidateBookmarks;
        readonly Timer _previewTimer = new Timer { Interval = 180 };
        TextBox _name;
        ComboBox _source;
        TextBox _start;
        TextBox _end;
        TextBox _pointPeriod;
        TextBox _millisecondPeriod;
        TextBox _snapTolerance;
        TextBox _tailCorrection;
        TextBox _lengthMs, _lengthMeasures;
        CheckBox _notes;
        CheckBox _lnEnds;
        CheckBox _bookmarks;
        readonly CheckBox[] _beatGrids = new CheckBox[16];
        CheckBox _snapNote;
        RadioButton _byCandidates;
        RadioButton _byMilliseconds;
        RadioButton _nextCandidate;
        RadioButton _fixedLength;
        RadioButton _milliseconds;
        RadioButton _measures;
        TrackBar _tailOffset;
        Label _tailOffsetLabel;
        Label _tailOffsetValue;
        Label _correctionLabel;
        Label _lengthLimit;
        Label _summary;
        Label _hint;
        Button _ok;
        Button _cancel;
        SvBatchGenerationResult _preview;
        bool _previewPending;
        string _previewError;
        string _commitError;
        Control _invalidInput;
        bool _submitting;
        bool _tailFollowsPeriod;
        bool _syncingTailOffset;
        bool _normalizingLength;
        bool _syncingNoteChords;
        bool _editedNoteChords;
        Keys _settingsPickerConsumedKey;

        public SvBatchGenerationResult Result { get; private set; }
        public string BatchName { get; private set; }
        internal Func<SvBatchGenerationResult, string, string> CommitRequested { get; set; }
        internal event Action PreviewUpdated;
        internal SvBatchGenerationResult CurrentPreview { get { return _preview; } }
        internal string DisplayName { get { return _name.Text.Trim(); } }
        internal string SelectedSourceId
        {
            get
            {
                PatternChoice source = _source == null ? null : FindPatternChoice(_source.Text);
                return source == null ? "" : source.Id;
            }
        }
        int HeaderReduction { get { return IsCompound ? SourceRowHeight : 0; } }
        SvBatchLengthUnit SelectedLengthUnit { get { return _measures.Checked ? SvBatchLengthUnit.Measures : SvBatchLengthUnit.Milliseconds; } }
        TextBox ActiveLengthBox { get { return _measures.Checked ? _lengthMeasures : _lengthMs; } }

        internal bool TryReadRange(out double start, out double end)
        {
            end = 0;
            return TryReadNumber(_start, out start) && start >= 0 && TryReadNumber(_end, out end) && end > start;
        }

        internal void SetPreviewRange(double start, double end)
        {
            _start.Text = TimeText(start);
            _end.Text = TimeText(end);
            RefreshPreview();
        }

        internal void RefreshPreviewNow() { RefreshPreview(); }

        internal void SetCandidateBookmarks(IList<double> bookmarks)
        {
            _candidateBookmarks = bookmarks;
            if (_byCandidates.Checked && _bookmarks.Checked) QueuePreview();
        }

        public BatchMappingSettingsForm(OsuChart chart, Doc project, bool compound, string sourceId, string batchName,
            double startMs, double endMs, SvBatchSettings initialSettings, bool editing,
            SvGradientSettings initialGradient = null, IList<double> bookmarks = null)
        {
            _chart = chart;
            _candidateBookmarks = bookmarks;
            _noteChords = new CheckBox[Math.Max(1, Math.Min(SvBatchSettings.MaxNoteKeys, chart == null ? 4 : chart.Keys))];
            _compoundProject = compound ? project : null;
            LoadPatternChoices(project);
            _displayedSettings = initialSettings == null ? new SvBatchSettings() : initialSettings.Clone();
            Text = IsCompound
                ? (editing ? L.T("编辑复合映射", "Edit Composite Mapping") : L.T("新建复合映射", "New Composite Mapping"))
                : (editing ? L.T("编辑批量映射", "Edit Batch Mapping") : L.T("新建批量映射", "New Batch Mapping"));
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Ui.S(FormWidth), Ui.S((IsCompound ? 630 : 363) + RuleAreaExtra - HeaderReduction));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            BackColor = Ui.CardBg;
            ForeColor = Ui.Text;
            Font = Ui.UiFont;

            Build(sourceId, batchName, startMs, endMs, _displayedSettings, editing);
            if (IsCompound) BuildGradientSettings(initialGradient);
            Ui.Apply(this);
            foreach (TextBox input in new[] { _name, _start, _end, _pointPeriod, _millisecondPeriod,
                _snapTolerance, _tailCorrection, _lengthMs, _lengthMeasures }) InputStyle.Apply(input);
            if (_source != null) _source.Font = InputStyle.BoxFont;
            if (IsCompound) StyleGradientSettings();
            AcceptButton = _ok;
            CancelButton = _cancel;
            InitializeResponsiveLayout();

            _name.TextChanged += delegate { _commitError = null; UpdateFeedback(); };
            if (_source != null) _source.TextChanged += delegate { QueuePreview(); };
            foreach (TextBox input in new[] { _start, _end, _pointPeriod, _millisecondPeriod, _snapTolerance, _tailCorrection })
                input.TextChanged += delegate { QueuePreview(); };
            foreach (TextBox input in new[] { _lengthMs, _lengthMeasures })
            {
                input.TextChanged += delegate { if (!_normalizingLength) QueuePreview(); };
                input.Leave += delegate { RefreshPreview(); NormalizeLength(input); };
            }
            foreach (CheckBox input in _beatGrids)
                input.CheckedChanged += delegate { QueuePreview(); };
            foreach (CheckBox input in _noteChords)
                input.CheckedChanged += delegate { NoteChordsChanged(); };
            _notes.Click += delegate { ToggleNoteChords(); };
            foreach (CheckBox input in new[] { _lnEnds, _bookmarks, _snapNote })
                input.CheckedChanged += delegate { QueuePreview(); };
            _tailOffset.ValueChanged += delegate
            {
                if (_syncingTailOffset) return;
                _tailFollowsPeriod = _tailOffset.Value == _tailOffset.Maximum;
                QueuePreview();
            };
            foreach (RadioButton input in new[] { _byMilliseconds, _fixedLength, _milliseconds, _measures })
                input.CheckedChanged += delegate { QueuePreview(); };
            _previewTimer.Tick += delegate { RefreshPreview(); };
            _ok.Click += delegate { Confirm(); };
            _cancel.Click += delegate { if (!Modal) Close(); };
            QueuePreview();
        }

        void Build(string sourceId, string batchName, double startMs, double endMs, SvBatchSettings settings, bool editing)
        {
            _nameCaption = AddLabel(this, L.T("名称", "Name"), 16, 16, 94, 22);
            _name = AddBox(this, L.T("名称", "Name"), batchName, 116, 16, 602, false, editing);
            if (!IsCompound)
            {
                _sourceCaption = AddLabel(this, L.T("源图案", "Source Pattern"), 16, 45, 94, 22);
                PatternChoice initial = _choices.Find(choice => choice.Id == sourceId);
                if (initial == null && !string.IsNullOrEmpty(sourceId))
                {
                    initial = new PatternChoice(sourceId, L.T("缺失源图案 · ", "Missing source pattern · ") + sourceId);
                    _choices.Insert(0, initial);
                }
                _source = AddPatternPicker(this, L.T("源图案", "Source Pattern"), 116, 45, 602);
                if (initial != null) _source.Text = initial.Label;
            }
            int rangeRow = 74 - HeaderReduction;
            _startCaption = AddLabel(this, L.T("开始（ms）", "Start (ms)"), 16, rangeRow, 94, 22);
            _start = AddBox(this, L.T("开始（ms）", "Start (ms)"), TimeText(startMs), 116, rangeRow, 210, true);
            _endCaption = AddLabel(this, L.T("结束（ms）", "End (ms)"), 408, rangeRow, 90, 22);
            _end = AddBox(this, L.T("结束（ms）", "End (ms)"), TimeText(endMs), 508, rangeRow, 210, true);

            var head = _headPanel = Add(this, new GroupBox { Text = L.T("头部规则", "Start Rule") }, 16, 111 - HeaderReduction, 380, 142 + RuleAreaExtra);
            _byCandidates = Add(head, new RadioButton { Text = L.T("按候选点", "Candidate points"), Checked = !settings.UseMillisecondPeriod }, 15, 22, 122, 24);
            AddLabel(head, L.T("周期长度", "Period"), 148, 22, 80, 22);
            _pointPeriod = AddBox(head, L.T("候选点周期长度", "Candidate points per period"), TimeText(settings.HeadPeriodPoints), 228, 22, 78, true);
            _notes = Add(head, new CheckBox { Text = L.T("Note 押数", "Note chords"), ThreeState = true, AutoCheck = false }, 30, 49, 102, 24);
            _lnEnds = Add(head, new CheckBox { Text = L.T("计入 LN 尾点", "Include LN tails"), Checked = settings.IncludeLnEnds }, 136, 49, 118, 24);
            _bookmarks = Add(head, new CheckBox { Text = L.T("谱面书签", "Bookmarks"), Checked = settings.UseBookmarks }, 264, 49, 98, 24);
            int initialChords = settings.UseNotes ? settings.NoteChordMask ?? AllNoteChords : 0;
            BuildCandidateChoices(head, L.T("Note 押数", "Note chords"), _noteChords, initialChords, 73);
            SyncNoteChordsParent();
            AddLabel(head, L.T("节拍细分", "Beat Snap Divisor"), 30, 115, 98, 22);
            BuildCandidateChoices(head, L.T("节拍细分", "Beat Snap Divisor"), _beatGrids, settings.BeatGridMask, 73 + CandidateRows);
            int millisecondRow = 131 + CandidateRows;
            _byMilliseconds = Add(head, new RadioButton { Text = L.T("按毫秒周期", "Period (ms)"), Checked = settings.UseMillisecondPeriod },
                15, millisecondRow, 150, 24);
            _millisecondPeriod = AddBox(head, L.T("毫秒周期长度", "Period in milliseconds"), TimeText(settings.HeadPeriodMs), 228, millisecondRow, 78, true);
            AddLabel(head, "ms", 314, millisecondRow, 45, 22);
            _snapNote = Add(head, new CheckBox { Text = L.T("就近吸附", "Snap to notes"), Checked = settings.SnapToNote }, 30, millisecondRow + 29, 97, 24);
            _snapTolerance = AddBox(head, L.T("Note 吸附范围（ms）", "Note snap tolerance (ms)"), TimeText(settings.SnapToleranceMs), 130, millisecondRow + 29, 65, true);
            AddLabel(head, L.T("ms 内的 note", "ms tolerance"), 202, millisecondRow + 29, 145, 22);

            var tail = _tailPanel = Add(this, new GroupBox { Text = L.T("尾部规则", "End Rule") }, 408, 111 - HeaderReduction, 310, 142 + RuleAreaExtra);
            _nextCandidate = Add(tail, new RadioButton { Checked = settings.Mode != SvBatchRuleMode.FixedLength }, 15, 23, 158, 25);
            _fixedLength = Add(tail, new RadioButton { Text = L.T("固定长度", "Fixed length"), Checked = settings.Mode == SvBatchRuleMode.FixedLength }, 177, 23, 117, 25);
            _tailFollowsPeriod = settings.TailCandidateOffset == 0;
            _tailOffsetLabel = AddLabel(tail, L.T("后续第", "End after"), 15, 55, 61, 23);
            _tailOffset = Add(tail, new ThemedTrackBar { AutoSize = false, Minimum = 1, Maximum = settings.HeadPeriodPoints,
                Value = _tailFollowsPeriod ? settings.HeadPeriodPoints : settings.TailCandidateOffset,
                TickStyle = TickStyle.None, AccessibleName = L.T("取头部后的第几个候选点", "Candidate points after the start") }, 76, 55, 134, 25);
            _tailOffsetValue = AddLabel(tail, "", 215, 55, 80, 23);
            _correctionLabel = AddLabel(tail, L.T("修正系数", "Length factor"), 15, 87, 82, 22);
            _tailCorrection = AddBox(tail, L.T("尾部修正系数", "End length factor"), TimeText(settings.TailCorrection), 103, 87, 100, true);
            var units = Add(tail, new Panel(), 15, 54, 280, 56);
            _milliseconds = Add(units, new RadioButton { Text = "ms", Checked = settings.LengthUnit == SvBatchLengthUnit.Milliseconds }, 0, 0, 76, 24);
            _lengthMs = AddBox(units, L.T("固定长度（ms）", "Fixed length (ms)"), TimeText(settings.LengthFor(SvBatchLengthUnit.Milliseconds)), 85, 0, 140, true);
            _measures = Add(units, new RadioButton { Text = L.T("小节", "Measures"), Checked = settings.LengthUnit == SvBatchLengthUnit.Measures }, 0, 29, 76, 24);
            _lengthMeasures = AddBox(units, L.T("固定长度（小节）", "Fixed length (measures)"), TimeText(settings.LengthFor(SvBatchLengthUnit.Measures)), 85, 29, 140, true);
            _lengthLimit = AddLabel(tail, "", 15, 112, 280, 52);
            _lengthLimit.ForeColor = Ui.Subtle;

            int footer = (IsCompound ? 528 : 261) + RuleAreaExtra - HeaderReduction;
            _summary = AddLabel(this, "", 16, footer, FormWidth - 32, 24);
            _summary.Font = Ui.BoldFont;
            _hint = AddLabel(this, "", 16, footer + 28, FormWidth - 32, 30);
            _cancel = Add(this, MakeButton(L.T("取消", "Cancel")), 552, footer + 62, 78, 28);
            _cancel.DialogResult = DialogResult.Cancel;
            _ok = Add(this, MakeButton(L.T("确定", "OK")), 640, footer + 62, 78, 28);
        }

        static void BuildCandidateChoices(Control parent, string name, CheckBox[] choices, int selected, int y)
        {
            const int labelWidth = 22;
            int width = Math.Min(labelWidth, 360 / choices.Length);
            for (int i = 0; i < choices.Length; i++)
            {
                string number = (i + 1).ToString(CultureInfo.InvariantCulture);
                int x = 14 + width * i;
                Add(parent, new Label { Text = number, TextAlign = ContentAlignment.MiddleCenter },
                    x - (labelWidth - width) / 2, y, labelWidth, 20);
                choices[i] = Add(parent, new CheckBox { AccessibleName = name + " " + number,
                    CheckAlign = ContentAlignment.MiddleCenter, Checked = (selected & (1 << i)) != 0 },
                    x, y + 20, width, 23);
            }
        }

        int AllNoteChords { get { return (1 << _noteChords.Length) - 1; } }

        int SelectedNoteChords()
        {
            int selected = 0;
            for (int i = 0; i < _noteChords.Length; i++)
                if (_noteChords[i].Checked) selected |= 1 << i;
            return selected;
        }

        void SyncNoteChordsParent()
        {
            int selected = SelectedNoteChords();
            _notes.CheckState = selected == 0 ? CheckState.Unchecked
                : selected == AllNoteChords ? CheckState.Checked : CheckState.Indeterminate;
        }

        void ToggleNoteChords()
        {
            bool selectAll = _notes.CheckState != CheckState.Checked;
            _syncingNoteChords = true;
            foreach (CheckBox choice in _noteChords) choice.Checked = selectAll;
            _syncingNoteChords = false;
            NoteChordsChanged();
        }

        void NoteChordsChanged()
        {
            if (_syncingNoteChords) return;
            _editedNoteChords = true;
            SyncNoteChordsParent();
            QueuePreview();
        }

        static string TimeText(double value) { return value.ToString("R", CultureInfo.InvariantCulture); }

        static T Add<T>(Control parent, T control, int x, int y, int width, int height) where T : Control
        {
            control.Bounds = new Rectangle(x, y, width, height);
            control.TabIndex = parent.Controls.Count;
            parent.Controls.Add(control);
            return control;
        }

        static Label AddLabel(Control parent, string text, int x, int y, int width, int height)
        {
            return Add(parent, new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft }, x, y, width, height);
        }

        static TextBox AddBox(Control parent, string label, string text, int x, int y, int width, bool numeric, bool readOnly = false)
        {
            var box = new TextBox { Text = text ?? "", AccessibleName = label, ReadOnly = readOnly, TabStop = !readOnly,
                BackColor = Ui.CardBg, ForeColor = Ui.Text };
            if (numeric)
            {
                box.ImeMode = ImeMode.Disable;
                box.TextAlign = HorizontalAlignment.Center;
                box.MaxLength = 32;
            }
            return Add(parent, box, x, y, width, 22);
        }

        static Button MakeButton(string text)
        {
            var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Ui.Bg,
                ForeColor = Ui.Text, UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderColor = Ui.Border;
            return button;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            TextBox first = _name.ReadOnly ? _start : _name;
            first.Focus();
            first.SelectAll();
            _previewTimer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _previewTimer.Stop();
            base.OnFormClosed(e);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (CloseOpenSettingsPicker(keyData))
            {
                _settingsPickerConsumedKey = code;
                return true;
            }
            if (code == _settingsPickerConsumedKey)
            {
                // One physical press may produce repeat messages after the list has closed.
                if ((message.LParam.ToInt64() & 0x40000000L) != 0) return true;
                _settingsPickerConsumedKey = Keys.None;
            }
            if (IsCompound && (keyData == Keys.Enter || keyData == Keys.Escape)
                && FinishGradientCellFromKeyboard(keyData == Keys.Enter))
            {
                _settingsPickerConsumedKey = code;
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (CloseOpenSettingsPicker(keyData)) return true;
            if (IsCompound && (keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab))
                && MoveGradientEditor(keyData != Keys.Tab)) return true;
            if (IsCompound && (keyData == Keys.Enter || keyData == Keys.Escape)
                && FinishGradientCellFromKeyboard(keyData == Keys.Enter)) return true;
            if ((keyData & Keys.KeyCode) == Keys.Enter && (keyData & Keys.Alt) == 0 && !_cancel.Focused)
            {
                if (IsCompound && _keyTable.Focused) return BeginGradientCellEdit(_keyTable.CurrentCell);
                Confirm();
                return true;
            }
            if ((keyData & Keys.KeyCode) == Keys.Escape && !Modal)
            {
                if (IsCompound && CancelGradientPick()) return true;
                Close();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        bool CloseOpenSettingsPicker(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code != Keys.Escape && (code != Keys.Enter || (keyData & Keys.Alt) != 0)) return false;
            ComboBox picker = OpenSettingsPicker();
            if (picker == null) return false;
            picker.DroppedDown = false;
            if (picker == _keyPattern && code == Keys.Enter) FinishGradientCellFromKeyboard(true);
            return true;
        }

        ComboBox OpenSettingsPicker()
        {
            foreach (ComboBox picker in new[] { _source, _keyPattern, _leftEdge, _rightEdge })
                if (picker != null && picker.DroppedDown) return picker;
            return null;
        }

        void QueuePreview()
        {
            bool byCandidates = _byCandidates.Checked;
            _notes.Enabled = _bookmarks.Enabled = _pointPeriod.Enabled = byCandidates;
            _lnEnds.Enabled = byCandidates && _notes.CheckState != CheckState.Unchecked;
            foreach (CheckBox input in _noteChords) input.Enabled = byCandidates;
            foreach (CheckBox input in _beatGrids) input.Enabled = byCandidates;
            _millisecondPeriod.Enabled = _snapNote.Enabled = !byCandidates;
            _snapTolerance.Enabled = !byCandidates && _snapNote.Checked;
            _nextCandidate.Text = byCandidates ? L.T("取后续候选点", "Later candidate") : L.T("取下一头部", "Next start");
            bool useLength = _fixedLength.Checked;
            bool showOffset = byCandidates && !useLength;
            _tailOffsetLabel.Visible = _tailOffsetValue.Visible = _tailOffset.Visible = showOffset;
            _correctionLabel.Top = _tailCorrection.Top = Ui.S(showOffset ? 87 : 55);
            _tailCorrection.Visible = _correctionLabel.Visible = !useLength;
            _lengthLimit.Visible = _milliseconds.Parent.Visible = useLength;
            _lengthMs.Enabled = useLength && _milliseconds.Checked;
            _lengthMeasures.Enabled = useLength && _measures.Checked;
            _lengthLimit.Text = "";
            int period;
            if (TryReadPointPeriod(out period))
            {
                int offset = _tailFollowsPeriod ? period : Math.Min(period, _tailOffset.Value);
                _syncingTailOffset = true;
                _tailOffset.Maximum = period;
                _tailOffset.Value = offset;
                _syncingTailOffset = false;
            }
            _tailOffsetValue.Text = _tailOffset.Value.ToString(CultureInfo.InvariantCulture) + L.T(" 点", " pts");
            _preview = null;
            _previewError = null;
            _commitError = null;
            _invalidInput = null;
            _previewPending = true;
            _summary.Text = L.T("候选点 —    生成 —    跳过 —", "Candidates —    Generated —    Skipped —");
            _previewTimer.Stop();
            if (Visible) _previewTimer.Start();
            UpdateFeedback();
        }

        void RefreshPreview()
        {
            _previewTimer.Stop();
            if (!_previewPending) return;
            _previewPending = false;
            _preview = null;
            _previewError = null;
            _invalidInput = null;
            double startMs, endMs;
            SvBatchSettings settings;
            if (TryReadInputs(out startMs, out endMs, out settings) &&
                SvBatchGenerator.TryGenerate(_chart, startMs, endMs, settings, out _preview, out _previewError, _candidateBookmarks))
            {
                _summary.Text = string.Format(CultureInfo.InvariantCulture, L.T("候选点 {0}    生成 {1}    跳过 {2}", "Candidates {0}    Generated {1}    Skipped {2}"),
                    _preview.CandidateCount, _preview.Intervals.Count, _preview.SkippedCount);
                if (_fixedLength.Checked && !double.IsPositiveInfinity(_preview.FixedLengthLimit))
                {
                    string unit = _measures.Checked ? L.T(" 小节", " measures") : " ms";
                    _lengthLimit.Text = L.T("有效上限 ", "Effective limit: ") + _preview.FixedLengthLimit.ToString("G9", CultureInfo.InvariantCulture) + unit;
                    double entered;
                    if (TryReadNumber(ActiveLengthBox, out entered) && entered > _preview.FixedLengthLimit)
                        _lengthLimit.Text += L.T("，超出时按上限生成", ". Longer values use this limit.");
                }
                if (!ActiveLengthBox.Focused) NormalizeLength(ActiveLengthBox);
            }
            if (IsCompound) RefreshGradient();
            UpdateFeedback();
            if (PreviewUpdated != null) PreviewUpdated();
        }

        bool TryReadInputs(out double start, out double end, out SvBatchSettings settings)
        {
            end = 0;
            settings = _displayedSettings.Clone();

            if (!TryReadNumber(_start, out start) || start < 0) return Invalid(_start, L.T("开始时间必须是大于或等于 0 的有限数值。", "Start time must be finite and at least 0."));
            if (!TryReadNumber(_end, out end) || end <= start) return Invalid(_end, L.T("结束时间必须晚于开始时间。", "End time must be later than start time."));
            settings.UseMillisecondPeriod = _byMilliseconds.Checked;
            if (_editedNoteChords)
            {
                int selected = SelectedNoteChords();
                settings.UseNotes = selected != 0;
                settings.NoteChordMask = selected != 0 && selected != AllNoteChords ? (int?)selected : null;
            }
            settings.UseBookmarks = _bookmarks.Checked;
            settings.IncludeLnEnds = _lnEnds.Checked;
            settings.BeatGridMask = 0;
            for (int i = 0; i < _beatGrids.Length; i++)
                if (_beatGrids[i].Checked) settings.BeatGridMask |= 1 << i;
            if (!settings.UseMillisecondPeriod && !settings.UseNotes && !settings.UseBeatGrid && !settings.UseBookmarks)
                return Invalid(_notes, L.T("请至少勾选一种候选点来源。", "Select at least one source for candidate points."));

            int period;
            if (TryReadPointPeriod(out period)) settings.HeadPeriodPoints = period;
            else if (!settings.UseMillisecondPeriod) return Invalid(_pointPeriod, L.T("候选点周期长度必须为正整数。", "Enter a positive whole number of candidate points per period."));
            settings.TailCandidateOffset = _tailFollowsPeriod ? 0 : Math.Min(settings.HeadPeriodPoints, _tailOffset.Value);
            double value;
            if (TryReadNumber(_millisecondPeriod, out value) && value > 0) settings.HeadPeriodMs = value;
            else if (settings.UseMillisecondPeriod) return Invalid(_millisecondPeriod, L.T("毫秒周期长度必须为有限正数。", "Enter a finite positive period in milliseconds."));
            settings.SnapToNote = _snapNote.Checked;
            if (TryReadNumber(_snapTolerance, out value) && value >= 0) settings.SnapToleranceMs = value;
            else if (settings.UseMillisecondPeriod && settings.SnapToNote)
                return Invalid(_snapTolerance, L.T("Note 吸附范围必须为有限非负数。", "Note snap tolerance must be finite and at least 0."));
            settings.Mode = _fixedLength.Checked ? SvBatchRuleMode.FixedLength : SvBatchRuleMode.Adjacent;
            settings.LengthUnit = SelectedLengthUnit;
            if (TryReadNumber(_tailCorrection, out value) && value > 0 && value <= 1) settings.TailCorrection = value;
            else if (!_fixedLength.Checked) return Invalid(_tailCorrection, L.T("修正系数必须大于 0 且不大于 1。", "The length factor must be greater than 0 and at most 1."));
            TextBox activeLength = ActiveLengthBox;
            if (TryReadNumber(activeLength, out value) && value > 0) settings.Length = value;
            else if (_fixedLength.Checked) return Invalid(activeLength, L.T("固定长度必须是有限正数。", "Enter a finite positive fixed length."));
            else settings.Length = _displayedSettings.LengthFor(settings.LengthUnit);
            bool byMeasures = settings.LengthUnit == SvBatchLengthUnit.Measures;
            SvBatchLengthUnit otherUnit = byMeasures ? SvBatchLengthUnit.Milliseconds : SvBatchLengthUnit.Measures;
            if (!TryReadNumber(byMeasures ? _lengthMs : _lengthMeasures, out value) || value <= 0)
                value = _displayedSettings.LengthFor(otherUnit);
            settings.InactiveLength = value == SvBatchSettings.DefaultLength(otherUnit) ? (double?)null : value;
            return true;
        }

        bool TryReadPointPeriod(out int period)
        {
            return int.TryParse(_pointPeriod.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out period) && period > 0;
        }

        void NormalizeLength(TextBox input)
        {
            if (!_fixedLength.Checked || input != ActiveLengthBox || _preview == null
                || _preview.Settings.LengthUnit != SelectedLengthUnit || double.IsPositiveInfinity(_preview.FixedLengthLimit)) return;
            double entered;
            if (!TryReadNumber(input, out entered) || entered <= _preview.FixedLengthLimit) return;
            _normalizingLength = true;
            input.Text = TimeText(_preview.FixedLengthLimit);
            _normalizingLength = false;
        }

        static bool TryReadNumber(TextBox input, out double value)
        {
            return double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !double.IsNaN(value) && !double.IsInfinity(value);
        }

        bool Invalid(Control input, string error)
        {
            _invalidInput = input;
            _previewError = error;
            return false;
        }

        void UpdateFeedback()
        {
            string error = _previewError;
            bool hasIntervals = _preview != null && _preview.Intervals.Count > 0;
            if (!_previewPending && string.IsNullOrEmpty(error))
            {
                if (!hasIntervals) error = L.T("当前设置生成了 0 条映射，请调整范围或规则。", "No mappings were generated. Adjust the range or rules.");
                else if (string.IsNullOrWhiteSpace(_name.Text)) error = L.T("映射名称不能为空。", "Enter a mapping name.");
                else if (IsCompound) error = _gradientError;
                else if (SelectedSourceId.Length == 0)
                {
                    error = L.T("请选择下拉项或输入完整图案名。", "Select a pattern or enter its full name.");
                    _invalidInput = _source;
                }
            }
            _ok.Enabled = hasIntervals && string.IsNullOrEmpty(error);
            string message = string.IsNullOrEmpty(error) ? _commitError : error;
            _hint.Text = _previewPending ? L.T("正在计算生成结果…", "Generating preview…") : message ?? "";
            _hint.ForeColor = string.IsNullOrEmpty(message) ? Ui.Subtle : Ui.Warn;
            if (!_previewPending && string.IsNullOrEmpty(message) && IsCompound && _gradientFallbackCount > 0)
            {
                _hint.Text = L.T("外推越界，", "Extrapolation exceeded the supported range. ") + _gradientFallbackCount + L.T(" 条沿用最后有效图案。", " mappings use the last valid pattern.");
                _hint.ForeColor = Color.DarkGoldenrod;
            }
            _ok.BackColor = _ok.Enabled ? Ui.SelectedBg : Ui.Bg;
            _ok.ForeColor = _ok.Enabled ? Ui.Accent : Ui.Subtle;
            Ui.ApplyTheme(_ok);
            LayoutSettings();
        }

        void Confirm()
        {
            if (_submitting || Result != null) return;
            if (IsCompound) FinishGradientCellEdit(true);
            if (_previewPending) RefreshPreview();
            if (!_ok.Enabled)
            {
                Control input = _invalidInput;
                if (input == null && !_name.ReadOnly && string.IsNullOrWhiteSpace(_name.Text)) input = _name;
                if (input != null) input.Focus();
                TextBox box = input as TextBox;
                if (box != null) box.SelectAll();
                ComboBox picker = input as ComboBox;
                if (picker != null) picker.SelectAll();
                return;
            }
            string name = _name.Text.Trim();
            SvBatchGenerationResult result = _preview;
            if (CommitRequested != null)
            {
                _submitting = true;
                try { _commitError = CommitRequested(result, name); }
                finally { _submitting = false; }
                if (!string.IsNullOrEmpty(_commitError))
                {
                    UpdateFeedback();
                    return;
                }
            }
            BatchName = name;
            Result = result;
            DialogResult = DialogResult.OK;
            if (!Modal) Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _previewTimer.Dispose(); if (_sourceTip != null) _sourceTip.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
