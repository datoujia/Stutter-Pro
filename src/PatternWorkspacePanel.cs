using System;
using System.Windows.Forms;

namespace StutterPro
{
    // SizeChanged may run while TableLayoutPanel is still applying a cached
    // column grid. Prepare absolute sizes before its layout engine takes the
    // snapshot, so the first maximize/restore pass uses the current client area.
    sealed class PatternWorkspacePanel : TableLayoutPanel
    {
        internal Action PrepareLayout;
        bool _preparing;

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (!_preparing && PrepareLayout != null)
            {
                _preparing = true;
                try { PrepareLayout(); }
                finally { _preparing = false; }
            }
            base.OnLayout(e);
        }
    }
}
