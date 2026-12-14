// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using Microsoft.Maui;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>A row of a <see cref="ChromeList"/>: measures and draws itself.</summary>
internal abstract class ChromeListItem
{
    public float Top { get; set; }
    public float Height { get; set; }
    public virtual bool Selectable => true;

    public abstract float Measure(ChromeList list, float width);

    public abstract void Paint(ICanvas canvas, ChromeList list, RectF bounds, bool hover, bool selected);

    /// <summary>A click inside the row (bounds in view coordinates); true when the row handled it (a link in it).</summary>
    public virtual bool Click(ChromeList list, PointF p, RectF bounds) => false;
}

/// <summary>
/// A themed, drawn list of rows of any height (search results, comments, attachments, the outline): only the visible
/// rows are drawn; it scrolls with the wheel, a finger, the keyboard and its own scroll bar.
/// </summary>
internal class ChromeList : ChromeView
{
    private readonly List<ChromeListItem> _items = new();
    private readonly ScrollState _scroll = new();
    private int _hover = -1, _selected = -1;
    private float _total, _measuredWidth = -1;
    private string _empty = string.Empty;
    private Point _down;
    private bool _touchDragging;

    public const float Pad = 8;

    public ChromeList(PdfViewController controller) : base(controller)
    {
        SizeChanged += (_, _) => Measure();
    }

    protected override bool Focusable => true;

    public IReadOnlyList<ChromeListItem> Items => _items;

    /// <summary>The text shown when the list is empty.</summary>
    public string EmptyText
    {
        get => _empty;
        set
        {
            _empty = value;
            Invalidate();
        }
    }

    public ChromeListItem? SelectedItem => _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;

    /// <summary>A row was clicked (or chosen with the arrow keys).</summary>
    public event EventHandler<ChromeListItem>? ItemClicked;

    /// <summary>A row was double-clicked (or Enter was pressed on it).</summary>
    public event EventHandler<ChromeListItem>? ItemDoubleClicked;

    /// <summary>A row was right-clicked (after it was selected): show a menu.</summary>
    public event EventHandler<(ChromeListItem Item, Point Location)>? ItemContextMenu;

    public float ScrollOffset => _scroll.Value;

    public void SetItems(IEnumerable<ChromeListItem> items, bool keepScroll = false)
    {
        float scroll = _scroll.Value;
        _items.Clear();
        _items.AddRange(items);
        _hover = -1;
        _selected = -1;
        Measure();
        _scroll.Value = keepScroll ? Math.Clamp(scroll, 0, MaxScroll) : 0;
        Invalidate();
    }

    public void Select(ChromeListItem? item, bool ensureVisible = true)
    {
        SetSelected(item == null ? -1 : _items.IndexOf(item));
        if (ensureVisible && _selected >= 0)
            EnsureVisible(_items[_selected]);
        Invalidate();
    }

    public void EnsureVisible(ChromeListItem item)
    {
        float h = (float)Height;
        if (item.Top < _scroll.Value)
            _scroll.Value = Math.Max(0, item.Top - 4);
        else if (item.Top + item.Height > _scroll.Value + h)
            _scroll.Value = Math.Min(MaxScroll, item.Top + item.Height - h + 4);
        Invalidate();
    }

    /// <summary>Selects a row; the rows are measured again (a selected row may show more, as actions).</summary>
    private void SetSelected(int index)
    {
        if (index == _selected)
            return;
        _selected = index;
        Measure();
        Invalidate();
    }

    private float MaxScroll => Math.Max(0, _total - (float)Height);

    private float RowWidth => (float)Width - 2 * Pad - (_total > Height ? ScrollState.BarWidth : 0);

    /// <summary>Measures the rows again (after a resize or a change of their content).</summary>
    public void Measure()
    {
        if (Width <= 0)
            return;
        for (int pass = 0; pass < 2; pass++)
        {
            float width = Math.Max(10, (float)Width - 2 * Pad - (pass == 1 || _total > Height ? ScrollState.BarWidth : 0));
            float y = Pad;
            foreach (ChromeListItem item in _items)
            {
                item.Top = y;
                item.Height = item.Measure(this, width);
                y += item.Height;
            }
            bool overflowed = _total > Height;
            _total = y + Pad;
            if ((_total > Height) == overflowed)
                break;
        }
        _measuredWidth = (float)Width;
        _scroll.Value = Math.Clamp(_scroll.Value, 0, MaxScroll);
        Invalidate();
    }

