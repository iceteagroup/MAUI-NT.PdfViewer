// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Maui;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using Microsoft.Maui.Platform.MauiGraphics.Controls;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>Where an item of a <see cref="ChromeBar"/> goes.</summary>
internal enum ChromeZone { Left, Center, Right }

/// <summary>
/// A bar of the viewer's chrome (the main bar, a tool row, a panel header): items in three zones, drawn in the
/// viewer's theme. The centre zone is centred on the bar when it fits, after the left zone otherwise, and scrolls
/// sideways (wheel or drag) when the bar is too narrow.
/// </summary>
internal sealed class ChromeBar : ChromeView
{
    private readonly List<(ChromeItem Item, ChromeZone Zone)> _items = new();
    private ChromeItem? _hover, _pressed;
    private float _scroll, _scrollMax;
    private Point _dragStart;
    private float _dragScroll;
    private bool _dragging;
    private double _laidOutWidth = -1;

    public ChromeBar(PdfViewController controller, double height) : base(controller)
    {
        BarHeight = height;
        HeightRequest = height;
        SizeChanged += (_, _) => Relayout();
    }

    public double BarHeight { get; }

    /// <summary>The background (default: the theme's bar background).</summary>
    public Func<PdfColor>? BarBackground { get; set; }

    /// <summary>Draws the bottom hairline.</summary>
    public bool BottomLine { get; set; } = true;

    /// <summary>Draws a top hairline.</summary>
    public bool TopLine { get; set; }

    /// <summary>The horizontal padding at both ends.</summary>
    public float SidePadding { get; set; } = 10;

    /// <summary>Centre the centre zone on the whole bar (false: right after the left zone).</summary>
    public bool CenterOnBar { get; set; } = true;

    /// <summary>A menu was shown from the bar (tests and screenshots).</summary>
    public MgMenu? LastMenu { get; private set; }

    public void Clear()
    {
        _items.Clear();
        _hover = _pressed = null;
        _scroll = 0;
        Relayout();
    }

    public T Add<T>(T item, ChromeZone zone) where T : ChromeItem
    {
        item.Bar = this;
        _items.Add((item, zone));
        return item;
    }

    public IEnumerable<ChromeItem> Items => _items.Select(i => i.Item);

    private IEnumerable<(ChromeItem Item, ChromeZone Zone)> VisibleItems => _items.Where(i => i.Item.Visible);

    /// <summary>The width the items need (the field buttons measure their bar with it).</summary>
    public float ContentWidth
    {
        get
        {
            var widths = VisibleItems.Select(i => i.Item.MeasureWidth(this)).ToList();
            return widths.Count == 0 ? 0 : widths.Sum() + 4 * (widths.Count - 1) + 2 * SidePadding;
        }
    }

    /// <summary>Recomputes the bounds of the items (after changes of visibility, text or size).</summary>
    public void Relayout()
    {
        float gap = 4, pad = SidePadding, h = (float)Height, w = (float)Width;
        if (w <= 0 || h <= 0)
        {
            Invalidate();
            return;
        }
        _laidOutWidth = w;
        float ZoneWidth(ChromeZone z)
        {
            var widths = VisibleItems.Where(i => i.Zone == z).Select(i => i.Item.MeasureWidth(this)).ToList();
            return widths.Count == 0 ? 0 : widths.Sum() + gap * (widths.Count - 1);
        }
        float left = ZoneWidth(ChromeZone.Left), center = ZoneWidth(ChromeZone.Center), right = ZoneWidth(ChromeZone.Right);
        float x = pad;
        Place(ChromeZone.Left, ref x);
        float rx = w - pad - right;
        Place(ChromeZone.Right, ref rx);
        float leftEnd = pad + left + (left > 0 ? 12 : 0);
        float rightStart = w - pad - right - (right > 0 ? 12 : 0);
        float cx = CenterOnBar ? (w - center) / 2 : leftEnd;
        if (cx < leftEnd)
            cx = leftEnd;
        if (cx + center > rightStart)
            cx = Math.Max(leftEnd, rightStart - center);
        float available = rightStart - leftEnd;
        _scrollMax = Math.Max(0, center - available);
        _scroll = Math.Clamp(_scroll, 0, _scrollMax);
        if (_scrollMax > 0)
            cx = leftEnd;
        cx -= _scroll;
        Place(ChromeZone.Center, ref cx);
        Invalidate();

        void Place(ChromeZone zone, ref float px)
        {
            foreach ((ChromeItem item, ChromeZone z) in VisibleItems)
            {
                if (z != zone)
                    continue;
                float iw = item.MeasureWidth(this);
                float ih = item.MeasureHeight(this);
                item.Bounds = new RectF(px, (h - ih) / 2, iw, ih);
                px += iw + gap;
            }
        }
    }

