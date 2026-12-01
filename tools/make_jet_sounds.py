"""
Candidate sounds for the jet engines, laid out for the owner's sound player to rate.

    "C:\\Program Files\\Python311\\python.exe" tools/make_jet_sounds.py [--no-fetch]
    sound\\SoundPlayer_jets.bat

Owner, 2026-11-25: "can use the PHD sound player to make some audio tracks for the jets. we just need a
couple different jet turbine sounds, afterburner and flame out sounds."

The sound player (%USERPROFILE%\\Documents\\1d_personal_projects\\PHD_SoundPlayer\\sound_player.py) works on
<root>\\Sounds\\_sources and keeps its ratings in <root>\\PHD\\Saved\\Ratings\\sound_player.jsonl, where <root>
is the PHD_ROOT environment variable. This mod gets a root of its own, sound\\ in this repository, so its
candidates and ratings stay out of the other project's. sound\\SoundPlayer_jets.bat starts the player on it.

What it makes, in sound\\Sounds\\_sources:

  freesound\\jets\\<group>\\FS<id>_<name>.mp3   recordings from Freesound's public search page (its 128 kbps
                                             preview), only "Creative Commons 0" and "Attribution" licences.
                                             Each has a .source.txt: creator, licence, page. A pick for the
                                             game is to be swapped for the original from that page, and an
                                             Attribution one credited.
  work\\jets_1\\<ID>_...wav                    the candidates to rate, 48 kHz:
      R_   a recording cut for its use: for a loop, the steadiest five seconds joined end to start;
           for a one-shot, the first fifteen seconds as they are
      S_   made here from nothing (noise and tones), so nobody's to credit: clean, seamless, plain

Each candidate has a .suggest.txt the player shows: what it is put forward for, where it came from, and
that nobody has listened to it. The sound IDs:

  J1  turbojet running (loop): a hard whine over a roar
  J2  turbofan running (loop): a low buzz and rush, little whine
  J3  large turbojet running (loop): deeper and heavier
  J4  electric fan running (loop): the hybrid on its motor, a clean whine and air
  J5  afterburner burning (loop): a rumble with crackle
  J6  afterburner lighting (one shot): the thump as it comes in
  J7  flame-out (one shot): the fire going out and the engine running down
  J8  start, running up (one shot)

Nothing here is in the game yet. KSA plays .ogg files named in a Sounds.xml; the picks go there next.
"""
import datetime
import html
import math
import os
import re
import subprocess
import sys
import urllib.error
import urllib.parse
import urllib.request
import wave

import numpy as np

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ROOT = os.path.join(REPO, "sound")
SOURCES = os.path.join(ROOT, "Sounds", "_sources")
RAW = os.path.join(SOURCES, "freesound", "jets")
WORK = os.path.join(SOURCES, "work", "jets_1")
RATE = 48000
LICENCES = {"Creative Commons 0": "CC0 1.0", "Attribution": "CC BY (3.0 or 4.0, see the page)"}
AGENT = {"User-Agent": "Mozilla/5.0"}
PER_QUERY = 4          # recordings kept from each search, each licence

# group: (what it is for, loop or one shot, searches)
GROUPS = {
    "turbine": ("J1 turbojet running, J2 turbofan running, J3 large turbojet running", True,
                ["jet engine steady", "jet engine idle", "turbofan engine", "turbine whine", "jet engine run up test"]),
    "electric": ("J4 electric fan running", True, ["electric ducted fan", "edf jet model"]),
    "afterburner": ("J5 afterburner burning, J6 afterburner lighting", False, ["afterburner", "jet afterburner takeoff", "fighter jet full power"]),
    "flameout": ("J7 flame-out", False, ["jet engine shutdown", "turbine spool down", "jet engine wind down"]),
    "start": ("J8 start, running up", False, ["jet engine start", "turbine startup"]),
}


