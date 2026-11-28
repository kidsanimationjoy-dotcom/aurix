using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Aurix.Desktop;

/// <summary>Full-screen AURIX HUD shown only after the wake phrase or an explicit show request.</summary>
public partial class AnimeCompanionWindow : Window
{
    private readonly DispatcherTimer _animationTimer;
    private DateTime _animationStart = DateTime.UtcNow;
    private DateTime _entryStartedAt;
    private bool _isEntering;
    private string _state = "Idle";
    private readonly RotateTransform _outerRotation = new();
    private readonly RotateTransform _middleRotation = new();
    private readonly RotateTransform _innerRotation = new();
    private readonly RotateTransform _coreRotation = new();
    private readonly ScaleTransform _corePulse = new(1, 1);

    public bool HasRequiredInteractionControls =>
        HudRoot is not null && OpenControlCenterButton is not null &&
        HideCharacterButton is not null && HintText is not null;

    public AnimeCompanionWindow()
    {
        InitializeComponent();
        WindowState = WindowState.Maximized;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var motion = new TransformGroup();
        motion.Children.Add(_coreRotation);
        motion.Children.Add(_corePulse);
        RingOuter.RenderTransform = _outerRotation;
        RingMiddle.RenderTransform = _middleRotation;
        RingInner.RenderTransform = _innerRotation;
        RingCore.RenderTransform = motion;

        var imagePath = HudImageAsset.EnsureInstalled();
        if (File.Exists(imagePath))
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(imagePath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            HudBackground.Source = bitmap;
        }

        _animationTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _animationTimer.Tick += AnimateHud;
        Loaded += (_, _) =>
        {
            WindowState = WindowState.Maximized;
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;
        };
        Closed += (_, _) => _animationTimer.Stop();
    }

    public void SetState(string state, string hint)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => SetState(state, hint)));
            return;
        }

        _state = string.IsNullOrWhiteSpace(state) ? "Idle" : state.Trim();
        HintText.Text = string.IsNullOrWhiteSpace(hint)
            ? "SYSTEM ONLINE · READY FOR YOUR COMMAND"
            : hint.Trim().ToUpperInvariant();
        _animationStart = DateTime.UtcNow;

        var arriving = _state.Equals("Arriving", StringComparison.OrdinalIgnoreCase);
        if (!IsVisible || arriving)
        {
            WindowState = WindowState.Maximized;
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;
            Opacity = 0;
            if (!IsVisible)
                Show();
            Activate();
            _entryStartedAt = DateTime.UtcNow;
            _isEntering = true;
        }

        if (!_animationTimer.IsEnabled)
            _animationTimer.Start();
    }

    public void HideCharacter()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(HideCharacter));
            return;
        }

        _animationTimer.Stop();
        Hide();
    }

    private void AnimateHud(object? sender, EventArgs e)
    {
        var elapsed = (DateTime.UtcNow - _animationStart).TotalSeconds;
        var phase = elapsed * Math.PI * 2;
        var listening = _state.Equals("Listening", StringComparison.OrdinalIgnoreCase);
        var thinking = _state.Equals("Thinking", StringComparison.OrdinalIgnoreCase);
        var speaking = _state.Equals("Speaking", StringComparison.OrdinalIgnoreCase);
        var speed = thinking ? 1.65 : speaking ? 1.25 : listening ? 0.8 : 0.55;

        _outerRotation.Angle = (elapsed * 7) % 360;
        _middleRotation.Angle = (elapsed * -13 * speed) % 360;
        _innerRotation.Angle = (elapsed * 22 * speed) % 360;
        _coreRotation.Angle = (elapsed * -34 * speed) % 360;
        var pulse = 1 + Math.Sin(phase * (thinking ? 1.4 : 0.7)) * (speaking ? 0.055 : 0.025);
        _corePulse.ScaleX = pulse;
        _corePulse.ScaleY = pulse;

        if (_isEntering)
        {
            var progress = Math.Clamp((DateTime.UtcNow - _entryStartedAt).TotalMilliseconds / 620d, 0, 1);
            var eased = 1 - Math.Pow(1 - progress, 3);
            Opacity = eased;
            if (progress >= 1)
            {
                Opacity = 1;
                _isEntering = false;
            }
        }
    }

    private void OpenControlCenterButton_Click(object sender, RoutedEventArgs e)
    {
        var controlCenter = System.Windows.Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
        if (controlCenter is null) return;
        controlCenter.Show();
        if (controlCenter.WindowState == WindowState.Minimized)
            controlCenter.WindowState = WindowState.Normal;
        controlCenter.Activate();
    }

    private void HideCharacterButton_Click(object sender, RoutedEventArgs e) => HideCharacter();

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideCharacter();
            e.Handled = true;
        }
    }
}