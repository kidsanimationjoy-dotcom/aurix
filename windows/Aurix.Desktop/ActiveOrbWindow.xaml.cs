using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Aurix.Desktop;

public partial class ActiveOrbWindow : Window
{
    private readonly DispatcherTimer _animationTimer;
    private readonly ScaleTransform _coreScale = new(1, 1);
    private readonly RotateTransform _ringRotation = new();
    private readonly RotateTransform _gyroARotation = new();
    private readonly RotateTransform _gyroBRotation = new();
    private readonly ScaleTransform _flowAScale = new(1, 1);
    private readonly RotateTransform _flowARotation = new();
    private readonly TranslateTransform _flowATranslation = new();
    private readonly ScaleTransform _flowBScale = new(1, 1);
    private readonly RotateTransform _flowBRotation = new();
    private readonly TranslateTransform _flowBTranslation = new();
    private DateTime _animationStart = DateTime.UtcNow;
    private string _state = "Idle";
    private string _response = string.Empty;

    public ActiveOrbWindow()
    {
        InitializeComponent();

        Core.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        Core.RenderTransform = _coreScale;

        Ring.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        Ring.RenderTransform = _ringRotation;

        GyroOrbitA.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        GyroOrbitA.RenderTransform = _gyroARotation;
        GyroOrbitB.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        GyroOrbitB.RenderTransform = _gyroBRotation;

        FlowA.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        FlowA.RenderTransform = CreateTransformGroup(_flowARotation, _flowAScale, _flowATranslation);

        FlowB.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        FlowB.RenderTransform = CreateTransformGroup(_flowBRotation, _flowBScale, _flowBTranslation);

        _animationTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _animationTimer.Tick += AnimateOrb;
        Loaded += (_, _) => PositionOrb();
        Closed += (_, _) => _animationTimer.Stop();

        ApplyLayout();
    }

    private static TransformGroup CreateTransformGroup(
        RotateTransform rotation,
        ScaleTransform scale,
        TranslateTransform translation)
    {
        var group = new TransformGroup();
        group.Children.Add(rotation);
        group.Children.Add(scale);
        group.Children.Add(translation);
        return group;
    }

    public void SetState(string state, string hint)
    {
        _state = string.IsNullOrWhiteSpace(state) ? "Idle" : state.Trim();
        StateText.Text = "AURIX";
        HintText.Text = string.IsNullOrWhiteSpace(hint) ? "Say Hey AURIX" : hint;
        _animationStart = DateTime.UtcNow;
        ApplyLayout();

        if (!IsVisible)
            Show();

        if (!_animationTimer.IsEnabled)
            _animationTimer.Start();
    }

    public void SetResponse(string response)
    {
        _response = (response ?? string.Empty).Trim();
        ResponseText.Text = _response;
        ResponseText.Visibility = _response.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ApplyLayout();
        if (!IsVisible && _response.Length > 0)
            Show();
    }

    public void HideOrb()
    {
        _animationTimer.Stop();
        if (IsVisible)
            Hide();
    }

    private void ApplyLayout()
    {
        var compact = _state.Equals("Idle", StringComparison.OrdinalIgnoreCase) &&
                      string.IsNullOrWhiteSpace(_response);
        Width = compact ? 120 : 380;
        Height = 126;
        AnswerPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ResponseText.Visibility = string.IsNullOrWhiteSpace(_response)
            ? Visibility.Collapsed
            : Visibility.Visible;
        PositionOrb();
    }

    private void PositionOrb()
    {
        var workArea = SystemParameters.WorkArea;
        Left = Math.Max(workArea.Left, workArea.Right - Width - 20);
        Top = Math.Max(workArea.Top, workArea.Bottom - Height - 24);
    }

    private void AnimateOrb(object? sender, EventArgs e)
    {
        var elapsed = (DateTime.UtcNow - _animationStart).TotalSeconds;
        var isIdle = _state.Equals("Idle", StringComparison.OrdinalIgnoreCase);
        var isArriving = _state.Equals("Arriving", StringComparison.OrdinalIgnoreCase);
        var speed = _state switch
        {
            "Thinking" => 3.4,
            "Speaking" => 5.0,
            "Arriving" => 4.2,
            "Listening" => 1.35,
            _ => 0.42
        };
        var phase = elapsed * speed * Math.PI * 2;
        var pulse = 1.0 + Math.Sin(phase) * (isIdle ? 0.025 : _state == "Thinking" ? 0.095 : 0.06);

        _coreScale.ScaleX = pulse;
        _coreScale.ScaleY = pulse * (isArriving ? 0.76 : 1.0 + Math.Sin(phase * 0.5) * 0.018);
        OuterGlow.Opacity = 0.24 + (Math.Sin(phase) + 1) * (isIdle ? 0.08 : 0.16);
        Ring.Opacity = isArriving ? 0.18 : 0.45 + (Math.Sin(phase + 1) + 1) * 0.20;
        _ringRotation.Angle = (elapsed * (isIdle ? 12 : _state == "Thinking" ? 48 : 24)) % 360;

        // The idle state is a slow, multi-axis gyroscope. On wake the two
        // orbit lines flatten into the compact liquid-light listening sphere.
        GyroOrbitA.Opacity = isIdle ? 0.58 + (Math.Sin(phase) + 1) * 0.12 : isArriving ? 0.08 : 0.16;
        GyroOrbitB.Opacity = isIdle ? 0.48 + (Math.Cos(phase * 0.8) + 1) * 0.10 : isArriving ? 0.06 : 0.12;
        _gyroARotation.Angle = (elapsed * (isIdle ? 24 : 9)) % 360;
        _gyroBRotation.Angle = (elapsed * (isIdle ? -31 : -11)) % 360;

        _flowAScale.ScaleX = 0.96 + (Math.Sin(phase * 0.73) + 1) * 0.09;
        _flowAScale.ScaleY = 0.90 + (Math.Cos(phase * 0.61) + 1) * 0.10;
        _flowARotation.Angle = Math.Sin(phase * 0.36) * 42;
        _flowATranslation.X = Math.Sin(phase * 0.54) * 7;
        _flowATranslation.Y = Math.Cos(phase * 0.43) * 5;
        FlowA.Opacity = isIdle ? 0.14 : 0.27 + (Math.Sin(phase * 0.6) + 1) * 0.11;

        _flowBScale.ScaleX = 0.92 + (Math.Cos(phase * 0.49) + 1) * 0.12;
        _flowBScale.ScaleY = 0.95 + (Math.Sin(phase * 0.68) + 1) * 0.09;
        _flowBRotation.Angle = Math.Cos(phase * 0.31) * 34;
        _flowBTranslation.X = Math.Cos(phase * 0.46 + 1) * 6;
        _flowBTranslation.Y = Math.Sin(phase * 0.39 + 1) * 6;
        FlowB.Opacity = isIdle ? 0.12 : 0.18 + (Math.Cos(phase * 0.52) + 1) * 0.09;
    }
}
