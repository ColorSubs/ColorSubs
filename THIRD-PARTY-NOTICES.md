# The work of other people

ColorSubs itself has the [MIT license](LICENSE). These parts have licenses of their own.

## Inside the app

| What | By | License |
|---|---|---|
| [YTSubConverter](https://github.com/arcusmaximus/YTSubConverter) 1.6.5 | arcusmaximus | MIT, see `lib/YTSubConverter-LICENSE.txt` |
| [WebView2](https://developer.microsoft.com/microsoft-edge/webview2) | Microsoft | BSD style, see `lib/WebView2-LICENSE.txt` |

Both license texts are also inside of the program file.

## Downloaded later, only when somebody uses them

The app gets these from their own pages and never passes them on. It shows how big a download is before it starts.

| What it does | What | License |
|---|---|---|
| Writes down speech | [Whisper](https://github.com/openai/whisper) by OpenAI, run by [WhisperX](https://github.com/m-bain/whisperX), [faster-whisper](https://github.com/SYSTRAN/faster-whisper), [whisper.cpp](https://github.com/ggml-org/whisper.cpp) or [Const-me's Whisper](https://github.com/Const-me/Whisper) | MIT (Whisper, faster-whisper, whisper.cpp), BSD-2-Clause (WhisperX), MPL-2.0 (Const-me) |
| Translates | [MADLAD-400](https://huggingface.co/google/madlad400-3b-mt) by Google, made smaller by [Nextcloud](https://huggingface.co/Nextcloud-AI/madlad400-3b-mt-ct2-int8_float32), run by [CTranslate2](https://github.com/OpenNMT/CTranslate2) | Apache-2.0, MIT (CTranslate2) |
| Tells voices apart | [WeSpeaker](https://github.com/wenet-e2e/wespeaker), ResNet34-LM, trained on VoxCeleb | CC BY 4.0 (the model) |
| Turns the music down | [Hybrid Demucs](https://github.com/facebookresearch/demucs) by Meta | MIT |
| Hears sounds | The model [CED small](https://huggingface.co/mispeech/ced-small) by Heinrich Dinkel and others | Apache-2.0 (the model) |
| Finds the time of every word | A wav2vec 2.0 model for each language | see below |
| Runs all of this | [Python](https://www.python.org) and its packages, set up by [uv](https://github.com/astral-sh/uv) | PSF, Apache-2.0 or MIT (uv), and the licenses of the packages in `src/requirements.txt` |
| Opens videos | [FFmpeg](https://ffmpeg.org), if it is installed on the PC | LGPL or GPL |

### The models for the time of every word

WhisperX chooses one for the language of the video. Most of them have the Apache-2.0 license. These are different:

- **German, French, Spanish and Italian:** VoxPopuli models by Meta, [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/). **They are for non-commercial use only.**
- Turkish: CC BY 4.0. Swedish: CC0.
- Danish, Hebrew, Hindi, Croatian and Galician: their pages name another license or none. Look at the page of the model before you use it for something commercial.

## Colors for everyone

The colors that colorblind people see are calculated with the numbers from Machado, Oliveira and Fernandes, "A Physiologically-based Model for Simulation of Color Vision Deficiency", IEEE Transactions on Visualization and Computer Graphics, 2009.

## Names

YouTube is a trademark of Google LLC. Windows and Edge are trademarks of Microsoft. Firefox is a trademark of the Mozilla Foundation. ColorSubs belongs to none of them.