using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Aurix.Desktop;

/// <summary>
/// Renders an original layered vector companion. Facial features and limbs have independent transforms; the control strip remains interactive.
/// </summary>
public partial class AnimeCompanionWindow : Window
{
    private readonly DispatcherTimer _animationTimer;
    private readonly DispatcherTimer _roamingTimer;
    private readonly TranslateTransform _floatTransform = new();
    private readonly ScaleTransform _breathTransform = new(1, 1);
    private readonly RotateTransform _swayTransform = new();
    private readonly RotateTransform _headTransform = new();
    private readonly RotateTransform _leftArmTransform = new();
    private readonly RotateTransform _rightArmTransform = new();
    private readonly RotateTransform _leftLegTransform = new();
    private readonly RotateTransform _rightLegTransform = new();
    private readonly ScaleTransform _leftEyeTransform = new(1, 1);
    private readonly ScaleTransform _rightEyeTransform = new(1, 1);
    private readonly ScaleTransform _mouthTransform = new(1, 1);
    private readonly TransformGroup _characterTransforms = new();

    private DateTime _animationStart = DateTime.UtcNow;
    private DateTime _entryStartedAt = DateTime.MinValue;
    private double _entryTargetTop;
    private bool _isEntering;
    private bool _hasPositioned;
    private string _state = "Idle";
    private DateTime _lastRoamingFrame = DateTime.UtcNow;
    private bool _roamingEnabled = true;
    private IReadOnlyList<CompanionRoamingPoint> _roamingWaypoints = Array.Empty<CompanionRoamingPoint>();
    private int _roamingWaypointIndex = -1;
    private System.Windows.Point _roamingTarget;

    public sealed record CompanionPosition(double Left, double Top, bool? RoamingEnabled = null);

    private static string PositionFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AURIX", "companion-position.json");

    public bool HasRequiredInteractionControls =>
        CharacterRig is not null && CharacterRig.Children.Count > 0 &&
        DragHandleButton is not null &&
        OpenControlCenterButton is not null &&
        HideCharacterButton is not null &&
        RoamCharacterButton is not null;

