using System.Windows;
using System.Windows.Controls;
using Aurix.Desktop.Services;

namespace Aurix.Desktop;

public partial class StreamStudioWindow : Window
{
    private readonly ObsWebSocketClient _obs = new();
    private bool _busy;
    private bool _refreshingControls;
    private IReadOnlyList<ObsInputInfo> _audioInputs = Array.Empty<ObsInputInfo>();
    private IReadOnlyList<ObsSceneItem> _sceneItems = Array.Empty<ObsSceneItem>();

    public StreamStudioWindow()
    {
        InitializeComponent();
        SetConnectedControls(false);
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
            StatusText.Text = "Connected to OBS. Loading scenes, audio inputs, sources and output status…";
            await RefreshStatusAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not connect to OBS: " + ex.Message;
            try { await _obs.DisconnectAsync(); } catch { }
            SetConnectedControls(false);
            ConnectButton.IsEnabled = true;
            DisconnectButton.IsEnabled = false;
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
            AudioInputNameText.Text = "No input selected";
            AudioMuteStatusText.Text = "Connect OBS and choose an audio input.";
            StudioModeStatusText.Text = "Studio Mode state unknown.";
            SourceStatusText.Text = "Connect OBS to inspect scene sources.";
            SceneCombo.ItemsSource = null;
            SourceSceneCombo.ItemsSource = null;
            AudioInputCombo.ItemsSource = null;
            SourceItemsList.ItemsSource = null;
            _audioInputs = Array.Empty<ObsInputInfo>();
            _sceneItems = Array.Empty<ObsSceneItem>();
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

        _refreshingControls = true;
        try
        {
            SceneCombo.ItemsSource = scenes;
            SceneCombo.SelectedItem = scenes.FirstOrDefault(x =>
                string.Equals(x, current, StringComparison.Ordinal));

            SourceSceneCombo.ItemsSource = scenes;
            var previousSourceScene = SourceSceneCombo.SelectedItem as string;
            SourceSceneCombo.SelectedItem =
                scenes.FirstOrDefault(x => string.Equals(x, previousSourceScene, StringComparison.Ordinal)) ??
                scenes.FirstOrDefault(x => string.Equals(x, current, StringComparison.Ordinal));

            StreamStatusText.Text = stream;
            RecordStatusText.Text = record;
            CurrentSceneText.Text = string.IsNullOrWhiteSpace(current)
                ? "OBS did not return a current scene."
                : current;
        }
        finally { _refreshingControls = false; }

        await RefreshAudioInputsAsync();
        await RefreshSceneItemsAsync();
        await RefreshStudioModeAsync();
        StatusText.Text = $"Connected to OBS. {scenes.Count} scene(s), {_audioInputs.Count} audio input(s). All displayed states were read from OBS.";
        UpdateInteractiveControls();
    }

    private async Task RefreshAudioInputsAsync()
    {
        var previousName = (AudioInputCombo.SelectedItem as ObsInputInfo)?.Name;
        var inputs = await _obs.GetAudioInputsAsync();
        _audioInputs = inputs;

        _refreshingControls = true;
        try
        {
            AudioInputCombo.ItemsSource = inputs;
            AudioInputCombo.DisplayMemberPath = nameof(ObsInputInfo.Name);
            AudioInputCombo.SelectedItem = inputs.FirstOrDefault(item =>
                string.Equals(item.Name, previousName, StringComparison.OrdinalIgnoreCase))
                ?? inputs.FirstOrDefault();
        }
        finally { _refreshingControls = false; }

        if (AudioInputCombo.SelectedItem is ObsInputInfo selected)
            await RefreshAudioMuteStateAsync(selected);
        else
        {
            AudioInputNameText.Text = "No audio inputs found";
            AudioMuteStatusText.Text = "OBS did not expose any supported audio inputs.";
        }
    }

