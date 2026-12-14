// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using MauiNt.Modern;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using Microsoft.Maui.Platform.MauiGraphics.Controls;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>
/// The resource keys of the viewer's colors: a <see cref="Color"/> with one of these keys in the application's (or a
/// page's) resources overrides the color of <see cref="PdfViewer.Theme"/>.
/// </summary>
public static class PdfViewerColors
{
    public const string Background = "PdfViewer.Background";
    public const string Foreground = "PdfViewer.Foreground";
    public const string Muted = "PdfViewer.Muted";
    public const string Line = "PdfViewer.Line";
    public const string Hover = "PdfViewer.Hover";
    public const string Accent = "PdfViewer.Accent";
    public const string AccentSoft = "PdfViewer.AccentSoft";
    public const string ToolRow = "PdfViewer.ToolRow";
    public const string Canvas = "PdfViewer.Canvas";
    public const string Danger = "PdfViewer.Danger";
    public const string PageShadow = "PdfViewer.PageShadow";

    /// <summary>Every key.</summary>
    public static IReadOnlyList<string> All { get; } = [Background, Foreground, Muted, Line, Hover, Accent, AccentSoft, ToolRow, Canvas, Danger, PageShadow];

    internal static void Set(PdfViewerTheme theme, string key, PdfColor c)
    {
        switch (key)
        {
            case Background: theme.Background = c; break;
            case Foreground: theme.Foreground = c; break;
            case Muted: theme.Muted = c; break;
            case Line: theme.Line = c; break;
            case Hover: theme.Hover = c; break;
            case Accent: theme.Accent = c; break;
            case AccentSoft: theme.AccentSoft = c; break;
            case ToolRow: theme.ToolRow = c; break;
            case Canvas: theme.Canvas = c; break;
            case Danger: theme.Danger = c; break;
            case PageShadow: theme.PageShadow = c; break;
        }
    }
}

// The bar, the tool rows and the menus, built from Controller.Toolbar (and rebuilt when it, the texts or the layout
// change); their states follow the controller. The theme follows the application's (light or dark).
public partial class PdfViewer
{
    private readonly ChromeBar _bar;
    private readonly ChromeBar _toolRow;
    private ChromeZoom? _zoom;
    private readonly List<Action> _updaters = new();
    private readonly List<PdfToolbarItem> _xamlItems = new();
    private readonly List<PdfCustomMode> _xamlModes = new();
    private ChromeLabel? _redactCount;
    private bool _redactTextMode, _rebuilding, _rebuildPosted, _syncingOptions, _applyingTheme;
    private PdfViewerTheme? _preset;

    private static readonly (string Key, string English, PdfColor Color)[] s_markers =
    [
        ("Color.Yellow", "Yellow", PdfColor.FromRgb(255, 226, 64)), ("Color.Green", "Green", PdfColor.FromRgb(134, 239, 172)),
        ("Color.Blue", "Blue", PdfColor.FromRgb(147, 197, 253)), ("Color.Pink", "Pink", PdfColor.FromRgb(249, 168, 212)),
        ("Color.Orange", "Orange", PdfColor.FromRgb(253, 186, 116)),
    ];

    private static readonly (string Key, string English, PdfColor Color)[] s_pens =
    [
        ("Color.Red", "Red", PdfColor.FromRgb(220, 38, 38)), ("Color.Blue", "Blue", PdfColor.FromRgb(37, 99, 235)),
        ("Color.Green", "Green", PdfColor.FromRgb(22, 163, 74)), ("Color.Black", "Black", PdfColor.Black),
        ("Color.Orange", "Orange", PdfColor.FromRgb(234, 88, 12)), ("Color.Purple", "Purple", PdfColor.FromRgb(126, 34, 206)),
    ];

    private static readonly double[] s_inkWidths = [0.5, 1, 2, 3, 5, 8, 12];
    private static readonly double[] s_fontSizes = [8, 9, 10, 11, 12, 14, 16, 18, 24, 36, 48];

    // ---- public API: options, theme, icons, texts ----

    /// <summary>What the toolbar offers: modes, tools, features, tab style, application items and modes (shared with the WinForms and WPF viewers).</summary>
    public PdfToolbarOptions Toolbar => Controller.Toolbar;

    /// <summary>
    /// The colors of the chrome: the light or dark preset after the application's theme. Change any; colors with the
    /// keys of <see cref="PdfViewerColors"/> in the resources override them.
    /// </summary>
    public PdfViewerTheme Theme => Controller.Theme;

    /// <summary>The icons (replace any: <c>viewer.Icons[PdfIcon.Search] = PdfIconData.FromSvgPath("...")</c>).</summary>
    public PdfIconSet Icons => Controller.Icons;

    /// <summary>The texts (translate any: <c>viewer.Strings["Mode.Annotate"] = "Kommentieren"</c>).</summary>
    public PdfViewerStrings Strings => Controller.Strings;

    public static readonly BindableProperty ModesProperty = BindableProperty.Create(nameof(Modes), typeof(PdfModes), typeof(PdfViewer), PdfModes.All,
        propertyChanged: (b, _, n) => ((PdfViewer)b).SyncOption(v => v.Toolbar.Modes = (PdfModes)n));

    public static readonly BindableProperty FeaturesProperty = BindableProperty.Create(nameof(Features), typeof(PdfFeatures), typeof(PdfViewer), PdfFeatures.All,
        propertyChanged: (b, _, n) => ((PdfViewer)b).SyncOption(v => v.Toolbar.Features = (PdfFeatures)n));

