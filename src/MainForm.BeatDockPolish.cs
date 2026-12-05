using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        int[] _previewEffectColumnDividers = new int[0];

        void SetPreviewEffectColumnDividers(int columns, int cellWidth, int gap)
        {
            var dividers = new int[Math.Max(0, columns-1)];
            for (int i = 0; i < dividers.Length; i++) dividers[i] = (i+1)*(cellWidth+gap)-gap/2;
            bool changed = dividers.Length != _previewEffectColumnDividers.Length;
            if (!changed)
                for (int i = 0; i < dividers.Length; i++) changed |= dividers[i] != _previewEffectColumnDividers[i];
            _previewEffectColumnDividers = dividers;
            if (changed) _previewEffectsChild.Rows.Invalidate();
        }

        void PaintPreviewEffectColumnDividers(object sender, PaintEventArgs e)
        {
            if (!_chartSidebar.HorizontalLayout || _previewEffectColumnDividers.Length == 0) return;
            var rows = _previewEffectsChild.Rows;
            using (var pen = new Pen(Color.FromArgb(45, 52, 58)))
                foreach (int x in _previewEffectColumnDividers)
                    e.Graphics.DrawLine(pen, x, Ui.S(3), x, Math.Max(Ui.S(3), rows.Height-Ui.S(3)));
        }
    }
}
