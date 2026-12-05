# Third-party notices

Stutter Pro builds two audio decoders directly from source. Their original copyright notices and license texts accompany this source and the Windows distribution.

| Component | Version and upstream | License | Local changes |
|---|---|---|---|
| NLayer (MP3) | [51ca3ec](https://github.com/naudio/NLayer/tree/51ca3ec1304f0e2bbaa3cadca69013f4af8ae6f1) | [MIT, © 2018 Mark Heath, Andrew Ward & Contributors](src/thirdparty/NLayer-51ca3ec/LICENSE) | The backward seek fix in MpegStreamReader was backported from [upstream PR 51](https://github.com/naudio/NLayer/pull/51). |
| NVorbis (Ogg Vorbis) | [v0.8.4](https://github.com/NVorbis/NVorbis/tree/v0.8.4) | [Microsoft Public License (Ms-PL)](src/thirdparty/NVorbis-v0.8.4/COPYING) | Decoder sources are unchanged. |

The source tree includes the upstream decoder code and omits upstream project files, sample apps and assembly metadata. Playback, time stretching and the audio clock are implemented in [BeatmapAudio.cs](src/BeatmapAudio.cs). When distributing a build, include the project LICENSE, this notice and both files in the generated licenses directory.