    public static readonly BindableProperty TabStyleProperty = BindableProperty.Create(nameof(TabStyle), typeof(PdfTabStyle), typeof(PdfViewer), PdfTabStyle.Text,
        propertyChanged: (b, _, n) => ((PdfViewer)b).SyncOption(v => v.Toolbar.TabStyle = (PdfTabStyle)n));

    /// <summary>The modes offered as tabs (<see cref="PdfToolbarOptions.Modes"/>); XAML: <c>Modes="Annotate, FillAndSign"</c>.</summary>
    public PdfModes Modes
    {
        get => (PdfModes)GetValue(ModesProperty);
        set => SetValue(ModesProperty, value);
    }

    /// <summary>The parts of the viewer shown (<see cref="PdfToolbarOptions.Features"/>).</summary>
    public PdfFeatures Features
    {
        get => (PdfFeatures)GetValue(FeaturesProperty);
        set => SetValue(FeaturesProperty, value);
    }

    /// <summary>Text or icon tabs (<see cref="PdfToolbarOptions.TabStyle"/>).</summary>
    public PdfTabStyle TabStyle
    {
        get => (PdfTabStyle)GetValue(TabStyleProperty);
        set => SetValue(TabStyleProperty, value);
    }

    /// <summary>The application's buttons, for XAML (they join <see cref="PdfToolbarOptions.Items"/>); bindings see the viewer's binding context.</summary>
    public ObservableCollection<PdfToolbarButton> ToolbarItems { get; } = new();

    /// <summary>The application's modes, for XAML (they join <see cref="PdfToolbarOptions.CustomModes"/>).</summary>
    public ObservableCollection<PdfMode> CustomModes { get; } = new();

    /// <summary>The active mode (the tab, and the tool row under the bar).</summary>
    public PdfViewerMode Mode
    {
        get => Controller.Mode;
        set => Controller.Mode = value;
    }

    // ---- for tests and screenshots ----

    internal ChromeBar Bar => _bar;

    internal ChromeBar ToolRow => _toolRow;

    // ---- options ----

    private void SyncOption(Action<PdfViewer> set)
    {
        if (_syncingOptions)
            return;
        _syncingOptions = true;
        try
        {
            set(this);
        }
        finally
        {
            _syncingOptions = false;
        }
    }

    // The options changed in code: the bindable properties follow.
    private void SyncOptionsBack()
    {
        if (_syncingOptions)
            return;
        _syncingOptions = true;
        try
        {
            if (Modes != Toolbar.Modes)
                SetValue(ModesProperty, Toolbar.Modes);
            if (Features != Toolbar.Features)
                SetValue(FeaturesProperty, Toolbar.Features);
            if (TabStyle != Toolbar.TabStyle)
                SetValue(TabStyleProperty, Toolbar.TabStyle);
        }
        finally
        {
            _syncingOptions = false;
        }
    }

    // The XAML collections become core items and modes (replacing the ones made before).
    private void SyncXamlItems()
    {
        foreach (PdfToolbarItem item in _xamlItems)
            Toolbar.Items.Remove(item);
        foreach (PdfCustomMode mode in _xamlModes)
            Toolbar.CustomModes.Remove(mode);
        _xamlItems.Clear();
        _xamlModes.Clear();
        foreach (PdfToolbarButton button in ToolbarItems)
        {
            PdfToolbarItem item = button.ToItem();
            _xamlItems.Add(item);
            Toolbar.Items.Add(item);
        }
        foreach (PdfMode mode in CustomModes)
        {
            PdfCustomMode custom = mode.ToMode();
            _xamlModes.Add(custom);
            Toolbar.CustomModes.Add(custom);
        }
        SyncItemContexts();
    }

    private void SyncItemContexts()
    {
        foreach (PdfToolbarButton button in ToolbarItems)
            button.SetContext(BindingContext);
        foreach (PdfMode mode in CustomModes)
            mode.SetContext(BindingContext);
    }

    // ---- setup ----

    private void InitializeChrome()
    {
        Theme.Changed += (_, _) => OnThemeChanged();
        Toolbar.Changed += (_, _) =>
        {
            SyncOptionsBack();
            RequestRebuild();
        };
        Icons.Changed += (_, _) => RequestRebuild();
        Strings.Changed += (_, _) => RequestRebuild();
        ToolbarItems.CollectionChanged += (_, _) => SyncXamlItems();
        CustomModes.CollectionChanged += (_, _) => SyncXamlItems();
        if (Application.Current is { } app)
            app.RequestedThemeChanged += (_, _) => Dispatcher.Dispatch(() => ApplyPreset(force: false));
        HandlerChanged += (_, _) =>
        {
            if (Handler == null)
                return;
            ApplyPreset(force: false);
            ApplyResourceColors();
            SyncXamlItems();
            RebuildChrome();
        };
        OnThemeChanged();
    }

    /// <summary>Takes the light or dark preset after the application's theme, unless the application changed the colors.</summary>
    private void ApplyPreset(bool force)
    {
        PdfViewerTheme preset = ModernTheme.IsDark ? PdfViewerTheme.Dark : PdfViewerTheme.Light;
        if (!force && (_preset == null || !SameColors(Theme, _preset)))
            return;
        _preset = preset;
        if (!SameColors(Theme, preset))
        {
            Theme.CopyFrom(preset);
            ApplyResourceColors();
            _preset = Clone(Theme);
        }
    }

