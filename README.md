<p align="center"><img src="docs/colorsubs.jpg" alt="ColorSubs: YouTube subtitles in color" width="840"></p>

# ColorSubs

ColorSubs is a free subtitle editor for Windows that brings color to YouTube subtitles. Colors, glow and karaoke effects appear in YouTube's own player, so nothing is burned into the video and viewers can still turn the subtitles off.

**[Download the latest version](https://github.com/ColorSubs/ColorSubs/releases/latest)** · [Report a bug](https://github.com/ColorSubs/ColorSubs/issues/new?template=bug.yml) · [Request a feature](https://github.com/ColorSubs/ColorSubs/issues/new?template=idea.yml)

<p align="center"><img src="docs/editor.png" alt="The ColorSubs editor with a subtitle list, a video preview and a timeline" width="840"></p>

## Features

| | |
|---|---|
| **Automatic subtitles** | Magic writes the subtitles of a video: speech, speakers, songs and sounds |
| **Color Crew** | Gives every speaker a color and highlights each word as it is spoken |
| **60 styles** | Neon, glow, rainbow, shake, karaoke and more, applied with one click |
| **Follow** | Tracks a person or an object in the video and moves the subtitle along with it |
| **Translation** | Translates subtitles, titles and descriptions into 85 languages and keeps the colors |
| **Voiceover** | Records your voice while the subtitles show you what to say |
| **YouTube Studio extension** | Adds subtitles, titles and descriptions to your video in the browser |
| **Color check** | Shows how colorblind viewers see your colors and suggests better ones |

The app is available in English, German, Spanish and Icelandic.

<p align="center"><img src="docs/follow.gif" alt="A subtitle that follows a bouncing ball" width="640"><br><em>Follow keeps a subtitle next to a moving object, also on YouTube.</em></p>

## Installation

1. Download `ColorSubs-Setup.exe` from the [latest release](https://github.com/ColorSubs/ColorSubs/releases/latest).
2. Open it. No administrator password is needed.

ColorSubs runs on Windows 10 and 11. The speech and translation models are downloaded the first time you use them, and the app shows the size before it starts.

> The setup file is not signed yet, so Windows may show a warning. Click **More info**, then **Run anyway**. You can compare the file with `SHA256SUMS.txt` in the release, or [build it yourself](#building-from-source).

### Browser extension

The extension for Firefox, Chrome and Edge comes with the app. Click **Export**, then **Straight to YouTube**, and follow the steps. Its source code is in [`extension`](extension).

## Privacy

Speech recognition and translation run on your own PC. There is no account, no advertising and no tracking, and your videos never leave your computer. [PRIVACY.md](PRIVACY.md) lists every situation in which the app uses the internet.

## Building from source

Everything needed to build ColorSubs is already part of Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This creates `YTColorSubtitles.exe` next to the script. To run the tests:

```powershell
powershell -ExecutionPolicy Bypass -File test.ps1
```

| Folder | Contents |
|---|---|
| `src` | The app, written in C# 5 and WPF. `speech_helper.py` runs the speech models |
| `extension` | The browser extension |
| `tests` | The tests of the app |
| `tools/extension` | Scripts that pack and test the extension |
| `lib` | YTSubConverter and WebView2, with their licenses |

## Contributing

Bug reports and feature requests are welcome. [CONTRIBUTING.md](CONTRIBUTING.md) explains how to send them and how to suggest a change to the code.

## Credits

ColorSubs is built on [YTSubConverter](https://github.com/arcusmaximus/YTSubConverter) by arcusmaximus, which made colored YouTube subtitles possible. [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists all other projects and models and their licenses.

ColorSubs is not affiliated with YouTube or Google.

## License

ColorSubs is released under the [MIT license](LICENSE). Some models that the app downloads have licenses of their own, and a few of them allow non-commercial use only. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
