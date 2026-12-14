// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.ObjectModel;
using System.Windows.Input;
using Microsoft.Maui.Controls;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>
/// An application's button for XAML (<see cref="PdfViewer.ToolbarItems"/>). Its binding context is the viewer's, so
/// <c>Command="{Binding ShareCommand}"</c> binds to the page's view model.
/// </summary>
public class PdfToolbarButton : BindableObject
{
    public static readonly BindableProperty CommandProperty = BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(PdfToolbarButton));
    public static readonly BindableProperty CommandParameterProperty = BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(PdfToolbarButton));

    /// <summary>Where the button goes.</summary>
    public PdfToolbarZone Zone { get; set; } = PdfToolbarZone.Right;

    /// <summary>For a tool row: its mode.</summary>
    public PdfViewerMode Mode { get; set; } = PdfViewerMode.Annotate;

    /// <summary>The icon as SVG path data on a 24×24 grid (stroked).</summary>
    public string? IconPath { get; set; }

    /// <summary>The icon (instead of <see cref="IconPath"/>).</summary>
    public PdfIconData? Icon { get; set; }

    /// <summary>The tooltip (or the menu item's text).</summary>
    public string ToolTip { get; set; } = string.Empty;

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    /// <summary>Raised on click (besides <see cref="Command"/>).</summary>
    public event EventHandler? Clicked;

    internal void SetContext(object? context) => SetInheritedBindingContext(this, context);

    internal virtual PdfToolbarItem ToItem() => new()
    {
        Id = "xaml:" + ToolTip,
        Icon = Icon ?? (IconPath != null ? PdfIconData.FromSvgPath(IconPath) : null),
        Text = ToolTip,
        Zone = Zone,
        Mode = Mode,
        Click = _ =>
        {
            Clicked?.Invoke(this, EventArgs.Empty);
            if (Command?.CanExecute(CommandParameter) == true)
                Command.Execute(CommandParameter);
        },
    };
}

/// <summary>A built-in tool in an application mode (XAML).</summary>
public sealed class PdfToolItem : PdfToolbarButton
{
    public PdfTool Tool { get; set; }

    internal override PdfToolbarItem ToItem()
    {
        PdfToolbarItem item = PdfToolbarItem.ForTool(Tool);
        if (Icon != null || IconPath != null)
            item.Icon = Icon ?? PdfIconData.FromSvgPath(IconPath!);
        if (ToolTip.Length > 0)
            item.Text = ToolTip;
        return item;
    }
}

/// <summary>An application mode for XAML (<see cref="PdfViewer.CustomModes"/>).</summary>
[ContentProperty(nameof(Items))]
public sealed class PdfMode : BindableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Header { get; set; } = string.Empty;

    /// <summary>The tab's icon (icon tabs, phone list) as SVG path data on a 24×24 grid.</summary>
    public string? IconPath { get; set; }

    /// <summary>The items of its tool row: <see cref="PdfToolItem"/> (built-in tools) and <see cref="PdfToolbarButton"/>.</summary>
    public ObservableCollection<PdfToolbarButton> Items { get; } = new();

    internal void SetContext(object? context)
    {
        SetInheritedBindingContext(this, context);
        foreach (PdfToolbarButton b in Items)
            b.SetContext(context);
    }

    internal PdfCustomMode ToMode()
    {
        var mode = new PdfCustomMode(Id, Header, IconPath != null ? PdfIconData.FromSvgPath(IconPath) : null);
        foreach (PdfToolbarButton b in Items)
        {
            PdfToolbarItem item = b.ToItem();
            item.Zone = PdfToolbarZone.ToolRow;
            item.Mode = PdfViewerMode.Custom;
            mode.Items.Add(item);
        }
        return mode;
    }
}