    // Colors with the keys of PdfViewerColors in the resources (the viewer's, its page's, the application's).
    private void ApplyResourceColors()
    {
        bool any = false;
        foreach (string key in PdfViewerColors.All)
        {
            if (ModernTheme.Find(this, key) is { } color)
            {
                PdfViewerColors.Set(Theme, key, ChromePainter.ToPdfColor(color));
                any = true;
            }
        }
        if (any && _preset != null)
            _preset = Clone(Theme);
    }

    private static PdfViewerTheme Clone(PdfViewerTheme t) =>
        new(t.Background, t.Foreground, t.Muted, t.Line, t.Hover, t.Accent, t.AccentSoft, t.ToolRow, t.Canvas, t.Danger, t.PageShadow, t.IsDark);

    private static bool SameColors(PdfViewerTheme a, PdfViewerTheme b) =>
        a.Background == b.Background && a.Foreground == b.Foreground && a.Muted == b.Muted && a.Line == b.Line && a.Hover == b.Hover
        && a.Accent == b.Accent && a.AccentSoft == b.AccentSoft && a.ToolRow == b.ToolRow && a.Canvas == b.Canvas && a.Danger == b.Danger
        && a.PageShadow == b.PageShadow;

    private void OnThemeChanged()
    {
        if (_applyingTheme)
            return;
        _applyingTheme = true;
        try
        {
            PdfViewerTheme t = Theme;
            BackgroundColor = ChromePainter.C(t.Canvas);
            _pagesArea.BackgroundColor = ChromePainter.C(t.Canvas);
            _emptyText.TextColor = ChromePainter.C(t.Muted);
            _inputProxy.TextColor = Colors.Transparent;
            _bar.Invalidate();
            _toolRow.Invalidate();
            PageView.Invalidate();
        }
        finally
        {
            _applyingTheme = false;
        }
    }

    // ---- building ----

    private bool HasDocument => Document != null;

    private PdfModes EffectiveModes => AllowEditing ? Toolbar.Modes : PdfModes.None;

    private IEnumerable<PdfCustomMode> EffectiveCustomModes => AllowEditing ? Toolbar.CustomModes : [];

    private bool HasTabs => EffectiveModes != PdfModes.None || EffectiveCustomModes.Any();

    /// <summary>The modes offered, in order: View, the built-in ones, the application's.</summary>
    private IEnumerable<(PdfViewerMode Mode, string? Id, string Text, PdfIconData Icon)> Tabs
    {
        get
        {
            yield return (PdfViewerMode.View, null, Strings["Mode.View"], Icons[PdfIcon.Select]);
            PdfModes modes = EffectiveModes;
            if (modes.HasFlag(PdfModes.Annotate))
                yield return (PdfViewerMode.Annotate, null, Strings["Mode.Annotate"], Icons[PdfIcon.Highlight]);
            if (modes.HasFlag(PdfModes.FillAndSign))
                yield return (PdfViewerMode.FillAndSign, null, Strings["Mode.FillAndSign"], Icons[PdfIcon.Signature]);
            if (modes.HasFlag(PdfModes.Redact))
                yield return (PdfViewerMode.Redact, null, Strings["Mode.Redact"], Icons[PdfIcon.RedactArea]);
            foreach (PdfCustomMode custom in EffectiveCustomModes)
                yield return (PdfViewerMode.Custom, custom.Id, custom.Header, custom.Icon ?? Icons[PdfIcon.More]);
        }
    }

    private bool IsCurrent(PdfViewerMode mode, string? id) => Controller.Mode == mode && (mode != PdfViewerMode.Custom || Controller.CustomModeId == id);

    private void SetMode(PdfViewerMode mode, string? id)
    {
        if (mode == PdfViewerMode.Custom && id != null)
            Controller.SetCustomMode(id);
        else
            Controller.Mode = mode;
    }

    private string CurrentModeText => Tabs.FirstOrDefault(t => IsCurrent(t.Mode, t.Id)).Text ?? Strings["Mode.View"];

    internal static PdfIcon IconOf(PdfTool tool) => tool switch
    {
        PdfTool.Pan => PdfIcon.Hand,
        PdfTool.Highlight => PdfIcon.Highlight,
        PdfTool.Underline => PdfIcon.Underline,
        PdfTool.StrikeOut => PdfIcon.StrikeOut,
        PdfTool.Ink => PdfIcon.Draw,
        PdfTool.Text => PdfIcon.Text,
        PdfTool.Note => PdfIcon.Note,
        PdfTool.Stamp => PdfIcon.Stamp,
        PdfTool.Signature => PdfIcon.Signature,
        PdfTool.Redact => PdfIcon.RedactArea,
        _ => PdfIcon.Select,
    };

    private static string KeyOf(PdfTool tool) => tool switch
    {
        PdfTool.Pan => "Tool.Hand",
        PdfTool.Ink => "Tool.Draw",
        PdfTool.Redact => "Tool.RedactArea",
        _ => "Tool." + tool,
    };

    private void RequestRebuild()
    {
        if (_rebuildPosted)
            return;
        _rebuildPosted = true;
        Dispatcher.Dispatch(() =>
        {
            _rebuildPosted = false;
            RebuildChrome();
        });
    }