    private RectF BoundsOf(ChromeListItem item) => new(Pad, item.Top - _scroll.Value, RowWidth, item.Height);

    private int IndexAt(Point p)
    {
        float y = (float)p.Y + _scroll.Value;
        for (int i = 0; i < _items.Count; i++)
        {
            if (y >= _items[i].Top && y < _items[i].Top + _items[i].Height)
                return _items[i].Selectable ? i : -1;
        }
        return -1;
    }

    protected override void Paint(ICanvas canvas, RectF bounds)
    {
        if (Math.Abs(_measuredWidth - bounds.Width) > 0.5f)
            Measure();
        PdfViewerTheme t = Theme;
        canvas.FillColor = ChromePainter.C(t.Background);
        canvas.FillRectangle(bounds);
        if (_items.Count == 0)
        {
            if (_empty.Length > 0)
                ChromePainter.DrawText(canvas, _empty, new RectF(0, 24, bounds.Width, 24), ChromePainter.TextSize, ChromePainter.C(t.Muted), align: HorizontalAlignment.Center);
            return;
        }
        canvas.SaveState();
        canvas.ClipRectangle(bounds);
        for (int i = 0; i < _items.Count; i++)
        {
            ChromeListItem item = _items[i];
            RectF r = BoundsOf(item);
            if (r.Bottom < 0)
                continue;
            if (r.Top > bounds.Height)
                break;
            item.Paint(canvas, this, r, i == _hover, i == _selected);
        }
        canvas.RestoreState();
        _scroll.Paint(canvas, bounds, _total, t);
    }

    protected override void OnPointerMove(ChromePointer e, bool pressed)
    {
        if (_scroll.Dragging)
        {
            _scroll.Drag(e.Position.Y, (float)Height, _total);
            Invalidate();
            return;
        }
        if (pressed && e.IsTouch)
        {
            if (_touchDragging || Math.Abs(e.Position.Y - _down.Y) > 8)
            {
                _touchDragging = true;
                _scroll.Value = Math.Clamp(_scroll.Value - (float)(e.Position.Y - _down.Y), 0, MaxScroll);
                _down = e.Position;
                Invalidate();
            }
            return;
        }
        bool overBar = _scroll.IsOverBar(e.Position, (float)Width, (float)Height, _total);
        if (overBar != _scroll.Hover)
        {
            _scroll.Hover = overBar;
            Invalidate();
        }
        int index = pressed || overBar ? -1 : IndexAt(e.Position);
        if (index != _hover)
        {
            _hover = index;
            Invalidate();
        }
    }

    protected override void OnPointerExit()
    {
        _hover = -1;
        _scroll.Hover = false;
        Invalidate();
    }

    protected override void OnPointerDown(ChromePointer e)
    {
        _down = e.Position;
        _touchDragging = false;
        if (!e.IsTouch && _scroll.Press(e.Position, (float)Width, (float)Height, _total))
        {
            Invalidate();
            return;
        }
        if (e.IsTouch)
            return;
        int index = IndexAt(e.Position);
        if (index < 0)
            return;
        SetSelected(index);
        if (e.IsRight)
            ItemContextMenu?.Invoke(this, (_items[index], e.Position));
        else if (e.ClickCount >= 2)
            ItemDoubleClicked?.Invoke(this, _items[index]);
    }

    protected override void OnPointerUp(ChromePointer e)
    {
        if (_scroll.Dragging)
        {
            _scroll.Release();
            Invalidate();
            return;
        }
        if (_touchDragging || e.IsRight)
        {
            _touchDragging = false;
            return;
        }
        if (e.ClickCount >= 2 && !e.IsTouch)
            return;
        int index = IndexAt(e.Position);
        if (index < 0 || Math.Abs(e.Position.Y - _down.Y) > 8)
            return;
        if (e.IsTouch)
            SetSelected(index);
        if (!_items[index].Click(this, e.Point, BoundsOf(_items[index])))
            ItemClicked?.Invoke(this, _items[index]);
    }

    protected override void OnPointerCancel(ChromePointer p)
    {
        _scroll.Release();
        _touchDragging = false;
    }

    protected override bool OnWheel(Point position, Vector2 delta, MgKeyModifiers modifiers)
    {
        if (MaxScroll <= 0)
            return false;
        _scroll.Value = Math.Clamp(_scroll.Value + (float)delta.Y, 0, MaxScroll);
        Invalidate();
        return true;
    }

