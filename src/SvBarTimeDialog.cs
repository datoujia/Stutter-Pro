using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed class SvBarTimeDialog : Form
    {
        internal delegate bool CommitHandler(double start, double end, out bool changed, out string error);
        internal CommitHandler CommitRequested;
        internal event Action PreviewUpdated;
        readonly TextBox _startBox;
        readonly TextBox _endBox;
        readonly Label _hint;
        readonly Button _ok;
        readonly Button _apply;
        readonly Button _cancel;
        bool _submitting;
        bool _syncRange;

        public bool Committed { get; private set; }

        public SvBarTimeDialog(double startMs, double endMs)
        {
            Text = L.T("精确编辑长条起止时间", "Edit SV Bar Times");
            ClientSize = new Size(Ui.S(440), Ui.S(240));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;

            Label l1 = new Label();
            l1.Text = L.T("开始 Start（下端点，ms）", "Start (lower endpoint, ms)");
            l1.Location = new Point(16, 16);
            l1.Size = new Size(408, 24);
            l1.AutoSize = false;
            l1.AutoEllipsis = true;
            l1.TextAlign = ContentAlignment.MiddleLeft;
            l1.ForeColor = Ui.Text;
            Controls.Add(l1);

            Label l2 = new Label();
            l2.Text = L.T("结束 End（上端点，ms）", "End (upper endpoint, ms)");
            l2.Location = new Point(16, 78);
            l2.Size = new Size(408, 24);
            l2.AutoSize = false;
            l2.AutoEllipsis = true;
            l2.TextAlign = ContentAlignment.MiddleLeft;
            l2.ForeColor = Ui.Text;
            Controls.Add(l2);

            _startBox = new TextBox();
            _startBox.Location = new Point(16, 42);
            _startBox.Size = new Size(408, 23);
            _startBox.Text = startMs.ToString("R", CultureInfo.InvariantCulture);
            _startBox.TextAlign = HorizontalAlignment.Center;
            _startBox.MaxLength = 32;
            _startBox.ImeMode = ImeMode.Disable;
            _startBox.TabIndex = 0;
            Controls.Add(_startBox);

            _endBox = new TextBox();
            _endBox.Location = new Point(16, 104);
            _endBox.Size = new Size(408, 23);
            _endBox.Text = endMs.ToString("R", CultureInfo.InvariantCulture);
            _endBox.TextAlign = HorizontalAlignment.Center;
            _endBox.MaxLength = 32;
            _endBox.ImeMode = ImeMode.Disable;
            _endBox.TabIndex = 1;
            Controls.Add(_endBox);

            _hint = new Label();
            _hint.Text = L.T("下 Start / 上 End；单位 ms，不吸附、不取整", "Times are in milliseconds. Snapping and rounding are disabled.");
            _hint.Location = new Point(16, 136);
            _hint.Size = new Size(408, 34);
            _hint.AutoSize = false;
            _hint.AutoEllipsis = true;
            _hint.TextAlign = ContentAlignment.MiddleLeft;
            _hint.ForeColor = Ui.Subtle;
            _hint.Font = Ui.SmallFont;
            Controls.Add(_hint);

            _cancel = MakeButton(L.T("取消", "Cancel"), new Point(256, 194), new Size(78, 28));
            _cancel.TabIndex = 3;
            _cancel.DialogResult = DialogResult.Cancel;
            _cancel.Click += delegate { Close(); };
            Controls.Add(_cancel);

            _apply = MakeButton(L.T("应用", "Apply"), new Point(166, 194), new Size(78, 28));
            _apply.TabIndex = 2;
            _apply.Click += delegate { TryCommit(false); };
            Controls.Add(_apply);

            _ok = MakeButton(L.T("确定", "OK"), new Point(346, 194), new Size(78, 28));
            _ok.TabIndex = 4;
            _ok.Click += delegate { TryCommit(true); };
            Controls.Add(_ok);

            Ui.Apply(this);
            InputStyle.Apply(_startBox);
            InputStyle.Apply(_endBox);
            _startBox.BackColor = Ui.FieldBg;
            _startBox.ForeColor = Ui.Text;
            _endBox.BackColor = Ui.FieldBg;
            _endBox.ForeColor = Ui.Text;
            AcceptButton = _ok;
            CancelButton = _cancel;
            _startBox.TextChanged += delegate { OnRangeChanged(); };
            _endBox.TextChanged += delegate { OnRangeChanged(); };
            ValidateInput(false);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            // Enter（含可选 Ctrl+Enter）即使 OK 被禁用也先走校验：
            // 非法时显示原因并聚焦出错字段，不提交；合法才进入 TryCommit。
            if ((key == Keys.Enter || key == Keys.Return) && (keyData & Keys.Alt) == 0)
            {
                TryEnterCommit();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        void TryEnterCommit()
        {
            if (_submitting) return;
            double start, end;
            string error;
            TextBox errorBox;
            if (!ValidateInput(out start, out end, out error, out errorBox))
            {
                ValidateInput(true);
                FocusErrorBox(errorBox);
                return;
            }
            TryCommit(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _startBox.Focus();
            _startBox.SelectAll();
        }

        static Button MakeButton(string text, Point location, Size size)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = location;
            b.Size = size;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Ui.Border;
            b.BackColor = Ui.ButtonBg;
            b.ForeColor = Ui.Text;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        internal bool TryReadRange(out double start, out double end)
        {
            string error;
            TextBox errorBox;
            return ValidateInput(out start, out end, out error, out errorBox);
        }

        internal void SetPreviewRange(double start, double end)
        {
            _syncRange = true;
            try
            {
                _startBox.Text = start.ToString("R", CultureInfo.InvariantCulture);
                _endBox.Text = end.ToString("R", CultureInfo.InvariantCulture);
            }
            finally { _syncRange = false; }
            OnRangeChanged();
        }

        void OnRangeChanged()
        {
            if (_syncRange) return;
            ValidateInput(false);
            if (PreviewUpdated != null) PreviewUpdated();
        }

        bool ValidateInput(out double start, out double end, out string error, out TextBox errorBox)
        {
            start = 0; end = 0; error = ""; errorBox = null;
            string s = _startBox.Text == null ? "" : _startBox.Text.Trim();
            string e = _endBox.Text == null ? "" : _endBox.Text.Trim();
            if (s.Length == 0) { error = L.T("开始时间不能为空", "Enter a start time."); errorBox = _startBox; return false; }
            if (e.Length == 0) { error = L.T("结束时间不能为空", "Enter an end time."); errorBox = _endBox; return false; }
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out start))
            { error = L.T("开始时间格式无效", "Enter a valid start time."); errorBox = _startBox; return false; }
            if (!double.TryParse(e, NumberStyles.Float, CultureInfo.InvariantCulture, out end))
            { error = L.T("结束时间格式无效", "Enter a valid end time."); errorBox = _endBox; return false; }
            if (!Finite(start)) { error = L.T("开始时间必须是有限值", "Start time must be finite."); errorBox = _startBox; return false; }
            if (!Finite(end)) { error = L.T("结束时间必须是有限值", "End time must be finite."); errorBox = _endBox; return false; }
            if (start < 0) { error = L.T("开始时间必须 >= 0", "Start time must be at least 0."); errorBox = _startBox; return false; }
            if (!(end > start)) { error = L.T("Start 必须早于 End（上端 End > 下端 Start）", "End time must be later than start time."); errorBox = _endBox; return false; }
            return true;
        }

        void ValidateInput(bool showError)
        {
            double s, e;
            string error;
            TextBox errorBox;
            bool ok = ValidateInput(out s, out e, out error, out errorBox);
            _ok.Enabled = ok;
            _apply.Enabled = ok;
            _ok.BackColor = ok ? Ui.SelectedBg : Ui.ButtonBg;
            _ok.FlatAppearance.BorderColor = ok ? Ui.SelectedBg : Ui.ButtonBg;
            _ok.ForeColor = ok ? Ui.Accent : Ui.DisabledText;
            if (ok)
            {
                _hint.Text = L.T("下 Start / 上 End；单位 ms，不吸附、不取整", "Times are in milliseconds. Snapping and rounding are disabled.");
                _hint.ForeColor = Ui.Subtle;
            }
            else
            {
                _hint.Text = error;
                _hint.ForeColor = Ui.Warn;
            }
        }

        void FocusErrorBox(TextBox box)
        {
            if (box == null) return;
            box.Focus();
            box.SelectAll();
        }

        void TryCommit(bool close)
        {
            if (_submitting || CommitRequested == null) return;
            double start, end;
            string error = "";
            TextBox errorBox;
            if (!ValidateInput(out start, out end, out error, out errorBox))
            {
                ValidateInput(true);
                FocusErrorBox(errorBox);
                return;
            }
            _submitting = true;
            try
            {
                bool changed;
                if (!CommitRequested(start, end, out changed, out error))
                {
                    _hint.Text = string.IsNullOrEmpty(error) ? L.T("提交失败", "Could not update the SV bar.") : error;
                    _hint.ForeColor = Ui.Warn;
                    return;
                }
                Committed |= changed;
                if (close) { DialogResult = DialogResult.OK; Close(); }
                else
                {
                    _hint.Text = changed ? L.T("已应用", "Changes applied.") : L.T("起止时间未变化", "The start and end times are unchanged.");
                    _hint.ForeColor = Ui.Subtle;
                }
            }
            finally
            {
                _submitting = false;
            }
        }
    }
}