# ------------------------------------------------------------------ fetching
def get(url, seconds=90.0):
    """A page or a file, given up on after `seconds` in all. (urlopen's own timeout is per read: a server that
    trickles a byte now and then held the first run of this script for eleven minutes on one file.)"""
    import time
    deadline = time.monotonic() + seconds
    data = bytearray()
    with urllib.request.urlopen(urllib.request.Request(url, headers=AGENT), timeout=15) as response:
        while True:
            chunk = response.read(65536)
            if not chunk:
                return bytes(data)
            data += chunk
            if time.monotonic() > deadline:
                raise TimeoutError("took over %.0f s" % seconds)


def page(query, licence):
    url = "https://freesound.org/search/?" + urllib.parse.urlencode({"q": query, "f": 'license:"%s"' % licence, "page": 1})
    return get(url).decode("utf-8", "replace")


# A search page also returns whatever shares a word with the search ("turbine whine" brought a wind turbine and a
# dentist's drill). A recording is kept only if its own title says it is about the right kind of thing.
ABOUT = re.compile(r"jet|turbo|turbine|afterburn|aircraft|airplane|aeroplane|plane|fighter|engine|edf|ducted|f-?1[4568]|f-?35|mig|boeing|airbus|cessna|learjet", re.I)
NOT_ABOUT = re.compile(r"wind turbine|dentist|drill|car|truck|motorcycle|boat|ship|train|vacuum|hair ?dryer|washing|music|song|synth", re.I)


def wanted(title):
    return bool(ABOUT.search(title)) and not NOT_ABOUT.search(title)


def results(text):
    found = []
    for block in re.split(r'(?=<div[^>]*class="[^"]*bw-search__result)', text):
        mp3 = re.search(r'data-mp3="([^"]+)"', block)
        link = re.search(r'/people/([^/"]+)/sounds/(\d+)/', block)
        title = re.search(r'data-title="([^"]+)"', block) or re.search(r'title="([^"]+\.(?:wav|mp3|flac|aif+|ogg))"', block, re.I)
        if mp3 and link:
            found.append((link.group(2), link.group(1), html.unescape(title.group(1)) if title else link.group(2),
                          mp3.group(1).replace("-lq.mp3", "-hq.mp3")))
    return found


def fetch():
    # recordings from an earlier run that the title test would not have kept
    for group in GROUPS:
        folder = os.path.join(RAW, group)
        if os.path.isdir(folder):
            for file in os.listdir(folder):
                if file.endswith(".mp3") and not wanted(file.split("_", 1)[-1].replace("_", " ")):
                    for junk in (file, file + ".source.txt"):
                        if os.path.exists(os.path.join(folder, junk)):
                            os.remove(os.path.join(folder, junk))
    seen, fetched = set(), 0
    for group, (_, _, queries) in GROUPS.items():
        folder = os.path.join(RAW, group)
        os.makedirs(folder, exist_ok=True)
        for query in queries:
            for licence, short in LICENCES.items():
                try:
                    found = [r for r in results(page(query, licence)) if wanted(r[2])][:PER_QUERY]
                except (urllib.error.HTTPError, urllib.error.URLError, TimeoutError, OSError) as error:
                    print("skip search %r (%s): %s" % (query, short, error), flush=True)
                    continue
                for sound_id, creator, title, mp3 in found:
                    if sound_id in seen:
                        continue
                    seen.add(sound_id)
                    safe = re.sub(r"[^A-Za-z0-9_.-]+", "_", os.path.splitext(title)[0])[:50]
                    target = os.path.join(folder, "FS%s_%s.mp3" % (sound_id, safe))
                    if os.path.exists(target):
                        continue
                    try:
                        data = get(mp3)
                    except (urllib.error.HTTPError, urllib.error.URLError, TimeoutError, OSError) as error:
                        print("skip %s: %s" % (sound_id, error), flush=True)
                        continue
                    with open(target + ".part", "wb") as f:
                        f.write(data)
                    os.replace(target + ".part", target)
                    with open(target + ".source.txt", "w", encoding="utf-8") as f:
                        f.write("Freesound sound %s, \"%s\"\ncreator: %s\nlicense: %s\npage: https://freesound.org/people/%s/sounds/%s/\n"
                                "search: %s\nfile: the site's 128kbps preview; take the original from the page for the game\nfetched %s\n"
                                % (sound_id, title, creator, short, creator, sound_id, query, datetime.date.today().isoformat()))
                    fetched += 1
                    print("%-12s %-9s %-22s %s" % (group, sound_id, creator[:22], title[:50]), flush=True)
    print("%d new recordings in %s" % (fetched, RAW))


