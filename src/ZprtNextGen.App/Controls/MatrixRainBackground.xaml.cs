using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZprtNextGen.App.Controls;

/// <summary>Полупрозрачный фон «цифровой дождь» в стиле Matrix.</summary>
public partial class MatrixRainBackground : UserControl
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive),
        typeof(bool),
        typeof(MatrixRainBackground),
        new PropertyMetadata(true, OnAnimationPolicyChanged));

    public static readonly DependencyProperty ReduceMotionProperty = DependencyProperty.Register(
        nameof(ReduceMotion),
        typeof(bool),
        typeof(MatrixRainBackground),
        new PropertyMetadata(false, OnAnimationPolicyChanged));

    private const double ColumnStep = 16;
    private const int MaxColumns = 72;
    private const double RainFontSize = 14;
    private const double LineHeight = 16;

    private static readonly char[] GlyphPool =
        "ｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜｦﾝ0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
            .ToCharArray();

    private readonly MatrixRainLayer _layer;
    private readonly DispatcherTimer _timer;
    private readonly Random _random = new();
    private readonly List<RainColumn> _columns = [];
    private readonly Typeface _typeface = new(new System.Windows.Media.FontFamily("MS Gothic"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private bool _staticFrameDrawn;

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public bool ReduceMotion
    {
        get => (bool)GetValue(ReduceMotionProperty);
        set => SetValue(ReduceMotionProperty, value);
    }

    public MatrixRainBackground()
    {
        InitializeComponent();
        _layer = new MatrixRainLayer(DrawFrame);
        RootGrid.Children.Add(_layer);
        RootGrid.Children.Insert(0, new System.Windows.Shapes.Rectangle
        {
            Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x88, 0x05, 0x08, 0x06)),
            IsHitTestVisible = false,
        });

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += OnTick;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
        SizeChanged += OnSizeChanged;
    }

    private static void OnAnimationPolicyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((MatrixRainBackground)d).UpdateTimerState();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        EnsureColumns();
        UpdateTimerState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _timer.Stop();

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateTimerState();

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        EnsureColumns();
        _staticFrameDrawn = false;
        _layer.InvalidateVisual();
    }

    private void UpdateTimerState()
    {
        if (!IsLoaded || !IsVisible || !IsActive)
        {
            _timer.Stop();
            return;
        }

        if (ReduceMotion)
        {
            _timer.Stop();
            if (!_staticFrameDrawn)
            {
                EnsureColumns();
                _layer.InvalidateVisual();
                _staticFrameDrawn = true;
            }

            return;
        }

        _staticFrameDrawn = false;
        EnsureColumns();
        if (!_timer.IsEnabled)
            _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!IsActive || ReduceMotion || ActualHeight <= 0)
            return;

        var height = ActualHeight;
        foreach (var col in _columns)
        {
            col.HeadY += col.Speed;
            if (col.HeadY - col.Length * LineHeight > height)
                ResetColumn(col, startAbove: true);

            if (_random.NextDouble() < 0.02)
                col.Glyphs[_random.Next(col.Glyphs.Length)] = RandomGlyph();
        }

        _layer.InvalidateVisual();
    }

    private void EnsureColumns()
    {
        if (ActualWidth <= 0)
            return;

        var count = Math.Min(MaxColumns, Math.Max(6, (int)(ActualWidth / ColumnStep)));
        while (_columns.Count < count)
            _columns.Add(CreateColumn(startAbove: true));

        while (_columns.Count > count)
            _columns.RemoveAt(_columns.Count - 1);

        for (var i = 0; i < _columns.Count; i++)
            _columns[i].X = i * ColumnStep + ColumnStep * 0.25;
    }

    private RainColumn CreateColumn(bool startAbove)
    {
        var len = _random.Next(8, 22);
        var glyphs = new char[len];
        for (var i = 0; i < len; i++)
            glyphs[i] = RandomGlyph();

        return new RainColumn
        {
            Length = len,
            Glyphs = glyphs,
            Speed = 2.2 + _random.NextDouble() * 3.5,
            HeadY = startAbove ? -_random.NextDouble() * ActualHeight : _random.NextDouble() * ActualHeight,
        };
    }

    private void ResetColumn(RainColumn col, bool startAbove)
    {
        var fresh = CreateColumn(startAbove);
        col.Length = fresh.Length;
        col.Glyphs = fresh.Glyphs;
        col.Speed = fresh.Speed;
        col.HeadY = fresh.HeadY;
    }

    private char RandomGlyph() => GlyphPool[_random.Next(GlyphPool.Length)];

    private void DrawFrame(DrawingContext dc, double width, double height)
    {
        if (width <= 0 || height <= 0 || _columns.Count == 0)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var reduce = ReduceMotion;

        foreach (var col in _columns)
        {
            for (var i = 0; i < col.Length; i++)
            {
                var y = col.HeadY - i * LineHeight;
                if (y < -LineHeight || y > height + LineHeight)
                    continue;

                var fade = i switch
                {
                    0 => 0.34,
                    1 => 0.28,
                    2 => 0.24,
                    _ => Math.Max(0.12, 0.22 - i * 0.012),
                };

                if (reduce)
                    fade *= 0.55;

                var brush = i == 0
                    ? new SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)(fade * 255), 0x00, 0xFF, 0x66))
                    : new SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)(fade * 255), 0x22, 0xC5, 0x5E));

                brush.Freeze();
                var text = new FormattedText(
                    col.Glyphs[i].ToString(),
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    _typeface,
                    RainFontSize,
                    brush,
                    dpi.PixelsPerDip);

                dc.DrawText(text, new System.Windows.Point(col.X, y));
            }
        }
    }

    private sealed class RainColumn
    {
        public double X;
        public double HeadY;
        public double Speed;
        public int Length;
        public char[] Glyphs = [];
    }

    private sealed class MatrixRainLayer : FrameworkElement
    {
        private readonly Action<DrawingContext, double, double> _draw;

        public MatrixRainLayer(Action<DrawingContext, double, double> draw) => _draw = draw;

        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);
            _draw(drawingContext, ActualWidth, ActualHeight);
        }
    }
}