using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class BatchMappingSettingsForm
    {
        const int KeyPatternColumn = 0;
        const int KeyMemberColumn = 1;
        const int KeyTimeColumn = 2;
        const int KeyDeleteColumn = 3;
        readonly Doc _compoundProject;
        readonly List<PatternChoice> _choices = new List<PatternChoice>();
        TextBox _power, _keyIndex;
        ComboBox _leftEdge, _rightEdge, _keyPattern;
        DataGridView _keyTable;
        TrackBar _keySlider;
        Button _pickKey, _sortKeys;
        DataGridViewCell _gradientEditCell;
        DataGridViewRow _gradientPickRow;
        bool _syncingKey;
        string _gradientError;
        int _gradientFallbackCount;

        internal bool IsCompound { get { return _compoundProject != null; } }
        internal bool PickingGradientMember { get; private set; }
        internal int PickedGradientMember { get; private set; }
        internal SvGradientSettings CurrentGradient { get; private set; }
        internal IList<SvGradientMember> GradientMembers { get; private set; }
        internal event Action<double> LocateRequested;

        sealed class PatternChoice
        {
            public readonly string Id, Label;
            public PatternChoice(Sheet sheet, bool duplicate)
                : this(sheet.Id, duplicate ? sheet.Name + " · " + sheet.Id.Substring(0, Math.Min(8, sheet.Id.Length)) : sheet.Name)
            {
            }
            public PatternChoice(string id, string label)
            {
                Id = id;
                Label = label;
            }
            public override string ToString() { return Label; }
        }

        void LoadPatternChoices(Doc project)
        {
            var counts = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
            foreach (Sheet sheet in project.Sheets)
            {
                int count;
                counts.TryGetValue(sheet.Name, out count);
                counts[sheet.Name] = count + 1;
            }
            foreach (Sheet sheet in project.Sheets) _choices.Add(new PatternChoice(sheet, counts[sheet.Name] > 1));
            _choices.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Label, b.Label));
        }

        void BuildGradientSettings(SvGradientSettings initial)
        {
            PickedGradientMember = -1;

            var tabs = Add(this, new ThemedTabControl(), 16, 258 + RuleAreaExtra - HeaderReduction, FormWidth - 32, 265);
            var tab = new TabPage(L.T("渐变", "Gradient")) { BackColor = Ui.CardBg };
            tabs.TabPages.Add(tab);
            int powerX = L.IsEnglish ? 62 : 36;
            AddLabel(tab, L.T("幂", "Power"), 10, 8, powerX - 12, 22);
            _power = AddBox(tab, L.T("渐变幂", "Gradient power"), TimeText(initial == null ? 1 : initial.Power), powerX, 8, L.IsEnglish ? 60 : 76, true);
            AddLabel(tab, L.T("首关键条之前", "Before first key"), 125, 8, 94, 22);
            _leftEdge = AddEdgeChoice(tab, 220, initial == null ? SvGradientEdgeMode.Hold : initial.Before);
            AddLabel(tab, L.T("末关键条之后", "After last key"), 392, 8, 94, 22);
            _rightEdge = AddEdgeChoice(tab, 485, initial == null ? SvGradientEdgeMode.Hold : initial.After);

            _keyTable = Add(tab, new DataGridView
            {
                ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
                AllowUserToResizeRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.CellSelect,
                AccessibleName = L.T("关键 SV", "Key SVs"),
                BackgroundColor = Ui.CardBg, BorderStyle = BorderStyle.FixedSingle,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
            }, 10, 37, 663, 139);
            _keyTable.Columns.Add("Pattern", L.T("图案", "Pattern"));
            _keyTable.Columns.Add("Member", L.T("SV 条", "SV Bar"));
            _keyTable.Columns.Add("Time", L.T("首尾毫秒", "Start / End (ms)"));
            _keyTable.Columns.Add(new DataGridViewButtonColumn { Name = "Delete", HeaderText = "", Width = 65 });
            _keyTable.Columns[KeyMemberColumn].Width = 76;
            _keyTable.Columns[KeyTimeColumn].Width = 260;
            foreach (DataGridViewColumn column in _keyTable.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
            _keyTable.Columns[KeyPatternColumn].ToolTipText = L.T("单击图案格输入或下拉选择", "Click to type or select a pattern.");
            _keyTable.Columns[KeyMemberColumn].ToolTipText = L.T("单击输入条序", "Click to enter a bar number.");
            _keyTable.CellMouseClick += delegate(object sender, DataGridViewCellMouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && e.RowIndex >= 0 && IsGradientInputColumn(e.ColumnIndex))
                    BeginGradientCellEdit(_keyTable.Rows[e.RowIndex].Cells[e.ColumnIndex]);
            };
            _keyTable.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if ((e.KeyCode == Keys.F2 || e.KeyCode == Keys.Enter) && e.Modifiers == Keys.None
                    && BeginGradientCellEdit(_keyTable.CurrentCell))
                    e.Handled = e.SuppressKeyPress = true;
            };
            _keyTable.Scroll += delegate { PlaceGradientEditor(); };
            _keyTable.SizeChanged += delegate { PlaceGradientEditor(); };
            _keyTable.CellMouseDoubleClick += delegate(object sender, DataGridViewCellMouseEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex != KeyTimeColumn || _preview == null || LocateRequested == null) return;
                int index;
                if (!TryReadGradientIndex(_keyTable.Rows[e.RowIndex], out index) || index >= _preview.Intervals.Count) return;
                SvBatchInterval interval = _preview.Intervals[index];
                int split = TextRenderer.MeasureText(TimeText(interval.StartMs) + " –", _keyTable.Font).Width;
                LocateRequested(e.X < split ? interval.StartMs : interval.EndMs);
            };
            _keyTable.CellContentClick += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex != KeyDeleteColumn) return;
                if (e.RowIndex == _keyTable.Rows.Count - 1) return;
                if (_gradientPickRow == _keyTable.Rows[e.RowIndex]) CancelGradientPick();
                _keyTable.Rows.RemoveAt(e.RowIndex);
                GradientRowsChanged();
            };

            if (initial != null)
                foreach (SvGradientKey key in initial.Keys)
                    _keyTable.Rows.Add(FindChoiceById(key.SourceSheetId), key.Index + 1, null, L.T("删除", "Delete"));
            AddEmptyGradientRow();

            var indexLabel = AddLabel(tab, L.T("所选行条序", "Selected bar"), 10, 180, 84, 26);
            _keySlider = Add(tab, new ThemedTrackBar { AutoSize = false, Minimum = 1, Maximum = 1,
                TickStyle = TickStyle.None, AccessibleName = L.T("拖动设置所选行的 SV 条序", "Drag to set the SV bar number for the selected row.") }, 97, 181, 221, 24);
            ((ThemedTrackBar)_keySlider).AlignThumbWith(indexLabel);
            _keyTable.CurrentCellChanged += delegate { if (!_syncingKey) SyncKeySlider(); };
            _keySlider.ValueChanged += delegate
            {
                if (!_syncingKey && _keyTable.CurrentRow != null)
                    SetGradientCellValue(_keyTable.CurrentRow.Cells[KeyMemberColumn], _keySlider.Value, true);
            };
            _pickKey = Add(tab, MakeButton(L.T("在预览中选取", "Pick in Preview")), 332, 179, 119, 28);
            _pickKey.Click += delegate
            {
                FinishGradientCellEdit(true);
                if (PickingGradientMember) CancelGradientPick();
                else if (_keyTable.CurrentRow != null && _preview != null && _preview.Intervals.Count > 0)
                {
                    _gradientPickRow = _keyTable.CurrentRow;
                    PickingGradientMember = true;
                    _pickKey.Text = L.T("取消预览选取", "Cancel Picking");
                }
            };
            _sortKeys = Add(tab, MakeButton(L.T("按 SV 条排序", "Sort by SV Bar")), 464, 179, 110, 28);
            _sortKeys.Click += delegate { SortGradientRows(); };

            _keyPattern = AddPatternPicker(tab, L.T("关键 SV 图案", "Key SV pattern"), 10, 37, 160);
            _keyPattern.Visible = _keyPattern.TabStop = false;
            _keyIndex = InlineEditor.Create(() => FinishGradientCellFromKeyboard(true), () => FinishGradientCellFromKeyboard(false));
            _keyIndex.AccessibleName = L.T("关键 SV 条序", "Key SV bar number");
            _keyIndex.TabStop = false;
            tab.Controls.Add(_keyIndex);
            _keyIndex.Leave += delegate { FinishGradientCellEdit(true); };
            _keyPattern.Leave += delegate { FinishGradientCellEdit(true); };
            _keyPattern.SelectionChangeCommitted += delegate
            {
                FinishGradientCellEdit(true, _keyPattern.SelectedItem as PatternChoice);
            };
            _power.TextChanged += delegate { QueuePreview(); };
            _leftEdge.SelectedIndexChanged += delegate { QueuePreview(); };
            _rightEdge.SelectedIndexChanged += delegate { QueuePreview(); };
        }

        ComboBox AddEdgeChoice(Control parent, int x, SvGradientEdgeMode value)
        {
            int width = L.IsEnglish || x <= 400 ? 165 : 128;
            var box = Add(parent, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, x, 8, width, 22);
            box.Items.AddRange(new object[] { L.T("沿用最近关键 SV", "Keep nearest key SV"), L.T("沿用最近变化率", "Extend gradient") });
            box.SelectedIndex = (int)value;
            return box;
        }

        void StyleGradientSettings()
        {
            InputStyle.Apply(_power);
            _keyPattern.Font = _leftEdge.Font = _rightEdge.Font = InputStyle.BoxFont;
            _keyTable.Font = InputStyle.BoxFont;
            _keyTable.RowTemplate.Height = Ui.S(23);
            foreach (DataGridViewRow row in _keyTable.Rows) row.Height = _keyTable.RowTemplate.Height;
            _keyTable.Columns[KeyPatternColumn].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _keyTable.Columns[KeyPatternColumn].MinimumWidth = Ui.S(100);
        }

        ComboBox AddPatternPicker(Control parent, string label, int x, int y, int width)
        {
            var picker = Add(parent, new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, AccessibleName = label,
                AutoCompleteMode = AutoCompleteMode.Suggest, AutoCompleteSource = AutoCompleteSource.CustomSource,
                AutoCompleteCustomSource = new AutoCompleteStringCollection() }, x, y, width, 22);
            foreach (PatternChoice choice in _choices)
            {
                picker.Items.Add(choice);
                picker.AutoCompleteCustomSource.Add(choice.Label);
            }
            picker.DropDown += delegate { PopulatePatternChoices(picker); };
            return picker;
        }

        PatternChoice FindPatternChoice(string text)
        {
            string name = text.Trim();
            return _choices.Find(choice => string.Equals(choice.Label, name, StringComparison.CurrentCultureIgnoreCase));
        }

        void PopulatePatternChoices(ComboBox picker)
        {
            string text = picker.Text;
            string query = text.Trim();
            int start = picker.SelectionStart;
            int length = picker.SelectionLength;
            bool exact = FindPatternChoice(query) != null;
            picker.BeginUpdate();
            try
            {
                picker.Items.Clear();
                foreach (PatternChoice choice in _choices)
                    if (exact || choice.Label.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                        picker.Items.Add(choice);
                picker.Text = text;
                picker.Select(start, length);
            }
            finally { picker.EndUpdate(); }
        }

        PatternChoice FindChoiceById(string id)
        {
            return _choices.Find(choice => choice.Id == id) ?? new PatternChoice(id, L.T("源已删除", "Source deleted"));
        }

        static bool IsGradientInputColumn(int column)
        {
            return column == KeyPatternColumn || column == KeyMemberColumn;
        }

        void AddEmptyGradientRow()
        {
            int index = _keyTable.Rows.Add();
            DataGridViewRow row = _keyTable.Rows[index];
            row.Cells[KeyDeleteColumn] = new DataGridViewTextBoxCell();
            row.Cells[KeyPatternColumn].ToolTipText = L.T("单击输入或选择图案", "Click to type or select a pattern.");
            row.Cells[KeyMemberColumn].ToolTipText = L.T("单击输入 SV 条序", "Click to enter the SV bar number.");
        }

        bool BeginGradientCellEdit(DataGridViewCell cell)
        {
            if (cell == null || !IsGradientInputColumn(cell.ColumnIndex)) return false;
            FinishGradientCellEdit(true);
            _gradientEditCell = cell;
            _keyTable.CurrentCell = cell;
            string value = Convert.ToString(cell.Value, CultureInfo.InvariantCulture);
            bool pattern = cell.ColumnIndex == KeyPatternColumn;
            Control editor = pattern ? (Control)_keyPattern : _keyIndex;
            editor.Text = value;
            PlaceGradientEditor();
            if (_gradientEditCell == null) return false;
            editor.BringToFront();
            editor.Show();
            editor.Focus();
            if (pattern) _keyPattern.SelectAll();
            else _keyIndex.SelectAll();
            return true;
        }

        void PlaceGradientEditor()
        {
            DataGridViewCell cell = _gradientEditCell;
            if (cell == null) return;
            Rectangle rect = _keyTable.GetCellDisplayRectangle(cell.ColumnIndex, cell.RowIndex, true);
            if (rect.Height < _keyTable.RowTemplate.Height || rect.Width < Ui.S(30))
            {
                bool restoreFocus = _keyIndex.Focused || _keyPattern.ContainsFocus;
                FinishGradientCellEdit(false);
                if (restoreFocus) _keyTable.Focus();
                return;
            }
            rect.Offset(_keyTable.Location);
            bool pattern = cell.ColumnIndex == KeyPatternColumn;
            Control editor = pattern ? (Control)_keyPattern : _keyIndex;
            int height = pattern ? _keyPattern.PreferredHeight : Math.Min(InputStyle.BoxHeight, rect.Height);
            editor.SetBounds(rect.X, rect.Y + (rect.Height - height) / 2, rect.Width, height);
        }

        bool FinishGradientCellEdit(bool commit, PatternChoice selection = null)
        {
            DataGridViewCell cell = _gradientEditCell;
            if (cell == null) return false;
            _gradientEditCell = null;
            bool pattern = cell.ColumnIndex == KeyPatternColumn;
            Control editor = pattern ? (Control)_keyPattern : _keyIndex;
            string text = editor.Text.Trim();
            if (pattern) _keyPattern.DroppedDown = false;
            editor.Hide();
            if (commit && (selection != null || text != Convert.ToString(cell.Value, CultureInfo.InvariantCulture)))
            {
                object value = pattern ? selection ?? FindPatternChoice(text) : null;
                SetGradientCellValue(cell, value ?? (text.Length == 0 ? null : text));
            }
            return true;
        }

        bool FinishGradientCellFromKeyboard(bool commit)
        {
            if (!FinishGradientCellEdit(commit)) return false;
            _keyTable.Focus();
            return true;
        }

        bool MoveGradientEditor(bool backwards)
        {
            DataGridViewCell cell = _gradientEditCell;
            if (cell == null) return false;
            int next = cell.RowIndex * 2 + cell.ColumnIndex + (backwards ? -1 : 1);
            FinishGradientCellEdit(true);
            if (next >= 0 && next / 2 < _keyTable.Rows.Count)
                BeginGradientCellEdit(_keyTable.Rows[next / 2].Cells[next % 2]);
            else if (backwards) _rightEdge.Focus();
            else if (_keySlider.Enabled) _keySlider.Focus();
            else _sortKeys.Focus();
            return true;
        }

        void SetGradientCellValue(DataGridViewCell cell, object value, bool deferPreview = false)
        {
            if (Equals(cell.Value, value)) return;
            cell.Value = value;
            DataGridViewRow row = cell.OwningRow;
            if (value != null && row.Index == _keyTable.Rows.Count - 1)
            {
                row.Cells[KeyDeleteColumn] = new DataGridViewButtonCell { Value = L.T("删除", "Delete") };
                AddEmptyGradientRow();
            }
            if (deferPreview) QueuePreview();
            else GradientRowsChanged();
        }

        void GradientRowsChanged()
        {
            if (_previewPending) RefreshPreview();
            else
            {
                _commitError = null;
                RefreshGradient();
                UpdateFeedback();
                if (PreviewUpdated != null) PreviewUpdated();
            }
        }

        static bool TryReadGradientIndex(DataGridViewRow row, out int index)
        {
            string text = Convert.ToString(row.Cells[KeyMemberColumn].Value, CultureInfo.InvariantCulture);
            int oneBased;
            bool valid = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out oneBased) && oneBased > 0;
            index = valid ? oneBased - 1 : -1;
            return valid;
        }

        void SyncKeySlider()
        {
            int count = _preview == null ? 0 : _preview.Intervals.Count;
            int index;
            _syncingKey = true;
            try
            {
                _keySlider.Maximum = Math.Max(1, count);
                bool selected = _keyTable.CurrentRow != null;
                _keySlider.Value = selected && TryReadGradientIndex(_keyTable.CurrentRow, out index)
                    ? Math.Min(index + 1, _keySlider.Maximum) : 1;
                _keySlider.Enabled = selected && count > 1;
                _pickKey.Enabled = PickingGradientMember || (selected && count > 0);
            }
            finally { _syncingKey = false; }
        }

        void SortGradientRows()
        {
            FinishGradientCellEdit(true);
            DataGridViewCell current = _keyTable.CurrentCell;
            DataGridViewRow[] rows = _keyTable.Rows.Cast<DataGridViewRow>().OrderBy(row =>
            {
                int index;
                return TryReadGradientIndex(row, out index) ? index : int.MaxValue;
            }).ToArray();
            _syncingKey = true;
            try
            {
                _keyTable.Rows.Clear();
                _keyTable.Rows.AddRange(rows);
                if (current != null) _keyTable.CurrentCell = current;
            }
            finally { _syncingKey = false; }
            GradientRowsChanged();
        }

        internal bool CancelGradientPick()
        {
            if (!PickingGradientMember) return false;
            PickingGradientMember = false;
            _gradientPickRow = null;
            _pickKey.Text = L.T("在预览中选取", "Pick in Preview");
            SyncKeySlider();
            return true;
        }

        internal void PickGradientMember(int index)
        {
            DataGridViewRow row = _gradientPickRow;
            if (!CancelGradientPick()) return;
            FinishGradientCellEdit(true);
            if (row == null || row.DataGridView != _keyTable || _preview == null
                || index < 0 || index >= _preview.Intervals.Count) return;
            PickedGradientMember = index;
            _keyTable.CurrentCell = row.Cells[KeyMemberColumn];
            DataGridViewCell cell = _keyTable.CurrentCell;
            object previous = cell.Value;
            SetGradientCellValue(cell, index + 1);
            if (Equals(previous, cell.Value) && PreviewUpdated != null) PreviewUpdated();
            Activate();
            if (row.Cells[KeyPatternColumn].Value == null) BeginGradientCellEdit(row.Cells[KeyPatternColumn]);
        }

        void RefreshGradient()
        {
            _gradientFallbackCount = 0;
            _gradientError = "";
            CurrentGradient = null;
            GradientMembers = null;
            SyncKeySlider();
            int count = _preview == null ? 0 : _preview.Intervals.Count;
            var keys = new List<SvGradientKey>();
            var used = new HashSet<int>();
            for (int rowIndex = 0; rowIndex < _keyTable.Rows.Count - 1; rowIndex++)
            {
                DataGridViewRow row = _keyTable.Rows[rowIndex];
                var choice = row.Cells[KeyPatternColumn].Value as PatternChoice;
                int index;
                bool hasIndex = TryReadGradientIndex(row, out index);
                string time = "";
                if (hasIndex && index < count)
                {
                    SvBatchInterval interval = _preview.Intervals[index];
                    time = TimeText(interval.StartMs) + " – " + TimeText(interval.EndMs);
                }
                else if (hasIndex && count > 0) time = L.T("超出当前范围", "Out of range");
                row.Cells[KeyTimeColumn].Value = time;
                if (_gradientError.Length != 0) continue;

                string rowLabel = string.Format(L.T("关键 SV 表第 {0} 行", "Key SV row {0}: "), rowIndex + 1);
                if (choice == null) _gradientError = rowLabel + L.T("请选择图案或输入完整图案名。", "Select a pattern or enter its full name.");
                else if (!hasIndex || index >= count) _gradientError = rowLabel + L.T("请输入范围内的 SV 条序。", "Enter an SV bar number within the generated range.");
                else if (!used.Add(index)) _gradientError = rowLabel + L.T("的 SV 条序重复。", "This SV bar number is already used.");
                else keys.Add(new SvGradientKey(index, choice.Id));
            }
            if (count == 0 || _gradientError.Length != 0) return;
            double power;
            if (!TryReadNumber(_power, out power) || !(power > 0))
            { _gradientError = L.T("渐变的幂必须是有限正数。", "Gradient power must be finite and positive."); return; }
            var before = (SvGradientEdgeMode)_leftEdge.SelectedIndex;
            var after = (SvGradientEdgeMode)_rightEdge.SelectedIndex;
            IList<SvGradientMember> members;
            if (!SvGradientGenerator.TryGenerate(_compoundProject, count, keys,
                power, before, after, out members, out _gradientError)) return;
            CurrentGradient = new SvGradientSettings(power, before, after, keys);
            GradientMembers = members;
            foreach (SvGradientMember member in members)
                if (member.UsedFallback) _gradientFallbackCount++;
        }
    }
}
