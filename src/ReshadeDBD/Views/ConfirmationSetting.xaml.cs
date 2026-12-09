using System.Windows;
using System.Windows.Controls;
using ReshadeDBD.Storage;

namespace ReshadeDBD.Views;

public partial class ConfirmationSetting : UserControl
{
    private SettingsStore? store;
    public bool Automatic { get; set; }

    public ConfirmationSetting() => InitializeComponent();

    internal void ShowOptions(SettingsStore settings)
    {
        store = settings;
        Toggle.IsChecked = Automatic ? settings.Current.ShowAutomaticConfirmation : settings.Current.ShowManualConfirmation;
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        var enabled = Toggle.IsChecked == true;
        store?.Change(s => Automatic ? s with { ShowAutomaticConfirmation = enabled } : s with { ShowManualConfirmation = enabled });
    }
}
