// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>A pointer event of a <see cref="ChromeView"/>, in the view's coordinates.</summary>
internal readonly record struct ChromePointer(long Id, Point Position, MgPointerButtons Buttons, MgPointerDevice Device, int ClickCount, MgKeyModifiers Modifiers)
{
    public bool IsTouch => Device is MgPointerDevice.Touch;
    public bool IsRight => Buttons.HasFlag(MgPointerButtons.Secondary);
    public PointF Point => new((float)Position.X, (float)Position.Y);
}

/// <summary>
/// Base of the viewer's drawn parts: a <see cref="GraphicsView"/> that draws itself and takes the pointer, the wheel
/// and keys from its drawn node (buttons, click counts, touch ids, modifiers), redrawing when the viewer's theme or
/// icons change.
/// </summary>
internal abstract class ChromeView : GraphicsView, IDrawable
{
    private MgView? _node;

    protected ChromeView(PdfViewController controller)
    {
        Controller = controller;
        Drawable = this;
        BackgroundColor = Colors.Transparent;
        HandlerChanged += (_, _) => Attach(Handler?.PlatformView as MgView);
        controller.Theme.Changed += (_, _) => Invalidate();
        controller.Icons.Changed += (_, _) => Invalidate();
    }

    public PdfViewController Controller { get; }

    public PdfViewerTheme Theme => Controller.Theme;

    /// <summary>The drawn node (null until the view is shown).</summary>
    protected MgView? Node => _node;

    /// <summary>True when the view takes the keyboard focus.</summary>
    protected virtual bool Focusable => false;

    /// <summary>The pointer is over the view.</summary>
    protected bool IsPointerOver { get; private set; }

    private void Attach(MgView? node)
    {
        if (_node == node)
            return;
        if (_node != null)
        {
            _node.PointerPressed -= OnNodePressed;
            _node.PointerMoved -= OnNodeMoved;
            _node.PointerReleased -= OnNodeReleased;
            _node.PointerCanceled -= OnNodeCanceled;
            _node.PointerExited -= OnNodeExited;
            _node.PointerWheel -= OnNodeWheel;
            _node.KeyDown -= OnNodeKeyDown;
            _node.KeyUp -= OnNodeKeyUp;
            _node.FocusChanged -= OnNodeFocusChanged;
        }
        _node = node;
        if (node != null)
        {
            node.IsFocusable = Focusable;
            node.PointerPressed += OnNodePressed;
            node.PointerMoved += OnNodeMoved;
            node.PointerReleased += OnNodeReleased;
            node.PointerCanceled += OnNodeCanceled;
            node.PointerExited += OnNodeExited;
            node.PointerWheel += OnNodeWheel;
            node.KeyDown += OnNodeKeyDown;
            node.KeyUp += OnNodeKeyUp;
            node.FocusChanged += OnNodeFocusChanged;
        }
        OnAttached();
    }

    /// <summary>The view was attached to its node (or detached: <see cref="Node"/> is null).</summary>
    protected virtual void OnAttached()
    {
    }

    private static ChromePointer P(MgPointerEventArgs e) => new(e.PointerId, e.Position, e.Buttons, e.Device, e.ClickCount, e.Modifiers);

    private void OnNodePressed(object? sender, MgPointerEventArgs e)
    {
        e.Handled = true;
        if (Focusable && _node is { Root: { } root } node && !node.IsFocused)
            root.Focus(node);
        OnPointerDown(P(e));
    }

    private void OnNodeMoved(object? sender, MgPointerEventArgs e)
    {
        IsPointerOver = true;
        OnPointerMove(P(e), sender is MgView { IsPressed: true });
    }

    private void OnNodeReleased(object? sender, MgPointerEventArgs e) => OnPointerUp(P(e));

    private void OnNodeCanceled(object? sender, MgPointerEventArgs e) => OnPointerCancel(P(e));

    private void OnNodeExited(object? sender, MgPointerEventArgs e)
    {
        IsPointerOver = false;
        OnPointerExit();
    }

    private void OnNodeWheel(object? sender, MgPointerEventArgs e)
    {
        if (OnWheel(e.Position, e.WheelDelta, e.Modifiers))
            e.Handled = true;
    }

    private void OnNodeKeyDown(object? sender, MgKeyEventArgs e)
    {
        if (!e.Handled && OnKeyDown(e))
            e.Handled = true;
    }

    private void OnNodeKeyUp(object? sender, MgKeyEventArgs e)
    {
        if (!e.Handled && OnKeyUp(e))
            e.Handled = true;
    }

    private void OnNodeFocusChanged(object? sender, bool focused) => OnFocusChanged(focused);

    /// <summary>Takes the keyboard focus.</summary>
    public void FocusView()
    {
        if (_node is { Root: { } root } node && Focusable)
            root.Focus(node);
    }

    /// <summary>True when the view has the keyboard focus.</summary>
    public bool HasFocus => _node?.IsFocused == true;

    protected virtual void OnPointerDown(ChromePointer p)
    {
    }

    protected virtual void OnPointerMove(ChromePointer p, bool pressed)
    {
    }

    protected virtual void OnPointerUp(ChromePointer p)
    {
    }

    protected virtual void OnPointerCancel(ChromePointer p)
    {
    }

    protected virtual void OnPointerExit()
    {
    }

    /// <summary>The wheel turned (delta in device-independent units; positive Y reveals what is below).</summary>
    protected virtual bool OnWheel(Point position, Vector2 delta, MgKeyModifiers modifiers) => false;

    protected virtual bool OnKeyDown(MgKeyEventArgs e) => false;

    protected virtual bool OnKeyUp(MgKeyEventArgs e) => false;

    protected virtual void OnFocusChanged(bool focused)
    {
    }

    /// <summary>Sets the cursor over the view.</summary>
    protected void SetCursor(MgCursor cursor)
    {
        if (_node != null && _node.Cursor != cursor)
            _node.Cursor = cursor;
    }

    private string? _toolTip;

    /// <summary>Sets the tooltip shown over the view (null: none).</summary>
    protected void SetToolTip(string? text)
    {
        text = string.IsNullOrEmpty(text) ? null : text;
        if (text == _toolTip)
            return;
        _toolTip = text;
        ToolTipProperties.SetText(this, text!);
    }

    /// <summary>The bounds of the view in its window, or null when it is not shown.</summary>
    public Rect? BoundsInWindow => _node is { Root: not null } node ? node.BoundsInRoot() : null;

    /// <summary>The window's root (menus and overlays go there).</summary>
    public MgRoot? Root => _node?.Root;

    void IDrawable.Draw(ICanvas canvas, RectF dirtyRect)
    {
        var bounds = new RectF(0, 0, (float)Width, (float)Height);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        canvas.SaveState();
        canvas.Antialias = true;
        try
        {
            Paint(canvas, bounds);
        }
        finally
        {
            canvas.RestoreState();
        }
    }

    /// <summary>Draws the view in its own coordinates.</summary>
    protected abstract void Paint(ICanvas canvas, RectF bounds);
}
