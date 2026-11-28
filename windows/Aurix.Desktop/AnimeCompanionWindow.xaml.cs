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
    private readonly RotateTransform _leftBrowRotation = new();
    private readonly RotateTransform _rightBrowRotation = new();
    private readonly TranslateTransform _leftIrisOffset = new();
    private readonly TranslateTransform _rightIrisOffset = new();
    private readonly TranslateTransform _leftPupilOffset = new();
    private readonly TranslateTransform _rightPupilOffset = new();
    private readonly TranslateTransform _leftGlintOffset = new();
    private readonly TranslateTransform _rightGlintOffset = new();
    private DateTime _animationStart = DateTime.UtcNow;
    private string _state = "Idle";

    public AnimeCompanionWindow()
    {
        InitializeComponent();

        CharacterRoot.RenderTransform = _floatTransform;
        LeftEye.RenderTransform = _leftEyeScale;
        RightEye.RenderTransform = _rightEyeScale;
        Mouth.RenderTransform = _mouthScale;
        RightSleeve.RenderTransformOrigin = new System.Windows.Point(0.08, 0.12);
        RightSleeve.RenderTransform = _rightArmGesture;
        LeftBrow.RenderTransform = _leftBrowRotation;
        RightBrow.RenderTransform = _rightBrowRotation;
        LeftIris.RenderTransform = _leftIrisOffset;
        RightIris.RenderTransform = _rightIrisOffset;
        LeftPupil.RenderTransform = _leftPupilOffset;
        RightPupil.RenderTransform = _rightPupilOffset;
        LeftEyeGlint.RenderTransform = _leftGlintOffset;
        RightEyeGlint.RenderTransform = _rightGlintOffset;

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
        var isListening = _state.Equals("Listening", StringComparison.OrdinalIgnoreCase);
        var isSuccess = _state.Equals("Success", StringComparison.OrdinalIgnoreCase);
        var isConcerned = _state.Equals("Concerned", StringComparison.OrdinalIgnoreCase)
            || _state.Equals("Error", StringComparison.OrdinalIgnoreCase)
            || _state.Equals("Confused", StringComparison.OrdinalIgnoreCase);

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

        // Small gaze shifts and brow poses give listening, planning and error
        // states distinct reactions without introducing a random idle twitch.
        var gazeX = isListening ? 0.9 : isThinking ? -0.7 : isSpeaking ? Math.Sin(phase * 0.45) * 0.7 : 0;
        var gazeY = isThinking ? -1.0 : isConcerned ? 0.6 : 0;
        _leftIrisOffset.X = gazeX;
        _rightIrisOffset.X = gazeX;
        _leftIrisOffset.Y = gazeY;
        _rightIrisOffset.Y = gazeY;
        _leftPupilOffset.X = gazeX;
        _rightPupilOffset.X = gazeX;
        _leftPupilOffset.Y = gazeY;
        _rightPupilOffset.Y = gazeY;
        _leftGlintOffset.X = gazeX;
        _rightGlintOffset.X = gazeX;
        _leftGlintOffset.Y = gazeY;
        _rightGlintOffset.Y = gazeY;

        // Hide the iris details during the brief closure so blinking reads as
        // one coordinated eye movement rather than floating pupils.
        var eyeDetailOpacity = blink < 0.4 ? 0.12 : 1.0;
        LeftIris.Opacity = eyeDetailOpacity;
        RightIris.Opacity = eyeDetailOpacity;
        LeftPupil.Opacity = eyeDetailOpacity;
        RightPupil.Opacity = eyeDetailOpacity;
        LeftEyeGlint.Opacity = eyeDetailOpacity;
        RightEyeGlint.Opacity = eyeDetailOpacity;
        var browTilt = isConcerned ? 10 : isThinking ? -6 : isSuccess ? -5 : 0;
        _leftBrowRotation.Angle = browTilt;
        _rightBrowRotation.Angle = -browTilt;
        _rightArmGesture.Angle = isSpeaking
            ? Math.Sin(phase * 1.4) * 5
            : isSuccess ? -12 + Math.Sin(phase * 2.0) * 5
            : isThinking ? Math.Sin(phase * 0.6) * 1.5
            : 0;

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
