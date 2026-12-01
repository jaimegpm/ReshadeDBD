using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using ReshadeDBD.Controls;
using ReshadeDBD.Integration;
using ReshadeDBD.Library;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

// A warning mark for a pack or preset whose effect files need attention. It explains itself in its tooltip.
public sealed class EffectBadge : Icon
{
    public static readonly DependencyProperty EntryProperty = DependencyProperty.Register(nameof(Entry), typeof(object), typeof(EffectBadge), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty AuditProperty = DependencyProperty.Register(nameof(Audit), typeof(EffectAudit), typeof(EffectBadge), new PropertyMetadata(null, Changed));
    public object? Entry { get => GetValue(EntryProperty); set => SetValue(EntryProperty, value); }
    public EffectAudit? Audit { get => (EffectAudit?)GetValue(AuditProperty); set => SetValue(AuditProperty, value); }

    public EffectBadge()
    {
        Visibility = Visibility.Collapsed;
        IsHitTestVisible = true;
        VerticalAlignment = VerticalAlignment.Center;
        Data = (Geometry)Application.Current.FindResource("IconAlert");
    }

    // UI Automation reports the mark as an image named after the files it warns about.
    protected override AutomationPeer OnCreateAutomationPeer() => new BadgePeer(this);

    private sealed class BadgePeer(EffectBadge owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetClassNameCore() => nameof(EffectBadge);
        protected override bool IsControlElementCore() => true;
    }

    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var badge = (EffectBadge)sender;
        var report = badge.Entry switch { Pack pack => badge.Audit?.ForPack(pack.Id), Preset preset => badge.Audit?.For(preset), _ => null };
        var missing = report?.Missing.Length ?? 0;
        var attention = report != null && report.Badge.Length > 0;
        badge.Visibility = attention ? Visibility.Visible : Visibility.Collapsed;
        badge.SetResourceReference(ForegroundProperty, missing > 0 || report?.Unreadable.Length > 0 ? "Warning" : "Subtle");
        var description = missing > 0 ? $"{missing} missing effect {(missing == 1 ? "file" : "files")}: " + string.Join(", ", report!.Missing) : report?.Summary;
        badge.ToolTip = attention ? description : null;
        AutomationProperties.SetName(badge, attention ? description ?? "" : "");
    }
}
