# Runs WhisperX (https://github.com/m-bain/whisperX) for YT Color Subtitles.
#
#   speech_helper.py check
#   speech_helper.py audio      video.mp4 sound.wav
#   speech_helper.py stereo     video.mp4 sound.wav
#   speech_helper.py tracks     video.mkv
#     "audio" and "stereo" can have the number of a sound behind them, for a video with more than one.
#   speech_helper.py playable   video.webm copy.mp4
#   speech_helper.py transcribe job.json
#   speech_helper.py align      job.json
#   speech_helper.py detect     job.json
#   speech_helper.py who        job.json
#   speech_helper.py translate  job.json
#   speech_helper.py sounds     job.json
#   speech_helper.py voice      job.json
#   speech_helper.py hear       job.json
#     "hear" writes down the words with the model in "folder", for a second opinion.
#
# job.json: {"audio": 16 kHz mono wav, "out": result file, "language": "en" or "", "model": "small",
#            "models": folder for downloads, "timing": {"no": "Norwegian (3.9 GB)", ...} for timing models not here yet,
#            "segments": [{"start": s, "end": s, "text": "..."}]}
# "hint" can be a sentence with names that may be said, for "transcribe".
# "who" finds out who is talking. It also needs "voices" (the voice model) and "people" (how many, 0 if unknown). Its segments
# may have "words": [{"start": s, "end": s, "text": "..."}], and each one gets a person: {"people": n, "segments": [{"who": 0, "words": [0, 0, 1]}]}
# "translate" doesn't use sound: {"texts": ["..."], "to": "is", "folder": folder of the translator, "out": result file}
#   With "all": ["is", "es", ...] in the place of "to" it goes through many languages. Each one gets a file next to "out", like out + ".is",
#   and a line "@@= is" when it is done.
# "sounds" finds door slams, laughs and so on: {"audio": wav, "sounds": the sound model, "least": 0.35, "words": {"laughs": [16, 17]}, "long": ["rain falls"], "out": result file}
#   The numbers are AudioSet classes. The answer: {"found": [{"word": "laughs", "start": s, "end": s, "score": 0.8}]}
#   With "segments" the answer also has "songs": true for every segment that is sung, and "shouts": how sure it is that it is shouted, from 0
#   to 1. "voice" is the sound with the music turned down, which is needed for both. When the segments have "words" with a start, an end and a
#   score, there is also "whispers": true for every whispered segment, and "held": the words that are dragged out, with their seconds.
# "voice" turns the music down: {"audio": 44.1 kHz stereo wav, "separator": the model, "voice": the 16 kHz mono wav to write, "second": one with a bit more music, "out": result file}
# "who" can also get "known": [{"name": "Blitz", "voices": ["fingerprint", ...]}], and its answer has
#   "persons": [{"name": "Blitz" or null, "voice": "fingerprint", "seconds": s, "best": [[start, end], ...]}] in the order of the numbers.
#   A fingerprint is 256 small numbers, one byte each, as base64.
# Progress goes to standard output as lines that start with "@@": a percentage (-1 if unknown), then what is happening.
import json
import os
import sys
import traceback
import warnings

warnings.filterwarnings("ignore")
os.environ.setdefault("HF_HUB_DISABLE_TELEMETRY", "1")
os.environ.setdefault("HF_HUB_DISABLE_SYMLINKS_WARNING", "1")
os.environ.setdefault("PYANNOTE_METRICS_ENABLED", "0")
os.environ.setdefault("TOKENIZERS_PARALLELISM", "false")
RATE = 16000
BEFORE, AFTER = 0.6, 0.4  # seconds of extra room when a line is matched to the voice
# Telling people apart. Measured on conversations put together from recordings of known speakers.
MOST_PEOPLE = 7
CUT, LEAST = 0.65, 2.5  # how different the fingerprints in a group may be, and how many seconds make a person
SAME_PERSON, MAYBE_SAME = 0.5, 0.3  # two groups that are closer than this are one person
WINDOW, WORD = 1.2, 0.9  # seconds around a word, and how much they count against the whole piece
CHANGE, CHANGE_STOP, CHANGE_PAUSE = 0.6, 0.25, 0.2
KNOWN, KNOWN_LEAD = 0.6, 0.1  # how close a voice from another video has to be, and how much closer than the next one


def say(percent, text):
    print("@@%d %s" % (percent, text), flush=True)


def load_wav(path):
    import wave
    import numpy as np
    with wave.open(path, "rb") as w:
        if w.getframerate() != RATE or w.getnchannels() != 1 or w.getsampwidth() != 2:
            raise ValueError("The sound must be 16 kHz, mono, 16-bit.")
        data = w.readframes(w.getnframes())
    return np.frombuffer(data, np.int16).astype(np.float32) / 32768.0


def tracks(video):
    """The sounds in a file: language, title, kind and whether it is the normal one."""
    import av
    with av.open(video) as source:
        for s in source.streams.audio:
            info = dict(s.metadata)
            print("@@t %s|%s|%s|%d" % (info.get("language", ""), info.get("title", "").replace("|", " "), s.layout.name.split("(")[0], 1 if s.disposition & av.stream.Disposition.default else 0), flush=True)


def pictures(video, start, length, width, height, fps):
    """Small gray pictures of a part of a video, one byte for every dot, all of them in a row. For following a spot when ffmpeg isn't installed."""
    import av
    count, done, last = max(1, round(length * fps)), 0, None
    with av.open(video) as source:
        stream = source.streams.video[0]
        stream.thread_type = "AUTO"
        begin = (source.start_time or 0) / 1000000.0
        if start > 1:
            source.seek(int((begin + start - 0.5) * 1000000), backward=True)
        for frame in source.decode(stream):
            at = float(frame.time) - begin - start
            # Every moment gets the picture that is on the screen then, also when the video has fewer pictures.
            while last is not None and done < count and done / fps < at - 0.0005:
                sys.stdout.buffer.write(last)
                done += 1
            if done >= count:
                break
            if at > -1:
                last = frame.reformat(width, height, "gray", interpolation="AREA").to_ndarray().tobytes()
        while last is not None and done < count:
            sys.stdout.buffer.write(last)
            done += 1
    sys.stdout.buffer.flush()


