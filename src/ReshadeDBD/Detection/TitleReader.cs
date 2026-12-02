using TesseractOCR;
using TesseractOCR.Enums;

namespace ReshadeDBD.Detection;

internal sealed class TitleReader : IDisposable
{
    private readonly Lazy<Engine> engine;
    private readonly MapNames names;

    public TitleReader(string model)
    {
        var folder = Path.Combine(Program.Assets, "Detection");
        names = new MapNames(Path.Combine(folder, "Map names.json"), model);
        engine = new(() =>
        {
            var value = new Engine(folder, model, EngineMode.LstmOnly);
            value.SetVariable("user_defined_dpi", 160);
            return value;
        });
    }

    public DetectedMap? Recognize(PixelBand band, int row, int height, bool rule, CancellationToken token)
    {
        int Limit(int y) => Math.Clamp(y, 0, band.Height);
        var top = Limit(row - (int)Math.Round(height * .049));
        var bottom = Limit(row - Math.Max(2, height / 260));
        if (bottom - top < 8 || band.Width < 20) return null;
        var glyphs = TitleGlyphs.Find(band, top, bottom, height);
        if (glyphs == null) return null;
        var realmTop = Limit(row + Math.Max(2, height / 375));
        var realmEnd = Limit(row + (int)Math.Round(height * .033));
        string realm = "";
        if (realmEnd - realmTop >= 8)
        {
            var width = band.TextEnd(realmTop, realmEnd, height);
            if (width > 20) realm = Read(band, realmTop, realmEnd, width, true, PageSegMode.SingleLine, token);
        }
        int textEnd = band.TextEnd(top, bottom, height);
        int ruleEnd = band.RuleEnd(row, height);
        var widths = new[] { glyphs.End, textEnd, ruleEnd };
        foreach (var width in widths.Distinct())
        {
            if (width < height / 15) continue;
            foreach (var contrast in new[] { true, false })
            {
                var text = Read(band, top, bottom, width, contrast, PageSegMode.SingleLine, token);
                if (names.Match(text, realm, rule) is { } match) return match;
            }
        }
        foreach (var shape in new[] { glyphs, TitleGlyphs.Find(band, top, bottom, height, true) })
        {
            if (shape == null) continue;
            var text = Read(shape.Mask, 0, shape.Mask.Height, shape.Mask.Width, false, PageSegMode.SingleLine, token);
            if (names.Match(text, realm, rule, aligned: true) is { } match) return match;
        }
        if (rule || realm.Length > 0)
        {
            var text = Read(band, 0, bottom, band.Width, true, PageSegMode.SingleBlock, token);
            return names.Match(text, realm, rule);
        }
        return null;
    }

    private string Read(PixelBand band, int top, int bottom, int width, bool contrast, PageSegMode mode, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var pix = band.LineImage(top, bottom, width, contrast);
        using var page = engine.Value.Process(pix, mode);
        return page.Text.Trim();
    }

    public void Dispose() { if (engine.IsValueCreated) engine.Value.Dispose(); }
}
