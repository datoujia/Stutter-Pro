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

// ======================================================================
// Stutter Pro 2.0 —— MainForm 区域 partial：数据表 / 图表联动 / 行操作
//
// 本文件是 partial class MainForm 的“表格与图表联动”区域：
//   · 表格 ↔ 单周期图：选中同步（SelectGridRows / SyncChartSelection）、批量平移
//     （ChartBatchRange / ApplyBatchDelta / UpdateBatchMode）、竖线预览（VLine*）
//   · 数据行：增删/拖动排序/时间列、自动行与第二补齐行身份、溢出/出界标红
//   · 拆分与平滑：两行/多级/按长度拆分，一级/二级平滑；数据表和共享 NOTE 的编辑历史
//   · 剪贴板读取重试、手动行上限（MaxRows = 997）与计数
//
// MainForm 是 partial class：其余区域见 MainForm.Project.cs / MainForm.Ui.cs / MainForm.Logic.cs，
// 模块地图与关键约定见 Program.cs 顶部注释（本文件不再重复整张表）。
// ======================================================================

namespace StutterPro
{
    partial class MainForm
    {
        /// <summary>图上选中变了（单击 / Ctrl / 刷选）：把对应的表格行整行选中；-1 跳过。</summary>
        void OnChartSelectionChanged(List<int> rows)
        {
            if (_chartSelSync) return;   // 表格→图同步时自己触发的，忽略回声
            SelectGridRows(rows);
        }

        /// <summary>
        /// 把图上的行下标（_res.Rows）同步成表格的整行选中；`_chartSelSync` 防止 SelectionChanged 回声。
        /// 只用于普通表（_chartRows 已建好）；-1 / 越界直接跳过。
        /// </summary>
        void SelectGridRows(List<int> chartRows)
        {
            int lastRow = -1;
            _chartSelSync = true;
            try
            {
                _grid.ClearSelection();
                bool first = true;
                if (chartRows != null)
                {
                    foreach (int idx in chartRows)
                    {
                        if (idx < 0 || idx >= _chartRows.Count) continue;
                        int row = _chartRows[idx];
                        if (row < 0 || row >= _grid.Rows.Count) continue;
                        if (first)
                        {
                            _grid.CurrentCell = _grid.Rows[row].Cells[1];
                            first = false;
                        }
                        for (int c = 0; c < _grid.Columns.Count; c++)
                            _grid.Rows[row].Cells[c].Selected = true;
                        lastRow = row;
                    }
                }
            }
            finally { _chartSelSync = false; }
            // 刷选可能跨屏：只把 CurrentCell 设到第一行时，最后一行仍在屏幕外，这里补一次滚动。
            if (lastRow >= 0) EnsureRowVisible(lastRow);
            UpdateBatchMode();
        }

