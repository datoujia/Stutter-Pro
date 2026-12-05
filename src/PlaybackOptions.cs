using System;

// ======================================================================
// Stutter Pro 2.0 —— 播放选项兼容入口（历史名称，保留给 B 的音频播放层）
//
// T24 起全局设置统一在 GlobalSettings（唯一设置文件 settings.ini）。
// 这里只做**转发**，避免 B 的 BeatmapPreview/BeatmapAudio 现有调用改动：
//   PlaybackOptions.KeepPitchOnSpeed  ==  GlobalSettings.KeepPitchOnSpeed
// 新代码请直接用 GlobalSettings（音量 VolumePercent / 时间格式 TimeFormat / 撤销上限 UndoLimit）。
// ======================================================================
namespace StutterPro
{
    /// <summary>兼容转发：倍速播放时保持音高（真实状态在 GlobalSettings）。</summary>
    static class PlaybackOptions
    {
        /// <summary>倍速播放时保持音高（默认 true）。等价于 GlobalSettings.KeepPitchOnSpeed。</summary>
        public static bool KeepPitchOnSpeed
        {
            get { return GlobalSettings.KeepPitchOnSpeed; }
            internal set { GlobalSettings.KeepPitchOnSpeed = value; }
        }
    }
}
