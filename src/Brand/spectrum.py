"""Adds a ReShade colour wheel to the Eclipse artwork without touching its geometry."""
import argparse
import colorsys
import math
import pathlib
import re

options = argparse.ArgumentParser(description=__doc__)
options.add_argument("source", type=pathlib.Path, help="EclipseCode's src/assets/brand folder")
options.add_argument("--strength", type=float, default=1.0)
options.add_argument("--hue", type=float, default=-20.0)
options.add_argument("--saturation", type=float, default=0.85)
options.add_argument("--lightness", type=float, default=0.62)
arguments = options.parse_args()
SOURCE = arguments.source
TARGET = pathlib.Path(__file__).resolve().parent
STRENGTH, HUE_START = arguments.strength, arguments.hue
SATURATION, LIGHTNESS = arguments.saturation, arguments.lightness
WEDGES = 24
RADIUS = 150


def hex_for(hue_degrees):
    r, g, b = colorsys.hls_to_rgb((hue_degrees % 360) / 360, LIGHTNESS, SATURATION)
    return "#{:02X}{:02X}{:02X}".format(round(r * 255), round(g * 255), round(b * 255))


def point(angle_degrees):
    # Angles run clockwise from twelve o'clock, around the centre of the 256 unit canvas.
    a = math.radians(angle_degrees - 90)
    return round(128 + RADIUS * math.cos(a), 3), round(128 + RADIUS * math.sin(a), 3)


def wheel(prefix):
    step = 360 / WEDGES
    gradients, wedges = [], []
    for i in range(WEDGES):
        start, end = i * step, (i + 1) * step
        (x1, y1), (x2, y2) = point(start), point(end)
        # A quarter degree of overlap hides the seam between neighbouring wedges.
        (ox1, oy1), (ox2, oy2) = point(start - 0.25), point(end + 0.25)
        gid = f"{prefix}-hue-{i:02d}"
        gradients.append(
            f'<linearGradient id="{gid}" x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" gradientUnits="userSpaceOnUse">'
            f'<stop offset="0" stop-color="{hex_for(HUE_START + start)}"/>'
            f'<stop offset="1" stop-color="{hex_for(HUE_START + end)}"/></linearGradient>'
        )
        wedges.append(f'<path d="M128 128L{ox1} {oy1}L{ox2} {oy2}Z" fill="url(#{gid})"/>')
    return gradients, wedges


def convert(name, out_name, title):
    svg = (SOURCE / name).read_text(encoding="utf-8")
    prefix = "reshadedbd"
    gradients, wedges = wheel(prefix)
    head, rest = svg.split("</defs>", 1)
    art, closing = rest.rsplit("</svg>", 1)
    head = re.sub(r"(<title[^>]*>)[^<]*(</title>)", rf"\g<1>{title}\g<2>", head)
    head = re.sub(
        r"(<desc[^>]*>)[^<]*(</desc>)",
        r"\g<1>The Eclipse mark, unchanged, lit by the ReShade colour wheel.\g<2>",
        head,
    )
    defs = (
        "\n<!-- ReShade colour wheel: one wedge per 15 degrees, red at twelve o'clock, turning clockwise. -->\n"
        + "\n".join(gradients)
        + f'\n<g id="{prefix}-wheel">\n'
        + "\n".join(wedges)
        + "\n</g>\n"
        "<!-- The artwork is its own mask: the wheel shows through the light parts and the dark core hides it. -->\n"
        f'<mask id="{prefix}-light" maskUnits="userSpaceOnUse" x="0" y="0" width="256" height="256">'
        f'<use href="#{prefix}-art"/></mask>\n'
    )
    body = (
        f'<g id="{prefix}-art">{art}</g>\n'
        f"<!-- Colour strength: 0 shows the original Eclipse palette, 1 shows the pure wheel. -->\n"
        f'<use href="#{prefix}-wheel" mask="url(#{prefix}-light)" opacity="{STRENGTH}"/>\n'
    )
    (TARGET / out_name).write_text(head + defs + "</defs>" + body + "</svg>" + closing, encoding="utf-8", newline="\n")


convert("eclipse.svg", "reshadedbd.svg", "ReshadeDBD")
convert("eclipse-compact.svg", "reshadedbd-compact.svg", "ReshadeDBD compact")
convert("eclipse-loader.svg", "reshadedbd-loader.svg", "Loading")
