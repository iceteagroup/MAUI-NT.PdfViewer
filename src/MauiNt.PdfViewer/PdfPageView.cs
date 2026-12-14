// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using PdfEngine;
using PdfEngine.Rendering;

namespace MauiNt.PdfViewer;

/// <summary>
/// The pages of a PDF document: hosts a <see cref="PdfViewController"/> (layout, rendering, selection, tools) and
/// draws its tiles and overlays, with its own scroll bars. Mouse, wheel, keyboard and touch (one finger: the tool; two
/// fingers: pan and pinch zoom) go to the controller.
/// </summary>
public class PdfPageView : GraphicsView, IPdfViewHost, IDrawable
{
    private const float BarSize = 12;
    private readonly Dictionary<long, Point> _touches = new();
    private long _primaryTouch = -1;
    private double _pinchDistance;
    private Point _pinchCenter;
    private MgView? _node;
    private string? _toolTip;
    private int _barDrag; // 0: none, 1: vertical, 2: horizontal
    private double _barGrab;
    private int _barHover;

    /// <summary>Creates the view and its controller.</summary>
    public PdfPageView()
    {
        Controller = new PdfViewController(this) { UnitsPerInch = 96 };
        Drawable = this;
        BackgroundColor = Colors.Transparent;
        Controller.CursorChanged += (_, _) => UpdateCursor();
        Controller.HoverAnnotationChanged += (_, _) => UpdateToolTip();
        Controller.Theme.Changed += (_, _) => Invalidate();
        SizeChanged += (_, _) =>
        {
            UpdateScale();
            Controller.ViewportSize = new ViewSize(Math.Max(0, Width), Math.Max(0, Height));
        };
        HandlerChanged += (_, _) => Attach(Handler?.PlatformView as MgView);
    }

    /// <summary>The view logic (zoom, navigation, tools, search...).</summary>
    public PdfViewController Controller { get; }

    /// <summary>Shows the scroll bars (default true).</summary>
    public bool ShowScrollBars { get; set; } = true;

    /// <summary>The window's root (the viewer's overlays go there).</summary>
    internal MgRoot? Root => _node?.Root;

    internal MgView? Node => _node;

    // ---- IPdfViewHost ----

    void IPdfViewHost.Post(Action action) => Dispatcher.Dispatch(action);

    bool IPdfViewHost.CheckAccess() => !Dispatcher.IsDispatchRequired;

    void IPdfViewHost.Invalidate()
    {
        if (Dispatcher.IsDispatchRequired)
            Dispatcher.Dispatch(Invalidate);
        else
            Invalidate();
    }

    // ---- the node: input ----

    private void Attach(MgView? node)
    {
        if (_node == node)
            return;
        if (_node != null)
        {
            _node.PointerPressed -= OnPressed;
            _node.PointerMoved -= OnMoved;
            _node.PointerReleased -= OnReleased;
            _node.PointerCanceled -= OnCanceled;
            _node.PointerExited -= OnExited;
            _node.PointerWheel -= OnWheel;
            _node.KeyDown -= OnKeyDown;
            _node.KeyUp -= OnKeyUp;
        }
        _node = node;
        if (node != null)
        {
            node.IsFocusable = true;
            node.PointerPressed += OnPressed;
            node.PointerMoved += OnMoved;
            node.PointerReleased += OnReleased;
            node.PointerCanceled += OnCanceled;
            node.PointerExited += OnExited;
            node.PointerWheel += OnWheel;
            node.KeyDown += OnKeyDown;
            node.KeyUp += OnKeyUp;
            UpdateCursor();
        }
        UpdateScale();
    }

    private void UpdateScale()
    {
        double scale = 1;
        try
        {
            if (Window is { } window)
                scale = window.DisplayDensity;
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or NullReferenceException)
        {
        }
        if (scale > 0 && Math.Abs(Controller.DeviceScale - scale) > 0.001)
            Controller.DeviceScale = scale;
    }

