// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Globalization;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics.Controls;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>
/// The floating page navigator: a card at the bottom of the pages with previous, the page box (a page label or number
/// can be typed), "/ N" and next.
/// </summary>
internal sealed class PdfPageNavigator : Grid
{
    private const float ShadowSize = 12;
    private readonly PdfViewController _controller;
    private readonly Card _card;
    private readonly ChromeBar _prevBar, _nextBar;
    private readonly ChromeButton _prev, _next;
    private readonly Border _box;
    private readonly ChromeBar _ofBar;
    private readonly ChromeLabel _of;

    public PdfPageNavigator(PdfViewController controller)
    {
        _controller = controller;
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.End;
        Padding = new Thickness(ShadowSize + 6, ShadowSize + 6, ShadowSize + 6, ShadowSize + 6);
        ColumnSpacing = 4;
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        _card = new Card(this) { Margin = new Thickness(-(ShadowSize + 6)) };
        _prevBar = new ChromeBar(controller, 32) { SidePadding = 0, BottomLine = false, BarBackground = () => controller.Theme.Background, WidthRequest = 32 };
        _prev = _prevBar.Add(new ChromeButton(() => controller.Icons[PdfIcon.Previous], controller.Strings["Page.Previous"], _ => controller.PreviousPage()) { Name = "Page.Previous" }, ChromeZone.Left);
        _nextBar = new ChromeBar(controller, 32) { SidePadding = 0, BottomLine = false, BarBackground = () => controller.Theme.Background, WidthRequest = 32 };
        _next = _nextBar.Add(new ChromeButton(() => controller.Icons[PdfIcon.Next], controller.Strings["Page.Next"], _ => controller.NextPage()) { Name = "Page.Next" }, ChromeZone.Left);

        PageBox = new Entry
        {
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalOptions = LayoutOptions.Center,
            FontSize = ChromePainter.TextSize,
            BackgroundColor = Colors.Transparent,
            AutomationId = "PdfPageBox",
        };
        PageBox.HandlerChanged += (_, _) =>
        {
            if (PageBox.Handler?.PlatformView is MgTextBoxView view)
            {
                view.ShowFrame = false;
                view.KeyDown += (_, e) =>
                {
                    if (e.Key == "Enter")
                    {
                        PageEntered?.Invoke(this, PageBox.Text ?? string.Empty);
                        UpdatePage();
                        Done?.Invoke(this, EventArgs.Empty);
                        e.Handled = true;
                    }
                    else if (e.Key == "Escape")
                    {
                        UpdatePage(force: true);
                        Done?.Invoke(this, EventArgs.Empty);
                        e.Handled = true;
                    }
                };
            }
        };
        PageBox.Focused += (_, _) =>
        {
            _box!.Stroke = ChromePainter.C(_controller.Theme.Accent);
            PageBox.CursorPosition = 0;
            PageBox.SelectionLength = PageBox.Text?.Length ?? 0;
        };
        PageBox.Unfocused += (_, _) =>
        {
            _box!.Stroke = Colors.Transparent;
            UpdatePage(force: true);
        };
        _box = new Border
        {
            Content = PageBox,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            StrokeThickness = 1.5,
            Stroke = Colors.Transparent,
            HeightRequest = 28,
            MinimumWidthRequest = 44,
            Padding = new Thickness(4, 0),
            VerticalOptions = LayoutOptions.Center,
        };
        _ofBar = new ChromeBar(controller, 32) { SidePadding = 2, BottomLine = false, BarBackground = () => controller.Theme.Background };
        _of = _ofBar.Add(new ChromeLabel(string.Empty) { Name = "Page.Of" }, ChromeZone.Left);

        this.Add(_card, 0, 0);
        Grid.SetColumnSpan((BindableObject)_card, 4);
        this.Add(_prevBar, 0, 0);
        this.Add(_box, 1, 0);
        this.Add(_ofBar, 2, 0);
        this.Add(_nextBar, 3, 0);

        controller.CurrentPageChanged += (_, _) => UpdatePage();
        controller.DocumentChanged += (_, _) => UpdatePage(force: true);
        controller.Strings.Changed += (_, _) =>
        {
            _prev.ToolTip = controller.Strings["Page.Previous"];
            _next.ToolTip = controller.Strings["Page.Next"];
            UpdatePage();
        };
        controller.Theme.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
        UpdatePage(force: true);
    }

    /// <summary>The page box.</summary>
    public Entry PageBox { get; }

    /// <summary>A page label or number was typed in the page box (the viewer goes there).</summary>
    public event EventHandler<string>? PageEntered;

    /// <summary>Enter or Escape in the page box: the focus goes back to the pages.</summary>
    public event EventHandler? Done;

    private void ApplyTheme()
    {
        PdfViewerTheme t = _controller.Theme;
        _box.BackgroundColor = ChromePainter.C(t.Hover);
        PageBox.TextColor = ChromePainter.C(t.Foreground);
        _card.Invalidate();
        _prevBar.Invalidate();
        _nextBar.Invalidate();
        _ofBar.Invalidate();
    }

    /// <summary>Shows the current page and the page count.</summary>
    public void UpdatePage(bool force = false)
    {
        PdfViewController c = _controller;
        int count = c.PageCount;
        if (force || !PageBox.IsFocused)
        {
            string label = c.Document is { IsDisposed: false } doc && count > 0 ? doc.GetPage(Math.Clamp(c.CurrentPageIndex, 0, count - 1)).Label : string.Empty;
            PageBox.Text = label;
            _box.WidthRequest = Math.Max(44, ChromePainter.MeasureWidth(label.Length == 0 ? "000" : label, ChromePainter.TextSize) + 24);
        }
        _of.Text = string.Format(CultureInfo.CurrentCulture, c.Strings["Page.Of"], count);
        _of.TextSize = ChromePainter.TextSize;
        _ofBar.WidthRequest = _ofBar.ContentWidth;
        _ofBar.Relayout();
        _prev.Enabled = count > 0 && c.CurrentPageIndex > 0;
        _next.Enabled = count > 0 && c.CurrentPageIndex < count - 1;
        _prevBar.Invalidate();
        _nextBar.Invalidate();
    }

    /// <summary>The card with its shadow, behind the navigator's parts.</summary>
    private sealed class Card : ChromeView
    {
        public Card(PdfPageNavigator navigator) : base(navigator._controller)
        {
        }

        protected override void Paint(ICanvas canvas, RectF bounds)
        {
            PdfViewerTheme t = Theme;
            var r = new RectF(bounds.X + ShadowSize, bounds.Y + ShadowSize, bounds.Width - 2 * ShadowSize, bounds.Height - 2 * ShadowSize);
            const float radius = 12;
            ChromePainter.DrawShadow(canvas, r, radius, Color.FromRgba(0, 0, 0, t.IsDark ? 120 : 50));
            ChromePainter.FillRounded(canvas, ChromePainter.C(t.Background), r, radius);
            ChromePainter.StrokeRounded(canvas, ChromePainter.C(t.Line), new RectF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), radius);
        }

        /// <summary>Only the card takes pointers (not its shadow).</summary>
        protected override void OnPointerDown(ChromePointer p)
        {
        }
    }
}
