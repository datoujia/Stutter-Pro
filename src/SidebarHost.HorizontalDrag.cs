using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    partial class SidebarHost
    {
        Form _dragOwner;
        bool _shareWithMappingColumns;
        internal bool ShareWithMappingColumns
        {
            set { if (_shareWithMappingColumns != value) { _shareWithMappingColumns = value; LayoutItems(); } }
        }

        Dictionary<SidebarChild, Rectangle> HorizontalItemBounds(IList<SidebarChild> order)
        {
            var result = new Dictionary<SidebarChild, Rectangle>();
            int total = Math.Max(0, ClientSize.Width - Math.Max(0, order.Count-1)*GapPx);
            // Keep file and tempo controls usable as the mapping columns take tray space.
            int regularWeight = _shareWithMappingColumns ? Math.Max(total/5, Math.Min(total/3, Ui.S(170))) : 1;
            regularWeight = Math.Max(1, regularWeight);
            int effectWeight = _shareWithMappingColumns ? Math.Max(1, total-2*regularWeight) : 3;
            int collapsed = 0, weights = 0;
            foreach (var child in order)
            {
                if (child.Collapsed) collapsed++;
                else weights += child.Key == "effects" ? effectWeight : regularWeight;
            }
            int small = Math.Min(Ui.S(98), total/Math.Max(1, order.Count));
            int available = total - collapsed*small, x = 0, used = 0;
            foreach (var child in order)
            {
                int width = small;
                if (!child.Collapsed)
                {
                    int weight = child.Key == "effects" ? effectWeight : regularWeight;
                    width = available*(used+weight)/weights - available*used/weights;
                    used += weight;
                }
                result[child] = new Rectangle(x, 0, width, child.VisibleHeight);
                x += width + GapPx;
            }
            return result;
        }

        void MoveHorizontalDrag(int pointerX)
        {
            if (!_dragging || _drag == null) return;
            _drag.Left = Math.Max(0, Math.Min(Math.Max(0, ClientSize.Width-_drag.Width), pointerX-_dragGrab));
            int index = 0;
            foreach (var child in Items)
                if (child != _drag && pointerX >= child.Left+child.Width/2) index++;
            if (index == _targetIndex) return;
            _targetIndex = index;
            BeginAnim();
        }

        void AttachDragOwner()
        {
            DetachDragOwner();
            _dragOwner = FindForm();
            if (_dragOwner != null) _dragOwner.Deactivate += DragOwnerDeactivated;
        }

        void DetachDragOwner()
        {
            if (_dragOwner != null) _dragOwner.Deactivate -= DragOwnerDeactivated;
            _dragOwner = null;
        }

        void DragOwnerDeactivated(object sender, EventArgs e) { CancelActiveDrag(); }

        internal void CancelActiveDrag() { if (_dragging && _drag != null) CancelDrag(_drag); }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible) CancelActiveDrag();
            base.OnVisibleChanged(e);
        }
    }
}