    /// <summary>Takes the keyboard focus.</summary>
    public void FocusPages()
    {
        if (_node is { Root: { } root } node)
            root.Focus(node);
    }

    internal bool HasKeyboardFocus => _node?.IsFocused == true;

    private static ViewPoint ToPoint(Point p) => new(p.X, p.Y);

    internal static PdfKeyModifiers ToModifiers(MgKeyModifiers m)
    {
        PdfKeyModifiers r = PdfKeyModifiers.None;
        if (m.HasFlag(MgKeyModifiers.Shift)) r |= PdfKeyModifiers.Shift;
        if (m.HasFlag(MgKeyModifiers.Control)) r |= PdfKeyModifiers.Control;
        if (m.HasFlag(MgKeyModifiers.Alt)) r |= PdfKeyModifiers.Alt;
        if (m.HasFlag(MgKeyModifiers.Meta)) r |= PdfKeyModifiers.Meta;
        return r;
    }

    /// <summary>A pointer was pressed on the pages (before the controller handles it).</summary>
    public event EventHandler? PagePressed;

    /// <summary>A pointer was released on the pages (after the controller handled it).</summary>
    public event EventHandler? PageReleased;

    private void OnPressed(object? sender, MgPointerEventArgs e)
    {
        e.Handled = true;
        PagePressed?.Invoke(this, EventArgs.Empty);
        if (_node is { Root: { } root } node && !node.IsFocused)
            root.Focus(node);
        Point p = e.Position;
        if (e.Device == MgPointerDevice.Touch)
        {
            _touches[e.PointerId] = p;
            if (_touches.Count == 1)
            {
                _primaryTouch = e.PointerId;
                Controller.PointerDown(ToPoint(p), PdfPointerButton.Left, PdfKeyModifiers.None, e.ClickCount, PdfPointerKind.Touch);
            }
            else if (_touches.Count == 2)
            {
                // The one-finger gesture ends where it started; the pinch begins.
                if (_primaryTouch >= 0 && _touches.TryGetValue(_primaryTouch, out Point first))
                    Controller.PointerUp(ToPoint(first), PdfPointerButton.Left, PdfKeyModifiers.None, PdfPointerKind.Touch);
                _primaryTouch = -1;
                (_pinchCenter, _pinchDistance) = Pinch();
            }
            return;
        }
        PdfPointerButton button = e.Buttons.HasFlag(MgPointerButtons.Secondary) ? PdfPointerButton.Right
            : e.Buttons.HasFlag(MgPointerButtons.Middle) ? PdfPointerButton.Middle : PdfPointerButton.Left;
        if (button == PdfPointerButton.Left && ShowScrollBars && BarAt(p) is int bar and > 0)
        {
            StartBarDrag(bar, p);
            return;
        }
        Controller.PointerDown(ToPoint(p), button, ToModifiers(e.Modifiers), e.ClickCount, e.Device == MgPointerDevice.Pen ? PdfPointerKind.Pen : PdfPointerKind.Mouse);
    }

    private void OnMoved(object? sender, MgPointerEventArgs e)
    {
        Point p = e.Position;
        if (e.Device == MgPointerDevice.Touch)
        {
            if (!_touches.ContainsKey(e.PointerId))
                return;
            _touches[e.PointerId] = p;
            if (_touches.Count == 1 && e.PointerId == _primaryTouch)
            {
                Controller.PointerMove(ToPoint(p), PdfKeyModifiers.None, true, PdfPointerKind.Touch);
            }
            else if (_touches.Count >= 2)
            {
                (Point center, double distance) = Pinch();
                Controller.ScrollBy(_pinchCenter.X - center.X, _pinchCenter.Y - center.Y);
                if (_pinchDistance > 10 && distance > 10)
                    Controller.ZoomBy(distance / _pinchDistance, ToPoint(center));
                _pinchCenter = center;
                _pinchDistance = distance;
            }
            return;
        }
        if (_barDrag != 0)
        {
            DragBar(p);
            return;
        }
        bool pressed = sender is MgView { IsPressed: true };
        int hover = ShowScrollBars && !pressed ? BarAt(p) : 0;
        if (hover != _barHover)
        {
            _barHover = hover;
            Invalidate();
        }
        if (hover != 0)
        {
            Controller.PointerLeave();
            return;
        }
        Controller.PointerMove(ToPoint(p), ToModifiers(e.Modifiers), pressed && e.Buttons.HasFlag(MgPointerButtons.Primary) || pressed && e.Buttons == MgPointerButtons.None,
            e.Device == MgPointerDevice.Pen ? PdfPointerKind.Pen : PdfPointerKind.Mouse);
    }

