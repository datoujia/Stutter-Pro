using System;

namespace StutterPro
{
    partial class SidebarHost
    {
        internal int ExpandedCount
        {
            get
            {
                int count = 0;
                foreach (var child in Items) if (!child.Collapsed) count++;
                return count;
            }
        }

        internal void EnsureExpandedSection()
        {
            if (!HorizontalLayout && Items.Count > 0 && ExpandedCount == 0)
                Items[0].Collapsed = false;
        }

        internal SidebarChild NextExpanded(SidebarChild child)
        {
            int index = Items.IndexOf(child);
            if (index >= 0)
                for (int i = index + 1; i < Items.Count; i++)
                    if (!Items[i].Collapsed) return Items[i];
            return null;
        }

        static int MinimumSectionHeight { get { return Ui.S(SidebarChild.DesignHeaderHeight + 26); } }

        static double ExtraWeight(SidebarChild child)
        {
            return Math.Max(0, child.PreferredHeight - MinimumSectionHeight);
        }

        // Each open pane gets space for its header and a usable content row.
        // Divide the rest by the saved preferences. Rounding cumulative edges
        // makes the last section end at the exact bottom at every DPI.
        void AllocateVerticalHeights()
        {
            if (Items.Count == 0) return;
            int open = ExpandedCount;
            int budget = Math.Max(0, ClientSize.Height - (Items.Count - 1) * GapPx);
            int header = Math.Min(Ui.S(SidebarChild.DesignHeaderHeight), budget / Items.Count);
            int space = budget - (Items.Count - open) * header;
            int minimum = open == 0 ? 0 : Math.Min(MinimumSectionHeight, space / open);
            int extra = space - open * minimum;
            double totalWeight = 0;
            foreach (var child in Items) if (!child.Collapsed) totalWeight += ExtraWeight(child);
            double usedWeight = 0;
            int usedPixels = 0;
            foreach (var child in Items)
            {
                if (child.Collapsed) { child.AllocatedHeight = header; continue; }
                usedWeight += totalWeight == 0 ? 1 : ExtraWeight(child);
                int edge = (int)Math.Round(extra * usedWeight / (totalWeight == 0 ? open : totalWeight));
                child.AllocatedHeight = minimum + edge - usedPixels;
                usedPixels = edge;
            }
        }

        internal void SettleHeights() { LayoutItemsImmediate(); }

        internal void MoveBoundary(SidebarChild upper, int requestedHeight)
        {
            SidebarChild lower = NextExpanded(upper);
            if (lower == null || HorizontalLayout || upper.Collapsed) return;
            int minimum = MinimumSectionHeight;
            int free = upper.Height + lower.Height - 2 * minimum;
            if (free <= 0) return;
            int target = Math.Min(free, Math.Max(0, requestedHeight - minimum));
            if (target == upper.Height - minimum) return;

            double combined = ExtraWeight(upper) + ExtraWeight(lower);
            if (combined == 0)
            {
                // An old setting may specify the minimum for every section.
                // Its equal-share layout becomes the starting point for dragging.
                foreach (var child in Items)
                    if (!child.Collapsed) child.PreferredHeight = minimum + Math.Max(0, child.Height - minimum);
                combined = ExtraWeight(upper) + ExtraWeight(lower);
            }
            double share = combined * target / free;
            upper.PreferredHeight = minimum + share;
            lower.PreferredHeight = minimum + combined - share;
            // Older settings may already be at the persisted height limit. Scale
            // all weights together so a large transfer still survives a reload.
            double maxWeight = 0;
            foreach (var child in Items) maxWeight = Math.Max(maxWeight, ExtraWeight(child));
            double limit = Ui.S(8192) - minimum;
            if (maxWeight > limit)
                foreach (var child in Items)
                    child.PreferredHeight = minimum + ExtraWeight(child) * limit / maxWeight;
            LayoutItemsImmediate();
        }
    }
}
