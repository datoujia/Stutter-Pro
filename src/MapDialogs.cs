using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace StutterPro
{
    // ======================================================================
    // 映射规则相关的小对话框（2026-10-22）
    //   RulePickForm   生成映射表时先选规则
    //   DropFrameForm  掉帧的参数（模式 / 顺序 / 两组数值 + 拖动条）
    //   LinearForm     一次函数的参数（长度 / SV 两边可分别勾选，a / b + 拖动条）
    //   ExpForm        指数拆分的参数（方向 / 次数 / 底数 / 删去末段）
    // 参数编码见各自 MapRule 的 Encode/Decode。
    // ======================================================================
    class RulePickForm : Form
    {
        public string SelectedId = "keep";
        readonly List<RadioButton> _radios = new List<RadioButton>();

        public RulePickForm()
        {
            Text = L.T("生成映射表", "Generate Mapping Table");
            ClientSize = new Size(Ui.S(360), Ui.S(220));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            Label tip = new Label();
            tip.Text = L.T("变换规则：", "Rule:");
            tip.Location = new Point(16, 14);
            tip.Size = new Size(320, 22);
            tip.ForeColor = Ui.Text;
            Controls.Add(tip);

            int y = 44;
            foreach (MapRule r in MapRules.All)
            {
                string id = r.Id;
                RadioButton rb = new RadioButton();
                rb.Text = r.Name;
                rb.AutoSize = true;
                rb.Location = new Point(28, y);
                rb.Checked = id == "keep";
                rb.CheckedChanged += delegate (object s, EventArgs e)
                {
                    RadioButton me = (RadioButton)s;
                    if (me.Checked) SelectedId = id;
                };
                Controls.Add(rb);
                _radios.Add(rb);
                y += 28;
            }

            Button ok = new Button();
            ok.Text = L.T("确定", "OK");
            ok.Location = new Point(178, 170);
            ok.Size = new Size(78, 28);
            ok.FlatStyle = FlatStyle.Flat;
            ok.BackColor = Ui.SelectedBg;
            ok.ForeColor = Ui.Accent;
            ok.FlatAppearance.BorderColor = Ui.AccentBorder;
            ok.UseVisualStyleBackColor = false;
            ok.DialogResult = DialogResult.OK;
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = L.T("取消", "Cancel");
            cancel.Location = new Point(266, 170);
            cancel.Size = new Size(78, 28);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.BackColor = Ui.ButtonBg;
            cancel.ForeColor = Ui.Text;
            cancel.FlatAppearance.BorderColor = Ui.Border;
            cancel.UseVisualStyleBackColor = false;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            Ui.Apply(this);
        }
    }

    // ======================================================================
    // 掉帧参数
    //
    // 左侧：高速段在前 / 低速段在前
    // 中间：按两组 SV 数值 / 按一组长度占比+SV 数值
    // 右侧：对应输入（数字框 + 拖动条），范围取所有源数据的交集；
    //       拖动条把开边界往内收 0.01，手动输入可以更贴近边界。
    // ======================================================================
    class DropFrameForm : Form
    {
        readonly List<double[]> _src;
        readonly string _initial;

        Panel _pOrder, _pMode, _panelA, _panelB, _lenPanel;
        RadioButton _rHi, _rLo, _rSv, _rLen, _rAbs, _rRel;

        TextBox _hiBox, _loBox, _lenBox, _svBox;
        TrackBar _hiBar, _loBar, _lenBar, _svBar;
        Label _hiHint, _loHint, _lenHint, _svHint, _msg;
        Button _ok;

        // 当前有效范围（真实范围，开闭用 flag 区分）
        double _hiLo, _hiHi, _loLo, _loHi; bool _hiLoOpen, _loHiOpen;
        double _lenLo, _lenHi, _svLo, _svHi; bool _lenHiOpen;

        bool _updating;

        public string Params { get; private set; }

        public DropFrameForm(List<double[]> sources, string initialParams)
        {
            _src = sources ?? new List<double[]>();
            _initial = initialParams ?? "";

            Text = L.T("掉帧", "Frame Drop");
            ClientSize = new Size(Ui.S(660), Ui.S(372));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            BuildUi();
            Ui.Apply(this);
            StyleInputs();   // T121：先 Ui.Apply 缩放布局，再统一样式，避免高度二次缩放（34→66）

            ApplyInitial();
            UpdatePanels();
            RecalcAll();
        }

        /// <summary>T121：BuildUi 只创建控件；布局缩放后再统一套 InputStyle（AutoSize=false/FixedSingle/9pt/BoxHeight）。</summary>
        void StyleInputs()
        {
            InputStyle.Apply(_hiBox);
            InputStyle.Apply(_loBox);
            InputStyle.Apply(_lenBox);
            InputStyle.Apply(_svBox);
        }

        // ------------------------------------------------------------------
        void BuildUi()
        {
            Label tip = new Label();
            tip.Text = L.T("掉帧：把一条源数据拆成两行，保持总长度和总平均速度不变", "Split a source row into two segments, keeping its total length and average speed.");
            tip.Location = new Point(16, 10);
            tip.Size = new Size(620, 20);
            tip.ForeColor = Ui.Subtle;
            Controls.Add(tip);

            // ---- 左：顺序 ----
            _pOrder = new Panel();
            _pOrder.Location = new Point(12, 36);
            _pOrder.Size = new Size(176, 80);
            _pOrder.BackColor = Ui.CardBg;
            Controls.Add(_pOrder);

            Label l1 = new Label();
            l1.Text = L.T("输出顺序", "Output Order");
            l1.Location = new Point(4, 0);
            l1.Size = new Size(160, 20);
            l1.ForeColor = Ui.Text;
            _pOrder.Controls.Add(l1);

            _rHi = Radio(L.T("高速段在前", "Faster First"), 4, 24, _pOrder);
            _rLo = Radio(L.T("低速段在前", "Slower First"), 4, 48, _pOrder);
            _rHi.Checked = true;

            // ---- 中：模式 ----
            _pMode = new Panel();
            _pMode.Location = new Point(196, 36);
            _pMode.Size = new Size(210, 80);
            _pMode.BackColor = Ui.CardBg;
            Controls.Add(_pMode);

            Label l2 = new Label();
            l2.Text = L.T("计算方式", "Calculation Mode");
            l2.Location = new Point(4, 0);
            l2.Size = new Size(180, 20);
            l2.ForeColor = Ui.Text;
            _pMode.Controls.Add(l2);

            _rSv = Radio(L.T("按两组 SV 数值", "Two SV Values"), 4, 24, _pMode);
            _rLen = Radio(L.T("按一组长度占比+SV 数值", "One Length Fraction + SV"), 4, 48, _pMode);
            _rSv.CheckedChanged += delegate { if (_rSv.Checked) { _msg.Text = ""; UpdatePanels(); RecalcAll(); } };
            _rLen.CheckedChanged += delegate { if (_rLen.Checked) { _msg.Text = ""; UpdatePanels(); RecalcAll(); } };

            // ---- 右：两组 SV ----
            _panelA = new Panel();
            _panelA.Location = new Point(416, 36);
            _panelA.Size = new Size(232, 250);
            _panelA.BackColor = Ui.CardBg;
            Controls.Add(_panelA);

            _hiBox = NumBox(_panelA, L.T("高速段", "Faster SV"), 0, 4, out _hiHint);
            _hiBar = Bar(_panelA, 0, 54, _hiBox);
            _loBox = NumBox(_panelA, L.T("低速段", "Slower SV"), 0, 132, out _loHint);
            _loBar = Bar(_panelA, 0, 182, _loBox);

            // ---- 右：长度 + SV ----
            _panelB = new Panel();
            _panelB.Location = new Point(416, 36);
            _panelB.Size = new Size(232, 300);
            _panelB.BackColor = Ui.CardBg;
            Controls.Add(_panelB);

            _rAbs = Radio(L.T("按长度占比的绝对值", "Absolute Length Fraction"), 0, 4, _panelB);
            _rRel = Radio(L.T("按相对于原长度的比值", "Ratio to Original Length"), 0, 28, _panelB);
            _rAbs.CheckedChanged += delegate { if (_rAbs.Checked) { UpdatePanels(); RecalcAll(); } };
            _rRel.CheckedChanged += delegate { if (_rRel.Checked) { UpdatePanels(); RecalcAll(); } };

            Label lenTip = new Label();
            lenTip.Text = L.T("长度和 SV 属于同一段，另一段自动解出", "Enter length and SV for one segment.");
            lenTip.Location = new Point(0, 52);
            lenTip.Size = new Size(232, 18);
            lenTip.ForeColor = Ui.Subtle;
            lenTip.Font = Ui.SmallFont;
            _panelB.Controls.Add(lenTip);

            _lenPanel = new Panel();
            _lenPanel.Location = new Point(0, 74);
            _lenPanel.Size = new Size(232, 210);
            _lenPanel.BackColor = Ui.CardBg;
            _panelB.Controls.Add(_lenPanel);

            _lenBox = NumBox(_lenPanel, L.T("长度占比", "Length"), 0, 8, out _lenHint);
            _lenBar = Bar(_lenPanel, 0, 58, _lenBox);
            _svBox = NumBox(_lenPanel, L.T("SV 值", "SV"), 0, 120, out _svHint);
            _svBar = Bar(_lenPanel, 0, 170, _svBox);

            // ---- 底部 ----
            _msg = new Label();
            _msg.Location = new Point(16, 300);
            _msg.Size = new Size(420, 22);
            _msg.ForeColor = Ui.Warn;
            Controls.Add(_msg);

            _ok = new Button();
            _ok.Text = L.T("确定", "OK");
            _ok.Location = new Point(470, 322);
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
            cancel.Location = new Point(558, 322);
            cancel.Size = new Size(78, 28);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.BackColor = Ui.ButtonBg;
            cancel.ForeColor = Ui.Text;
            cancel.FlatAppearance.BorderColor = Ui.Border;
            cancel.UseVisualStyleBackColor = false;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = _ok;
            CancelButton = cancel;
        }

        static RadioButton Radio(string text, int x, int y, Control parent)
        {
            RadioButton r = new RadioButton();
            r.Text = text;
            r.AutoSize = true;
            r.Location = new Point(x, y);
            r.ForeColor = Ui.Text;
            parent.Controls.Add(r);
            return r;
        }

        TextBox NumBox(Control parent, string caption, int x, int y, out Label hint)
        {
            Label l = new Label();
            l.Text = caption;
            l.Location = new Point(x, y + 4);
            l.Size = new Size(64, 20);
            l.ForeColor = Ui.Text;
            parent.Controls.Add(l);

            TextBox box = new TextBox();
            box.Location = new Point(x + 66, y);
            box.Size = new Size(76, 23);
            box.TextAlign = HorizontalAlignment.Left;
            box.BorderStyle = BorderStyle.FixedSingle;
            parent.Controls.Add(box);
            // T121：这里只创建；字体/高度/边框由构造函数的 StyleInputs() 在 Ui.Apply 之后统一套

            hint = new Label();
            hint.Location = new Point(x + 146, y + 4);
            hint.Size = new Size(86, 20);
            hint.ForeColor = Ui.Subtle;
            hint.Font = Ui.SmallFont;
            parent.Controls.Add(hint);

            box.Leave += delegate { CommitBoxes(); };
            box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { CommitBoxes(); e.Handled = true; e.SuppressKeyPress = true; }
            };
            return box;
        }

        TrackBar Bar(Control parent, int x, int y, TextBox owner)
        {
            TrackBar b = new ThemedTrackBar();
            b.Location = new Point(x, y);
            b.Size = new Size(226, 32);
            b.Minimum = 0;
            b.Maximum = 1000;
            b.TickStyle = TickStyle.None;
            b.SmallChange = 1;
            b.LargeChange = 10;
            b.BackColor = Ui.CardBg;
            parent.Controls.Add(b);
            b.Scroll += delegate { if (!_updating) FromBar(b); };
            return b;
        }

        // ------------------------------------------------------------------
        // 初始化 / 面板切换
        // ------------------------------------------------------------------
        void ApplyInitial()
        {
            string order, mode, sub;
            double a, b;
            if (DropFrameRule.Decode(_initial, out order, out mode, out sub, out a, out b))
            {
                _rLo.Checked = order == "lo";
                _rHi.Checked = order != "lo";
                if (mode == "sv")
                {
                    _rSv.Checked = true;
                    _hiBox.Text = Fmt(a);
                    _loBox.Text = Fmt(b);
                }
                else
                {
                    _rLen.Checked = true;
                    _rAbs.Checked = sub != "rel";
                    _rRel.Checked = sub == "rel";
                    _lenBox.Text = Fmt(a);
                    _svBox.Text = Fmt(b);
                }
            }
            else
            {
                _rHi.Checked = true;
            }
        }

        void UpdatePanels()
        {
            bool modeSv = _rSv.Checked;
            bool modeLen = _rLen.Checked;
            _panelA.Visible = modeSv;
            _panelB.Visible = modeLen;
            SetOkEnabled(modeSv || (modeLen && (_rAbs.Checked || _rRel.Checked)));
            if (modeLen)
            {
                bool subChosen = _rAbs.Checked || _rRel.Checked;
                _lenPanel.Visible = subChosen;      // 先选“绝对/相对”才显示下面的输入
            }
        }

        void SetOkEnabled(bool on)
        {
            _ok.Enabled = on;
            _ok.BackColor = on ? Ui.SelectedBg : Ui.ButtonBg;
            _ok.FlatAppearance.BorderColor = on ? Ui.SelectedBg : Ui.ButtonBg;
            _ok.ForeColor = on ? Ui.Accent : Ui.DisabledText;
        }

        // ------------------------------------------------------------------
        // 范围与数值
        // ------------------------------------------------------------------
        void RecalcAll()
        {
            if (_rSv.Checked) RecalcTwoSv();
            else if (_rLen.Checked) RecalcLenSv();
        }

        void RecalcTwoSv()
        {
            bool ok1 = DropFrameRule.HighRange(_src, out _hiLo, out _hiHi, out _hiLoOpen);
            bool ok2 = DropFrameRule.LowRange(_src, out _loLo, out _loHi, out _loHiOpen);
            SetHint(_hiHint, _hiLo, _hiHi, _hiLoOpen, false);
            SetHint(_loHint, _loLo, _loHi, false, _loHiOpen);
            if (_hiBox.Text.Trim().Length == 0) _hiBox.Text = Fmt(Mid(_hiLo, _hiHi));
            if (_loBox.Text.Trim().Length == 0) _loBox.Text = Fmt(Mid(_loLo, _loHi));
            SyncBar(_hiBar, _hiBox, _hiLo, _hiHi, _hiLoOpen, false);
            SyncBar(_loBar, _loBox, _loLo, _loHi, false, _loHiOpen);
            _msg.Text = (ok1 && ok2) ? "" : L.T("这组源数据没有可行的 SV 区间，参数会按兜底方式输出", "No valid SV range. Fallback values will be used.");
        }

        void RecalcLenSv()
        {
            if (!_rAbs.Checked && !_rRel.Checked) return;
            bool rel = _rRel.Checked;

            double sv1;
            if (!TryNum(_svBox.Text, out sv1)) sv1 = 5;
            if (sv1 < 0.01) sv1 = 0.01;
            if (sv1 > 10) sv1 = 10;

            bool okLen = DropFrameRule.LengthRange(_src, sv1, rel,
                out _lenLo, out _lenHi, out _lenHiOpen);
            SetHint(_lenHint, _lenLo, _lenHi, true, _lenHiOpen);

            double len1;
            if (!TryNum(_lenBox.Text, out len1) || len1 <= 0 || (rel && len1 >= 1))
            {
                len1 = Mid(_lenLo, _lenHi);
                if (rel) len1 = Math.Min(0.99, len1);
                _updating = true;
                try { _lenBox.Text = Fmt(len1); }
                finally { _updating = false; }
            }

            bool okSv = DropFrameRule.SvRange(_src, len1, rel, out _svLo, out _svHi);
            SetHint(_svHint, _svLo, _svHi, false, false);
            double tmp;
            if (okSv && !TryNum(_svBox.Text, out tmp))
            {
                _updating = true;
                try { _svBox.Text = Fmt(Mid(_svLo, _svHi)); }
                finally { _updating = false; }
            }

            SyncBar(_lenBar, _lenBox, _lenLo, _lenHi, true, _lenHiOpen);
            SyncBar(_svBar, _svBox, _svLo, _svHi, false, false);
            _msg.Text = (okLen && okSv) ? ""
                : L.T("这组源数据在当前取值下没有可行区间，参数会按兜底方式输出", "No valid range for these values. A fallback will be used.");
        }

        static double Mid(double lo, double hi)
        {
            if (hi <= lo) return lo;
            return lo + (hi - lo) / 2;
        }

        void SetHint(Label hint, double lo, double hi, bool loOpen, bool hiOpen)
        {
            if (hi < lo)
            {
                hint.Text = L.T("无解", "No solution");
                return;
            }
            hint.Text = (loOpen ? "(" : "[") + Fmt(lo) + ", " + Fmt(hi) + (hiOpen ? ")" : "]");
        }

        void SyncBar(TrackBar bar, TextBox box, double lo, double hi, bool loOpen, bool hiOpen)
        {
            _updating = true;
            try
            {
                double sLo = loOpen ? lo + 0.01 : lo;
                double sHi = hiOpen ? hi - 0.01 : hi;
                if (sHi <= sLo)
                {
                    bar.Enabled = false;
                    bar.Tag = null;
                    return;
                }
                bar.Enabled = true;
                bar.Tag = new double[] { sLo, sHi };
                double v;
                if (!TryNum(box.Text, out v)) v = (sLo + sHi) / 2;
                int pos = (int)Math.Round((v - sLo) / (sHi - sLo) * 1000.0);
                if (pos < 0) pos = 0;
                if (pos > 1000) pos = 1000;
                bar.Value = pos;
            }
            finally { _updating = false; }
        }

        void FromBar(TrackBar bar)
        {
            double[] r = bar.Tag as double[];
            if (r == null) return;
            double v = r[0] + (r[1] - r[0]) * bar.Value / 1000.0;
            TextBox box = bar == _hiBar ? _hiBox : bar == _loBar ? _loBox
                        : bar == _lenBar ? _lenBox : _svBox;
            _updating = true;
            try { box.Text = Fmt(v); }
            finally { _updating = false; }
            // 改了长度要重算 SV 范围；改了 SV 要重算长度范围
            if (bar == _lenBar) RecalcLenSv();
            else if (bar == _svBar) RecalcLenSv();
        }

        void CommitBoxes()
        {
            if (_updating) return;
            if (_rSv.Checked) RecalcTwoSv();
            else if (_rLen.Checked) RecalcLenSv();
        }

        static bool TryNum(string s, out double v)
        {
            v = 0;
            return NumUtil.TryParse(s, out v);
        }

        static string Fmt(double v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------
        void Done()
        {
            if (_rSv.Checked)
            {
                double hi, lo;
                if (!TryNum(_hiBox.Text, out hi) || !TryNum(_loBox.Text, out lo))
                {
                    _msg.Text = L.T("高速段 / 低速段的数值不对", "Enter valid SVs for the faster and slower segments.");
                    return;
                }
                if (hi <= lo)
                {
                    _msg.Text = L.T("高速段必须大于低速段", "The faster segment's SV must exceed the slower segment's SV.");
                    return;
                }
                Params = DropFrameRule.Encode(_rLo.Checked ? "lo" : "hi", "sv", "", hi, lo);
            }
            else if (_rLen.Checked)
            {
                if (!_rAbs.Checked && !_rRel.Checked)
                {
                    _msg.Text = L.T("先选“绝对值 / 比值”", "Choose absolute length or ratio to original length.");
                    return;
                }
                double len, sv;
                if (!TryNum(_lenBox.Text, out len) || !TryNum(_svBox.Text, out sv))
                {
                    _msg.Text = L.T("长度占比 / SV 的数值不对", "Enter a valid length fraction and SV.");
                    return;
                }
                if (len <= 0 || (len >= 1 && _rAbs.Checked))
                {
                    _msg.Text = L.T("长度占比超出范围", "The length fraction is out of range.");
                    return;
                }
                Params = DropFrameRule.Encode(_rLo.Checked ? "lo" : "hi", "len",
                    _rRel.Checked ? "rel" : "abs", len, sv);
            }
            else
            {
                _msg.Text = L.T("先选一种计算方式", "Choose a calculation mode.");
                return;
            }
            DialogResult = DialogResult.OK;
        }
    }

    // ======================================================================
    // 一次函数参数：输出 = a·x + b
    //
    // 左边勾选 = 对长度占比做变换（结果 [0,1]，a/b 保留 6 位小数）；
    // 右边勾选 = 对 SV 做变换（结果 [0.01,10]，a/b 保留 4 位小数）。
    // a / b 的可行范围由源数据实时反推：先定 a 求 b 的范围，再定 b 求 a 的范围；
    // 手动输入越界时就近取边界。
    // ======================================================================
    class LinearForm : Form
    {
        class Side
        {
            public bool UseLen;
            public double Lo, Hi;
            public int Dec;
            public List<double> Xs = new List<double>();

            public CheckBox Check;
            public Panel Box;
            public TextBox ABox, BBox;
            public TrackBar ABar, BBar;
            public Label AHint, BHint;
            public Label ALabel, BLabel;
            public Label XHint;

            public double A = 1, B = 0;
            public double ALo, AHi, BLo, BHi;
            public bool HasA, HasB;
            public bool Inited;
        }

        readonly Side _len = new Side();
        readonly Side _sv = new Side();
        readonly string _initial;
        bool _hasInitial;
        bool _updating;

        Label _msg;
        Button _ok;

        public string Params { get; private set; }

        public LinearForm(List<double> lens, List<double> svs, string initialParams)
        {
            _initial = initialParams ?? "";
            _len.UseLen = true;
            _len.Lo = LinearRule.LenLo;
            _len.Hi = LinearRule.LenHi;
            _len.Dec = 6;
            _sv.Lo = LinearRule.SvLo;
            _sv.Hi = LinearRule.SvHi;
            _sv.Dec = 4;
            if (lens != null) foreach (double x in lens) { if (x > 0) _len.Xs.Add(x); }
            if (svs != null) foreach (double x in svs) { if (x > 0) _sv.Xs.Add(x); }

            Text = L.T("一次函数", "Linear Function");
            ClientSize = new Size(Ui.S(660), Ui.S(322));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            BuildUi();
            Ui.Apply(this);
            StyleBoxes(_len);
            StyleBoxes(_sv);

            ApplyInitial();
            Recalc(_len, !_hasInitial);
            Recalc(_sv, !_hasInitial);
            Refresh(_len);
            Refresh(_sv);
            UpdatePanels();
        }

        // ------------------------------------------------------------------
        void BuildUi()
        {
            Label note = new Label();
            note.Text = L.T("输出=ax+b", "Output = ax + b");
            note.Location = new Point(12, 10);
            note.Size = new Size(636, 22);
            note.TextAlign = ContentAlignment.MiddleCenter;
            note.ForeColor = Ui.Text;
            Controls.Add(note);

            _len.Check = MakeCheck(L.T("长度占比", "Length Fraction"), 14, 44);
            _len.Check.CheckedChanged += delegate { OnCheck(_len); };
            _sv.Check = MakeCheck(L.T("SV值", "SV"), 340, 44);
            _sv.Check.CheckedChanged += delegate { OnCheck(_sv); };

            _len.Box = MakeSidePanel(_len, 14, 76);
            _sv.Box = MakeSidePanel(_sv, 340, 76);

            _msg = new Label();
            _msg.Location = new Point(16, 282);
            _msg.Size = new Size(360, 22);
            _msg.ForeColor = Ui.Warn;
            Controls.Add(_msg);

            Button ok = new Button();
            ok.Text = L.T("确定", "OK");
            ok.Location = new Point(478, 280);
            ok.Size = new Size(78, 28);
            ok.FlatStyle = FlatStyle.Flat;
            ok.BackColor = Ui.SelectedBg;
            ok.ForeColor = Ui.Accent;
            ok.FlatAppearance.BorderColor = Ui.AccentBorder;
            ok.UseVisualStyleBackColor = false;
            ok.Click += delegate { Commit(); };
            Controls.Add(ok);
            _ok = ok;

            Button cancel = new Button();
            cancel.Text = L.T("取消", "Cancel");
            cancel.Location = new Point(566, 280);
            cancel.Size = new Size(78, 28);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.BackColor = Ui.ButtonBg;
            cancel.ForeColor = Ui.Text;
            cancel.FlatAppearance.BorderColor = Ui.Border;
            cancel.UseVisualStyleBackColor = false;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        CheckBox MakeCheck(string text, int x, int y)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            c.Location = new Point(x, y);
            c.ForeColor = Ui.Text;
            Controls.Add(c);
            return c;
        }

        Panel MakeSidePanel(Side s, int x, int y)
        {
            Panel p = new Panel();
            p.Location = new Point(x, y);
            p.Size = new Size(300, 196);   // 不压到下面的“确定/取消”
            p.BackColor = Ui.CardBg;
            Controls.Add(p);

            Label la = new Label();
            la.Text = "a =";
            la.AutoSize = true;
            la.Location = new Point(0, 8);
            la.ForeColor = Ui.Text;
            p.Controls.Add(la);
            s.ALabel = la;

            s.ABox = MakeNum(p, s, 40, 4, 88);
            s.AHint = MakeHint(p, 132, 8);

            s.ABar = MakeBar(p, s, 0, 34);

            Label lb = new Label();
            lb.Text = "b =";
            lb.AutoSize = true;
            lb.Location = new Point(0, 80);
            lb.ForeColor = Ui.Text;
            p.Controls.Add(lb);
            s.BLabel = lb;

            s.BBox = MakeNum(p, s, 40, 76, 88);
            s.BHint = MakeHint(p, 132, 80);
            s.BBar = MakeBar(p, s, 0, 106);

            s.XHint = new Label();
            s.XHint.Location = new Point(0, 150);
            s.XHint.Size = new Size(296, 40);
            s.XHint.ForeColor = Ui.Subtle;
            s.XHint.Font = Ui.SmallFont;
            p.Controls.Add(s.XHint);

            return p;
        }

        /// <summary>
        /// a / b 输入框用“标准输入框”的字体和高度（和基本参数里的数字框一致），
        /// 并且相对 a= / b= 标签垂直居中（Ui.Apply 之后调用）。
        /// </summary>
        void StyleBoxes(Side s)
        {
            TextBox[] boxes = new TextBox[] { s.ABox, s.BBox };
            foreach (TextBox t in boxes)
            {
                if (t == null) continue;
                t.AutoSize = false;
                t.ImeMode = ImeMode.Disable;
                t.Font = InputStyle.BoxFont;
                t.Height = InputStyle.BoxHeight;
            }
            // 垂直居中，但不要比标签更靠上：顶边框贴着标签顶边时才不会被画丢
            if (s.ALabel != null && s.ABox != null)
            {
                int dy = (s.ALabel.Height - s.ABox.Height) / 2;
                if (dy < 0) dy = 0;
                s.ABox.Top = s.ALabel.Top + dy;
            }
            if (s.BLabel != null && s.BBox != null)
            {
                int dy = (s.BLabel.Height - s.BBox.Height) / 2;
                if (dy < 0) dy = 0;
                s.BBox.Top = s.BLabel.Top + dy;
            }
        }

        TextBox MakeNum(Control parent, Side s, int x, int y, int w)
        {
            TextBox t = new TextBox();
            t.AutoSize = false;
            t.ImeMode = ImeMode.Disable;
            t.Location = new Point(x, y);
            t.Size = new Size(w, 23);
            t.BorderStyle = BorderStyle.FixedSingle;
            t.TextAlign = HorizontalAlignment.Right;
            t.Leave += delegate { CommitBox(s, t); };
            t.KeyDown += delegate (object s2, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    CommitBox(s, t);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };
            parent.Controls.Add(t);
            return t;
        }

        Label MakeHint(Control parent, int x, int y)
        {
            Label l = new Label();
            l.Location = new Point(x, y);
            l.Size = new Size(160, 20);
            l.ForeColor = Ui.Subtle;
            l.Font = Ui.SmallFont;
            parent.Controls.Add(l);
            return l;
        }

        TrackBar MakeBar(Control parent, Side s, int x, int y)
        {
            TrackBar b = new ThemedTrackBar();
            b.Location = new Point(x, y);
            b.Size = new Size(296, 32);
            b.Minimum = 0;
            b.Maximum = 1000;
            b.TickStyle = TickStyle.None;
            b.SmallChange = 1;
            b.LargeChange = 10;
            b.BackColor = Ui.CardBg;
            b.Scroll += delegate { if (!_updating) FromBar(s, b); };
            parent.Controls.Add(b);
            return b;
        }

        // ------------------------------------------------------------------
        void ApplyInitial()
        {
            bool useLen, useSv;
            double a1, b1, a2, b2;
            if (LinearRule.Decode(_initial, out useLen, out a1, out b1, out useSv, out a2, out b2))
            {
                _hasInitial = true;
                _len.UseLen = useLen;
                _sv.UseLen = useSv;
                _len.A = a1; _len.B = b1;
                _sv.A = a2; _sv.B = b2;
            }
            else
            {
                _len.UseLen = false;
                _sv.UseLen = false;
            }
            _updating = true;
            _len.Check.Checked = _len.UseLen;
            _sv.Check.Checked = _sv.UseLen;
            _updating = false;
        }

        void OnCheck(Side s)
        {
            if (_updating) return;
            s.UseLen = s.Check.Checked;
            UpdatePanels();
            if (s.Check.Checked)
            {
                Recalc(s, !s.Inited);
                Refresh(s);
                UpdatePanels();
            }
        }

        void UpdatePanels()
        {
            _len.Box.Visible = _len.Check.Checked;
            _sv.Box.Visible = _sv.Check.Checked;
            bool any = _len.Check.Checked || _sv.Check.Checked;
            bool bad = (_len.Check.Checked && !_len.HasA) || (_sv.Check.Checked && !_sv.HasA);
            _ok.Enabled = any && !bad;
            _ok.BackColor = _ok.Enabled ? Ui.SelectedBg : Ui.ButtonBg;
            _msg.Text = !any ? L.T("至少勾选一边", "Select at least one value to transform.") : (bad ? L.T("当前源数据没有可行的 a / b", "No valid a or b exists for the source data.") : "");
        }

        /// <summary>根据当前 a 重算 b 范围、根据 b 重算 a 范围，并把值夹回范围内。</summary>
        void Recalc(Side s, bool reset)
        {
            if (reset)
            {
                // 初始值：a=1,b=0 若不可行就退到 a=0、b=(lo+hi)/2
                s.A = 1; s.B = 0;
                double bLo, bHi;
                if (!LinearRule.BRange(s.Xs, s.A, s.Lo, s.Hi, s.Dec, out bLo, out bHi))
                {
                    s.A = 0;
                    s.B = Round((s.Lo + s.Hi) / 2, s.Dec);
                }
            }

            for (int i = 0; i < 4; i++)
            {
                if (!LinearRule.BRange(s.Xs, s.A, s.Lo, s.Hi, s.Dec, out s.BLo, out s.BHi))
                {
                    s.A = 0;
                    s.B = Round((s.Lo + s.Hi) / 2, s.Dec);
                    continue;
                }
                s.B = Clamp(Round(s.B, s.Dec), s.BLo, s.BHi);
                if (!LinearRule.ARange(s.Xs, s.B, s.Lo, s.Hi, s.Dec, out s.ALo, out s.AHi))
                {
                    s.B = Round((s.Lo + s.Hi) / 2, s.Dec);
                    continue;
                }
                s.A = Clamp(Round(s.A, s.Dec), s.ALo, s.AHi);
            }

            s.HasB = LinearRule.BRange(s.Xs, s.A, s.Lo, s.Hi, s.Dec, out s.BLo, out s.BHi);
            s.HasA = LinearRule.ARange(s.Xs, s.B, s.Lo, s.Hi, s.Dec, out s.ALo, out s.AHi);
            if (s.HasA) s.A = Clamp(s.A, s.ALo, s.AHi);
            if (s.HasB) s.B = Clamp(s.B, s.BLo, s.BHi);
            s.Inited = true;
        }

        void Refresh(Side s)
        {
            _updating = true;
            try
            {
                s.ABox.Text = Fmt(s.A, s.Dec);
                s.BBox.Text = Fmt(s.B, s.Dec);
                s.AHint.Text = s.HasA ? "[" + Fmt(s.ALo, s.Dec) + ", " + Fmt(s.AHi, s.Dec) + "]" : L.T("无解", "No solution");
                s.BHint.Text = s.HasB ? "[" + Fmt(s.BLo, s.Dec) + ", " + Fmt(s.BHi, s.Dec) + "]" : L.T("无解", "No solution");
                s.ABar.Value = BarValue(s.ABar, s.A, s.ALo, s.AHi);
                s.BBar.Value = BarValue(s.BBar, s.B, s.BLo, s.BHi);
                s.XHint.Text = s.Xs.Count == 0
                    ? L.T("没有有效源数据，a / b 只做基本限制。", "No valid source data. Only the basic limits on a and b apply.")
                    : string.Format(L.T("x 取值：{0}（共 {1} 个）", "x values: {0} ({1} total)"), XsText(s.Xs), s.Xs.Count);
            }
            finally { _updating = false; }
        }

        static string XsText(List<double> xs)
        {
            string s = "";
            for (int i = 0; i < xs.Count && i < 3; i++)
            {
                if (s.Length > 0) s += L.T("、", ", ");
                s += xs[i].ToString("0.######", CultureInfo.InvariantCulture);
            }
            if (xs.Count > 3) s += "…";
            return s;
        }

        void CommitBox(Side s, TextBox box)
        {
            double v;
            if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                Refresh(s);
                return;
            }
            v = Round(v, s.Dec);
            if (box == s.ABox)
            {
                if (s.HasA) v = Clamp(v, s.ALo, s.AHi);
                s.A = v;
                Recalc(s, false);
            }
            else
            {
                if (s.HasB) v = Clamp(v, s.BLo, s.BHi);
                s.B = v;
                Recalc(s, false);
            }
            Refresh(s);
            UpdatePanels();
        }

        void FromBar(Side s, TrackBar bar)
        {
            double v = ValueFromBar(bar, bar == s.ABar ? s.ALo : s.BLo,
                                          bar == s.ABar ? s.AHi : s.BHi, s.Dec);
            if (bar == s.ABar) s.A = v;
            else s.B = v;
            Recalc(s, false);
            Refresh(s);
            UpdatePanels();
        }

        void Commit()
        {
            if (!_len.Check.Checked && !_sv.Check.Checked)
            {
                _msg.Text = L.T("至少勾选一边", "Select at least one value to transform.");
                return;
            }
            if (_len.Check.Checked && !_len.HasA) { _msg.Text = L.T("长度占比没有可行解", "The length fraction has no valid solution."); return; }
            if (_sv.Check.Checked && !_sv.HasA) { _msg.Text = L.T("SV 没有可行解", "SV has no valid solution."); return; }

            Params = LinearRule.Encode(_len.Check.Checked, _len.A, _len.B,
                                       _sv.Check.Checked, _sv.A, _sv.B);
            DialogResult = DialogResult.OK;
        }

        // ------------------------------------------------------------------
        static double Round(double v, int d)
        {
            return Math.Round(v, d, MidpointRounding.AwayFromZero);
        }

        static double Clamp(double v, double lo, double hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        static string Fmt(double v, int d)
        {
            return v.ToString("0." + new string('0', d), CultureInfo.InvariantCulture);
        }

        static int BarValue(TrackBar bar, double v, double lo, double hi)
        {
            if (hi <= lo + 1e-12) return bar.Minimum;
            double t = (v - lo) / (hi - lo);
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return bar.Minimum + (int)Math.Round(t * (bar.Maximum - bar.Minimum));
        }

        static double ValueFromBar(TrackBar bar, double lo, double hi, int d)
        {
            if (hi <= lo + 1e-12) return lo;
            double t = (double)(bar.Value - bar.Minimum) / (bar.Maximum - bar.Minimum);
            return Clamp(Round(lo + t * (hi - lo), d), lo, hi);
        }
    }

    // ======================================================================
    // 指数拆分参数：方向 / 次数 / 底数 / 删去末段
    //
    // 底数的可行范围由“拆分次数 + 是否删末段 + 所有源长度”反推（四位小数），
    // 保证所有输出段 ≥ 0.00001；多个源数据取交集。
    // ======================================================================
    class ExpForm : Form
    {
        readonly List<double> _lens;
        readonly string _initial;

        RadioButton _rF, _rB;
        TextBox _countBox, _ratioBox;
        TrackBar _bar;
        CheckBox _drop;
        Label _hint, _msg;
        Button _ok;

        double _lo = 0.0001, _hi = 0.9999;
        bool _hasRange = true;
        bool _updating;

        public string Params { get; private set; }

        public ExpForm(List<double> lens, string initialParams)
        {
            _lens = new List<double>();
            if (lens != null) foreach (double x in lens) { if (x > 0) _lens.Add(x); }
            _initial = initialParams ?? "";

            Text = L.T("指数拆分", "Exponential Split");
            ClientSize = new Size(Ui.S(560), Ui.S(300));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            BuildUi();
            Ui.Apply(this);
            StyleInputs();
            ApplyInitial();
            Recalc();
            RefreshUi();
        }

        void BuildUi()
        {
            Label lDir = new Label();
            lDir.Text = L.T("拆分方向：", "Split Direction:");
            lDir.Location = new Point(16, 14);
            lDir.Size = new Size(90, 20);
            lDir.ForeColor = Ui.Text;
            Controls.Add(lDir);

            _rF = Radio(L.T("向前拆分", "Split Forward"), 16, 38);
            _rB = Radio(L.T("向后拆分", "Split Backward"), 150, 38);
            _rF.Checked = true;
            _rF.CheckedChanged += delegate { if (_rF.Checked) RecalcAndRefresh(); };
            _rB.CheckedChanged += delegate { if (_rB.Checked) RecalcAndRefresh(); };

            Label lCount = new Label();
            lCount.Text = L.T("拆分次数：", "Splits:");
            lCount.Location = new Point(16, 76);
            lCount.Size = new Size(90, 20);
            lCount.ForeColor = Ui.Text;
            Controls.Add(lCount);

            _countBox = new TextBox();
            _countBox.Location = new Point(110, 72);
            _countBox.Size = new Size(60, 23);
            _countBox.TextAlign = HorizontalAlignment.Right;
            _countBox.Text = "2";
            _countBox.Leave += delegate { RecalcAndRefresh(); };
            _countBox.KeyPress += delegate (object s, KeyPressEventArgs e)
            {
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
            };
            _countBox.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { RecalcAndRefresh(); e.SuppressKeyPress = true; }
            };
            Controls.Add(_countBox);

            Label lRatio = new Label();
            lRatio.Text = L.T("拆分底数：", "Split Ratio:");
            lRatio.Location = new Point(16, 112);
            lRatio.Size = new Size(90, 20);
            lRatio.ForeColor = Ui.Text;
            Controls.Add(lRatio);

            _ratioBox = new TextBox();
            _ratioBox.Location = new Point(110, 108);
            _ratioBox.Size = new Size(90, 23);
            _ratioBox.TextAlign = HorizontalAlignment.Right;
            _ratioBox.Text = "0.6000";
            _ratioBox.Leave += delegate { CommitRatio(); };
            _ratioBox.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { CommitRatio(); e.SuppressKeyPress = true; }
            };
            Controls.Add(_ratioBox);

            _hint = new Label();
            _hint.Location = new Point(210, 112);
            _hint.Size = new Size(330, 20);
            _hint.ForeColor = Ui.Subtle;
            _hint.Font = Ui.SmallFont;
            Controls.Add(_hint);

            _bar = new ThemedTrackBar();
            _bar.Location = new Point(16, 142);
            _bar.Size = new Size(520, 32);
            _bar.Minimum = 0;
            _bar.Maximum = 1000;
            _bar.TickStyle = TickStyle.None;
            _bar.BackColor = Ui.CardBg;
            _bar.Scroll += delegate { if (!_updating) FromBar(); };
            Controls.Add(_bar);

            _drop = new CheckBox();
            _drop.Text = L.T("删去末段（向前拆最前一段 / 向后拆最后一段）", "Remove end segment (first for Forward, last for Backward)");
            _drop.AutoSize = true;
            _drop.Location = new Point(16, 184);
            _drop.ForeColor = Ui.Text;
            _drop.CheckedChanged += delegate { RecalcAndRefresh(); };
            Controls.Add(_drop);

            _msg = new Label();
            _msg.Location = new Point(16, 222);
            _msg.Size = new Size(L.IsEnglish ? 510 : 340, 20);
            _msg.ForeColor = Ui.Warn;
            Controls.Add(_msg);

            _ok = new Button();
            _ok.Text = L.T("确定", "OK");
            _ok.Location = new Point(386, 250);
            _ok.Size = new Size(78, 28);
            _ok.FlatStyle = FlatStyle.Flat;
            _ok.BackColor = Ui.SelectedBg;
            _ok.ForeColor = Ui.Accent;
            _ok.FlatAppearance.BorderColor = Ui.AccentBorder;
            _ok.UseVisualStyleBackColor = false;
            _ok.Click += delegate { Commit(); };
            Controls.Add(_ok);

            Button cancel = new Button();
            cancel.Text = L.T("取消", "Cancel");
            cancel.Location = new Point(474, 250);
            cancel.Size = new Size(78, 28);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.BackColor = Ui.ButtonBg;
            cancel.ForeColor = Ui.Text;
            cancel.FlatAppearance.BorderColor = Ui.Border;
            cancel.UseVisualStyleBackColor = false;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = _ok;
            CancelButton = cancel;
        }

        RadioButton Radio(string text, int x, int y)
        {
            RadioButton r = new RadioButton();
            r.Text = text;
            r.AutoSize = true;
            r.Location = new Point(x, y);
            r.ForeColor = Ui.Text;
            Controls.Add(r);
            return r;
        }

        /// <summary>数字框用标准输入框的字体和高度（和基本参数一致）。</summary>
        void StyleInputs()
        {
            TextBox[] boxes = new TextBox[] { _countBox, _ratioBox };
            foreach (TextBox t in boxes)
            {
                if (t == null) continue;
                t.AutoSize = false;
                t.ImeMode = ImeMode.Disable;
                t.Font = InputStyle.BoxFont;
                t.Height = InputStyle.BoxHeight;
                t.BorderStyle = BorderStyle.FixedSingle;
            }
        }

        void ApplyInitial()
        {
            bool forward, drop;
            int count;
            double ratio;
            if (ExpRule.Decode(_initial, out forward, out count, out ratio, out drop))
            {
                _rF.Checked = forward;
                _rB.Checked = !forward;
                _countBox.Text = count.ToString(CultureInfo.InvariantCulture);
                _ratioBox.Text = ratio.ToString("0.0000", CultureInfo.InvariantCulture);
                _drop.Checked = drop;
            }
        }

        int CountValue()
        {
            int c;
            if (!int.TryParse(_countBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out c)) c = 1;
            if (c < ExpRule.MinCount) c = ExpRule.MinCount;
            if (c > ExpRule.MaxCount) c = ExpRule.MaxCount;
            return c;
        }

        double RatioValue()
        {
            double v;
            if (!double.TryParse(_ratioBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                v = 0.5;
            return v;
        }

        void CommitRatio()
        {
            double v = Math.Round(RatioValue(), 4, MidpointRounding.AwayFromZero);
            if (_hasRange)
            {
                if (v < _lo) v = _lo;
                if (v > _hi) v = _hi;
            }
            else v = 0.5;
            _ratioBox.Text = v.ToString("0.0000", CultureInfo.InvariantCulture);
            RecalcAndRefresh();
        }

        void FromBar()
        {
            double t = (double)(_bar.Value - _bar.Minimum) / (_bar.Maximum - _bar.Minimum);
            double v = _lo + t * (_hi - _lo);
            v = Math.Round(v, 4, MidpointRounding.AwayFromZero);
            if (v < _lo) v = _lo;
            if (v > _hi) v = _hi;
            _ratioBox.Text = v.ToString("0.0000", CultureInfo.InvariantCulture);
            RecalcAndRefresh();
        }

        void RecalcAndRefresh()
        {
            if (_updating) return;
            Recalc();
            RefreshUi();
        }

        void Recalc()
        {
            int count = CountValue();
            bool forward = _rF.Checked;
            bool drop = _drop.Checked;
            _hasRange = ExpRule.RatioRange(_lens, forward, count, drop, out _lo, out _hi);

            double v = Math.Round(RatioValue(), 4, MidpointRounding.AwayFromZero);
            if (_hasRange)
            {
                if (v < _lo) v = _lo;
                if (v > _hi) v = _hi;
            }
            _ratioBox.Text = v.ToString("0.0000", CultureInfo.InvariantCulture);
        }

        void RefreshUi()
        {
            _updating = true;
            try
            {
                _countBox.Text = CountValue().ToString(CultureInfo.InvariantCulture);
                _hint.Text = _hasRange
                    ? string.Format(CultureInfo.InvariantCulture,
                        L.T("底数范围 [{0:0.0000}, {1:0.0000}]", "Ratio range [{0:0.0000}, {1:0.0000}]"), _lo, _hi)
                    : L.T("当前次数/源数据下没有可行的底数", "No valid ratio for the current split count and source data.");
                double v = RatioValue();
                if (_hasRange && _hi > _lo + 1e-12)
                {
                    double t = (v - _lo) / (_hi - _lo);
                    if (t < 0) t = 0;
                    if (t > 1) t = 1;
                    _bar.Value = _bar.Minimum + (int)Math.Round(t * (_bar.Maximum - _bar.Minimum));
                }
                _ok.Enabled = _hasRange;
                _ok.BackColor = _hasRange ? Ui.SelectedBg : Ui.ButtonBg;
                _msg.Text = _hasRange ? "" : L.T("先把拆分次数调小，或换更长的源数据", "Reduce the split count or use longer source segments.");
            }
            finally { _updating = false; }
        }

        void Commit()
        {
            if (!_hasRange)
            {
                _msg.Text = L.T("当前次数/源数据下没有可行的底数", "No valid ratio for the current split count and source data.");
                return;
            }
            CommitRatio();
            int count = CountValue();
            Params = ExpRule.Encode(_rF.Checked, count, RatioValue(), _drop.Checked);
            DialogResult = DialogResult.OK;
        }
    }
}