    protected override bool OnKeyDown(MgKeyEventArgs e)
    {
        int step = e.Key == "ArrowDown" ? 1 : e.Key == "ArrowUp" ? -1 : 0;
        if (step != 0)
        {
            for (int i = _selected + step; i >= 0 && i < _items.Count; i += step)
            {
                if (_items[i].Selectable)
                {
                    SetSelected(i);
                    EnsureVisible(_items[i]);
                    ItemClicked?.Invoke(this, _items[i]);
                    break;
                }
            }
            return true;
        }
        if (e.Key == "Enter" && SelectedItem is { } item)
        {
            ItemDoubleClicked?.Invoke(this, item);
            return true;
        }
        if (e.Key is "PageDown" or "PageUp")
        {
            _scroll.Value = Math.Clamp(_scroll.Value + (e.Key == "PageDown" ? 1 : -1) * (float)Height * 0.9f, 0, MaxScroll);
            Invalidate();
            return true;
        }
        return false;
    }

    // ---- shared drawing ----

    /// <summary>The background of a card row (hover, selected).</summary>
    public void PaintRowBack(ICanvas canvas, RectF r, bool hover, bool selected)
    {
        if (selected)
            ChromePainter.FillRounded(canvas, ChromePainter.C(Theme.AccentSoft), r, 8);
        else if (hover)
            ChromePainter.FillRounded(canvas, ChromePainter.C(Theme.Hover), r, 8);
    }
}

/// <summary>A vertical scroll position with a thin drawn scroll bar (wider while hovered or dragged).</summary>
internal sealed class ScrollState
{
    public const float BarWidth = 10;
    private float _grab;

    public float Value { get; set; }
    public bool Hover { get; set; }
    public bool Dragging { get; private set; }

    private static (float Top, float Height) Thumb(float viewport, float total, float value)
    {
        float h = Math.Max(28, viewport * viewport / Math.Max(1, total));
        float top = (viewport - h) * value / Math.Max(1, total - viewport);
        return (top, h);
    }

    public bool IsOverBar(Point p, float width, float viewport, float total) =>
        total > viewport && p.X >= width - BarWidth - 2;

    public bool Press(Point p, float width, float viewport, float total)
    {
        if (!IsOverBar(p, width, viewport, total))
            return false;
        (float top, float h) = Thumb(viewport, total, Value);
        float y = (float)p.Y;
        if (y < top || y > top + h)
        {
            // A press on the track jumps there.
            Value = Math.Clamp((y - h / 2) / Math.Max(1, viewport - h) * (total - viewport), 0, total - viewport);
            (top, _) = Thumb(viewport, total, Value);
        }
        _grab = y - top;
        Dragging = true;
        return true;
    }

    public void Drag(double y, float viewport, float total)
    {
        (_, float h) = Thumb(viewport, total, Value);
        float top = (float)y - _grab;
        Value = Math.Clamp(top / Math.Max(1, viewport - h) * (total - viewport), 0, Math.Max(0, total - viewport));
    }

    public void Release() => Dragging = false;

    public void Paint(ICanvas canvas, RectF bounds, float total, PdfViewerTheme theme)
    {
        if (total <= bounds.Height + 0.5f)
            return;
        (float top, float h) = Thumb(bounds.Height, total, Value);
        bool wide = Hover || Dragging;
        float w = wide ? 8 : 5;
        var r = new RectF(bounds.Right - w - 2, top + 2, w, h - 4);
        ChromePainter.FillRounded(canvas, ChromePainter.A(ChromePainter.C(theme.Muted), wide ? 150 : 100), r, w / 2);
    }
}

/// <summary>A group header of a list (a page of comments): small capitals and an optional count on the right.</summary>
internal sealed class ChromeListHeader : ChromeListItem
{
    public ChromeListHeader(string text, string? count = null)
    {
        Text = text;
        Count = count;
    }

    public string Text { get; }
    public string? Count { get; }
    public override bool Selectable => false;

    public override float Measure(ChromeList list, float width) => 30;

    public override void Paint(ICanvas canvas, ChromeList list, RectF bounds, bool hover, bool selected)
    {
        var r = new RectF(bounds.X + 6, bounds.Y + 8, bounds.Width - 12, bounds.Height - 8);
        Color muted = ChromePainter.C(list.Theme.Muted);
        ChromePainter.DrawText(canvas, Text.ToUpperInvariant(), r, ChromePainter.HeaderTextSize, muted, bold: true);
        if (Count != null)
            ChromePainter.DrawText(canvas, Count, r, ChromePainter.HeaderTextSize, muted, bold: true, align: HorizontalAlignment.Right);
    }
}
