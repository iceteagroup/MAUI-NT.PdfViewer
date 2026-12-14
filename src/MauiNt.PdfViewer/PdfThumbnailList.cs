// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using Microsoft.Maui;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using PdfEngine;
using PdfEngine.Rendering;

namespace MauiNt.PdfViewer;

/// <summary>
/// The page thumbnails: a virtual list (only the visible thumbnails are drawn and rendered), the current page
/// highlighted; a click shows the page.
/// </summary>
internal sealed class PdfThumbnailList : ChromeView
{
    private readonly ScrollState _scroll = new();
    private int _hover = -1;
    private Point _down;
    private bool _touchDragging;

    public PdfThumbnailList(PdfViewController controller) : base(controller)
    {
        controller.DocumentChanged += (_, _) =>
        {
            _scroll.Value = 0;
            Invalidate();
        };
        controller.ThumbnailRendered += (_, _) => Invalidate();
        controller.CurrentPageChanged += (_, _) =>
        {
            EnsureVisible(controller.CurrentPageIndex);
            Invalidate();
        };
        controller.RotationChanged += (_, _) => Invalidate();
        controller.AnnotationsChanged += (_, _) => Invalidate();
        SizeChanged += (_, _) => Invalidate();
    }

    protected override bool Focusable => true;

    /// <summary>The longest side of a thumbnail.</summary>
    public float ThumbnailSize { get; set; } = 120;

    private float ItemHeight => ThumbnailSize + 34;

    private int Count => Controller.PageCount;

    private float Total => Count * ItemHeight + 8;

    private float MaxScroll => Math.Max(0, Total - (float)Height);

    private void EnsureVisible(int index)
    {
        float top = index * ItemHeight, bottom = top + ItemHeight;
        if (top < _scroll.Value)
            _scroll.Value = top;
        else if (bottom > _scroll.Value + Height)
            _scroll.Value = Math.Min(MaxScroll, bottom - (float)Height + 8);
    }

    private int IndexAt(Point p)
    {
        int index = (int)Math.Floor(((float)p.Y + _scroll.Value - 4) / ItemHeight);
        return index >= 0 && index < Count ? index : -1;
    }

    protected override void Paint(ICanvas canvas, RectF bounds)
    {
        PdfViewerTheme theme = Theme;
        canvas.FillColor = ChromePainter.C(theme.Background);
        canvas.FillRectangle(bounds);
        if (Count == 0 || Controller.Document is not { IsDisposed: false } document)
            return;
        _scroll.Value = Math.Clamp(_scroll.Value, 0, MaxScroll);
        float width = bounds.Width - (Total > bounds.Height ? ScrollState.BarWidth : 0);
        float offset = _scroll.Value;
        int first = Math.Max(0, (int)((offset - 4) / ItemHeight)), last = Math.Min(Count - 1, (int)((offset + bounds.Height) / ItemHeight));
        float box = ThumbnailSize;
        int current = Controller.CurrentPageIndex;
        double scale = Math.Max(1, Controller.DeviceScale);
        Color selected = ChromePainter.C(theme.AccentSoft), hoverColor = ChromePainter.C(theme.Hover);
        for (int i = first; i <= last; i++)
        {
            float y = 4 + i * ItemHeight - offset;
            var item = new RectF(4, y, width - 8, ItemHeight - 4);
            if (i == current)
                ChromePainter.FillRounded(canvas, selected, item, 8);
            else if (i == _hover)
                ChromePainter.FillRounded(canvas, hoverColor, item, 8);
            PdfSize size = document.GetPageSize(i);
            bool swap = (Controller.Rotation / 90 & 1) == 1;
            double pw = swap ? size.Height : size.Width, ph = swap ? size.Width : size.Height;
            double s = box / Math.Max(pw, ph);
            float w = (float)Math.Round(pw * s), h = (float)Math.Round(ph * s);
            var page = new RectF((float)Math.Round(item.X + (item.Width - w) / 2), (float)Math.Round(y + 6 + (box - h) / 2), w, h);
            canvas.FillColor = ChromePainter.C(theme.PageShadow);
            canvas.FillRectangle(page.X, page.Y + 1, page.Width + 1, page.Height + 1);
            canvas.FillColor = Colors.White;
            canvas.FillRectangle(page);
            PdfTile? tile = Controller.GetThumbnail(i, (int)(box * scale));
            if (tile != null)
                canvas.DrawImage(PdfPageView.GetImage(tile), page.X, page.Y, page.Width, page.Height);
            if (i == current)
                ChromePainter.StrokeRounded(canvas, ChromePainter.C(theme.Accent), new RectF(page.X - 2, page.Y - 2, page.Width + 4, page.Height + 4), 2, 2);
            string label = document.GetPage(i).Label;
            ChromePainter.DrawText(canvas, label, new RectF(item.X, y + 10 + box, item.Width, 18), ChromePainter.SmallTextSize,
                ChromePainter.C(i == current ? theme.Accent : theme.Muted), i == current, HorizontalAlignment.Center);
        }
        _scroll.Paint(canvas, bounds, Total, theme);
    }

    protected override void OnPointerMove(ChromePointer e, bool pressed)
    {
        if (_scroll.Dragging)
        {
            _scroll.Drag(e.Position.Y, (float)Height, Total);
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
        bool overBar = _scroll.IsOverBar(e.Position, (float)Width, (float)Height, Total);
        if (overBar != _scroll.Hover)
        {
            _scroll.Hover = overBar;
            Invalidate();
        }
        int index = overBar || pressed ? -1 : IndexAt(e.Position);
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
        if (!e.IsTouch && _scroll.Press(e.Position, (float)Width, (float)Height, Total))
            Invalidate();
    }

    protected override void OnPointerUp(ChromePointer e)
    {
        if (_scroll.Dragging)
        {
            _scroll.Release();
            Invalidate();
            return;
        }
        if (_touchDragging)
        {
            _touchDragging = false;
            return;
        }
        int index = IndexAt(e.Position);
        if (index >= 0 && !e.IsRight && Math.Abs(e.Position.Y - _down.Y) <= 8)
            Controller.GoToPage(index);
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
        int page = Controller.CurrentPageIndex;
        int target = e.Key switch
        {
            "ArrowUp" or "PageUp" => page - 1,
            "ArrowDown" or "PageDown" => page + 1,
            "Home" => 0,
            "End" => Count - 1,
            _ => -1,
        };
        if (target < 0 || target >= Count)
            return false;
        Controller.GoToPage(target);
        return true;
    }
}
