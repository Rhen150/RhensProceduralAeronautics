"""
Repaints finished texture sheets in the mod's paint schemes, without a rebuild or a new bake.

    python tools/paint_schemes.py --mod src/ProcAeroParts.Ksa --out <folder> [--scheme heron] [--only shell_asm_twist,...]
    python tools/paint_schemes.py --sheet <albedo.png> <orm.png> --family fairing --out <folder>

A baked albedo is paint times shading (grime in the seams, wear, the bake's own variation). On the
parts made before the schemes there is no map saying which texels are paint, so it is read back
from the sheet itself: paint is what is pale, colourless and not metal; an accent ring is what is
strongly coloured and not metal. Everything else (bare metal, hot section, rubber, primer inside a
bay, dark structure) is left exactly as it was baked.

For each paint texel the shading is its own brightness over the sheet's usual paint brightness;
the new colour is the scheme's colour times that shading, so every seam, rivet and streak stays.

Parts built with a paint id map and a shading map beside their albedo (the cockpits and modules,
blender/bake_cockpits.py) do not need this guesswork: see `from_ids`.
"""
import argparse
import glob
import os

import numpy as np
from PIL import Image

# name: paint, belly, stripe or None  (linear, as in blender/cockpit_specs.py and tools/wing_skin.py)
SCHEMES = {
    "kestrel":   ((0.36, 0.39, 0.42), (0.50, 0.53, 0.56), None),
    "harrier":   ((0.105, 0.115, 0.125), (0.17, 0.18, 0.19), (0.62, 0.50, 0.04)),
    "albatross": ((0.66, 0.67, 0.66), (0.035, 0.035, 0.04), None),
    "heron":     ((0.70, 0.70, 0.68), (0.55, 0.56, 0.56), (0.70, 0.17, 0.02)),
    "pelican":   ((0.20, 0.25, 0.30), (0.48, 0.51, 0.53), (0.72, 0.56, 0.05)),
    "kite":      ((0.27, 0.31, 0.35), (0.46, 0.50, 0.53), None),
    # THE SET IS THESE SIX AND NOTHING ELSE. Rhen, 2026-11-27: "the source color should be the original cockpit color
    # variations you made". Three more stood here for a day (stealth 0.098, 0.105, 0.112 with 0.150, 0.158, 0.165 under;
    # c130 0.178, 0.191, 0.208 all over; white 0.80, 0.80, 0.78 with 0.62, 0.63, 0.63 under): the cockpits' session's own
    # inventions, made from a misreading of his words, removed 2026-11-28 with every sheet painted in them. His "stealth
    # grey" is "harrier" (near black, 0.105, 0.115, 0.125). A new scheme comes from him.
}

# Retired schemes (Rhen, 2026-12-08: "kestral, albatross, harrier, heron, pelican are all the ones i'd like to keep").
# Still generated, so craft saved in them load, then taken out of the editor and off the graphics card by
# tools/retire_scheme.py (run by tools/deploy_cockpits_ksa.sh, and by hand after regenerating the main mod's XML).
RETIRED = {"kite"}

# Which of a scheme's colours a family's paint takes. A gear fairing hangs under the craft: belly colour.
FAMILY_PAINT = {"fairing": "belly", "engine": "paint", "intake": "paint"}


def to_linear(s):
    s = s.astype(np.float32) / 255.0
    return np.where(s <= 0.04045, s / 12.92, ((s + 0.055) / 1.055) ** 2.4)


def to_srgb8(lin):
    lin = np.clip(lin, 0.0, 1.0)
    s = np.where(lin <= 0.0031308, lin * 12.92, 1.055 * np.power(lin, 1 / 2.4) - 0.055)
    return (s * 255 + 0.5).astype(np.uint8)


def classify(alb_lin, orm):
    """Paint and accent masks read back from a baked sheet. Returns (paint, accent, paint's usual colour)."""
    lum = alb_lin @ np.array([0.2126, 0.7152, 0.0722], np.float32)
    mx, mn = alb_lin.max(axis=-1), alb_lin.min(axis=-1)
    chroma = (mx - mn) / np.maximum(mx, 1e-4)
    metal = orm[..., 2].astype(np.float32) / 255.0
    drawn = mx > 0.004                                   # the sheet's background is black
    # Candidates: colourless, not metal, not near black. The paint is the commonest brightness among
    # them (white on a turbofan's casing, mid grey on the hybrid's), and a paint texel is one within
    # reach of it: darker than about half of it is a seam's shadow or another material, and stays.
    cand = drawn & (metal < 0.35) & (chroma < 0.12) & (lum > 0.10)
    accent = drawn & (metal < 0.35) & (chroma > 0.45) & (lum > 0.03)
    if cand.sum() < 500:
        return cand & False, accent, None
    hist, edges = np.histogram(np.sqrt(lum[cand]), bins=48, range=(0.3, 1.0))
    smooth = np.convolve(hist, np.ones(3), mode="same")
    k = int(np.argmax(smooth))
    mode = ((edges[k] + edges[k + 1]) / 2.0) ** 2
    paint = cand & (lum > 0.55 * mode) & (lum < 1.6 * mode)
    base = np.median(alb_lin[paint & (lum > 0.85 * mode) & (lum < 1.2 * mode)], axis=0)
    return paint, accent, base


