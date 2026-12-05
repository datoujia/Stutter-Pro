using System;
using System.Drawing;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        Color _bottomCoverColor = Color.Transparent;

        internal void SetBottomCoverEffect(bool visible, double opacity)
        {
            Color color = visible ? WithLayerOpacity(CStage, ClampOpacity(opacity)) : Color.Transparent;
            if (color == _bottomCoverColor) return;
            _bottomCoverColor = color;
            FirePreviewLayersChanged();
        }

        Rectangle BottomCoverBounds()
        {
            if (!_notesHeadsVisible || _bottomCoverColor.A == 0) return Rectangle.Empty;
            int top = Math.Max(_stage.Top, (int)Math.Ceiling(JudgeLineTop + JudgeLineThickness));
            return top < _stage.Bottom
                ? Rectangle.FromLTRB(_stage.Left, top, _stage.Right, _stage.Bottom)
                : Rectangle.Empty;
        }
    }
}
