using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StutterPro
{
    /// <summary>Shared static shell theme. Applying this never scales geometry or changes edit semantics.</summary>
    internal static class UiTheme
    {
        static readonly ConditionalWeakTable<Control, Binding> Bindings = new ConditionalWeakTable<Control, Binding>();
        static readonly ToolStripRenderer MenuRenderer = new DarkMenuRenderer();

        internal static void Apply(Control root)
        {
            if (root == null || root.IsDisposed) return;
            ApplyOne(root);
            foreach (Control child in root.Controls) Apply(child);
            if (root.ContextMenuStrip != null) StyleMenu(root.ContextMenuStrip);
        }

        static bool Light(Color c) { return c.A != 0 && c.R > 185 && c.G > 185 && c.B > 185; }

        static void ApplyOne(Control c)
        {
            if (c is ToolStrip) { StyleMenu((ToolStrip)c); return; }
            Form form = c as Form;
            if (form != null)
            {
                form.BackColor = Ui.CardBg;
                form.ForeColor = Ui.Text;
                form.Font = Ui.UiFont;
            }
            TextBoxBase input = c as TextBoxBase;
            if (input != null)
            {
                input.BackColor = Ui.FieldBg;
                input.ForeColor = input.ReadOnly ? Ui.Subtle : Ui.Text;
            }
            else if (c is ComboBox || c is NumericUpDown || c is ListBox || c is ListView || c is TreeView)
            {
                c.BackColor = Ui.FieldBg;
                c.ForeColor = Ui.Text;
            }
            else if (c is Button)
            {
                Button button = (Button)c;
                bool primary = button.BackColor == Ui.Accent || button.BackColor == Ui.SelectedBg ||
                    button.BackColor == Color.FromArgb(43, 108, 176);
                button.FlatStyle = FlatStyle.Flat;
                button.UseVisualStyleBackColor = false;
                button.BackColor = primary ? Ui.SelectedBg : Ui.ButtonBg;
                button.ForeColor = primary ? Ui.Accent : Ui.Text;
                button.FlatAppearance.BorderColor = primary ? Ui.AccentBorder : Ui.Border;
                button.FlatAppearance.MouseOverBackColor = Ui.HoverBg;
                button.FlatAppearance.MouseDownBackColor = Ui.SelectedBg;
            }
            else if (c is DataGridView) StyleGrid((DataGridView)c);
            else
            {
                if (Light(c.BackColor) || c.BackColor == SystemColors.Control) c.BackColor = Ui.CardBg;
                if (c is Label && (Light(c.ForeColor) || c.ForeColor == Ui.Text || c.ForeColor == SystemColors.ControlText))
                    c.ForeColor = Ui.Text;
                if (c is GroupBox || c is CheckBox || c is RadioButton || c is TabControl || c is TabPage)
                    c.ForeColor = Ui.Text;
                if (c is GroupBox) c.BackColor = Ui.PanelBg;
                if ((c is CheckBox || c is RadioButton) && c.Parent != null) c.BackColor = c.Parent.BackColor;
                if (c is TrackBar) c.BackColor = Ui.CardBg;
            }
            Binding binding;
            if (!Bindings.TryGetValue(c, out binding))
            {
                binding = new Binding(c);
                Bindings.Add(c, binding);
            }
        }

        internal static void StyleGrid(DataGridView grid)
        {
            grid.EnableHeadersVisualStyles = false;
            grid.BackgroundColor = Ui.FieldBg;
            grid.GridColor = Ui.Border;
            grid.BorderStyle = BorderStyle.None;
            grid.DefaultCellStyle.BackColor = Ui.FieldBg;
            grid.DefaultCellStyle.ForeColor = Ui.Text;
            grid.DefaultCellStyle.SelectionBackColor = Ui.SelectedBg;
            grid.DefaultCellStyle.SelectionForeColor = Ui.Text;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Ui.CardBg;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Ui.Subtle;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Ui.HoverBg;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Ui.Text;
            grid.RowHeadersDefaultCellStyle.BackColor = Ui.CardBg;
            grid.RowHeadersDefaultCellStyle.ForeColor = Ui.Subtle;
            grid.RowHeadersDefaultCellStyle.SelectionBackColor = Ui.SelectedBg;
        }

        internal static void StyleMenu(ToolStrip menu)
        {
            if (menu == null || menu.IsDisposed) return;
            menu.Renderer = MenuRenderer;
            menu.BackColor = Ui.PanelBg;
            menu.ForeColor = Ui.Text;
            menu.Font = Ui.SmallFont;
            foreach (ToolStripItem item in menu.Items)
            {
                item.ForeColor = item.Enabled ? Ui.Text : Ui.DisabledText;
                ToolStripDropDownItem drop = item as ToolStripDropDownItem;
                if (drop != null && drop.HasDropDownItems) StyleMenu(drop.DropDown);
            }
        }

        sealed class Binding
        {
            readonly Control _control;
            BorderWindow _border;
            bool _hot, _pressed;
            internal Binding(Control control)
            {
                _control = control;
                control.HandleCreated += delegate { ApplyNative(); };
                control.HandleDestroyed += delegate { if (_border != null) { _border.ReleaseHandle(); _border = null; } };
                control.GotFocus += delegate { RefreshFrame(); };
                control.LostFocus += delegate { RefreshFrame(); };
                control.EnabledChanged += delegate { RefreshFrame(); control.Invalidate(); };
                control.ControlAdded += delegate(object sender, ControlEventArgs args) { Apply(args.Control); };
                if (control is CheckBox || control is RadioButton) control.Paint += PaintChoice;
                Button button = control as Button;
                if (button != null && button.GetType() == typeof(Button) && button.Image == null)
                {
                    button.Paint += PaintButton;
                    button.MouseEnter += delegate { _hot=true; button.Invalidate(); };
                    button.MouseLeave += delegate { _hot=false; _pressed=false; button.Invalidate(); };
                    button.MouseDown += delegate(object sender,MouseEventArgs e) { if(e.Button==MouseButtons.Left){_pressed=true;button.Invalidate();} };
                    button.MouseUp += delegate { _pressed=false; button.Invalidate(); };
                    button.KeyDown += delegate(object sender,KeyEventArgs e) { if(e.KeyCode==Keys.Space){_pressed=true;button.Invalidate();} };
                    button.KeyUp += delegate { _pressed=false;button.Invalidate(); };
                }
                if (control is GroupBox) control.Paint += PaintGroup;
                ListBox list = control as ListBox;
                if (list != null)
                {
                    list.DrawMode=DrawMode.OwnerDrawFixed;
                    list.ItemHeight=Math.Max(list.ItemHeight,list.Font.Height+Ui.S(2));
                    list.DrawItem+=delegate(object sender,DrawItemEventArgs e)
                    {
                        if(e.Index<0)return;
                        bool selected=(e.State&DrawItemState.Selected)!=0;
                        using(var back=new SolidBrush(selected?Ui.SelectedBg:Ui.FieldBg))e.Graphics.FillRectangle(back,e.Bounds);
                        TextRenderer.DrawText(e.Graphics,list.GetItemText(list.Items[e.Index]),list.Font,e.Bounds,
                            list.Enabled?Ui.Text:Ui.DisabledText,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                        if((e.State&DrawItemState.Focus)!=0)ControlPaint.DrawFocusRectangle(e.Graphics,e.Bounds,Ui.Accent,selected?Ui.SelectedBg:Ui.FieldBg);
                    };
                }
                ListView table = control as ListView;
                if(table!=null && !table.OwnerDraw)
                {
                    table.OwnerDraw=true;
                    table.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e)
                    {
                        using(var back=new SolidBrush(Ui.CardBg))e.Graphics.FillRectangle(back,e.Bounds);
                        TextRenderer.DrawText(e.Graphics,e.Header.Text,table.Font,e.Bounds,Ui.Subtle,
                            TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|(e.Header.TextAlign==HorizontalAlignment.Right?TextFormatFlags.Right:TextFormatFlags.Left));
                    };
                    table.DrawItem+=delegate(object sender,DrawListViewItemEventArgs e)
                    {if(table.View!=View.Details)e.DrawDefault=true;};
                    table.DrawSubItem+=delegate(object sender,DrawListViewSubItemEventArgs e)
                    {
                        Color background=e.Item.Selected?Ui.SelectedBg:Ui.FieldBg;
                        using(var back=new SolidBrush(background))e.Graphics.FillRectangle(back,e.Bounds);
                        TextRenderer.DrawText(e.Graphics,e.SubItem.Text,table.Font,e.Bounds,table.Enabled?Ui.Text:Ui.DisabledText,
                            TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|(e.Header.TextAlign==HorizontalAlignment.Right?TextFormatFlags.Right:TextFormatFlags.Left));
                        if(e.Item.Focused&&table.Focused)ControlPaint.DrawFocusRectangle(e.Graphics,e.Bounds,Ui.Accent,background);
                    };
                }
                ComboBox combo = control as ComboBox;
                if (combo != null && combo.DropDownStyle == ComboBoxStyle.DropDownList)
                {
                    combo.DrawMode = DrawMode.OwnerDrawFixed;
                    combo.DrawItem += delegate(object sender, DrawItemEventArgs e)
                    {
                        if (e.Index < 0) return;
                        bool selected = (e.State & DrawItemState.Selected) != 0;
                        using (var back = new SolidBrush(selected ? Ui.SelectedBg : Ui.FieldBg)) e.Graphics.FillRectangle(back, e.Bounds);
                        TextRenderer.DrawText(e.Graphics, combo.GetItemText(combo.Items[e.Index]), combo.Font, e.Bounds,
                            combo.Enabled ? Ui.Text : Ui.DisabledText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    };
                }
                if (control is Form) ((Form)control).Shown += delegate { ApplyNative(); };
                if (control.IsHandleCreated) ApplyNative();
            }
            void ApplyNative()
            {
                if (!_control.IsHandleCreated || _control.IsDisposed) return;
                try
                {
                    if (_control is Form)
                    {
                        int dark = 1;
                        if (DwmSetWindowAttribute(_control.Handle, 20, ref dark, 4) != 0)
                            DwmSetWindowAttribute(_control.Handle, 19, ref dark, 4);
                    }
                    else if (_control is ComboBox || _control is ListBox || _control is ListView || _control is TreeView ||
                        _control is ScrollBar || _control is TextBoxBase)
                        SetWindowTheme(_control.Handle, "DarkMode_Explorer", null);
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
                if (_control is TextBox && ((TextBox)_control).BorderStyle == BorderStyle.FixedSingle && _border == null)
                    _border = new BorderWindow(_control);
                RefreshFrame();
            }
            void RefreshFrame()
            {
                if (_control.IsHandleCreated && !_control.IsDisposed)
                    RedrawWindow(_control.Handle, IntPtr.Zero, IntPtr.Zero, 0x0401 | 0x0100);
            }
            void PaintChoice(object sender, PaintEventArgs e)
            {
                ButtonBase choice = _control as ButtonBase;
                if (choice == null || choice is CheckBox && ((CheckBox)choice).Appearance == Appearance.Button ||
                    choice is RadioButton && ((RadioButton)choice).Appearance == Appearance.Button) return;
                Graphics g = e.Graphics;
                using (var back = new SolidBrush(choice.BackColor)) g.FillRectangle(back, choice.ClientRectangle);
                Color ink = choice.Enabled ? Ui.Text : Ui.DisabledText;
                Color edge = choice.Enabled ? Ui.Subtle : Ui.Border;
                int size = Ui.S(12);
                bool center = choice.Text.Length == 0;
                int x = center ? (choice.Width - size) / 2 : Ui.S(1), y = (choice.Height - size) / 2;
                Rectangle mark = new Rectangle(x, y, size, size);
                CheckBox check = choice as CheckBox;
                bool selected = check != null ? check.CheckState != CheckState.Unchecked : ((RadioButton)choice).Checked;
                if (selected && choice.Enabled) edge = Ui.AccentBorder;
                using (var fill = new SolidBrush(selected && choice.Enabled ? Ui.SelectedBg : Ui.FieldBg))
                using (var pen = new Pen(edge, Math.Max(1f, Ui.Sf(1f))))
                {
                    if (check != null) { g.FillRectangle(fill, mark); g.DrawRectangle(pen, mark); }
                    else { g.FillEllipse(fill, mark); g.DrawEllipse(pen, mark); }
                }
                if (selected)
                {
                    Color accent = choice.Enabled ? Ui.Accent : Ui.DisabledText;
                    if (check != null)
                    {
                        using (var pen = new Pen(accent, Math.Max(1f, Ui.Sf(1.4f))))
                        {
                            if (check.CheckState == CheckState.Indeterminate) g.DrawLine(pen, x + size / 4, y + size / 2, x + size * 3 / 4, y + size / 2);
                            else g.DrawLines(pen, new[] { new Point(x + size / 5, y + size / 2), new Point(x + size * 2 / 5, y + size * 3 / 4), new Point(x + size * 4 / 5, y + size / 4) });
                        }
                    }
                    else using (var fill = new SolidBrush(accent)) g.FillEllipse(fill, x + size / 4, y + size / 4, size / 2, size / 2);
                }
                if (!center)
                    TextRenderer.DrawText(g, choice.Text, choice.Font,
                        new Rectangle(x + size + Ui.S(6), 0, Math.Max(0, choice.Width - x - size - Ui.S(6)), choice.Height),
                        ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                if (choice.Focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(choice.ClientRectangle, -1, -1), Ui.Accent, choice.BackColor);
            }
            void PaintGroup(object sender, PaintEventArgs e)
            {
                e.Graphics.Clear(_control.BackColor);
                using (var pen = new Pen(Ui.Border)) e.Graphics.DrawRectangle(pen, 0, Ui.S(3), _control.Width-1, _control.Height-Ui.S(3)-1);
                Rectangle title = new Rectangle(Ui.S(10), Ui.S(2), Math.Max(0,_control.Width-Ui.S(20)), Ui.S(22));
                TextRenderer.DrawText(e.Graphics,_control.Text,Ui.BoldFont,title,Ui.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            }
            void PaintButton(object sender,PaintEventArgs e)
            {
                Button button=(Button)sender;
                bool primary=button.BackColor==Ui.SelectedBg || button.BackColor==Ui.Accent;
                Color back=!button.Enabled?Ui.ButtonBg:_pressed?Ui.SelectedBg:_hot?Ui.HoverBg:button.BackColor;
                e.Graphics.Clear(back);
                using(var pen=new Pen(button.Enabled&&button.Focused?Ui.Accent:primary?Ui.AccentBorder:Ui.Border))
                    e.Graphics.DrawRectangle(pen,0,0,button.Width-1,button.Height-1);
                TextFormatFlags flags=TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
                flags|=button.TextAlign==ContentAlignment.MiddleLeft?TextFormatFlags.Left:button.TextAlign==ContentAlignment.MiddleRight?TextFormatFlags.Right:TextFormatFlags.HorizontalCenter;
                TextRenderer.DrawText(e.Graphics,button.Text,button.Font,Rectangle.Inflate(button.ClientRectangle,-Ui.S(4),-1),
                    !button.Enabled?Ui.DisabledText:primary?Ui.Accent:button.ForeColor,flags);
                if(button.Focused)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(button.ClientRectangle,-Ui.S(3),-Ui.S(3)),Ui.Accent,back);
            }
        }

        sealed class BorderWindow : NativeWindow
        {
            readonly Control _owner;
            internal BorderWindow(Control owner) { _owner = owner; AssignHandle(owner.Handle); }
            protected override void WndProc(ref Message message)
            {
                base.WndProc(ref message);
                if (message.Msg != 0x0085 && message.Msg != 0x000F && message.Msg != 0x0007 && message.Msg != 0x0008) return;
                IntPtr dc = GetWindowDC(Handle);
                if (dc == IntPtr.Zero) return;
                try
                {
                    using (Graphics graphics = Graphics.FromHdc(dc))
                    using (var pen = new Pen(_owner.Enabled && _owner.Focused ? Ui.Accent : Ui.Border))
                        graphics.DrawRectangle(pen, 0, 0, _owner.Width - 1, _owner.Height - 1);
                }
                finally { ReleaseDC(Handle, dc); }
            }
        }

        sealed class DarkMenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Ui.PanelBg; } }
            public override Color ImageMarginGradientBegin { get { return Ui.PanelBg; } }
            public override Color ImageMarginGradientMiddle { get { return Ui.PanelBg; } }
            public override Color ImageMarginGradientEnd { get { return Ui.PanelBg; } }
            public override Color MenuBorder { get { return Ui.Border; } }
            public override Color MenuItemBorder { get { return Ui.AccentBorder; } }
            public override Color MenuItemSelected { get { return Ui.HoverBg; } }
            public override Color MenuItemSelectedGradientBegin { get { return Ui.HoverBg; } }
            public override Color MenuItemSelectedGradientEnd { get { return Ui.HoverBg; } }
            public override Color MenuItemPressedGradientBegin { get { return Ui.SelectedBg; } }
            public override Color MenuItemPressedGradientMiddle { get { return Ui.SelectedBg; } }
            public override Color MenuItemPressedGradientEnd { get { return Ui.SelectedBg; } }
            public override Color CheckBackground { get { return Ui.SelectedBg; } }
            public override Color CheckSelectedBackground { get { return Ui.SelectedBg; } }
            public override Color CheckPressedBackground { get { return Ui.SelectedBg; } }
            public override Color SeparatorDark { get { return Ui.Border; } }
            public override Color SeparatorLight { get { return Ui.PanelBg; } }
        }
        sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
        {
            internal DarkMenuRenderer() : base(new DarkMenuColors()) { RoundedEdges = false; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            { e.TextColor = e.Item.Enabled ? Ui.Text : Ui.DisabledText; base.OnRenderItemText(e); }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            { e.ArrowColor = e.Item.Enabled ? Ui.Subtle : Ui.DisabledText; base.OnRenderArrow(e); }
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string subAppName, string subIdList);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr window, IntPtr rectangle, IntPtr region, uint flags);
    }

    internal sealed class ThemedContextMenuStrip : ContextMenuStrip
    {
        internal ThemedContextMenuStrip() { Ui.StyleMenu(this); Opening += delegate { Ui.StyleMenu(this); }; }
    }
    internal sealed class ThemedMenuStrip : MenuStrip
    {
        internal ThemedMenuStrip() { Ui.StyleMenu(this); MenuActivate += delegate { Ui.StyleMenu(this); }; }
    }

    internal sealed class ThemedTabControl : TabControl
    {
        internal ThemedTabControl()
        { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Ui.CardBg);
            for (int i=0;i<TabPages.Count;i++)
            {
                Rectangle bounds=GetTabRect(i);
                using(var back=new SolidBrush(i==SelectedIndex?Ui.SelectedBg:Ui.PanelBg)) e.Graphics.FillRectangle(back,bounds);
                using(var pen=new Pen(Ui.Border)) e.Graphics.DrawRectangle(pen,bounds);
                TextRenderer.DrawText(e.Graphics,TabPages[i].Text,Ui.UiFont,bounds,i==SelectedIndex?Ui.Accent:Ui.Subtle,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>Native TrackBar interaction and theme drawing share the native thumb/channel geometry.</summary>
    internal sealed class ThemedTrackBar : TrackBar
    {
        const int TBM_GETTHUMBRECT = 0x0419;
        const int TBM_GETCHANNELRECT = 0x041A;
        Control _centerReference;
        int _centerHeight = -1, _nativeCenterY;

        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect
        {
            internal int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, out NativeRect rect);

        internal void AlignThumbWith(Control reference)
        {
            int top = ThumbAlignedTop(reference, Top);
            if (Top != top) Top = top;
        }

        internal int ThumbAlignedTop(Control reference, int fallbackTop)
        {
            _centerReference = reference;
            if (!IsHandleCreated || _centerReference == null || _centerReference.IsDisposed ||
                _centerReference.Parent != Parent || Orientation != Orientation.Horizontal) return fallbackTop;

            // Width/value changes move only X. Cache Y until height or handle
            // changes so repeated sidebar layouts need no extra native queries.
            if (_centerHeight != Height)
            {
                NativeRect thumb;
                SendMessage(Handle, TBM_GETTHUMBRECT, IntPtr.Zero, out thumb);
                _nativeCenterY = thumb.Top + (thumb.Bottom - thumb.Top) / 2;
                _centerHeight = Height;
            }
            return _centerReference.Top + _centerReference.Height / 2 - _nativeCenterY;
        }

        void AlignNativeThumb()
        {
            int top = ThumbAlignedTop(_centerReference, Top);
            if (Top != top) Top = top;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            _centerHeight = -1;
            base.OnHandleCreated(e);
            AlignNativeThumb();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            AlignNativeThumb();
        }

        internal ThemedTrackBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            ValueChanged += delegate { Invalidate(); };
            EnabledChanged += delegate { Invalidate(); };
            GotFocus += delegate { Invalidate(); };
            LostFocus += delegate { Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (!IsHandleCreated) return;

            NativeRect thumb, channel;
            SendMessage(Handle, TBM_GETTHUMBRECT, IntPtr.Zero, out thumb);
            SendMessage(Handle, TBM_GETCHANNELRECT, IntPtr.Zero, out channel);
            int x = thumb.Left + (thumb.Right - thumb.Left) / 2;
            int y = thumb.Top + (thumb.Bottom - thumb.Top) / 2;
            bool vertical = Orientation == Orientation.Vertical;

            // A native TrackBar may keep its channel near the top of a tall
            // client area. Height/2 paints a false thumb which cannot be dragged.
            // Native vertical channels also report their long axis in Left/Right.
            int start = channel.Left;
            int end = channel.Right;
            int position = Math.Max(start, Math.Min(end, vertical ? y : x));
            Point first = vertical ? new Point(x, start) : new Point(start, y);
            Point last = vertical ? new Point(x, end) : new Point(end, y);
            Point current = vertical ? new Point(x, position) : new Point(position, y);

            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int width = Math.Max(2, Ui.S(2));
            using (var track = new Pen(Ui.Border, width))
            {
                e.Graphics.DrawLine(track, first, last);
            }
            if (Enabled)
            {
                using (var fill = new Pen(Ui.AccentBorder, width))
                {
                    e.Graphics.DrawLine(fill, vertical ? last : first, current);
                }
            }

            int size = Ui.S(7);
            using (var brush = new SolidBrush(Enabled ? Ui.Subtle : Ui.DisabledText))
            {
                e.Graphics.FillEllipse(brush, x - size / 2, y - size / 2, size, size);
            }
            if (Enabled && Focused && ShowFocusCues)
            {
                int nativeSize = Math.Min(thumb.Right - thumb.Left, thumb.Bottom - thumb.Top);
                int gap = Math.Max(1, Math.Min(Ui.S(2), (nativeSize - size - 2) / 2));
                using (var focus = new Pen(Ui.Accent, Math.Max(1, Ui.S(1))))
                {
                    e.Graphics.DrawEllipse(focus, x - size / 2 - gap, y - size / 2 - gap, size + gap * 2, size + gap * 2);
                }
            }
        }

        protected override void OnChangeUICues(UICuesEventArgs e)
        {
            base.OnChangeUICues(e);
            if (e.ChangeFocus) Invalidate();
        }
    }
}