    protected override void Paint(ICanvas canvas, RectF bounds)
    {
        if (Math.Abs(_laidOutWidth - bounds.Width) > 0.5)
            Relayout();
        Color bg = ChromePainter.C(BarBackground?.Invoke() ?? Theme.Background);
        canvas.FillColor = bg;
        canvas.FillRectangle(bounds);
        Color line = ChromePainter.C(Theme.Line);
        if (BottomLine)
            ChromePainter.Line(canvas, line, 0, bounds.Height - 0.5f, bounds.Width, bounds.Height - 0.5f);
        if (TopLine)
            ChromePainter.Line(canvas, line, 0, 0.5f, bounds.Width, 0.5f);
        foreach ((ChromeItem item, _) in VisibleItems)
        {
            if (item.Bounds.Right < 0 || item.Bounds.Left > bounds.Width)
                continue;
            item.Paint(canvas, this, item == _hover && item.Enabled, item == _pressed);
        }
        if (_scrollMax > 0)
        {
            // Fades at the ends that hide items.
            const float f = 18;
            if (_scroll > 0)
            {
                canvas.SetFillPaint(new LinearGradientPaint([new PaintGradientStop(0, bg), new PaintGradientStop(1, bg.WithAlpha(0))], new Point(0, 0), new Point(1, 0)), new RectF(0, 0, f, bounds.Height - 1));
                canvas.FillRectangle(0, 0, f, bounds.Height - 1);
            }
            if (_scroll < _scrollMax)
            {
                var r = new RectF(bounds.Width - f, 0, f, bounds.Height - 1);
                canvas.SetFillPaint(new LinearGradientPaint([new PaintGradientStop(0, bg.WithAlpha(0)), new PaintGradientStop(1, bg)], new Point(0, 0), new Point(1, 0)), r);
                canvas.FillRectangle(r);
            }
        }
    }

    private ChromeItem? HitTest(PointF p) =>
        VisibleItems.Select(i => i.Item).LastOrDefault(i => i.Interactive && i.Bounds.Contains(p));

    protected override void OnPointerMove(ChromePointer e, bool pressed)
    {
        if (_pressed != null)
        {
            _pressed.OnPointerMove(this, e.Point);
            return;
        }
        if (_dragging || (pressed && _scrollMax > 0 && Math.Abs(e.Position.X - _dragStart.X) > 6))
        {
            _dragging = true;
            _scroll = Math.Clamp(_dragScroll - (float)(e.Position.X - _dragStart.X), 0, _scrollMax);
            Relayout();
            return;
        }
        if (pressed)
            return;
        ChromeItem? hover = HitTest(e.Point);
        hover?.OnPointerMove(this, e.Point);
        if (hover != _hover)
        {
            _hover = hover;
            Invalidate();
        }
        SetToolTip(hover?.ToolTip);
    }

    protected override void OnPointerExit()
    {
        if (_hover != null)
        {
            _hover = null;
            SetToolTip(null);
            Invalidate();
        }
    }

