using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Aurix.Desktop;

/// <summary>
/// Renders the character design selected by the AURIX user. The original
/// transparent PNG is embedded in ordered text segments so it ships with the
/// application and does not need a network download.
/// </summary>
public partial class AnimeCompanionWindow : Window
{
    private const int CharacterArtworkSegmentCount = 13;
    private const double CharacterArtworkAspectRatio = 300d / 873d;

    private readonly DispatcherTimer _animationTimer;
    private readonly TranslateTransform _floatTransform = new();
    private readonly ScaleTransform _breathTransform = new(1, 1);
    private readonly RotateTransform _swayTransform = new();
    private readonly TransformGroup _characterTransforms = new();

    private DateTime _animationStart = DateTime.UtcNow;
    private string _state = "Idle";

    public AnimeCompanionWindow()
    {
        InitializeComponent();

        CharacterImage.Source = LoadCharacterArtwork();
        _characterTransforms.Children.Add(_swayTransform);
        _characterTransforms.Children.Add(_breathTransform);
        _characterTransforms.Children.Add(_floatTransform);
        CharacterImage.RenderTransform = _characterTransforms;

        _animationTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _animationTimer.Tick += AnimateCharacter;
        Loaded += (_, _) => PositionCharacter();
        Closed += (_, _) => _animationTimer.Stop();
    }

    /// <summary>Shows the selected character and changes his current reaction.</summary>
    public void SetState(string state, string hint)
    {
        if (IsLoaded && !Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => SetState(state, hint)));
            return;
        }

        _state = string.IsNullOrWhiteSpace(state) ? "Idle" : state.Trim();
        HintText.Text = string.IsNullOrWhiteSpace(hint) ? "Ready when you are" : hint;
        _animationStart = DateTime.UtcNow;

        if (!IsVisible)
        {
            PositionCharacter();
            Show();
        }

        if (!_animationTimer.IsEnabled)
            _animationTimer.Start();
    }

    /// <summary>Stops animation and hides the desktop character.</summary>
    public void HideCharacter()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(HideCharacter));
            return;
        }

        _animationTimer.Stop();
        if (IsVisible)
            Hide();
    }

    private static BitmapImage LoadCharacterArtwork()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var segmentNames = assembly.GetManifestResourceNames()
            .Where(name =>
                name.Contains(".Assets.CharacterData.part-", StringComparison.Ordinal) &&
                name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        if (segmentNames.Length != CharacterArtworkSegmentCount)
        {
            throw new InvalidOperationException(
                $"AURIX character artwork is incomplete. Expected {CharacterArtworkSegmentCount} embedded segments, found {segmentNames.Length}.");
        }

        var encodedImage = new StringBuilder();
        foreach (var resourceName in segmentNames)
        {
            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded character artwork segment: {resourceName}");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            encodedImage.Append(reader.ReadToEnd().Trim());
        }

        byte[] imageBytes;
        try
        {
            imageBytes = Convert.FromBase64String(encodedImage.ToString());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException("The embedded AURIX character artwork data is invalid.", ex);
        }

        if (imageBytes.Length < 8 ||
            imageBytes[0] != 0x89 || imageBytes[1] != 0x50 ||
            imageBytes[2] != 0x4E || imageBytes[3] != 0x47)
        {
            throw new InvalidOperationException("The embedded AURIX character artwork is not a valid PNG image.");
        }

        var image = new BitmapImage();
        using var imageStream = new MemoryStream(imageBytes, writable: false);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = imageStream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void PositionCharacter()
    {
        var workArea = SystemParameters.WorkArea;

        // Scale the same full-body art for shorter displays while retaining its
        // proportions. Keep the whole character and footer inside the work area.
        var imageHeight = Math.Min(693, Math.Max(300, workArea.Height * 0.78));
        CharacterImage.Height = imageHeight;
        CharacterImage.Width = imageHeight * CharacterArtworkAspectRatio;
        Height = imageHeight + 43;
        Width = Math.Max(210, CharacterImage.Width + 32);

        Left = Math.Max(workArea.Left, workArea.Right - Width - 18);
        Top = Math.Max(workArea.Top, workArea.Bottom - Height - 16);
    }

    private void AnimateCharacter(object? sender, EventArgs e)
    {
        var elapsed = (DateTime.UtcNow - _animationStart).TotalSeconds;
        var phase = elapsed * Math.PI * 2;
        var isSpeaking = _state.Equals("Speaking", StringComparison.OrdinalIgnoreCase);
        var isThinking = _state.Equals("Thinking", StringComparison.OrdinalIgnoreCase);
        var isListening = _state.Equals("Listening", StringComparison.OrdinalIgnoreCase);
        var isSuccess = _state.Equals("Success", StringComparison.OrdinalIgnoreCase);
        var isConcerned =
            _state.Equals("Concerned", StringComparison.OrdinalIgnoreCase) ||
            _state.Equals("Error", StringComparison.OrdinalIgnoreCase) ||
            _state.Equals("Confused", StringComparison.OrdinalIgnoreCase);

        // The supplied illustration is a single, flattened pose. These are
        // whole-body movements, not independently rigged facial animation.
        var breathing = Math.Sin(phase * 0.48);
        var floatAmplitude = isThinking ? 4.2 : isListening ? 2.8 : 2.2;
        _floatTransform.Y = Math.Sin(phase * 0.30) * floatAmplitude + breathing * 1.1;
        _floatTransform.X = isThinking ? Math.Sin(phase * 0.34) * 2.2 : 0;

        var breathScale = 1.0 + breathing * (isThinking ? 0.0038 : 0.0024);
        _breathTransform.ScaleX = breathScale;
        _breathTransform.ScaleY = 1.0 + breathing * 0.004;

        var swayAmount = isSpeaking ? 1.0 : isThinking ? 0.65 : 0.3;
        _swayTransform.Angle = Math.Sin(phase * (isSpeaking ? 1.0 : 0.43)) * swayAmount;

        // Reactions are conveyed through the character's movement and aura.
        // Mouth motion is deliberately not advertised as phoneme-level lip-sync.
        Aura.Opacity = isThinking
            ? 0.26 + (Math.Sin(phase * 1.25) + 1) * 0.075
            : isSpeaking ? 0.30 + Math.Abs(Math.Sin(phase * 1.5)) * 0.06
            : isListening ? 0.23
            : isConcerned ? 0.12
            : isSuccess ? 0.34
            : 0.19;

        if (isSuccess)
            _floatTransform.Y -= Math.Abs(Math.Sin(phase * 1.7)) * 5.0;
        else if (isSpeaking)
            _floatTransform.Y -= Math.Abs(Math.Sin(phase * 1.15)) * 1.8;
        else if (isConcerned)
            _swayTransform.Angle *= 0.35;
    }
}
