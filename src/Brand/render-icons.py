"""Renders the brand SVGs with Microsoft Edge and writes the Windows icon and in-app bitmaps."""
import os
import pathlib
import subprocess
import tempfile

from PIL import Image

HERE = pathlib.Path(__file__).resolve().parent
OUTPUT = HERE.parent / "ReshadeDBD" / "Theme" / "Brand"
ICON_SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
# Each bitmap is drawn by the browser at its final size, so small icons keep vector sharpness.
BITMAPS = {"Mark.png": ("reshadedbd-compact.svg", 128), "Emblem.png": ("reshadedbd.svg", 256)}


def edge():
    for root in (os.environ.get("ProgramFiles(x86)"), os.environ.get("ProgramFiles")):
        if root and (path := pathlib.Path(root, "Microsoft", "Edge", "Application", "msedge.exe")).exists():
            return path
    raise SystemExit("Microsoft Edge is required to render the brand artwork.")


def render(jobs, folder):
    """Places every job on one transparent page and returns the screenshot."""
    x, items = 0, []
    for name, size in jobs:
        items.append(f'<img src="{(HERE / name).as_uri()}" style="position:absolute;left:{x}px;top:0;width:{size}px;height:{size}px">')
        x += size + 8
    page = pathlib.Path(folder, "page.html")
    page.write_text("<!doctype html><html><body style='margin:0;background:transparent'>" + "".join(items) + "</body></html>", encoding="utf-8")
    shot = pathlib.Path(folder, "shot.png")
    # A private profile keeps the render independent of any open Edge window. The window is
    # larger than the sheet because headless Edge reserves part of a small window.
    subprocess.run([str(edge()), "--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1",
                    f"--user-data-dir={pathlib.Path(folder, 'profile')}",
                    "--default-background-color=00000000", f"--window-size={max(x, 1200)},{max(s for _, s in jobs) + 400}",
                    f"--screenshot={shot}", page.as_uri()], check=True, capture_output=True)
    sheet = Image.open(shot).convert("RGBA")
    x, crops = 0, []
    for _, size in jobs:
        crops.append(sheet.crop((x, 0, x + size, size)))
        x += size + 8
    return crops


OUTPUT.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory() as folder:
    icons = render([("reshadedbd-compact.svg", size) for size in ICON_SIZES], folder)
    largest = icons[-1]
    largest.save(OUTPUT / "ReshadeDBD.ico", sizes=[(s, s) for s in ICON_SIZES], append_images=icons[:-1])
    for (file, job) in BITMAPS.items():
        render([job], folder)[0].save(OUTPUT / file, optimize=True)
print("Wrote", ", ".join(sorted(p.name for p in OUTPUT.iterdir())))