# ------------------------------------------------------------------ audio in and out
def decode(path, seconds=None):
    """A file as float samples, 48 kHz, shape (n, 2)."""
    cmd = ["ffmpeg", "-v", "error", "-i", path, "-ac", "2", "-ar", str(RATE), "-f", "f32le"]
    if seconds:
        cmd += ["-t", str(seconds)]
    raw = subprocess.run(cmd + ["-"], capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype="<f4").reshape(-1, 2).astype(np.float64)


def write(name, x, peak=0.89):
    """Normalised to a peak of about -1 dB, 16 bit."""
    x = np.asarray(x, dtype=np.float64)
    if x.ndim == 1:
        x = np.stack([x, x], axis=1)
    top = np.max(np.abs(x)) or 1.0
    pcm = np.clip(x / top * peak, -1.0, 1.0)
    path = os.path.join(WORK, name)
    with wave.open(path, "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes((pcm * 32767.0).astype("<i2").tobytes())
    return path


def suggest(name, lines):
    with open(os.path.join(WORK, name + ".suggest.txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")


def steadiest(x, seconds=5.0):
    """Where the steadiest loud stretch of a recording starts: the window whose loudness varies least, among the louder half."""
    hop = RATE // 4
    mono = x.mean(axis=1)
    frames = len(mono) // hop
    if frames * hop < seconds * RATE + hop:
        return 0
    rms = np.sqrt(np.mean(mono[:frames * hop].reshape(frames, hop) ** 2, axis=1) + 1e-12)
    span = int(seconds * 4)
    best, at = None, 0
    floor = np.median(rms)
    for k in range(0, frames - span):
        part = rms[k:k + span]
        if part.mean() < floor:
            continue
        score = part.std() / part.mean()
        if best is None or score < best:
            best, at = score, k
    return at * hop


def seamless(x, fade=0.6):
    """A stretch made to join end to start: its tail is blended into its head, equal power."""
    n = int(fade * RATE)
    if len(x) < 3 * n:
        return x
    t = np.linspace(0.0, 1.0, n)[:, None]
    head = x[:n] * np.sin(0.5 * np.pi * t) + x[-n:] * np.cos(0.5 * np.pi * t)
    return np.concatenate([head, x[n:-n]], axis=0)


# ------------------------------------------------------------------ recordings, cut
def cut_recordings():
    made = 0
    for group, (purpose, loop, _) in GROUPS.items():
        folder = os.path.join(RAW, group)
        if not os.path.isdir(folder):
            continue
        for file in sorted(os.listdir(folder)):
            if not file.endswith(".mp3"):
                continue
            source = os.path.join(folder, file)
            credit = ""
            if os.path.exists(source + ".source.txt"):
                credit = open(source + ".source.txt", encoding="utf-8").read().strip()
            base = os.path.splitext(file)[0]
            try:
                x = decode(source, 90.0)
            except subprocess.CalledProcessError:
                print("could not decode", file)
                continue
            if len(x) < RATE:
                continue
            names = []
            if loop or group == "afterburner":
                start = steadiest(x)
                piece = seamless(x[start:start + int(5.6 * RATE)])
                name = "R_%s_loop_%s.wav" % (group, base)
                write(name, piece)
                names.append((name, "a loop: its steadiest five seconds, joined end to start (press L in the player)"))
            if not loop:
                name = "R_%s_shot_%s.wav" % (group, base)
                piece = x[:int(15.0 * RATE)].copy()
                tail = min(len(piece), RATE // 2)
                piece[-tail:] *= np.linspace(1.0, 0.0, tail)[:, None]
                write(name, piece)
                names.append((name, "one shot: its first fifteen seconds as recorded"))
            for name, what in names:
                suggest(name, ["Suggested for: " + purpose, "What: a recording, " + what, "Not listened to by the agent: picked by its search words alone.", "", credit])
                made += 1
    return made


# ------------------------------------------------------------------ made from nothing
def noise(n, shape, rng):
    """Noise that repeats exactly every n samples, coloured by shape(frequency in Hz) -> gain."""
    spectrum = rng.normal(size=n // 2 + 1) + 1j * rng.normal(size=n // 2 + 1)
    f = np.fft.rfftfreq(n, 1.0 / RATE)
    spectrum *= shape(np.maximum(f, 1.0))
    spectrum[0] = 0.0
    y = np.fft.irfft(spectrum, n)
    return y / (np.max(np.abs(y)) or 1.0)


def band(lo, hi, slope=2.0):
    return lambda f: 1.0 / (1.0 + (lo / f) ** (2 * slope)) / (1.0 + (f / hi) ** (2 * slope))


def tone(n, hz, wobble_hz=0.0, wobble=0.0, phase=0.0):
    """A tone with a whole number of cycles in n samples (so it loops), its pitch wavering a little."""
    t = np.arange(n) / RATE
    seconds = n / RATE
    hz = round(hz * seconds) / seconds
    wobble_hz = round(wobble_hz * seconds) / seconds if wobble_hz else 0.0
    return np.sin(2 * np.pi * hz * t + (wobble / max(wobble_hz, 1e-9)) * np.sin(2 * np.pi * wobble_hz * t) * (1 if wobble_hz else 0) + phase)


def stereo(left, right):
    return np.stack([left, right], axis=1)


def running(seconds, whine, whine_gain, roar_lo, roar_hi, roar_gain, buzz=0.0, hiss=0.0, seed=1):
    """An engine running: a whine and its overtone, a roar of coloured noise, and for a fan a buzz of low harmonics."""
    rng = np.random.default_rng(seed)
    n = int(seconds * RATE)
    out = []
    for side in range(2):
        y = roar_gain * noise(n, band(roar_lo, roar_hi), rng)
        y += whine_gain * (tone(n, whine, 0.7, 0.9, side) + 0.45 * tone(n, 2.0 * whine, 0.5, 1.2, 1.0 + side) + 0.2 * tone(n, 3.01 * whine, 0.9, 1.5, 2.0))
        if buzz > 0.0:
            y += buzz * sum(tone(n, buzz_hz * k, 0.4, 0.3, k) / k for buzz_hz in (118.0,) for k in range(1, 9))
        if hiss > 0.0:
            y += hiss * noise(n, band(2500.0, 9000.0), rng)
        # the slow breathing of a real one: the roar swells and eases a little
        y *= 1.0 + 0.06 * tone(n, 0.4, 0.0, 0.0, side * 1.3)
        out.append(y)
    return stereo(out[0], out[1])


def crackle(n, rate_hz, rng):
    """The afterburner's crackle: short bursts of noise at random, that repeat with the loop."""
    y = np.zeros(n)
    hits = rng.integers(0, n, int(rate_hz * n / RATE))
    for at in hits:
        length = int(rng.uniform(0.004, 0.02) * RATE)
        burst = rng.normal(size=length) * np.exp(-np.arange(length) / (0.3 * length)) * rng.uniform(0.3, 1.0)
        idx = (at + np.arange(length)) % n
        y[idx] += burst
    return y / (np.max(np.abs(y)) or 1.0)


def burning(seconds, seed=5, heavy=1.0):
    rng = np.random.default_rng(seed)
    n = int(seconds * RATE)
    sides = []
    for _ in range(2):
        y = 1.0 * noise(n, band(25.0, 260.0 / heavy), rng) + 0.45 * noise(n, band(300.0, 1800.0), rng) + 0.35 * heavy * crackle(n, 55.0, rng)
        sides.append(y)
    return stereo(sides[0], sides[1])


def synthesised():
    made = []

    def keep(name, x, purpose, what):
        write(name, x)
        suggest(name, ["Suggested for: " + purpose, "What: " + what,
                       "Made by tools/make_jet_sounds.py from noise and tones: nobody to credit, free to use.",
                       "Not listened to by the agent: it cannot hear. Judge it cold."])
        made.append(name)

    keep("S_J1_turbojet_a.wav", running(6.0, 2350.0, 0.16, 90.0, 1500.0, 1.0, seed=11), "J1 turbojet running",
         "a 6 s seamless loop: a whine at 2.35 kHz with overtones over a broad roar (press L in the player)")
    keep("S_J1_turbojet_b.wav", running(6.0, 3100.0, 0.24, 140.0, 2600.0, 0.9, hiss=0.15, seed=12), "J1 turbojet running",
         "a 6 s seamless loop: a higher, harder whine at 3.1 kHz, a brighter roar and some hiss")
    keep("S_J2_turbofan_a.wav", running(6.0, 1700.0, 0.05, 60.0, 900.0, 1.0, buzz=0.22, seed=21), "J2 turbofan running",
         "a 6 s seamless loop: a low rush with the fan's buzz (harmonics of 118 Hz) and a faint whine")
    keep("S_J2_turbofan_b.wav", running(6.0, 2100.0, 0.08, 80.0, 1400.0, 1.0, buzz=0.12, hiss=0.2, seed=22), "J2 turbofan running",
         "a 6 s seamless loop: more air and less buzz than a, a little more whine")
    keep("S_J3_large_turbojet_a.wav", running(6.0, 1450.0, 0.12, 40.0, 800.0, 1.0, seed=31), "J3 large turbojet running",
         "a 6 s seamless loop: a deeper whine at 1.45 kHz over a heavy low roar")
    keep("S_J4_electric_fan_a.wav", running(6.0, 2800.0, 0.5, 300.0, 5000.0, 0.45, hiss=0.25, seed=41), "J4 electric fan running",
         "a 6 s seamless loop: a clean motor whine at 2.8 kHz and rushing air, no low rumble")
    keep("S_J5_afterburner_a.wav", burning(6.0, seed=51), "J5 afterburner burning", "a 6 s seamless loop: a low rumble with a dry crackle over it")
    keep("S_J5_afterburner_b.wav", burning(6.0, seed=52, heavy=1.6), "J5 afterburner burning", "a 6 s seamless loop: heavier than a, lower and with more crackle")

    # J6: the light-up. A thump that falls in pitch, a burst of noise, and the burning coming up under it.
    n = int(3.0 * RATE)
    t = np.arange(n) / RATE
    rng = np.random.default_rng(61)
    for tag, low, what in (("a", 46.0, "a soft, deep thump"), ("b", 70.0, "a harder, quicker thump")):
        thump = np.sin(2 * np.pi * (low * t + (low * 1.6) * 0.12 * (1.0 - np.exp(-t / 0.12)))) * np.exp(-t / (0.35 if tag == "a" else 0.18))
        burst = noise(n, band(120.0, 3000.0), rng) * np.exp(-t / 0.09)
        rise = burning(3.0, seed=62 if tag == "a" else 63) * (1.0 - np.exp(-t / 0.5))[:, None] * 0.55
        y = stereo(thump, thump) * 1.0 + stereo(burst, burst) * (0.5 if tag == "a" else 0.8) + rise
        y[-RATE // 3:] *= np.linspace(1.0, 0.0, RATE // 3)[:, None]
        keep("S_J6_afterburner_light_%s.wav" % tag, y, "J6 afterburner lighting", "one shot, 3 s: %s, a burst, then the burning coming up under it and fading" % what)

    # J7: the flame-out. A cough as the fire goes, the roar dying in under a second, the whine running down for seconds.
    for tag, seconds, start_hz, what in (("a", 7.0, 2350.0, "a turbojet's"), ("b", 9.0, 1450.0, "a large engine's, slower")):
        n = int(seconds * RATE)
        t = np.arange(n) / RATE
        rng = np.random.default_rng(71 if tag == "a" else 72)
        hz = start_hz * np.exp(-t / (seconds * 0.42)) + 60.0
        phase = 2 * np.pi * np.cumsum(hz) / RATE
        whine = (np.sin(phase) + 0.4 * np.sin(2.0 * phase)) * np.exp(-t / (seconds * 0.5)) * 0.35
        roar = noise(n, band(70.0, 1500.0), rng) * (np.exp(-t / 0.35) * 1.0 + 0.12 * np.exp(-t / (seconds * 0.4)))
        cough = noise(n, band(60.0, 700.0), rng) * np.exp(-((t - 0.05) / 0.035) ** 2) * 1.2
        y = stereo(whine + roar + cough, whine * 0.9 + roar + cough)
        y[-RATE // 2:] *= np.linspace(1.0, 0.0, RATE // 2)[:, None]
        keep("S_J7_flameout_%s.wav" % tag, y, "J7 flame-out", "one shot, %.0f s: a cough as the fire goes out, the roar dying at once, %s whine running down" % (seconds, what))

    # J8: the start. The whine running up, the fire catching part way, the roar coming in.
    seconds = 8.0
    n = int(seconds * RATE)
    t = np.arange(n) / RATE
    rng = np.random.default_rng(81)
    hz = 2350.0 * (1.0 - np.exp(-t / 2.6)) + 80.0
    phase = 2 * np.pi * np.cumsum(hz) / RATE
    whine = (np.sin(phase) + 0.4 * np.sin(2.0 * phase)) * (1.0 - np.exp(-t / 1.5)) * 0.3
    lit = 1.0 / (1.0 + np.exp(-(t - 3.0) / 0.25))
    roar = noise(n, band(80.0, 1500.0), rng) * lit * (0.4 + 0.6 * (1.0 - np.exp(-(np.maximum(t - 3.0, 0.0)) / 1.5)))
    catch = noise(n, band(60.0, 600.0), rng) * np.exp(-((t - 3.0) / 0.06) ** 2) * 0.8
    y = stereo(whine + roar + catch, whine * 0.9 + roar + catch)
    y[-RATE // 3:] *= np.linspace(1.0, 0.0, RATE // 3)[:, None]
    keep("S_J8_start_a.wav", y, "J8 start, running up", "one shot, 8 s: the whine running up, the fire catching at 3 s with a soft thud, the roar coming in")
    return made


def bat():
    path = os.path.join(ROOT, "SoundPlayer_jets.bat")
    with open(path, "w", encoding="ascii", newline="\r\n") as f:
        f.write("@echo off\n"
                "rem The owner's sound player on this mod's own sounds (tools\\make_jet_sounds.py): the jet engine candidates.\n"
                "rem Ratings land in PHD\\Saved\\Ratings\\sound_player.jsonl beside this file.\n"
                "set PHD_ROOT=%~dp0\n"
                "if \"%PHD_ROOT:~-1%\"==\"\\\" set PHD_ROOT=%PHD_ROOT:~0,-1%\n"
                "call \"%USERPROFILE%\\Documents\\1d_personal_projects\\PHD_SoundPlayer\\SoundPlayer.bat\" work/jets_1\n")
    return path


def main():
    os.makedirs(WORK, exist_ok=True)
    os.makedirs(os.path.join(ROOT, "PHD", "Saved", "Ratings"), exist_ok=True)
    if "--no-fetch" not in sys.argv:
        fetch()
    made = synthesised()
    cut = cut_recordings()
    print("%d made from nothing, %d cut from recordings, in %s" % (len(made), cut, WORK))
    print("player:", bat())


if __name__ == "__main__":
    main()
