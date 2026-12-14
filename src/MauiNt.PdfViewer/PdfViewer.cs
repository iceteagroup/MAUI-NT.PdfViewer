// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using Microsoft.Maui.Platform.MauiGraphics.Controls;
using Microsoft.Maui.Storage;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>Arguments of <see cref="PdfViewer.PrintRequested"/>.</summary>
public sealed class PdfPrintRequestedEventArgs(PdfDocument document) : EventArgs
{
    /// <summary>The document to print.</summary>
    public PdfDocument Document { get; } = document;

    /// <summary>Set to true when the application printed it (the viewer then does nothing).</summary>
    public bool Handled { get; set; }
}

/// <summary>
/// A PDF viewer for MAUI NT on PDFium: a bar at the top (menu, sidebar, fit and zoom slider, hand and select; the mode
/// tabs View, Annotate, Fill &amp; Sign and Redact; search and comments), the tool row of the active mode, a sidebar
/// (page thumbnails, outline, attachments), the pages with a floating page navigator, and a search or comments panel
/// on the right. What the toolbar offers is set with <see cref="Toolbar"/> (or <see cref="Modes"/>,
/// <see cref="Features"/>, <see cref="ToolbarItems"/> and <see cref="CustomModes"/> in XAML), its colors with
/// <see cref="Theme"/>, its icons with <see cref="Icons"/> and its texts with <see cref="Strings"/>. Below
/// <see cref="PhoneWidth"/> the viewer takes its phone layout. Everything is drawn, so it looks the same on every
/// platform of MAUI NT.
/// </summary>
public partial class PdfViewer : ContentView
{
    /// <summary>Below this width the viewer uses its phone layout.</summary>
    public const double PhoneWidth = 600;