    protected override void OnPointerDown(ChromePointer e)
    {
        _dragStart = e.Position;
        _dragScroll = _scroll;
        _dragging = false;
        if (e.IsRight)
            return;
        ChromeItem? item = HitTest(e.Point);
        _hover = e.IsTouch ? null : item;
        if (item == null || !item.Enabled)
            return;
        // Touch: a press that turns into a sideways drag scrolls the bar instead (items with their own drag keep it).
        _pressed = item;
        item.OnPointerDown(this, e.Point, e.ClickCount);
        if (e.IsTouch && _scrollMax > 0 && !item.CapturesDrag)
            _pressed = null;
        _touchItem = e.IsTouch ? item : null;
        Invalidate();
    }

    private ChromeItem? _touchItem;

    protected override void OnPointerUp(ChromePointer e)
    {
        bool dragged = _dragging;
        _dragging = false;
        ChromeItem? pressed = _pressed ?? (!dragged ? _touchItem : null);
        _pressed = null;
        _touchItem = null;
        if (e.IsTouch)
            _hover = null;
        Invalidate();
        if (pressed == null)
            return;
        pressed.OnPointerUp(this, e.Point);
        if (pressed.Bounds.Contains(e.Point) && pressed.Enabled)
        {
            SetToolTip(null);
            pressed.OnClick(this, e.Point);
        }
    }

    protected override void OnPointerCancel(ChromePointer p)
    {
        _pressed = null;
        _touchItem = null;
        _dragging = false;
        Invalidate();
    }

    protected override bool OnWheel(Point position, Vector2 delta, MgKeyModifiers modifiers)
    {
        if (_scrollMax == 0)
            return false;
        double d = Math.Abs(delta.X) > Math.Abs(delta.Y) ? delta.X : delta.Y;
        _scroll = Math.Clamp(_scroll + (float)d, 0, _scrollMax);
        Relayout();
        return true;
    }

    /// <summary>The bounds of an item in the window (menus open there).</summary>
    public Rect AnchorOf(ChromeItem item)
    {
        Rect bar = BoundsInWindow ?? new Rect(0, 0, Width, Height);
        return new Rect(bar.X + item.Bounds.X, bar.Y + item.Bounds.Y, item.Bounds.Width, item.Bounds.Height);
    }

    /// <summary>Shows a menu under an item.</summary>
    public MgMenu? ShowMenu(IReadOnlyList<MgMenuEntry> entries, ChromeItem under, bool alignEnd = false)
    {
        if (Root is not { } root || entries.Count == 0)
            return null;
        SetToolTip(null);
        _hover = null;
        Invalidate();
        LastMenu = MgMenu.ShowBelow(root, entries, AnchorOf(under), alignEnd);
        return LastMenu;
    }

    /// <summary>Finds an item by name.</summary>
    public ChromeItem? Find(string name) => Items.FirstOrDefault(i => i.Name == name);
}

/// <summary>An item of a <see cref="ChromeBar"/>.</summary>
internal abstract class ChromeItem
{
    public ChromeBar? Bar { get; set; }
    public RectF Bounds { get; set; }
    public bool Visible { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public string ToolTip { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public virtual bool Interactive => true;

    /// <summary>The item drags (a slider): touch drags reach it instead of scrolling the bar.</summary>
    public virtual bool CapturesDrag => false;

    public abstract float MeasureWidth(ChromeBar bar);

    public virtual float MeasureHeight(ChromeBar bar) => 32;

    public abstract void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed);

    public virtual void OnPointerDown(ChromeBar bar, PointF p, int clicks) { }

    public virtual void OnPointerMove(ChromeBar bar, PointF p) { }

    public virtual void OnPointerUp(ChromeBar bar, PointF p) { }

    public virtual void OnClick(ChromeBar bar, PointF p) { }

    protected static Color C(PdfColor c) => ChromePainter.C(c);

    /// <summary>The hover and pressed fill of a button-like item.</summary>
    protected static void PaintButtonBack(ICanvas canvas, ChromeBar bar, RectF r, bool hover, bool pressed, bool active)
    {
        PdfViewerTheme t = bar.Theme;
        if (active)
        {
            ChromePainter.FillRounded(canvas, C(t.AccentSoft), r, 6);
            ChromePainter.StrokeRounded(canvas, ChromePainter.A(C(t.Accent), 90), new RectF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 6);
        }
        else if (pressed)
        {
            ChromePainter.FillRounded(canvas, ChromePainter.Mix(C(t.Hover), C(t.Line), 0.6), r, 6);
        }
        else if (hover)
        {
            ChromePainter.FillRounded(canvas, C(t.Hover), r, 6);
        }
    }
}

/// <summary>An icon button (32×32, a 20-unit icon), optionally checked, optionally with a drop-down part.</summary>
internal sealed class ChromeButton : ChromeItem
{
    public ChromeButton(Func<PdfIconData> icon, string toolTip, Action<ChromeButton>? click = null)
    {
        Icon = icon;
        ToolTip = toolTip;
        Click = click;
    }