    public AnimeCompanionWindow()
    {
        InitializeComponent();

        _characterTransforms.Children.Add(_swayTransform);
        _characterTransforms.Children.Add(_breathTransform);
        _characterTransforms.Children.Add(_floatTransform);
        CharacterRig.RenderTransform = _characterTransforms;
        HeadRig.RenderTransform = _headTransform;
        ArmLeftRig.RenderTransform = _leftArmTransform;
        ArmRightRig.RenderTransform = _rightArmTransform;
        LegLeftRig.RenderTransform = _leftLegTransform;
        LegRightRig.RenderTransform = _rightLegTransform;
        EyeLeft.RenderTransform = _leftEyeTransform;
        EyeRight.RenderTransform = _rightEyeTransform;
        Mouth.RenderTransform = _mouthTransform;

        _animationTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _animationTimer.Tick += AnimateCharacter;
        _roamingTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(13)
        };
        _roamingTimer.Tick += (_, _) => AdvanceRoamingWaypoint();
        Loaded += (_, _) =>
        {
            if (!_hasPositioned)
                PositionCharacter();
            _lastRoamingFrame = DateTime.UtcNow;
            if (_roamingEnabled)
                _roamingTimer.Start();
        };
        Closed += (_, _) =>
        {
            _animationTimer.Stop();
            _roamingTimer.Stop();
        };
    }

    /// <summary>Shows the desktop companion and changes its current reaction.</summary>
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

        var isArrival = _state.Equals("Arriving", StringComparison.OrdinalIgnoreCase);
        if (!IsVisible || isArrival)
        {
            PositionCharacter();
            _entryTargetTop = Top;
            Top = SystemParameters.WorkArea.Top - Height - 12;
            if (!IsVisible)
                Show();
            _entryStartedAt = DateTime.UtcNow;
            _isEntering = true;
        }

        if (!_animationTimer.IsEnabled)
            _animationTimer.Start();

        if (_roamingEnabled && !_roamingTimer.IsEnabled)
        {
            _lastRoamingFrame = DateTime.UtcNow;
            _roamingTimer.Start();
        }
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
        _roamingTimer.Stop();
        if (IsVisible)
            Hide();
    }

    private void PositionCharacter()
    {
        var workArea = SystemParameters.WorkArea;

        // Keep the artwork readable on shorter displays and reserve a separate
        // row for the controls instead of covering the character's lower body.
        var characterHeight = Math.Min(180, Math.Max(150, workArea.Height * 0.22));
        CharacterRig.Height = characterHeight;
        CharacterRig.Width = characterHeight * (150d / 180d);
        Height = characterHeight + 74;
        Width = Math.Max(300, CharacterRig.Width + 64);

        var saved = LoadSavedPosition();
        _roamingEnabled = saved?.RoamingEnabled ?? true;
        Left = saved?.Left ?? Math.Max(workArea.Left, workArea.Right - Width - 18);
        Top = saved?.Top ?? Math.Max(workArea.Top, workArea.Bottom - Height - 16);
        ClampToVirtualDesktop();
        _roamingWaypoints = CompanionRoamingPolicy.CreateWaypoints(
            workArea.Left, workArea.Top, workArea.Width, workArea.Height,
            Width, Height, margin: 14);
        _roamingWaypointIndex = FindNearestRoamingWaypoint();
        _roamingTarget = new System.Windows.Point(Left, Top);
        UpdateRoamingButton();
        _hasPositioned = true;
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
            var content = JsonSerializer.Serialize(new CompanionPosition(Left, Top, _roamingEnabled));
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
            _roamingTarget = new System.Windows.Point(Left, Top);
            _roamingWaypointIndex = FindNearestRoamingWaypoint();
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
        _roamingTarget = new System.Windows.Point(Left, Top);
        _roamingWaypointIndex = FindNearestRoamingWaypoint();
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

    private void RoamCharacterButton_Click(object sender, RoutedEventArgs e)
    {
        _roamingEnabled = !_roamingEnabled;
        UpdateRoamingButton();

        if (_roamingEnabled)
        {
            _lastRoamingFrame = DateTime.UtcNow;
            if (!_roamingTimer.IsEnabled)
                _roamingTimer.Start();
            AdvanceRoamingWaypoint();
            HintText.Text = "Roaming around your desktop";
        }
        else
        {
            _roamingTimer.Stop();
            _roamingTarget = new System.Windows.Point(Left, Top);
            HintText.Text = "Roaming paused";
        }

        SavePosition();
    }

    private void UpdateRoamingButton()
    {
        if (RoamCharacterButton is null)
            return;

        RoamCharacterButton.Content = _roamingEnabled ? "PAUSE" : "ROAM";
        RoamCharacterButton.ToolTip = _roamingEnabled
            ? "Pause automatic desktop roaming"
            : "Resume automatic desktop roaming";
    }

    private int FindNearestRoamingWaypoint()
    {
        if (_roamingWaypoints.Count == 0)
            return -1;

        var nearestIndex = 0;
        var nearestDistance = double.MaxValue;
        for (var index = 0; index < _roamingWaypoints.Count; index++)
        {
            var waypoint = _roamingWaypoints[index];
            var dx = waypoint.Left - Left;
            var dy = waypoint.Top - Top;
            var distance = (dx * dx) + (dy * dy);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestIndex = index;
            }
        }
        return nearestIndex;
    }

    private void AdvanceRoamingWaypoint()
    {
        if (!_roamingEnabled || !IsVisible ||
            !_state.Equals("Idle", StringComparison.OrdinalIgnoreCase) ||
            _roamingWaypoints.Count == 0)
            return;

        _roamingWaypointIndex = (_roamingWaypointIndex + 1) % _roamingWaypoints.Count;
        var next = _roamingWaypoints[_roamingWaypointIndex];
        _roamingTarget = new System.Windows.Point(next.Left, next.Top);
        HintText.Text = "Roaming around your desktop";
        _lastRoamingFrame = DateTime.UtcNow;
    }

    private void MoveTowardRoamingTarget()
    {
        var now = DateTime.UtcNow;
        var deltaSeconds = Math.Clamp((now - _lastRoamingFrame).TotalSeconds, 0, 0.15);
        _lastRoamingFrame = now;
        if (!_roamingEnabled || !IsVisible ||
            !_state.Equals("Idle", StringComparison.OrdinalIgnoreCase) || deltaSeconds <= 0)
            return;

        var easing = 1 - Math.Exp(-deltaSeconds / 3.8);
        var dx = _roamingTarget.X - Left;
        var dy = _roamingTarget.Y - Top;
        if (Math.Abs(dx) < 1.0 && Math.Abs(dy) < 1.0)
        {
            Left = _roamingTarget.X;
            Top = _roamingTarget.Y;
            return;
        }

        Left += dx * easing;
        Top += dy * easing;
        ClampToVirtualDesktop();
    }

    private void UpdateGaze()
    {
        try
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            var cursorInWindow = PointFromScreen(new System.Windows.Point(cursor.X, cursor.Y));
            var faceCenter = CharacterRig.TranslatePoint(
                new System.Windows.Point(CharacterRig.Width / 2, CharacterRig.Height * 0.36), this);
            var gazeX = Math.Clamp((cursorInWindow.X - faceCenter.X) / Math.Max(1, Width * 0.45), -1, 1);
            var gazeY = Math.Clamp((cursorInWindow.Y - faceCenter.Y) / Math.Max(1, Height * 0.45), -1, 1);

            Canvas.SetLeft(PupilLeft, 22.0 + gazeX * 1.5);
            Canvas.SetLeft(PupilRight, 44.0 + gazeX * 1.5);
            Canvas.SetTop(PupilLeft, 42.0 + gazeY * 1.0);
            Canvas.SetTop(PupilRight, 42.0 + gazeY * 1.0);
        }
        catch (InvalidOperationException)
        {
            // The companion can still animate normally while WPF is reconnecting to the desktop.
        }
    }

    private void AnimateCharacter(object? sender, EventArgs e)
    {
        if (_isEntering)
        {
            var progress = Math.Clamp((DateTime.UtcNow - _entryStartedAt).TotalMilliseconds / 720.0, 0, 1);
            var eased = 1 - Math.Pow(1 - progress, 3);
            var startTop = SystemParameters.WorkArea.Top - Height - 12;
            Top = startTop + (_entryTargetTop - startTop) * eased;
            if (progress >= 1)
            {
                Top = _entryTargetTop;
                _isEntering = false;
            }
        }

        MoveTowardRoamingTarget();
        UpdateGaze();
        var elapsed = (DateTime.UtcNow - _animationStart).TotalSeconds;
        var phase = elapsed * Math.PI * 2;
        var isSpeaking = _state.Equals("Speaking", StringComparison.OrdinalIgnoreCase);
        var isArriving = _state.Equals("Arriving", StringComparison.OrdinalIgnoreCase);
        var isThinking = _state.Equals("Thinking", StringComparison.OrdinalIgnoreCase);
        var isListening = _state.Equals("Listening", StringComparison.OrdinalIgnoreCase);
        var isSuccess = _state.Equals("Success", StringComparison.OrdinalIgnoreCase);
        var isConcerned =
            _state.Equals("Concerned", StringComparison.OrdinalIgnoreCase) ||
            _state.Equals("Error", StringComparison.OrdinalIgnoreCase) ||
            _state.Equals("Confused", StringComparison.OrdinalIgnoreCase);

        var breathing = Math.Sin(phase * 0.48);
        var floatAmplitude = isThinking ? 4.2 : isListening ? 2.8 : 2.2;
        _floatTransform.Y = Math.Sin(phase * 0.30) * floatAmplitude + breathing * 1.1;
        _floatTransform.X = isThinking ? Math.Sin(phase * 0.34) * 2.2 : 0;

        var breathScale = 1.0 + breathing * (isThinking ? 0.0038 : 0.0024);
        _breathTransform.ScaleX = breathScale;
        _breathTransform.ScaleY = 1.0 + breathing * 0.004;

        var swayAmount = isSpeaking ? 1.0 : isThinking ? 0.65 : 0.3;
        _swayTransform.Angle = Math.Sin(phase * (isSpeaking ? 1.0 : 0.43)) * swayAmount;

        // Independent rig controls: head gaze, arm gestures, walking legs,
        // blinking eyes and speech-synchronised mouth movement.
        _headTransform.Angle = isThinking
            ? 5 + Math.Sin(phase * 0.22) * 2
            : isListening ? Math.Sin(phase * 0.30) * 3 : Math.Sin(phase * 0.18) * 1.2;

        _leftArmTransform.Angle = isSpeaking
            ? -12 + Math.Sin(phase * 1.35) * 15
            : isListening ? -7 : isThinking ? -3 : Math.Sin(phase * 0.45) * 2;
        _rightArmTransform.Angle = isSpeaking
            ? 10 + Math.Sin(phase * 1.35 + 1.1) * 17
            : isThinking ? 15 : isListening ? 5 : Math.Sin(phase * 0.45 + 1) * 2;

        var isWalking = _roamingEnabled &&
            _state.Equals("Idle", StringComparison.OrdinalIgnoreCase) &&
            (Math.Abs(_roamingTarget.X - Left) > 3 || Math.Abs(_roamingTarget.Y - Top) > 3);
        var walkSwing = isWalking ? Math.Sin(phase * 2.2) * 17 : 0;
        _leftLegTransform.Angle = walkSwing;
        _rightLegTransform.Angle = -walkSwing;

        var blinkPhase = elapsed % 4.6;
        var eyeOpen = blinkPhase < 0.14 ? 0.12 : 1.0;
        _leftEyeTransform.ScaleY = eyeOpen;
        _rightEyeTransform.ScaleY = eyeOpen;
        _mouthTransform.ScaleY = isSpeaking
            ? 0.55 + Math.Abs(Math.Sin(phase * 3.1)) * 0.9
            : 0.28;

        // Reactions are conveyed through the character's movement and aura.
        // Mouth motion is deliberately not advertised as phoneme-level lip-sync.
        Aura.Opacity = isThinking
            ? 0.26 + (Math.Sin(phase * 1.25) + 1) * 0.075
            : isSpeaking ? 0.30 + Math.Abs(Math.Sin(phase * 1.5)) * 0.06
            : isListening ? 0.23
            : isConcerned ? 0.12
            : isSuccess ? 0.34
            : isArriving ? 0.38
            : 0.19;

        if (isSuccess)
            _floatTransform.Y -= Math.Abs(Math.Sin(phase * 1.7)) * 5.0;
        else if (isSpeaking)
            _floatTransform.Y -= Math.Abs(Math.Sin(phase * 1.15)) * 1.8;
        else if (isConcerned)
            _swayTransform.Angle *= 0.35;
    }
}