    private void OnReleased(object? sender, MgPointerEventArgs e)
    {
        try
        {
            Release(sender, e);
        }
        finally
        {
            PageReleased?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Release(object? sender, MgPointerEventArgs e)
    {
        Point p = e.Position;
        if (e.Device == MgPointerDevice.Touch)
        {
            if (e.PointerId == _primaryTouch)
            {
                Controller.PointerUp(ToPoint(p), PdfPointerButton.Left, PdfKeyModifiers.None, PdfPointerKind.Touch);
                _primaryTouch = -1;
            }
            _touches.Remove(e.PointerId);
            if (_touches.Count >= 2)
                (_pinchCenter, _pinchDistance) = Pinch();
            return;
        }
        if (_barDrag != 0)
        {
            _barDrag = 0;
            Invalidate();
            return;
        }
        PdfPointerButton button = e.Buttons.HasFlag(MgPointerButtons.Secondary) ? PdfPointerButton.Right
            : e.Buttons.HasFlag(MgPointerButtons.Middle) ? PdfPointerButton.Middle : PdfPointerButton.Left;
        Controller.PointerUp(ToPoint(p), button, ToModifiers(e.Modifiers), e.Device == MgPointerDevice.Pen ? PdfPointerKind.Pen : PdfPointerKind.Mouse);
    }

    private void OnCanceled(object? sender, MgPointerEventArgs e)
    {
        if (e.Device == MgPointerDevice.Touch)
        {
            if (e.PointerId == _primaryTouch)
            {
                Controller.PointerUp(ToPoint(e.Position), PdfPointerButton.Left, PdfKeyModifiers.None, PdfPointerKind.Touch);
                _primaryTouch = -1;
            }
            _touches.Remove(e.PointerId);
            return;
        }
        _barDrag = 0;
        Controller.PointerUp(ToPoint(e.Position), PdfPointerButton.Left, PdfKeyModifiers.None);
    }

    private void OnExited(object? sender, MgPointerEventArgs e)
    {
        _barHover = 0;
        Controller.PointerLeave();
        Invalidate();
    }

    private void OnWheel(object? sender, MgPointerEventArgs e)
    {
        // A notch is 48 units; the controller counts notches, positive up.
        Controller.Wheel(ToPoint(e.Position), -e.WheelDelta.X / 48, -e.WheelDelta.Y / 48, ToModifiers(e.Modifiers));
        e.Handled = true;
    }

    private (Point Center, double Distance) Pinch()
    {
        using IEnumerator<Point> it = _touches.Values.GetEnumerator();
        it.MoveNext();
        Point a = it.Current;
        it.MoveNext();
        Point b = it.Current;
        return (new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)));
    }

    // ---- keyboard ----

    private void OnKeyDown(object? sender, MgKeyEventArgs e)
    {
        if (!e.Handled && HandleKey(e.Key, e.Code, e.Modifiers))
            e.Handled = true;
    }

    private void OnKeyUp(object? sender, MgKeyEventArgs e)
    {
        int vk = PdfKeys.ToVirtualKey(e.Key, e.Code);
        if (!e.Handled && vk != 0 && Controller.KeyUp(vk, ToModifiers(e.Modifiers)))
            e.Handled = true;
    }