        /// <summary>让指定行进入表格可视区（不改变选中/当前格）。</summary>
        void EnsureRowVisible(int row)
        {
            if (_grid == null || row < 0 || row >= _grid.Rows.Count) return;
            try
            {
                int shown = _grid.DisplayedRowCount(false);
                int first = _grid.FirstDisplayedScrollingRowIndex;
                if (shown <= 0 || first < 0) return;
                if (row < first) _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, row);
                else if (row >= first + shown)
                    _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, row - shown + 1);
            }
            catch { }
        }

        /// <summary>
        /// 重算后统一重建“图行 → 表格行”映射，并按表格当前选中恢复图上高亮与批量模式。
        /// `editable=false`（映射表）时清空选择并收起批量条。
        /// </summary>
        void SyncChartSelection(Result res, bool editable)
        {
            _chartRows = editable ? MapChartRows(res) : new List<int>();
            _cycle.Editable = editable;
            if (!editable)
            {
                _cycle.SetSelectedRows(null);
                if (_grid != null) _grid.SetBatchMode(false);
                return;
            }

            List<int> chartSel = new List<int>();
            foreach (int row in _grid.SelectedRowIndices())
            {
                int idx = _chartRows.IndexOf(row);
                if (idx >= 0 && !chartSel.Contains(idx)) chartSel.Add(idx);
            }
            _cycle.SetSelectedRows(chartSel);
            UpdateBatchMode();
        }

        /// <summary>
        /// 所有选中行可以整体平移的增量范围：先取各自可行范围的交集，
        /// 再把“自动行的 SV 必须留在 0.01~10”换算成增量范围一起取交集
        /// （autoSv(δ) = 当前自动 SV − δ × Σ选中长度 / 自动段长度）。
        /// 只统计 SV 可编辑的行；自动行自己不参与平移，但它的范围会限制整体增量。
        /// </summary>
        double[] ChartBatchRange()
        {
            if (_grid == null || !_cycle.Editable) return null;
            double lo = double.MinValue, hi = double.MaxValue;
            double selLen = 0;
            bool any = false;
            bool special = false;   // 选中了自动行/第二补齐行：它们的 SV 也是输入量
            foreach (int row in _grid.SelectedRowIndices())
            {
                if (row < 0 || row >= _grid.Rows.Count) continue;
                DataGridViewRow r = _grid.Rows[row];
                // 自动行/第二补齐行只要 SV 格可写（不勾维持平均或有第二补齐）就能拖
                if (r.IsNewRow || r.Cells[2].ReadOnly) continue;
                if (PatternGrid.IsAuto(r) || _grid.IsActiveSecond(r)) special = true;
                double sv, len;
                if (!TryNum(Str(r.Cells[2].Value), out sv)) continue;
                double l, h;
                _grid.CellRange(row, 2, out l, out h);
                if (h <= l + 1e-9) continue;
                if (l - sv > lo) lo = l - sv;
                if (h - sv < hi) hi = h - sv;
                if (TryNum(Str(r.Cells[1].Value), out len) && len > 0) selLen += len;
                any = true;
            }
            if (!any) return null;

            // 维持平均速度时，自动行的 SV 由其它行决定：移动选中行后它要留在 0.01~10。
            // 用引擎结果（AutoSv/AutoLength）而不是表格显示值：显示值是四舍五入过的，且可能尚未刷新。
            // 选中自动行/第二补齐行时，它们的 SV 本身就是变量，这条约束不再适用（各自的 CellRange 已含解算条件）。
            if (!special && _keepAvg.Checked && selLen > 1e-9 && _cycleRes != null &&
                _cycleRes.HasAuto && _cycleRes.AutoLength > 1e-9)
            {
                double autoSv = _cycleRes.AutoSv;
                double autoLen = _cycleRes.AutoLength;
                double d1 = (autoSv - 10.0) * autoLen / selLen;
                double d2 = (autoSv - 0.01) * autoLen / selLen;
                double dl = Math.Min(d1, d2), dh = Math.Max(d1, d2);
                if (dl > lo) lo = dl;
                if (dh < hi) hi = dh;
            }
            if (hi <= lo + 1e-9) return null;
            return new double[] { lo, hi };
        }

        /// <summary>当前表格里的手动行（和 Recompute 建 pattern 的过滤一致），竖线预览不能读模型里可能过期的行。</summary>
        List<PatternRow> GridPattern()
        {
            List<PatternRow> pattern = new List<PatternRow>();
            if (_grid == null) return pattern;
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                DataGridViewRow row = _grid.Rows[i];
                if (row.IsNewRow || PatternGrid.IsAuto(row)) continue;
                double len, sv;
                if (!TryNum(Str(row.Cells[1].Value), out len)) continue;
                if (!TryNum(Str(row.Cells[2].Value), out sv)) continue;
                if (len <= 0 && sv <= 0) continue;
                pattern.Add(new PatternRow(len, sv, pattern.Count + 1));
            }
            return pattern;
        }

        /// <summary>
        /// 竖线拖动范围：左右两段至少 1e-6；只有手动行的长度能改，自动行/第二补齐行由引擎重算。
        /// 用 SvEngine.Generate 做候选模拟（不写表格、不触发 Recompute）。
        /// 返回 { minDelta, maxDelta }（左段长度的增量）。
        /// </summary>
        double[] VLineRange(int leftIdx, int rightIdx)
        {
            Result res = _cycleRes;
            if (res == null || _grid == null || leftIdx < 0 || rightIdx >= res.Rows.Count ||
                leftIdx >= rightIdx) return new double[] { 0, 0 };

            PatternRow lr = res.Rows[leftIdx];
            PatternRow rr = res.Rows[rightIdx];
            bool lManual = IsManualForVLine(leftIdx, lr);
            bool rManual = IsManualForVLine(rightIdx, rr);
            if (!lManual && !rManual) return new double[] { 0, 0 };

            List<PatternRow> basePattern = GridPattern();
            if (basePattern.Count == 0) return new double[] { 0, 0 };

            double lLen, rLen;
            if (!VLineTry(basePattern, lr, rr, lManual, rManual, 0, out lLen, out rLen))
                return new double[] { 0, 0 };

            double max = Math.Max(1e-6, Math.Max(lr.Length, rr.Length));
            double step = Math.Max(1e-5, max / 200.0);
            double hi = 0, lo = 0;
            double tl, tr;
            while (hi + step <= max && VLineTry(basePattern, lr, rr, lManual, rManual,
                    hi + step, out tl, out tr)) hi += step;
            if (VLineTry(basePattern, lr, rr, lManual, rManual, Math.Min(max, hi + step), out tl, out tr))
                hi = Math.Min(max, hi + step);
            else hi = VLineTighten(basePattern, lr, rr, lManual, rManual, hi, hi + step);

            while (lo - step >= -max && VLineTry(basePattern, lr, rr, lManual, rManual,
                    lo - step, out tl, out tr)) lo -= step;
            if (VLineTry(basePattern, lr, rr, lManual, rManual, Math.Max(-max, lo - step), out tl, out tr))
                lo = Math.Max(-max, lo - step);
            else lo = VLineTighten(basePattern, lr, rr, lManual, rManual, lo, lo - step);

            return new double[] { lo, hi };
        }

        bool IsManualForVLine(int idx, PatternRow r)
        {
            return r != null && r.Kind == RowKind.Manual &&
                   idx >= 0 && idx < _chartRows.Count && _chartRows[idx] >= 0;
        }

        double VLineTighten(List<PatternRow> basePattern, PatternRow lr, PatternRow rr,
                            bool lManual, bool rManual, double good, double bad)
        {
            double l, r;
            for (int i = 0; i < 24; i++)
            {
                double mid = (good + bad) * 0.5;
                if (VLineTry(basePattern, lr, rr, lManual, rManual, mid, out l, out r)) good = mid;
                else bad = mid;
            }
            return good;
        }

        bool VLineTry(List<PatternRow> basePattern, PatternRow lr, PatternRow rr,
                      bool lManual, bool rManual, double delta, out double lLen, out double rLen)
        {
            lLen = rLen = 0;
            if (Math.Abs(delta) < 1e-12)
            {
                lLen = lr.Length;
                rLen = rr.Length;
                return lLen > 1e-6 && rLen > 1e-6;
            }

            List<PatternRow> p = new List<PatternRow>();
            foreach (PatternRow q in basePattern)
                p.Add(new PatternRow(q.Length, q.Sv, q.Order));

            if (lManual)
            {
                PatternRow q = FindPatternByOrder(p, lr.Order);
                if (q == null) return false;
                q.Length += delta;
                if (q.Length <= 1e-6) return false;
            }
            if (rManual)
            {
                PatternRow q = FindPatternByOrder(p, rr.Order);
                if (q == null) return false;
                q.Length -= delta;
                if (q.Length <= 1e-6) return false;
            }

            Result cand = SvEngine.Generate(p, _notes.Text, CopyConfig(_cfg));
            PatternRow cl = FindResultRow(cand, lr);
            PatternRow cr = FindResultRow(cand, rr);
            if (cl == null || cr == null) return false;
            lLen = cl.Length;
            rLen = cr.Length;
            if (lLen <= 1e-6 || rLen <= 1e-6) return false;

            // 第二补齐/自动段长度也必须是有效解；0 长度行本身允许存在，但解算不能退化
            if (cand.HasSecond && (cand.AutoLength <= 1e-6 || cand.SecondLength <= 1e-6)) return false;
            if (cand.SecondFillInvalidLength) return false;
            return true;
        }

        static PatternRow FindPatternByOrder(List<PatternRow> p, int order)
        {
            foreach (PatternRow q in p) if (q.Order == order) return q;
            return null;
        }

        static PatternRow FindResultRow(Result res, PatternRow src)
        {
            if (res == null) return null;
            foreach (PatternRow q in res.Rows)
            {
                if (src.Kind == RowKind.Auto && q.Kind == RowKind.Auto) return q;
                if (src.Kind == RowKind.Second && q.Kind == RowKind.Second) return q;
                if (src.Kind == RowKind.Manual && q.Kind == RowKind.Manual && q.Order == src.Order) return q;
            }
            return null;
        }

        double[] VLineLengths(int leftIdx, int rightIdx, double delta)
        {
            Result res = _cycleRes;
            if (res == null || leftIdx < 0 || rightIdx >= res.Rows.Count) return null;
            PatternRow lr = res.Rows[leftIdx];
            PatternRow rr = res.Rows[rightIdx];
            List<PatternRow> basePattern = GridPattern();
            double l, r;
            if (VLineTry(basePattern, lr, rr, IsManualForVLine(leftIdx, lr),
                         IsManualForVLine(rightIdx, rr), delta, out l, out r))
                return new double[] { l, r };
            return new double[] { lr.Length, rr.Length };
        }

        void CommitVLine(int leftIdx, int rightIdx, double delta)
        {
            Result res = _cycleRes;
            if (delta == 0 || res == null || leftIdx < 0 || rightIdx < 0 || leftIdx >= res.Rows.Count || rightIdx >= res.Rows.Count ||
                leftIdx >= _chartRows.Count || rightIdx >= _chartRows.Count) return;
            PatternRow lr = res.Rows[leftIdx];
            PatternRow rr = res.Rows[rightIdx];
            bool lManual = IsManualForVLine(leftIdx, lr);
            bool rManual = IsManualForVLine(rightIdx, rr);
            double left = 0, right = 0;
            bool changeLeft = lManual && TryNum(Str(_grid.Rows[_chartRows[leftIdx]].Cells[1].Value), out left)
                && SvEngine.QLen(left + delta) != left;
            bool changeRight = rManual && TryNum(Str(_grid.Rows[_chartRows[rightIdx]].Cells[1].Value), out right)
                && SvEngine.QLen(right - delta) != right;
            if (!changeLeft && !changeRight) return;
            PushUndo();
            if (changeLeft) _grid.Rows[_chartRows[leftIdx]].Cells[1].Value = SvEngine.NumLen(left + delta);
            if (changeRight) _grid.Rows[_chartRows[rightIdx]].Cells[1].Value = SvEngine.NumLen(right - delta);
            MarkDirty();
            Recompute();
        }

        /// <summary>
        /// 把增量应用到表格里所有选中的可编辑行（图上选中已同步到表格），夹在 0.01~10 内；
        /// 先收掉两边预览，再重算。
        /// </summary>
        void ApplyBatchDelta(double delta)
        {
            // 表格滑条/折线图的临时预览都要收掉
            if (_grid != null) _grid.SetBatchDelta(0);
            if (_cycle != null) _cycle.ClearExternalDelta();
            if (Math.Abs(delta) < 1e-9) return;
            List<int> rows = new List<int>();
            List<double> vals = new List<double>();
            foreach (int row in _grid.SelectedRowIndices())
            {
                if (row < 0 || row >= _grid.Rows.Count) continue;
                DataGridViewRow r = _grid.Rows[row];
                // 自动行/第二补齐行只要 SV 格可写，就和普通行一样参与拖动
                if (r.IsNewRow || r.Cells[2].ReadOnly) continue;
                double sv;
                if (!TryNum(Str(r.Cells[2].Value), out sv)) continue;
                double nv = Math.Round(sv + delta, 4, MidpointRounding.AwayFromZero);
                // 逐行再按 CellRange 夹一次：表头给出的 BatchLo/BatchHi 可能在选中变化后过期，
                // 不能只依赖 0.01~10（否则可能把某行推出它自己的可行区间）。
                double lo, hi;
                _grid.CellRange(row, 2, out lo, out hi);
                if (hi < lo) { double tmp = lo; lo = hi; hi = tmp; }
                if (lo < 0.01) lo = 0.01;
                if (hi > 10) hi = 10;
                if (nv < lo) nv = lo;
                if (nv > hi) nv = hi;
                if (nv == sv) continue;
                rows.Add(row);
                vals.Add(nv);
            }
            if (rows.Count == 0) return;

            PushUndo();
            for (int i = 0; i < rows.Count; i++)
                _grid.Rows[rows[i]].Cells[2].Value = vals[i].ToString("0.####", CultureInfo.InvariantCulture);
            MarkDirty();
            Recompute();
            if (_grid != null) _grid.SetBatchDelta(0);
            if (_cycle != null) _cycle.ClearExternalDelta();
            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("已把 {0} 行的 SV 整体 {1}", "Adjusted the SV of {0} rows by {1}."),
                rows.Count, (delta >= 0 ? "+" : "") + Fmt(delta));
        }

        /// <summary>折线图拖动中：把增量同步到表头拖动条/输入框（不写数据）。</summary>
        void OnChartDragPreview(double delta)
        {
            if (_grid != null) _grid.SetBatchDelta(delta);
        }

        /// <summary>数据表选中变了：把对应的行同步成图上的高亮（普通表才有效，_chartSelSync 防回声）。</summary>
        void SyncChartSelectionFromGrid()
        {
            if (_chartSelSync || _cycle == null || !_cycle.Editable) return;
            List<int> sel = new List<int>();
            foreach (int row in _grid.SelectedRowIndices())
            {
                int idx = _chartRows.IndexOf(row);
                if (idx >= 0 && !sel.Contains(idx)) sel.Add(idx);
            }
            _cycle.SetSelectedRows(sel);
            UpdateBatchMode();
        }

        /// <summary>选中至少 2 行、且存在可行的整体增量范围时，启用 SV 表头的批量拖动条/输入框；否则收起。</summary>
        void UpdateBatchMode()
        {
            if (_grid == null) return;
            int n = _grid.SelectedRowIndices().Count;
            double[] rng = n >= 2 ? ChartBatchRange() : null;
            if (rng != null)
            {
                _grid.SetBatchRange(rng[0], rng[1]);
                _grid.SetBatchMode(true);
            }
            else
            {
                _grid.SetBatchMode(false);
            }
        }

        void LoadSample()
        {
            _busy = true;
            _notes.Text = SampleNotes;
            _grid.Rows.Clear();
            // 示例：3 段手动行（按时间顺序），自动补齐段放在最前面（_autoRowIndex = 0）
            _grid.Rows.Add("", "0.2", "0.3");
            _grid.Rows.Add("", "0.2", "0.9");
            _grid.Rows.Add("", "0.4", "1.5");
            _autoRowIndex = 0;
            _busy = false;
            Recompute();
        }

        void InsertRowAt(int index)
        {
            if (!CanAddRows(1)) return;
            PushUndo();
            if (index < 0) index = 0;
            if (index > _grid.Rows.Count) index = _grid.Rows.Count;

            // 插在自动段之前时，自动段要跟着往下让一格，否则它的相对位置会往上跑
            int ai = _grid.AutoIndex();
            int autoAt = ai >= 0 ? ai : _autoRowIndex;
            _autoRowIndex = (index <= autoAt) ? autoAt + 1 : autoAt;

            _grid.Rows.Insert(index, "", "", "", "", "");
            Recompute();
        }

        void DeleteRowAt(int index)
        {
            if (index < 0 || index >= _grid.Rows.Count) return;
            if (PatternGrid.IsAuto(_grid.Rows[index])) return;

            PushUndo();

            int ai = _grid.AutoIndex();
            int autoAt = ai >= 0 ? ai : _autoRowIndex;
            _autoRowIndex = (index < autoAt) ? autoAt - 1 : autoAt;

            _grid.Rows.RemoveAt(index);
            Recompute();
        }

        /// <summary>把手拖完、行顺序变了：自动行的物理行号对齐到新位置，再整表重算。</summary>
        void OnGridReordered()
        {
            int a = _grid.AutoIndex();
            if (a >= 0) _autoRowIndex = a;
            Recompute();
        }

        static readonly Color AutoBackColor = Ui.AutoRowBg;      // 自动补齐段的橙色底

        static readonly Color OverflowRowBack = Ui.ErrorRowBg;

        static readonly Color OverflowColBack = Ui.ErrorCellBg;

        /// <summary>读剪贴板：别的程序短暂占用时重试几次。</summary>
        static string GetClipboardText()
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    if (Clipboard.ContainsText()) return Clipboard.GetText();
                    return "";
                }
                catch (Exception) { System.Threading.Thread.Sleep(40); }
            }
            return null;
        }

        /// <summary>剪贴板偶尔被别的程序占用，重试几次再放弃。</summary>
        static bool TrySetClipboard(string text)
        {
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetText(text); return true; }
                catch (Exception) { System.Threading.Thread.Sleep(40); }
            }
            return false;
        }

        /// <summary>
        /// 能不能把某一行设成自动补齐行：单行选择（不是多选）、这行不是自动行/溢出标红行，
        /// 并且当前数据表确实有自动补齐段、它算出来的 SV 也没溢出（在 0.01~10 内）。
        /// </summary>
        bool CanSetAutoRow(int row)
        {
            if (row < 0 || row >= _grid.Rows.Count) return false;
            if (_grid.MultiRowSelected) return false;
            DataGridViewRow r = _grid.Rows[row];
            if (r.IsNewRow || PatternGrid.IsAuto(r)) return false;
            if (_droppedRowsMarked.Contains(r)) return false;
            if (PatternGrid.IsBlankCell(r, 1) || PatternGrid.IsBlankCell(r, 2)) return false;   // 空行没意义
            double tmp;
            if (!TryNum(Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture), out tmp)) return false;
            if (!TryNum(Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture), out tmp)) return false;

            Result res = _cycleRes;
            if (res == null || !res.HasAuto || res.AutoSvClamped) return false;
            // 注意：自动段长度为 0（表格铺满）时也要允许，否则就没法把别的行设成自动行了
            return res.AutoSv >= 0.01 && res.AutoSv <= 10;
        }

        /// <summary>
        /// 第二补齐模式的界面收尾：把解出的长度写回第二补齐格；
        /// 自动行在第二补齐模式下 SV 是“给定值”，那一格变白、可编辑（不跟着行变成橙底）。
        /// </summary>
        void ApplySecondAutoVisual(Result res)
        {
            int autoI = _grid.AutoIndex();
            int secIdx = _keepAvg.Checked ? _grid.SecondIndex() : -1;
            _busy = true;
            try
            {
                if (secIdx >= 0 && secIdx < _grid.Rows.Count)
                {
                    DataGridViewRow sec = _grid.Rows[secIdx];
                    if (res.HasSecond)
                        sec.Cells[1].Value = PatternLengthText(res.SecondLength, Current.Current.Current.PreserveLengthPrecision);
                    sec.Cells[1].ReadOnly = true;
                    // 铺满时（长度 0）标红提示；平时保持自动补齐的橙色
                    sec.Cells[1].Style.BackColor = res.ZeroFill ? OverflowRowBack : AutoBackColor;
                    sec.Cells[2].ReadOnly = false;
                }
                if (autoI >= 0 && autoI < _grid.Rows.Count)
                {
                    DataGridViewRow ar = _grid.Rows[autoI];
                    // 铺满时自动段长度 0：长度格标红
                    ar.Cells[1].Style.BackColor = res.ZeroFill ? OverflowRowBack : Color.Empty;
                    if (secIdx >= 0)
                    {
                        ar.Cells[2].Style.BackColor = Ui.FieldBg;   // 给定的 SV：普通白格
                        ar.Cells[2].ReadOnly = false;
                        ar.Cells[1].ReadOnly = true;
                    }
                    else
                    {
                        // 回到自动行的橙色底；但别把“SV 出界整列标红”的红色擦掉
                        if (ar.Cells[2].Style.BackColor == Ui.FieldBg)
                            ar.Cells[2].Style.BackColor = Color.Empty;
                        ApplyAutoReadOnly(ar);
                    }
                }
                else if (secIdx < 0)
                {
                    for (int i = 0; i < _grid.Rows.Count; i++)
                    {
                        DataGridViewRow r = _grid.Rows[i];
                        if (r.IsNewRow || PatternGrid.IsAuto(r)) continue;
                        r.Cells[1].ReadOnly = false;
                    }
                }
            }
            finally { _busy = false; }
        }

        /// <summary>
        /// 能不能把某行的“长度占比”格设成第二补齐格：单行选择、非自动/非第二补齐/非溢出标红/非空行，
        /// 当前有自动补齐段、自动 SV 不溢出、且 Σ长度(手动) &lt; 1。
        /// </summary>
        bool CanSetSecondAuto(int row, int col)
        {
            if (!_keepAvg.Checked || col != 1) return false;
            if (row < 0 || row >= _grid.Rows.Count) return false;
            if (_grid.MultiRowSelected) return false;
            DataGridViewRow r = _grid.Rows[row];
            if (r.IsNewRow || PatternGrid.IsAuto(r) || PatternGrid.IsSecond(r)) return false;
            if (_droppedRowsMarked.Contains(r)) return false;
            if (PatternGrid.IsBlankCell(r, 1) || PatternGrid.IsBlankCell(r, 2)) return false;
            double tmp;
            if (!TryNum(Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture), out tmp)) return false;
            if (!TryNum(Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture), out tmp)) return false;

            Result res = _cycleRes;
            if (res == null || !res.HasAuto || res.AutoSvClamped) return false;
            if (res.AutoSv < 0.01 || res.AutoSv > 10) return false;
            if (res.SumLength >= 1 - 1e-9) return false;          // 必须还有空位补两段
            return true;
        }

        /// <summary>把某行的长度格设成“第二补齐格”：它的长度由引擎解，SV 仍是普通输入。</summary>
        void SetSecondAuto(int row)
        {
            if (!CanSetSecondAuto(row, 1)) return;
            PushUndo();
            int old = _grid.SecondIndex();
            _busy = true;
            try
            {
                if (old >= 0 && old != row)
                {
                    _grid.Rows[old].Tag = null;
                    _grid.Rows[old].Cells[1].ReadOnly = false;
                }
                _grid.Rows[row].Tag = PatternGrid.SecondTag;
            }
            finally { _busy = false; }

            RememberAutoSv(_grid.AutoIndex(), !_keepAvg.Checked || old >= 0);
            Current.Dirty = true;
            Recompute();
            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("第 {0} 行已设为第二补齐格（长度由软件求解）",
                "Row {0} now contains the second fill cell. Its length is calculated automatically."), row + 1);
        }

        /// <summary>取消第二补齐格：长度停止求解，保留当前数值当普通数据。</summary>
        void CancelSecondAuto(int row)
        {
            if (row < 0 || row >= _grid.Rows.Count) return;
            if (!PatternGrid.IsSecond(_grid.Rows[row])) return;

            PushUndo();

            _busy = true;
            try
            {
                _grid.Rows[row].Tag = null;
                _grid.Rows[row].Cells[1].ReadOnly = false;
            }
            finally { _busy = false; }

            Current.Dirty = true;
            Recompute();
            _status.ForeColor = Ui.Subtle;
            _status.Text = L.T("已取消第二补齐格", "Second fill cell cleared.");
        }

        /// <summary>只有手动输入长度的普通数据行可以拆分，含暂停求解的第二补齐格。</summary>
        bool CanSplitRow(int row)
        {
            if (row < 0 || row >= _grid.Rows.Count) return false;
            DataGridViewRow r = _grid.Rows[row];
            if (r.IsNewRow || PatternGrid.IsAuto(r) || _grid.IsActiveSecond(r)) return false;
            double len, sv;
            if (!TryNum(Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture), out len)) return false;
            if (!TryNum(Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture), out sv)) return false;
            return len > 0;
        }

        /// <summary>要拆分的行：多选时 = 选中的全部行；否则 = 右键那一行。</summary>
        List<int> RowsToSplit()
        {
            List<int> list = new List<int>();
            if (_grid.MultiRowSelected) list.AddRange(_grid.SelectedRowIndices());
            else if (_grid.ContextRow >= 0 && _grid.ContextRow < _grid.Rows.Count) list.Add(_grid.ContextRow);
            list.Sort();
            return list;
        }

        /// <summary>这些行能不能拆：非空，且每一行都是普通数据行（自动行/第二补齐行/空行/非法行都不行）。</summary>
        bool CanSplitRows(List<int> rows)
        {
            if (rows == null || rows.Count == 0) return false;
            foreach (int row in rows)
                if (!CanSplitRow(row)) return false;
            return true;
        }

        /// <summary>「拆分」：把选中的行各拆成两行（长度各一半、SV 相同）。</summary>
        void SplitSelectedRows(int parts)
        {
            List<int> rows = RowsToSplit();
            if (!CanSplitRows(rows)) return;
            SplitRows(rows, parts);
        }

        /// <summary>「多级拆分」：先弹窗问平均分成几份（2~64），再对选中的行各拆一次。</summary>
        void SplitSelectedRowsMulti()
        {
            List<int> rows = RowsToSplit();
            if (!CanSplitRows(rows)) return;
            using (SplitCountForm f = new SplitCountForm())
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                SplitRows(rows, f.Count);
            }
        }

        /// <summary>「按长度拆分」：弹窗填每份长度 + 余数位置/并入策略，再对选中的行各拆一次。</summary>
        void SplitSelectedRowsByLength()
        {
            List<int> rows = RowsToSplit();
            if (!CanSplitRows(rows)) return;

            // 多选时上界取各原长度的最小值
            double minLen = double.MaxValue;
            foreach (int row in rows)
            {
                double len;
                if (TryNum(Convert.ToString(_grid.Rows[row].Cells[1].Value, CultureInfo.InvariantCulture), out len) &&
                    len < minLen) minLen = len;
            }
            if (minLen == double.MaxValue || minLen <= 0.001) return;

            using (SplitLengthForm f = new SplitLengthForm(minLen))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                SplitRowsByLength(rows, f.Part, f.RemainderFirst, f.MergeMode);
            }
        }

        /// <summary>
        /// 按“每份长度”拆：每行拆成若干个 part，剩下的余数按选定策略放首/尾、并入相邻段或单独成段。
        /// 长度用整数微单位算，保证各段之和严格等于原来那一行。
        /// </summary>
        void SplitRowsByLength(List<int> rows, double part, bool remainderFirst, int mergeMode)
        {
            if (!CanSplitRows(rows)) return;
            long p6 = (long)Math.Round(part * 1e6);
            if (p6 < 1000) return;

            // 先算总共会多出多少行：超过 MaxRows 上限就整段放弃（避免只拆一半）
            int extraRows = 0;
            for (int k = 0; k < rows.Count; k++)
            {
                double lv;
                if (!TryNum(Convert.ToString(_grid.Rows[rows[k]].Cells[1].Value, CultureInfo.InvariantCulture), out lv)) continue;
                long l6v = (long)Math.Round(lv * 1e6);
                if (p6 >= l6v) continue;
                long nv = l6v / p6;
                long rv = l6v - nv * p6;
                bool mergeV = rv > 0 && (mergeMode == 0 ? true : mergeMode == 1 ? false : rv * 2 < p6);
                long segs = nv + ((rv > 0 && !mergeV) ? 1 : 0);
                extraRows += (int)segs - 1;
            }
            if (extraRows == 0 || !CanAddRows(extraRows)) return;

            PushUndo();

            _busy = true;
            try
            {
                for (int k = rows.Count - 1; k >= 0; k--)
                {
                    int row = rows[k];
                    DataGridViewRow r = _grid.Rows[row];
                    double len;
                    TryNum(Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture), out len);
                    string svText = Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture);

                    long l6 = (long)Math.Round(len * 1e6);
                    if (p6 >= l6) continue;                  // 每份长度必须小于原长度
                    long n = l6 / p6;
                    long r6 = l6 - n * p6;

                    List<long> seg = new List<long>();
                    if (r6 > 0)
                    {
                        // 余数更接近 0（< 半个 part）→ 并入；更接近 part → 单独成段
                        bool merge = mergeMode == 0 ? true
                                   : (mergeMode == 1 ? false : (r6 * 2 < p6));
                        if (merge)
                        {
                            for (long i = 0; i < n; i++) seg.Add(p6);
                            int idx = remainderFirst ? 0 : seg.Count - 1;
                            seg[idx] += r6;
                        }
                        else
                        {
                            if (remainderFirst) seg.Add(r6);
                            for (long i = 0; i < n; i++) seg.Add(p6);
                            if (!remainderFirst) seg.Add(r6);
                        }
                    }
                    else
                    {
                        for (long i = 0; i < n; i++) seg.Add(p6);
                    }
                    if (seg.Count == 0) continue;

                    r.Cells[1].Value = SvEngine.NumLen(seg[0] / 1e6);
                    int at = row + 1;
                    for (int i = 1; i < seg.Count; i++)
                        _grid.Rows.Insert(at + i - 1, "", SvEngine.NumLen(seg[i] / 1e6), svText, "", "");
                    if (_autoRowIndex >= 0 && at <= _autoRowIndex) _autoRowIndex += seg.Count - 1;
                }
            }
            finally { _busy = false; }

            _grid.ClearSelection();
            int back = Math.Min(rows[0] + 1, _grid.Rows.Count - 1);
            _grid.CurrentCell = _grid.Rows[back].Cells[1];
            Current.Dirty = true;
            Recompute();

            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("已按长度 {0} 拆分", "Split by length {0}"), SvEngine.NumLen(part)) +
                (rows.Count > 1 ? string.Format(L.T("（{0} 行）", " ({0} rows)"), rows.Count) : "");
        }

        /// <summary>选中行里“长度有效”的那些（0 长度的行先剔除，不参与计数/计算/修改）。</summary>
        List<int> SmoothKeepRows(List<int> rows)
        {
            List<int> keep = new List<int>();
            if (rows == null) return keep;
            foreach (int r in rows)
                if (r >= 0 && r < _grid.Rows.Count && RowLenOk(r)) keep.Add(r);
            keep.Sort();
            return keep;
        }

        /// <summary>
        /// 一级平滑的条件：剔除 0 长度行后至少还有 2 行，且每行都是普通数据行，
        /// 并且在“剔除后的表”里是连续的（两条有效行之间只允许夹着 0 长度的行）。
        /// </summary>
        bool CanSmoothRows(List<int> rows)
        {
            List<int> keep = SmoothKeepRows(rows);
            if (keep.Count < 2) return false;
            for (int k = 0; k < keep.Count; k++)
                if (!CanSplitRow(keep[k])) return false;
            for (int k = 1; k < keep.Count; k++)
                for (int r = keep[k - 1] + 1; r < keep[k]; r++)
                    if (RowLenOk(r)) return false;      // 中间夹了有效长度行 → 不算连续
            return true;
        }

        /// <summary>「一级平滑」：只改 SV（长度不动），保持这一段 Σ(长度×SV) 不变，让 max|ΔSV|/长度 最小。</summary>
        void SmoothSelectedRows()
        {
            List<int> rows = RowsToSplit();
            if (!CanSmoothRows(rows)) return;

            // 0 长度的行先剔除：它们不参与计算，也不会被修改
            List<int> keep = SmoothKeepRows(rows);
            int n = keep.Count;
            double[] len = new double[n];
            double[] svs = new double[n];
            for (int k = 0; k < n; k++)
            {
                DataGridViewRow r = _grid.Rows[keep[k]];
                if (!TryNum(Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture), out len[k]) ||
                    !TryNum(Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture), out svs[k]))
                    return;
            }

            // 上一行 / 下一行的 SV（跳过 0 长度的行；没有就是 NaN），下一行的长度用于最后那个跳变
            double prevSv = double.NaN, nextSv = double.NaN, nextLen = 0;
            int prevRow = keep[0] - 1;
            while (prevRow >= 0 && !RowLenOk(prevRow)) prevRow--;
            if (prevRow >= 0)
            {
                DataGridViewRow r = _grid.Rows[prevRow];
                TryNum(Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture), out prevSv);
            }
            int nextRow = keep[n - 1] + 1;
            while (nextRow < _grid.Rows.Count && !RowLenOk(nextRow)) nextRow++;
            if (nextRow < _grid.Rows.Count)
            {
                DataGridViewRow r = _grid.Rows[nextRow];
                TryNum(Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture), out nextSv);
                TryNum(Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture), out nextLen);
            }

            double[] res = SvEngine.SmoothFirstOrder(len, svs, prevSv, nextSv, nextLen);
            if (res == null)
            {
                // 段内平均本身就在 [0.01, 10] 之外：几何上无解，别硬改
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("这一段的平均速度超出 0.01 ~ 10，没法做一级平滑", "The segment's average speed is outside 0.01–10. First-level smoothing is unavailable.");
                return;
            }
            if (!Enumerable.Range(0, n).Any(i => Str(_grid.Rows[keep[i]].Cells[2].Value)
                != res[i].ToString("0.####", CultureInfo.InvariantCulture))) return;
            PushUndo();

            _busy = true;
            try
            {
                for (int k = 0; k < n; k++)
                {
                    // 结果保留 4 位小数（去尾零），并且一定落在 [0.01, 10] 内
                    double v = res[k];
                    _grid.Rows[keep[k]].Cells[2].Value =
                        v.ToString("0.####", CultureInfo.InvariantCulture);
                }
            }
            finally { _busy = false; }

            Current.Dirty = true;
            Recompute();

            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("已对 {0} 行做一级平滑", "Applied first-level smoothing to {0} rows."), n);
        }

        /// <summary>
        /// 一个数据表最多多少**手动行**（自动补齐行 / 第二补齐行是软件生成的，不占这个上限）。
        /// 997 + 自动行 + 第二补齐行 = 999，最左边的「行序」列（只画 3 位数字）刚好装得下。
        /// </summary>
        const int MaxRows = 997;

        /// <summary>当前表里“手动行”的条数（不含自动补齐行——它是软件生成的，不占上限）。</summary>
        int ManualRowCount()
        {
            int n = 0;
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                DataGridViewRow r = _grid.Rows[i];
                if (r.IsNewRow || PatternGrid.IsAuto(r)) continue;
                n++;
            }
            return n;
        }

        /// <summary>还能不能再加 count 个手动行；不能就提示并返回 false。</summary>
        bool CanAddRows(int count)
        {
            if (ManualRowCount() + count <= MaxRows) return true;
            _status.ForeColor = Ui.Warn;
            _status.Text = string.Format(L.T("工作表最多 {0} 行，这次操作会超出。", "This operation would exceed the table limit of {0} rows."), MaxRows);
            return false;
        }

        /// <summary>参数控件开始编辑时拍的“改动前”快照（C11：参数卡也进撤销栈）。</summary>
        PatternTable _preEditSnap;

        /// <summary>参数控件拿到焦点：先拍一张改动前的快照（只拍一次）。</summary>
        void CaptureParamPreEdit()
        {
            if (_busy || _preEditSnap != null) return;
            try
            {
                CaptureUi();
                _preEditSnap = _displayedTable.Clone(_displayedTable.Name);
            }
            catch { _preEditSnap = null; }
        }

        /// <summary>参数编辑结束：值真的变了才把快照压进撤销栈。</summary>
        void CommitParamPreEdit()
        {
            PatternTable pre = _preEditSnap;
            _preEditSnap = null;
            if (pre == null) return;

            bool changed =
                Math.Abs(TextNum(_base.Text, pre.Base) - pre.Base) > 1e-12 ||
                Math.Abs(TextNum(_offset.Text, pre.Offset) - pre.Offset) > 1e-12 ||
                Math.Abs(TextNum(_meter.Text, pre.Meter) - pre.Meter) > 1e-12 ||
                Math.Abs(TextNum(_hide.Text, pre.Hide) - pre.Hide) > 1e-12 ||
                (_kiai.Checked ? 1 : 0) != pre.Effects ||
                _keepAvg.Checked != pre.KeepAvg;
            if (!changed) return;

            CurrentTableHistory.Record(pre, _undoLimit);
        }

        static double TextNum(string s, double fallback)
        {
            double v;
            return NumUtil.TryParse(s, out v) ? v : fallback;
        }

        System.Runtime.CompilerServices.ConditionalWeakTable<PatternTable, EditHistory<PatternTable>> _tableHistory =
            new System.Runtime.CompilerServices.ConditionalWeakTable<PatternTable, EditHistory<PatternTable>>();
        System.Runtime.CompilerServices.ConditionalWeakTable<Sheet, EditHistory<string>> _notesHistory =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Sheet, EditHistory<string>>();

        EditHistory<PatternTable> CurrentTableHistory { get { return _tableHistory.GetOrCreateValue(_displayedTable); } }

        void RecordNotesEdit()
        {
            if (_busy || _docs.Count == 0) return;
            Sheet sheet = Current.Current;
            if (sheet.Notes == _notes.Text) return;
            _notesHistory.GetOrCreateValue(sheet).Record(sheet.Notes, _undoLimit);
            sheet.Notes = _notes.Text;
        }

        void TransferNotesHistory(bool redo)
        {
            Sheet sheet = Current.Current;
            EditHistory<string> history = _notesHistory.GetOrCreateValue(sheet);
            var from = history.Entries(redo);
            if (from.Count == 0) return;
            string restored = from[from.Count - 1];
            history.Transfer(redo, sheet.Notes, _undoLimit);
            _busy = true;
            try { sheet.Notes = restored; _notes.Text = restored; }
            finally { _busy = false; }
            MarkDirty();
            Recompute();
        }

        void PushUndo()
        {
            if (_displayedTable == null) return;
            if (!_busy) CaptureUi();
            CurrentTableHistory.Record(_displayedTable.Clone(_displayedTable.Name), _undoLimit);
        }

        void DoUndo() { TransferPatternHistory(false); }

        void TransferPatternHistory(bool redo)
        {
            if (_displayedTable == null) return;
            var history = CurrentTableHistory;
            var from = history.Entries(redo);
            if (from.Count == 0)
            {
                _status.ForeColor = Ui.Subtle;
                _status.Text = redo ? L.T("没有可重做的操作", "Nothing to redo.") : L.T("没有可撤销的操作", "Nothing to undo.");
                RestoreStatusForView();
                return;
            }
            CaptureUi();
            PatternTable saved = from[from.Count - 1];
            PatternTable table = _displayedTable;
            PatternTable inverse = table.Clone(table.Name);
            _preEditSnap = null;
            table.CopyParams(saved);
            table.Rows = saved.Rows;
            table.AutoPos = saved.AutoPos;
            table.LastAutoSv = saved.LastAutoSv;
            table.PreserveLengthPrecision = saved.PreserveLengthPrecision;
            ApplyTable(table);
            history.Transfer(redo, inverse, _undoLimit);
            MarkDirty();
            Recompute();
            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(redo ? L.T("已重做（还可重做 {0} 步）", "Redone ({0} redo steps remaining).")
                : L.T("已撤销（还可撤销 {0} 步）", "Undone ({0} undo steps remaining)."), from.Count);
            RestoreStatusForView();
        }

        void ShowUndoLimit()
        {
            using (UndoLimitForm f = new UndoLimitForm(_undoLimit))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                _undoLimit = f.Limit;
                _beatmapEditUndo.Limit = _undoLimit;
                foreach (var project in _docs)
                    foreach (var sheet in project.Sheets)
                    {
                        EditHistory<string> notes;
                        if (_notesHistory.TryGetValue(sheet, out notes)) notes.Trim(_undoLimit);
                        foreach (var table in sheet.Tables)
                        {
                            EditHistory<PatternTable> history;
                            if (_tableHistory.TryGetValue(table, out history)) history.Trim(_undoLimit);
                        }
                    }
                _status.ForeColor = Ui.Subtle;
                _status.Text = string.Format(L.T("撤销次数上限已设为 {0}", "Undo limit set to {0}."), _undoLimit);
            }
        }

        /// <summary>该行的长度是不是有效正数（二级平滑里算 b[i] = ΔSV / 长度要用）。</summary>
        bool RowLenOk(int row)
        {
            if (row < 0 || row >= _grid.Rows.Count) return false;
            double len;
            return TryNum(Convert.ToString(_grid.Rows[row].Cells[1].Value, CultureInfo.InvariantCulture), out len) && len > 0;
        }

        /// <summary>二级平滑的条件：选中的行里至少有 2 行普通数据行（自动行/第二补齐行不算），不要求连续。</summary>
        bool CanSmoothSecond(List<int> rows)
        {
            if (rows == null) return false;
            int cnt = 0;
            foreach (int r in rows)
            {
                // 长度为 0 的行不参与计数（CanSplitRow 也要求长度 > 0）
                if (!CanSplitRow(r)) continue;
                if (!RowLenOk(r)) continue;
                cnt++;
            }
            return cnt >= 2;
        }

        /// <summary>
        /// 「二级平滑」：只改选中的普通行，其余行（自动行、第二补齐行、中间没选中的行）当作固定值。
        /// 目标 = 这些行的归一化二阶差分 |c| 的最大值最小；保持选中行的 Σ(长度×SV) 不变。
        /// </summary>
        void SmoothSelectedRowsSecond()
        {
            List<int> all = RowsToSplit();
            if (!CanSmoothSecond(all)) return;

            List<int> freeRows = new List<int>();
            int first = int.MaxValue, last = -1;
            for (int k = 0; k < all.Count; k++)
            {
                if (!CanSplitRow(all[k])) continue;
                freeRows.Add(all[k]);
                if (all[k] < first) first = all[k];
                if (all[k] > last) last = all[k];
            }
            if (freeRows.Count < 2) return;

            // 窗口要包含算 c 需要的两行上下文；长度为 0 的行先剔除（不参与计算、也不改）
            int lo = Math.Max(0, first - 2);
            int hi = Math.Min(_grid.Rows.Count - 1, last + 2);
            List<int> win = new List<int>();          // 真正参与计算的行号（跳过 0 长度行）
            for (int i = lo; i <= hi; i++)
                if (RowLenOk(i)) win.Add(i);

            int n = win.Count;
            if (n < 3) return;
            double[] len = new double[n];
            double[] svs = new double[n];
            bool[] free = new bool[n];
            bool[] obj = new bool[n];
            for (int i = 0; i < n; i++)
            {
                DataGridViewRow r = _grid.Rows[win[i]];
                if (!TryNum(Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture), out len[i])) return;
                if (!TryNum(Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture), out svs[i])) return;
            }

            int lastPos = -1;
            for (int k = 0; k < freeRows.Count; k++)
            {
                int pos = win.IndexOf(freeRows[k]);
                if (pos < 0) continue;
                free[pos] = true;
                obj[pos] = true;
                if (pos > lastPos) lastPos = pos;
            }
            // 目标还包括“最后选中行的后两行”（在剔除 0 长度行之后的序列里数）
            for (int d = 1; d <= 2; d++)
            {
                int pos = lastPos + d;
                if (pos >= 0 && pos < n) obj[pos] = true;
            }

            double[] res = SvEngine.SmoothSecondOrder(len, svs, free, obj);
            if (res == null)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("选中行的平均速度超出 0.01 ~ 10，没法做二级平滑", "The selection's average speed is outside 0.01–10. Second-level smoothing is unavailable.");
                return;
            }
            if (!Enumerable.Range(0, n).Any(i => free[i] && Str(_grid.Rows[win[i]].Cells[2].Value)
                != res[i].ToString("0.####", CultureInfo.InvariantCulture))) return;
            PushUndo();

            _busy = true;
            try
            {
                for (int k = 0; k < freeRows.Count; k++)
                {
                    int pos = win.IndexOf(freeRows[k]);
                    if (pos < 0) continue;              // 理论上不会发生（长度都是有效的）
                    _grid.Rows[freeRows[k]].Cells[2].Value =
                        res[pos].ToString("0.####", CultureInfo.InvariantCulture);
                }
            }
            finally { _busy = false; }

            Current.Dirty = true;
            Recompute();

            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("已对 {0} 行做二级平滑", "Applied second-level smoothing to {0} rows."), freeRows.Count);
        }

        /// <summary>单行拆分（内部/测试用）。</summary>
        void SplitRow(int row)
        {
            SplitRowInto(row, 2);
        }

    }
}
