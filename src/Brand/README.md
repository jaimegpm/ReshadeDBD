# ReshadeDBD brand

The Eclipse mark from EclipseCode, unchanged, lit by the ReShade colour wheel.

| File | Use |
| --- | --- |
| `reshadedbd.svg` | Full mark with its corona, for About and large sizes. |
| `reshadedbd-compact.svg` | Compact mark for the app icon, the title bar and the notification area. |
| `reshadedbd-loader.svg` | Animated mark with the three orbiting electrons. |

Every path, orbit and gradient of the original artwork is kept as it is. Each file adds one wheel of 24 gradient wedges, red at twelve o'clock and turning clockwise, and shows it through the light parts of the artwork, which also serves as its own mask. The `opacity` on the final `use` element sets the colour strength. At 0 the original Eclipse palette returns.

## Rebuilding

`python spectrum.py <EclipseCode>/src/assets/brand` rebuilds the three SVG files from the Eclipse originals. The options `--strength`, `--hue`, `--saturation` and `--lightness` tune the wheel. The defaults produce the files in this folder.

`python render-icons.py` draws the artwork with Microsoft Edge and writes `ReshadeDBD.ico`, `Mark.png` and `Emblem.png` to `ReshadeDBD/Theme/Brand`. The icon holds every size Windows asks for, from 16 to 256 pixels, each drawn at its own size. It needs Pillow.
