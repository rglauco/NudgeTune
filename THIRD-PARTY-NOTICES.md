# Third-party components

NudgeTune is licensed under AGPL-3.0-or-later. It uses, but does not contain in this repository:

| Component | Use | License |
|---|---|---|
| [mpv / libmpv](https://mpv.io) | decoding, playback, resampling (loaded at run time) | GPL-2.0-or-later (LGPL-2.1-or-later in builds without GPL parts) |
| [Rubber Band](https://breakfastquay.com/rubberband/) | time stretching (inside libmpv) | GPL-2.0-or-later |
| [FFmpeg](https://ffmpeg.org) | export encoding (run as a separate program) | LGPL-2.1+ / GPL-2.0+ depending on the build |
| [Avalonia](https://avaloniaui.net) | user interface | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp), [HarfBuzzSharp](https://github.com/mono/SkiaSharp) | rendering | MIT |

Anyone redistributing NudgeTune together with a libmpv or ffmpeg binary must also comply with the licenses of those binaries (including offering their source code).