    public Func<PdfIconData> Icon { get; set; }
    public Action<ChromeButton>? Click { get; set; }
    public bool Checked { get; set; }

    /// <summary>A drop-down arrow part: its click runs this (the rest of the button runs <see cref="Click"/>).</summary>
    public Action<ChromeButton>? DropDown { get; set; }

    public float Size { get; set; } = 32;

    public override float MeasureWidth(ChromeBar bar) => Size + (DropDown != null ? 12 : 0);

    public override float MeasureHeight(ChromeBar bar) => Size;

    private bool OnArrow(PointF p) => DropDown != null && p.X >= Bounds.Right - 14;

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed)
    {
        PaintButtonBack(canvas, bar, Bounds, hover, pressed, Checked);
        PdfViewerTheme t = bar.Theme;
        Color color = !Enabled ? ChromePainter.A(C(t.Muted), 110) : Checked ? C(t.Accent) : C(t.Foreground);
        float icon = Size >= 30 ? 20 : 18;
        float left = Bounds.X + (Size - icon) / 2;
        ChromePainter.DrawIcon(canvas, Icon(), new RectF(left, Bounds.Y + (Bounds.Height - icon) / 2, icon, icon), color);
        if (DropDown != null)
        {
            const float a = 9;
            ChromePainter.DrawIcon(canvas, PdfIconSet.Default(PdfIcon.ChevronDown), new RectF(Bounds.Right - 13, Bounds.Y + (Bounds.Height - a) / 2, a, a), C(t.Muted));
        }
    }

    public override void OnClick(ChromeBar bar, PointF p)
    {
        if (OnArrow(p))
            DropDown!(this);
        else
            Click?.Invoke(this);
    }
}

/// <summary>A 1×20 separator between groups.</summary>
internal sealed class ChromeSeparator : ChromeItem
{
    public override bool Interactive => false;

    public override float MeasureWidth(ChromeBar bar) => 9;

    public override float MeasureHeight(ChromeBar bar) => 20;

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed)
    {
        float x = (float)Math.Round(Bounds.X + Bounds.Width / 2) + 0.5f;
        ChromePainter.Line(canvas, C(bar.Theme.Line), x, Bounds.Top, x, Bounds.Bottom);
    }
}

/// <summary>A mode tab: text (or an icon), the active one in the accent color and underlined.</summary>
internal sealed class ChromeTab : ChromeItem
{
    public ChromeTab(string text, Func<PdfIconData>? icon, Action click)
    {
        Text = text;
        Icon = icon;
        Click = click;
    }

    public string Text { get; set; }
    public Func<PdfIconData>? Icon { get; set; }
    public bool ShowIcon { get; set; }
    public Action Click { get; }
    public bool Checked { get; set; }

    public override float MeasureWidth(ChromeBar bar) =>
        ShowIcon && Icon != null ? 40 : ChromePainter.MeasureWidth(Text, ChromePainter.TabTextSize, Checked) + 24;