    /// <summary>
    /// Handles a key for the view (web key names: "a", "Enter", "ArrowLeft"): clipboard shortcuts, then the controller
    /// (form fields, navigation, tools); a key that types a character goes to the focused form field.
    /// </summary>
    internal bool HandleKey(string key, string? code, MgKeyModifiers modifiers)
    {
        PdfKeyModifiers mods = ToModifiers(modifiers);
        bool ctrl = (mods & (PdfKeyModifiers.Control | PdfKeyModifiers.Meta)) != 0;
        string lower = key.Length == 1 ? key.ToLowerInvariant() : key;
        if (ctrl && (lower == "c" || key == "Insert"))
        {
            string text = Controller.Copy();
            if (text.Length > 0)
                SetClipboard(text);
            return true;
        }
        if (ctrl && lower == "x" && Controller.IsFormFieldFocused)
        {
            string text = Controller.Cut();
            if (text.Length > 0)
                SetClipboard(text);
            return true;
        }
        if (ctrl && lower == "v" && Controller.IsFormFieldFocused)
        {
            _ = PasteAsync();
            return true;
        }
        // Other Ctrl shortcuts (Ctrl+F, Ctrl+S, Ctrl+P...) and function keys belong to the application, even while a
        // form field has the focus: they bubble up to the viewer.
        if (ctrl && lower.Length == 1 && "zyacxv".IndexOf(lower[0]) < 0 || key is "F3" or "F4")
            return false;
        int vk = PdfKeys.ToVirtualKey(key, code);
        bool handled = vk != 0 && Controller.KeyDown(vk, mods);
        // A key that types a character: its text goes to the focused form field.
        if (key.Length > 0 && !ctrl && (mods & PdfKeyModifiers.Alt) == 0 && PdfKeys.IsCharacter(key) && Controller.IsFormFieldFocused)
            handled |= HandleText(key);
        return handled;
    }

    /// <summary>Types text into the focused form field.</summary>
    internal bool HandleText(string text)
    {
        if (string.IsNullOrEmpty(text) || !Controller.IsFormFieldFocused)
            return false;
        bool handled = false;
        foreach (char c in text)
        {
            // Control characters (Backspace, Enter) come as keys.
            if (c >= 0x20 || c == '\t')
                handled |= Controller.Char(c, PdfKeyModifiers.None);
        }
        return handled;
    }

    private static void SetClipboard(string text)
    {
        try
        {
            _ = Clipboard.Default.SetTextAsync(text);
        }
        catch (Exception e) when (e is FeatureNotSupportedException or NotImplementedException or InvalidOperationException)
        {
        }
    }

    private async Task PasteAsync()
    {
        try
        {
            string? text = await Clipboard.Default.GetTextAsync();
            if (!string.IsNullOrEmpty(text))
                Controller.Paste(text);
        }
        catch (Exception e) when (e is FeatureNotSupportedException or NotImplementedException or InvalidOperationException)
        {
        }
    }

    // ---- cursor and tooltip ----

    private void UpdateCursor()
    {
        if (_node == null)
            return;
        _node.Cursor = _barHover != 0 ? MgCursor.Arrow : Controller.Cursor switch
        {
            PdfCursor.IBeam => MgCursor.IBeam,
            PdfCursor.Hand => MgCursor.Hand,
            PdfCursor.Grab or PdfCursor.Grabbing => MgCursor.Move,
            PdfCursor.Cross => MgCursor.Default,
            PdfCursor.SizeNWSE or PdfCursor.SizeNESW => MgCursor.Move,
            _ => MgCursor.Default,
        };
    }

