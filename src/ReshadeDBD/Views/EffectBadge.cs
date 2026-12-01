using System.Windows;
using System.Windows.Controls;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

public sealed class EffectBadge : TextBlock
{
    public static readonly DependencyProperty EntryProperty = DependencyProperty.Register(nameof(Entry), typeof(object), typeof(EffectBadge), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty AuditProperty = DependencyProperty.Register(nameof(Audit), typeof(EffectAudit), typeof(EffectBadge), new PropertyMetadata(null, Changed));
    public object? Entry { get => GetValue(EntryProperty); set => SetValue(EntryProperty, value); }
    public EffectAudit? Audit { get => (EffectAudit?)GetValue(AuditProperty); set => SetValue(AuditProperty, value); }

    public EffectBadge()
    {
        Visibility = Visibility.Collapsed;
        FontSize = 11;
        SetResourceReference(ForegroundProperty, "Attention");
    }

    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var badge = (EffectBadge)sender;
        var report = badge.Entry switch { Pack pack => badge.Audit?.ForPack(pack.Id), Preset preset => badge.Audit?.For(preset), _ => null };
        badge.Text = report?.Badge ?? "";
        badge.Visibility = badge.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        badge.ToolTip = report?.Summary;
    }
}
