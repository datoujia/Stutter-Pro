using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        static readonly Color DistanceModeAccent = Ui.SelectedBg;
        bool _distanceMode;
        PreviewDistanceMap _distanceMap;
        PreviewDistanceMap.Origin _distanceOrigin;
        PreviewDistanceMap.Origin _distanceZero;
        int _distanceRevision;
        Rectangle _distanceSwitch, _timeModeRect, _distanceModeRect;

        internal bool DistanceMode { get { return _distanceMode; } }
        internal Rectangle TimeModeRect { get { return _timeModeRect; } }
        internal Rectangle DistanceModeRect { get { return _distanceModeRect; } }

        PreviewDistanceMap.Origin DistanceOrigin()
        {
            if (_distanceMap == null) return default(PreviewDistanceMap.Origin);
            if (!ReferenceEquals(_distanceOrigin.Map, _distanceMap) || _distanceOrigin.Time != _judgeTime)
                _distanceOrigin = _distanceMap.At(_judgeTime);
            return _distanceOrigin;
        }

        void RebuildDistanceMap()
        {
            if (!_distanceMode && _distanceMap == null) return;
            _distanceMap = _distanceMode ? PreviewDistanceMap.Build(_chart, _svFinalPreview, EffectiveBaseBpm) : null;
            _distanceOrigin = default(PreviewDistanceMap.Origin);
            _distanceZero = _distanceMap == null ? default(PreviewDistanceMap.Origin) : _distanceMap.At(0);
            _distanceRevision++;
        }

        void ApplyDistanceMode(bool distance)
        {
            if (_distanceMode == distance) return;
            _distanceMode = distance;
            RebuildDistanceMap();
        }

        void SelectDistanceMode(bool distance)
        {
            if (!_has || _distanceMode == distance) return;
            ApplyDistanceMode(distance);
            Invalidate();
            FireViewChanged();
            FireViewStateChanged();
        }

        void LayoutDistanceSwitch(int x, int y, int width, int height)
        {
            _distanceSwitch = new Rectangle(x, y, width, height);
            int middle = x + width / 2;
            _timeModeRect = Rectangle.FromLTRB(x, y, middle, y + height);
            _distanceModeRect = Rectangle.FromLTRB(middle, y, x + width, y + height);
        }

        void DrawDistanceSwitch(Graphics g)
        {
            if (_distanceSwitch.Width < 2) return;
            using (var track = new SolidBrush(Ui.ButtonBg))
            using (var active = new SolidBrush(DistanceModeAccent))
            {
                int radius = PreviewLayoutPixel(4);
                FillRound(g, track, _distanceSwitch, radius);
                if (_has) FillRound(g, active, _distanceMode ? _distanceModeRect : _timeModeRect, radius);
            }
            DrawPreviewText(g, L.T("时间", "Time"), _timeModeRect, _has && !_distanceMode ? Ui.Accent : Ui.Subtle, false, StringAlignment.Center);
            DrawPreviewText(g, L.T("距离", "Distance"), _distanceModeRect, _has && _distanceMode ? Ui.Accent : Ui.Subtle, false, StringAlignment.Center);
        }
    }
}