    /// <summary>Builds the bar and the tool row again (options, texts, layout or editing changed).</summary>
    private void RebuildChrome()
    {
        if (_rebuilding)
            return;
        _rebuilding = true;
        try
        {
            // A mode that is no longer offered goes back to View.
            if (!Tabs.Any(t => IsCurrent(t.Mode, t.Id)))
                Controller.Mode = PdfViewerMode.View;
            _updaters.Clear();
            BuildBar();
            BuildToolRow();
            _bar.IsVisible = ShowToolbar;
            _navigator.IsVisible = Toolbar.Has(PdfFeatures.PageNavigator) && HasDocument;
            _emptyText.Text = Strings.Get("Viewer.Empty", "Open a PDF document");
            if (_rightPanel == PdfRightPanel.Search && !Toolbar.Has(PdfFeatures.Search) || _rightPanel == PdfRightPanel.Comments && !Toolbar.Has(PdfFeatures.Comments))
                _rightPanel = PdfRightPanel.None;
            LayoutPanes();
            UpdateStates();
        }
        finally
        {
            _rebuilding = false;
        }
    }

    private ChromeButton Button(PdfIcon icon, string key, Action click, Func<bool>? isChecked = null, Func<bool>? isEnabled = null, string? shortcut = null)
    {
        var button = new ChromeButton(() => Icons[icon], Strings[key] + (shortcut != null ? $" ({shortcut})" : string.Empty), _ => click()) { Name = key };
        _updaters.Add(() =>
        {
            if (isChecked != null)
                button.Checked = isChecked();
            if (isEnabled != null)
                button.Enabled = isEnabled();
        });
        return button;
    }

    private ChromeButton ToolButton(PdfTool tool, Func<PdfIconData>? icon = null, string? text = null)
    {
        var button = new ChromeButton(icon ?? (() => Icons[IconOf(tool)]), text ?? Strings[KeyOf(tool)], _ =>
        {
            _redactTextMode = false;
            Controller.Tool = Controller.Tool == tool && tool != PdfTool.Select ? PdfTool.Select : tool;
        }) { Name = KeyOf(tool) };
        _updaters.Add(() =>
        {
            button.Checked = Controller.Tool == tool && !(_redactTextMode && tool == PdfTool.Select);
            button.Enabled = HasDocument;
        });
        return button;
    }

    private ChromeButton AppButton(PdfToolbarItem item)
    {
        if (item.Tool is PdfTool tool)
        {
            ChromeButton b = ToolButton(tool, item.Icon != null ? () => item.Icon : null, item.Text.Length > 0 ? item.Text : null);
            b.Name = item.Id;
            return b;
        }
        var button = new ChromeButton(() => item.Icon ?? Icons[PdfIcon.More], item.Text, _ => item.Click?.Invoke(Controller)) { Name = item.Id };
        _updaters.Add(() => button.Enabled = item.IsEnabled);
        return button;
    }

    /// <summary>Adds groups of items to a zone with separators between the non-empty ones.</summary>
    private static void AddGroups(ChromeBar bar, ChromeZone zone, params IEnumerable<ChromeItem>[] groups)
    {
        bool first = true;
        foreach (IEnumerable<ChromeItem> group in groups)
        {
            var items = group.ToList();
            if (items.Count == 0)
                continue;
            if (!first)
                bar.Add(new ChromeSeparator(), zone);
            first = false;
            foreach (ChromeItem item in items)
                bar.Add(item, zone);
        }
    }

    private void BuildBar()
    {
        _bar.Clear();
        _zoom = null;
        PdfToolbarOptions o = Toolbar;
        var nav = new List<ChromeItem>();
        if (o.Has(PdfFeatures.Menu))
            nav.Add(Button(PdfIcon.Menu, "Menu", ShowMainMenu));
        if (o.Has(PdfFeatures.Sidebar) && _sidebar.HasPanels)
            nav.Add(Button(PdfIcon.Sidebar, "Sidebar", () => ShowSidebar = !SidebarVisible, () => SidebarVisible, shortcut: "F4"));
        var appLeft = o.Items.Where(i => i.Zone == PdfToolbarZone.Left).Select(AppButton).Cast<ChromeItem>().ToList();
        var appRight = o.Items.Where(i => i.Zone == PdfToolbarZone.Right).Select(AppButton).Cast<ChromeItem>().ToList();
        var right = new List<ChromeItem>();
        if (o.Has(PdfFeatures.Search))
            right.Add(Button(PdfIcon.Search, "Search", () => ToggleRightPanel(PdfRightPanel.Search), () => _rightPanel == PdfRightPanel.Search, () => HasDocument, "Ctrl+F"));

        if (_phone)
        {
            AddGroups(_bar, ChromeZone.Left, nav);
            if (HasTabs)
                _bar.Add(new ChromeSelector(() => CurrentModeText, s => ShowModeMenu(s)) { Name = "Modes" }, ChromeZone.Center);
            bool more = o.Has(PdfFeatures.Comments) || o.Has(PdfFeatures.Tools) || o.Has(PdfFeatures.Zoom) || appLeft.Count > 0 || appRight.Count > 0;
            if (more)
                right.Add(Button(PdfIcon.More, "More", ShowMoreMenu));
            AddGroups(_bar, ChromeZone.Right, right);
            return;
        }

        var zoom = new List<ChromeItem>();
        if (o.Has(PdfFeatures.Zoom))
        {
            var z = new ChromeZoom(Controller) { Name = "Zoom" };
            _zoom = z;
            _updaters.Add(() => z.Enabled = HasDocument);
            zoom.Add(z);
        }
        var tools = new List<ChromeItem>();
        if (o.Has(PdfFeatures.Tools))
        {
            tools.Add(ToolButton(PdfTool.Pan));
            tools.Add(ToolButton(PdfTool.Select));
        }
        AddGroups(_bar, ChromeZone.Left, nav, zoom, tools, appLeft);
        if (HasTabs)
        {
            foreach ((PdfViewerMode mode, string? id, string text, PdfIconData icon) in Tabs)
            {
                var tab = new ChromeTab(text, () => icon, () => SetMode(mode, id)) { ShowIcon = o.TabStyle == PdfTabStyle.Icons, Name = "Tab." + (id ?? mode.ToString()) };
                if (tab.ShowIcon)
                    tab.ToolTip = text;
                _updaters.Add(() =>
                {
                    tab.Checked = IsCurrent(mode, id);
                    tab.Enabled = mode == PdfViewerMode.View || HasDocument;
                });
                _bar.Add(tab, ChromeZone.Center);
            }
        }
        if (o.Has(PdfFeatures.Comments))
            right.Add(Button(PdfIcon.Comments, "Comments", () => ToggleRightPanel(PdfRightPanel.Comments), () => _rightPanel == PdfRightPanel.Comments, () => HasDocument));
        AddGroups(_bar, ChromeZone.Right, appRight, right);
    }

