using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StutterPro
{
    enum MappingRowKind { OrdinarySection, CompositeSection, SpecialGroup, PatternGroup, Subgroup, CompositeGroup, Mapping, Batch, Composite }
    enum MappingEyeState { Unavailable, Open, Closed, Mixed }
    enum MappingDropKind { None, Pattern, Detached, DetachedSubgroup, Missing, Composite }
    enum MappingRowAction { Rename, Alias, Delete, Degenerate, ToggleEye, SelectAll, Edit, DuplicatePattern, NewSubgroup, Reverse }
    enum MappingToolMode { SelectEdit, Ordinary, Batch, Composite, Note, Reverse, Filter, LayoutAdjustment }

    sealed class MappingManagerRow
    {
        public readonly string Key;
        public readonly MappingRowKind Kind;
        public readonly string Text;
        public readonly List<MappingManagerRow> Children = new List<MappingManagerRow>();
        public MappingEyeState Eye { get; set; }
        public string Detail { get; set; }
        public MappingDropKind DropKind { get; set; }
        public bool Invalid { get; set; }
        public bool CanReverse { get; set; }
        internal int MappingCount;
        internal int SelectedCount;

        public MappingManagerRow(string key, MappingRowKind kind, string text)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Row key must be stable and nonempty.", "key");
            Key = key;
            Kind = kind;
            Text = text ?? "";
        }
    }

    // The host owns the rows, source, selection, and all document mutations. The
    // panel keeps only view state and uses the same bounds for painting and input.
    sealed class MappingManagerPanel : Control
    {
        public static int RecommendedWidth { get { return Ui.S(272); } }
        public static int MinimumExpandedWidth { get { return Ui.S(234); } }

        public event Action<string> RowActivated;
        public event Action<string> RowLocated;
        public event Action<string> PatternOpened;
        public event Action<string, string, bool> PatternReorderRequested;
        public event Action<string, MappingRowAction> RowActionRequested;
        public event Action<string, bool> ExpansionChanged;
        public event Action<string, string> DropRequested;
        public event Action<IList<string>, string> BatchDropRequested;
        public event Action<IEnumerable<string>> SelectionRequested;
        public event Action DeleteSelectionRequested;

        static readonly Color SectionBack = Ui.PanelBg;
        static readonly Color SourceBack = Ui.HoverBg;
        static readonly Color SelectionBack = Ui.SelectedBg;
        static readonly Color HoverBack = Ui.HoverBg;
        static readonly MappingRowAction[] NoActions = new MappingRowAction[0];
        static readonly MappingRowAction[] PatternActions = { MappingRowAction.DuplicatePattern, MappingRowAction.Rename,
            MappingRowAction.SelectAll, MappingRowAction.NewSubgroup, MappingRowAction.ToggleEye };
        static readonly MappingRowAction[] PatternEditorActions = { MappingRowAction.Rename, MappingRowAction.DuplicatePattern, MappingRowAction.Delete };
        static readonly MappingRowAction[] SpecialGroupActions = { MappingRowAction.SelectAll, MappingRowAction.NewSubgroup, MappingRowAction.ToggleEye };
        static readonly MappingRowAction[] GroupActions = { MappingRowAction.Rename, MappingRowAction.Degenerate, MappingRowAction.SelectAll, MappingRowAction.Delete, MappingRowAction.ToggleEye };
        static readonly MappingRowAction[] CompositeGroupActions = { MappingRowAction.Degenerate, MappingRowAction.Delete, MappingRowAction.ToggleEye };
        static readonly MappingRowAction[] CompositeSectionActions = { MappingRowAction.NewSubgroup };
        static readonly MappingRowAction[] BarActions = { MappingRowAction.Alias, MappingRowAction.Delete, MappingRowAction.ToggleEye };
        static readonly MappingRowAction[] DetachedBarActions = { MappingRowAction.Alias, MappingRowAction.Delete,
            MappingRowAction.ToggleEye, MappingRowAction.Reverse };
        static readonly MappingRowAction[] GeneratedActions = { MappingRowAction.Edit, MappingRowAction.Degenerate, MappingRowAction.Delete, MappingRowAction.ToggleEye };

        sealed class Entry
        {
            public MappingManagerRow Row;
            public Entry Parent;
            public int Depth;
            public int Index = -1;
        }

        const int Body = -1;
        const int Chevron = -2;
        readonly List<MappingManagerRow> _roots = new List<MappingManagerRow>();
        readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        readonly List<Entry> _visible = new List<Entry>();
        readonly HashSet<string> _toggled = new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> _selected = new HashSet<string>(StringComparer.Ordinal);
        readonly TreeRegion _ordinary = new TreeRegion(), _composite = new TreeRegion();
        readonly ToolTip _tips = new ToolTip();
        readonly Timer _expandOnHover = new Timer { Interval = 500 };
        readonly Timer _patternScroll = new Timer { Interval = 90 };
        readonly ContextMenuStrip _selectionMenu = Ui.CreateContextMenu();
        readonly MappingSourcePlot _sourcePlot = new MappingSourcePlot();
        sealed class TreeRegion
        {
            public readonly VScrollBar Scroll = new VScrollBar { TabStop = false, Visible = false };
            public Rectangle Bounds;
            public int First, Count;
            public int Page { get { return Math.Max(1, Bounds.Height / Ui.S(23)); } }
            public void ScrollTo(int value) { Scroll.Value = Math.Max(0, Math.Min(value, Count - Math.Min(Page, Count))); }
        }
        internal Rectangle PlotBounds { get; private set; }
        internal bool IsPatternEditor
        {
            get { return _isPatternEditor; }
            set
            {
                _isPatternEditor = value;
                AccessibleName = value ? L.T("图案管理器", "Pattern Manager") : L.T("映射管理器", "Mapping Manager");
                LayoutRegions();
            }
        }
        bool _isPatternEditor;
        bool _showSourcePlot;
        string _beatmap = "";
        string _source;
        string _focusKey;
        int _focusAction = Body;
        Entry _hot;
        int _hotSlot = Body;
        string _pressedKey;
        int _pressedSlot;
        bool _pressedDouble;
        Point _pressedAt;
        bool _dragging;
        string _rangeAnchor;
        bool _selectingRange;
        List<string> _dragKeys;
        Entry _expandTarget;
        Entry _dropTarget;
        bool _patternDropAfter;
        Point _patternDragPoint;
        int _wheelDelta;

        public MappingManagerPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AccessibleName = L.T("映射管理器", "Mapping Manager");
            AccessibleRole = AccessibleRole.Outline;
            AccessibleDescription = L.T("方向键浏览，Enter 选择，Ctrl+Enter 打开图案或定位长条，Ctrl+左右键切换行操作。", "Use the arrow keys to browse, Enter to select, Ctrl+Enter to open a pattern or locate a mapping, and Ctrl+Left or Ctrl+Right to switch row actions.");
            TabStop = true;

            foreach (var region in new[] { _ordinary, _composite })
                region.Scroll.ValueChanged += delegate { InlineNameEditor.Cancel(this); SetHover(null, Body); Invalidate(); };
            _expandOnHover.Tick += ExpandDropTarget;
            _patternScroll.Tick += ScrollPatternDrag;
            _selectionMenu.Items.Add(L.T("删除所选映射", "Delete Selected Mappings"), null, delegate
            {
                if (_selected.Count > 1 && DeleteSelectionRequested != null) DeleteSelectionRequested();
            });
            Ui.StyleMenu(_selectionMenu);
            Controls.AddRange(new Control[] { _ordinary.Scroll, _composite.Scroll });
        }

        public void SetRows(IEnumerable<MappingManagerRow> roots, string currentBeatmap)
        {
            InlineNameEditor.Cancel(this);
            string ordinaryAnchor = TopRowKey(_ordinary), compositeAnchor = TopRowKey(_composite);
            if (_beatmap != (currentBeatmap ?? ""))
            {
                _rangeAnchor = null;
                if (_pressedKey != null) { ClearPress(); Capture = false; }
            }
            _beatmap = currentBeatmap ?? "";
            _roots.Clear();
            if (roots != null) _roots.AddRange(roots);
            _entries.Clear();
            foreach (MappingManagerRow root in _roots) Register(root, null, 0);
            foreach (MappingManagerRow root in _roots) CountSelection(root);
            _toggled.IntersectWith(_entries.Keys);
            RebuildVisible();
            RestoreAnchor(ordinaryAnchor);
            RestoreAnchor(compositeAnchor);
        }

        string TopRowKey(TreeRegion region)
        {
            return region.Count == 0 ? null : _visible[region.First + region.Scroll.Value].Row.Key;
        }

        void RestoreAnchor(string key)
        {
            Entry entry;
            if (key == null || !_entries.TryGetValue(key, out entry) || entry.Index < 0) return;
            var region = RegionOf(entry.Index);
            region.ScrollTo(entry.Index - region.First);
        }

        internal bool ShowSourcePlot
        {
            get { return _showSourcePlot; }
            set
            {
                if (_showSourcePlot == value) return;
                _showSourcePlot = value;
                if (!value) _sourcePlot.SetSource(null);
                LayoutRegions();
            }
        }

        internal void SetSourcePlot(SourcePatternOption source)
        {
            if (_sourcePlot.SetSource(source)) Invalidate();
        }

        internal InlineNameEditor BeginNameEdit(string key, string initial, string label, Func<string, bool> commit)
        {
            RevealRow(key);
            Entry entry;
            if (!_entries.TryGetValue(key, out entry)) return null;
            return InlineNameEditor.Begin(this, delegate { return NameEditBounds(entry); }, initial, label, commit);
        }

        internal InlineNameEditor BeginNewGroupName(string parentKey, string label, Func<string, bool> commit)
        {
            InlineNameEditor.Cancel(this);
            RevealRow(parentKey);
            Entry parent;
            if (!_entries.TryGetValue(parentKey, out parent)) return null;
            SetExpanded(parent.Row, true);
            RebuildVisible();
            var entry = new Entry { Parent = parent, Depth = parent.Depth + 1,
                Row = new MappingManagerRow("new-name:" + Guid.NewGuid().ToString("N"), parent.Row.Kind == MappingRowKind.CompositeSection ? MappingRowKind.CompositeGroup : MappingRowKind.Subgroup, "") };
            int index = parent.Index + 1;
            _visible.Insert(index, entry);
            UpdateVisibleIndexes();
            LayoutRegions();
            EnsureVisible(entry.Index);
            var editor = InlineNameEditor.Begin(this, delegate { return NameEditBounds(entry); }, "", label, commit);
            if (editor != null) editor.Disposed += delegate
            {
                if (!_visible.Remove(entry) || IsDisposed) return;
                UpdateVisibleIndexes();
                LayoutRegions();
                Invalidate();
            };
            else
            {
                _visible.Remove(entry);
                UpdateVisibleIndexes();
                LayoutRegions();
            }
            Invalidate();
            return editor;
        }

        Rectangle NameEditBounds(Entry entry)
        {
            if (entry.Index < 0) return Rectangle.Empty;
            Rectangle row = RowBounds(entry.Index);
            if (!RegionOf(entry.Index).Bounds.Contains(row)) return Rectangle.Empty;
            int left = TextLeft(entry, row);
            return new Rectangle(left, row.Top, Math.Max(0, row.Right - Ui.S(2) - left), row.Height);
        }

        public void SetSelection(string sourceKey, IEnumerable<string> selectedKeys, bool revealSelection = false)
        {
            _source = sourceKey;
            _selected.Clear();
            if (selectedKeys != null) _selected.UnionWith(selectedKeys);
            foreach (MappingManagerRow root in _roots) CountSelection(root);
            if (revealSelection)
            {
                bool changed = false;
                foreach (string key in _selected)
                {
                    Entry entry;
                    if (key == null || !_entries.TryGetValue(key, out entry)) continue;
                    for (Entry ancestor = entry.Parent; ancestor != null; ancestor = ancestor.Parent)
                    {
                        if (IsExpanded(ancestor.Row)) continue;
                        SetExpanded(ancestor.Row, true);
                        changed = true;
                    }
                }
                if (changed) RebuildVisible();
                Entry first = _visible.Find(e => _selected.Contains(e.Row.Key));
                if (first != null) FocusRow(first);
            }
            Invalidate();
        }

        void CountSelection(MappingManagerRow row)
        {
            row.MappingCount = IsBar(row.Kind) ? 1 : 0;
            row.SelectedCount = row.MappingCount != 0 && _selected.Contains(row.Key) ? 1 : 0;
            foreach (MappingManagerRow child in row.Children)
            {
                CountSelection(child);
                row.MappingCount += child.MappingCount;
                row.SelectedCount += child.SelectedCount;
            }
        }

        internal void RevealRow(string key)
        {
            Entry entry;
            if (!_entries.TryGetValue(key, out entry)) return;
            for (Entry parent = entry.Parent; parent != null; parent = parent.Parent) SetExpanded(parent.Row, true);
            RebuildVisible();
            if (entry.Index >= 0) FocusRow(entry);
        }

        void Register(MappingManagerRow row, Entry parent, int depth)
        {
            var entry = new Entry { Row = row, Parent = parent, Depth = depth };
            _entries.Add(row.Key, entry);
            if (IsBranch(row.Kind))
                foreach (MappingManagerRow child in row.Children) Register(child, entry, depth + 1);
        }

        static bool IsSection(MappingRowKind kind)
        {
            return kind == MappingRowKind.OrdinarySection || kind == MappingRowKind.CompositeSection;
        }

        static bool IsBranch(MappingRowKind kind)
        {
            return IsSection(kind) || kind == MappingRowKind.SpecialGroup || kind == MappingRowKind.PatternGroup ||
                kind == MappingRowKind.Subgroup || kind == MappingRowKind.CompositeGroup;
        }

        static bool IsBar(MappingRowKind kind) { return !IsBranch(kind); }

        bool IsExpanded(MappingManagerRow row) { return IsSection(row.Kind) != _toggled.Contains(row.Key); }

        void SetExpanded(MappingManagerRow row, bool expanded)
        {
            if (IsSection(row.Kind) == expanded) _toggled.Remove(row.Key);
            else _toggled.Add(row.Key);
        }

        void AddVisible(MappingManagerRow row)
        {
            Entry entry = _entries[row.Key];
            entry.Index = _visible.Count;
            _visible.Add(entry);
            if (IsBranch(row.Kind) && IsExpanded(row))
                foreach (MappingManagerRow child in row.Children) AddVisible(child);
        }

        void UpdateVisibleIndexes()
        {
            int split = _visible.FindIndex(e => e.Row.Kind == MappingRowKind.CompositeSection);
            _ordinary.Count = _composite.First = split < 0 ? _visible.Count : split;
            _composite.Count = _visible.Count - _composite.First;
            for (int i = 0; i < _visible.Count; i++) _visible[i].Index = i;
        }

        void RebuildVisible()
        {
            foreach (Entry entry in _visible) entry.Index = -1;
            _visible.Clear();
            foreach (MappingManagerRow root in _roots) AddVisible(root);
            UpdateVisibleIndexes();
            Entry focused;
            if (_focusKey != null && (!_entries.TryGetValue(_focusKey, out focused) ||
                focused.Index < 0 ||
                _focusAction >= RowActions(focused.Row).Length))
            {
                _focusKey = null;
                _focusAction = Body;
            }
            SetHover(null, Body);
            LayoutRegions();
            Invalidate();
        }

        void Toggle(Entry entry)
        {
            if (!IsBranch(entry.Row.Kind)) return;
            string key = entry.Row.Key;
            SetExpanded(entry.Row, !IsExpanded(entry.Row));
            RebuildVisible();
            if (ExpansionChanged != null) ExpansionChanged(key, IsExpanded(entry.Row));
        }

        int RowHeight { get { return Ui.S(23); } }
        TreeRegion RegionOf(int index) { return index < _composite.First ? _ordinary : _composite; }

        void LayoutRegions()
        {
            int gap = Ui.S(4), x = Ui.S(5), y = Ui.S(IsPatternEditor ? 29 : 55);
            int w = Math.Max(0, Width - 2*x), h = Math.Max(0, Height - y - x);
            PlotBounds = Rectangle.Empty;
            int plot = _showSourcePlot ? Math.Min(Ui.S(148), Math.Max(0, Math.Min(h/3, h-3*RowHeight-2*gap))) : 0;
            int trees = Math.Max(0, h - (plot > 0 ? plot + gap : 0) - (_composite.Count > 0 ? gap : 0));
            int composite = _composite.Count == 0 ? 0 : Math.Min(Math.Max(2, _composite.Count) * RowHeight, Math.Max(RowHeight, trees * 2 / 5));
            composite = Math.Min(trees, composite);
            int ordinary = trees - composite;
            _ordinary.Bounds = new Rectangle(x, y, w, ordinary);
            y += ordinary + gap;
            if (plot > 0) { PlotBounds = new Rectangle(x, y, w, plot); y += plot + gap; }
            _composite.Bounds = new Rectangle(x, y, w, composite);
            foreach (var region in new[] { _ordinary, _composite })
            {
                var r = region.Bounds;
                int bar = Math.Min(r.Width, SystemInformation.VerticalScrollBarWidth);
                region.Scroll.SetBounds(r.Right-bar, r.Top, bar, r.Height);
                region.Scroll.Visible = region.Count > region.Page && r.Height > 0;
                region.Scroll.Maximum = Math.Max(0, region.Count-1);
                region.Scroll.LargeChange = region.Page;
                region.ScrollTo(region.Scroll.Value);
            }
            Invalidate();
        }

        void EnsureVisible(int index)
        {
            var region = RegionOf(index);
            int local = index - region.First;
            if (local < region.Scroll.Value) region.ScrollTo(local);
            else if (local >= region.Scroll.Value + region.Page) region.ScrollTo(local - region.Page + 1);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_ordinary == null) return;
            LayoutRegions();
        }

        Rectangle RowBounds(int index)
        {
            var region = RegionOf(index);
            var r = region.Bounds;
            int width = r.Width - (region.Count > region.Page ? region.Scroll.Width : 0);
            return new Rectangle(r.Left, r.Top + (index-region.First-region.Scroll.Value)*RowHeight, Math.Max(0,width), RowHeight);
        }

        int Indent(Entry entry) { return Ui.S(7 + 12 * entry.Depth); }

        Rectangle ChevronBounds(Entry entry, Rectangle row)
        {
            return new Rectangle(row.Left + Indent(entry), row.Top, Ui.S(12), row.Height);
        }

        static bool HasRowIcon(MappingRowKind kind)
        {
            return !IsSection(kind) && kind != MappingRowKind.SpecialGroup;
        }

        int TextLeft(Entry entry, Rectangle row)
        {
            int left = ChevronBounds(entry, row).Right + Ui.S(2);
            return HasRowIcon(entry.Row.Kind) ? left + Ui.S(18) : left;
        }

        MappingRowAction[] RowActions(MappingManagerRow row)
        {
            if (!IsPatternEditor) return ActionsFor(row);
            if (row.Kind == MappingRowKind.OrdinarySection) return CompositeSectionActions;
            return row.Kind == MappingRowKind.PatternGroup ? PatternEditorActions : NoActions;
        }

        static MappingRowAction[] ActionsFor(MappingManagerRow row)
        {
            switch (row.Kind)
            {
                case MappingRowKind.PatternGroup: return PatternActions;
                case MappingRowKind.SpecialGroup: return SpecialGroupActions;
                case MappingRowKind.Subgroup: return GroupActions;
                case MappingRowKind.CompositeGroup: return CompositeGroupActions;
                case MappingRowKind.CompositeSection: return CompositeSectionActions;
                case MappingRowKind.Mapping: return row.CanReverse ? DetachedBarActions : BarActions;
                case MappingRowKind.Batch:
                case MappingRowKind.Composite: return GeneratedActions;
                default: return NoActions;
            }
        }

        static Rectangle ActionBounds(Rectangle row, int index, int count)
        {
            int width = Ui.S(20);
            return new Rectangle(row.Right - Ui.S(3) - (count - index) * width, row.Top + Ui.S(1), width, row.Height - Ui.S(2));
        }

        Entry Hit(Point point, out int slot)
        {
            slot = Body;
            var region = _ordinary.Bounds.Contains(point) ? _ordinary : _composite;
            if (!region.Bounds.Contains(point)) return null;
            int local = region.Scroll.Value + (point.Y - region.Bounds.Top) / RowHeight;
            if (local >= region.Count) return null;
            int index = region.First + local;
            Rectangle row = RowBounds(index);
            if (!row.Contains(point)) return null;
            Entry entry = _visible[index];
            MappingRowAction[] actions = RowActions(entry.Row);
            for (int i = 0; i < actions.Length; i++)
                if (ActionBounds(row, i, actions.Length).Contains(point)) { slot = i; return entry; }
            // Include the indentation before the glyph. Row actions above keep
            // priority, even where a very narrow row leaves little title space.
            int expandRight = TextLeft(entry, row);
            if (IsBranch(entry.Row.Kind) && point.X < expandRight) slot = Chevron;
            return entry;
        }

        static bool ActionEnabled(MappingManagerRow row, MappingRowAction action)
        {
            if (action == MappingRowAction.ToggleEye) return row.Eye != MappingEyeState.Unavailable;
            return action != MappingRowAction.SelectAll || row.MappingCount > 0;
        }

        void SetHover(Entry entry, int slot)
        {
            if (_hot == entry && _hotSlot == slot) return;
            _hot = entry;
            _hotSlot = slot;
            _tips.Hide(this);
            _tips.SetToolTip(this, entry == null ? "" : HoverText(entry.Row, slot));
            Invalidate();
        }

        string HoverText(MappingManagerRow row, int slot)
        {
            if (slot == Chevron) return L.T("展开或收起", "Expand or collapse");
            if (slot == Body) return string.IsNullOrEmpty(row.Detail) ? row.Text : row.Text + "\n" + row.Detail;
            switch (RowActions(row)[slot])
            {
                case MappingRowAction.Rename: return L.T("重命名", "Rename");
                case MappingRowAction.Alias: return L.T("备注名", "Display name");
                case MappingRowAction.Delete: return L.T("删除", "Delete");
                case MappingRowAction.Degenerate: return L.T("退化", "Ungroup");
                case MappingRowAction.SelectAll:
                    if (row.MappingCount == 0) return L.T("组内没有映射", "No mappings in this group");
                    return row.SelectedCount == row.MappingCount ? L.T("取消选择组内映射", "Deselect group mappings") : L.T("全选组内映射", "Select all group mappings");
                case MappingRowAction.Edit: return L.T("编辑", "Edit");
                case MappingRowAction.Reverse: return L.T("逆向并关联新图案", "Generate and Link a New Pattern");
                case MappingRowAction.DuplicatePattern: return L.T("创建副本", "Duplicate");
                case MappingRowAction.NewSubgroup:
                    if (IsPatternEditor) return L.T("新建图案", "New Pattern");
                    return row.Kind == MappingRowKind.CompositeSection ? L.T("新建复合映射组", "New Composite Mapping Group") : L.T("新建子组", "New Subgroup");
                default:
                    switch (row.Eye)
                    {
                        case MappingEyeState.Open: return L.T("排除合成", "Exclude from output");
                        case MappingEyeState.Closed: return L.T("纳入合成", "Include in output");
                        case MappingEyeState.Mixed: return L.T("混合状态 · 批量修改参与合成", "Mixed inclusion. Click to change the group.");
                        default: return L.T("组内没有映射", "No mappings in this group");
                    }
            }
        }

        void Activate(Entry entry, int slot, bool locate)
        {
            if (slot == Chevron)
            {
                Toggle(entry);
                return;
            }
            if (slot >= 0)
            {
                MappingRowAction action = RowActions(entry.Row)[slot];
                if (ActionEnabled(entry.Row, action) && RowActionRequested != null) RowActionRequested(entry.Row.Key, action);
                return;
            }
            if (locate && entry.Row.Kind == MappingRowKind.PatternGroup)
            {
                if (PatternOpened != null) PatternOpened(entry.Row.Key);
                return;
            }
            if (locate && IsBar(entry.Row.Kind))
            {
                if (RowLocated != null) RowLocated(entry.Row.Key);
                return;
            }
            if (RowActivated != null) RowActivated(entry.Row.Key);
        }

        void FocusRow(Entry entry)
        {
            _focusKey = entry.Row.Key;
            _focusAction = Body;
            if (entry.Index >= 0) EnsureVisible(entry.Index);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) PressRow(e.Location, e.Clicks, ModifierKeys);
        }

        internal void PressRow(Point point, int clicks, Keys modifiers)
        {
            int slot;
            Entry entry = Hit(point, out slot);
            if (entry == null) return;
            Focus();
            _focusKey = entry.Row.Key;
            _focusAction = slot >= 0 ? slot : Body;
            if (slot == Body && IsBar(entry.Row.Kind) && (modifiers & Keys.Control) != 0)
            {
                var selected = new HashSet<string>(_selected, StringComparer.Ordinal);
                if (!selected.Add(_focusKey)) selected.Remove(_focusKey);
                _rangeAnchor = _focusKey;
                if (SelectionRequested != null) SelectionRequested(selected);
                Invalidate();
                return;
            }
            _pressedKey = entry.Row.Key;
            _pressedAt = point;
            _pressedSlot = slot;
            _pressedDouble = clicks >= 2;
            Capture = true;
            if (slot == Body && IsBar(entry.Row.Kind))
            {
                _selectingRange = (modifiers & Keys.Shift) != 0;
                if (!_selectingRange) _rangeAnchor = _focusKey;
                else SelectRange(entry);
            }
            Invalidate();
        }

        void SelectRange(Entry entry)
        {
            if (entry == null || SelectionRequested == null) return;
            Entry anchor;
            if (_rangeAnchor == null || !_entries.TryGetValue(_rangeAnchor, out anchor) || anchor.Index < 0)
            {
                anchor = entry;
                _rangeAnchor = entry.Row.Key;
            }
            var keys = new List<string>();
            int end = Math.Max(anchor.Index, entry.Index);
            for (int i = Math.Min(anchor.Index, entry.Index); i <= end; i++)
                if (IsBar(_visible[i].Row.Kind)) keys.Add(_visible[i].Row.Key);
            SelectionRequested(keys);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int slot;
            Entry entry = Hit(e.Location, out slot);
            if (_selectingRange) { SelectRange(entry); return; }
            Entry source;
            if (_pressedKey != null && _pressedSlot == Body && _entries.TryGetValue(_pressedKey, out source) &&
                (source.Row.Kind == MappingRowKind.PatternGroup ||
                    (!IsPatternEditor && (IsBar(source.Row.Kind) || source.Row.Kind == MappingRowKind.Subgroup))))
            {
                Size threshold = SystemInformation.DragSize;
                if (!_dragging && (Math.Abs(e.X - _pressedAt.X) >= threshold.Width / 2 || Math.Abs(e.Y - _pressedAt.Y) >= threshold.Height / 2))
                {
                    _dragging = true;
                    _dragKeys = _selected.Contains(_pressedKey) && _selected.Count > 1
                        ? new List<string>(_selected) : new List<string> { _pressedKey };
                }
                if (_dragging)
                {
                    SetHover(null, Body);
                    UpdateDragTarget(entry, slot, e.Location);
                    return;
                }
            }
            SetHover(entry, slot);
        }

        bool CanDrop(Entry target)
        {
            if (target == null || _dragKeys == null) return false;
            Entry pressed;
            if (!_entries.TryGetValue(_pressedKey, out pressed)) return false;
            MappingRowKind kind = pressed.Row.Kind;
            bool moves = false;
            foreach (string key in _dragKeys)
            {
                Entry source;
                if (!_entries.TryGetValue(key, out source) || source.Row.Kind != kind || source == target ||
                    !AcceptsDrop(source, target)) return false;
                moves |= source.Parent != target;
            }
            return moves;
        }

        static bool AcceptsDrop(Entry source, Entry target)
        {
            MappingRowKind kind = source.Row.Kind;
            MappingDropKind parent = source.Parent == null ? MappingDropKind.None : source.Parent.Row.DropKind;
            switch (target.Row.DropKind)
            {
                case MappingDropKind.Detached: return IsBar(kind);
                case MappingDropKind.DetachedSubgroup: return kind == MappingRowKind.Mapping;
                case MappingDropKind.Composite: return kind == MappingRowKind.Composite;
                case MappingDropKind.Missing:
                    return parent == MappingDropKind.Missing && (kind == MappingRowKind.Mapping || kind == MappingRowKind.Batch);
                case MappingDropKind.Pattern:
                    return (kind == MappingRowKind.Mapping && parent != MappingDropKind.Detached && parent != MappingDropKind.DetachedSubgroup)
                        || kind == MappingRowKind.Batch || (kind == MappingRowKind.Subgroup && parent == MappingDropKind.Pattern
                            && target.Row.Kind == MappingRowKind.PatternGroup);
                default: return false;
            }
        }

        void UpdateDropTarget(Entry entry, int slot)
        {
            _dropTarget = CanDrop(entry) ? entry : null;
            Entry expand = slot == Chevron && entry != null && !IsExpanded(entry.Row) ? entry : null;
            if (_expandTarget != expand)
            {
                _expandOnHover.Stop();
                _expandTarget = expand;
                if (expand != null) _expandOnHover.Start();
            }
            Cursor = _dropTarget == null ? Cursors.No : Cursors.SizeAll;
            Invalidate();
        }

        Entry PatternDropTarget(Entry entry, Point point, out bool after)
        {
            Entry original = entry;
            while (entry != null && entry.Row.Kind != MappingRowKind.PatternGroup)
                entry = entry.Parent;
            after = entry != null && (entry != original || point.Y >= RowBounds(entry.Index).Top + RowHeight / 2);
            return entry != null && entry.Row.Key != _pressedKey ? entry : null;
        }

        void UpdateDragTarget(Entry entry, int slot, Point point)
        {
            Entry source;
            if (_entries.TryGetValue(_pressedKey, out source) && source.Row.Kind == MappingRowKind.PatternGroup)
            {
                _patternDragPoint = point;
                _patternScroll.Enabled = PatternScrollDirection(point) != 0;
                _dropTarget = PatternDropTarget(entry, point, out _patternDropAfter);
                Cursor = _dropTarget == null ? Cursors.No : Cursors.SizeNS;
                Invalidate();
            }
            else UpdateDropTarget(entry, slot);
        }

        int PatternScrollDirection(Point point)
        {
            Rectangle bounds = _ordinary.Bounds;
            if (!bounds.Contains(point) || _ordinary.Count <= _ordinary.Page) return 0;
            int edge = Math.Min(RowHeight, bounds.Height / 3);
            if (point.Y < bounds.Top + edge && _ordinary.Scroll.Value > 0) return -1;
            if (point.Y >= bounds.Bottom - edge && _ordinary.Scroll.Value < _ordinary.Count - _ordinary.Page) return 1;
            return 0;
        }

        void ScrollPatternDrag(object sender, EventArgs e)
        {
            int direction = PatternScrollDirection(_patternDragPoint);
            if (!Capture || !_dragging || direction == 0)
            {
                _patternScroll.Stop();
                return;
            }

            _ordinary.ScrollTo(_ordinary.Scroll.Value + direction);
            int slot;
            Entry entry = Hit(_patternDragPoint, out slot);
            UpdateDragTarget(entry, slot, _patternDragPoint);
        }

        void ExpandDropTarget(object sender, EventArgs e)
        {
            _expandOnHover.Stop();
            Entry entry;
            if (_dragging && _expandTarget != null && _entries.TryGetValue(_expandTarget.Row.Key, out entry)
                && entry == _expandTarget && entry.Index >= 0 && !IsExpanded(entry.Row))
                Toggle(entry);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && _selected.Count > 1)
            {
                int slot;
                Entry row = Hit(e.Location, out slot);
                if (row != null && _selected.Contains(row.Row.Key)) _selectionMenu.Show(this, e.Location);
            }
            if (e.Button == MouseButtons.Left && _pressedKey != null)
            {
                int slot;
                Entry entry = Hit(e.Location, out slot);
                string sourceKey = _pressedKey;
                int pressedSlot = _pressedSlot;
                Entry source;
                bool patternDrag = _dragging && _entries.TryGetValue(sourceKey, out source) && source.Row.Kind == MappingRowKind.PatternGroup;
                bool after = false;
                Entry patternDrop = patternDrag ? PatternDropTarget(entry, e.Location, out after) : null;
                var drop = _dragging && !patternDrag && CanDrop(entry) ? _dragKeys : null;
                bool gesture = _dragging || _selectingRange;
                bool doubleClick = _pressedDouble;
                if (_selectingRange) SelectRange(entry);
                ClearPress();
                Capture = false;
                if (patternDrop != null && PatternReorderRequested != null)
                    PatternReorderRequested(sourceKey, patternDrop.Row.Key, after);
                else if (drop != null)
                {
                    if (drop.Count == 1 && DropRequested != null) DropRequested(sourceKey, entry.Row.Key);
                    if (drop.Count > 1 && BatchDropRequested != null) BatchDropRequested(drop, entry.Row.Key);
                }
                else if (!gesture && entry != null && entry.Row.Key == sourceKey && slot == pressedSlot)
                {
                    // A double-click on a row button is one action. A leaf body
                    // uses the second click to locate the already selected bar.
                    if (!doubleClick || (slot == Body && (IsBar(entry.Row.Kind) || entry.Row.Kind == MappingRowKind.PatternGroup)))
                        Activate(entry, slot, doubleClick);
                }
            }
            base.OnMouseUp(e);
        }

        void ClearPress()
        {
            _pressedKey = null;
            _selectingRange = false;
            _dragging = false;
            _dragKeys = null;
            _dropTarget = null;
            _expandTarget = null;
            _expandOnHover.Stop();
            _patternScroll.Stop();
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture && _pressedKey != null) ClearPress();
            base.OnMouseCaptureChanged(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            SetHover(null, Body);
            _expandOnHover.Stop();
            _patternScroll.Stop();
            _expandTarget = null;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int lines = SystemInformation.MouseWheelScrollLines;
            _wheelDelta += e.Delta;
            int steps = _wheelDelta / 120;
            _wheelDelta %= 120;
            if (steps != 0)
            {
                var region = _ordinary.Bounds.Contains(e.Location) ? _ordinary : _composite;
                if (region.Bounds.Contains(e.Location)) region.ScrollTo(region.Scroll.Value - steps * (lines < 0 ? region.Page : lines));
                int slot;
                Entry entry = Hit(e.Location, out slot);
                if (_dragging) UpdateDragTarget(entry, slot, e.Location);
                if (_selectingRange) SelectRange(entry);
            }
            base.OnMouseWheel(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_pressedKey != null && keyData == Keys.Escape)
            {
                ClearPress();
                Capture = false;
                return true;
            }
            if (!Focused || _visible.Count == 0) return base.ProcessCmdKey(ref msg, keyData);
            Entry entry;
            if (_focusKey == null || !_entries.TryGetValue(_focusKey, out entry) || entry.Index < 0)
                entry = _visible[_ordinary.Scroll.Value];
            int index = entry.Index, last = _visible.Count - 1;
            int page = RegionOf(index).Page;
            switch (keyData)
            {
                case Keys.Down: index++; break;
                case Keys.Up: index--; break;
                case Keys.PageDown: index += page; break;
                case Keys.PageUp: index -= page; break;
                case Keys.Home: index = 0; break;
                case Keys.End: index = last; break;
                case Keys.Left:
                    if (IsBranch(entry.Row.Kind) && IsExpanded(entry.Row)) Toggle(entry);
                    else if (entry.Parent != null) FocusRow(entry.Parent);
                    return true;
                case Keys.Right:
                    if (IsBranch(entry.Row.Kind) && !IsExpanded(entry.Row)) Toggle(entry);
                    else if (entry.Row.Children.Count > 0 && index + 1 < _visible.Count) FocusRow(_visible[index + 1]);
                    return true;
                case Keys.Control | Keys.Right:
                case Keys.Control | Keys.Left:
                    _focusKey = entry.Row.Key;
                    _focusAction = Math.Max(Body, Math.Min(RowActions(entry.Row).Length - 1,
                        _focusAction + (keyData == (Keys.Control | Keys.Right) ? 1 : -1)));
                    Invalidate();
                    return true;
                case Keys.Enter:
                    Activate(entry, _focusAction, false);
                    return true;
                case Keys.Control | Keys.Enter:
                    if (IsBar(entry.Row.Kind) || entry.Row.Kind == MappingRowKind.PatternGroup) Activate(entry, Body, true);
                    return true;
                default: return base.ProcessCmdKey(ref msg, keyData);
            }
            index = Math.Max(0, Math.Min(last, index));
            FocusRow(_visible[index]);
            return true;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            string title = AccessibleName;
            DrawText(g, title, Ui.BoldFont, new Rectangle(Ui.S(8), Ui.S(3), Math.Max(0, Width - Ui.S(16)), Ui.S(24)), Ui.Text);
            int labelX = Ui.S(8);
            if (!IsPatternEditor)
                DrawText(g, string.IsNullOrEmpty(_beatmap) ? L.T("未打开谱面", "No beatmap open") : L.T("当前谱面 · ", "Beatmap · ") + _beatmap, Ui.SmallFont,
                    new Rectangle(labelX, Ui.S(29), Math.Max(0, Width - labelX - Ui.S(8)), Ui.S(22)), Ui.Subtle);
            if (!PlotBounds.IsEmpty && PlotBounds.IntersectsWith(e.ClipRectangle)) _sourcePlot.Draw(g, PlotBounds);
            foreach (var region in new[] { _ordinary, _composite })
            {
                if (!region.Bounds.IntersectsWith(e.ClipRectangle)) continue;
                GraphicsState state = g.Save();
                g.SetClip(region.Bounds, CombineMode.Intersect);
                int start = region.First + region.Scroll.Value;
                int end = Math.Min(region.First + region.Count, start + region.Page + 1);
                for (int i = start; i < end; i++) PaintRow(g, _visible[i], RowBounds(i));
                g.Restore(state);
            }
        }

        void PaintRow(Graphics g, Entry entry, Rectangle bounds)
        {
            MappingManagerRow row = entry.Row;
            bool section = IsSection(row.Kind);
            bool source = row.Key == _source;
            bool selected = _selected.Contains(row.Key);
            bool drop = entry == _dropTarget;
            Color fill = section ? SectionBack : selected || drop ? SelectionBack : source ? SourceBack : entry == _hot ? HoverBack : BackColor;
            using (var brush = new SolidBrush(fill)) g.FillRectangle(brush, bounds);
            if (source)
                using (var brush = new SolidBrush(Ui.Accent)) g.FillRectangle(brush, bounds.Left, bounds.Top, Ui.S(3), bounds.Height);

            Rectangle chevron = ChevronBounds(entry, bounds);
            if (IsBranch(row.Kind))
                MappingGlyph.Draw(g, IsExpanded(row) ? MappingGlyph.Kind.Down : MappingGlyph.Kind.Right, chevron, Ui.Accent, 11);
            int textLeft = chevron.Right + Ui.S(2);
            if (HasRowIcon(row.Kind))
            {
                MappingGlyph.Kind icon = MappingGlyph.Kind.File;
                Color color = Ui.Accent;
                switch (row.Kind)
                {
                    case MappingRowKind.PatternGroup:
                    case MappingRowKind.Subgroup: icon = MappingGlyph.Kind.Folder; color = Color.DarkOrange; break;
                    case MappingRowKind.CompositeGroup: icon = MappingGlyph.Kind.Folder; color = Color.DarkViolet; break;
                    case MappingRowKind.Batch: icon = MappingGlyph.Kind.Batch; color = Color.DarkOrange; break;
                    case MappingRowKind.Composite: icon = MappingGlyph.Kind.Composite; color = Color.DarkViolet; break;
                }
                MappingGlyph.Draw(g, icon, new Rectangle(textLeft, bounds.Top, Ui.S(16), bounds.Height), row.Invalid ? Ui.Warn : color, 14);
            }
            MappingRowAction[] actions = RowActions(row);
            int textRight = actions.Length == 0 ? bounds.Right - Ui.S(3) : ActionBounds(bounds, 0, actions.Length).Left - Ui.S(2);
            textLeft = TextLeft(entry, bounds);
            DrawText(g, row.Text, section ? Ui.BoldFont : Ui.UiFont,
                new Rectangle(textLeft, bounds.Top, Math.Max(0, textRight - textLeft), bounds.Height),
                row.Invalid ? Ui.Warn : source ? Ui.Accent : Ui.Text);

            bool focused = Focused && (row.Key == _focusKey || (_focusKey == null && entry.Index == _ordinary.Scroll.Value));
            for (int i = 0; i < actions.Length; i++)
            {
                Rectangle button = ActionBounds(bounds, i, actions.Length);
                if (entry == _hot && i == _hotSlot && ActionEnabled(row, actions[i]))
                    using (var brush = new SolidBrush(SelectionBack)) g.FillRectangle(brush, button);
                var icon = IsPatternEditor && row.Kind == MappingRowKind.OrdinarySection ? MappingGlyph.Kind.Add
                    : MappingGlyph.ActionIcon(actions[i], row.Eye, row.SelectedCount, row.MappingCount);
                MappingGlyph.Draw(g, icon, button,
                    ActionEnabled(row, actions[i]) ? Ui.Text : Ui.Subtle, 14);
                if (focused && i == _focusAction) ControlPaint.DrawFocusRectangle(g, button);
            }
            if (focused && _focusAction == Body && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, bounds);
            if (drop && row.Kind == MappingRowKind.PatternGroup)
                using (var pen = new Pen(Ui.Accent, Ui.S(2)))
                {
                    int y = _patternDropAfter ? bounds.Bottom - 1 : bounds.Top + 1;
                    g.DrawLine(pen, bounds.Left + Indent(entry), y, bounds.Right - 1, y);
                }
        }

        static void DrawText(Graphics g, string text, Font font, Rectangle bounds, Color color)
        {
            if (bounds.Width > 0)
                TextRenderer.DrawText(g, text, font, bounds, color, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _tips.Dispose();
                _expandOnHover.Dispose();
                _patternScroll.Dispose();
                _selectionMenu.Dispose();
                _sourcePlot.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    static class MappingGlyph
    {
        public enum Kind { Down, Right, Folder, File, Ordinary, Pointer, Batch, Composite, Pencil, Tag, Trash, Ungroup, Eye, EyeClosed, EyeMixed, Check, Checked, CheckMixed, Edit, DuplicatePattern, NewFolder, Note, Reverse, Filter, LayoutAdjustment, Add }

        public static Kind ActionIcon(MappingRowAction action, MappingEyeState eye, int selected, int total)
        {
            switch (action)
            {
                case MappingRowAction.Rename: return Kind.Pencil;
                case MappingRowAction.Alias: return Kind.Tag;
                case MappingRowAction.Delete: return Kind.Trash;
                case MappingRowAction.Degenerate: return Kind.Ungroup;
                case MappingRowAction.SelectAll: return selected == 0 ? Kind.Check : selected == total ? Kind.Checked : Kind.CheckMixed;
                case MappingRowAction.Edit: return Kind.Edit;
                case MappingRowAction.DuplicatePattern: return Kind.DuplicatePattern;
                case MappingRowAction.Reverse: return Kind.Reverse;
                case MappingRowAction.NewSubgroup: return Kind.NewFolder;
                default: return eye == MappingEyeState.Closed ? Kind.EyeClosed : eye == MappingEyeState.Mixed ? Kind.EyeMixed : Kind.Eye;
            }
        }

        public static Bitmap Bitmap(Kind kind, Color color)
        {
            int size = Ui.S(23);
            var bitmap = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bitmap)) Draw(g, kind, new Rectangle(0, 0, size, size), color, 21);
            return bitmap;
        }

        public static void Draw(Graphics g, Kind kind, Rectangle bounds, Color color, int designSize)
        {
            if(kind==Kind.Eye||kind==Kind.EyeClosed||kind==Kind.EyeMixed)
            {
                VisibilityGlyph.Draw(g,VisibilityGlyph.Fit(bounds,Ui.Sf(20)),kind==Kind.EyeClosed?VisibilityGlyphState.Closed:kind==Kind.EyeMixed?VisibilityGlyphState.Mixed:VisibilityGlyphState.Open,color);return;
            }
            float size = Ui.Sf(designSize);
            GraphicsState state = g.Save();
            g.TranslateTransform(bounds.Left + (bounds.Width - size) / 2f, bounds.Top + (bounds.Height - size) / 2f);
            g.ScaleTransform(size / 16, size / 16);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, 1.45f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                switch (kind)
                {
                    case Kind.LayoutAdjustment:
                        g.DrawRectangle(pen,3,3,10,10);g.DrawLine(pen,0,8,16,8);g.DrawLine(pen,8,0,8,16);
                        g.DrawRectangle(pen,1,1,4,4);g.DrawRectangle(pen,11,11,4,4);break;
                    case Kind.Down: Line(g, pen, 4, 6, 8, 10, 12, 6); break;
                    case Kind.Right: Line(g, pen, 6, 4, 10, 8, 6, 12); break;
                    case Kind.Folder:
                        Line(g, pen, 1, 13, 1, 3, 6, 3, 8, 5, 15, 5, 15, 13, 1, 13);
                        break;
                    case Kind.NewFolder:
                        Line(g, pen, 1, 14, 1, 3, 6, 3, 8, 5, 15, 5, 15, 14, 1, 14);
                        g.DrawLine(pen, 6, 9, 12, 9);
                        g.DrawLine(pen, 9, 6, 9, 12);
                        break;
                    case Kind.File:
                        Line(g, pen, 3, 15, 3, 1, 9, 1, 13, 5, 13, 15, 3, 15);
                        Line(g, pen, 9, 1, 9, 5, 13, 5);
                        break;
                    case Kind.Ordinary:
                        g.DrawRectangle(pen, 2, 4, 9, 10);
                        Line(g, pen, 6, 2, 14, 2, 14, 11);
                        break;
                    case Kind.Pointer:
                        using (var brush = new SolidBrush(color))
                            g.FillPolygon(brush, new[] { new Point(4, 1), new Point(13, 9), new Point(9, 9),
                                new Point(11, 14), new Point(8, 15), new Point(6, 10), new Point(3, 13) });
                        break;
                    case Kind.Batch:
                        g.DrawRectangle(pen, 6, 1, 4, 5);
                        g.DrawRectangle(pen, 1, 9, 5, 5);
                        g.DrawRectangle(pen, 10, 9, 5, 5);
                        break;
                    case Kind.Composite:
                        Line(g, pen, 1, 3, 6, 3, 10, 8, 15, 8);
                        Line(g, pen, 1, 13, 6, 13, 10, 8);
                        break;
                    case Kind.Note:
                        g.DrawRectangle(pen, 2, 10, 12, 4);
                        Line(g, pen, 5, 10, 5, 6, 8, 2, 11, 6, 11, 10);
                        break;
                    case Kind.Reverse:
                        Line(g, pen, 2, 12, 6, 12, 6, 9, 10, 9, 10, 6, 14, 6);
                        Line(g, pen, 5, 2, 2, 5, 5, 8);
                        g.DrawLine(pen, 2, 5, 7, 5);
                        break;
                    case Kind.Filter:
                        Line(g, pen, 2, 3, 14, 3, 10, 8, 10, 13, 6, 15, 6, 8, 2, 3);
                        break;
                    case Kind.Pencil:
                        Line(g, pen, 2, 14, 3, 10, 11, 2, 14, 5, 6, 13, 2, 14);
                        g.DrawLine(pen, 10, 3, 13, 6);
                        break;
                    case Kind.Tag:
                        Line(g, pen, 2, 2, 8, 2, 15, 9, 9, 15, 2, 8, 2, 2);
                        g.DrawEllipse(pen, 5, 5, 1, 1);
                        break;
                    case Kind.Trash:
                        Line(g, pen, 2, 4, 14, 4);
                        Line(g, pen, 5, 4, 6, 2, 10, 2, 11, 4);
                        Line(g, pen, 4, 4, 5, 14, 11, 14, 12, 4);
                        g.DrawLine(pen, 8, 7, 8, 11);
                        break;
                    case Kind.Ungroup:
                        Line(g, pen, 6, 4, 2, 4, 2, 12, 6, 12);
                        Line(g, pen, 10, 4, 14, 4, 14, 12, 10, 12);
                        g.DrawLine(pen, 8, 2, 8, 5);
                        g.DrawLine(pen, 8, 11, 8, 14);
                        break;
                    case Kind.Check:
                    case Kind.Checked:
                    case Kind.CheckMixed:
                        g.DrawRectangle(pen, 1, 1, 14, 14);
                        if (kind == Kind.Checked) Line(g, pen, 4, 8, 7, 11, 12, 5);
                        if (kind == Kind.CheckMixed) g.DrawLine(pen, 4, 8, 12, 8);
                        break;
                    case Kind.Edit:
                        for (int y = 3; y <= 13; y += 5) g.DrawLine(pen, 1, y, 15, y);
                        g.DrawLine(pen, 5, 1, 5, 5);
                        g.DrawLine(pen, 11, 6, 11, 10);
                        g.DrawLine(pen, 7, 11, 7, 15);
                        break;
                    case Kind.DuplicatePattern:
                        g.DrawRectangle(pen, 5, 5, 9, 10);
                        Line(g, pen, 2, 12, 2, 2, 11, 2);
                        break;
                    case Kind.Add:
                        g.DrawLine(pen, 3, 8, 13, 8);
                        g.DrawLine(pen, 8, 3, 8, 13);
                        break;
                }
            }
            g.Restore(state);
        }

        static void Line(Graphics g, Pen pen, params int[] xy)
        {
            var points = new Point[xy.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new Point(xy[i * 2], xy[i * 2 + 1]);
            g.DrawLines(pen, points);
        }
    }
}
