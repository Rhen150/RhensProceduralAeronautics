"""Join the pictures of a filmed automatic landing into a film.

    python tools/join_landing_film.py <frames folder> <out.mp4> [touch-down HH:MM:SS] [stopped HH:MM:SS]

The pictures are the test's (GEAR_FILM=1 with the "autoland" or "catland" mode of tools/scenario_ksa.sh),
moved out of the game's exports/screenshots/film folder: f_00001.png and on, each still carrying the time
it was taken as its file time. 24 pictures a second.

The game runs at a quarter speed for the landing, so the roll down the runway is a long stretch of film
in which little changes. Given the two times from the test's log ("autoland: touched down", "autoland:
stopped"), every second picture is left out from 20 s after the touch-down until the craft stops.
"""
import datetime
import glob
import os
import subprocess
import sys
import tempfile

frames, out = sys.argv[1], sys.argv[2]
files = sorted(glob.glob(os.path.join(frames, "f_*.png")))
if not files:
    sys.exit(f"no pictures in {frames}")


def at(clock):
    day = datetime.datetime.fromtimestamp(os.path.getmtime(files[0])).date()
    return datetime.datetime.combine(day, datetime.time.fromisoformat(clock)).timestamp()


keep = files
if len(sys.argv) >= 5:
    thin_from, thin_to = at(sys.argv[3]) + 20.0, at(sys.argv[4])
    keep, odd = [], False
    for f in files:
        if thin_from < os.path.getmtime(f) < thin_to:
            odd = not odd
            if odd:
                continue
        keep.append(f)

with tempfile.NamedTemporaryFile("w", suffix=".txt", delete=False, encoding="utf-8") as listing:
    for f in keep:
        listing.write(f"file '{os.path.abspath(f).replace(os.sep, '/')}'\nduration {1 / 24:.6f}\n")
    listing.write(f"file '{os.path.abspath(keep[-1]).replace(os.sep, '/')}'\n")
subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", listing.name,
                "-vf", "fps=24,format=yuv420p", "-c:v", "libx264", "-crf", "19", out], check=True)
os.unlink(listing.name)
print(f"{len(keep)} of {len(files)} pictures, {len(keep) / 24:.1f} s: {out}")
