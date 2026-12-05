using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        Button _editRedLinesButton;

        void EditRedLines()
        {
            var chart = _beatmapPreview == null ? null : _beatmapPreview.Chart;
            if (chart == null || HasMappingEditor) return;
            using (var editor = new RedLineEditorForm(chart, delegate { return _beatmapPreview.TimeAtJudgeLine; }))
            {
                if (editor.ShowDialog(_editRedLinesButton.FindForm() ?? this) != DialogResult.OK) return;
                string error;
                if (!TryCommitChartEdit(chart, editor.EditedText, true, out error))
                    SetPatternEditStatus(error, true);
            }
        }
    }

    sealed class RedLineEditorForm : Form
    {
        const int MarginSize = 16, FieldLeft = 101, FieldWidth = 86, GroupGap = 8;
        const int TimingListWidth = 420, ActionWidth = 72;
        readonly OsuChart _chart;
        readonly Func<int> _currentTime;
        readonly List<RedLineEdit> _rows;
        readonly RedLineTimingList _list = new RedLineTimingList();
        readonly TextBox _bpm = new TextBox(), _offset = new TextBox(), _meter = new TextBox(), _volume = new TextBox();
        readonly ListBox _samples = new ListBox { IntegralHeight = false };
        readonly Panel _indices = new Panel(), _numberFrame = new Panel();
        readonly RadioButton _default = new RadioButton(), _custom1 = new RadioButton(), _numbered = new RadioButton(), _legacy = new RadioButton();
        readonly NumericUpDown _number = new NumericUpDown { Minimum = 2, Maximum = int.MaxValue,
            Value = 2, TextAlign = HorizontalAlignment.Right, ImeMode = ImeMode.Disable, AccessibleName = L.T("自定义样本编号", "Custom sample index") };
        readonly CheckBox _kiai = new CheckBox(), _barline = new CheckBox();
        readonly Label _error = new Label();
        readonly Button _time, _delete;
        RedLineEdit _selected;
        bool _sync, _changed;
        internal string EditedText { get; private set; }

        internal RedLineEditorForm(OsuChart chart, Func<int> currentTime)
        {
            _chart = chart;
            _currentTime = currentTime;
            _rows = chart.UninheritedPoints.Select(point => new RedLineEdit(point, 0)).ToList();
            Text = L.T("红线设置", "Red Line Settings");
            AutoScaleMode = AutoScaleMode.None;
            Font = Ui.UiFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = MaximizeBox = MinimizeBox = false;

            int sampleWidth = 84, indexWidth = 105, sampleRows = 4;
            bool showLegacyIndex = false;
            foreach (RedLineEdit row in _rows)
            {
                if (row.SampleSet < 0 || row.SampleSet > 3)
                {
                    sampleRows = 5;
                    sampleWidth = Math.Max(sampleWidth, WidthForLegacySample(row.SampleSet, 8));
                }
                if (row.SampleIndex < 0)
                {
                    showLegacyIndex = true;
                    indexWidth = Math.Max(indexWidth, WidthForLegacySample(row.SampleIndex, 22));
                }
            }
            int indexLeft = FieldLeft + sampleWidth + GroupGap;
            int timingLeft = indexLeft + indexWidth + GroupGap;
            int timingRight = timingLeft + TimingListWidth;

            AddField("BPM", _bpm, 16);
            AddField("Offset (ms)", _offset, 49);
            _time = AddButton(L.T("当前时间", "Playhead"), FieldLeft + FieldWidth + GroupGap, 46, ActionWidth,
                delegate { _offset.Text = RedLineEdit.Number(_currentTime()); });
            AddField(L.T("Meter (拍数)", "Meter"), _meter, 82);
            AddField(L.T("SampleSet", "Sample set"), _samples, 114);
            _samples.Width = sampleWidth;
            _samples.AccessibleName = L.T("样本组", "Sample set");
            _samples.Items.AddRange(new object[] { "Default", "Normal", "Soft", "Drum" });
            _indices.SetBounds(indexLeft, 113, indexWidth, showLegacyIndex ? 94 : 70);
            Controls.Add(_indices);
            BuildIndexChoice(_default, "Default", 0);
            BuildIndexChoice(_custom1, "Custom 1", 24);
            BuildIndexChoice(_numbered, "", 48);
            _numbered.AccessibleName = L.T("自定义样本编号", "Custom sample index");
            BuildIndexChoice(_legacy, "", 72);
            _numberFrame.SetBounds(20, 48, 72, 22);
            _numberFrame.Controls.Add(_number);
            _indices.Controls.Add(_numberFrame);
            _number.ValueChanged += delegate { ChoiceChanged(); };
            var volumeLabel = AddField("Volume (%)", _volume, 0);
            _kiai.Text = L.T("开启", "Enabled");
            var kiaiLabel = AddField("Kiai", _kiai, 0);
            var barlineLabel = AddField("Barline", _barline, 0);
            _barline.Text = L.T("显示首条小节线", "Show first barline");
            _barline.Width = 166;
            var heading = new Label { Text = L.T("Timing 列表", "Timing Points"), AutoSize = true };
            heading.Location = new Point(timingLeft, 15);
            Controls.Add(heading);
            _list.SetBounds(timingLeft, 40, TimingListWidth, 208);
            Controls.Add(_list);
            _list.ItemSelectionChanged += delegate(object sender, ListViewItemSelectionChangedEventArgs e)
            { if (e.IsSelected && !_sync) SelectRow((RedLineEdit)e.Item.Tag); };
            int openingTime = currentTime();
            RedLineEdit initial = _rows.OrderBy(r => r.Offset).LastOrDefault(r => r.Offset <= openingTime);
            AddButton(L.T("新增", "Add"), timingLeft, 258, ActionWidth, delegate { AddRow(); });
            _delete = AddButton(L.T("删除", "Delete"), timingLeft + ActionWidth + GroupGap, 258, ActionWidth, delegate { DeleteRow(); });
            _error.ForeColor = Ui.Warn;
            int okLeft = timingRight - 2 * ActionWidth - GroupGap;
            _error.SetBounds(MarginSize, 0, okLeft - MarginSize - GroupGap, 32);
            Controls.Add(_error);
            var ok = AddButton(L.T("确定", "OK"), okLeft, 0, ActionWidth, delegate { AcceptRows(); });
            AcceptButton = ok;
            var cancel = AddButton(L.T("取消", "Cancel"), timingRight - ActionWidth, 0, ActionWidth, delegate { DialogResult = DialogResult.Cancel; });
            CancelButton = cancel;
            foreach (TextBox box in new[] { _bpm, _offset, _meter, _volume })
            {
                box.ImeMode = ImeMode.Disable;
                box.TextAlign = HorizontalAlignment.Right;
                box.Enter += delegate { box.SelectAll(); };
                box.TextChanged += delegate { if (!_sync) _changed = true; };
                box.Leave += delegate { if (!_sync && _changed) SaveFields(); };
            }
            _samples.SelectedIndexChanged += delegate { ChoiceChanged(); };
            _barline.CheckedChanged += delegate { ChoiceChanged(); };
            _kiai.CheckedChanged += delegate { ChoiceChanged(); };
            Ui.Apply(this);
            InputStyle.ApplySpinner(_number, _numberFrame);
            foreach (TextBox box in new[] { _bpm, _offset, _meter, _volume }) InputStyle.Apply(box);
            int sampleBottom = _samples.Top + sampleRows * _samples.ItemHeight + _samples.Height - _samples.ClientSize.Height;
            _volume.Top = volumeLabel.Top = Math.Max(sampleBottom, _indices.Bottom) + Ui.S(9);
            _kiai.Top = kiaiLabel.Top = _volume.Top + Ui.S(30);
            _barline.Top = barlineLabel.Top = _kiai.Top + Ui.S(30);
            ok.Top = cancel.Top = _error.Top = Math.Max(_delete.Bottom, _barline.Bottom) + Ui.S(12);
            ClientSize = new Size(Ui.S(timingRight + MarginSize), _error.Bottom + Ui.S(MarginSize));
            RefreshList(initial ?? _rows.FirstOrDefault());
            Shown += delegate { if (_bpm.Enabled) { _bpm.Focus(); _bpm.SelectAll(); } };
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _sync = true;
            try
            {
                _list.SelectPoint(_selected);
                _list.FitHeader();
            }
            finally { _sync = false; }
        }

        void BuildIndexChoice(RadioButton radio, string label, int y)
        {
            radio.Text = label;
            radio.SetBounds(0, y, radio == _numbered ? 14 : _indices.Width, 22);
            _indices.Controls.Add(radio);
            radio.CheckedChanged += delegate { if (radio.Checked) ChoiceChanged(); };
        }

        void ChoiceChanged()
        {
            if (_sync) return;
            _changed = true;
            _number.Enabled = _numbered.Checked;
            SaveFields();
        }

        static string LegacySampleLabel(int value) { return L.T("原值 (", "Original (") + value + ")"; }

        static int WidthForLegacySample(int value, int padding)
        {
            int pixels = TextRenderer.MeasureText(LegacySampleLabel(value), Ui.UiFont, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            return (int)Math.Ceiling((pixels + Ui.S(padding)) / Ui.Scale);
        }

        Label AddField(string label, Control field, int y)
        {
            var caption = new Label { Text = label, TextAlign = ContentAlignment.MiddleLeft };
            caption.SetBounds(MarginSize, y, FieldLeft - MarginSize - 2, 24);
            Controls.Add(caption);
            field.SetBounds(FieldLeft, y, FieldWidth, 24);
            Controls.Add(field);
            return caption;
        }

        Button AddButton(string label, int x, int y, int width, Action click)
        {
            var button = new Button { Text = label };
            button.SetBounds(x, y, width, 28);
            button.Click += delegate { click(); };
            Controls.Add(button);
            return button;
        }

        bool SaveFields()
        {
            if (_selected == null || !_changed) return true;
            double oldOffset = _selected.Offset;
            string error;
            int sample = _samples.SelectedIndex == 4 ? _selected.Source.SampleSet : _samples.SelectedIndex;
            if (!_selected.TrySet(_bpm.Text, _offset.Text, _meter.Text, sample, _volume.Text,
                _kiai.Checked, _barline.Checked, out error))
            {
                _error.Text = error;
                return false;
            }
            _selected.SampleIndex = _default.Checked ? 0 : _custom1.Checked ? 1 : _numbered.Checked ? (int)_number.Value : _selected.Source.SampleIndex;
            _error.Text = "";
            _changed = false;
            _list.UpdatePoint(_selected);
            if (oldOffset != _selected.Offset && IsHandleCreated)
                BeginInvoke((Action)delegate
                {
                    if (IsDisposed) return;
                    _sync = true;
                    try { _list.LoadRows(_rows, _selected); }
                    finally { _sync = false; }
                });
            return true;
        }

        void SelectRow(RedLineEdit target)
        {
            if (!SaveFields())
            {
                _sync = true;
                _list.SelectPoint(_selected);
                _sync = false;
                return;
            }
            ShowPoint(target);
        }

        void RefreshList(RedLineEdit selected)
        {
            _sync = true;
            try { _list.LoadRows(_rows, selected); }
            finally { _sync = false; }
            ShowPoint(selected);
        }

        void ShowPoint(RedLineEdit selected)
        {
            _sync = true;
            try
            {
                _selected = selected;
                _changed = false;
                _error.Text = "";
                foreach (Control c in new Control[] { _bpm, _offset, _meter, _volume, _time, _samples, _indices, _barline, _kiai, _delete })
                    c.Enabled = selected != null;
                if (_samples.Items.Count > 4) _samples.Items.RemoveAt(4);
                _bpm.Text = selected == null ? "" : selected.DisplayBpm;
                _offset.Text = selected == null ? "" : RedLineEdit.Number(selected.Offset);
                _meter.Text = selected == null ? "" : RedLineEdit.Number(selected.Meter);
                _volume.Text = selected == null ? "" : RedLineEdit.Number(selected.Volume);
                if (selected != null && (selected.SampleSet < 0 || selected.SampleSet > 3))
                    _samples.Items.Add(LegacySampleLabel(selected.SampleSet));
                _samples.ClientSize = new Size(_samples.ClientSize.Width, _samples.Items.Count * _samples.ItemHeight);
                _samples.SelectedIndex = selected == null ? -1 : _samples.Items.Count == 5 ? 4 : selected.SampleSet;
                int index = selected == null ? 0 : selected.SampleIndex;
                _legacy.Visible = index < 0;
                _legacy.Text = index < 0 ? LegacySampleLabel(index) : "";
                _default.Checked = selected != null && index == 0;
                _custom1.Checked = selected != null && index == 1;
                _numbered.Checked = selected != null && index >= 2;
                _legacy.Checked = selected != null && index < 0;
                _number.Value = index >= 2 ? index : 2;
                _number.Enabled = _numbered.Checked;
                _barline.Checked = selected != null && (selected.Effects & 8) == 0;
                _kiai.Checked = selected != null && (selected.Effects & 1) != 0;
            }
            finally { _sync = false; }
        }

        void AddRow()
        {
            if (!SaveFields()) return;
            var row = new RedLineEdit(null, _currentTime());
            _rows.Add(row);
            RefreshList(row);
            _bpm.Focus();
            _bpm.SelectAll();
        }

        void DeleteRow()
        {
            if (_selected == null) return;
            int index = _list.SelectedIndices.Count == 0 ? 0 : _list.SelectedIndices[0];
            _rows.Remove(_selected);
            RefreshList(_rows.OrderBy(r => r.Offset).ElementAtOrDefault(Math.Max(0, Math.Min(index, _rows.Count - 1))));
        }

        void AcceptRows()
        {
            if (!SaveFields()) return;
            EditedText = OsuBeatmapExport.EditRedLines(_chart, _rows);
            DialogResult = DialogResult.OK;
        }
    }
}
