using System.Windows;
using Aurix.Desktop.Services;

namespace Aurix.Desktop;

public partial class StreamStudioWindow : Window
{
    private readonly ObsWebSocketClient _obs = new();
    private bool _busy;

    public StreamStudioWindow()
    {
        InitializeComponent();
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            if (!Uri.TryCreate(EndpointBox.Text.Trim(), UriKind.Absolute, out var endpoint))
                throw new InvalidOperationException("Enter a valid OBS WebSocket address.");

            await _obs.ConnectAsync(endpoint, PasswordBox.Password);
            PasswordBox.Clear();
            ConnectButton.IsEnabled = false;
            DisconnectButton.IsEnabled = true;
            SetConnectedControls(true);
            StatusText.Text = "Connected to OBS. Loading scenes and live status…";
            await RefreshStatusAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not connect to OBS: " + ex.Message;
            SetConnectedControls(false);
            ConnectButton.IsEnabled = true;
        }
        finally { SetBusy(false); }
    }

    private async void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        try { await _obs.DisconnectAsync(); }
        finally
        {
            SetConnectedControls(false);
            ConnectButton.IsEnabled = true;
            DisconnectButton.IsEnabled = false;
            CurrentSceneText.Text = "Not connected";
            StreamStatusText.Text = "Unknown";
            RecordStatusText.Text = "Unknown";
            SceneCombo.ItemsSource = null;
            StatusText.Text = "Disconnected. The OBS password was not saved.";
            SetBusy(false);
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        try { await RefreshStatusAsync(); }
        catch (Exception ex) { StatusText.Text = "OBS refresh failed: " + ex.Message; }
        finally { SetBusy(false); }
    }

    private async Task RefreshStatusAsync()
    {
        var scenes = await _obs.GetSceneNamesAsync();
        var current = await _obs.GetCurrentProgramSceneAsync();
        var stream = await _obs.GetStreamStatusAsync();
        var record = await _obs.GetRecordStatusAsync();

        SceneCombo.ItemsSource = scenes;
        SceneCombo.SelectedItem = scenes.FirstOrDefault(x => string.Equals(x, current, StringComparison.Ordinal));
        CurrentSceneText.Text = string.IsNullOrWhiteSpace(current) ? "OBS did not return a current scene." : current;
        StreamStatusText.Text = stream;
        RecordStatusText.Text = record;
        StartStreamButton.IsEnabled = stream == "Not streaming";
        StopStreamButton.IsEnabled = stream == "Streaming";
        StartRecordButton.IsEnabled = record == "Not recording";
        StopRecordButton.IsEnabled = record == "Recording";
        StatusText.Text = $"Connected to OBS. {scenes.Count} scene(s) found. Status was refreshed from OBS.";
    }

    private async void SwitchSceneButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || SceneCombo.SelectedItem is not string scene) return;
        if (!Confirm($"Switch the active OBS program scene to “{scene}”? If you are live, viewers may see this change.")) return;
        await RunObsActionAsync(async () =>
        {
            await _obs.SwitchSceneAsync(scene);
            await RefreshStatusAsync();
        }, "Scene switch");
    }

    private async void StartRecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Start recording locally in OBS?")) return;
        await RunObsActionAsync(async () => { await _obs.StartRecordingAsync(); await RefreshStatusAsync(); }, "Start recording");
    }

    private async void StopRecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Stop the current OBS recording?")) return;
        await RunObsActionAsync(async () => { await _obs.StopRecordingAsync(); await RefreshStatusAsync(); }, "Stop recording");
    }

    private async void StartStreamButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Start the live broadcast now? Your connected streaming platform may make this public.")) return;
        await RunObsActionAsync(async () => { await _obs.StartStreamingAsync(); await RefreshStatusAsync(); }, "Start stream");
    }

    private async void StopStreamButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Stop the current live broadcast? Viewers may be disconnected.")) return;
        await RunObsActionAsync(async () => { await _obs.StopStreamingAsync(); await RefreshStatusAsync(); }, "Stop stream");
    }

    private bool Confirm(string message)
        => System.Windows.MessageBox.Show(this, message, "AURIX approval required", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private async Task RunObsActionAsync(Func<Task> action, string label)
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            await action();
            StatusText.Text = label + " request completed and OBS status was checked again.";
        }
        catch (Exception ex) { StatusText.Text = label + " failed: " + ex.Message; }
        finally { SetBusy(false); }
    }

    private void SetConnectedControls(bool connected)
    {
        SceneCombo.IsEnabled = connected;
        RefreshButton.IsEnabled = connected;
        SwitchSceneButton.IsEnabled = connected;
        StartRecordButton.IsEnabled = connected;
        StopRecordButton.IsEnabled = connected;
        StartStreamButton.IsEnabled = connected;
        StopStreamButton.IsEnabled = connected;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        if (busy)
        {
            RefreshButton.IsEnabled = false;
            SwitchSceneButton.IsEnabled = false;
            StartRecordButton.IsEnabled = false;
            StopRecordButton.IsEnabled = false;
            StartStreamButton.IsEnabled = false;
            StopStreamButton.IsEnabled = false;
        }
        else if (_obs.IsConnected)
        {
            RefreshButton.IsEnabled = true;
            SwitchSceneButton.IsEnabled = SceneCombo.Items.Count > 0;
            StartRecordButton.IsEnabled = RecordStatusText.Text == "Not recording";
            StopRecordButton.IsEnabled = RecordStatusText.Text == "Recording";
            StartStreamButton.IsEnabled = StreamStatusText.Text == "Not streaming";
            StopStreamButton.IsEnabled = StreamStatusText.Text == "Streaming";
        }
    }

    private async void Window_Closed(object? sender, EventArgs e)
        => await _obs.DisposeAsync();
}