    public override float MeasureHeight(ChromeBar bar) => (float)bar.BarHeight - 1;

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed)
    {
        PdfViewerTheme t = bar.Theme;
        Color color = !Enabled ? ChromePainter.A(C(t.Muted), 120) : Checked ? C(t.Accent) : hover ? C(t.Foreground) : C(t.Muted);
        if (ShowIcon && Icon != null)
        {
            const float s = 20;
            ChromePainter.DrawIcon(canvas, Icon(), new RectF(Bounds.X + (Bounds.Width - s) / 2, Bounds.Y + (Bounds.Height - s) / 2, s, s), color);
        }
        else
        {
            ChromePainter.DrawText(canvas, Text, Bounds, ChromePainter.TabTextSize, color, Checked, HorizontalAlignment.Center);
        }
        if (Checked)
        {
            const float inset = 10;
            ChromePainter.FillRounded(canvas, C(t.Accent), new RectF(Bounds.X + inset, Bounds.Bottom - 8, Bounds.Width - 2 * inset, 2.5f), 1.25f);
        }
    }

    public override void OnClick(ChromeBar bar, PointF p) => Click();
}

/// <summary>A secondary text (a count, a status, a panel title).</summary>
internal sealed class ChromeLabel : ChromeItem
{
    public ChromeLabel(string text) => Text = text;

    public string Text { get; set; }
    public bool Strong { get; set; }
    public float TextSize { get; set; } = ChromePainter.TextSize;
    public override bool Interactive => !string.IsNullOrEmpty(ToolTip);

    public override float MeasureWidth(ChromeBar bar) => string.IsNullOrEmpty(Text) ? 0 : ChromePainter.MeasureWidth(Text, TextSize, Strong) + 12;

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed) =>
        ChromePainter.DrawText(canvas, Text, Bounds, TextSize, C(Strong ? bar.Theme.Foreground : bar.Theme.Muted), Strong, HorizontalAlignment.Center);
}

/// <summary>A text button: a bordered one, a toggle chip, or the filled (destructive) one.</summary>
internal sealed class ChromeTextButton : ChromeItem
{
    public ChromeTextButton(string text, Action click, bool danger = false, Func<PdfIconData>? icon = null)
    {
        Text = text;
        Click = click;
        Danger = danger;
        Icon = icon;
    }

    public string Text { get; set; }
    public Action Click { get; }
    public bool Danger { get; }
    public Func<PdfIconData>? Icon { get; }
    public bool Checked { get; set; }

    /// <summary>A toggle chip (rounded, accent when checked) instead of a button.</summary>
    public bool Chip { get; set; }

    /// <summary>The filled accent button (a dialog's default button).</summary>
    public bool Primary { get; set; }

    public override float MeasureWidth(ChromeBar bar) =>
        Math.Max(Primary ? 72 : 0, ChromePainter.MeasureWidth(Text, ChromePainter.TextSize, Danger || Primary) + (Chip ? 20 : 24)) + (Icon != null ? 20 : 0);

    public override float MeasureHeight(ChromeBar bar) => Chip ? 28 : 30;

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed)
    {
        PdfViewerTheme t = bar.Theme;
        var r = new RectF(Bounds.X + 0.5f, Bounds.Y + 0.5f, Bounds.Width - 1, Bounds.Height - 1);
        float radius = Chip ? Bounds.Height / 2f : 6;
        Color text;
        if (Primary && !Danger)
        {
            Color accent = C(t.Accent);
            Color fill = !Enabled ? ChromePainter.A(accent, 120) : pressed ? ChromePainter.Mix(accent, Colors.Black, 0.15) : hover ? ChromePainter.Mix(accent, Colors.Black, 0.08) : accent;
            ChromePainter.FillRounded(canvas, fill, r, radius);
            text = Colors.White;
        }
        else if (Danger)
        {
            Color fill = !Enabled ? ChromePainter.A(C(t.Danger), 120) : pressed ? ChromePainter.Mix(C(t.Danger), Colors.Black, 0.15) : hover ? ChromePainter.Mix(C(t.Danger), Colors.Black, 0.08) : C(t.Danger);
            ChromePainter.FillRounded(canvas, fill, r, radius);
            text = Colors.White;
        }
        else if (Chip && Checked)
        {
            ChromePainter.FillRounded(canvas, C(t.AccentSoft), r, radius);
            ChromePainter.StrokeRounded(canvas, ChromePainter.A(C(t.Accent), 120), r, radius);
            text = C(t.Accent);
        }
        else
        {
            if (hover || pressed)
                ChromePainter.FillRounded(canvas, C(t.Hover), r, radius);
            ChromePainter.StrokeRounded(canvas, C(t.Line), r, radius);
            text = Enabled ? C(Chip ? t.Muted : t.Foreground) : ChromePainter.A(C(t.Muted), 150);
        }
        float x = Bounds.X;
        if (Icon != null)
        {
            const float s = 16;
            ChromePainter.DrawIcon(canvas, Icon(), new RectF(Bounds.X + 10, Bounds.Y + (Bounds.Height - s) / 2, s, s), text);
            x += 18;
        }
        ChromePainter.DrawText(canvas, Text, new RectF(x, Bounds.Y, Bounds.Right - x, Bounds.Height), ChromePainter.TextSize, text, Danger || Primary, HorizontalAlignment.Center);
    }

    public override void OnClick(ChromeBar bar, PointF p) => Click();
}

