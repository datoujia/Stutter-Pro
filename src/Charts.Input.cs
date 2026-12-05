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
    partial class PreviewCanvas
    {
        public int SelectedRow { get { return _selRows.Count > 0 ? _selRows[0] : -1; } }

        public int SelectedCount { get { return _selRows.Count; } }

        public bool IsSelected(int idx) { return _selRows.Contains(idx); }

        public void SetSelectedRow(int idx)
        {
            if (idx < 0 || _res == null || idx >= _res.Rows.Count) SetSelectedRows(null);
            else SetSelectedRows(new int[] { idx });
        }

        public void SetSelectedRows(IEnumerable<int> rows)
        {
            _selRows.Clear();
            if (rows != null && _res != null)
                foreach (int i in rows)
                    if (i >= 0 && i < _res.Rows.Count && !_selRows.Contains(i)) _selRows.Add(i);
            // 选中横线就取消竖线；全空（例如重算后表格暂时无选中）不清竖线，避免重算把竖线选择弄丢
            if (_selRows.Count > 0) { _vLineLeft = -1; _vLineRight = -1; }
            RefreshRange();
            Invalidate();
        }

        public void ClearRowSelection()
        {
            _vLineLeft = -1;
            _vLineRight = -1;
            SetSelectedRows(null);
        }

        public void SetExternalDelta(double delta)
        {
            _extPreview = true;
            _extDelta = delta;
            Invalidate();
        }

        public void ClearExternalDelta()
        {
            _extPreview = false;
            _extDelta = 0;
            Invalidate();
        }

        void ApplySelection(List<int> rows)
        {
            _vLineLeft = -1;
            _vLineRight = -1;
            SetSelectedRows(rows);
            if (SelectionChanged != null) SelectionChanged(new List<int>(_selRows));
        }

        void StartBrush(Point p, bool add)
        {
            // 框选只选横线：一开始就取消竖线
            _vLineLeft = -1;
            _vLineRight = -1;
            _brushOn = true;
            _brushStart = p;
            _brushNow = p;
            _brushAdd = add;
            _brushBase.Clear();
            if (add) _brushBase.AddRange(_selRows);
            Capture = true;
            Invalidate();
        }

        List<int> RowsInRectangle(Rectangle rect)
        {
            List<int> sel = new List<int>();
            if (_res == null) return sel;
            double total = 0;
            foreach (PatternRow r in _res.Rows) total += r.Length;
            if (total <= 0) total = 1;
            double cum = 0;
            for (int i = 0; i < _res.Rows.Count; i++)
            {
                PatternRow r = _res.Rows[i];
                float xa = XOf(cum / total);
                cum += r.Length;
                float xb = XOf(cum / total);
                float y = YOf(r.Sv);
                bool inX = xb >= rect.Left && xa <= rect.Right;
                bool inY = y >= rect.Top - Ui.S(2) && y <= rect.Bottom + Ui.S(2);
                if (inX && inY) sel.Add(i);
            }
            return sel;
        }

        Rectangle BrushRect()
        {
            return Rectangle.FromLTRB(
                Math.Min(_brushStart.X, _brushNow.X), Math.Min(_brushStart.Y, _brushNow.Y),
                Math.Max(_brushStart.X, _brushNow.X), Math.Max(_brushStart.Y, _brushNow.Y));
        }

        List<int> BrushSelection(Rectangle rect)
        {
            List<int> sel = new List<int>();
            if (_brushAdd) sel.AddRange(_brushBase);
            foreach (int i in RowsInRectangle(rect))
                if (!sel.Contains(i)) sel.Add(i);
            sel.Sort();
            return sel;
        }

        void EndBrush()
        {
            _brushOn = false;
            try { Capture = false; } catch { }
            Rectangle rect = BrushRect();
            if (rect.Width < 3 && rect.Height < 3)
            {
                if (!_brushAdd) ApplySelection(new List<int>());
                Invalidate();
                return;
            }

            ApplySelection(BrushSelection(rect));
            Invalidate();
        }

        Rectangle[] ButtonRects()
        {
            // 第一行只留 X-/X+/Y-/Y+（Y 和 Y2 一样宽），整体贴最右；适应挪到第二行
            int[] widths = new int[] { Ui.S(30), Ui.S(30), Ui.S(44), Ui.S(44) };
            int gap = Ui.S(4);
            int total = gap * (widths.Length - 1);
            foreach (int w in widths) total += w;

            int x = _view.Right - total - Ui.S(8);
            int y = _view.Top + Ui.S(6);
            Rectangle[] rs = new Rectangle[widths.Length];
            for (int i = 0; i < widths.Length; i++)
            {
                rs[i] = new Rectangle(x, y, widths[i], Math.Max(16, Ui.S(20)));
                x += widths[i] + gap;
            }
            return rs;
        }

        Rectangle[] ModeRects()
        {
            int gap = Ui.S(4);
            int h = Math.Max(16, Ui.S(20));
            int y = _view.Top + Ui.S(30);
            Rectangle[] rs = new Rectangle[5];

            int x = _view.Left + Ui.S(8);
            rs[0] = new Rectangle(x, y, Ui.S(40), h);
            x += Ui.S(40) + gap;
            rs[1] = new Rectangle(x, y, Ui.S(L.IsEnglish ? 62 : 52), h);

            // 适应 + Y2 按钮靠最右
            int w = Ui.S(44);
            int rx = _view.Right - Ui.S(8) - w;
            rs[4] = new Rectangle(rx, y, w, h);
            rs[3] = new Rectangle(rx - gap - w, y, w, h);
            int fitW = Ui.S(50);
            rs[2] = new Rectangle(rs[3].X - gap - fitW, y, fitW, h);
            return rs;
        }

        /// <summary>
        /// 命中两根“非零长度”横线之间的竖线；返回左段在 _res.Rows 的下标，right 返回右段下标。
        /// 零长度行/数据缺失行不产生可拖竖线（它们的分界和相邻非零行重合，直接跳过）。
        /// </summary>
        public int HitVLine(Point p, out int right)
        {
            right = -1;
            if (_res == null || _res.Rows.Count < 2 || !_plot.Contains(p)) return -1;
            double total = 0;
            foreach (PatternRow r in _res.Rows) total += r.Length;
            if (total <= 0) return -1;

            int best = -1;
            double bestDx = double.MaxValue;
            double cum = 0;
            int prev = -1;
            for (int i = 0; i < _res.Rows.Count; i++)
            {
                if (_res.Rows[i].Length > 1e-6)
                {
                    if (prev >= 0)
                    {
                        float x = XOf(cum / total);
                        double dx = Math.Abs(p.X - x);
                        if (dx <= Ui.S(6) && dx < bestDx)
                        {
                            bestDx = dx;
                            best = prev;
                            right = i;
                        }
                    }
                    prev = i;
                }
                cum += _res.Rows[i].Length;
            }
            return best;
        }

        void SelectVLine(int left, int right)
        {
            _selRows.Clear();
            _vLineLeft = left;
            _vLineRight = right;
            _vDragDelta = 0;
            RefreshRange();
            // 竖线不映射数据表：通知主窗体清空表格选中
            if (SelectionChanged != null) SelectionChanged(new List<int>());
            Invalidate();
        }

        void ClearVLine()
        {
            _vLineLeft = -1;
            _vLineRight = -1;
            _dragVLineOn = false;
            _vDragDelta = 0;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverX = -1;
            _hoverBtn = -1;
            _hoverMode = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_brushOn)
            {
                _brushNow = e.Location;
                Invalidate();
                return;
            }

            int btn = -1;
            Rectangle[] rs = ButtonRects();
            for (int i = 0; i < rs.Length; i++)
                if (Row1Visible(i) && rs[i].Contains(e.Location)) { btn = i; break; }

            int mode = -1;
            if (CycleMode)
            {
                Rectangle[] ms = ModeRects();
                for (int i = 0; i < ms.Length; i++)
                    if (Row2Visible(i) && ms[i].Contains(e.Location)) { mode = i; break; }
            }

            if (btn != _hoverBtn || mode != _hoverMode)
            {
                _hoverBtn = btn;
                _hoverMode = mode;
                Invalidate();
            }
            if (_hoverX != e.X) { _hoverX = e.X; Invalidate(); }

            if (_dragVLineOn)
            {
                _vDragPt = e.Location;
                double total = 0;
                foreach (PatternRow r in _res.Rows) total += r.Length;
                if (total <= 0) total = 1;
                double dt = (e.X - _vDragStartX) * (_x1 - _x0) / Math.Max(1, _contentW) * total;
                _vDragDelta = Math.Max(_vDeltaLo, Math.Min(_vDeltaHi, dt));
                Invalidate();
                return;
            }

            if (_dragSvOn)
            {
                _dragPt = e.Location;
                // 拖到绘图区上下边缘：自动朝对应方向滚动显示范围
                // （_offY 变大 = 显示更高的 SV，所以上边缘要 +、下边缘要 -）
                int margin = Ui.S(16);
                if (e.Y < _plot.Top + margin) ScrollBy(Ui.S(10));
                else if (e.Y > _plot.Bottom - margin) ScrollBy(-Ui.S(10));
                double raw = SvAtY(e.Y) - _dragAnchorSv;
                _dragDelta = Math.Max(_deltaLo, Math.Min(_deltaHi, raw));
                if (DragPreview != null) DragPreview(_dragDelta);
                Invalidate();
            }
            else if (CycleMode && Editable && btn < 0 && mode < 0 && _plot.Contains(e.Location))
            {
                int vr;
                bool overV = HitVLine(e.Location, out vr) >= 0;
                bool overH = HitRow(e.Location) >= 0;
                Cursor = overV ? Cursors.SizeWE : (overH ? Cursors.SizeNS : Cursors.Default);
            }
            else if (CycleMode && Editable)
            {
                Cursor = Cursors.Default;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();

            if (CycleMode)
            {
                Rectangle[] ms = ModeRects();
                for (int i = 0; i < ms.Length; i++)
                {
                    if (!Row2Visible(i) || !ms[i].Contains(e.Location)) continue;
                    if (i == 0) ToggleSv();
                    else if (i == 1) ToggleDist();
                    else if (i == 2) ResetZoom();      // 适应
                    else if (i == 3) ZoomNewOut();
                    else ZoomNewIn();
                    return;
                }
            }

            Rectangle[] rs = ButtonRects();
            for (int i = 0; i < rs.Length; i++)
            {
                if (!Row1Visible(i) || !rs[i].Contains(e.Location)) continue;

                if (i == 0) ZoomOutX();
                else if (i == 1) ZoomInX();
                else if (i == 2) ZoomOutY();
                else ZoomInY();
                return;
            }

            // 单周期图：Ctrl+点横线切换单行；空白处按下开始框选（见 StartBrush/EndBrush）。
            // 非 Ctrl 按在“已选中”的横线上 → 立刻进入整体平移（松手才提交）。
            // 这样刷选 / Ctrl 多选 / 表格选中 / 平移后保持的选中，都不需要再点一次“确认”。
            // 按在未选中的横线上仍只做选择，避免想点选时误拖。
            if (CycleMode && Editable && e.Button == MouseButtons.Left && _plot.Contains(e.Location))
            {
                bool ctrl = CtrlOverride || (Control.ModifierKeys & Keys.Control) != 0;
                int hit = HitRow(e.Location);

                if (ctrl)
                {
                    // Ctrl 不能选择竖线；已经选中竖线时，按 Ctrl 立即取消
                    if (_vLineLeft >= 0) { ClearVLine(); return; }
                    if (hit >= 0)
                    {
                        // Ctrl+点横线：把这一行加进/移出选择
                        List<int> sel = new List<int>(_selRows);
                        if (sel.Contains(hit)) sel.Remove(hit);
                        else { sel.Add(hit); sel.Sort(); }
                        ApplySelection(sel);
                    }
                    else StartBrush(e.Location, true);   // Ctrl+空白处拖 = 追加框选
                    return;
                }

                int vRight = -1;
                int vHit = hit < 0 ? HitVLine(e.Location, out vRight) : -1;
                if (vHit >= 0)
                {
                    if (_vLineLeft != vHit || _vLineRight != vRight)
                    {
                        // 第一次单击：只选中竖线（不映射数据表）
                        SelectVLine(vHit, vRight);
                        return;
                    }

                    // 已选中：再次按住开始左右拖动（改左右两段的长度占比）
                    double[] vr = VLineRangeProvider == null ? null : VLineRangeProvider(vHit, vRight);
                    if (vr == null || vr.Length < 2 || vr[1] <= vr[0] + 1e-12) return;
                    _vLineLeft = vHit;
                    _vLineRight = vRight;
                    _vLeft0 = _res.Rows[vHit].Length;
                    _vRight0 = _res.Rows[vRight].Length;
                    // 以竖线自身的位置作为拖动起点：即使按在命中容差边缘，第一次移动后线也正好跟光标重合
                    double totalLen = 0;
                    foreach (PatternRow rr in _res.Rows) totalLen += rr.Length;
                    if (totalLen <= 0) totalLen = 1;
                    _vDragStartX = (int)XOf((VLineCumulative(vHit) + _vLeft0) / totalLen);
                    _vDragDelta = 0;
                    _vDeltaLo = vr[0];
                    _vDeltaHi = vr[1];
                    _vDragPt = e.Location;
                    _dragVLineOn = true;
                    Capture = true;
                    Invalidate();
                    return;
                }

                if (hit < 0)
                {
                    // 空白处按下：开始框选（单击 = 取消选择）；框选会取消竖线
                    StartBrush(e.Location, false);
                    return;
                }

                if (!_selRows.Contains(hit))
                {
                    // 按在未选中的横线上：只选中它（点在已有多选里时则保留整组，下一句开始拖）
                    ApplySelection(new List<int> { hit });
                    if (RowPicked != null) RowPicked(hit);
                    return;
                }

                // 已选中：直接拖 —— 所有选中的行一起平移同一个增量
                double[] rng = BatchRangeProvider == null ? null : BatchRangeProvider();
                if (rng == null || rng.Length < 2 || rng[1] <= rng[0] + 1e-9) return;

                _dragRows.Clear();
                foreach (int idx in _selRows)
                    if (idx >= 0 && idx < _res.Rows.Count) _dragRows.Add(idx);
                if (_dragRows.Count == 0) return;

                _dragSvOn = true;
                _dragAnchorSv = SvAtY(e.Y);
                _dragDelta = 0;
                _deltaLo = rng[0];
                _deltaHi = rng[1];
                _dragPt = e.Location;
                Capture = true;
                Invalidate();
                return;
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragVLineOn)
            {
                _dragVLineOn = false;
                try { Capture = false; } catch { }
                double d = _vDragDelta;
                _vDragDelta = 0;
                if (Math.Abs(d) > 1e-9 && VLineCommitted != null)
                    VLineCommitted(_vLineLeft, _vLineRight, d);
                Invalidate();
                return;
            }

            if (_brushOn)
            {
                EndBrush();
                return;
            }

            if (_dragSvOn)
            {
                _dragSvOn = false;
                try { Capture = false; } catch { }
                double d = _dragDelta;
                _dragDelta = 0;
                if (Math.Abs(d) > 1e-9 && DragCommitted != null) DragCommitted(d);
                Invalidate();
                return;
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            // 纵轴范围被扩大时，允许一边拖一边用滚轮看（滚轮向上 = 看更高的 SV）
            if (CycleMode && _contentH > _plot.Height + 1)
            {
                ScrollBy(Math.Sign(e.Delta) * Ui.S(24));
                return;
            }
            base.OnMouseWheel(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && _dragVLineOn)
            {
                // 取消竖线拖动：增量归零、不写数据，竖线保持选中
                _dragVLineOn = false;
                _vDragDelta = 0;
                try { Capture = false; } catch { }
                Invalidate();
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Escape && _dragSvOn)
            {
                // 强制脱离拖动：增量归零（还没写回数据）
                _dragSvOn = false;
                _dragDelta = 0;
                if (DragPreview != null) DragPreview(0);
                try { Capture = false; } catch { }
                Invalidate();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

    }
}
