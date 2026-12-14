// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Linq;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using Microsoft.Maui.Platform.MauiGraphics.Controls;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>A themed text field: a rounded box with an icon, a borderless entry and optional buttons on the right.</summary>
internal sealed class ChromeField : Grid
{
    private readonly PdfViewController _controller;
    private readonly FrameView _frame;

    public ChromeField(PdfViewController controller, PdfIcon icon, float height = 38)
    {
        _controller = controller;
        HeightRequest = height;
        ColumnDefinitions.Add(new ColumnDefinition(new GridLength(36)));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        _frame = new FrameView(this, icon);
        Entry = new Entry { VerticalOptions = LayoutOptions.Center, FontSize = ChromePainter.TextSize, Margin = new Thickness(0, 1, 4, 0) };
        Entry.HandlerChanged += (_, _) =>
        {
            if (Entry.Handler?.PlatformView is MgTextBoxView box)
            {
                box.ShowFrame = false;
                box.KeyDown += (_, e) => KeyDown?.Invoke(this, e);
            }
        };
        Entry.Focused += (_, _) => _frame.Invalidate();
        Entry.Unfocused += (_, _) => _frame.Invalidate();
        Buttons = new ChromeBar(controller, height - 4) { BarBackground = () => controller.Theme.Background, BottomLine = false, SidePadding = 2, CenterOnBar = false, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 2, 0) };

        this.Add(_frame, 0, 0);
        Grid.SetColumnSpan((BindableObject)_frame, 3);
        this.Add(Entry, 1, 0);
        this.Add(Buttons, 2, 0);
        controller.Theme.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    public Entry Entry { get; }

    /// <summary>Buttons inside the field, on the right (their right zone).</summary>
    public ChromeBar Buttons { get; }

    /// <summary>A key pressed in the entry, before the entry handles it (set Handled to take it).</summary>
    public event EventHandler<MgKeyEventArgs>? KeyDown;

    public string Text
    {
        get => Entry.Text ?? string.Empty;
        set => Entry.Text = value;
    }

    public void FocusEntry(bool selectAll = true)
    {
        Entry.Focus();
        if (selectAll)
        {
            Entry.CursorPosition = 0;
            Entry.SelectionLength = Text.Length;
        }
    }

    /// <summary>Lays out the buttons again after one changed its size or visibility.</summary>
    public void RelayoutButtons()
    {
        Buttons.Relayout();
        Buttons.WidthRequest = Math.Max(0, Buttons.ContentWidth);
    }

    private void ApplyTheme()
    {
        PdfViewerTheme t = _controller.Theme;
        Entry.TextColor = ChromePainter.C(t.Foreground);
        Entry.PlaceholderColor = ChromePainter.C(t.Muted);
        Entry.BackgroundColor = Colors.Transparent;
        _frame.Invalidate();
    }

    /// <summary>Draws the box and the icon behind the entry; a press anywhere on it focuses the entry.</summary>
    private sealed class FrameView : ChromeView
    {
        private readonly ChromeField _field;
        private readonly PdfIcon _icon;

        public FrameView(ChromeField field, PdfIcon icon) : base(field._controller)
        {
            _field = field;
            _icon = icon;
        }

        protected override void OnPointerDown(ChromePointer p) => _field.FocusEntry(selectAll: false);

        protected override void Paint(ICanvas canvas, RectF bounds)
        {
            PdfViewerTheme t = Theme;
            var r = new RectF(0.5f, 0.5f, bounds.Width - 1, bounds.Height - 1);
            ChromePainter.FillRounded(canvas, ChromePainter.C(t.Background), r, 8);
            bool focused = _field.Entry.IsFocused;
            ChromePainter.StrokeRounded(canvas, ChromePainter.C(focused ? t.Accent : t.Line), r, 8, focused ? 1.5f : 1);
            const float s = 18;
            ChromePainter.DrawIcon(canvas, Controller.Icons[_icon], new RectF(10, (bounds.Height - s) / 2, s, s), ChromePainter.C(t.Muted));
        }
    }
}