    private async Task RefreshAudioMuteStateAsync(ObsInputInfo input)
    {
        try
        {
            var muted = await _obs.GetInputMuteAsync(input.Name);
            AudioInputNameText.Text = input.Name;
            AudioMuteStatusText.Text = muted
                ? "Muted in OBS. AURIX can unmute this input after confirmation."
                : "Unmuted in OBS. AURIX can mute this input after confirmation.";
            ToggleAudioMuteButton.Content = muted ? "Unmute selected input" : "Mute selected input";
            ToggleAudioMuteButton.IsEnabled = !_busy;
        }
        catch (Exception ex)
        {
            AudioInputNameText.Text = input.Name;
            AudioMuteStatusText.Text = "Could not read mute state: " + ex.Message;
            ToggleAudioMuteButton.IsEnabled = false;
        }
    }

    private async void AudioInputCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_busy || _refreshingControls || AudioInputCombo.SelectedItem is not ObsInputInfo selected)
            return;
        SetBusy(true);
        try { await RefreshAudioMuteStateAsync(selected); }
        finally { SetBusy(false); }
    }

    private async void RefreshAudioButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            await RefreshAudioInputsAsync();
            StatusText.Text = "OBS audio input list and mute state refreshed.";
        }
        catch (Exception ex) { StatusText.Text = "Could not refresh audio inputs: " + ex.Message; }
        finally { SetBusy(false); }
    }

    private async void ToggleAudioMuteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || AudioInputCombo.SelectedItem is not ObsInputInfo input) return;
        await RunObsActionAsync(async () =>
        {
            var currentMuted = await _obs.GetInputMuteAsync(input.Name);
            var requestedMuted = !currentMuted;
            var action = requestedMuted ? "mute" : "unmute";
            if (!Confirm($"Are you sure you want to {action} the OBS audio input “{input.Name}”?"))
                return;

            await _obs.SetInputMuteAsync(input.Name, requestedMuted);
            var checkedState = await _obs.GetInputMuteAsync(input.Name);
            if (checkedState != requestedMuted)
                throw new InvalidOperationException("OBS did not confirm the requested mute state.");

            await RefreshAudioMuteStateAsync(input);
            StatusText.Text = $"OBS confirmed that “{input.Name}” is {(checkedState ? "muted" : "unmuted")}.";
        }, "Audio mute change");
    }

    private async void SwitchSceneButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || SceneCombo.SelectedItem is not string scene) return;
        if (!Confirm($"Switch the active OBS program scene to “{scene}”? If you are live, viewers may see this change.")) return;
        await RunObsActionAsync(async () =>
        {
            await _obs.SwitchSceneAsync(scene);
            await RefreshStatusAsync();
            if (!string.Equals(CurrentSceneText.Text, scene, StringComparison.Ordinal))
                throw new InvalidOperationException("OBS did not confirm the requested program scene.");
        }, "Scene switch");
    }

    private async void StartRecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Start recording locally in OBS using its current recording settings?")) return;
        await RunObsActionAsync(async () =>
        {
            await _obs.StartRecordingAsync();
            await RefreshStatusAsync();
            if (RecordStatusText.Text != "Recording")
                throw new InvalidOperationException("OBS did not confirm that recording started.");
        }, "Start recording");
    }

    private async void StopRecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Stop the current OBS recording?")) return;
        await RunObsActionAsync(async () =>
        {
            await _obs.StopRecordingAsync();
            await RefreshStatusAsync();
            if (RecordStatusText.Text != "Not recording")
                throw new InvalidOperationException("OBS still reports an active recording.");
        }, "Stop recording");
    }

    private async void StartStreamButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Start the live broadcast now? Your connected streaming platform may make this content public.")) return;
        await RunObsActionAsync(async () =>
        {
            await _obs.StartStreamingAsync();
            await RefreshStatusAsync();
            if (StreamStatusText.Text != "Streaming")
                throw new InvalidOperationException("OBS did not confirm that the stream started.");
        }, "Start stream");
    }

    private async void StopStreamButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Stop the current live broadcast? Viewers may be disconnected.")) return;
        await RunObsActionAsync(async () =>
        {
            await _obs.StopStreamingAsync();
            await RefreshStatusAsync();
            if (StreamStatusText.Text != "Not streaming")
                throw new InvalidOperationException("OBS still reports an active stream.");
        }, "Stop stream");
    }

    private async void SourceSceneCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_busy || _refreshingControls || SourceSceneCombo.SelectedItem is not string)
            return;
        SetBusy(true);
        try { await RefreshSceneItemsAsync(); }
        catch (Exception ex) { SourceStatusText.Text = "Could not load scene sources: " + ex.Message; }
        finally { SetBusy(false); }
    }

    private async Task RefreshSceneItemsAsync()
    {
        if (SourceSceneCombo.SelectedItem is not string scene)
        {
            _sceneItems = Array.Empty<ObsSceneItem>();
            SourceItemsList.ItemsSource = null;
            SourceStatusText.Text = "Select a scene to inspect its sources.";
            return;
        }

        var selectedId = (SourceItemsList.SelectedItem as ObsSceneItem)?.Id;
        var items = await _obs.GetSceneItemsAsync(scene);
        _sceneItems = items;

        _refreshingControls = true;
        try
        {
            SourceItemsList.ItemsSource = items;
            SourceItemsList.SelectedItem = items.FirstOrDefault(item => item.Id == selectedId)
                ?? items.FirstOrDefault();
        }
        finally { _refreshingControls = false; }

        SourceStatusText.Text = items.Count == 0
            ? $"No scene sources were returned for “{scene}”."
            : $"{items.Count} source(s) loaded from “{scene}”. Select one to show or hide it.";
        UpdateSourceSelection();
    }

    private void SourceItemsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshingControls)
            UpdateSourceSelection();
    }

    private void UpdateSourceSelection()
    {
        if (SourceItemsList.SelectedItem is not ObsSceneItem selected)
        {
            ToggleSourceButton.IsEnabled = false;
            return;
        }

        ToggleSourceButton.IsEnabled = _obs.IsConnected && !_busy;
        ToggleSourceButton.Content = selected.Enabled ? "Hide selected source" : "Show selected source";
    }

    private async void ToggleSourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || SourceSceneCombo.SelectedItem is not string scene ||
            SourceItemsList.SelectedItem is not ObsSceneItem selected)
            return;

        var refreshed = await _obs.GetSceneItemsAsync(scene);
        var current = refreshed.SingleOrDefault(item => item.Id == selected.Id);
        if (current is null || !string.Equals(current.Name, selected.Name, StringComparison.Ordinal))
        {
            SourceStatusText.Text = "The selected source changed in OBS. Refresh the list before trying again.";
            return;
        }

        var requestedEnabled = !current.Enabled;
        var action = requestedEnabled ? "show" : "hide";
        if (!Confirm($"Are you sure you want to {action} the source “{current.Name}” in scene “{scene}”?"))
            return;

        await RunObsActionAsync(async () =>
        {
            await _obs.SetSceneItemEnabledAsync(scene, current.Id, requestedEnabled);
            await RefreshSceneItemsAsync();
            var after = _sceneItems.SingleOrDefault(item => item.Id == current.Id);
            if (after is null || after.Enabled != requestedEnabled)
                throw new InvalidOperationException("OBS did not confirm the requested source visibility.");
            SourceStatusText.Text = $"OBS confirmed “{current.Name}” is now {(requestedEnabled ? "visible" : "hidden")}.";
        }, "Scene source visibility");
    }

    private async Task RefreshStudioModeAsync()
    {
        var enabled = await _obs.GetStudioModeEnabledAsync();
        _refreshingControls = true;
        try { StudioModeCheckBox.IsChecked = enabled; }
        finally { _refreshingControls = false; }

        StudioModeStatusText.Text = enabled
            ? "Studio Mode is enabled. Preview and program are separate; use the transition button to take the preview live."
            : "Studio Mode is disabled. Enable it in OBS to use preview/program transitions.";
        TransitionButton.IsEnabled = enabled && !_busy;
    }

    private async void StudioModeCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_busy || _refreshingControls || !_obs.IsConnected)
            return;

        var requested = StudioModeCheckBox.IsChecked == true;
        var prompt = requested
            ? "Enable OBS Studio Mode? This changes the OBS preview/program workflow."
            : "Disable OBS Studio Mode? The preview/program workflow will be closed.";
        if (!Confirm(prompt))
        {
            await RefreshStudioModeAsync();
            return;
        }

        await RunObsActionAsync(async () =>
        {
            await _obs.SetStudioModeEnabledAsync(requested);
            await RefreshStudioModeAsync();
            if (StudioModeCheckBox.IsChecked != requested)
                throw new InvalidOperationException("OBS did not confirm the Studio Mode change.");
        }, "Studio Mode change");
    }

    private async void TransitionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || StudioModeCheckBox.IsChecked != true) return;
        if (!Confirm("Take the current OBS preview scene to the live program output? Viewers may see the transition.")) return;

        await RunObsActionAsync(async () =>
        {
            await _obs.TriggerStudioModeTransitionAsync();
            await RefreshStatusAsync();
        }, "Studio Mode transition");
    }

    private bool Confirm(string message)
        => System.Windows.MessageBox.Show(this, message, "AURIX approval required",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private async Task RunObsActionAsync(Func<Task> action, string label)
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            await action();
            StatusText.Text = label + " completed and the OBS state was checked again.";
        }
        catch (Exception ex)
        {
            StatusText.Text = label + " failed: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private void SetConnectedControls(bool connected)
    {
        SceneCombo.IsEnabled = connected;
        SourceSceneCombo.IsEnabled = connected;
        SourceItemsList.IsEnabled = connected;
        AudioInputCombo.IsEnabled = connected;
        RefreshButton.IsEnabled = connected;
        RefreshAudioButton.IsEnabled = connected;
        SwitchSceneButton.IsEnabled = connected && SceneCombo.Items.Count > 0;
        StartRecordButton.IsEnabled = connected;
        StopRecordButton.IsEnabled = connected;
        StartStreamButton.IsEnabled = connected;
        StopStreamButton.IsEnabled = connected;
        StudioModeCheckBox.IsEnabled = connected;
        UpdateSourceSelection();
    }

    private void UpdateInteractiveControls()
    {
        var connected = _obs.IsConnected && !_busy;
        SceneCombo.IsEnabled = connected;
        SourceSceneCombo.IsEnabled = connected;
        SourceItemsList.IsEnabled = connected;
        AudioInputCombo.IsEnabled = connected;
        RefreshButton.IsEnabled = connected;
        RefreshAudioButton.IsEnabled = connected;
        SwitchSceneButton.IsEnabled = connected && SceneCombo.Items.Count > 0;
        StartRecordButton.IsEnabled = connected && RecordStatusText.Text == "Not recording";
        StopRecordButton.IsEnabled = connected && RecordStatusText.Text == "Recording";
        StartStreamButton.IsEnabled = connected && StreamStatusText.Text == "Not streaming";
        StopStreamButton.IsEnabled = connected && StreamStatusText.Text == "Streaming";
        StudioModeCheckBox.IsEnabled = connected;
        TransitionButton.IsEnabled = connected && StudioModeCheckBox.IsChecked == true;
        ToggleAudioMuteButton.IsEnabled = connected && AudioInputCombo.SelectedItem is ObsInputInfo;
        UpdateSourceSelection();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        if (busy)
        {
            RefreshButton.IsEnabled = false;
            RefreshAudioButton.IsEnabled = false;
            SwitchSceneButton.IsEnabled = false;
            StartRecordButton.IsEnabled = false;
            StopRecordButton.IsEnabled = false;
            StartStreamButton.IsEnabled = false;
            StopStreamButton.IsEnabled = false;
            ToggleAudioMuteButton.IsEnabled = false;
            ToggleSourceButton.IsEnabled = false;
            TransitionButton.IsEnabled = false;
            StudioModeCheckBox.IsEnabled = false;
        }
        else
        {
            UpdateInteractiveControls();
        }
    }

    private async void Window_Closed(object? sender, EventArgs e)
        => await _obs.DisposeAsync();
}
