using System.Speech.Synthesis;
using System.Windows;
using Aurix.Desktop.Services;

namespace Aurix.Desktop;

public partial class VoiceSettingsWindow : Window
{
    public sealed record VoiceOption(string VoiceName, string DisplayName, string Gender, string Culture, bool IsNatural);

    private readonly SpeechSynthesizer _previewSynthesizer = new();
    private readonly List<VoiceOption> _voices = new();

    public VoiceSettingsWindow()
    {
        InitializeComponent();
        RateSlider.ValueChanged += (_, _) => RateValueText.Text = ((int)RateSlider.Value).ToString();
        VolumeSlider.ValueChanged += (_, _) => VolumeValueText.Text = ((int)VolumeSlider.Value) + "%";
        Loaded += (_, _) => LoadVoices();
        Closed += (_, _) => _previewSynthesizer.Dispose();
    }

    private void LoadVoices()
    {
        var preferences = SpeechVoiceSettingsStore.Load();
        _voices.Clear();

        foreach (var installed in _previewSynthesizer.GetInstalledVoices().Where(item => item.Enabled && item.VoiceInfo.Gender == VoiceGender.Female))
        {
            var info = installed.VoiceInfo;
            if (!info.Culture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase))
                continue;

            var gender = info.Gender.ToString();
            var natural = info.Name.Contains("Natural", StringComparison.OrdinalIgnoreCase) ||
                          info.Name.Contains("Online", StringComparison.OrdinalIgnoreCase);
            var quality = natural ? "Natural" : "Standard";
            var display = $"{info.Name}  ·  {gender}  ·  {info.Culture.Name}  ·  {quality}";
            _voices.Add(new VoiceOption(info.Name, display, gender, info.Culture.Name, natural));
        }

        var ordered = _voices
            .OrderByDescending(item => item.Gender.Equals("Female", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item => item.IsNatural)
            .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        VoiceCombo.ItemsSource = ordered;
        RateSlider.Value = Math.Clamp(preferences.Rate, -4, 4);
        VolumeSlider.Value = Math.Clamp(preferences.Volume, 0, 100);

        var preferred = ordered.FirstOrDefault(item =>
            item.VoiceName.Equals(preferences.VoiceName, StringComparison.OrdinalIgnoreCase))
            ?? ordered.FirstOrDefault(item =>
                item.Gender.Equals("Female", StringComparison.OrdinalIgnoreCase))
            ?? ordered.FirstOrDefault();

        VoiceCombo.SelectedValue = preferred?.VoiceName;
        VoiceDetailsText.Text = ordered.Length == 0
            ? "No enabled English female Windows speech voices were found. Install an English female voice in Windows Settings → Time & language → Speech."
            : ordered.Any(item => item.IsNatural)
                ? $"{ordered.Length} English female voice(s) are available. Natural/online voices are listed first. Preview before saving."
                : $"{ordered.Length} English female voice(s) are available, but none is marked Natural. Preview before saving; Windows voice quality depends on the voice installed.";

        PreviewButton.IsEnabled = ordered.Length > 0;
        StopPreviewButton.IsEnabled = false;
    }

    private void PreviewButton_Click(object sender, RoutedEventArgs e)
    {
        if (VoiceCombo.SelectedValue is not string voiceName)
            return;

        try
        {
            _previewSynthesizer.SpeakAsyncCancelAll();
            _previewSynthesizer.SelectVoice(voiceName);
            _previewSynthesizer.Rate = (int)RateSlider.Value;
            _previewSynthesizer.Volume = (int)VolumeSlider.Value;
            _previewSynthesizer.SpeakCompleted -= PreviewSynthesizer_SpeakCompleted;
            _previewSynthesizer.SpeakCompleted += PreviewSynthesizer_SpeakCompleted;
            PreviewButton.IsEnabled = false;
            StopPreviewButton.IsEnabled = true;
            PreviewStatusText.Text = "Playing voice preview…";
            _previewSynthesizer.SpeakAsync("Hello. I'm AURIX. I'm ready to help you work through tasks, manage your computer, and keep things moving. I'll explain what I'm doing clearly and tell you when something needs your approval.");
        }
        catch (Exception ex)
        {
            PreviewStatusText.Text = "Voice preview failed: " + ex.Message;
            PreviewButton.IsEnabled = true;
            StopPreviewButton.IsEnabled = false;
        }
    }

    private void PreviewSynthesizer_SpeakCompleted(object? sender, SpeakCompletedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            PreviewButton.IsEnabled = VoiceCombo.SelectedValue is string;
            StopPreviewButton.IsEnabled = false;
            PreviewStatusText.Text = e.Cancelled ? "Preview stopped." : "Preview finished.";
        }));
    }

    private void StopPreviewButton_Click(object sender, RoutedEventArgs e)
    {
        _previewSynthesizer.SpeakAsyncCancelAll();
        PreviewStatusText.Text = "Stopping preview…";
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (VoiceCombo.SelectedValue is not string voiceName)
        {
            System.Windows.MessageBox.Show(this, "Install or select an English voice before saving.", "AURIX Voice Studio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            SpeechVoiceSettingsStore.Save(new SpeechVoicePreferences(
                voiceName, (int)RateSlider.Value, (int)VolumeSlider.Value));
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, "Could not save voice settings: " + ex.Message, "AURIX Voice Studio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _previewSynthesizer.SpeakAsyncCancelAll();
        DialogResult = false;
        Close();
    }
}
