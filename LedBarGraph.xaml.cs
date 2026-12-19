using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GeniusControl;

public partial class LedBarGraph : UserControl
{
    private readonly List<Border> _segments = new();
    private double _peakValue;
    private DateTime _peakTimestamp = DateTime.MinValue;
    private readonly DispatcherTimer _decayTimer;

    public static readonly DependencyProperty SegmentCountProperty =
        DependencyProperty.Register(nameof(SegmentCount), typeof(int), typeof(LedBarGraph),
            new PropertyMetadata(24, (d, _) => ((LedBarGraph)d).RebuildSegments()));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(LedBarGraph),
            new PropertyMetadata(0.0, (d, _) => ((LedBarGraph)d).UpdateVisuals()));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(LedBarGraph),
            new PropertyMetadata(100.0, (d, _) => ((LedBarGraph)d).UpdateVisuals()));

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(LedBarGraph),
            new PropertyMetadata(0.0, (d, _) => ((LedBarGraph)d).OnValueChanged()));

    public static readonly DependencyProperty WarnRatioProperty =
        DependencyProperty.Register(nameof(WarnRatio), typeof(double), typeof(LedBarGraph),
            new PropertyMetadata(0.65, (d, _) => ((LedBarGraph)d).UpdateVisuals()));

    public static readonly DependencyProperty DangerRatioProperty =
        DependencyProperty.Register(nameof(DangerRatio), typeof(double), typeof(LedBarGraph),
            new PropertyMetadata(0.85, (d, _) => ((LedBarGraph)d).UpdateVisuals()));

    public static readonly DependencyProperty EnablePeakHoldProperty =
        DependencyProperty.Register(nameof(EnablePeakHold), typeof(bool), typeof(LedBarGraph),
            new PropertyMetadata(true));

    public int SegmentCount { get => (int)GetValue(SegmentCountProperty); set => SetValue(SegmentCountProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double WarnRatio { get => (double)GetValue(WarnRatioProperty); set => SetValue(WarnRatioProperty, value); }
    public double DangerRatio { get => (double)GetValue(DangerRatioProperty); set => SetValue(DangerRatioProperty, value); }
    public bool EnablePeakHold { get => (bool)GetValue(EnablePeakHoldProperty); set => SetValue(EnablePeakHoldProperty, value); }

    public LedBarGraph()
    {
        InitializeComponent();
        _peakValue = Minimum;

        _decayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _decayTimer.Tick += (_, _) =>
        {
            if (_peakValue > Value && (DateTime.UtcNow - _peakTimestamp).TotalMilliseconds > 1400)
            {
                double step = (Maximum - Minimum) * 0.04;
                _peakValue = Math.Max(Value, _peakValue - step);
                UpdateVisuals();
            }
        };
        _decayTimer.Start();

        RebuildSegments();
    }

    private void OnValueChanged()
    {
        if (Value >= _peakValue)
        {
            _peakValue = Value;
            _peakTimestamp = DateTime.UtcNow;
        }
        UpdateVisuals();
    }

    private void RebuildSegments()
    {
        SegmentGrid.Children.Clear();
        _segments.Clear();
        SegmentGrid.Columns = Math.Max(1, SegmentCount);

        for (int i = 0; i < SegmentCount; i++)
        {
            var seg = new Border
            {
                Margin = new Thickness(1, 0, 1, 0),
                CornerRadius = new CornerRadius(1),
                Background = new SolidColorBrush(Color.FromRgb(28, 36, 28))
            };
            _segments.Add(seg);
            SegmentGrid.Children.Add(seg);
        }
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        if (_segments.Count == 0 || Maximum <= Minimum) return;

        double pct = Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0.0, 1.0);
        int litCount = (int)Math.Round(pct * _segments.Count);

        double peakPct = Math.Clamp((_peakValue - Minimum) / (Maximum - Minimum), 0.0, 1.0);
        int peakIndex = (int)Math.Round(peakPct * _segments.Count) - 1;

        for (int i = 0; i < _segments.Count; i++)
        {
            double pos = (double)(i + 1) / _segments.Count;
            bool isLit = i < litCount;
            bool isPeakMarker = EnablePeakHold && peakIndex > 0 && i == peakIndex && _peakValue > Minimum;

            Color c;
            if (isPeakMarker)
            {
                c = Color.FromRgb(245, 248, 255); // Crisp White Peak-Hold LED
            }
            else if (pos > DangerRatio)
            {
                c = isLit ? Color.FromRgb(232, 56, 48) : Color.FromRgb(45, 22, 22);     // Red
            }
            else if (pos > WarnRatio)
            {
                c = isLit ? Color.FromRgb(245, 194, 17) : Color.FromRgb(46, 40, 18);    // Amber
            }
            else
            {
                c = isLit ? Color.FromRgb(34, 214, 78) : Color.FromRgb(20, 44, 26);     // Green
            }

            _segments[i].Background = new SolidColorBrush(c);
        }
    }
}