    private void ToggleRightPanel(PdfRightPanel panel)
    {
        if (_rightPanel == panel)
            RightPanel = PdfRightPanel.None;
        else if (panel == PdfRightPanel.Search)
            FocusSearch();
        else
            RightPanel = panel;
    }

    private void BuildToolRow()
    {
        _toolRow.Clear();
        _redactCount = null;
        PdfViewController c = Controller;
        var appItems = Toolbar.Items.Where(i => i.Zone == PdfToolbarZone.ToolRow && i.Mode == c.Mode && c.Mode != PdfViewerMode.Custom).Select(AppButton).Cast<ChromeItem>().ToList();
        ChromeButton undo = Button(PdfIcon.Undo, "Undo", c.Undo, isEnabled: () => c.CanUndo, shortcut: "Ctrl+Z");
        ChromeButton redo = Button(PdfIcon.Redo, "Redo", c.Redo, isEnabled: () => c.CanRedo, shortcut: "Ctrl+Y");
        ChromeButton delete = Button(PdfIcon.Delete, "Delete", c.DeleteSelectedAnnotation, isEnabled: () => c.SelectedAnnotation != null, shortcut: "Del");
        _updaters.Add(() =>
        {
            undo.ToolTip = (c.CanUndo ? $"{Strings["Undo"]} {c.UndoDescription}" : Strings["Undo"]) + " (Ctrl+Z)";
            redo.ToolTip = (c.CanRedo ? $"{Strings["Redo"]} {c.RedoDescription}" : Strings["Redo"]) + " (Ctrl+Y)";
        });
        var history = new List<ChromeItem> { undo, redo, delete };
        switch (c.Mode)
        {
            case PdfViewerMode.Annotate:
            {
                PdfAnnotateTools t = Toolbar.AnnotateTools;
                var marks = new List<ChromeItem>();
                if (t.HasFlag(PdfAnnotateTools.Highlight)) marks.Add(ToolButton(PdfTool.Highlight));
                if (t.HasFlag(PdfAnnotateTools.Underline)) marks.Add(ToolButton(PdfTool.Underline));
                if (t.HasFlag(PdfAnnotateTools.StrikeOut)) marks.Add(ToolButton(PdfTool.StrikeOut));
                var shapes = new List<ChromeItem>();
                if (t.HasFlag(PdfAnnotateTools.Draw)) shapes.Add(ToolButton(PdfTool.Ink));
                if (t.HasFlag(PdfAnnotateTools.Text)) shapes.Add(ToolButton(PdfTool.Text));
                if (t.HasFlag(PdfAnnotateTools.Note)) shapes.Add(ToolButton(PdfTool.Note));
                var style = new List<ChromeItem>();
                if (marks.Count + shapes.Count > 0)
                {
                    var swatch = new ChromeSwatch(() => ChromePainter.C(StyleColor), s => ShowColorMenu(s), Strings["Tool.Color"]) { Name = "Color" };
                    var width = new ChromeChip(() => $"{c.InkWidth:0.#} pt", chip => ShowSizeMenu(chip, s_inkWidths, () => c.InkWidth, v => c.InkWidth = v), Strings["Tool.Thickness"], line: true) { Name = "Thickness" };
                    var size = new ChromeChip(() => $"{c.TextSize:0.#} pt", chip => ShowSizeMenu(chip, s_fontSizes, () => c.TextSize, v => c.TextSize = v), Strings["Tool.FontSize"], line: false) { Name = "FontSize" };
                    _updaters.Add(() =>
                    {
                        swatch.Enabled = HasDocument;
                        width.Visible = c.Tool == PdfTool.Ink;
                        size.Visible = c.Tool == PdfTool.Text;
                    });
                    style.AddRange([swatch, width, size]);
                }
                AddGroups(_toolRow, ChromeZone.Center, marks, shapes, style, history, appItems);
                break;
            }
            case PdfViewerMode.FillAndSign:
            {
                PdfSignTools t = Toolbar.SignTools;
                var fields = new List<ChromeItem>();
                if (t.HasFlag(PdfSignTools.FormFieldHighlight))
                    fields.Add(Button(PdfIcon.FormFields, "Tool.FormFields", () =>
                    {
                        if (Document != null)
                            Document.Form.HighlightFields = !Document.Form.HighlightFields;
                        PageView.Invalidate();
                        UpdateStates();
                    }, () => Document?.Form.HighlightFields == true, () => HasDocument));
                var sign = new List<ChromeItem>();
                if (t.HasFlag(PdfSignTools.Signature))
                {
                    ChromeButton signature = ToolButton(PdfTool.Signature);
                    signature.Click = b => _ = ToggleSignatureToolAsync();
                    sign.Add(signature);
                }
                if (t.HasFlag(PdfSignTools.Stamp))
                {
                    ChromeButton stamp = ToolButton(PdfTool.Stamp);
                    stamp.DropDown = b => ShowStampMenu(b);
                    sign.Add(stamp);
                }
                if (t.HasFlag(PdfSignTools.Text))
                    sign.Add(ToolButton(PdfTool.Text));
                var change = new List<ChromeItem>();
                if (t.HasFlag(PdfSignTools.Signature))
                {
                    var b = new ChromeTextButton(Strings["Tool.ChangeSignature"], () => _ = ChangeSignatureAsync()) { Name = "ChangeSignature" };
                    _updaters.Add(() => b.Enabled = HasDocument);
                    change.Add(b);
                }
                AddGroups(_toolRow, ChromeZone.Center, fields, sign, change, history, appItems);
                break;
            }
            case PdfViewerMode.Redact:
            {
                ChromeButton area = ToolButton(PdfTool.Redact);
                var text = new ChromeButton(() => Icons[PdfIcon.RedactText], Strings["Tool.RedactText"], _ =>
                {
                    if (c.HasSelection)
                    {
                        c.MarkSelectionForRedaction();
                    }
                    else
                    {
                        _redactTextMode = !(_redactTextMode && c.Tool == PdfTool.Select);
                        c.Tool = _redactTextMode ? PdfTool.Select : PdfTool.Redact;
                    }
                    UpdateStates();
                }) { Name = "Tool.RedactText" };
                _updaters.Add(() =>
                {
                    text.Checked = _redactTextMode && c.Tool == PdfTool.Select;
                    text.Enabled = HasDocument;
                });
                _redactCount = new ChromeLabel(string.Empty) { Name = "Redact.Marked" };
                var clear = new ChromeTextButton(Strings["Redact.Clear"], c.ClearPendingRedactions) { Name = "Redact.Clear" };
                var apply = new ChromeTextButton(Strings["Redact.Apply"], () => _ = ApplyRedactionsAsync(), danger: true, icon: () => Icons[PdfIcon.Apply]) { Name = "Redact.Apply" };
                _updaters.Add(() => clear.Enabled = apply.Enabled = c.PendingRedactions.Count > 0);
                AddGroups(_toolRow, ChromeZone.Center, [area, text], [_redactCount, clear, apply], appItems);
                break;
            }
            case PdfViewerMode.Custom:
            {
                PdfCustomMode? mode = Toolbar.CustomModes.FirstOrDefault(m => m.Id == c.CustomModeId);
                if (mode != null)
                    AddGroups(_toolRow, ChromeZone.Center, mode.Items.Select(AppButton).Cast<ChromeItem>().ToList());
                break;
            }
        }
        UpdateToolRowTexts();
        UpdateToolRowVisibility();
    }