    private void UpdateToolTip()
    {
        PdfAnnotation? a = Controller.HoverAnnotation;
        string? text = null;
        if (a != null && !string.IsNullOrWhiteSpace(a.Contents))
        {
            string header = string.IsNullOrEmpty(a.Author) ? a.TypeName : $"{a.Author} · {a.TypeName}";
            text = header + "\n" + a.Contents;
        }
        if (text == _toolTip)
            return;
        _toolTip = text;
        ToolTipProperties.SetText(this, text!);
    }

    // ---- scroll bars ----

    private bool HasVertical => Controller.ExtentHeight > Controller.ViewportSize.Height + 0.5;

    private bool HasHorizontal => Controller.ExtentWidth > Controller.ViewportSize.Width + 0.5;

    private (RectF Track, RectF Thumb) VerticalBar()
    {
        double view = Height, extent = Math.Max(1, Controller.ExtentHeight);
        var track = new RectF((float)Width - BarSize, 0, BarSize, (float)Height - (HasHorizontal ? BarSize : 0));
        float h = (float)Math.Max(32, track.Height * view / extent);
        double max = Math.Max(1, extent - view);
        float top = (float)((track.Height - h) * Math.Clamp(Controller.ScrollY / max, 0, 1));
        return (track, new RectF(track.X, top, BarSize, h));
    }

    private (RectF Track, RectF Thumb) HorizontalBar()
    {
        double view = Width, extent = Math.Max(1, Controller.ExtentWidth);
        var track = new RectF(0, (float)Height - BarSize, (float)Width - (HasVertical ? BarSize : 0), BarSize);
        float w = (float)Math.Max(32, track.Width * view / extent);
        double max = Math.Max(1, extent - view);
        float left = (float)((track.Width - w) * Math.Clamp(Controller.ScrollX / max, 0, 1));
        return (track, new RectF(left, track.Y, w, BarSize));
    }

    private int BarAt(Point p)
    {
        if (Controller.Document == null)
            return 0;
        if (HasVertical && VerticalBar().Track.Contains(p))
            return 1;
        if (HasHorizontal && HorizontalBar().Track.Contains(p))
            return 2;
        return 0;
    }

    private void StartBarDrag(int bar, Point p)
    {
        _barDrag = bar;
        (RectF track, RectF thumb) = bar == 1 ? VerticalBar() : HorizontalBar();
        double pos = bar == 1 ? p.Y : p.X, start = bar == 1 ? thumb.Y : thumb.X, size = bar == 1 ? thumb.Height : thumb.Width;
        if (pos < start || pos > start + size)
        {
            // A press on the track pages there.
            double page = bar == 1 ? Height * 0.9 : Width * 0.9;
            if (bar == 1)
                Controller.ScrollBy(0, pos < start ? -page : page);
            else
                Controller.ScrollBy(pos < start ? -page : page, 0);
            _barDrag = 0;
            return;
        }
        _barGrab = pos - start;
        _ = track;
        Invalidate();
    }

    private void DragBar(Point p)
    {
        if (_barDrag == 1)
        {
            (RectF track, RectF thumb) = VerticalBar();
            double max = Math.Max(0, Controller.ExtentHeight - Height);
            double value = (p.Y - _barGrab) / Math.Max(1, track.Height - thumb.Height) * max;
            Controller.SetScroll(Controller.ScrollX, Math.Clamp(value, 0, max));
        }
        else
        {
            (RectF track, RectF thumb) = HorizontalBar();
            double max = Math.Max(0, Controller.ExtentWidth - Width);
            double value = (p.X - _barGrab) / Math.Max(1, track.Width - thumb.Width) * max;
            Controller.SetScroll(Math.Clamp(value, 0, max), Controller.ScrollY);
        }
    }

    // ---- painting ----

    void IDrawable.Draw(ICanvas canvas, RectF dirtyRect)
    {
        var bounds = new RectF(0, 0, (float)Width, (float)Height);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        canvas.SaveState();
        try
        {
            canvas.Antialias = true;
            canvas.ClipRectangle(bounds);
            Paint(canvas, bounds);
        }
        finally
        {
            canvas.RestoreState();
        }
    }

