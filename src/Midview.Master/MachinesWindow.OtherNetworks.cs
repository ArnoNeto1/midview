using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Midview.Protocol;

namespace Midview.Master;

// "Laboratório em outra rede" in Avançado: the other networks of the school
// that "Procurar na rede", the Master's own search for moved machines and
// "Ligar" cover too (OtherNetworksFile), added and removed here. Kept on this
// PC; the next search already uses them.
public partial class MachinesWindow
{
    private void ShowOtherNetworks(string? status = null, bool isError = false)
    {
        IReadOnlyList<OtherNetwork> networks;
        try
        {
            networks = OtherNetworksFile.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            networks = Array.Empty<OtherNetwork>();
            status = $"A lista de outras redes não pôde ser lida: {ErrorText.Describe(ex)}";
            isError = true;
        }

        OtherNetworkStatusTextBlock.Text = status ?? string.Empty;
        OtherNetworkStatusTextBlock.Visibility = string.IsNullOrEmpty(status) ? Visibility.Collapsed : Visibility.Visible;
        OtherNetworkStatusTextBlock.Foreground = (System.Windows.Media.Brush)FindResource(isError ? "ErrorBrush" : "TextBrush");

        OtherNetworkRowsPanel.Children.Clear();
        foreach (var network in networks)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = network.ToString(), VerticalAlignment = VerticalAlignment.Center });
            var remove = new Button { Content = "Remover", Padding = new Thickness(12, 4, 12, 4) };
            remove.Click += (_, _) => RemoveOtherNetwork(network);
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            OtherNetworkRowsPanel.Children.Add(row);
        }
    }

    private void OnOtherNetworkKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddOtherNetwork();
            e.Handled = true;
        }
    }

    private void OnAddOtherNetworkClicked(object sender, RoutedEventArgs e) => AddOtherNetwork();

    private void AddOtherNetwork()
    {
        if (!OtherNetwork.TryParse(OtherNetworkTextBox.Text, out var network, out var error))
        {
            ShowOtherNetworks(error, isError: true);
            return;
        }
        if (WakeOnLanSender.LocalNetworks().Any(local => network.Contains(local.Address)))
        {
            ShowOtherNetworks($"Este computador já está na rede {network}: ela já entra na procura.", isError: true);
            return;
        }

        try
        {
            var networks = OtherNetworksFile.Load();
            if (networks.Contains(network))
            {
                ShowOtherNetworks($"A rede {network} já está na lista.");
                return;
            }
            OtherNetworksFile.Save(networks.Append(network).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowOtherNetworks($"A rede não pôde ser gravada: {ErrorText.Describe(ex)}", isError: true);
            return;
        }
        OtherNetworkTextBox.Clear();
        ShowOtherNetworks($"Rede {network} adicionada. Agora use \"Procurar e parear\" para achar as máquinas de lá.");
    }

    private void RemoveOtherNetwork(OtherNetwork network)
    {
        try
        {
            OtherNetworksFile.Save(OtherNetworksFile.Load().Where(other => !other.Equals(network)).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowOtherNetworks($"A rede não pôde ser removida: {ErrorText.Describe(ex)}", isError: true);
            return;
        }
        // The machines already paired stay in the room, at their addresses.
        ShowOtherNetworks($"Rede {network} removida. As máquinas de lá continuam na sala.");
    }
}