def repaint(albedo_path, orm_path, family, scheme):
    paint_c, belly, stripe = SCHEMES[scheme]
    target = np.array(belly if FAMILY_PAINT[family] == "belly" else paint_c, np.float32)
    img = Image.open(albedo_path).convert("RGB")
    alb = to_linear(np.asarray(img))
    orm = np.asarray(Image.open(orm_path).convert("RGB"))
    if orm.shape[:2] != alb.shape[:2]:
        orm = np.asarray(Image.open(orm_path).convert("RGB").resize(img.size, Image.BILINEAR))
    paint, accent, base = classify(alb, orm)
    out = alb.copy()
    report = {"paint": float(paint.mean()), "accent": float(accent.mean())}
    if base is None:
        return to_srgb8(out), report
    base_lum = float(base @ np.array([0.2126, 0.7152, 0.0722], np.float32))
    lum = alb @ np.array([0.2126, 0.7152, 0.0722], np.float32)
    shade = np.clip(lum / base_lum, 0.0, 1.6)
    # A dark paint shows grime less than white does, and a mirror-black belly would lose its seams:
    # lift the shading's contrast a little as the target darkens.
    tl = float(target @ np.array([0.2126, 0.7152, 0.0722], np.float32))
    if tl < 0.12:
        shade = np.clip(1.0 + (shade - 1.0) * 0.6 + np.where(shade < 0.8, -0.25 * (0.8 - shade), 0.0), 0.05, 1.8)
    out[paint] = (target[None, :] * shade[paint][:, None])
    if accent.any() and family != "fairing":             # a fairing's strong colour is the primer inside it
        a_base = np.median(alb[accent], axis=0)
        a_lum = float(a_base @ np.array([0.2126, 0.7152, 0.0722], np.float32))
        a_shade = np.clip(lum / max(a_lum, 1e-4), 0.0, 1.6)
        ring = np.array(stripe if stripe else target, np.float32)
        out[accent] = ring[None, :] * a_shade[accent][:, None]
    return to_srgb8(out), report


def from_ids(ids, shade, colours):
    """A sheet with a paint id map and a shading map: colours is {id: linear colour}; other ids keep `keep`."""
    out = np.zeros(ids.shape + (3,), np.float32)
    for i, c in colours.items():
        out[ids == i] = c
    return to_srgb8(out * shade[..., None])


def family_of(stem):
    if stem.startswith("shell_"): return "fairing"
    if stem.startswith("Jet_intakes"): return "intake"
    if stem.startswith("Jet_"): return "engine"
    return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--mod", default=None)
    ap.add_argument("--out", required=True)
    ap.add_argument("--scheme", default=None)
    ap.add_argument("--only", default=None)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    only = set(a.only.split(",")) if a.only else None
    for alb in sorted(glob.glob(os.path.join(a.mod, "Textures", "ProcAeroParts_*_albedo.png"))):
        stem = os.path.basename(alb)[len("ProcAeroParts_"):-len("_albedo.png")]
        fam = family_of(stem)
        if fam is None or stem.endswith("_inside") or (only and stem not in only):
            continue
        if stem.rsplit("_", 1)[-1] in SCHEMES:           # a scheme's own sheet, put there by tools/part_schemes.py
            continue
        orm = alb.replace("_albedo.png", "_orm.png")
        for scheme in ([a.scheme] if a.scheme else SCHEMES):
            rgb, rep = repaint(alb, orm, fam, scheme)
            Image.fromarray(rgb).save(os.path.join(a.out, f"ProcAeroParts_{stem}_{scheme}_albedo.png"))
        print(f"{stem:<32} {fam:<8} paint {rep['paint'] * 100:5.1f}%  accent {rep['accent'] * 100:4.1f}%")


if __name__ == "__main__":
    main()
