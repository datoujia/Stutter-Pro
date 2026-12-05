using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    /// <summary>通用单行文本输入框（改名、设置源行序等）；Value = 去首尾空格后的文本。</summary>
    class PromptForm : Form
    {
        readonly TextBox _text;

        public string Value { get; private set; }

        public PromptForm(string caption, string label, string initial)
        {
            Text = caption;
            ClientSize = new Size(Ui.S(380), Ui.S(140));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            Label l = new Label();
            l.Text = label;
            l.Location = new Point(16, 18);
            l.Size = new Size(348, 20);
            l.ForeColor = Ui.Text;
            Controls.Add(l);

            _text = new TextBox();
            _text.Location = new Point(16, 44);
            _text.Size = new Size(348, 23);
            _text.Text = initial;
            Controls.Add(_text);

            Button ok = new Button();
            ok.Text = L.T("保存", "Save");
            ok.Location = new Point(276, 96);
            ok.Size = new Size(78, 28);
            ok.FlatStyle = FlatStyle.Flat;
            ok.BackColor = Ui.SelectedBg;
            ok.ForeColor = Ui.Accent;
            ok.FlatAppearance.BorderColor = Ui.AccentBorder;
            ok.UseVisualStyleBackColor = false;
            ok.Click += delegate { Done(); };
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = L.T("取消", "Cancel");
            cancel.Location = new Point(186, 96);
            cancel.Size = new Size(78, 28);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.FlatAppearance.BorderColor = Ui.Border;
            cancel.BackColor = Ui.ButtonBg;
            cancel.ForeColor = Ui.Text;
            cancel.UseVisualStyleBackColor = false;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            Ui.Apply(this);
            InputStyle.Apply(_text);   // T121：统一输入框标准（9pt/BoxHeight/FixedSingle/AutoSize=false）
        }

        void Done()
        {
            Value = _text.Text.Trim();
            DialogResult = DialogResult.OK;
        }
    }

    /// <summary>多级拆分：把一段平均分成 MinParts~MaxParts 份（Count 为结果）。</summary>
    class SplitCountForm : Form
    {
        public const int MinParts = 2;
        public const int MaxParts = 64;

        readonly TextBox _box;
        readonly Button _ok;
        readonly Label _hint;

        public int Count = MinParts;

        public SplitCountForm()
        {
            Text = L.T("多级拆分", "Split Evenly");
            ClientSize = new Size(Ui.S(340), Ui.S(150));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            Label l = new Label();
            l.Text = L.T("平均分成", "Split into");
            l.Location = new Point(16, 20);
            l.Size = new Size(76, 23);
            l.ForeColor = Ui.Text;
            Controls.Add(l);

            _box = new TextBox();
            _box.Location = new Point(96, 17);
            _box.Size = new Size(70, 23);
            _box.Text = MinParts.ToString(CultureInfo.InvariantCulture);
            _box.TextAlign = HorizontalAlignment.Center;
            _box.MaxLength = 2;
            Controls.Add(_box);

            Label suffix = new Label();
            suffix.Text = L.T("份", "parts");
            suffix.Location = new Point(172, 20);
            suffix.Size = new Size(L.IsEnglish ? 42 : 24, 23);
            suffix.ForeColor = Ui.Text;
            Controls.Add(suffix);

            _hint = new Label();
            _hint.Text = L.T("只能填 ", "Enter a whole number from ") + MinParts + L.T(" ~ ", " to ") + MaxParts + L.T(" 的整数", ".");
            _hint.Location = new Point(16, 52);
            _hint.Size = new Size(300, 20);
            _hint.ForeColor = Ui.Subtle;
            Controls.Add(_hint);

            _ok = new Button();
            _ok.Text = L.T("确定", "OK");
            _ok.Location = new Point(236, 100);
            _ok.Size = new Size(78, 28);
            _ok.FlatStyle = FlatStyle.Flat;
            _ok.BackColor = Ui.SelectedBg;
            _ok.ForeColor = Ui.Accent;
            _ok.FlatAppearance.BorderColor = Ui.AccentBorder;
            _ok.UseVisualStyleBackColor = false;
            _ok.Click += delegate { Done(); };
            Controls.Add(_ok);

            Button cancel = new Button();
            cancel.Text = L.T("取消", "Cancel");
            cancel.Location = new Point(146, 100);
            cancel.Size = new Size(78, 28);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.FlatAppearance.BorderColor = Ui.Border;
            cancel.BackColor = Ui.ButtonBg;
            cancel.ForeColor = Ui.Text;
            cancel.UseVisualStyleBackColor = false;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = _ok;
            CancelButton = cancel;

            _box.KeyPress += delegate (object s, KeyPressEventArgs e)
            {
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
            };
            _box.TextChanged += delegate { ValidateInput(); };
            _box.SelectAll();

            ValidateInput();
            Ui.Apply(this);
            InputStyle.Apply(_box);   // 输入栏字体/高度和“基本参数”里的数字框一致
        }

        void ValidateInput()
        {
            // 粘贴/输入法也可能塞进非数字：直接清掉（清完不会再来一次，因为文本已经相等）
            string digits = "";
            foreach (char c in _box.Text) if (c >= '0' && c <= '9') digits += c;
            if (digits != _box.Text)
            {
                int pos = _box.SelectionStart;
                _box.Text = digits;
                _box.SelectionStart = Math.Min(pos, _box.Text.Length);
            }

            int n;
            bool ok = int.TryParse(digits, out n) && n >= MinParts && n <= MaxParts;
            _ok.Enabled = ok;
            // 禁用时连底色一起变灰，否则只是字变灰、看着还像能点
            _ok.BackColor = ok ? Ui.SelectedBg : Ui.ButtonBg;
            _ok.FlatAppearance.BorderColor = ok ? Ui.SelectedBg : Ui.ButtonBg;
            _ok.ForeColor = ok ? Ui.Accent : Ui.DisabledText;
            if (ok) Count = n;
            _hint.ForeColor = ok ? Ui.Subtle : Ui.Warn;
        }

        void Done()
        {
            int n;
            if (int.TryParse(_box.Text, out n) && n >= MinParts && n <= MaxParts)
            {
                Count = n;
                DialogResult = DialogResult.OK;
            }
        }
    }

    /// <summary>
    /// 按长度拆分：每份长度必须在 [0.001, 原长度) 内；余数放首段/尾段，
    /// 余数处理 = 并入 / 不并入 / 视余数长度而定（MergeMode 0/1/2）。
    /// </summary>
    class SplitLengthForm : Form
    {
        public double Part;
        public bool RemainderFirst;
        public int MergeMode = 2;      // 0 = 并入，1 = 不并入，2 = 视余数长度而定

        readonly double _maxLen;
        readonly TextBox _box;
        readonly Button _ok;
        readonly Label _hint;
        readonly RadioButton _last;
        readonly RadioButton _first;
        readonly RadioButton _merge;
        readonly RadioButton _keep;
        readonly RadioButton _auto;

        public SplitLengthForm(double maxLen)
        {
            _maxLen = maxLen;
            Text = L.T("按长度拆分", "Split by Length");
            ClientSize = new Size(Ui.S(400), Ui.S(240));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            Label l = new Label();
            l.Text = L.T("每份长度", "Part length");
            l.Location = new Point(16, 20);
            l.Size = new Size(76, 23);
            l.ForeColor = Ui.Text;
            Controls.Add(l);

            _box = new TextBox();
            _box.Location = new Point(96, 17);
            _box.Size = new Size(120, 23);
            _box.TextAlign = HorizontalAlignment.Center;
            _box.MaxLength = 12;
            Controls.Add(_box);

            _hint = new Label();
            _hint.Location = new Point(16, 50);
            _hint.Size = new Size(360, 20);
            _hint.Text = L.T("范围 [0.001, ", "Range [0.001, ") + SvEngine.NumLen(maxLen) + ")";
            _hint.ForeColor = Ui.Subtle;
            Controls.Add(_hint);

            Label lp = new Label();
            lp.Text = L.T("余数放", "Remainder at");
            lp.Location = new Point(16, 84);
            lp.Size = new Size(L.IsEnglish ? 88 : 70, 23);
            lp.ForeColor = Ui.Text;
            Controls.Add(lp);

            // 两组单选要分容器，否则整个窗体是一个组、互相会取消
            Panel posPanel = new Panel();
            posPanel.Location = new Point(L.IsEnglish ? 108 : 96, 82);
            posPanel.Size = new Size(260, 26);
            posPanel.BackColor = Ui.CardBg;
            Controls.Add(posPanel);

            _first = new RadioButton();
            _first.Text = L.T("首段", "Start");
            _first.AutoSize = true;
            _first.Location = new Point(0, 4);
            _first.ForeColor = Ui.Text;
            posPanel.Controls.Add(_first);

            _last = new RadioButton();
            _last.Text = L.T("尾段", "End");
            _last.AutoSize = true;
            _last.Location = new Point(84, 4);
            _last.ForeColor = Ui.Text;
            _last.Checked = true;
            posPanel.Controls.Add(_last);

            Label lm = new Label();
            lm.Text = L.T("余数处理", "Remainder");
            lm.Location = new Point(16, 118);
            lm.Size = new Size(76, 23);
            lm.ForeColor = Ui.Text;
            Controls.Add(lm);

            Panel mergePanel = new Panel();
            mergePanel.Location = new Point(96, 116);
            mergePanel.Size = new Size(290, 26);
            mergePanel.BackColor = Ui.CardBg;
            Controls.Add(mergePanel);

            _merge = new RadioButton();
            _merge.Text = L.T("并入", "Merge");
            _merge.AutoSize = true;
            _merge.Location = new Point(0, 4);
            _merge.ForeColor = Ui.Text;
            mergePanel.Controls.Add(_merge);

            _keep = new RadioButton();
            _keep.Text = L.T("不并入", "Keep separate");
            _keep.AutoSize = true;
            _keep.Location = new Point(74, 4);
            _keep.ForeColor = Ui.Text;
            mergePanel.Controls.Add(_keep);

            _auto = new RadioButton();
            _auto.Text = L.T("视余数而定", "Auto");
            _auto.AutoSize = true;
            _auto.Location = new Point(L.IsEnglish ? 182 : 158, 4);
            _auto.ForeColor = Ui.Text;
            _auto.Checked = true;
            mergePanel.Controls.Add(_auto);

            _ok = new Button();
            _ok.Text = L.T("确定", "OK");
            _ok.Location = new Point(306, 186);
            _ok.Size = new Size(78, 28);
            _ok.FlatStyle = FlatStyle.Flat;
            _ok.BackColor = Ui.SelectedBg;
            _ok.ForeColor = Ui.Accent;
            _ok.FlatAppearance.BorderColor = Ui.AccentBorder;
            _ok.UseVisualStyleBackColor = false;
            _ok.Click += delegate { Done(); };
            Controls.Add(_ok);

            Button cancel = new Button();
            cancel.Text = L.T("取消", "Cancel");
            cancel.Location = new Point(216, 186);
            cancel.Size = new Size(78, 28);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.FlatAppearance.BorderColor = Ui.Border;
            cancel.BackColor = Ui.ButtonBg;
            cancel.ForeColor = Ui.Text;
            cancel.UseVisualStyleBackColor = false;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = _ok;
            CancelButton = cancel;

            _box.KeyPress += delegate (object s, KeyPressEventArgs e)
            {
                if (char.IsControl(e.KeyChar)) return;
                if (char.IsDigit(e.KeyChar)) return;
                if ((e.KeyChar == '.' || e.KeyChar == ',') && _box.Text.IndexOf('.') < 0) return;
                e.Handled = true;
            };
            _box.TextChanged += delegate { ValidateInput(); };
            _box.SelectAll();

            ValidateInput();
            Ui.Apply(this);
            InputStyle.Apply(_box);
        }

        string Sanitize(string s)
        {
            StringBuilder sb = new StringBuilder();
            bool dot = false;
            foreach (char c in s)
            {
                if (c >= '0' && c <= '9') sb.Append(c);
                else if ((c == '.' || c == ',') && !dot) { sb.Append('.'); dot = true; }
            }
            return sb.ToString();
        }

        bool ParsePart(out double part)
        {
            part = 0;
            double v;
            if (!double.TryParse(_box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
            long p6 = (long)Math.Round(v * 1e6);
            long max6 = (long)Math.Round(_maxLen * 1e6);
            if (p6 < 1000) return false;          // 至少 0.001
            if (p6 >= max6) return false;         // 必须小于原长度
            part = p6 / 1e6;
            return true;
        }

        void ValidateInput()
        {
            string clean = Sanitize(_box.Text);
            if (clean != _box.Text)
            {
                int pos = _box.SelectionStart;
                _box.Text = clean;
                _box.SelectionStart = Math.Min(pos, clean.Length);
            }

            double p;
            bool ok = ParsePart(out p);
            _ok.Enabled = ok;
            _ok.BackColor = ok ? Ui.SelectedBg : Ui.ButtonBg;
            _ok.FlatAppearance.BorderColor = ok ? Ui.SelectedBg : Ui.ButtonBg;
            _ok.ForeColor = ok ? Ui.Accent : Ui.DisabledText;
            _hint.ForeColor = ok ? Ui.Subtle : Ui.Warn;
            if (ok) Part = p;
        }

        void Done()
        {
            double p;
            if (!ParsePart(out p)) return;
            Part = p;
            RemainderFirst = _first.Checked;
            MergeMode = _merge.Checked ? 0 : (_keep.Checked ? 1 : 2);
            DialogResult = DialogResult.OK;
        }
    }

    /// <summary>撤销步数上限（3~50，TrackBar 选择）。</summary>
    class UndoLimitForm : Form
    {
        public int Limit = 20;

        public UndoLimitForm(int current)
        {
            Text = L.T("撤销次数上限", "Undo Limit");
            ClientSize = new Size(Ui.S(340), Ui.S(160));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            Label cap = new Label();
            cap.Text = L.T("最多可撤销的步数", "Maximum undo steps");
            cap.Location = new Point(16, 14);
            cap.Size = new Size(240, 20);
            cap.ForeColor = Ui.Text;
            Controls.Add(cap);

            TrackBar bar = new ThemedTrackBar();
            bar.Minimum = 3;
            bar.Maximum = 50;
            bar.TickFrequency = 1;
            bar.SmallChange = 1;
            bar.LargeChange = 5;
            bar.Value = Math.Max(3, Math.Min(50, current));
            bar.Location = new Point(12, 38);
            bar.Size = new Size(310, 45);
            bar.BackColor = Ui.CardBg;
            Controls.Add(bar);

            Label val = new Label();
            val.Text = bar.Value + L.T(" 步", " steps");
            val.Location = new Point(16, 88);
            val.Size = new Size(120, 20);
            val.ForeColor = Ui.Text;
            Controls.Add(val);
            bar.ValueChanged += delegate { val.Text = bar.Value + L.T(" 步", " steps"); };

            Button ok = new Button();
            ok.Text = L.T("确定", "OK");
            ok.Location = new Point(236, 116);
            ok.Size = new Size(78, 28);
            ok.FlatStyle = FlatStyle.Flat;
            ok.BackColor = Ui.SelectedBg;
            ok.ForeColor = Ui.Accent;
            ok.FlatAppearance.BorderColor = Ui.AccentBorder;
            ok.UseVisualStyleBackColor = false;
            ok.DialogResult = DialogResult.OK;
            ok.Click += delegate { Limit = bar.Value; };
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = L.T("取消", "Cancel");
            cancel.Location = new Point(146, 116);
            cancel.Size = new Size(78, 28);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.FlatAppearance.BorderColor = Ui.Border;
            cancel.BackColor = Ui.ButtonBg;
            cancel.ForeColor = Ui.Text;
            cancel.UseVisualStyleBackColor = false;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;

            ValidateUndoValue(bar, ok);
            bar.ValueChanged += delegate { ValidateUndoValue(bar, ok); };
            Ui.Apply(this);
        }

        void ValidateUndoValue(TrackBar bar, Button ok)
        {
            Limit = bar.Value;
            ok.Enabled = bar.Value >= 3 && bar.Value <= 50;
        }
    }

    /// <summary>
    /// 从 .osu 导入 note：按键数把 x 换算成列号，可按时间区间只取一部分；
    /// 导入结果转成编辑器复制格式填回 note 框（和弦/长条的处理见界面说明）。
    /// </summary>
    class OsuImportForm : Form
    {
        readonly TextBox _path = new TextBox();
        readonly Label _info = new Label();
        readonly TextBox _from = new TextBox();
        readonly TextBox _to = new TextBox();
        readonly CheckBox _only = new CheckBox();
        readonly Label _count = new Label();

        List<NoteInfo> _notes = new List<NoteInfo>();
        int _keys = 4;
        string _version = "";
        string _title = "";

        public string NotesResult { get; private set; }

        public OsuImportForm(string initialPath)
        {
            Text = L.T("从 .osu 导入 note", "Import Notes from .osu");
            ClientSize = new Size(Ui.S(560), Ui.S(262));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            Label l1 = new Label();
            l1.Text = L.T("谱面文件", "Beatmap file");
            l1.Location = new Point(16, 18);
            l1.Size = new Size(L.IsEnglish ? 84 : 70, 20);
            Controls.Add(l1);

            int pathLeft = L.IsEnglish ? 104 : 92;
            _path.Location = new Point(pathLeft, 15);
            _path.Size = new Size(452 - pathLeft, 23);
            _path.ReadOnly = true;
            Controls.Add(_path);

            Button browse = NewButton(L.T("浏览…", "Browse…"), new Point(462, 14), new Size(82, 26));
            browse.Click += delegate { Browse(); };
            Controls.Add(browse);

            _info.Location = new Point(16, 50);
            _info.Size = new Size(530, 40);
            _info.ForeColor = Ui.Subtle;
            _info.Font = Ui.SmallFont;
            _info.Text = L.T("还没有选择文件。也可以直接把 .osu 拖到主窗口的 note 框里。", "Choose a beatmap file. You can also drop an .osu file into the Notes box.");
            Controls.Add(_info);

            Label l2 = new Label();
            l2.Text = L.T("时间范围 (ms)", "Range (ms)");
            l2.Location = new Point(16, 104);
            l2.Size = new Size(100, 20);
            Controls.Add(l2);

            _from.Location = new Point(120, 101);
            _from.Size = new Size(96, 23);
            _from.TextChanged += delegate { UpdateCount(); };
            Controls.Add(_from);

            Label l3 = new Label();
            l3.Text = "—";
            l3.Location = new Point(222, 104);
            l3.Size = new Size(16, 20);
            Controls.Add(l3);

            _to.Location = new Point(242, 101);
            _to.Size = new Size(96, 23);
            _to.TextChanged += delegate { UpdateCount(); };
            Controls.Add(_to);

            _only.Text = L.T("只导出该区间内的 note", "Limit to this time range");
            _only.Location = new Point(352, 103);
            _only.Size = new Size(190, 22);
            _only.Checked = true;
            _only.CheckedChanged += delegate { UpdateCount(); };
            Controls.Add(_only);

            _count.Location = new Point(16, 136);
            _count.Size = new Size(520, 22);
            _count.ForeColor = Ui.Accent;
            Controls.Add(_count);

            Label l4 = new Label();
            l4.Location = new Point(16, 160);
            l4.Size = new Size(530, 40);
            l4.ForeColor = Ui.Subtle;
            l4.Font = Ui.SmallFont;
            l4.Text = L.T("说明：和弦（同一时间的多个 note）会自动合并成一个变速节点；长条只取开头。\r\n导入后仍可在主界面手动改区间。", "Chords are treated as a single SV point. Only LN heads are used.\r\nYou can edit the intervals after importing.");
            Controls.Add(l4);

            Button ok = NewButton(L.T("导入", "Import"), new Point(380, 208), new Size(78, 28));
            ok.BackColor = Ui.SelectedBg;
            ok.ForeColor = Ui.Accent;
            ok.FlatAppearance.BorderColor = Ui.AccentBorder;
            ok.Click += delegate { DoOk(); };
            Controls.Add(ok);

            Button cancel = NewButton(L.T("取消", "Cancel"), new Point(466, 208), new Size(78, 28));
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;

            Ui.Apply(this);
            // T121：三个输入框统一走 InputStyle（先布局缩放、后字体/高度，避免二次缩放）
            InputStyle.Apply(_path);
            InputStyle.Apply(_from);
            InputStyle.Apply(_to);

            if (initialPath != null && File.Exists(initialPath)) LoadFile(initialPath);
        }

        static Button NewButton(string text, Point loc, Size size)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = loc;
            b.Size = size;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Ui.Border;
            b.BackColor = Ui.ButtonBg;
            b.ForeColor = Ui.Text;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        void Browse()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = L.T("osu! beatmap (*.osu)|*.osu|所有文件 (*.*)|*.*", "osu! beatmap (*.osu)|*.osu|All files (*.*)|*.*");
                d.Title = L.T("选择 .osu 文件", "Select an .osu File");
                if (d.ShowDialog(this) == DialogResult.OK) LoadFile(d.FileName);
            }
        }

        void LoadFile(string path)
        {
            try
            {
                _notes = OsuFile.ReadNotes(path, out _keys, out _version, out _title);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, L.T("读取失败：", "Could not read the beatmap: ") + ex.Message, L.T("错误", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            _path.Text = path;
            if (_notes.Count == 0)
            {
                _info.Text = L.T("这个文件里没有读到 note（不是 mania 谱面？）", "No notes found. Select an osu!mania beatmap.");
                _from.Text = "";
                _to.Text = "";
            }
            else
            {
                _info.Text = Path.GetFileName(path) + L.T("\r\n难度：", "\r\nDifficulty: ") + _version + L.T("   键数：", "   Keys: ") + _keys + L.T("   note：", "   Notes: ") + _notes.Count;
                int min = _notes.Min(q => q.Time);
                int max = _notes.Max(q => q.Time);
                _from.Text = min.ToString(CultureInfo.InvariantCulture);
                _to.Text = max.ToString(CultureInfo.InvariantCulture);
            }
            UpdateCount();
        }

        List<NoteInfo> Selected()
        {
            if (!_only.Checked)
                return new List<NoteInfo>(_notes);

            int a, b;
            if (!int.TryParse(_from.Text.Trim(), out a)) a = int.MinValue;
            if (!int.TryParse(_to.Text.Trim(), out b)) b = int.MaxValue;
            if (b < a) { int t = a; a = b; b = t; }
            return _notes.Where(q => q.Time >= a && q.Time <= b).ToList();
        }

        void UpdateCount()
        {
            List<NoteInfo> sel = Selected();
            int distinct = sel.Select(q => q.Time).Distinct().Count();
            if (_notes.Count == 0) { _count.Text = ""; return; }
            _count.Text = L.T("选中 ", "Selected: ") + sel.Count + L.T(" 个 note，其中 ", " notes, ") + distinct + L.T(" 个不同的时间（= ", " unique times (") +
                          Math.Max(0, distinct - 1) + L.T(" 个变速区间）", " SV intervals)");
        }

        /// <summary>至少 2 个不同的 note 时间（同一时间的多个 note 只算一个点）。</summary>
        internal static bool HasTwoTimes(List<NoteInfo> notes)
        {
            if (notes == null) return false;
            HashSet<int> times = new HashSet<int>();
            foreach (NoteInfo n in notes)
            {
                times.Add(n.Time);
                if (times.Count >= 2) return true;
            }
            return false;
        }

        void DoOk()
        {
            List<NoteInfo> sel = Selected();
            // 引擎要的是“至少 2 个不同的时间”（同一时间的多个 note 只算一个点）
            if (!HasTwoTimes(sel))
            {
                MessageBox.Show(this, L.T("至少要 2 个不同的 note 时间。", "At least two distinct note times are required."), L.T("提示", "Import Notes"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            NotesResult = OsuFile.ToEditorText(sel);
            DialogResult = DialogResult.OK;
        }
    }
}