    private async Task ToggleSignatureToolAsync()
    {
        PdfViewController c = Controller;
        if (c.Tool == PdfTool.Signature)
            c.Tool = PdfTool.Select;
        else if (c.Signature != null || await AskSignatureAsync())
            c.Tool = PdfTool.Signature;
    }

    private async Task ChangeSignatureAsync()
    {
        if (await AskSignatureAsync())
            Controller.Tool = PdfTool.Signature;
    }

    /// <summary>The color the swatch shows and sets: the active tool's (highlight when no colored tool is active).</summary>
    private PdfColor StyleColor
    {
        get
        {
            PdfViewController c = Controller;
            return c.Tool switch
            {
                PdfTool.Underline => c.UnderlineColor,
                PdfTool.StrikeOut => c.StrikeOutColor,
                PdfTool.Ink => c.InkColor,
                PdfTool.Text => c.TextColor,
                _ => c.HighlightColor,
            };
        }
        set
        {
            PdfViewController c = Controller;
            switch (c.Tool)
            {
                case PdfTool.Underline: c.UnderlineColor = value; break;
                case PdfTool.StrikeOut: c.StrikeOutColor = value; break;
                case PdfTool.Ink: c.InkColor = value; break;
                case PdfTool.Text: c.TextColor = value; break;
                default: c.HighlightColor = value; break;
            }
            _toolRow.Invalidate();
        }
    }

    private void UpdateToolRowVisibility()
    {
        bool visible = ShowToolbar && Controller.Mode != PdfViewerMode.View && _toolRow.Items.Any();
        if (_toolRow.IsVisible != visible)
            _toolRow.IsVisible = visible;
    }

    private void UpdateToolRowTexts()
    {
        if (_redactCount != null)
        {
            _redactCount.Text = string.Format(CultureInfo.CurrentCulture, Strings["Redact.Marked"], Controller.PendingRedactions.Count);
            _redactCount.Strong = Controller.PendingRedactions.Count > 0;
        }
        UpdateStates();
    }

    /// <summary>Updates the checked and enabled states of the bar and the tool row.</summary>
    private void UpdateStates()
    {
        foreach (Action update in _updaters)
            update();
        _bar.Relayout();
        _toolRow.Relayout();
        _navigator.IsVisible = Toolbar.Has(PdfFeatures.PageNavigator) && HasDocument;
        _sidebar.UpdateAttachmentButtons();
    }

