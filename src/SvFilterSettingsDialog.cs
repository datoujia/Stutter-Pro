using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed class SvFilterSettingsDialog : Form
    {
        sealed class SampleSetChoice
        {
            readonly string _name;
            internal readonly int? Value;
            internal SampleSetChoice(string name, int? value) { _name = name; Value = value; }
            public override string ToString() { return _name; }
        }

        readonly TextBox _multiplier, _volume;
        readonly ListBox _sampleSets;
        readonly RadioButton[] _sampleIndices;
        readonly RadioButton _numberedIndex;
        readonly NumericUpDown _sampleIndexNumber;
        readonly RadioButton _kiaiInherit, _kiaiOn, _kiaiOff;
        readonly CheckBox _includeLnTail;
        readonly Label _hint;
        internal SvFilterSettings Settings { get; private set; }

        internal SvFilterSettingsDialog(SvFilterSettings settings)
        {
            Text = L.T("滤镜设置", "Filter Settings");
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Ui.S(390), Ui.S(390));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;

            _multiplier = AddInput(L.T("SV 倍率", "SV multiplier"), settings.Multiplier.ToString("R", CultureInfo.InvariantCulture), 16, 0);
            GroupBox sampleSet = AddSampleGroup(L.T("样本组", "Sample set"), 16, 1);
            _sampleSets = new ListBox
            {
                AccessibleName = L.T("样本组", "Sample set"), Bounds = new Rectangle(12, 20, 152, 110), IntegralHeight = false,
                SelectionMode = SelectionMode.One, BorderStyle = BorderStyle.FixedSingle,
                BackColor = Ui.CardBg, ForeColor = Ui.Text
            };
            var sampleSets = new[] {
                new SampleSetChoice("Normal", 1), new SampleSetChoice("Soft", 2), new SampleSetChoice("Drum", 3),
                new SampleSetChoice(L.T("谱面默认", "Beatmap default"), 0), new SampleSetChoice(L.T("沿用原值", "Keep original"), null)
            };
            _sampleSets.Items.AddRange(sampleSets);
            _sampleSets.SelectedIndex = Array.FindIndex(sampleSets, choice => choice.Value == settings.SampleSet);
            sampleSet.Controls.Add(_sampleSets);
            GroupBox sampleIndex = AddSampleGroup(L.T("样本索引", "Sample index"), 198, 2);
            _sampleIndices = new[]
            {
                AddChoice(sampleIndex, "Default", 0, 0, settings.SampleIndex),
                AddChoice(sampleIndex, "Custom 1", 1, 1, settings.SampleIndex),
                AddChoice(sampleIndex, L.T("沿用原值", "Keep original"), 4, null, settings.SampleIndex)
            };
            bool numbered = settings.SampleIndex.GetValueOrDefault() >= 2;
            int numberLeft = L.IsEnglish ? 88 : 64;
            _numberedIndex = AddRadio(sampleIndex, L.T("编号", "Custom"), new Rectangle(12, 68, numberLeft - 15, 22), 2, numbered);
            var numberFrame = new Panel { Bounds = new Rectangle(numberLeft, 68, 168 - numberLeft, 22), BackColor = Ui.CardBg, TabIndex = 3 };
            _sampleIndexNumber = new NumericUpDown
            {
                AccessibleName = L.T("自定义样本索引编号", "Custom sample index"),
                Minimum = 2, Maximum = Math.Max(100, settings.SampleIndex.GetValueOrDefault()),
                Value = numbered ? settings.SampleIndex.Value : 2,
                TextAlign = HorizontalAlignment.Center, ImeMode = ImeMode.Disable, TabIndex = 0, Enabled = numbered,
                BackColor = Ui.CardBg, ForeColor = Ui.Text
            };
            numberFrame.Controls.Add(_sampleIndexNumber);
            sampleIndex.Controls.Add(numberFrame);
            _numberedIndex.CheckedChanged += delegate { _sampleIndexNumber.Enabled = _numberedIndex.Checked; };
            _volume = AddInput(L.T("音量（0–100）", "Volume (0–100)"), Format(settings.Volume), 212, 3);

            AddLabel("Kiai", 16, 248, 104, 22);
            var kiai = new Panel { Location = new Point(126, 244), Size = new Size(246, 30), TabIndex = 4 };
            _kiaiInherit = AddRadio(kiai, L.T("沿用", "Keep"), new Rectangle(0, 0, 76, 30), 0, !settings.Kiai.HasValue);
            _kiaiOn = AddRadio(kiai, L.T("开启", "On"), new Rectangle(79, 0, 76, 30), 1, settings.Kiai == true);
            _kiaiOff = AddRadio(kiai, L.T("关闭", "Off"), new Rectangle(158, 0, 76, 30), 2, settings.Kiai == false);
            Controls.Add(kiai);

            _includeLnTail = new CheckBox { Text = L.T("补偿计入 LN 尾", "Include LN tails in compensation"), Location = new Point(16, 282),
                Size = new Size(356, 24), TabIndex = 5, Checked = settings.IncludeLnTail };
            Controls.Add(_includeLnTail);
            _hint = AddLabel(L.T("音量留空时沿用原值。", "Leave volume blank to keep the original value."), 16, L.IsEnglish ? 308 : 316, 356, L.IsEnglish ? 36 : 24);
            _hint.ForeColor = Ui.Subtle;

            Button cancel = AddButton(L.T("取消", "Cancel"), 206, 6);
            cancel.DialogResult = DialogResult.Cancel;
            Button confirm = AddButton(L.T("确定", "OK"), 296, 7);
            confirm.BackColor = Ui.SelectedBg;
            confirm.ForeColor = Ui.Accent;
            confirm.Click += delegate { ConfirmSettings(); };
            AcceptButton = confirm;
            CancelButton = cancel;

            Ui.Apply(this);
            InputStyle.Apply(_multiplier);
            InputStyle.Apply(_volume);
            InputStyle.ApplySpinner(_sampleIndexNumber, numberFrame);
        }

        static string Format(int? value) { return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : ""; }

        TextBox AddInput(string label, string value, int y, int tab)
        {
            AddLabel(label, 16, y, 104, 22);
            var box = new TextBox { Location = new Point(126, y), Size = new Size(246, 22), Text = value,
                TextAlign = HorizontalAlignment.Center, TabIndex = tab, ImeMode = ImeMode.Disable, MaxLength = 32 };
            Controls.Add(box);
            return box;
        }

        Label AddLabel(string text, int x, int y, int width, int height)
        {
            var label = new Label { Text = text, Location = new Point(x, y), Size = new Size(width, height),
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = Ui.Text, AutoEllipsis = true };
            Controls.Add(label);
            return label;
        }

        GroupBox AddSampleGroup(string text, int x, int tab)
        {
            var group = new GroupBox { Text = text, Bounds = new Rectangle(x, 54, 176, 142), TabIndex = tab, ForeColor = Ui.Text };
            Controls.Add(group);
            return group;
        }

        static RadioButton AddChoice(Control parent, string text, int row, int? value, int? current)
        {
            RadioButton radio = AddRadio(parent, text, new Rectangle(12, 20 + 24 * row, 148, 22), row, value == current);
            radio.Tag = value;
            return radio;
        }

        static RadioButton AddRadio(Control parent, string text, Rectangle bounds, int tab, bool value)
        {
            var radio = new RadioButton { Text = text, Bounds = bounds, TabIndex = tab, Checked = value };
            parent.Controls.Add(radio);
            return radio;
        }

        static int? ReadChoice(RadioButton[] choices)
        {
            foreach (RadioButton choice in choices)
                if (choice.Checked) return (int?)choice.Tag;
            return null;
        }

        Button AddButton(string text, int x, int tab)
        {
            var button = new Button { Text = text, Location = new Point(x, 348), Size = new Size(78, 28), TabIndex = tab,
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, BackColor = Ui.CardBg, ForeColor = Ui.Text };
            button.FlatAppearance.BorderColor = Ui.Border;
            Controls.Add(button);
            return button;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _multiplier.Focus();
            _multiplier.SelectAll();
        }

        void ConfirmSettings()
        {
            double multiplier;
            int? volume;
            if (!double.TryParse(_multiplier.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out multiplier) ||
                !(multiplier > 0) || double.IsInfinity(multiplier))
            { ShowError(_multiplier, L.T("SV 倍率必须是有限正数", "SV multiplier must be a finite positive number.")); return; }
            if (!TryReadOptional(_volume, 100, out volume))
            { ShowError(_volume, L.T("音量必须留空或输入 0–100 的整数", "Leave volume blank or enter a whole number from 0 to 100.")); return; }
            var selectedSampleSet = _sampleSets.SelectedItem as SampleSetChoice;
            int? sampleSet = selectedSampleSet == null ? null : selectedSampleSet.Value;
            int? sampleIndex = _numberedIndex.Checked
                ? decimal.ToInt32(decimal.Round(_sampleIndexNumber.Value, MidpointRounding.AwayFromZero))
                : ReadChoice(_sampleIndices);
            bool? kiai = _kiaiInherit.Checked ? (bool?)null : _kiaiOn.Checked && !_kiaiOff.Checked;
            Settings = new SvFilterSettings(multiplier, sampleSet, sampleIndex, volume, kiai, _includeLnTail.Checked);
            DialogResult = DialogResult.OK;
            Close();
        }

        static bool TryReadOptional(TextBox box, int maximum, out int? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(box.Text)) return true;
            int parsed;
            if (!int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) || parsed < 0 || parsed > maximum)
                return false;
            value = parsed;
            return true;
        }

        void ShowError(TextBox box, string message)
        {
            _hint.Text = message;
            _hint.ForeColor = Ui.Warn;
            box.Focus();
            box.SelectAll();
        }
    }
}