def extract(video, out, rate=RATE, channels=1, track=0):
    """Used when ffmpeg isn't installed: WhisperX brings PyAV, which reads the same files."""
    import wave
    import av
    with av.open(video) as source, wave.open(out, "wb") as w:
        w.setnchannels(channels)
        w.setsampwidth(2)
        w.setframerate(rate)
        if not source.streams.audio:
            raise ValueError("There is no sound in it.")
        to_mono = av.AudioResampler(format="s16", layout="stereo" if channels == 2 else "mono", rate=rate)
        first = True
        for frame in source.decode(audio=min(track, len(source.streams.audio) - 1)):
            if first and frame.time is not None:
                # Sound that starts later than the picture gets silence in front, so the times fit the video.
                late = float(frame.time) - (source.start_time or 0) / 1000000.0
                w.writeframes(b"\0\0" * channels * int(max(0.0, late) * rate))
            first = False
            frame.pts = None
            for part in to_mono.resample(frame):
                w.writeframes(bytes(part.planes[0])[: part.samples * 2 * channels])
        for part in to_mono.resample(None):
            w.writeframes(bytes(part.planes[0])[: part.samples * 2 * channels])


def playable(source_file, out):
    """Used when ffmpeg isn't installed: writes a copy that Windows can play, H.264 up to 720p with AAC sound."""
    import av
    import numpy as np
    from fractions import Fraction
    with av.open(source_file) as source:
        pictures = [s for s in source.streams.video if not s.disposition & av.stream.Disposition.attached_pic]
        sounds = list(source.streams.audio)
        if not pictures and not sounds:
            raise ValueError("There is no picture or sound in it.")
        if not pictures:
            print("kind=m4a", flush=True)
        length = (source.duration or 0) / 1000000.0
        begin = (source.start_time or 0) / 1000000.0
        with av.open(out, "w", format="mp4") as target:
            video = audio = to_stereo = None
            if pictures:
                p = pictures[0]
                height = max(2, min(720, p.height) // 2 * 2)
                width = max(2, int(round(p.width * height / p.height / 2.0)) * 2)
                rate = min(Fraction(60), Fraction(p.average_rate or 30).limit_denominator(1001))
                video = target.add_stream("libx264", rate=rate, options={"preset": "ultrafast", "crf": "22", "g": "30"})
                video.width, video.height, video.pix_fmt = width, height, "yuv420p"
                video.codec_context.time_base = video.time_base = Fraction(1, 90000)
            if sounds:
                audio = target.add_stream("aac", rate=48000, layout="stereo")
                to_stereo = av.AudioResampler(format="fltp", layout="stereo", rate=48000, frame_size=1024)
            shown, heard, last = -1, None, -1
            for packet in source.demux(*([pictures[0]] if pictures else []), *(sounds[:1])):
                for frame in packet.decode():
                    at = max(0.0, float(frame.time or 0) - begin)
                    if isinstance(frame, av.VideoFrame):
                        stamp = int(at * 90000)
                        if stamp <= last:
                            continue
                        last = stamp
                        frame = frame.reformat(width=width, height=height, format="yuv420p")
                        frame.pts, frame.time_base = stamp, Fraction(1, 90000)
                        frame.pict_type = av.video.frame.PictureType.NONE
                        target.mux(video.encode(frame))
                    else:
                        if heard is None:
                            # Sound that starts later than the picture gets silence in front.
                            heard = 0
                            for _ in range(int(at * 48000) // 1024):
                                quiet = av.AudioFrame.from_ndarray(np.zeros((2, 1024), np.float32), format="fltp", layout="stereo")
                                quiet.sample_rate, quiet.pts, quiet.time_base = 48000, heard, Fraction(1, 48000)
                                heard += 1024
                                target.mux(audio.encode(quiet))
                        frame.pts = None
                        for part in to_stereo.resample(frame):
                            part.pts, part.time_base = heard, Fraction(1, 48000)
                            heard += part.samples
                            target.mux(audio.encode(part))
                    if length and int(at / length * 100) > shown:
                        shown = int(at / length * 100)
                        say(min(100, shown), "Making a copy")
            if video:
                target.mux(video.encode(None))
            if audio:
                for part in to_stereo.resample(None):
                    part.pts, part.time_base = heard or 0, Fraction(1, 48000)
                    heard = (heard or 0) + part.samples
                    target.mux(audio.encode(part))
                target.mux(audio.encode(None))


def join(video, sound, out):
    """Used when ffmpeg isn't installed: the picture of a video as it is, with another sound. "-" means only the sound."""
    import av
    from fractions import Fraction
    source = None if video == "-" else av.open(video)
    try:
        with av.open(sound) as heard, av.open(out, "w", format="mp4", options={"movflags": "+faststart"}) as target:
            pictures = [] if source is None else [s for s in source.streams.video if not s.disposition & av.stream.Disposition.attached_pic]
            to = target.add_stream_from_template(pictures[0]) if pictures else None
            audio = target.add_stream("aac", rate=48000, layout="stereo")
            audio.bit_rate = 192000
            change = av.AudioResampler(format="fltp", layout="stereo", rate=48000, frame_size=1024)
            samples = 0

            def write(frame):
                nonlocal samples
                for part in change.resample(frame):
                    part.pts, part.time_base = samples, Fraction(1, 48000)
                    samples += part.samples
                    target.mux(audio.encode(part))

            sounds = heard.decode(audio=0)
            begin = None
            if pictures:
                for packet in source.demux(pictures[0]):
                    if packet.dts is None:
                        continue
                    if begin is None:
                        begin = packet.dts
                    # Sound and picture go into the file side by side, so a player doesn't have to jump.
                    at = float((packet.dts - begin) * packet.time_base)
                    while samples / 48000.0 < at + 0.5:
                        frame = next(sounds, None)
                        if frame is None:
                            break
                        frame.pts = None
                        write(frame)
                    packet.stream = to
                    target.mux(packet)
            for frame in sounds:
                frame.pts = None
                write(frame)
            write(None)
            target.mux(audio.encode(None))
    finally:
        if source is not None:
            source.close()


def threads():
    # Leave some of the processor free so the PC stays usable.
    return max(1, (os.cpu_count() or 4) // 2)


def detect(job, audio):
    from faster_whisper import WhisperModel
    say(5, "Finding out the language")
    model = WhisperModel("tiny", device="cpu", compute_type="int8", cpu_threads=threads(), download_root=job["models"])
    language, probability = model.detect_language(audio[: RATE * 120], vad_filter=True, language_detection_segments=4)[:2]
    return {"language": language, "probability": float(probability)}


def align(job, audio, segments, language, first, last):
    import whisperx
    download = job.get("timing", {}).get(language)
    if download:
        say(-1, "Downloading the word timing model for %s, only this once" % download)
    else:
        say(first, "Getting ready to time the words")
    try:
        model, meta = whisperx.load_align_model(language_code=language, device="cpu", model_dir=job["models"])
    except ValueError:
        # WhisperX has no timing model for this language. The caller spreads the words over the line instead.
        return segments, False
    say(first + 5, "Matching every word to the voice")
    start = first + 5

    def progress(value, *_):
        say(int(start + (last - start) * min(100.0, float(value)) / 100.0), "Matching every word to the voice")

    def match(text, start, end):
        found = whisperx.align([{"text": text, "start": start, "end": end}], model, meta, audio, "cpu", return_char_alignments=False)
        return [w for part in found["segments"] for w in part.get("words", [])]

    done = []
    seconds = len(audio) / RATE
    for group in groups(segments):
        # Lines often start or stop a moment too late or too early. Without some room around them, the first word can't be found.
        start = max(0.0, segments[group[0]]["start"] - BEFORE)
        end = min(seconds, max(segments[i]["end"] for i in group) + AFTER)
        parts = None
        try:
            # Lines that follow each other are matched together, so a word that is said twice can't end up in the wrong line.
            parts = split_words(match(" ".join(segments[i]["text"] for i in group), start, end), [segments[i]["text"] for i in group])
        except Exception as ex:
            print("lines %d-%d: %s" % (group[0] + 1, group[-1] + 1, ex), file=sys.stderr)
        for n, i in enumerate(group):
            seg = segments[i]
            words = parts[n] if parts else []
            if not parts and len(group) > 1:
                try:  # one odd line must not lose the rest
                    words = match(seg["text"], seg["start"], min(seconds, seg["end"]))
                except Exception as ex:
                    print("line %d: %s" % (i + 1, ex), file=sys.stderr)
            item = {"start": seg["start"], "end": seg["end"], "text": seg["text"], "words": []}
            for w in words:
                entry = {"word": w["word"]}
                if "start" in w and "end" in w:
                    entry["start"] = float(w["start"])
                    entry["end"] = float(w["end"])
                    entry["score"] = float(w.get("score", 0))
                item["words"].append(entry)
            done.append(item)
        progress(100.0 * (group[-1] + 1) / len(segments))
    return done, True


def groups(segments):
    """Numbers of the lines that are matched together: close to each other, not on top of each other, and not too long."""
    result = []
    for i, seg in enumerate(segments):
        if result:
            last = segments[result[-1][-1]]
            overlap = last["end"] - seg["start"]
            shorter = min(last["end"] - last["start"], seg["end"] - seg["start"])
            if -1.5 < overlap < shorter * 0.6 and seg["end"] - segments[result[-1][0]]["start"] < 25:
                result[-1].append(i)
                continue
        result.append([i])
    return result


def split_words(words, texts):
    """Deals the words of a group back to its lines by counting letters. Returns None if they don't add up."""
    def letters(text):
        return sum(1 for c in text if not c.isspace())
    result, at = [], 0
    for text in texts:
        need, own = letters(text), []
        while need > 0 and at < len(words):
            own.append(words[at])
            need -= letters(words[at]["word"])
            at += 1
        if need != 0:
            return None
        result.append(own)
    return result if all(letters(w["word"]) == 0 for w in words[at:]) else None


def fingerprints(job, audio, spans, report):
    """One voice fingerprint per time span: vectors that are close together when the same person talks."""
    import numpy as np
    import onnxruntime as ort
    import torch
    from torchaudio.compliance.kaldi import fbank
    options = ort.SessionOptions()
    options.intra_op_num_threads = threads()
    session = ort.InferenceSession(job["voices"], options, providers=["CPUExecutionProvider"])
    entry = session.get_inputs()[0].name
    out = np.zeros((len(spans), 256), np.float32)
    # Spans of about the same length go through the model together, which is a lot faster.
    order = sorted(range(len(spans)), key=lambda i: spans[i][1] - spans[i][0])
    at = 0
    while at < len(order):
        frames = int(round((spans[order[at]][1] - spans[order[at]][0]) * 100))
        group = [i for i in order[at: at + 32] if int(round((spans[i][1] - spans[i][0]) * 100)) <= frames + 8]
        batch = []
        for i in group:
            first = int(spans[i][0] * RATE)
            sound = audio[first: first + frames * 160 + 240]
            if len(sound) < frames * 160 + 240:
                sound = np.pad(sound, (0, frames * 160 + 240 - len(sound)))
            f = fbank(torch.from_numpy(sound.copy())[None] * 32768, num_mel_bins=80, frame_length=25, frame_shift=10,
                      sample_frequency=RATE, window_type="hamming", dither=0.0)
            batch.append((f - f.mean(0, keepdim=True)).numpy())
        found = session.run(None, {entry: np.stack(batch)})[0]
        out[group] = found / (np.linalg.norm(found, axis=1, keepdims=True) + 1e-9)
        at += len(group)
        report(at / len(order))
    return out


def grow(start, end, least, length):
    """Makes a short span long enough to recognize a voice in."""
    if end - start < least:
        middle = (start + end) / 2
        start, end = middle - least / 2, middle + least / 2
    start = max(0.0, min(start, length - least))
    return start, min(length, max(end, start + least))


def pack(vector):
    """A fingerprint as a short text."""
    import base64
    import numpy as np
    return base64.b64encode(np.clip(np.round(vector / (np.abs(vector).max() + 1e-9) * 127), -127, 127).astype(np.int8).tobytes()).decode()


def unpack(text):
    import base64
    import numpy as np
    v = np.frombuffer(base64.b64decode(text), np.int8).astype(np.float32)
    return v / (np.linalg.norm(v) + 1e-9)


def recognize(centers, known):
    """The number of the known person for every group of fingerprints, or -1."""
    import numpy as np
    names = [-1] * len(centers)
    if not known:
        return names
    near = np.array([[max(float(c @ v) for v in k) for k in known] for c in centers])
    for i, row in enumerate(near):
        best = int(row.argmax())
        second = max([row[j] for j in range(len(row)) if j != best] or [-1.0])
        if row[best] >= KNOWN and row[best] - second >= KNOWN_LEAD:
            names[i] = best
    return names


def center(vectors, weights):
    import numpy as np
    c = (vectors * weights[:, None]).sum(0)
    return c / (np.linalg.norm(c) + 1e-9)


def find_people(vectors, seconds, people):
    """Groups the fingerprints. Returns the average fingerprint of every person."""
    import numpy as np
    from scipy.cluster.hierarchy import fcluster, linkage
    use = np.where(seconds >= 1.0)[0]
    if len(use) < max(6, people * 2):
        use = np.argsort(-seconds)[: max(6, people * 3)]
    v, s = vectors[use], seconds[use]
    if len(use) == 1 or people == 1:
        return center(v, s)[None]
    tree = linkage(v, "average", metric="cosine")
    # Somebody who only says a word or two is more likely a cough, a laugh or two people at once than one more person.
    least = max(LEAST, 0.01 * s.sum())
    best = None
    for cut in [CUT] if people == 0 else [CUT, 0.6, 0.54, 0.48, 0.42, 0.36, 0.3]:
        label = fcluster(tree, cut, "distance")
        sizes = {k: s[label == k].sum() for k in set(label)}
        big = [k for k in sizes if sizes[k] >= least] or [max(sizes, key=sizes.get)]
        best = [(center(v[label == k], s[label == k]), sizes[k]) for k in big]
        if len(best) >= people:
            break
    while len(best) > 1:
        close, a, b = max((float(best[a][0] @ best[b][0]), a, b) for a in range(len(best)) for b in range(a))
        # When the number of people is known, there is a better reason to believe that two groups are one person.
        if len(best) != people and close >= (MAYBE_SAME if people and len(best) > people else SAME_PERSON):
            # Two groups can still be the same person, once normal and once shouting.
            joined = center(np.stack([best[a][0], best[b][0]]), np.array([best[a][1], best[b][1]]))
            best = [x for i, x in enumerate(best) if i not in (a, b)] + [(joined, best[a][1] + best[b][1])]
        elif len(best) > (people or MOST_PEOPLE):
            # Too many different people: whoever talks least goes, and those lines count for the closest other voice.
            best.pop(min(range(len(best)), key=lambda i: best[i][1]))
        else:
            break
    centers = np.stack([c for c, _ in best])
    for _ in range(6):
        near = (vectors @ centers.T).argmax(1)
        for k in range(len(centers)):
            mine = near == k
            if mine.any():
                centers[k] = center(vectors[mine], seconds[mine])
    return centers


def who(job, audio):
    import numpy as np
    length = len(audio) / RATE
    segments = job["segments"]
    say(5, "Listening to the voices")
    # Pieces between pauses and sentence ends, which mostly belong to one person.
    pieces, words = [], []
    for n, seg in enumerate(segments):
        own = seg.get("words") or [{"start": seg["start"], "end": seg["end"], "text": seg.get("text", "")}]
        for i, w in enumerate(own):
            gap = w["start"] - own[i - 1]["end"] if i else 9.0
            stop = i > 0 and own[i - 1]["text"].rstrip("\"')").endswith((".", "?", "!", "\u3002", "\uff1f", "\uff01"))
            if i == 0 or gap > 0.35 or stop or w["end"] - pieces[-1][0] > 4.0:
                pieces.append([w["start"], w["end"]])
            pieces[-1][1] = max(pieces[-1][1], w["end"])
            words.append({"seg": n, "piece": len(pieces) - 1, "start": w["start"], "end": w["end"], "gap": gap, "stop": stop or i == 0})
    if not words:
        return {"people": 0, "segments": []}
    spans = [grow(a, b, 0.8, length) for a, b in pieces]
    seconds = np.array([max(0.05, b - a) for a, b in pieces])
    vectors = fingerprints(job, audio, spans, lambda f: say(int(5 + 45 * f), "Listening to the voices"))
    centers = find_people(vectors, seconds, int(job.get("people") or 0))
    whole = vectors @ centers.T

    # A line can hold the end of one person and the start of the next, so every word is checked with the sound around it.
    around = []
    for i, w in enumerate(words):
        a, b = pieces[w["piece"]]
        middle = (w["start"] + w["end"]) / 2
        around.append(grow(max(a, middle - WINDOW / 2), min(b, middle + WINDOW / 2), 0.8, length))
    near = fingerprints(job, audio, around, lambda f: say(int(50 + 48 * f), "Finding out who says what")) @ centers.T
    score = np.stack([WORD * near[i] + (1 - WORD) * whole[w["piece"]] for i, w in enumerate(words)])
    # The best path: changing to another person costs something, and less so at a pause or after a sentence.
    count = len(centers)
    total, back = score[0].copy(), []
    for i in range(1, len(words)):
        w = words[i]
        cost = CHANGE_PAUSE if w["gap"] > 0.35 or w["seg"] != words[i - 1]["seg"] and w["start"] - words[i - 1]["end"] > 0.35 else CHANGE_STOP if w["stop"] or w["gap"] > 0.15 else CHANGE
        best = int(total.argmax())
        stay = total >= total[best] - cost
        back.append(np.where(stay, np.arange(count), best))
        total = np.where(stay, total, total[best] - cost) + score[i]
    path = [int(total.argmax())]
    for b in reversed(back):
        path.append(int(b[path[-1]]))
    path.reverse()

    out = [{"who": -1, "words": []} for _ in segments]
    talk = np.zeros(count)
    for w, p in zip(words, path):
        out[w["seg"]]["words"].append(p)
        talk[p] += w["end"] - w["start"]
    # Two groups with the voice of the same known person are one person, for example once normal and once shouting.
    known = job.get("known") or []
    names = recognize(centers, [[unpack(v) for v in k["voices"]] for k in known])
    same = {}
    for k in np.argsort(-talk):
        same[int(k)] = next((o for o in same if names[k] >= 0 and names[o] == names[k] and same[o] == o), int(k))
    for k, o in same.items():
        if k != o:
            talk[o] += talk[k]
            talk[k] = 0
    # Person 0 talks the most.
    order = {int(old): new for new, old in enumerate(np.argsort(-talk))}
    for seg in out:
        seg["words"] = [order[same[p]] for p in seg["words"]]
        if seg["words"]:
            seg["who"] = max(set(seg["words"]), key=seg["words"].count)
    persons = []
    for k in np.argsort(-talk):
        if talk[k] <= 0:
            continue
        mine = [i for i in range(len(pieces)) if same[int(whole[i].argmax())] == k]
        # Long pieces that sound the most like this person, to play them.
        best = sorted((i for i in mine if seconds[i] >= 1.0), key=lambda i: -(float(whole[i].max()) + min(3.0, seconds[i]) * 0.05))[:3] or mine[:1]
        persons.append({"name": known[names[k]]["name"] if names[k] >= 0 else None, "voice": pack(centers[k]), "seconds": float(talk[k]),
                        "best": [[float(pieces[i][0]), float(pieces[i][1])] for i in best]})
    return {"people": len(persons), "segments": out, "persons": persons}


def with_songs(model, audio, segments, language):
    """The part that looks for speech doesn't count singing as speech. So long parts without words are heard again without it."""
    import numpy as np
    holes, last, seconds = [], 0.0, len(audio) / RATE
    for start, end in [(s["start"], s["end"]) for s in segments] + [(seconds, seconds)]:
        if start - last >= 20:
            part = audio[int(last * RATE): int(start * RATE)]
            level = np.sqrt((part[: len(part) // RATE * RATE].reshape(-1, RATE) ** 2).mean(1))
            if (level > 0.0055).sum() >= max(5, 0.2 * len(level)):
                holes.append((last, start))
        last = max(last, end)
    found = list(segments)
    for start, end in holes:
        say(-1, "Listening again where there is music")
        more, _ = model.transcribe(audio[int(start * RATE): int(end * RATE)], language=language, beam_size=5, vad_filter=False, condition_on_previous_text=False)
        for s in more:
            if s.text.strip() and s.end - s.start >= 0.1:
                found.append({"start": start + s.start, "end": min(end, start + s.end), "text": s.text})
    return sorted(found, key=lambda s: s["start"])


def transcribe(job, audio):
    import whisperx
    here = os.path.isdir(os.path.join(job["models"], "models--Systran--faster-whisper-" + job["model"]))
    say(3 if here else -1, "Loading the speech model" if here else "Downloading the speech model, only this once")
    model = whisperx.load_model(job["model"], "cpu", compute_type="int8", language=job.get("language") or None,
                                threads=threads(), download_root=job["models"], vad_method=job.get("vad", "pyannote"),
                                asr_options={"initial_prompt": job["hint"]} if job.get("hint") else None)
    say(15, "Listening to the speech")
    seconds = len(audio) / RATE

    def progress(value, *_):
        say(int(15 + 45 * min(100.0, float(value)) / 100.0), "Listening to the speech")

    result = model.transcribe(audio, batch_size=4, progress_callback=progress)
    result["segments"] = with_songs(model.model, audio, result["segments"], result["language"])
    del model
    segments = [{"start": max(0.0, float(s["start"])), "end": min(seconds, float(s["end"])), "text": s["text"].strip()}
                for s in result["segments"] if s["text"].strip()]
    return segments, result["language"]


def hear(job, audio):
    """What another Whisper hears, to compare it with the first one. Uses faster-whisper (https://github.com/SYSTRAN/faster-whisper)."""
    from faster_whisper import WhisperModel
    say(2, "Getting the large-v3 whisper ready")
    model = WhisperModel(job["folder"], device="cpu", compute_type="int8", cpu_threads=threads(), local_files_only=True)
    seconds, out = max(0.1, len(audio) / RATE), []
    # Many pieces at once would be faster, but under loud music that gave twice as many wrong words.
    found, _ = model.transcribe(audio, language=job["language"], beam_size=5, vad_filter=True, condition_on_previous_text=False)
    for s in found:
        say(int(5 + 94 * min(1.0, s.end / seconds)), "large-v3 checks the words")
        if s.text.strip():
            out.append({"start": s.start, "end": s.end, "text": s.text.strip()})
    return {"segments": out}


def translate(job):
    """Every text is one sentence. Uses CTranslate2, which came along with WhisperX."""
    import ctranslate2
    from tokenizers import Tokenizer
    say(2, "Opening the translator")
    pieces = Tokenizer.from_file(os.path.join(job["folder"], "tokenizer.json"))
    ids = pieces.get_vocab()
    many = job.get("all")
    for code in many or [job["to"]]:
        if "<2%s>" % code not in ids:
            raise ValueError("The translator doesn't know the language " + code + ".")
    model = ctranslate2.Translator(job["folder"], device="cpu", compute_type="int8", intra_threads=threads())
    if not many:
        return {"texts": translate_to(job["to"], job["texts"], model, pieces, ids, 8, 99, "")}
    for n, code in enumerate(many):
        texts = translate_to(code, job["texts"], model, pieces, ids, 4 + 95 * n / len(many), 4 + 95 * (n + 1) / len(many), "Language %d of %d. " % (n + 1, len(many)))
        with open(job["out"] + "." + code, "w", encoding="utf-8") as f:
            json.dump({"texts": texts}, f, ensure_ascii=False)
        print("@@= " + code, flush=True)
    return {"texts": []}


def translate_to(code, wanted, model, pieces, ids, first, last, where):
    """The texts in one language."""
    to = "<2%s>" % code

    def run(group, **more):
        found = model.translate_batch([cut[t] for t in group], beam_size=4, max_batch_size=32,
                                      max_decoding_length=max(32, 3 * max(len(cut[t]) for t in group)), **more)
        return [f.hypotheses[0] for f in found]

    texts = list(dict.fromkeys(wanted))
    cut = {t: pieces.encode(to + " " + t).tokens for t in texts}
    total = sum(len(c) for c in cut.values())
    # Sentences of about the same length go through together, which is a lot faster. The long ones come first.
    order = sorted(texts, key=lambda t: -len(cut[t]))
    done, read = {}, 0
    say(first, where + "Translating")
    for at in range(0, len(order), 16):
        group = order[at: at + 16]
        for text, found in zip(group, run(group)):
            if len(found) > 2 * len(cut[text]) + 12:
                # Sometimes it starts to repeat itself. Then it isn't allowed to use the same words again.
                found = run([text], no_repeat_ngram_size=3, repetition_penalty=1.2)[0]
            done[text] = pieces.decode([ids[p] for p in found]).strip()
        read += sum(len(cut[t]) for t in group)
        say(int(first + (last - first) * read / total), where + "Translated %d of %d sentences" % (len(done), len(order)))
    return [done[t] for t in wanted]


MUSIC_RATE = 44100


def load_stereo(path):
    import wave
    import numpy as np
    with wave.open(path, "rb") as w:
        if w.getframerate() != MUSIC_RATE or w.getnchannels() != 2 or w.getsampwidth() != 2:
            raise ValueError("The sound must be 44.1 kHz, stereo, 16-bit.")
        return np.frombuffer(w.readframes(w.getnframes()), np.int16).reshape(-1, 2).T.astype(np.float32) / 32768.0


LEFT, MORE = 0.1, 0.3  # how much of the music stays, in the normal file and in the one for a second opinion


def voice(job):
    """
    Turns the music down, so the voices can be heard. Uses Hybrid Demucs (https://github.com/facebookresearch/demucs, MIT).
    A tenth of the music stays: without any, the voices have small holes and scratches in them, and Whisper makes more mistakes.
    Measured with a story of 379 words under loud music: 35% wrong words before, 16% with only the voice, 13% like this.
    """
    import wave
    import numpy as np
    import torch
    import torchaudio
    from torchaudio.models import hdemucs_high
    say(1, "Getting ready to turn the music down")
    torch.set_num_threads(threads())
    net = hdemucs_high(sources=["drums", "bass", "other", "vocals"])
    net.load_state_dict(torch.load(job["separator"], map_location="cpu", weights_only=True))
    net.eval()
    sound = torch.from_numpy(load_stereo(job["audio"]))
    count, size, over = sound.shape[1], 10 * MUSIC_RATE, MUSIC_RATE
    ramp = torch.linspace(0, 1, over + 2)[1:-1]
    down = torchaudio.transforms.Resample(MUSIC_RATE, RATE)
    result, second, at = torch.zeros(count), torch.zeros(count), 0
    with torch.inference_mode():
        # Pieces of ten seconds that go over into each other for one second.
        while at < count:
            part = sound[:, at: at + size]
            have = part.shape[1]
            if have < size:
                part = torch.nn.functional.pad(part, (0, size - have))
            # Quiet and loud videos should look the same to the model.
            level = part.std()
            if level > 1e-4:
                got = (net((part / level)[None])[0, 3] * level).mean(0)[:have]
                fade = torch.ones(have)
                if at > 0:
                    n = min(over, have)
                    fade[:n] *= ramp[:n]
                if at + size < count:
                    fade[-over:] *= ramp.flip(0)
                everything = part.mean(0)[:have]
                result[at: at + have] += fade * (got * (1 - LEFT) + everything * LEFT)
                second[at: at + have] += fade * (got * (1 - MORE) + everything * MORE)
            say(int(2 + 96 * min(1.0, (at + size) / count)), "Turning the music down")
            if at + size >= count:
                break
            at += size - over
    for path, sum_of in ((job["voice"], result), (job.get("second"), second)):
        if path:
            with wave.open(path, "wb") as w:
                w.setnchannels(1)
                w.setsampwidth(2)
                w.setframerate(RATE)
                w.writeframes((np.clip(down(sum_of).numpy(), -1, 1) * 32767).astype(np.int16).tobytes())
    whole = float((sound.mean(0) ** 2).mean()) ** 0.5
    return {"voice": float((result ** 2).mean()) ** 0.5, "all": whole}


PIECE, HOP = 2.0, 0.5  # seconds of sound that are judged together, and from one to the next
SONG = 0.2  # from here on a line is sung, see find_songs


def sound_scores(job, audio, report):
    """How sure the model is of every kind of sound, twice a second. Uses CED (https://github.com/RicherMans/CED)."""
    import numpy as np
    import onnxruntime as ort
    import torch
    import torchaudio
    options = ort.SessionOptions()
    options.intra_op_num_threads = threads()
    net = ort.InferenceSession(job["sounds"], options, providers=["CPUExecutionProvider"])
    entry = net.get_inputs()[0].name
    mel = torchaudio.transforms.MelSpectrogram(RATE, n_fft=512, win_length=512, hop_length=160, f_min=0, f_max=8000, n_mels=64, center=True)
    decibel = torchaudio.transforms.AmplitudeToDB(top_db=120)
    size, step = int(PIECE * RATE), int(HOP * RATE)
    # Silence around it, so that the first and last moments are heard too.
    room = np.concatenate([np.zeros(size - step, np.float32), audio, np.zeros(size, np.float32)])
    count = max(1, (len(audio) + size - step) // step)
    out = np.zeros((count, 527), np.float32)
    for at in range(0, count, 32):
        part = [room[i * step: i * step + size] for i in range(at, min(count, at + 32))]
        loud = [k for k, p in enumerate(part) if np.abs(p).max() > 0.004]
        if loud:
            batch = torch.from_numpy(np.stack([part[k] for k in loud]))
            out[[at + k for k in loud]] = net.run(None, {entry: decibel(mel(batch)).numpy()})[0]
        report(min(1.0, (at + 32) / count))
    # Piece number i starts at this time.
    return out, [i * HOP - (PIECE - HOP) for i in range(count)]


def onset(audio, start, end):
    """The first moment between two times where it suddenly gets loud."""
    import numpy as np
    a, b, n = int(max(0.0, start) * RATE), int(max(0.0, end) * RATE), RATE // 50
    x = audio[max(0, a - 2 * n): b]
    if len(x) < 4 * n:
        return max(0.0, start)
    level = np.log10(np.sqrt((x[: len(x) // n * n].reshape(-1, n) ** 2).mean(1)) + 1e-4)
    rise = level[2:] - np.minimum(level[:-2], level[1:-1])
    first = int((rise >= 0.6 * rise.max()).argmax())
    return max(0.0, (max(0, a - 2 * n) + (first + 2) * n) / RATE)


# AudioSet classes: singing, choir, chant, men, women, children and machines that sing, and rapping. Then shouts, yells and screams.
SINGING, SHOUTING, TALKING, MUSIC = [27, 28, 30, 32, 33, 34, 35, 36], [8, 9, 10, 11, 12, 13, 14], [0, 1, 2, 3, 4, 5], 137


def find_songs(scores, times, segments):
    """
    True for every segment that is sung. The scores have to come from the sound with the music turned down: there, songs sound more like
    singing and music and less like talking. One line says little, so its neighbours count too, and a song has to last a while.
    """
    import numpy as np
    sing = 1 - np.prod(1 - scores[:, SINGING], axis=1)
    song = 2 * sing + scores[:, MUSIC] - 0.7 * scores[:, TALKING].max(1)
    middle = np.array(times) + PIECE / 2
    own = []
    for s in segments:
        near = np.where((middle > s["start"] - 0.6) & (middle < s["end"] + 0.6))[0]
        own.append(float(song[near].mean()) if len(near) else 0.0)
    marks = []
    for s in segments:
        c = (s["start"] + s["end"]) / 2
        # Everything within ten seconds, by how long it is.
        near = [(o, x["end"] - x["start"]) for o, x in zip(own, segments) if abs((x["start"] + x["end"]) / 2 - c) < 10]
        marks.append(sum(o * w for o, w in near) / max(0.1, sum(w for _, w in near)))
    sung = [m >= SONG for m in marks]
    # A spoken or rapped part between two parts of a song belongs to it.
    def runs(value):
        out, i = [], 0
        while i < len(sung):
            j = i
            while j + 1 < len(sung) and sung[j + 1] == sung[i] and segments[j + 1]["start"] - segments[j]["end"] < 25:
                j += 1
            if sung[i] == value:
                out.append((i, j))
            i = j + 1
        return out
    for i, j in runs(False):
        if i > 0 and j + 1 < len(sung) and sung[i - 1] and sung[j + 1] and segments[j]["end"] - segments[i]["start"] < 40 and segments[i]["start"] - segments[i - 1]["end"] < 15:
            sung[i: j + 1] = [True] * (j - i + 1)
    for i, j in runs(True):
        if segments[j]["end"] - segments[i]["start"] < 14 or j - i < 2:
            sung[i: j + 1] = [False] * (j - i + 1)
    # A music video is one song from the start to the end.
    length = sum(s["end"] - s["start"] for s in segments)
    if length > 0 and sum(s["end"] - s["start"] for s, x in zip(segments, sung) if x) > 0.6 * length:
        sung = [True] * len(sung)
    return sung

def find_shouts(scores, times, audio, segments, sung):
    """How sure it is that every segment is shouted: from the kind of sound, and from how loud it is for this video."""
    import numpy as np
    shout = 1 - np.prod(1 - scores[:, SHOUTING], axis=1)
    level = []
    for s in segments:
        x = audio[int(s["start"] * RATE): max(int(s["start"] * RATE) + 1600, int(s["end"] * RATE))]
        level.append(20 * np.log10(np.sqrt((x ** 2).mean()) + 1e-5) if len(x) else -100.0)
    # Loud compared to what people say a minute before and after. Songs are loud too, but that says nothing about talking.
    talk = [(s["start"], l) for s, l, x in zip(segments, level, sung) if l > -60 and not x]
    everywhere = np.median([l for _, l in talk] or [-30.0])
    def normal(at):
        near = [l for t, l in talk if abs(t - at) < 75]
        return np.median(near) if len(near) >= 5 else everywhere
    out = []
    for s, l in zip(segments, level):
        middle = [i for i, t in enumerate(times) if t + PIECE > s["start"] + 0.2 and t < s["end"] - 0.2 and t + PIECE / 2 > s["start"] - 0.5 and t + PIECE / 2 < s["end"] + 0.5]
        kind = float(np.mean(sorted(shout[middle])[-3:])) if middle else 0.0
        out.append(float(np.clip(kind + 0.03 * np.clip(l - normal(s["start"]), -8, 8), 0, 1)))
    return out


WHISPER, QUIET = (0.2, -5.0, -3.0), (-9.0, -6.0)  # see find_whispers
HELD = 0.65  # seconds. In normal talking no sound was held for longer than 0.43


def frames(audio):
    """Every hundredth of a second: how loud it is in decibels, and how much of a tone there is, from 0 to 1."""
    import numpy as np
    size, hop = 640, 160
    count = max(0, (len(audio) - size) // hop + 1)
    level, tone = np.zeros(count), np.zeros(count)
    for a in range(0, count, 4000):
        i = np.arange(a, min(count, a + 4000))
        part = audio[i[:, None] * hop + np.arange(size)[None]]
        part = part - part.mean(1, keepdims=True)
        same = np.fft.irfft(np.abs(np.fft.rfft(part, 1280)) ** 2)[:, :size]
        level[i] = (part ** 2).mean(1)
        tone[i] = same[:, 40:230].max(1) / (same[:, 0] + 1e-9)
    return 10 * np.log10(level + 1e-10), tone


def find_whispers(level, tone, whole, segments, sung):
    """
    True for every segment that is whispered, or said very quietly. A whisper has no tone. Only the moments with words in them count, and they
    have to be quiet for the minute around them, in the sound with the music too: otherwise the voice was only turned down with the music.
    """
    import numpy as np
    found = []
    for s in segments:
        words = [w for w in s.get("words", []) if w["score"] >= 0]
        at = np.concatenate([np.arange(int(w["start"] * 100), max(int(w["start"] * 100) + 3, int(w["end"] * 100))) for w in words] or [np.zeros(0, int)])
        at = at[at < min(len(level), len(whole))]
        if len(at) < 8:
            found.append(None)
            continue
        half = max(3, len(at) // 2)
        top = at[level[at] >= np.percentile(level[at], 60)]
        found.append((float(np.sort(level[at])[-half:].mean()), float(np.sort(whole[at])[-half:].mean()), float((tone[top] > 0.45).mean()),
                      float(np.mean([w["score"] for w in words])), len(at) / 100.0))
    out = []
    for k, f in enumerate(found):
        near = [g for g, s, x in zip(found, segments, sung) if g and not x and abs(s["start"] - segments[k]["start"]) < 75]
        if not f or sung[k] or f[3] < 0.5 or f[4] < 0.4 or len(near) < 4:
            out.append(False)
            continue
        own, everything = f[0] - np.median([g[0] for g in near]), f[1] - np.median([g[1] for g in near])
        out.append(bool((f[2] < WHISPER[0] and own <= WHISPER[1] and everything <= WHISPER[2]) or (own <= QUIET[0] and everything <= QUIET[1])))
    return out


def find_held(audio, level, tone, segments, sung):
    """For every segment: the words in which one sound is held for long, like "nooo", as [number of the word, seconds]."""
    import numpy as np
    import torch
    import torchaudio
    mel = torchaudio.transforms.MelSpectrogram(RATE, n_fft=512, win_length=400, hop_length=160, f_min=80, f_max=5000, n_mels=32, center=False)
    out, every = [[] for _ in segments], [(k, i, w) for k, s in enumerate(segments) for i, w in enumerate(s.get("words", []))]
    for q, (k, i, w) in enumerate(every):
        after = every[q + 1][2]["start"] if q + 1 < len(every) else len(audio) / RATE
        a, b = int(w["start"] * 100), min(int(min(after, w["end"] + 1.5) * 100), len(level) - 1)
        if sung[k] or w["score"] < 0.5 or b - a < HELD * 100:
            continue
        shape = torch.log(mel(torch.from_numpy(audio[a * 160: b * 160 + 512].copy())) + 1e-6).numpy().T
        shape = shape - shape.mean(1, keepdims=True)
        shape /= np.linalg.norm(shape, axis=1, keepdims=True) + 1e-6
        b = min(b, a + len(shape) - 1)
        loud, best, x = np.percentile(level[a:b], 90) - 14, 0, a
        while x < b and x <= int(w["end"] * 100) + 25:
            if tone[x] < 0.5 or level[x] < loud:
                x += 1
                continue
            # It goes on for as long as it sounds about the same. A short scratch in the voice is fine.
            y, bad, mean = x, 0, shape[x - a].copy()
            while y + 1 < b and bad < 5:
                y += 1
                if tone[y] < 0.4 or level[y] < loud or float(shape[y - a] @ mean) / (float(np.linalg.norm(mean)) + 1e-6) < 0.8:
                    bad += 1
                else:
                    bad = 0
                    mean = 0.95 * mean + 0.05 * shape[y - a]
            y -= bad
            best = max(best, y - x)
            x = max(x, y) + 1
        if best >= HELD * 100:
            out[k].append([i, best / 100.0])
    return out


def sounds(job, audio):
    import numpy as np
    say(4, "Listening for sounds")
    scores, times = sound_scores(job, audio, lambda f: say(int(4 + (45 if job.get("voice") else 94) * f), "Listening for sounds"))
    lasting, found = set(job.get("long", [])), []
    for word, kinds in job["words"].items():
        # Related kinds share the evidence, like a giggle and a chuckle.
        own = 1 - np.prod(1 - scores[:, kinds], axis=1)
        least = job["least"] * job.get("harder", {}).get(word, 1.0)
        i = 0
        while i < len(own):
            if own[i] < least:
                i += 1
                continue
            j = i
            # A short dip doesn't end a sound.
            while j + 1 < len(own) and (own[j + 1] >= least * 0.6 or (j + 2 < len(own) and own[j + 2] >= least)):
                j += 1
            top = float(own[i: j + 1].max())
            # A sound is noticed when it comes in at the end of a piece, and is gone when it left at the front.
            first, last = times[i] + PIECE - HOP, times[j] + HOP
            if first > last:
                first = last = (first + last) / 2
            start = onset(audio, first - 0.9, first + 0.7) if word not in lasting else max(0.0, first)
            enough = j - i + 1 >= (8 if word in lasting else 1)
            if enough:
                found.append({"word": word, "start": start, "end": max(start + 0.3, last), "score": top})
            i = j + 1
    # One sound can look like several. The surest one stays, and the same sound isn't written again right away.
    found.sort(key=lambda f: -f["score"])
    kept = []
    for f in found:
        near = [k for k in kept if (k["word"] in lasting) == (f["word"] in lasting) and abs(k["start"] - f["start"]) < 1.6]
        again = [k for k in kept if k["word"] == f["word"] and f["start"] < k["end"] + 4 and f["end"] > k["start"] - 4]
        if not near and not again:
            kept.append(f)
    kept.sort(key=lambda f: f["start"])
    if "segments" not in job:
        return {"found": kept}
    whole = audio
    if job.get("voice"):
        audio = load_wav(job["voice"])
        scores, times = sound_scores(job, audio, lambda f: say(int(50 + 48 * f), "Listening for songs and shouting"))
    sung = find_songs(scores, times, job["segments"])
    level, tone = frames(audio)
    return {"found": kept, "songs": sung, "shouts": find_shouts(scores, times, audio, job["segments"], sung),
            "whispers": find_whispers(level, tone, level if whole is audio else frames(whole)[0], job["segments"], sung),
            "held": find_held(audio, level, tone, job["segments"], sung)}


def main():
    mode = sys.argv[1]
    if mode == "check":
        import whisperx  # noqa: F401
        from importlib.metadata import version
        print("whisperx " + version("whisperx"))
        return
    if mode == "audio":
        extract(sys.argv[2], sys.argv[3], track=int(sys.argv[4]) if len(sys.argv) > 4 else 0)
        return
    if mode == "pictures":
        pictures(sys.argv[2], float(sys.argv[3]), float(sys.argv[4]), int(sys.argv[5]), int(sys.argv[6]), int(sys.argv[7]))
        return
    if mode == "tracks":
        tracks(sys.argv[2])
        return
    if mode == "stereo":
        extract(sys.argv[2], sys.argv[3], MUSIC_RATE, 2, int(sys.argv[4]) if len(sys.argv) > 4 else 0)
        return
    if mode == "sound48":
        extract(sys.argv[2], sys.argv[3], 48000, 2, int(sys.argv[4]) if len(sys.argv) > 4 else 0)
        return
    if mode == "join":
        join(sys.argv[2], sys.argv[3], sys.argv[4])
        return
    if mode == "playable":
        playable(sys.argv[2], sys.argv[3])
        return
    with open(sys.argv[2], encoding="utf-8-sig") as f:
        job = json.load(f)
    audio = None
    if mode not in ("translate", "voice"):
        os.makedirs(job["models"], exist_ok=True)
        say(1, "Starting WhisperX")
        audio = load_wav(job["audio"])
    if mode == "translate":
        out = translate(job)
    elif mode == "voice":
        out = voice(job)
    elif mode == "detect":
        out = detect(job, audio)
    elif mode == "who":
        out = who(job, audio)
    elif mode == "hear":
        out = hear(job, audio)
    elif mode == "sounds":
        out = sounds(job, audio)
    elif mode == "align":
        lines, timed = align(job, audio, job["segments"], job["language"], 5, 99)
        out = {"language": job["language"], "timed": timed, "segments": lines}
    elif mode == "transcribe":
        segments, language = transcribe(job, audio)
        timed = False
        if segments:
            segments, timed = align(job, audio, segments, language, 60, 99)
        out = {"language": language, "timed": timed, "segments": segments}
    else:
        raise ValueError("Unknown command: " + mode)
    with open(job["out"], "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False)


if __name__ == "__main__":
    try:
        main()
    except Exception as ex:
        traceback.print_exc()
        print("@@! " + (str(ex).strip().splitlines() or [type(ex).__name__])[0], flush=True)
        sys.exit(1)