    private readonly Grid _root = new();
    private readonly Grid _body = new();
    private readonly Grid _pagesArea = new();
    private readonly AbsoluteLayout _editorLayer = new() { InputTransparent = true, CascadeInputTransparent = false };
    private readonly Label _emptyText = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, FontSize = 15 };
    private readonly PdfSidebar _sidebar;
    private readonly PdfSearchPanel _searchPanel;
    private readonly PdfCommentsPanel _commentsPanel;
    private readonly PdfPageNavigator _navigator;
    private readonly Entry _inputProxy;
    private bool _ownsDocument;
    private PdfRightPanel _rightPanel;
    private bool _phone;
    private Editor? _inlineEditor;
    private PdfTextInputRequest? _inlineRequest;
    private string _proxyText = string.Empty;
    private bool _resettingProxy;

    public static readonly BindableProperty ShowToolbarProperty = BindableProperty.Create(nameof(ShowToolbar), typeof(bool), typeof(PdfViewer), true,
        propertyChanged: (b, _, _) => ((PdfViewer)b).RebuildChrome());

    public static readonly BindableProperty ShowSidebarProperty = BindableProperty.Create(nameof(ShowSidebar), typeof(bool), typeof(PdfViewer), true,
        propertyChanged: (b, _, n) => ((PdfViewer)b).OnShowSidebarChanged((bool)n));

    public static readonly BindableProperty AllowEditingProperty = BindableProperty.Create(nameof(AllowEditing), typeof(bool), typeof(PdfViewer), true,
        propertyChanged: (b, _, n) => ((PdfViewer)b).OnAllowEditingChanged((bool)n));

    public static readonly BindableProperty SidebarWidthProperty = BindableProperty.Create(nameof(SidebarWidth), typeof(double), typeof(PdfViewer), 240.0,
        propertyChanged: (b, _, _) => ((PdfViewer)b).LayoutPanes());

    public PdfViewer()
    {
        PageView = new PdfPageView { AutomationId = "PdfPages" };
        PdfViewController c = Controller;
        ApplyPreset(force: true);

        _bar = new ChromeBar(c, 48) { AutomationId = "PdfBar" };
        _toolRow = new ChromeBar(c, 44) { BarBackground = () => c.Theme.ToolRow, IsVisible = false, AutomationId = "PdfToolRow" };
        _sidebar = new PdfSidebar(this) { AutomationId = "PdfSidebar" };
        _searchPanel = new PdfSearchPanel(this) { IsVisible = false, AutomationId = "PdfSearchPanel" };
        _commentsPanel = new PdfCommentsPanel(this) { IsVisible = false, AutomationId = "PdfCommentsPanel" };
        _navigator = new PdfPageNavigator(c) { AutomationId = "PdfPageNavigator", Margin = new Thickness(0, 0, 0, 10) };
        _navigator.PageEntered += (_, text) => GoToPageLabel(text);
        _navigator.Done += (_, _) => PageView.FocusPages();

        // A hidden entry that takes the keyboard while a form field of the page is focused: the on-screen keyboard
        // of touch devices and input methods type into it, and its text goes to the field.
        _inputProxy = new Entry
        {
            WidthRequest = 2, HeightRequest = 2, Opacity = 0.01, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start,
            InputTransparent = true, AutomationId = "PdfInputProxy",
        };
        _inputProxy.HandlerChanged += (_, _) =>
        {
            if (_inputProxy.Handler?.PlatformView is MgTextBoxView box)
            {
                box.ShowFrame = false;
                box.KeyDown += OnProxyKeyDown;
            }
        };
        _inputProxy.TextChanged += OnProxyTextChanged;

        _pagesArea.Add(_inputProxy);
        _pagesArea.Add(PageView);
        _pagesArea.Add(_emptyText);
        _pagesArea.Add(_navigator);
        _pagesArea.Add(_editorLayer);

        _body.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        _body.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        _body.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        _body.Add(_pagesArea, 1, 0);
        _body.Add(_sidebar, 0, 0);
        _body.Add(_searchPanel, 2, 0);
        _body.Add(_commentsPanel, 2, 0);

        _root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        _root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        _root.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        _root.Add(_bar, 0, 0);
        _root.Add(_toolRow, 0, 1);
        _root.Add(_body, 0, 2);
        _root.HandlerChanged += (_, _) =>
        {
            if (_root.Handler?.PlatformView is MgView node)
            {
                node.KeyDown -= OnKeyDown;
                node.KeyDown += OnKeyDown;
            }
        };
        Content = _root;

        // ---- events ----
        c.DocumentChanged += (_, _) => OnDocumentChanged();
        c.CurrentPageChanged += (_, _) => UpdateStates();
        c.ZoomChanged += (_, _) => _bar.Invalidate();
        c.LayoutChanged += (_, _) => _bar.Invalidate();
        c.HistoryChanged += (_, _) => UpdateStates();
        c.UndoChanged += (_, _) => UpdateStates();
        c.SelectionChanged += (_, _) => UpdateStates();
        c.SelectedAnnotationChanged += (_, _) => UpdateStates();
        c.PendingRedactionsChanged += (_, _) => UpdateToolRowTexts();
        c.ToolChanged += (_, _) => OnToolChanged();
        c.ModeChanged += (_, _) => OnModeChanged();
        c.SearchChanged += (_, _) => _bar.Invalidate();
        c.AnnotationsChanged += (_, _) => _sidebar.ReloadAttachments();
        c.LinkClicked += (_, e) => _ = OnLinkClickedAsync(e);
        c.TextInputRequested += (_, e) => OnTextInputRequested(e);
        c.SignatureRequested += (_, e) => _ = OnSignatureRequestedAsync(e.PageIndex, e.Area);
        c.AnnotationActivated += (_, a) => _ = EditAnnotationAsync(a);
        c.ErrorOccurred += (_, e) => _ = AlertAsync(Strings.Get("Viewer.Title", "PDF viewer"), e.Message);
        c.TextFieldFocusChanged += (_, e) => OnTextFieldFocusChanged(e.Focused);
        c.NamedActionRequested += (_, action) =>
        {
            if (action == "Print")
                _ = PrintAsync();
        };
        PageView.PagePressed += (_, _) =>
        {
            CloseInlineEditor(commit: true);
            // Phone layout: a tap on the pages closes the sidebar and the panel shown over them.
            if (_phone && (SidebarVisible || _rightPanel != PdfRightPanel.None))
            {
                ShowSidebar = false;
                RightPanel = PdfRightPanel.None;
            }
        };
        PageView.PageReleased += (_, _) =>
        {
            // Redact: "Mark text" marks the selection made with the select tool.
            if (_redactTextMode && c.Mode == PdfViewerMode.Redact && c.HasSelection)
                c.MarkSelectionForRedaction();
        };
        SizeChanged += (_, _) => OnSizeChanged();
        InitializeChrome();
        OnDocumentChanged();
    }

    // ---- public API ----

    /// <summary>The pages.</summary>
    public PdfPageView PageView { get; }

    /// <summary>The view logic: zoom, layout, navigation, tools, search, editing (and the chrome's model).</summary>
    public PdfViewController Controller => PageView.Controller;

    /// <summary>The document shown, or null.</summary>
    public PdfDocument? Document => Controller.Document;

    /// <summary>The document changed (opened, closed).</summary>
    public event EventHandler? DocumentChanged;

    /// <summary>A link to a web address or a file was clicked. Set Handled to stop the viewer from opening it (after asking).</summary>
    public event EventHandler<PdfLinkClickedEventArgs>? LinkClicked;

    /// <summary>
    /// Print was chosen. MAUI has no printing API: set Handled after printing the document with the platform's API;
    /// otherwise the viewer hands a copy of the document to the system's PDF application, which prints it.
    /// </summary>
    public event EventHandler<PdfPrintRequestedEventArgs>? PrintRequested;

    /// <summary>Shows the bar and the tool row (default true).</summary>
    public bool ShowToolbar
    {
        get => (bool)GetValue(ShowToolbarProperty);
        set => SetValue(ShowToolbarProperty, value);
    }

    /// <summary>Shows the sidebar (default true; <see cref="PdfFeatures.Sidebar"/> must be on).</summary>
    public bool ShowSidebar
    {
        get => (bool)GetValue(ShowSidebarProperty);
        set => SetValue(ShowSidebarProperty, value);
    }

    /// <summary>Allows the modes (tabs and tool rows) and changes of annotations and attachments (default true). False: a pure viewer.</summary>
    public bool AllowEditing
    {
        get => (bool)GetValue(AllowEditingProperty);
        set => SetValue(AllowEditingProperty, value);
    }

    /// <summary>The width of the sidebar (default 240).</summary>
    public double SidebarWidth
    {
        get => (double)GetValue(SidebarWidthProperty);
        set => SetValue(SidebarWidthProperty, value);
    }

    /// <summary>The panel shown: a sidebar panel (pages, outline, attachments), or the comments panel on the right.</summary>
    public PdfSidebarPanel SidebarPanel
    {
        get => _rightPanel == PdfRightPanel.Comments ? PdfSidebarPanel.Comments : _sidebar.CurrentPanel;
        set
        {
            if (value == PdfSidebarPanel.Comments)
            {
                RightPanel = PdfRightPanel.Comments;
                return;
            }
            if (_rightPanel == PdfRightPanel.Comments)
                RightPanel = PdfRightPanel.None;
            _sidebar.CurrentPanel = value;
            if (!ShowSidebar)
                ShowSidebar = true;
        }
    }

    /// <summary>Shows or hides the search panel.</summary>
    public bool ShowSearch
    {
        get => _rightPanel == PdfRightPanel.Search;
        set
        {
            if (value)
                FocusSearch();
            else if (_rightPanel == PdfRightPanel.Search)
                RightPanel = PdfRightPanel.None;
        }
    }

    /// <summary>True in the phone layout (narrower than <see cref="PhoneWidth"/>).</summary>
    public bool IsPhoneLayout => _phone;

    /// <summary>A title for the window: the document's title or file name, with an asterisk when modified.</summary>
    public string DocumentTitle
    {
        get
        {
            if (Document is not { IsDisposed: false } document)
                return string.Empty;
            string title = document.Title;
            if (string.IsNullOrWhiteSpace(title))
                title = Path.GetFileName(document.FileName ?? "Untitled");
            return document.IsModified ? title + " *" : title;
        }
    }

    /// <summary>Raised when <see cref="DocumentTitle"/> changes.</summary>
    public event EventHandler? DocumentTitleChanged;

    /// <summary>Opens a PDF file, asking for its password when it has one. Returns false when it was not opened.</summary>
    public async Task<bool> OpenAsync(string path)
    {
        byte[] data;
        try
        {
            data = await File.ReadAllBytesAsync(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await AlertAsync(MenuTitle("Menu.Open"), e.Message);
            return false;
        }
        return await OpenAsync(data, path);
    }

    /// <summary>Opens a PDF document from a stream (read whole), asking for its password when it has one.</summary>
    public async Task<bool> OpenAsync(Stream stream, string? fileName = null)
    {
        var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return await OpenAsync(buffer.ToArray(), fileName);
    }

    /// <summary>Opens a picked file (FilePicker); its full path when the platform gives one, so Save writes there.</summary>
    public async Task<bool> OpenAsync(FileResult file)
    {
        if (!string.IsNullOrEmpty(file.FullPath) && File.Exists(file.FullPath))
            return await OpenAsync(file.FullPath);
        using Stream stream = await file.OpenReadAsync();
        return await OpenAsync(stream, file.FileName);
    }

    private async Task<bool> OpenAsync(byte[] data, string? fileName)
    {
        if (!await ConfirmCloseAsync())
            return false;
        string? password = null;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                PdfDocument document = PdfDocument.Load(data, password, fileName);
                SetDocument(document, owns: true);
                return true;
            }
            catch (PdfPasswordException)
            {
                string name = Path.GetFileName(fileName ?? "The document");
                string prompt = attempt == 0
                    ? string.Format(CultureInfo.CurrentCulture, Strings.Get("Password.Prompt", "\"{0}\" is protected. Password:"), name)
                    : string.Format(CultureInfo.CurrentCulture, Strings.Get("Password.Wrong", "Wrong password. \"{0}\" is protected. Password:"), name);
                password = await PdfDialogs.PromptAsync(this, Controller, Strings.Get("Password", "Password"), prompt, password: true);
                if (password == null)
                    return false;
            }
            catch (PdfException e)
            {
                await AlertAsync(MenuTitle("Menu.Open"), e.Message);
                return false;
            }
        }
    }

    /// <summary>Shows the file picker and opens the chosen PDF document.</summary>
    public async Task<bool> ShowOpenDialogAsync()
    {
        FileResult? file = await PdfDialogs.OpenFileAsync(MenuTitle("Menu.Open"));
        if (file == null)
            return false;
        try
        {
            return await OpenAsync(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await AlertAsync(file.FileName, e.Message);
            return false;
        }
    }

    /// <summary>Shows a document. With <paramref name="owns"/>, the viewer disposes it when another one is shown or on close.</summary>
    public void SetDocument(PdfDocument? document, bool owns = false)
    {
        CloseInlineEditor(commit: false);
        PdfDocument? old = Controller.Document;
        bool ownedOld = _ownsDocument;
        if (old != null)
        {
            old.ModifiedChanged -= OnModifiedChanged;
            old.AttachmentsChanged -= OnAttachmentsChanged;
        }
        Controller.Document = document;
        _ownsDocument = owns && document != null;
        if (document != null)
        {
            document.ModifiedChanged += OnModifiedChanged;
            document.AttachmentsChanged += OnAttachmentsChanged;
        }
        if (ownedOld && old != null && old != document)
            old.Dispose();
    }

    /// <summary>Closes the document (asks to save changes). False when the user canceled.</summary>
    public async Task<bool> CloseAsync()
    {
        if (!await ConfirmCloseAsync())
            return false;
        SetDocument(null);
        return true;
    }

    /// <summary>Saves the document to its file (or asks where). Returns false when not saved.</summary>
    public Task<bool> SaveAsync()
    {
        if (Document is not { } document)
            return Task.FromResult(false);
        if (string.IsNullOrEmpty(document.FileName) || !Path.IsPathRooted(document.FileName))
            return SaveAsAsync();
        return Task.FromResult(SaveTo(document.FileName));
    }

    /// <summary>Asks where to save the document, and saves it there.</summary>
    public async Task<bool> SaveAsAsync()
    {
        if (Document is not { } document)
            return false;
        string title = MenuTitle("Menu.SaveAs");
        PdfSaveTarget? target = await PdfDialogs.SaveFileAsync(this, Controller, title, document.FileName ?? "document.pdf");
        if (target == null || Document != document)
            return false;
        if (target.OpenWrite != null)
        {
            try
            {
                using (Stream stream = target.OpenWrite())
                    document.Save(stream);
                UpdateTitle();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or PdfException or NotSupportedException)
            {
                await AlertAsync(title, e.Message);
                return false;
            }
        }
        return target.Path != null && SaveTo(target.Path);
    }

    /// <summary>Saves the document to a file (the document then belongs to it: Save writes there).</summary>
    public bool SaveTo(string path)
    {
        if (Document is not { } document)
            return false;
        try
        {
            document.Save(path);
            UpdateTitle();
            UpdateStates();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PdfException)
        {
            _ = AlertAsync(MenuTitle("Menu.Save"), e.Message);
            return false;
        }
    }

    /// <summary>Saves the document to a stream.</summary>
    public void SaveTo(Stream stream) => Document?.Save(stream);

    /// <summary>
    /// Prints the document: <see cref="PrintRequested"/> first; else a copy goes to the system's PDF application,
    /// which prints it.
    /// </summary>
    public async Task PrintAsync()
    {
        if (Document is not { } document)
            return;
        string title = MenuTitle("Menu.Print");
        if (!document.CanPrint)
        {
            await AlertAsync(title, Strings.Get("Print.NotAllowed", "The document does not allow printing."));
            return;
        }
        var args = new PdfPrintRequestedEventArgs(document);
        PrintRequested?.Invoke(this, args);
        if (args.Handled)
            return;
        try
        {
            string folder = Path.Combine(FileSystem.CacheDirectory, "pdf-print", Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            string name = Path.GetFileName(document.FileName ?? "document.pdf");
            if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                name += ".pdf";
            string path = Path.Combine(folder, name);
            using (FileStream stream = File.Create(path))
                document.Save(stream);
            if (!await Launcher.Default.OpenAsync(new OpenFileRequest(title, new ReadOnlyFile(path, "application/pdf"))))
                await AlertAsync(title, Strings.Get("Print.NotAvailable", "Printing is not available on this platform."));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PdfException or FeatureNotSupportedException
                                      or NotImplementedException or NotSupportedException or InvalidOperationException or PlatformNotSupportedException)
        {
            await AlertAsync(title, Strings.Get("Print.NotAvailable", "Printing is not available on this platform."));
        }
    }

    /// <summary>Shows a page (zero based).</summary>
    public void GoToPage(int pageIndex) => Controller.GoToPage(pageIndex);

    /// <summary>Searches the document and shows the first result (an empty text clears the search).</summary>
    public void Search(string text, bool matchCase = false, bool wholeWord = false)
    {
        _searchPanel.SetText(text);
        _searchPanel.MatchCase = matchCase;
        _searchPanel.WholeWords = wholeWord;
        if (text.Length > 0)
            Controller.Search(text, matchCase, wholeWord);
        else
            Controller.ClearSearch();
    }

    /// <summary>Opens a web address the way links do (LinkClicked, then the system after a confirmation).</summary>
    public Task OpenLinkAsync(string uri) => OnLinkClickedAsync(new PdfLinkClickedEventArgs(uri));

    /// <summary>Shows the text of an annotation in a dialog, where it can be changed (when editing is allowed).</summary>
    public async Task EditAnnotationAsync(PdfAnnotation annotation)
    {
        string header = string.IsNullOrEmpty(annotation.Author) ? annotation.TypeName : $"{annotation.TypeName} · {annotation.Author}";
        if (!AllowEditing)
        {
            await AlertAsync(header, string.IsNullOrEmpty(annotation.Contents) ? "–" : annotation.Contents);
            return;
        }
        string? text = await PdfDialogs.PromptAsync(this, Controller, header, Strings.Get("Note.Prompt", "Comment:"), annotation.Contents, multiline: true);
        if (text != null && text != annotation.Contents)
            Controller.SetAnnotationContents(annotation, text);
    }

    /// <summary>Applies the redaction marks, after a confirmation.</summary>
    public async Task ApplyRedactionsAsync()
    {
        if (Controller.PendingRedactions.Count == 0)
            return;
        string question = string.Format(CultureInfo.CurrentCulture, Strings["Redact.Confirm"], Controller.PendingRedactions.Count);
        if (await PdfDialogs.ShowAsync(this, Controller, Strings["Mode.Redact"], question, PdfDialogButtons.OkCancel) == true)
            Controller.ApplyRedactions();
    }

    /// <summary>Makes the annotations and form fields part of the pages, after a confirmation.</summary>
    public async Task FlattenAsync()
    {
        if (Document is not { } document)
            return;
        if (await PdfDialogs.ShowAsync(this, Controller, Strings["Menu.Flatten"], Strings["Flatten.Confirm"], PdfDialogButtons.OkCancel) != true)
            return;
        for (int i = 0; i < document.PageCount; i++)
            document.GetPage(i).Flatten();
        _sidebar.Reload();
        _commentsPanel.Reload();
        PageView.Invalidate();
    }

    /// <summary>Shows the document properties.</summary>
    public Task ShowDocumentPropertiesAsync() =>
        Document is { } document ? PdfDialogs.PropertiesAsync(this, Controller, document) : Task.CompletedTask;

    // ---- internals for the panels ----

    internal bool CanEdit => AllowEditing && Document != null;

    internal Task AlertAsync(string title, string message) => PdfDialogs.ShowAsync(this, Controller, title, message);

    private string MenuTitle(string key) => Strings[key].TrimEnd('…', '.');

    internal PdfRightPanel RightPanel
    {
        get => _rightPanel;
        set
        {
            if (value == PdfRightPanel.Search && !Toolbar.Has(PdfFeatures.Search) || value == PdfRightPanel.Comments && !Toolbar.Has(PdfFeatures.Comments))
                value = PdfRightPanel.None;
            if (_rightPanel == value)
                return;
            _rightPanel = value;
            if (_phone && value != PdfRightPanel.None && ShowSidebar)
                ShowSidebar = false;
            LayoutPanes();
            if (value == PdfRightPanel.None)
                PageView.FocusPages();
            UpdateStates();
        }
    }

    internal bool SidebarVisible => ShowSidebar && Toolbar.Has(PdfFeatures.Sidebar) && _sidebar.HasPanels;

    internal PdfSidebar Sidebar => _sidebar;

    internal PdfSearchPanel SearchPanel => _searchPanel;

    internal PdfCommentsPanel CommentsPanel => _commentsPanel;

    internal PdfPageNavigator Navigator => _navigator;

    /// <summary>Searches as the search panel does: a new text starts a search, the same text moves to the next (or previous) result.</summary>
    internal void Find(string text, bool forward = true)
    {
        _searchPanel.SetText(text);
        PdfViewController c = Controller;
        if (string.IsNullOrEmpty(text))
        {
            c.ClearSearch();
            return;
        }
        if (text != c.SearchText)
        {
            c.Search(text, _searchPanel.MatchCase, _searchPanel.WholeWords);
            return;
        }
        if (forward)
            c.FindNext();
        else
            c.FindPrevious();
    }

    private void FocusSearch()
    {
        RightPanel = PdfRightPanel.Search;
        if (_rightPanel == PdfRightPanel.Search)
            Dispatcher.Dispatch(_searchPanel.FocusSearchBox);
    }

    // ---- document state ----

    private void OnDocumentChanged()
    {
        PdfDocument? document = Document;
        _emptyText.IsVisible = document == null;
        _sidebar.Reload();
        _searchPanel.SetText(string.Empty);
        Controller.ClearSearch();
        RebuildChrome();
        UpdateTitle();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnModifiedChanged(object? sender, EventArgs e) => Dispatcher.Dispatch(() =>
    {
        UpdateTitle();
        UpdateStates();
    });

    private void OnAttachmentsChanged(object? sender, EventArgs e) => Dispatcher.Dispatch(_sidebar.ReloadAttachments);

    private void UpdateTitle() => DocumentTitleChanged?.Invoke(this, EventArgs.Empty);

    private async Task<bool> ConfirmCloseAsync()
    {
        if (Document is not { IsModified: true } document)
            return true;
        string question = string.Format(CultureInfo.CurrentCulture, Strings.Get("Save.Changes", "Save the changes to {0}?"), Path.GetFileName(document.FileName ?? "the document"));
        bool? answer = await PdfDialogs.ShowAsync(this, Controller, Strings.Get("Viewer.Title", "PDF viewer"), question, PdfDialogButtons.YesNoCancel);
        return answer switch
        {
            true => await SaveAsync(),
            false => true,
            _ => false,
        };
    }

    private void GoToPageLabel(string text)
    {
        if (Document is not { } document)
            return;
        text = text.Trim();
        // A page label ("iv", "A-3") first, then a page number.
        for (int i = 0; i < document.PageCount; i++)
        {
            if (string.Equals(document.GetPage(i).Label, text, StringComparison.CurrentCultureIgnoreCase))
            {
                Controller.GoToPage(i);
                return;
            }
        }
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int number))
            Controller.GoToPage(Math.Clamp(number - 1, 0, Math.Max(0, document.PageCount - 1)));
    }

    // ---- property changes ----

    private void OnShowSidebarChanged(bool show)
    {
        if (show && _phone && _rightPanel != PdfRightPanel.None)
            RightPanel = PdfRightPanel.None;
        LayoutPanes();
        UpdateStates();
    }

    private void OnAllowEditingChanged(bool allow)
    {
        Controller.AllowAnnotationDeletion = allow;
        if (!allow)
            Controller.Mode = PdfViewerMode.View;
        RebuildChrome();
        _sidebar.UpdateAttachmentButtons();
        _commentsPanel.Reload();
    }

    // ---- links ----

    private async Task OnLinkClickedAsync(PdfLinkClickedEventArgs e)
    {
        LinkClicked?.Invoke(this, e);
        if (e.Handled)
            return;
        e.Handled = true;
        string title = Strings.Get("Link.Open", "Open link");
        if (await PdfDialogs.ShowAsync(this, Controller, title, string.Format(CultureInfo.CurrentCulture, Strings.Get("Link.Confirm", "Open {0}?"), e.Uri), PdfDialogButtons.OkCancel) != true)
            return;
        try
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri))
                await Launcher.Default.OpenAsync(uri);
            else
                await Launcher.Default.OpenAsync(e.Uri);
        }
        catch (Exception ex) when (ex is FeatureNotSupportedException or NotImplementedException or InvalidOperationException or PlatformNotSupportedException or UriFormatException)
        {
            await AlertAsync(title, ex.Message);
        }
    }

    // ---- signatures ----

    private async Task<bool> AskSignatureAsync()
    {
        PdfSignature? signature = await PdfDialogs.SignatureAsync(this, Controller);
        if (signature == null)
            return false;
        Controller.Signature = signature;
        return true;
    }

    private async Task OnSignatureRequestedAsync(int pageIndex, PdfRect area)
    {
        if (await AskSignatureAsync())
            Controller.PlaceSignature(pageIndex, area);
    }

    // ---- text input on the page (Text tool) and notes ----

    private void OnTextInputRequested(PdfTextInputRequest request)
    {
        if (request.Kind == PdfTextInputKind.Note)
        {
            _ = AskNoteAsync(request);
            return;
        }
        CloseInlineEditor(commit: false);
        PdfColor color = Controller.TextColor;
        var editor = new Editor
        {
            FontSize = Math.Max(6, request.FontSize),
            TextColor = Color.FromRgb(color.R, color.G, color.B),
            BackgroundColor = Color.FromRgba(255, 255, 255, 235),
            AutoSize = EditorAutoSizeOption.TextChanges,
            MinimumWidthRequest = Math.Max(60, request.Bounds.Width),
            MinimumHeightRequest = Math.Max(24, request.Bounds.Height),
            AutomationId = "PdfInlineEditor",
        };
        ToolTipProperties.SetText(editor, "Enter: done · Shift+Enter: new line · Esc: cancel");
        AbsoluteLayout.SetLayoutBounds(editor, new Rect(request.Bounds.X - 2, request.Bounds.Y - 2, -1, -1));
        editor.HandlerChanged += (_, _) =>
        {
            if (editor.Handler?.PlatformView is MgTextBoxView box)
            {
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == "Escape")
                    {
                        e.Handled = true;
                        CloseInlineEditor(commit: false);
                    }
                    else if (e.Key == "Enter" && !e.Modifiers.HasFlag(MgKeyModifiers.Shift))
                    {
                        e.Handled = true;
                        CloseInlineEditor(commit: true);
                    }
                };
            }
        };
        editor.Unfocused += (_, _) => Dispatcher.Dispatch(() =>
        {
            if (_inlineEditor == editor)
                CloseInlineEditor(commit: true);
        });
        _inlineEditor = editor;
        _inlineRequest = request;
        _editorLayer.Children.Add(editor);
        Dispatcher.Dispatch(() => editor.Focus());
    }

    private async Task AskNoteAsync(PdfTextInputRequest request)
    {
        string? text = await PdfDialogs.PromptAsync(this, Controller, Strings["Tool.Note"], Strings.Get("Note.Prompt", "Comment:"), multiline: true);
        Controller.CompleteTextInput(request, text);
    }

    private void CloseInlineEditor(bool commit)
    {
        if (_inlineEditor is not { } editor || _inlineRequest is not { } request)
            return;
        _inlineEditor = null;
        _inlineRequest = null;
        _editorLayer.Children.Remove(editor);
        Controller.CompleteTextInput(request, commit ? editor.Text : null);
        PageView.FocusPages();
    }

    // ---- form fields: the input proxy takes the keyboard (on-screen keyboards, input methods) ----

    private void OnTextFieldFocusChanged(bool focused)
    {
        if (focused)
        {
            Dispatcher.Dispatch(() =>
            {
                if (!Controller.IsTextFieldFocused)
                    return;
                ResetProxy();
                _inputProxy.Focus();
            });
        }
        else if (_inputProxy.IsFocused)
        {
            PageView.FocusPages();
        }
    }

    private void ResetProxy()
    {
        _resettingProxy = true;
        _inputProxy.Text = _proxyText = string.Empty;
        _resettingProxy = false;
    }

    private void OnProxyKeyDown(object? sender, MgKeyEventArgs e)
    {
        bool ctrl = (e.Modifiers & (MgKeyModifiers.Control | MgKeyModifiers.Meta)) != 0;
        // Characters come as text (typed into the proxy); everything else goes to the page's form field.
        if (PdfKeys.IsCharacter(e.Key) && !ctrl && !e.Modifiers.HasFlag(MgKeyModifiers.Alt))
            return;
        if (PageView.HandleKey(e.Key, e.Code, e.Modifiers) || e.Key is "Backspace" or "Delete" or "Enter" or "Tab" or "ArrowLeft" or "ArrowRight" or "ArrowUp" or "ArrowDown" or "Home" or "End")
            e.Handled = true;
        if (!Controller.IsTextFieldFocused)
            PageView.FocusPages();
    }

    private void OnProxyTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_resettingProxy)
            return;
        string now = e.NewTextValue ?? string.Empty;
        if (now.StartsWith(_proxyText, StringComparison.Ordinal))
        {
            PageView.HandleText(now[_proxyText.Length..]);
        }
        else
        {
            // Text removed (an on-screen keyboard's backspace): as many Backspace keys.
            int removed = _proxyText.Length - now.Length;
            for (int i = 0; i < removed; i++)
                PageView.HandleKey("Backspace", "Backspace", MgKeyModifiers.None);
        }
        _proxyText = now;
        if (_proxyText.Length > 64)
            Dispatcher.Dispatch(ResetProxy);
    }

    // ---- keyboard shortcuts ----

    private void OnKeyDown(object? sender, MgKeyEventArgs e)
    {
        if (e.Handled)
            return;
        MgKeyModifiers m = e.Modifiers;
        bool ctrl = (m & (MgKeyModifiers.Control | MgKeyModifiers.Meta)) != 0;
        bool shift = m.HasFlag(MgKeyModifiers.Shift), alt = m.HasFlag(MgKeyModifiers.Alt);
        string key = e.Key.Length == 1 ? e.Key.ToLowerInvariant() : e.Key;
        bool open = Document != null;
        if (key == "Escape" && _rightPanel != PdfRightPanel.None)
            RightPanel = PdfRightPanel.None;
        else if (ctrl && key == "o" && Toolbar.Has(PdfFeatures.Open))
            _ = ShowOpenDialogAsync();
        else if (ctrl && key == "s" && open && Toolbar.Has(PdfFeatures.Save))
            _ = shift ? SaveAsAsync() : SaveAsync();
        else if (ctrl && key == "p" && open && Toolbar.Has(PdfFeatures.Print))
            _ = PrintAsync();
        else if (ctrl && key == "f" && open && Toolbar.Has(PdfFeatures.Search))
            FocusSearch();
        else if (key == "F3" && open && Toolbar.Has(PdfFeatures.Search))
        {
            if (_searchPanel.Text.Length == 0)
                FocusSearch();
            else
                Find(_searchPanel.Text, !shift);
        }
        else if (key == "F4" && Toolbar.Has(PdfFeatures.Sidebar) && _sidebar.HasPanels)
            ShowSidebar = !ShowSidebar;
        else if (alt && key == "ArrowLeft")
            Controller.GoBack();
        else if (alt && key == "ArrowRight")
            Controller.GoForward();
        else
            return;
        e.Handled = true;
    }

    // ---- layout ----

    private void OnSizeChanged()
    {
        bool phone = Width > 0 && Width < PhoneWidth;
        if (phone != _phone)
        {
            _phone = phone;
            if (phone)
            {
                if (ShowSidebar)
                    ShowSidebar = false;
                _rightPanel = PdfRightPanel.None;
            }
            RebuildChrome();
        }
        LayoutPanes();
    }

    /// <summary>Places the sidebar and the panel: beside the pages, or over them in the phone layout.</summary>
    private void LayoutPanes()
    {
        bool sidebar = SidebarVisible;
        View? panel = _rightPanel == PdfRightPanel.Search ? _searchPanel : _rightPanel == PdfRightPanel.Comments ? _commentsPanel : null;
        _sidebar.IsVisible = sidebar;
        _searchPanel.IsVisible = panel == _searchPanel;
        _commentsPanel.IsVisible = panel == _commentsPanel;
        double width = Width > 0 ? Width : 800;
        if (_phone)
        {
            // Over the pages, with a shadow-like edge.
            Grid.SetColumn(_sidebar, 1);
            Grid.SetColumn(_searchPanel, 1);
            Grid.SetColumn(_commentsPanel, 1);
            _sidebar.WidthRequest = Math.Min(300, width * 0.85);
            _sidebar.HorizontalOptions = LayoutOptions.Start;
            foreach (View p in new View[] { _searchPanel, _commentsPanel })
            {
                p.WidthRequest = Math.Min(360, width);
                p.HorizontalOptions = LayoutOptions.End;
            }
            _sidebar.ZIndex = _searchPanel.ZIndex = _commentsPanel.ZIndex = 10;
        }
        else
        {
            Grid.SetColumn(_sidebar, 0);
            Grid.SetColumn(_searchPanel, 2);
            Grid.SetColumn(_commentsPanel, 2);
            _sidebar.WidthRequest = Math.Min(SidebarWidth, width / 2);
            _sidebar.HorizontalOptions = LayoutOptions.Fill;
            foreach (View p in new View[] { _searchPanel, _commentsPanel })
            {
                p.WidthRequest = Math.Min(320, width / 2);
                p.HorizontalOptions = LayoutOptions.Fill;
            }
            _sidebar.ZIndex = _searchPanel.ZIndex = _commentsPanel.ZIndex = 0;
        }
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        SyncItemContexts();
    }
}

/// <summary>The panel on the right of the pages.</summary>
internal enum PdfRightPanel
{
    None, Search, Comments,
}
