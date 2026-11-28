using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Aurix.Desktop;

/// <summary>
/// Renders the character design selected by the AURIX user. The selected transparent PNG is embedded as a binary assembly resource so it ships with the application and does not need a network download.
/// </summary>
public partial class AnimeCompanionWindow : Window
{
    private const double CharacterArtworkAspectRatio = 2d / 3d;

    private readonly DispatcherTimer _animationTimer;
    private readonly TranslateTransform _floatTransform = new();
    private readonly ScaleTransform _breathTransform = new(1, 1);
    private readonly RotateTransform _swayTransform = new();
    private readonly TransformGroup _characterTransforms = new();

    private DateTime _animationStart = DateTime.UtcNow;
    private string _state = "Idle";

    public sealed record CompanionPosition(double Left, double Top);

    private static string PositionFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AURIX", "companion-position.json");

    public bool HasRequiredInteractionControls =>
        CharacterImage?.Source is not null &&
        DragHandleButton is not null &&
        OpenControlCenterButton is not null &&
        HideCharacterButton is not null;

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
        var resourceName = assembly.GetManifestResourceNames()
            .SingleOrDefault(name => name.EndsWith(
                ".Assets.aurix-character.png",
                StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            throw new InvalidOperationException(
                "The selected AURIX character image is missing from the application package.");
        }

        using var imageStream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                "The selected AURIX character image could not be opened from the application package.");

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
        image.StreamSource = imageStream;
        image.EndInit();

        if (image.PixelWidth < 1 || image.PixelHeight < 1)
        {
            throw new InvalidOperationException(
                "The selected AURIX character image decoded with invalid dimensions.");
        }

        image.Freeze();
        return image;
    }

    private void PositionCharacter()
    {
        var workArea = SystemParameters.WorkArea;

        // Keep the artwork readable on shorter displays and reserve a separate
        // row for the controls instead of covering the character's lower body.
        var imageHeight = Math.Min(432, Math.Max(240, workArea.Height * 0.55));
        CharacterImage.Height = imageHeight;
        CharacterImage.Width = imageHeight * CharacterArtworkAspectRatio;
        Height = imageHeight + 74;
        Width = Math.Max(280, CharacterImage.Width + 32);

        var saved = LoadSavedPosition();
        Left = saved?.Left ?? Math.Max(workArea.Left, workArea.Right - Width - 18);
        Top = saved?.Top ?? Math.Max(workArea.Top, workArea.Bottom - Height - 16);
        ClampToVirtualDesktop();
    }

    private static CompanionPosition? LoadSavedPosition()
    {
        try
        {
            if (!File.Exists(PositionFilePath))
                return null;

            var saved = JsonSerializer.Deserialize<CompanionPosition>(
                File.ReadAllText(PositionFilePath));

            return saved is not null &&
                   double.IsFinite(saved.Left) &&
                   double.IsFinite(saved.Top)
                ? saved
                : null;
        }
        catch
        {
            // A corrupt or inaccessible preference must never prevent AURIX
            // from starting; the default position is used instead.
            return null;
        }
    }

    private void ClampToVirtualDesktop()
    {
        var left = SystemParameters.VirtualScreenLeft;
        var top = SystemParameters.VirtualScreenTop;
        var width = Math.Max(1, SystemParameters.VirtualScreenWidth);
        var height = Math.Max(1, SystemParameters.VirtualScreenHeight);

        Left = Math.Clamp(Left, left, Math.Max(left, left + width - Width));
        Top = Math.Clamp(Top, top, Math.Max(top, top + height - Height));
    }

    private void SavePosition()
    {
        try
        {
            var directory = Path.GetDirectoryName(PositionFilePath)
                ?? throw new InvalidOperationException("AURIX settings folder is unavailable.");
            Directory.CreateDirectory(directory);

            var temporaryPath = PositionFilePath + ".tmp";
            var content = JsonSerializer.Serialize(new CompanionPosition(Left, Top));
            File.WriteAllText(temporaryPath, content);
            File.Move(temporaryPath, PositionFilePath, overwrite: true);
        }
        catch
        {
            HintText.Text = "Moved, but the position could not be saved";
        }
    }

    private void DragHandleButton_PreviewMouseLeftButtonDown(
        object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        try
        {
            DragMove();
            ClampToVirtualDesktop();
            SavePosition();
        }
        catch (InvalidOperationException)
        {
            // Ignore a cancelled drag; the companion remains usable.
        }
    }

    private void DragHandleButton_PreviewKeyDown(
        object sender, System.Windows.Input.KeyEventArgs e)
    {
        const double step = 16;
        var moved = true;

        switch (e.Key)
        {
            case System.Windows.Input.Key.Left:
                Left -= step;
                break;
            case System.Windows.Input.Key.Right:
                Left += step;
                break;
            case System.Windows.Input.Key.Up:
                Top -= step;
                break;
            case System.Windows.Input.Key.Down:
                Top += step;
                break;
            default:
                moved = false;
                break;
        }

        if (!moved)
            return;

        ClampToVirtualDesktop();
        SavePosition();
        HintText.Text = "Position saved";
        e.Handled = true;
    }

    private void OpenControlCenterButton_Click(object sender, RoutedEventArgs e)
    {
        var controlCenter = System.Windows.Application.Current?.MainWindow;
        if (controlCenter is null || ReferenceEquals(controlCenter, this))
            return;

        if (!controlCenter.IsVisible)
            controlCenter.Show();

        if (controlCenter.WindowState == WindowState.Minimized)
            controlCenter.WindowState = WindowState.Normal;

        controlCenter.Activate();
        controlCenter.Focus();
    }

    private void HideCharacterButton_Click(object sender, RoutedEventArgs e)
        => HideCharacter();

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
