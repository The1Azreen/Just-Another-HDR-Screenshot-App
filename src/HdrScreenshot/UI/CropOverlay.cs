using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace HdrScreenshot.UI;

/// <summary>
/// Crop box drawn over the preview <see cref="Image"/>. The selection is kept in image pixels, so it stays put when the
/// window is resized. Drag inside to move it, drag an edge or corner to resize, drag outside it to draw a new one.
/// </summary>
public sealed class CropOverlay : Canvas
{
    private const double HandleSize = 9, Grab = 8;
    private const int MinPixels = 4;

    [Flags]
    private enum Edge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, Move = 16 }

    private readonly Image _target;
    private readonly Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0xA6, 0x05, 0x06, 0x0A)), IsHitTestVisible = false };
    private readonly Rectangle _frame = new() { StrokeThickness = 2, IsHitTestVisible = false };
    private readonly Line[] _thirds = new Line[4];
    private readonly Rectangle[] _handles = new Rectangle[8];
    private readonly Border _sizeLabel;
    private readonly TextBlock _sizeText = new() { Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.Bold };

    private int _imgW, _imgH;
    private Rect _sel;          // image pixels
    private Rect _shown;        // where the image is drawn, in overlay DIPs
    private Edge _drag;
    private Point _dragStart;   // image pixels
    private Rect _dragOrigin;

    /// <summary>Raised on double-click inside the selection.</summary>
    public event Action? ApplyRequested;
    /// <summary>Raised whenever the selection changes.</summary>
    public event Action? SelectionChanged;

    public CropOverlay(Image target)
    {
        _target = target;
        Background = Brushes.Transparent;   // hit-testable everywhere
        Focusable = false;
        ClipToBounds = true;

        var accent = (Brush)Application.Current.Resources["Accent"];
        _frame.Stroke = Brushes.White;
        Children.Add(_dim);
        for (int i = 0; i < _thirds.Length; i++)
        {
            _thirds[i] = new Line { Stroke = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1, IsHitTestVisible = false };
            Children.Add(_thirds[i]);
        }
        Children.Add(_frame);
        for (int i = 0; i < _handles.Length; i++)
        {
            _handles[i] = new Rectangle { Width = HandleSize, Height = HandleSize, Fill = Brushes.White, Stroke = accent, StrokeThickness = 1.5, IsHitTestVisible = false };
            Children.Add(_handles[i]);
        }
        _sizeLabel = new Border
        {
            Background = accent,
            Padding = new Thickness(8, 3, 8, 4),
            Child = _sizeText,
            IsHitTestVisible = false,
        };
        Children.Add(_sizeLabel);

        LayoutUpdated += (_, _) => { if (IsVisible && ShownRect() != _shown) Redraw(); };
    }

    /// <summary>The selection in image pixels, rounded and clamped to the image.</summary>
    public Int32Rect Selection
    {
        get
        {
            int x0 = Math.Clamp((int)Math.Round(_sel.Left), 0, _imgW), y0 = Math.Clamp((int)Math.Round(_sel.Top), 0, _imgH);
            int x1 = Math.Clamp((int)Math.Round(_sel.Right), 0, _imgW), y1 = Math.Clamp((int)Math.Round(_sel.Bottom), 0, _imgH);
            return new Int32Rect(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0));
        }
    }

    public bool IsWholeImage => Selection is { X: 0, Y: 0 } s && s.Width == _imgW && s.Height == _imgH;

    /// <summary>Starts editing an image of the given size with the whole image selected.</summary>
    public void Begin(int width, int height)
    {
        _imgW = width; _imgH = height;
        _sel = new Rect(0, 0, width, height);
        _drag = Edge.None;
        Redraw();
        SelectionChanged?.Invoke();
    }

    public void SelectAll()
    {
        _sel = new Rect(0, 0, _imgW, _imgH);
        Redraw();
        SelectionChanged?.Invoke();
    }

    // ------------------------------------------------------------------ geometry

    private Rect ShownRect()
    {
        if (_target.ActualWidth <= 0 || _target.ActualHeight <= 0 || !_target.IsVisible) return Rect.Empty;
        try { return _target.TransformToVisual(this).TransformBounds(new Rect(0, 0, _target.ActualWidth, _target.ActualHeight)); }
        catch (InvalidOperationException) { return Rect.Empty; }   // not in the same visual tree yet
    }

    private double Scale => _imgW > 0 ? _shown.Width / _imgW : 1;

    private Point ToScreen(Point img) => new(_shown.Left + img.X * Scale, _shown.Top + img.Y * Scale);
    private Point ToImage(Point screen) => new((screen.X - _shown.Left) / Scale, (screen.Y - _shown.Top) / Scale);
    private Rect ToScreen(Rect img) => new(ToScreen(img.TopLeft), ToScreen(img.BottomRight));

    private Edge HitTest(Point p)
    {
        if (_shown.IsEmpty) return Edge.None;
        var r = ToScreen(_sel);
        var outer = r; outer.Inflate(Grab, Grab);
        if (!outer.Contains(p)) return Edge.None;
        var e = Edge.None;
        if (Math.Abs(p.X - r.Left) <= Grab) e |= Edge.Left;
        else if (Math.Abs(p.X - r.Right) <= Grab) e |= Edge.Right;
        if (Math.Abs(p.Y - r.Top) <= Grab) e |= Edge.Top;
        else if (Math.Abs(p.Y - r.Bottom) <= Grab) e |= Edge.Bottom;
        if (e == Edge.None && r.Contains(p)) e = Edge.Move;
        return e;
    }

    private static Cursor CursorFor(Edge e) => e switch
    {
        Edge.Move => Cursors.SizeAll,
        Edge.Left or Edge.Right => Cursors.SizeWE,
        Edge.Top or Edge.Bottom => Cursors.SizeNS,
        Edge.Left | Edge.Top or Edge.Right | Edge.Bottom => Cursors.SizeNWSE,
        Edge.Right | Edge.Top or Edge.Left | Edge.Bottom => Cursors.SizeNESW,
        _ => Cursors.Cross,
    };

    // ------------------------------------------------------------------ mouse

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_shown.IsEmpty) return;
        var p = e.GetPosition(this);
        if (e.ClickCount == 2 && HitTest(p) == Edge.Move) { ApplyRequested?.Invoke(); e.Handled = true; return; }

        _drag = HitTest(p);
        var ip = ToImage(p);
        ip = new Point(Math.Clamp(ip.X, 0, _imgW), Math.Clamp(ip.Y, 0, _imgH));
        if (_drag == Edge.None)
        {
            // Draw a new box from here: behaves like dragging the bottom-right corner of an empty one
            _drag = Edge.Right | Edge.Bottom;
            _sel = new Rect(ip, ip);
        }
        _dragStart = ip;
        _dragOrigin = _sel;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        if (_drag == Edge.None || !IsMouseCaptured) { Cursor = CursorFor(HitTest(p)); return; }

        var ip = ToImage(p);
        double dx = ip.X - _dragStart.X, dy = ip.Y - _dragStart.Y;
        var o = _dragOrigin;

        if (_drag == Edge.Move)
        {
            double x = Math.Clamp(o.X + dx, 0, _imgW - o.Width), y = Math.Clamp(o.Y + dy, 0, _imgH - o.Height);
            _sel = new Rect(Math.Round(x), Math.Round(y), o.Width, o.Height);
        }
        else
        {
            double l = o.Left, t = o.Top, r = o.Right, b = o.Bottom;
            if (_drag.HasFlag(Edge.Left)) l = o.Left + dx;
            if (_drag.HasFlag(Edge.Right)) r = o.Right + dx;
            if (_drag.HasFlag(Edge.Top)) t = o.Top + dy;
            if (_drag.HasFlag(Edge.Bottom)) b = o.Bottom + dy;
            // Dragging past the opposite edge flips the box rather than collapsing it
            if (l > r) (l, r) = (r, l);
            if (t > b) (t, b) = (b, t);
            l = Math.Clamp(Math.Round(l), 0, _imgW); r = Math.Clamp(Math.Round(r), 0, _imgW);
            t = Math.Clamp(Math.Round(t), 0, _imgH); b = Math.Clamp(Math.Round(b), 0, _imgH);
            _sel = new Rect(l, t, r - l, b - t);
        }
        Redraw();
        SelectionChanged?.Invoke();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag == Edge.None) return;
        _drag = Edge.None;
        ReleaseMouseCapture();
        // A click (or a tiny drag) outside the box shouldn't leave a useless 1-pixel crop
        if (_sel.Width < MinPixels || _sel.Height < MinPixels) _sel = _dragOrigin.Width >= MinPixels && _dragOrigin.Height >= MinPixels ? _dragOrigin : new Rect(0, 0, _imgW, _imgH);
        Redraw();
        SelectionChanged?.Invoke();
    }

    // ------------------------------------------------------------------ drawing

    private void Redraw()
    {
        _shown = ShownRect();
        bool show = !_shown.IsEmpty && _imgW > 0;
        foreach (UIElement c in Children) c.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;

        var r = ToScreen(_sel);
        _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(_shown), new RectangleGeometry(r));

        SetLeft(_frame, r.Left - 1); SetTop(_frame, r.Top - 1);
        _frame.Width = r.Width + 2; _frame.Height = r.Height + 2;

        for (int i = 0; i < 2; i++)
        {
            double x = Math.Round(r.Left + r.Width * (i + 1) / 3) + 0.5, y = Math.Round(r.Top + r.Height * (i + 1) / 3) + 0.5;
            Set(_thirds[i], x, r.Top, x, r.Bottom);
            Set(_thirds[i + 2], r.Left, y, r.Right, y);
        }

        double cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
        Point[] pts = { r.TopLeft, new(cx, r.Top), r.TopRight, new(r.Right, cy), r.BottomRight, new(cx, r.Bottom), r.BottomLeft, new(r.Left, cy) };
        bool small = r.Width < HandleSize * 4 || r.Height < HandleSize * 4;   // only corners when it's tiny
        for (int i = 0; i < _handles.Length; i++)
        {
            SetLeft(_handles[i], pts[i].X - HandleSize / 2);
            SetTop(_handles[i], pts[i].Y - HandleSize / 2);
            if (small && i % 2 == 1) _handles[i].Visibility = Visibility.Collapsed;
        }

        var px = Selection;
        _sizeText.Text = $"{px.Width} × {px.Height}";
        _sizeLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var ls = _sizeLabel.DesiredSize;
        double ly = r.Top - ls.Height - 8;
        if (ly < 4) ly = r.Top + 8;
        SetLeft(_sizeLabel, Math.Clamp(r.Left, 4, Math.Max(4, ActualWidth - ls.Width - 4)));
        SetTop(_sizeLabel, Math.Min(ly, Math.Max(4, ActualHeight - ls.Height - 4)));
    }

    private static void Set(Line l, double x1, double y1, double x2, double y2)
    {
        l.X1 = x1; l.Y1 = y1; l.X2 = x2; l.Y2 = y2;
    }
}