    private void Paint(ICanvas canvas, RectF bounds)
    {
        PdfViewerTheme theme = Controller.Theme;
        canvas.FillColor = ChromePainter.C(theme.Canvas);
        canvas.FillRectangle(bounds);
        if (Controller.Document == null || Controller.Document.IsDisposed)
            return;
        Color shadow = ChromePainter.C(theme.PageShadow);
        foreach (PdfPaintPage page in Controller.GetPaintPages())
        {
            RectF r = ToRect(page.Bounds);
            // A soft shadow: three widening layers of the shadow color, fading out.
            for (int k = 3; k >= 1; k--)
                ChromePainter.FillRounded(canvas, shadow.WithAlpha(shadow.Alpha * 0.18f * (4 - k)), new RectF(r.X - k + 0.5f, r.Y - k + 2.5f, r.Width + 2 * k - 1, r.Height + 2 * k - 1), k + 1);
            canvas.FillColor = Colors.White;
            canvas.FillRectangle(r);
            if (page.Preview != null && (!page.IsComplete || page.Tiles.Count == 0))
                canvas.DrawImage(GetImage(page.Preview), r.X, r.Y, r.Width, r.Height);
            foreach ((PdfTile tile, ViewRect tileBounds) in page.Tiles)
            {
                RectF t = ToRect(tileBounds);
                canvas.DrawImage(GetImage(tile), t.X, t.Y, t.Width, t.Height);
            }
        }
        foreach (PdfOverlay overlay in Controller.GetOverlays())
            DrawOverlay(canvas, overlay);
        if (ShowScrollBars)
            PaintScrollBars(canvas, theme);
    }

    private void PaintScrollBars(ICanvas canvas, PdfViewerTheme theme)
    {
        Color color = ChromePainter.C(theme.IsDark ? PdfColor.FromRgb(0xC8, 0xCE, 0xD8) : PdfColor.FromRgb(0x5B, 0x63, 0x70));
        if (HasVertical)
        {
            (RectF track, RectF thumb) = VerticalBar();
            bool active = _barHover == 1 || _barDrag == 1;
            if (active)
                ChromePainter.FillRounded(canvas, color.WithAlpha(0.08f), track, 0);
            float w = active ? 8 : 5;
            ChromePainter.FillRounded(canvas, color.WithAlpha(active ? 0.6f : 0.4f), new RectF(track.Right - w - 2, thumb.Y + 2, w, thumb.Height - 4), w / 2);
        }
        if (HasHorizontal)
        {
            (RectF track, RectF thumb) = HorizontalBar();
            bool active = _barHover == 2 || _barDrag == 2;
            if (active)
                ChromePainter.FillRounded(canvas, color.WithAlpha(0.08f), track, 0);
            float h = active ? 8 : 5;
            ChromePainter.FillRounded(canvas, color.WithAlpha(active ? 0.6f : 0.4f), new RectF(thumb.X + 2, track.Bottom - h - 2, thumb.Width - 4, h), h / 2);
        }
    }

    /// <summary>The host image of a tile: its pixels as an image the canvas draws (made once; the pixels are then released).</summary>
    internal static MgGraphicsImage GetImage(PdfTile tile) => tile.GetHostImage(b =>
    {
        // PDFium's BGRA (opaque) to the backend's premultiplied RGBA.
        byte[] rgba = new byte[b.Width * b.Height * 4];
        byte[] src = b.Pixels;
        int i = 0;
        for (int y = 0; y < b.Height; y++)
        {
            int s = y * b.Stride;
            for (int x = 0; x < b.Width; x++, s += 4, i += 4)
            {
                rgba[i] = src[s + 2];
                rgba[i + 1] = src[s + 1];
                rgba[i + 2] = src[s];
                rgba[i + 3] = src[s + 3];
            }
        }
        return new MgGraphicsImage(RenderImage.FromPixels(b.Width, b.Height, rgba));
    });

