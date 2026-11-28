using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Aurix.Desktop;

/// <summary>
/// Lightweight, original WPF anime companion renderer. The character is drawn
/// from native vector shapes so the desktop experience works without a model
/// download or a third-party avatar runtime.
/// </summary>
public partial class AnimeCompanionWindow : Window
{
    private readonly DispatcherTimer _animationTimer;
    private readonly TranslateTransform _floatTransform = new();
    private readonly ScaleTransform _leftEyeScale = new(1, 1);
    private readonly ScaleTransform _rightEyeScale = new(1, 1);
    private readonly ScaleTransform _mouthScale = new(1, 1);
    private readonly RotateTransform _rightArmGesture = new();
    private DateTime _animationStart = DateTime.UtcNow;
    private string _state = "Idle";

    public AnimeCompanionWindow()
    {
        InitializeComponent();

        CharacterRoot.RenderTransform = _floatTransform;
        LeftEye.RenderTransform = _leftEyeScale;
        RightEye.RenderTransform = _rightEyeScale;
        Mouth.RenderTransform = _mouthScale;

        _animationTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _animationTimer.Tick += AnimateCharacter;
        Loaded += (_, _) => PositionCharacter();
        Closed += (_, _) => _animationTimer.Stop();
    }

    /// <summary>Moves AURIX into a visible interaction or idle state.</summary>
    public void SetState(string state, string hint)
    {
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

    /// <summary>Hides the character when the desktop companion is being shut down.</summary>
    public void HideCharacter()
    {
        _animationTimer.Stop();
        if (IsVisible)
            Hide();
    }

    private void PositionCharacter()
    {
        // Place the character near the lower-right edge instead of over the
        // centre of the screen. The overlay is click-through and never activates.
        var workArea = SystemParameters.WorkArea;
        Left = Math.Max(workArea.Left, workArea.Right - Width - 18);
        Top = Math.Max(workArea.Top, workArea.Bottom - Height - 24);
    }

    private void AnimateCharacter(object? sender, EventArgs e)
    {
        var elapsed = (DateTime.UtcNow - _animationStart).TotalSeconds;
        var phase = elapsed * Math.PI * 2;
        var isSpeaking = _state.Equals("Speaking", StringComparison.OrdinalIgnoreCase);
        var isThinking = _state.Equals("Thinking", StringComparison.OrdinalIgnoreCase);
        var isSuccess = _state.Equals("Success", StringComparison.OrdinalIgnoreCase);
        var isConcerned = _state.Equals("Concerned", StringComparison.OrdinalIgnoreCase)
            || _state.Equals("Error", StringComparison.OrdinalIgnoreCase);

        // Gentle breathing and floating keep the character alive while idle.
        var breathe = Math.Sin(phase * 0.52);
        _floatTransform.Y = Math.Sin(phase * 0.28) * 2.6 + breathe * 0.7;
        _floatTransform.X = isThinking ? Math.Sin(phase * 0.35) * 1.2 : 0;

        // Blink approximately every few seconds, with a short smooth closure.
        var blinkCycle = elapsed % 4.6;
        var blink = blinkCycle > 4.38
            ? Math.Max(0.08, 1.0 - ((blinkCycle - 4.38) / 0.16))
            : 1.0;
        _leftEyeScale.ScaleY = blink;
        _rightEyeScale.ScaleY = blink;

        // Speaking is coupled to the existing speech lifecycle. This is a
        // speaking-mouth animation, not yet phoneme/viseme-level lip sync.
        var mouthOpen = isSpeaking
            ? 1.0 + Math.Abs(Math.Sin(phase * 2.7)) * 2.8
            : isThinking ? 0.65 : isConcerned ? 0.75 : 1.0;
        _mouthScale.ScaleY = mouthOpen;
        _mouthScale.ScaleX = isSpeaking ? 1.0 + Math.Abs(Math.Sin(phase * 1.8)) * 0.22 : 1.0;

        Aura.Opacity = isThinking
            ? 0.28 + (Math.Sin(phase * 1.4) + 1) * 0.09
            : isSuccess ? 0.34 : 0.20;

        // The design stays composed while listening and uses a subtle celebratory
        // bounce only after the task engine reports a successful result.
        if (isSuccess)
            _floatTransform.Y -= Math.Abs(Math.Sin(phase * 2.0)) * 3.0;
    }
}
