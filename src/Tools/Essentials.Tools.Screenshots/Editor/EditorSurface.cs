using System.Collections.Immutable;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Essentials.Tools.Screenshots;

public enum EditTool { Select, Arrow, Line, Rectangle, Ellipse, Pen, Highlighter, Text, Number, Hide, Crop }

/// <summary>Shows the picture and turns mouse actions into marks.</summary>
public sealed class EditorSurface : Canvas
{
    private const double HandleSize = 9;
    private const int SmallestCrop = 4;

    private static readonly Brush HandleFill = Brushes.White;
    private static readonly Brush CropShade = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));

    private Shot _shot = null!;
    private History<EditorState> _history = null!;
    private EditorState? _preview;
    private PixelRect _crop;
    private EditTool _tool = EditTool.Select;
    private int _selected = -1;
    private double _zoom = 1;
    private Drag? _drag;
    private TextBox? _textBox;
    private Action? _finishText;

    /// <summary>A mouse drag in progress. Move gets the pointer in picture pixels.</summary>
    private sealed record Drag(Action<Point> Move, Action Finish);

    public EditorSurface()
    {
        Focusable = true;
        FocusVisualStyle = null;
        Background = Brushes.Transparent;
    }

    /// <summary>The picture, the marks, the selection or the zoom changed.</summary>
    public event Action? Changed;

    /// <summary>1 for a normal screen, 1.5 for one at 150%. Keeps marks the same visible size.</summary>
    public double Unit { get; private set; } = 1;
    public Color Colour { get; private set; } = Colors.Red;
    public bool Filled { get; set; }
    public HideStyle HideStyle { get; private set; }
    public int SizeStep { get; private set; } = 3;

    public EditorState State => _history.Current;
    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;
    public Annotation? Selected => _selected >= 0 && _selected < State.Marks.Length ? State.Marks[_selected] : null;
    public PixelRect CropDraft => _crop;
    public double Zoom => _zoom;
    public bool IsTyping => _textBox is not null;

    /// <summary>Gives the keyboard back to the picture, or to the text being typed on it.</summary>
    public void TakeFocus() => (_textBox ?? (UIElement)this).Focus();

    /// <summary>The part of the picture on show. Cropping shows all of it, so an earlier crop can grow again.</summary>
    public PixelRect View => _tool == EditTool.Crop ? _shot.Bounds : State.Crop;

    public EditTool Tool
    {
        get => _tool;
        set
        {
            FinishText();
            if (_tool == value) return;
            CancelDrag();
            _tool = value;
            if (value is not EditTool.Select) _selected = -1;
            _crop = State.Crop;
            Cursor = value switch
            {
                EditTool.Select => Cursors.Arrow,
                EditTool.Text => Cursors.IBeam,
                _ => Cursors.Cross,
            };
            Refresh();
        }
    }

    public void Load(Shot shot, double unit)
    {
        _shot = shot;
        Unit = unit;
        _history = new History<EditorState>(new EditorState(shot.Bounds, []));
        _crop = shot.Bounds;
        Refresh();
    }

    // ---- Zoom ----

    /// <summary>Screen units per picture pixel. At 100% one picture pixel is one screen pixel.</summary>
    private double Scale => _zoom / VisualTreeHelper.GetDpi(this).DpiScaleX;

    public void SetZoom(double zoom)
    {
        FinishText();
        _zoom = Math.Clamp(zoom, 0.05, 16);
        Refresh();
    }

    public Point ToPicture(Point position) => new(position.X / Scale + View.X, position.Y / Scale + View.Y);

    public Point FromPicture(Point point) => new((point.X - View.X) * Scale, (point.Y - View.Y) * Scale);

    private void Refresh()
    {
        Width = View.Width * Scale;
        Height = View.Height * Scale;
        InvalidateVisual();
        Changed?.Invoke();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_shot is not null) Refresh();
    }

    // ---- Changes ----

    private void Commit(EditorState state, string? step = null)
    {
        _preview = null;
        _history.Push(state, step);
        Refresh();
    }

    public void Undo()
    {
        if (_textBox is not null || _drag is not null || !_history.Undo()) return;
        AfterHistory();
    }

    public void Redo()
    {
        if (_textBox is not null || _drag is not null || !_history.Redo()) return;
        AfterHistory();
    }

    private void AfterHistory()
    {
        _selected = -1;
        _crop = State.Crop;
        Refresh();
    }

    public void EndStep() => _history.EndStep();

    public void DeleteSelected()
    {
        if (Selected is null || _drag is not null) return;
        var marks = State.Marks.RemoveAt(_selected);
        _selected = -1;
        Commit(State with { Marks = marks });
    }

    public void NudgeSelected(Vector by)
    {
        if (Selected is not { } mark || _drag is not null) return;
        Commit(State with { Marks = State.Marks.SetItem(_selected, mark.MovedBy(by)) }, "nudge" + _selected);
    }

    public void ClearSelection()
    {
        _selected = -1;
        Refresh();
    }

    public void SetColour(Color colour)
    {
        Colour = colour;
        if (_textBox is not null) _textBox.Foreground = new SolidColorBrush(colour);
        ChangeSelected(mark => mark with { Colour = colour }, null);
    }

    public void SetSizeStep(int step)
    {
        SizeStep = step;
        if (_textBox is not null) _textBox.FontSize = SizeFor(EditTool.Text) * Scale;
        ChangeSelected(mark => mark with { Size = SizeFor(ToolOf(mark)) }, "size" + _selected);
    }

    public void SetFilled(bool filled)
    {
        Filled = filled;
        ChangeSelected(mark => mark is ShapeAnnotation shape ? shape with { Filled = filled } : mark, null);
    }

    public void SetHideStyle(HideStyle style)
    {
        HideStyle = style;
        ChangeSelected(mark => mark is HideAnnotation hide ? hide with { Style = style } : mark, null);
    }

    private void ChangeSelected(Func<Annotation, Annotation> change, string? step)
    {
        if (Selected is not { } mark) return;
        var changed = change(mark);
        if (changed != mark) Commit(State with { Marks = State.Marks.SetItem(_selected, changed) }, step);
    }

    /// <summary>The slider goes from 1 to 10. What that means in pixels depends on the tool.</summary>
    private double SizeFor(EditTool tool) => Unit * tool switch
    {
        EditTool.Text => 10 + SizeStep * 5,
        EditTool.Number => 8 + SizeStep * 3,
        EditTool.Hide => 4 + SizeStep * 3,
        _ => 1 + SizeStep,
    };

    /// <summary>The slider position that gives a mark its present size.</summary>
    public int StepOf(Annotation mark)
    {
        var size = mark.Size / Unit;
        return Math.Clamp((int)Math.Round(ToolOf(mark) switch
        {
            EditTool.Text => (size - 10) / 5,
            EditTool.Number => (size - 8) / 3,
            EditTool.Hide => (size - 4) / 3,
            _ => size - 1,
        }), 1, 10);
    }

    public static EditTool ToolOf(Annotation mark) => mark switch
    {
        ArrowAnnotation => EditTool.Arrow,
        LineAnnotation => EditTool.Line,
        ShapeAnnotation { Round: true } => EditTool.Ellipse,
        ShapeAnnotation => EditTool.Rectangle,
        StrokeAnnotation { Highlight: true } => EditTool.Highlighter,
        StrokeAnnotation => EditTool.Pen,
        TextAnnotation => EditTool.Text,
        NumberAnnotation => EditTool.Number,
        _ => EditTool.Hide,
    };

    /// <summary>Follows the selected mark, so the options bar shows what it looks like.</summary>
    private void Select(int index)
    {
        _selected = index;
        if (Selected is { } mark)
        {
            Colour = mark.Colour;
            SizeStep = StepOf(mark);
            if (mark is ShapeAnnotation shape) Filled = shape.Filled;
            if (mark is HideAnnotation hide) HideStyle = hide.Style;
        }
        Refresh();
    }

    // ---- Crop ----

    public void ApplyCrop()
    {
        if (_tool != EditTool.Crop || _drag is not null) return;
        if (_crop != State.Crop) Commit(State with { Crop = _crop });
    }

    public void ResetCrop()
    {
        _crop = _shot.Bounds;
        Refresh();
    }

    private void StartCrop(Point at)
    {
        var before = _crop;
        var box = ToRect(before);
        var handle = HandleAt(Boxes.Handles(box), at);
        if (handle >= 0)
            _drag = new Drag(to => SetCrop(Boxes.Drag(box, handle, to), before), () => { });
        else if (before != _shot.Bounds && box.Contains(at))
            _drag = new Drag(to =>
            {
                _crop = before.Offset((int)Math.Round(to.X - at.X), (int)Math.Round(to.Y - at.Y)).MoveInside(_shot.Bounds);
            }, () => { });
        else
            _drag = new Drag(to => SetCrop((at, to), before), () => { });
    }

    private void SetCrop((Point Start, Point End) corners, PixelRect before)
    {
        var area = PixelRect.Round(corners.Start.X, corners.Start.Y, corners.End.X, corners.End.Y).Intersect(_shot.Bounds);
        _crop = area.Width >= Math.Min(SmallestCrop, _shot.Width) && area.Height >= Math.Min(SmallestCrop, _shot.Height) ? area : before;
    }

    private static Rect ToRect(PixelRect area) => new(area.X, area.Y, area.Width, area.Height);

    // ---- Mouse ----

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_textBox is not null)
        {
            // The first click beside a text box only finishes the text.
            FinishText();
            Focus();
            e.Handled = true;
            return;
        }
        Focus();
        e.Handled = true;
        var at = ToPicture(e.GetPosition(this));
        _history.EndStep();

        if (_tool == EditTool.Crop) StartCrop(at);
        else if (Selected is { } selected && HandleAt(selected.Handles, at) is >= 0 and var handle) StartReshape(selected, handle);
        else if (_tool == EditTool.Select) StartSelect(at, e.ClickCount);
        else StartMark(at);

        if (_drag is null) return;
        CaptureMouse();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = ToPicture(e.GetPosition(this));
        if (_drag is { } drag)
        {
            drag.Move(at);
            InvalidateVisual();
            if (_tool == EditTool.Crop) Changed?.Invoke();
        }
        else if (_tool == EditTool.Select) Cursor = State.Find(at, Reach) >= 0 ? Cursors.SizeAll : Cursors.Arrow;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag is not { } drag) return;
        _drag = null;
        ReleaseMouseCapture();
        drag.Finish();
        _preview = null;
        Refresh();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        CancelDrag();
    }

    /// <summary>Drops an unfinished drag. Returns false when there was none.</summary>
    public bool CancelDrag()
    {
        if (_drag is null) return false;
        _drag = null;
        _preview = null;
        _crop = State.Crop;
        ReleaseMouseCapture();
        Refresh();
        return true;
    }

    /// <summary>How close the pointer must be, in picture pixels, whatever the zoom is.</summary>
    private double Reach => 6 / Scale;

    private int HandleAt(ImmutableArray<Point> handles, Point at)
    {
        // Corners win over sides when a mark is so small that they overlap.
        for (var i = 0; i < handles.Length; i += handles.Length == 8 ? 2 : 1)
            if ((handles[i] - at).Length <= HandleSize / Scale) return i;
        for (var i = 1; i < handles.Length; i += 2)
            if ((handles[i] - at).Length <= HandleSize / Scale) return i;
        return -1;
    }

    private static bool Straight => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

    private void Preview(Annotation mark, int index) => _preview = State with
    {
        Marks = index < 0 ? State.Marks.Add(mark) : State.Marks.SetItem(index, mark),
    };

    private void StartReshape(Annotation mark, int handle)
    {
        var index = _selected;
        Annotation? changed = null;
        _drag = new Drag(
            to => Preview(changed = mark.WithHandle(handle, to), index),
            () => { if (changed is not null) Commit(State with { Marks = State.Marks.SetItem(index, changed) }); });
    }

    private void StartSelect(Point at, int clicks)
    {
        var index = State.Find(at, Reach);
        Select(index);
        if (Selected is not { } mark) return;
        if (clicks == 2 && mark is TextAnnotation text)
        {
            EditText(text.At, text, index);
            return;
        }
        Annotation? moved = null;
        _drag = new Drag(
            to =>
            {
                if (moved is null && (to - at).Length < 3 / Scale) return;
                Preview(moved = mark.MovedBy(to - at), index);
            },
            () => { if (moved is not null) Commit(State with { Marks = State.Marks.SetItem(index, moved) }); });
    }

    private void StartMark(Point at)
    {
        _selected = -1;
        var size = SizeFor(_tool);
        switch (_tool)
        {
            case EditTool.Text:
                EditText(at, null, -1);
                break;
            case EditTool.Number:
                Annotation number = new NumberAnnotation(at, State.NextNumber, Colour, size);
                Preview(number, -1);
                _drag = new Drag(to => Preview(number = number.MovedBy(to - ((NumberAnnotation)number).At), -1), () => Add(number));
                break;
            case EditTool.Pen or EditTool.Highlighter:
                StartStroke(at, size);
                break;
            default:
                SpanAnnotation span = _tool switch
                {
                    EditTool.Arrow => new ArrowAnnotation(at, at, Colour, size),
                    EditTool.Line => new LineAnnotation(at, at, Colour, size),
                    EditTool.Rectangle => new ShapeAnnotation(false, Filled, at, at, Colour, size),
                    EditTool.Ellipse => new ShapeAnnotation(true, Filled, at, at, Colour, size),
                    _ => new HideAnnotation(HideStyle, at, at, Colour, size),
                };
                _drag = new Drag(to => Preview(span = span.Dragged(to, Straight), -1), () => { if (!span.IsTooSmall) Add(span); });
                break;
        }
    }

    private void StartStroke(Point at, double size)
    {
        var points = ImmutableArray.CreateBuilder<Point>();
        points.Add(at);
        StrokeAnnotation Stroke() => new(points.ToImmutable(), _tool == EditTool.Highlighter, Colour, size);
        _drag = new Drag(
            to =>
            {
                if (Straight) while (points.Count > 1) points.RemoveAt(points.Count - 1);
                if ((to - points[^1]).Length < 1.5 / Scale) return;
                points.Add(to);
                Preview(Stroke(), -1);
            },
            () => Add(Stroke()));
        Preview(Stroke(), -1);
    }

    private void Add(Annotation mark)
    {
        Commit(State with { Marks = State.Marks.Add(mark) });
        // The new mark stays selected, so its colour, size and handles are right there.
        _selected = State.Marks.Length - 1;
    }

    // ---- Text ----

    private void EditText(Point at, TextAnnotation? existing, int index)
    {
        var place = FromPicture(at);
        var box = new TextBox
        {
            Style = (Style)FindResource("PictureTextBox"),
            AcceptsReturn = true,
            Text = existing?.Text ?? "",
            FontFamily = TextAnnotation.Face.FontFamily,
            FontWeight = TextAnnotation.Face.Weight,
            FontSize = (existing?.Size ?? SizeFor(EditTool.Text)) * Scale,
            Foreground = new SolidColorBrush(Colour),
            CaretBrush = new SolidColorBrush(Colour),
        };
        // The box draws its text two units in from the edge, plus its own border.
        SetLeft(box, place.X - 3);
        SetTop(box, place.Y - 1);
        if (existing is not null) _preview = State with { Marks = State.Marks.RemoveAt(index) };
        _textBox = box;
        _finishText = () =>
        {
            var text = box.Text.TrimEnd();
            // Leaving the text as it was is not a change to undo.
            if (existing is null)
            {
                if (text.Length > 0) Add(new TextAnnotation(at, text, Colour, SizeFor(EditTool.Text)));
            }
            else if (text.Length == 0) { _selected = -1; Commit(State with { Marks = State.Marks.RemoveAt(index) }); }
            else
            {
                var changed = existing with { Text = text, Colour = Colour, Size = box.FontSize / Scale };
                if (Math.Abs(changed.Size - existing.Size) < 0.01) changed = changed with { Size = existing.Size };
                if (changed != existing) Commit(State with { Marks = State.Marks.SetItem(index, changed) });
            }
        };
        _selected = -1;
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape && !(e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)) return;
            e.Handled = true;
            FinishText();
            Focus();
        };
        Children.Add(box);
        box.Focus();
        box.CaretIndex = box.Text.Length;
        Refresh();
    }

    /// <summary>Turns the text being typed into a mark. Does nothing when no text is being typed.</summary>
    public void FinishText()
    {
        if (_textBox is not { } box) return;
        var finish = _finishText!;
        _textBox = null;
        _finishText = null;
        Children.Remove(box);
        _preview = null;
        finish();
        Refresh();
    }

    // ---- Drawing ----

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_shot is null) return;
        var scale = Scale;
        var view = View;
        RenderOptions.SetBitmapScalingMode(this, _zoom >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);

        var transform = new MatrixTransform(scale, 0, 0, scale, -view.X * scale, -view.Y * scale);
        // A thin edge shows where a picture ends when it has the same colour as the window.
        dc.DrawRectangle(null, new Pen((Brush)FindResource("LineBrush"), 1), new Rect(-0.5, -0.5, view.Width * scale + 1, view.Height * scale + 1));
        // Only the picture is cut at its edge. Handles and text being typed may stick out.
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, view.Width * scale, view.Height * scale)));
        dc.PushTransform(transform);
        (_preview ?? State).Draw(dc, _shot);
        dc.Pop();
        dc.Pop();

        if (_tool == EditTool.Crop) DrawCrop(dc, scale);
        else if (_textBox is null && _drag is null && Selected is { } mark) DrawSelection(dc, mark);
        else if (_drag is not null && _selected >= 0 && _preview is { } preview && _selected < preview.Marks.Length) DrawSelection(dc, preview.Marks[_selected]);
    }

    private void DrawSelection(DrawingContext dc, Annotation mark)
    {
        if (mark is not LineAnnotation)
        {
            var bounds = mark.Bounds;
            var box = Rect.Inflate(new Rect(FromPicture(bounds.TopLeft), FromPicture(bounds.BottomRight)), 3, 3);
            // Two dashed lines, dark and light, stay visible on any picture.
            dc.DrawRectangle(null, new Pen(Brushes.Black, 1), box);
            dc.DrawRectangle(null, new Pen(Brushes.White, 1) { DashStyle = new DashStyle([4, 4], 0) }, box);
        }
        DrawHandles(dc, mark.Handles);
    }

    private void DrawHandles(DrawingContext dc, ImmutableArray<Point> handles)
    {
        foreach (var handle in handles)
            dc.DrawEllipse(HandleFill, new Pen(Brushes.Black, 1.5), FromPicture(handle), HandleSize / 2, HandleSize / 2);
    }

    private void DrawCrop(DrawingContext dc, double scale)
    {
        var all = new Rect(0, 0, _shot.Width * scale, _shot.Height * scale);
        var hole = new Rect(_crop.X * scale, _crop.Y * scale, _crop.Width * scale, _crop.Height * scale);
        dc.DrawGeometry(CropShade, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(hole)));
        dc.DrawRectangle(null, new Pen(Brushes.Black, 3), hole);
        dc.DrawRectangle(null, new Pen(Brushes.White, 1), hole);
        DrawHandles(dc, Boxes.Handles(ToRect(_crop)));
    }
}