    private static void DrawOverlay(ICanvas canvas, PdfOverlay overlay)
    {
        Color color = ChromePainter.C(overlay.Color);
        switch (overlay.Kind)
        {
            case PdfOverlayKind.Fill:
                canvas.FillColor = color;
                canvas.FillRectangle(ToRect(overlay.Rect));
                break;
            case PdfOverlayKind.Stroke:
                canvas.SaveState();
                canvas.StrokeColor = color;
                canvas.StrokeSize = (float)overlay.Width;
                if (overlay.Dashed)
                    canvas.StrokeDashPattern = [4, 3];
                canvas.DrawRectangle(ToRect(overlay.Rect));
                canvas.RestoreState();
                break;
            case PdfOverlayKind.Polyline when overlay.Points is { Count: > 0 } points:
            {
                var path = new PathF();
                path.MoveTo((float)points[0].X, (float)points[0].Y);
                for (int i = 1; i < points.Count; i++)
                    path.LineTo((float)points[i].X, (float)points[i].Y);
                if (points.Count == 1)
                    path.LineTo((float)points[0].X + 0.01f, (float)points[0].Y);
                canvas.SaveState();
                canvas.StrokeColor = color;
                canvas.StrokeSize = (float)Math.Max(1, overlay.Width);
                canvas.StrokeLineCap = LineCap.Round;
                canvas.StrokeLineJoin = LineJoin.Round;
                canvas.DrawPath(path);
                canvas.RestoreState();
                break;
            }
        }
    }

    internal static RectF ToRect(ViewRect r) => new((float)r.X, (float)r.Y, (float)Math.Max(0, r.Width), (float)Math.Max(0, r.Height));
}

/// <summary>Web key names (MAUI NT's key events) as Windows virtual-key codes (the controller's keys).</summary>
internal static class PdfKeys
{
    public static int ToVirtualKey(string key, string? code)
    {
        if (key.Length == 1)
        {
            char c = key[0];
            if (c is >= 'a' and <= 'z')
                return 'A' + (c - 'a');
            if (c is >= 'A' and <= 'Z')
                return c;
            if (c is >= '0' and <= '9')
                return code?.StartsWith("Numpad", StringComparison.Ordinal) == true ? 0x60 + (c - '0') : c;
            switch (c)
            {
                case ' ': return 0x20;
                case '+': return code == "NumpadAdd" ? 0x6B : 0xBB;
                case '=': return 0xBB;
                case '-': return code == "NumpadSubtract" ? 0x6D : 0xBD;
                case '_': return 0xBD;
            }
            // Another character: the physical key's letter or digit (other layouts), else none.
            if (code is { Length: 4 } && code.StartsWith("Key", StringComparison.Ordinal))
                return code[3];
            if (code is { Length: 6 } && code.StartsWith("Digit", StringComparison.Ordinal))
                return code[5];
            return 0;
        }
        return key switch
        {
            "Backspace" => 0x08,
            "Tab" => 0x09,
            "Enter" => 0x0D,
            "Shift" => 0x10,
            "Control" => 0x11,
            "Alt" => 0x12,
            "Escape" => 0x1B,
            "PageUp" => 0x21,
            "PageDown" => 0x22,
            "End" => 0x23,
            "Home" => 0x24,
            "ArrowLeft" => 0x25,
            "ArrowUp" => 0x26,
            "ArrowRight" => 0x27,
            "ArrowDown" => 0x28,
            "Insert" => 0x2D,
            "Delete" => 0x2E,
            "Spacebar" => 0x20,
            _ when key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out int f) && f is >= 1 and <= 24 => 0x6F + f,
            _ => 0,
        };
    }

    /// <summary>True for a key that types its name (a character, not "Enter" or "ArrowLeft").</summary>
    public static bool IsCharacter(string key) => key.Length == 1 || (key.Length == 2 && char.IsSurrogatePair(key, 0));
}