/// <summary>A color swatch button (the color of the active tool), opening a palette.</summary>
internal sealed class ChromeSwatch : ChromeItem
{
    public ChromeSwatch(Func<Color> color, Action<ChromeSwatch> click, string toolTip)
    {
        Color = color;
        Click = click;
        ToolTip = toolTip;
    }

    public Func<Color> Color { get; }
    public Action<ChromeSwatch> Click { get; }

    public override float MeasureWidth(ChromeBar bar) => 32;

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed)
    {
        PaintButtonBack(canvas, bar, Bounds, hover, pressed, false);
        const float s = 18;
        var r = new RectF(Bounds.X + (Bounds.Width - s) / 2, Bounds.Y + (Bounds.Height - s) / 2, s, s);
        canvas.FillColor = Enabled ? Color() : ChromePainter.A(Color(), 100);
        canvas.FillEllipse(r);
        canvas.StrokeColor = Microsoft.Maui.Graphics.Color.FromRgba(0, 0, 0, 50);
        canvas.StrokeSize = 1;
        canvas.DrawEllipse(r);
    }

    public override void OnClick(ChromeBar bar, PointF p) => Click(this);
}

/// <summary>A value chip ("— 2 pt"): a light pill with a drop-down.</summary>
internal sealed class ChromeChip : ChromeItem
{
    public ChromeChip(Func<string> text, Action<ChromeChip> click, string toolTip, bool line)
    {
        Text = text;
        Click = click;
        ToolTip = toolTip;
        Line = line;
    }

    public Func<string> Text { get; }
    public Action<ChromeChip> Click { get; }
    public bool Line { get; }

    public override float MeasureWidth(ChromeBar bar) => ChromePainter.MeasureWidth(Text(), ChromePainter.TextSize) + (Line ? 40 : 28);

    public override float MeasureHeight(ChromeBar bar) => 28;

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed)
    {
        PdfViewerTheme t = bar.Theme;
        ChromePainter.FillRounded(canvas, hover ? ChromePainter.Mix(C(t.Hover), C(t.Line), 0.5) : C(t.Hover), Bounds, 6);
        float x = Bounds.X + 8;
        if (Line)
        {
            ChromePainter.FillRounded(canvas, C(t.Foreground), new RectF(x, Bounds.Y + Bounds.Height / 2f - 1, 16, 2), 1);
            x += 22;
        }
        ChromePainter.DrawText(canvas, Text(), new RectF(x, Bounds.Y, Bounds.Right - x - 14, Bounds.Height), ChromePainter.TextSize, C(t.Foreground));
        const float a = 9;
        ChromePainter.DrawIcon(canvas, PdfIconSet.Default(PdfIcon.ChevronDown), new RectF(Bounds.Right - 14, Bounds.Y + (Bounds.Height - a) / 2, a, a), C(t.Muted));
    }

    public override void OnClick(ChromeBar bar, PointF p) => Click(this);
}