    private void OnToolChanged()
    {
        if (Controller.Tool != PdfTool.Select)
            _redactTextMode = false;
        UpdateStates();
    }

    private void OnModeChanged()
    {
        if (Controller.Mode != PdfViewerMode.Redact)
            _redactTextMode = false;
        CloseInlineEditor(commit: true);
        _updaters.Clear();
        BuildBar();
        BuildToolRow();
        UpdateStates();
    }

    // ---- menus (MAUI NT's drawn menus) ----

    private RenderImage? MenuIcon(PdfIconData? icon) => icon == null ? null : ChromePainter.IconImage(icon, 16, ChromePainter.C(Theme.Foreground));

    private static MgMenuEntry Item(string text, RenderImage? icon, Action? click, string? shortcut = null, bool isChecked = false, bool enabled = true,
        IReadOnlyList<MgMenuEntry>? children = null) => new()
    {
        Text = text,
        Icon = icon,
        Invoked = click,
        Shortcut = shortcut,
        IsChecked = isChecked,
        IsEnabled = enabled,
        Children = children,
    };

    private static void AddSection(List<MgMenuEntry> menu, IEnumerable<MgMenuEntry> items)
    {
        var list = items.ToList();
        if (list.Count == 0)
            return;
        if (menu.Count > 0)
            menu.Add(MgMenuEntry.Separator);
        menu.AddRange(list);
    }

    /// <summary>The main menu: file commands, page layout, rotation, fit (phone), flatten, properties, the application's items.</summary>
    internal List<MgMenuEntry> BuildMainMenu()
    {
        PdfToolbarOptions o = Toolbar;
        PdfViewController c = Controller;
        var menu = new List<MgMenuEntry>();
        var file = new List<MgMenuEntry>();
        if (o.Has(PdfFeatures.Open))
            file.Add(Item(Strings["Menu.Open"], MenuIcon(Icons[PdfIcon.Open]), () => _ = ShowOpenDialogAsync(), "Ctrl+O"));
        if (o.Has(PdfFeatures.Save))
        {
            file.Add(Item(Strings["Menu.Save"], MenuIcon(Icons[PdfIcon.Save]), () => _ = SaveAsync(), "Ctrl+S", enabled: Document?.IsModified == true));
            file.Add(Item(Strings["Menu.SaveAs"], MenuIcon(Icons[PdfIcon.SaveAs]), () => _ = SaveAsAsync(), "Ctrl+Shift+S", enabled: HasDocument));
        }
        if (o.Has(PdfFeatures.Print))
            file.Add(Item(Strings["Menu.Print"], MenuIcon(Icons[PdfIcon.Print]), () => _ = PrintAsync(), "Ctrl+P", enabled: HasDocument));
        AddSection(menu, file);

        var view = new List<MgMenuEntry>();
        if (_phone && o.Has(PdfFeatures.Zoom))
        {
            view.Add(Item(Strings["Zoom.FitWidth"], MenuIcon(Icons[PdfIcon.FitWidth]), () => c.ZoomMode = PdfZoomMode.FitWidth, enabled: HasDocument));
            view.Add(Item(Strings["Zoom.FitPage"], MenuIcon(Icons[PdfIcon.FitPage]), () => c.ZoomMode = PdfZoomMode.FitPage, enabled: HasDocument));
        }
        if (o.Has(PdfFeatures.PageLayout))
        {
            var layouts = new List<MgMenuEntry>();
            foreach ((PdfPageLayout l, string key) in new[] { (PdfPageLayout.SinglePage, "Menu.SinglePage"), (PdfPageLayout.Continuous, "Menu.Continuous"),
                         (PdfPageLayout.TwoPage, "Menu.TwoPages"), (PdfPageLayout.TwoPageContinuous, "Menu.TwoPagesContinuous") })
                layouts.Add(Item(Strings[key], null, () => c.Layout = l, isChecked: c.Layout == l));
            layouts.Add(MgMenuEntry.Separator);
            layouts.Add(Item(Strings["Menu.CoverPage"], null, () => c.ShowCoverPage = !c.ShowCoverPage, isChecked: c.ShowCoverPage));
            view.Add(Item(Strings["Menu.PageLayout"], MenuIcon(Icons[PdfIcon.TwoPages]), null, enabled: HasDocument, children: layouts));
        }
        if (o.Has(PdfFeatures.Rotate))
            view.Add(Item(Strings["Menu.RotateView"], MenuIcon(Icons[PdfIcon.Rotate]), c.RotateClockwise, enabled: HasDocument));
        AddSection(menu, view);

        var doc = new List<MgMenuEntry>();
        if (CanEdit)
            doc.Add(Item(Strings["Menu.Flatten"], MenuIcon(Icons[PdfIcon.Flatten]), () => _ = FlattenAsync()));
        if (o.Has(PdfFeatures.Properties))
            doc.Add(Item(Strings["Menu.Properties"], MenuIcon(Icons[PdfIcon.Properties]), () => _ = ShowDocumentPropertiesAsync(), enabled: HasDocument));
        AddSection(menu, doc);
        AddSection(menu, o.Items.Where(i => i.Zone == PdfToolbarZone.Menu).Select(i => Item(i.Text, MenuIcon(i.Icon), () => i.Click?.Invoke(c), enabled: i.IsEnabled)));
        return menu;
    }

    private void ShowMainMenu()
    {
        if (_bar.Find("Menu") is { } anchor)
            _bar.ShowMenu(BuildMainMenu(), anchor);
    }

