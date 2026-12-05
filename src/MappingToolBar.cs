using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    sealed class MappingToolBar : Control
    {
        sealed class ModeButton : Button
        {
            internal MappingGlyph.Kind Glyph;
            internal MappingToolMode Mode;
            internal bool Active;
            internal float PreviewScale = 1;
            internal float MaximumGlyphPixels = 22;
            internal bool IconOnly;
            Font _captionFont;
            float _fontScale;

            internal bool CaptionVisible
            {
                // Font.Height uses the system DPI. The toolbar, including its text,
                // belongs to the preview's pixel scale instead.
                get { return !IconOnly && Height >= Math.Max(34, Math.Ceiling(52 * PreviewScale)) && Width >= Math.Max(25, Math.Ceiling(32 * PreviewScale)); }
            }

            Font CaptionFont()
            {
                if (_captionFont == null || Math.Abs(_fontScale - PreviewScale) > .001f)
                {
                    if (_captionFont != null) _captionFont.Dispose();
                    _fontScale = PreviewScale;
                    float designSize = L.IsEnglish ? (Mode == MappingToolMode.Composite ? 8f : 10f) : 11f;
                    float pixelSize = Math.Max(L.IsEnglish ? 5 : 7, designSize * PreviewScale);
                    _captionFont = new Font(Ui.UiFont.FontFamily, pixelSize, FontStyle.Regular, GraphicsUnit.Pixel);
                }
                return _captionFont;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Active ? Ui.SelectedBg : Ui.ButtonBg);
                Color edge = Active ? Ui.AccentBorder : Ui.Border;
                Color ink = !Enabled ? Ui.DisabledText : Active ? Ui.Accent : Ui.Subtle;
                using (var pen = new Pen(edge))
                    g.DrawRectangle(pen, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));

                DrawGlyph(g, ink);
                if (CaptionVisible) DrawCaption(g, ink);
                if (Focused && ShowFocusCues)
                    ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3), ink, BackColor);
            }

            void DrawGlyph(Graphics g, Color ink)
            {
                bool caption = CaptionVisible;
                int iconHeight = caption ? (int)Math.Round(28 * PreviewScale) : Height;
                int iconTop = caption ? (int)Math.Round(3 * PreviewScale) : 0;
                Rectangle iconBox = new Rectangle(0, iconTop, Width, iconHeight);
                float size = Math.Max(1, Math.Min(Math.Min(Width - 6, iconHeight - 4), MaximumGlyphPixels));
                int designSize = Math.Max(1, (int)Math.Floor(size / Math.Max(.01f, Ui.Scale)));
                MappingGlyph.Draw(g, Glyph, iconBox, ink, designSize);
            }

            void DrawCaption(Graphics g, Color ink)
            {
                string first = Text;
                string second = "";
                switch (Mode)
                {
                    case MappingToolMode.LayoutAdjustment:
                        first = L.T("界面", "Adjust");
                        second = L.T("调整", "Layout");
                        break;
                    case MappingToolMode.SelectEdit:
                        first = L.T("选择与", "Select &");
                        second = L.T("编辑", "Edit");
                        break;
                    case MappingToolMode.Ordinary:
                        first = L.T("普通", "Standard");
                        second = L.T("映射", "Mapping");
                        break;
                    case MappingToolMode.Batch:
                        first = L.T("批量", "Batch");
                        second = L.T("映射", "Mapping");
                        break;
                    case MappingToolMode.Composite:
                        first = L.T("复合", "Composite");
                        second = L.T("映射", "Mapping");
                        break;
                }

                float top = 31 * PreviewScale;
                float row = 13 * PreviewScale;
                var previousHint = g.TextRenderingHint;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var format = new StringFormat(StringFormat.GenericTypographic))
                using (var brush = new SolidBrush(ink))
                {
                    format.Alignment = StringAlignment.Center;
                    format.LineAlignment = StringAlignment.Center;
                    format.FormatFlags = (format.FormatFlags | StringFormatFlags.NoWrap | StringFormatFlags.NoClip) & ~StringFormatFlags.LineLimit;
                    format.Trimming = StringTrimming.None;
                    RectangleF firstRow = new RectangleF(0, top, Width, second.Length == 0 ? Height - top : row);
                    g.DrawString(first, CaptionFont(), brush, firstRow, format);
                    if (second.Length > 0)
                        g.DrawString(second, CaptionFont(), brush, new RectangleF(0, top + row, Width, row), format);
                }
                g.TextRenderingHint = previousHint;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && _captionFont != null) _captionFont.Dispose();
                base.Dispose(disposing);
            }
        }

        static readonly MappingToolMode[] Modes = {
            MappingToolMode.SelectEdit, MappingToolMode.Ordinary, MappingToolMode.Batch, MappingToolMode.Composite,
            MappingToolMode.Note, MappingToolMode.Reverse, MappingToolMode.Filter, MappingToolMode.LayoutAdjustment
        };
        static readonly MappingGlyph.Kind[] Icons = {
            MappingGlyph.Kind.Pointer, MappingGlyph.Kind.Ordinary, MappingGlyph.Kind.Batch, MappingGlyph.Kind.Composite,
            MappingGlyph.Kind.Note, MappingGlyph.Kind.Reverse, MappingGlyph.Kind.Filter, MappingGlyph.Kind.LayoutAdjustment
        };
        readonly ModeButton[] _buttons = new ModeButton[Modes.Length];
        readonly ModeButton _expand;
        readonly ToolTip _tips = new ToolTip { InitialDelay = 450, ReshowDelay = 250, AutoPopDelay = 12000, OwnerDraw = true, ShowAlways = true };
        readonly ContextMenuStrip _shortcutMenu = Ui.CreateContextMenu();
        MappingToolMode _mode = MappingToolMode.SelectEdit;
        bool _batchEnabled, _compositeEnabled, _layingOut, _managerCollapsed;
        float _previewScale;
        Form _languageOwner;

        public static int RecommendedWidth { get { return Ui.S(52); } }
        public static int RecommendedHeight { get { return Ui.S(536); } }
        public event Action<MappingToolMode> ModeRequested;
        public event Action ExpandRequested;
        public MappingToolMode Mode { get { return _mode; } set { _mode = value; UpdateMode(); } }
        public bool ManagerCollapsed { get { return _managerCollapsed; } set { _managerCollapsed = value; _expand.Visible = value; LayoutButtons(); } }
        public bool BatchEnabled { get { return _batchEnabled; } set { _batchEnabled = value; UpdateMode(); } }
        public bool CompositeEnabled { get { return _compositeEnabled; } set { _compositeEnabled = value; UpdateMode(); } }

        internal bool AllCaptionsVisible
        {
            get { foreach (ModeButton button in _buttons) if (!button.CaptionVisible) return false; return true; }
        }

        public void SetPreviewScale(float scale)
        {
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0 || Math.Abs(_previewScale - scale) < .001f) return;
            _previewScale = scale;
            LayoutButtons();
        }

        public MappingToolBar()
        {
            BackColor = Ui.PanelBg;
            TabStop = false;
            AccessibleName = L.T("映射工具", "Mapping Tools");
            AccessibleRole = AccessibleRole.ToolBar;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            _tips.Popup += SizeToolTip;
            _tips.Draw += DrawToolTip;
            GlobalSettings.ToolShortcutsChanged += RefreshShortcutTips;
            for (int i = 0; i < Modes.Length; i++) AddModeButton(i);
            _expand = new ModeButton {
                Text = "›", AccessibleName = L.T("展开映射管理器", "Expand Mapping Manager"), Visible = false, Font = Ui.UiFont,
                FlatStyle = FlatStyle.Flat, BackColor = Ui.ButtonBg, ForeColor = Ui.Text,
                IconOnly = true, Glyph = MappingGlyph.Kind.Right
            };
            _expand.FlatAppearance.BorderSize = 0;
            _tips.SetToolTip(_expand, L.T("展开映射管理器", "Expand Mapping Manager"));
            _expand.Click += delegate { if (ExpandRequested != null) ExpandRequested(); };
            Controls.Add(_expand);
            UpdateMode();
        }

        void AddModeButton(int index)
        {
            MappingToolMode mode = Modes[index];
            string label = ToolShortcutKeys.ToolName(mode);
            var button = new ModeButton {
                Text = label, AccessibleName = label, Mode = mode, Glyph = Icons[index], Font = Ui.SmallFont,
                FlatStyle = FlatStyle.Flat, Margin = Padding.Empty, Padding = Padding.Empty, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = 0;
            button.Click += delegate { RequestMode(mode); };
            button.MouseEnter += delegate { RefreshShortcutTips(); };
            button.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right) ShowShortcutMenu(mode, button, e.Location);
            };
            _tips.SetToolTip(button, ToolTipFor(mode));
            _buttons[index] = button;
            Controls.Add(button);
        }

        internal bool RequestMode(MappingToolMode mode)
        {
            if (IsDisposed || !Enabled || Array.IndexOf(Modes, mode) < 0 || !ModeEnabled(mode) || ModeRequested == null) return false;
            ModeRequested(mode);
            return true;
        }

        internal static string ModeDescription(MappingToolMode mode)
        {
            switch (mode)
            {
                case MappingToolMode.SelectEdit: return L.T("选择、框选并移动 Note、LN 与映射条；拖动 LN 首尾调整时长。", "Select, box-select, or move notes, LNs, and mappings. Drag either end of an LN to resize it.");
                case MappingToolMode.Ordinary: return L.T("在用户图层拖出时间范围，使用当前图案创建普通 SV 映射。", "Drag across a user layer to create a standard SV mapping with the current pattern.");
                case MappingToolMode.Batch: return L.T("在用户图层拖出范围，按 Note、书签或节拍规则生成同一图案的多段映射。", "Drag across a user layer to map the same pattern repeatedly using note, bookmark, or beat rules.");
                case MappingToolMode.Composite: return L.T("在用户图层拖出范围，按关键 SV 渐变生成复合映射。", "Drag across a user layer to create a composite mapping that interpolates between key SVs.");
                case MappingToolMode.Note: return L.T("在 Note 区单击新增 Note，拖动新增 LN；右键删除 Note 或 LN。", "Click in the note area to add a note or drag to add an LN. Right-click a note or LN to delete it.");
                case MappingToolMode.Reverse: return L.T("在 osu 数据轨或输出 SV 轨拖出取样范围，按 Enter 生成图案。", "Drag over the osu! SV track or output SV track to select a sample range, then press Enter to generate a pattern.");
                case MappingToolMode.Filter: return L.T("在输出 SV 轨拖出范围，设置样本、Kiai 或 SV 倍率。", "Drag over the output SV track to set samples, Kiai, or an SV multiplier.");
                case MappingToolMode.LayoutAdjustment: return L.T("拖动区域或轨道边界调整宽度与间隔；双击复位，右键设置默认。", "Drag area or track boundaries to change widths and gaps. Double-click to reset or right-click to set defaults.");
                default: return "";
            }
        }

        internal static string ToolTipFor(MappingToolMode mode)
        {
            string key = ToolShortcutKeys.Display(GlobalSettings.ToolShortcutFor(mode));
            return ToolShortcutKeys.ToolName(mode) + L.T("\r\n快捷键：", "\r\nShortcut: ") + (key.Length == 0 ? L.T("未设置", "Unassigned") : key)
                + "\r\n" + ModeDescription(mode) + L.T("\r\n右键设置快捷键", "\r\nRight-click to set shortcut");
        }

        void RefreshShortcutTips()
        {
            if (IsDisposed) return;
            if (IsHandleCreated && InvokeRequired)
            {
                BeginInvoke((MethodInvoker)RefreshShortcutTips);
                return;
            }
            for (int i = 0; i < _buttons.Length; i++)
            {
                if (_buttons[i] == null) continue;
                UpdateButtonTip(i);
            }
        }

        void UpdateButtonTip(int index)
        {
            ModeButton button = _buttons[index];
            string tip = ToolTipFor(Modes[index]);
            _tips.SetToolTip(button, tip);
            button.AccessibleDescription = (!button.Enabled ? L.T("尚未启用。", "Unavailable. ") : button.Active ? L.T("当前工具。", "Current tool. ") : L.T("切换工具。", "Switch tool. ")) + tip;
        }

        void BindInputLanguageOwner()
        {
            Form owner = FindForm();
            if (ReferenceEquals(owner, _languageOwner)) return;
            if (_languageOwner != null) _languageOwner.InputLanguageChanged -= OwnerInputLanguageChanged;
            _languageOwner = owner;
            if (_languageOwner != null) _languageOwner.InputLanguageChanged += OwnerInputLanguageChanged;
        }

        void OwnerInputLanguageChanged(object sender, InputLanguageChangedEventArgs e) { RefreshShortcutTips(); }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            BindInputLanguageOwner();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            BindInputLanguageOwner();
        }

        void ShowShortcutMenu(MappingToolMode mode, Control anchor, Point point)
        {
            _tips.Hide(anchor);
            _tips.Hide(this);
            _shortcutMenu.Items.Clear();
            bool assigned = GlobalSettings.ToolShortcutFor(mode) != Keys.None;
            string label = assigned ? L.T("修改快捷键…", "Change Shortcut…") : L.T("添加快捷键…", "Add Shortcut…");
            ModeButton targetButton = _buttons[Array.IndexOf(Modes, mode)];
            Rectangle target = targetButton.RectangleToScreen(targetButton.ClientRectangle);
            _shortcutMenu.Items.Add(label, null, delegate
            {
                using (var editor = new ToolShortcutDialog(mode)) editor.ShowNear(FindForm(), target);
            });
            if (assigned) _shortcutMenu.Items.Add(L.T("清除快捷键", "Clear Shortcut"), null, delegate
            {
                using (var editor = new ToolShortcutDialog(mode))
                {
                    editor.SetPendingClear();
                    editor.ShowNear(FindForm(), target);
                }
            });
            Ui.StyleMenu(_shortcutMenu);
            _shortcutMenu.Show(anchor, point);
        }

        void SizeToolTip(object sender, PopupEventArgs e)
        {
            string text = _tips.GetToolTip(e.AssociatedControl);
            Size size = TextRenderer.MeasureText(text, Ui.UiFont, new Size(Ui.S(300), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            e.ToolTipSize = new Size(size.Width + Ui.S(18), size.Height + Ui.S(14));
        }

        void DrawToolTip(object sender, DrawToolTipEventArgs e)
        {
            using (var brush = new SolidBrush(Ui.PanelBg)) e.Graphics.FillRectangle(brush, e.Bounds);
            using (var pen = new Pen(Ui.Border)) e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            Rectangle text = Rectangle.Inflate(e.Bounds, -Ui.S(9), -Ui.S(7));
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, Ui.UiFont, text, Ui.Text,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string text = "";
            for (int i = 0; i < _buttons.Length; i++)
                if (!_buttons[i].Enabled && _buttons[i].Bounds.Contains(e.Location)) { text = ToolTipFor(Modes[i]); break; }
            if (_tips.GetToolTip(this) != text) _tips.SetToolTip(this, text);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Right) return;
            for (int i = 0; i < _buttons.Length; i++)
                if (_buttons[i].Bounds.Contains(e.Location)) { ShowShortcutMenu(Modes[i], this, e.Location); break; }
        }

        bool ModeEnabled(MappingToolMode mode)
        {
            if (mode == MappingToolMode.Batch) return _batchEnabled;
            if (mode == MappingToolMode.Composite) return _compositeEnabled;
            return true;
        }

        void UpdateMode()
        {
            for (int i = 0; i < _buttons.Length; i++)
            {
                ModeButton button = _buttons[i];
                if (button == null) continue;
                button.Enabled = ModeEnabled(Modes[i]);
                button.Active = button.Enabled && Modes[i] == _mode;
                UpdateButtonTip(i);
                button.Invalidate();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutButtons();
        }

        void LayoutButtons()
        {
            if (_layingOut || _expand == null) return;
            _layingOut = true;
            try
            {
                int height = Math.Max(0, ClientSize.Height);
                int clientWidth = Math.Max(0, ClientSize.Width);
                float requestedScale = _previewScale > 0 ? _previewScale : Ui.Scale;
                float scale = Math.Min(requestedScale, Math.Max(.01f, clientWidth / 52f));
                int count = _buttons.Length + (_managerCollapsed ? 1 : 0);
                int gapCount = count - 1;
                int padding = Math.Min((int)Math.Round(4 * scale), Math.Max(0, (clientWidth - 1) / 2));
                int gap = Math.Max(0, (int)Math.Round(6 * scale));
                int normalHeight = Math.Max(1, (int)Math.Round(60 * scale));
                int expandHeight = Math.Max(1, (int)Math.Round(28 * scale));
                int normalRowsHeight = normalHeight * _buttons.Length + (_managerCollapsed ? expandHeight : 0);
                bool compact = normalRowsHeight > Math.Max(0, height - 2 * padding);

                if (!compact)
                {
                    // Keep the approved button size first; spend less on spacing.
                    int freeSpace = Math.Max(0, height - normalRowsHeight);
                    padding = Math.Min(padding, freeSpace / 2);
                    gap = Math.Min(gap, Math.Max(0, freeSpace - padding * 2) / Math.Max(1, gapCount));
                }
                else
                {
                    // All eight modes and the optional opener share the viewport.
                    padding = Math.Min(padding, height / Math.Max(1, count * 8));
                    gap = Math.Min(gap, height / Math.Max(1, count * 10));
                }

                int width = Math.Max(0, clientWidth - 2 * padding);
                int rowsBudget = Math.Max(0, height - 2 * padding - gapCount * gap);
                int y = padding;
                for (int i = 0; i < _buttons.Length; i++)
                {
                    int rowHeight = compact ? DivideRow(rowsBudget, count, i) : normalHeight;
                    PlaceButton(_buttons[i], padding, y, width, rowHeight, scale, normalHeight);
                    y += rowHeight + gap;
                }
                if (_managerCollapsed)
                {
                    int rowHeight = compact ? DivideRow(rowsBudget, count, _buttons.Length) : expandHeight;
                    PlaceButton(_expand, padding, y, width, rowHeight, scale, normalHeight);
                }
                else _expand.SetBounds(padding, Math.Min(height, y), width, 0);
            }
            finally { _layingOut = false; }
        }

        static int DivideRow(int budget, int count, int index)
        {
            // Cumulative division distributes rounding without pushing the last row out.
            return (index + 1) * budget / count - index * budget / count;
        }

        static void PlaceButton(ModeButton button, int x, int y, int width, int height, float scale, int normalHeight)
        {
            button.PreviewScale = scale * Math.Min(1, height / (float)Math.Max(1, normalHeight));
            button.MaximumGlyphPixels = 22 * scale;
            button.SetBounds(x, y, width, height);
            button.Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                GlobalSettings.ToolShortcutsChanged -= RefreshShortcutTips;
                if (_languageOwner != null) _languageOwner.InputLanguageChanged -= OwnerInputLanguageChanged;
                _tips.Dispose();
                _shortcutMenu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