/// <summary>A drop-down showing a current choice (the mode selector of narrow screens).</summary>
internal sealed class ChromeSelector : ChromeItem
{
    public ChromeSelector(Func<string> text, Action<ChromeSelector> click)
    {
        Text = text;
        Click = click;
    }

    public Func<string> Text { get; }
    public Action<ChromeSelector> Click { get; }

    public override float MeasureWidth(ChromeBar bar) => ChromePainter.MeasureWidth(Text(), ChromePainter.TabTextSize, true) + 36;

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed)
    {
        PdfViewerTheme t = bar.Theme;
        var r = new RectF(Bounds.X + 0.5f, Bounds.Y + 0.5f, Bounds.Width - 1, Bounds.Height - 1);
        if (hover || pressed)
            ChromePainter.FillRounded(canvas, C(t.Hover), r, 7);
        ChromePainter.StrokeRounded(canvas, C(t.Line), r, 7);
        ChromePainter.DrawText(canvas, Text(), new RectF(Bounds.X + 10, Bounds.Y, Bounds.Width - 30, Bounds.Height), ChromePainter.TabTextSize, C(t.Foreground), true);
        const float a = 12;
        ChromePainter.DrawIcon(canvas, PdfIconSet.Default(PdfIcon.ChevronDown), new RectF(Bounds.Right - 20, Bounds.Y + (Bounds.Height - a) / 2, a, a), C(t.Muted));
    }

    public override void OnClick(ChromeBar bar, PointF p) => Click(this);
}

/// <summary>A segmented switch (the sidebar's Pages · Outline · Attachments).</summary>
internal sealed class ChromeSegments : ChromeItem
{
    private readonly Action<int> _select;

    public ChromeSegments(Action<int> select) => _select = select;

    /// <summary>The segments: an id and a text.</summary>
    public List<(int Id, string Text)> Segments { get; } = new();

    public int Selected { get; set; }

    /// <summary>The width (0: the texts' width).</summary>
    public float Width { get; set; }

    public override float MeasureWidth(ChromeBar bar) =>
        Width > 0 ? Width : Segments.Sum(s => ChromePainter.MeasureWidth(s.Text, ChromePainter.TextSize) + 20) + 6;

    public override float MeasureHeight(ChromeBar bar) => 32;

    private RectF SegmentBounds(int index)
    {
        // Widths after the texts, spread over the switch.
        float[] widths = Segments.Select(s => ChromePainter.MeasureWidth(s.Text, ChromePainter.TextSize) + 12).ToArray();
        float inner = Bounds.Width - 6, total = Math.Max(1, widths.Sum());
        float extra = (inner - total) / Math.Max(1, widths.Length);
        float x0 = Bounds.X + 3;
        for (int i = 0; i < index; i++)
            x0 += widths[i] + extra;
        float w = index == widths.Length - 1 ? Bounds.Right - 3 - x0 : widths[index] + extra;
        return new RectF(x0, Bounds.Y + 3, w, Bounds.Height - 6);
    }

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed)
    {
        PdfViewerTheme t = bar.Theme;
        ChromePainter.FillRounded(canvas, C(t.Hover), Bounds, 8);
        for (int i = 0; i < Segments.Count; i++)
        {
            RectF r = SegmentBounds(i);
            bool selected = i == Selected;
            if (selected)
            {
                ChromePainter.DrawShadow(canvas, r, 6, Color.FromRgba(0, 0, 0, t.IsDark ? 70 : 28), 3);
                ChromePainter.FillRounded(canvas, t.IsDark ? C(t.Line) : C(t.Background), r, 6);
            }
            ChromePainter.DrawText(canvas, Segments[i].Text, r, ChromePainter.TextSize, C(selected ? t.Foreground : t.Muted), selected, HorizontalAlignment.Center);
        }
    }

    public override void OnClick(ChromeBar bar, PointF p)
    {
        for (int i = 0; i < Segments.Count; i++)
        {
            if (SegmentBounds(i).Contains(p))
            {
                _select(Segments[i].Id);
                return;
            }
        }
    }
}
