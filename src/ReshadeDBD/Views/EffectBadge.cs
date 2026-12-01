using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

public sealed class EffectBadge : TextBlock
{
    public static readonly DependencyProperty EntryProperty = DependencyProperty.Register(nameof(Entry), typeof(object), typeof(EffectBadge), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty AuditProperty = DependencyProperty.Register(nameof(Audit), typeof(EffectAudit), typeof(EffectBadge), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(EffectBadge), new PropertyMetadata(false, Changed));
    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }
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
        var missing = report?.Missing.Length ?? 0;
        badge.Text = badge.Compact ? (missing > 0 ? "!" : "") : report?.Badge ?? "";
        badge.Visibility = badge.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var description = missing > 0 ? $"{missing} missing effect {(missing == 1 ? "file" : "files")}. " + string.Join(", ", report!.Missing) : report?.Summary;
        badge.ToolTip = description;
        AutomationProperties.SetName(badge, description ?? "");
    }
}