    /// <summary>The phone layout's ⋯ menu: fit, comments, the tools, the application's bar items.</summary>
    internal List<MgMenuEntry> BuildMoreMenu()
    {
        PdfToolbarOptions o = Toolbar;
        PdfViewController c = Controller;
        var menu = new List<MgMenuEntry>();
        if (o.Has(PdfFeatures.Zoom))
            AddSection(menu,
            [
                Item(Strings["Zoom.FitWidth"], MenuIcon(Icons[PdfIcon.FitWidth]), () => c.ZoomMode = PdfZoomMode.FitWidth, enabled: HasDocument),
                Item(Strings["Zoom.FitPage"], MenuIcon(Icons[PdfIcon.FitPage]), () => c.ZoomMode = PdfZoomMode.FitPage, enabled: HasDocument),
            ]);
        if (o.Has(PdfFeatures.Comments))
            AddSection(menu, [Item(Strings["Comments"], MenuIcon(Icons[PdfIcon.Comments]), () => ToggleRightPanel(PdfRightPanel.Comments), enabled: HasDocument)]);
        if (o.Has(PdfFeatures.Tools))
            AddSection(menu,
            [
                Item(Strings["Tool.Hand"], MenuIcon(Icons[PdfIcon.Hand]), () => c.Tool = PdfTool.Pan),
                Item(Strings["Tool.Select"], MenuIcon(Icons[PdfIcon.Select]), () => c.Tool = PdfTool.Select),
            ]);
        AddSection(menu, o.Items.Where(i => i.Zone is PdfToolbarZone.Left or PdfToolbarZone.Right)
            .Select(i => Item(i.Text, MenuIcon(i.Icon), () =>
            {
                if (i.Tool is PdfTool t)
                    c.Tool = t;
                else
                    i.Click?.Invoke(c);
            }, enabled: i.IsEnabled)));
        return menu;
    }

    private void ShowMoreMenu()
    {
        if (_bar.Find("More") is { } anchor)
            _bar.ShowMenu(BuildMoreMenu(), anchor, alignEnd: true);
    }

    /// <summary>The phone layout's mode drop-down.</summary>
    internal List<MgMenuEntry> BuildModeMenu() => Tabs
        .Select(t => Item(t.Text, MenuIcon(t.Icon), () => SetMode(t.Mode, t.Id), enabled: t.Mode == PdfViewerMode.View || HasDocument))
        .ToList();

    private void ShowModeMenu(ChromeSelector selector) => _bar.ShowMenu(BuildModeMenu(), selector);

    private void ShowColorMenu(ChromeItem under)
    {
        PdfViewController c = Controller;
        var colors = c.Tool is PdfTool.Underline or PdfTool.StrikeOut or PdfTool.Ink or PdfTool.Text ? s_pens : s_markers;
        PdfColor current = StyleColor;
        var menu = new List<MgMenuEntry>();
        foreach ((string key, string english, PdfColor color) in colors)
        {
            bool selected = current.R == color.R && current.G == color.G && current.B == color.B;
            menu.Add(new MgMenuEntry
            {
                Text = Strings.Get(key, english) + (selected ? "  ✓" : string.Empty),
                Icon = ChromePainter.DotImage(ChromePainter.C(color), 16),
                Invoked = () => StyleColor = color,
            });
        }
        menu.Add(MgMenuEntry.Separator);
        menu.Add(Item(Strings.Get("Color.More", "More colors…"), null, () => _ = PickColorAsync()));
        _toolRow.ShowMenu(menu, under);
    }

    private async Task PickColorAsync()
    {
        if (await PdfDialogs.ColorAsync(this, Controller, StyleColor) is PdfColor color)
            StyleColor = color;
    }

    private void ShowSizeMenu(ChromeItem under, double[] sizes, Func<double> get, Action<double> set)
    {
        var menu = sizes.Select(size => Item($"{size:0.#} pt", null, () =>
        {
            set(size);
            _toolRow.Relayout();
        }, isChecked: Math.Abs(get() - size) < 0.01)).ToList();
        _toolRow.ShowMenu(menu, under);
    }

    private void ShowStampMenu(ChromeItem under)
    {
        PdfViewController c = Controller;
        var menu = new List<MgMenuEntry>();
        foreach (PdfStampKind kind in Enum.GetValues<PdfStampKind>())
        {
            string text = kind == PdfStampKind.Custom ? Strings.Get("Stamp.Custom", "Custom…") : PdfPage.GetStampText(kind);
            menu.Add(Item(text, null, () => _ = ChooseStampAsync(kind), isChecked: kind == c.StampKind));
        }
        menu.Add(MgMenuEntry.Separator);
        menu.Add(Item(Strings.Get("Stamp.WithDate", "With name and date"), null, () => c.StampWithDate = !c.StampWithDate, isChecked: c.StampWithDate));
        _toolRow.ShowMenu(menu, under);
    }

    private async Task ChooseStampAsync(PdfStampKind kind)
    {
        PdfViewController c = Controller;
        if (kind == PdfStampKind.Custom)
        {
            string? custom = await PdfDialogs.PromptAsync(this, c, Strings.Get("Stamp.CustomTitle", "Custom stamp"), Strings.Get("Stamp.CustomPrompt", "Text of the stamp:"), c.CustomStampText);
            if (string.IsNullOrWhiteSpace(custom))
                return;
            c.CustomStampText = custom.Trim().ToUpper(CultureInfo.CurrentCulture);
        }
        c.StampKind = kind;
        c.Tool = PdfTool.Stamp;
    }
}
