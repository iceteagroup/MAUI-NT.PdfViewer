// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>The panels of the sidebar, and the comments panel on the right.</summary>
public enum PdfSidebarPanel
{
    /// <summary>The page thumbnails.</summary>
    Thumbnails,
    /// <summary>The outline (bookmarks).</summary>
    Outline,
    /// <summary>The embedded files.</summary>
    Attachments,
    /// <summary>The comments panel (on the right).</summary>
    Comments,
}

/// <summary>
/// The sidebar of <see cref="PdfViewer"/>: page thumbnails, the outline and the attachments, one at a time, chosen with
/// a segmented switch at its top (each panel follows its feature flag).
/// </summary>
internal sealed class PdfSidebar : Grid
{
    private readonly PdfViewer _viewer;
    private readonly ChromeBar _header;
    private readonly ChromeSegments _segments;
    private readonly Grid _attachmentPanel = new();
    private readonly ChromeList _attachments;
    private readonly ChromeBar _attachmentBar;
    private readonly ChromeButton _addAttachment, _removeAttachment;
    private readonly ChromeSeparator _attachmentSeparator;
    private readonly BoxView _edge = new() { WidthRequest = 1, HorizontalOptions = LayoutOptions.End };
    private readonly HashSet<PdfBookmark> _expanded = new();
    private PdfSidebarPanel _current;

    public PdfSidebar(PdfViewer viewer)
    {
        _viewer = viewer;
        PdfViewController c = viewer.Controller;
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        RowDefinitions.Add(new RowDefinition(GridLength.Star));

        Thumbnails = new PdfThumbnailList(c) { AutomationId = "PdfThumbnails" };
        Outline = new ChromeList(c) { AutomationId = "PdfOutline" };
        Outline.ItemClicked += (_, item) =>
        {
            if (item is OutlineItem o)
                OpenBookmark(o.Bookmark);
        };
        Outline.ItemDoubleClicked += (_, item) =>
        {
            if (item is OutlineItem { HasChildren: true } o)
                Toggle(o);
        };

        _attachments = new ChromeList(c) { AutomationId = "PdfAttachments" };
        _attachments.ItemDoubleClicked += (_, _) => _ = OpenAttachmentAsync();
        _attachments.ItemClicked += (_, _) => UpdateAttachmentButtons();
        _attachmentBar = new ChromeBar(c, 44) { CenterOnBar = false, SidePadding = 8, BottomLine = false, TopLine = true };
        _attachmentBar.Add(new ChromeButton(() => c.Icons[PdfIcon.Open], c.Strings["Attachments.Open"], b => _ = OpenAttachmentAsync()) { Name = "Attachments.Open" }, ChromeZone.Left);
        _attachmentBar.Add(new ChromeButton(() => c.Icons[PdfIcon.SaveAs], c.Strings["Attachments.SaveAs"], b => _ = SaveAttachmentAsync()) { Name = "Attachments.SaveAs" }, ChromeZone.Left);
        _attachmentSeparator = _attachmentBar.Add(new ChromeSeparator(), ChromeZone.Left);
        _addAttachment = _attachmentBar.Add(new ChromeButton(() => c.Icons[PdfIcon.Add], c.Strings["Attachments.Add"], b => _ = AddAttachmentAsync()) { Name = "Attachments.Add" }, ChromeZone.Left);
        _removeAttachment = _attachmentBar.Add(new ChromeButton(() => c.Icons[PdfIcon.Delete], c.Strings["Attachments.Remove"], b => _ = RemoveAttachmentAsync()) { Name = "Attachments.Remove" }, ChromeZone.Left);
        _attachmentPanel.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        _attachmentPanel.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        _attachmentPanel.Add(_attachments, 0, 0);
        _attachmentPanel.Add(_attachmentBar, 0, 1);

        _header = new ChromeBar(c, 52) { CenterOnBar = false, SidePadding = 10, BottomLine = false };
        _segments = _header.Add(new ChromeSegments(i => CurrentPanel = (PdfSidebarPanel)i) { Name = "Sidebar.Switch" }, ChromeZone.Left);
        _header.SizeChanged += (_, _) =>
        {
            _segments.Width = Math.Max(0, (float)_header.Width - 20);
            _header.Relayout();
        };
        this.Add(_header, 0, 0);
        this.Add(Thumbnails, 0, 1);
        this.Add(Outline, 0, 1);
        this.Add(_attachmentPanel, 0, 1);
        this.Add(_edge, 0, 0);
        Grid.SetRowSpan((BindableObject)_edge, 2);

        c.Strings.Changed += (_, _) => UpdateSegments();
        c.Theme.Changed += (_, _) => ApplyTheme();
        c.Toolbar.Changed += (_, _) => UpdateSegments();
        ApplyTheme();
        UpdateSegments();
        CurrentPanel = PdfSidebarPanel.Thumbnails;
    }

    public PdfThumbnailList Thumbnails { get; }

    public ChromeList Outline { get; }

    public ChromeList AttachmentList => _attachments;

    /// <summary>The attachment selected in the Attachments panel.</summary>
    public PdfAttachment? SelectedAttachment => (_attachments.SelectedItem as AttachmentItem)?.Attachment;

    /// <summary>The panel shown.</summary>
    public PdfSidebarPanel CurrentPanel
    {
        get => _current;
        set
        {
            if (value == PdfSidebarPanel.Comments || !IsAvailable(value))
                value = new[] { PdfSidebarPanel.Thumbnails, PdfSidebarPanel.Outline, PdfSidebarPanel.Attachments }.FirstOrDefault(IsAvailable, value);
            _current = value;
            Thumbnails.IsVisible = value == PdfSidebarPanel.Thumbnails;
            Outline.IsVisible = value == PdfSidebarPanel.Outline;
            _attachmentPanel.IsVisible = value == PdfSidebarPanel.Attachments;
            _segments.Selected = _segments.Segments.FindIndex(s => s.Id == (int)value);
            _header.Invalidate();
        }
    }

    private bool IsAvailable(PdfSidebarPanel panel) => _viewer.Toolbar.Has(panel switch
    {
        PdfSidebarPanel.Thumbnails => PdfFeatures.Pages,
        PdfSidebarPanel.Outline => PdfFeatures.Outline,
        _ => PdfFeatures.Attachments,
    });

    /// <summary>True when at least one panel is available.</summary>
    public bool HasPanels => IsAvailable(PdfSidebarPanel.Thumbnails) || IsAvailable(PdfSidebarPanel.Outline) || IsAvailable(PdfSidebarPanel.Attachments);

    private void UpdateSegments()
    {
        PdfViewerStrings s = _viewer.Strings;
        _segments.Segments.Clear();
        foreach ((PdfSidebarPanel panel, string key) in new[] { (PdfSidebarPanel.Thumbnails, "Sidebar.Pages"), (PdfSidebarPanel.Outline, "Sidebar.Outline"), (PdfSidebarPanel.Attachments, "Sidebar.Attachments") })
        {
            if (IsAvailable(panel))
                _segments.Segments.Add(((int)panel, s[key]));
        }
        _header.IsVisible = _segments.Segments.Count > 1;
        _header.Relayout();
        Outline.EmptyText = s["Sidebar.NoOutline"];
        _attachments.EmptyText = s["Attachments.None"];
        UpdateAttachmentButtons();
        CurrentPanel = _current;
    }

    private void ApplyTheme()
    {
        BackgroundColor = ChromePainter.C(_viewer.Theme.Background);
        _edge.Color = ChromePainter.C(_viewer.Theme.Line);
    }

    private PdfDocument? Document => _viewer.Controller.Document;

    public void Reload()
    {
        _expanded.Clear();
        ReloadOutline();
        ReloadAttachments();
    }

    // ---- outline ----

    private void ReloadOutline(PdfBookmark? select = null)
    {
        var items = new List<ChromeListItem>();
        if (Document is { IsDisposed: false } document)
        {
            void Add(IReadOnlyList<PdfBookmark> bookmarks, int depth)
            {
                foreach (PdfBookmark b in bookmarks)
                {
                    var item = new OutlineItem(this, b, depth);
                    items.Add(item);
                    if (item.IsExpanded)
                        Add(b.Children, depth + 1);
                }
            }
            if (_expanded.Count == 0)
                MarkOpen(document.Bookmarks);
            Add(document.Bookmarks, 0);
        }
        Outline.SetItems(items, keepScroll: select != null);
        if (select != null)
            Outline.Select(items.FirstOrDefault(i => i is OutlineItem o && o.Bookmark == select), ensureVisible: false);
    }

    private void MarkOpen(IReadOnlyList<PdfBookmark> bookmarks)
    {
        foreach (PdfBookmark b in bookmarks)
        {
            if (b.IsOpen && b.Children.Count > 0)
            {
                _expanded.Add(b);
                MarkOpen(b.Children);
            }
        }
    }

    private void Toggle(OutlineItem item)
    {
        if (!_expanded.Remove(item.Bookmark))
            _expanded.Add(item.Bookmark);
        ReloadOutline(item.Bookmark);
    }

    private void OpenBookmark(PdfBookmark bookmark)
    {
        if (bookmark.Destination != null)
            _viewer.Controller.GoTo(bookmark.Destination);
        else if (bookmark.Uri != null)
            _ = _viewer.OpenLinkAsync(bookmark.Uri);
        if (_viewer.IsPhoneLayout)
            _viewer.ShowSidebar = false;
    }

    /// <summary>A bookmark: its title, indented by depth, with an expander when it has children.</summary>
    private sealed class OutlineItem : ChromeListItem
    {
        private readonly PdfSidebar _sidebar;

        public OutlineItem(PdfSidebar sidebar, PdfBookmark bookmark, int depth)
        {
            _sidebar = sidebar;
            Bookmark = bookmark;
            Depth = depth;
        }

        public PdfBookmark Bookmark { get; }
        public int Depth { get; }
        public bool HasChildren => Bookmark.Children.Count > 0;
        public bool IsExpanded => HasChildren && _sidebar._expanded.Contains(Bookmark);

        private float Indent => Depth * 16;

        public override float Measure(ChromeList list, float width)
        {
            float textWidth = width - Indent - 34;
            int lines = Math.Max(1, ChromePainter.Wrap(Bookmark.Title, ChromePainter.TextSize, textWidth, Depth == 0, 2).Count);
            return Math.Max(32, lines * ChromePainter.LineHeight(ChromePainter.TextSize) + 14);
        }

        public override void Paint(ICanvas canvas, ChromeList list, RectF bounds, bool hover, bool selected)
        {
            PdfViewerTheme t = list.Theme;
            list.PaintRowBack(canvas, new RectF(bounds.X, bounds.Y + 1, bounds.Width, bounds.Height - 2), hover, selected);
            float x = bounds.X + 6 + Indent;
            if (HasChildren)
            {
                const float a = 12;
                var r = new RectF(x, bounds.Y + (bounds.Height - a) / 2, a, a);
                canvas.SaveState();
                if (!IsExpanded)
                    canvas.Rotate(-90, r.Center.X, r.Center.Y);
                ChromePainter.DrawIcon(canvas, list.Controller.Icons[PdfIcon.ChevronDown], r, ChromePainter.C(t.Muted));
                canvas.RestoreState();
            }
            x += 18;
            float w = bounds.Right - x - 8;
            List<string> lines = ChromePainter.Wrap(Bookmark.Title, ChromePainter.TextSize, w, Depth == 0, 2);
            float lh = ChromePainter.LineHeight(ChromePainter.TextSize);
            float y = bounds.Y + (bounds.Height - lines.Count * lh) / 2;
            ChromePainter.DrawLines(canvas, lines, x, y, w, ChromePainter.TextSize, ChromePainter.C(selected ? t.Accent : t.Foreground), Depth == 0);
        }

        public override bool Click(ChromeList list, PointF p, RectF bounds)
        {
            if (!HasChildren || p.X > bounds.X + 6 + Indent + 18)
                return false;
            _sidebar.Toggle(this);
            return true;
        }
    }

    // ---- attachments ----

    public void ReloadAttachments()
    {
        var items = new List<ChromeListItem>();
        if (Document is { IsDisposed: false } document)
        {
            var all = new List<PdfAttachment>(document.Attachments);
            for (int i = 0; i < document.PageCount; i++)
            {
                foreach (PdfAnnotation a in document.GetPage(i).Annotations)
                {
                    if (a.Attachment != null)
                        all.Add(a.Attachment);
                }
            }
            items.AddRange(all.Select(a => new AttachmentItem(a)));
        }
        _attachments.SetItems(items);
        UpdateAttachmentButtons();
    }

    public void UpdateAttachmentButtons()
    {
        bool edit = _viewer.CanEdit;
        _attachmentSeparator.Visible = _addAttachment.Visible = _removeAttachment.Visible = edit;
        PdfAttachment? a = SelectedAttachment;
        foreach (ChromeItem item in _attachmentBar.Items)
            item.Enabled = item == _addAttachment ? Document != null : a != null;
        _removeAttachment.Enabled = a != null && a.PageIndex < 0;
        _attachmentBar.Relayout();
    }

    private async Task OpenAttachmentAsync()
    {
        if (SelectedAttachment is not { } a)
            return;
        PdfViewerStrings s = _viewer.Strings;
        string question = string.Format(CultureInfo.CurrentCulture, s.Get("Attachments.OpenConfirm",
            "Open {0}? Files from documents can be harmful: open only those you trust."), a.Name);
        if (await PdfDialogs.ShowAsync(_viewer, _viewer.Controller, s["Attachments.Open"], question, PdfDialogButtons.OkCancel) != true)
            return;
        try
        {
            // A copy in the cache: a PDF document opens in the viewer, other files in the system's application.
            string folder = Path.Combine(FileSystem.CacheDirectory, "pdf-attachments", Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Path.GetFileName(a.Name));
            a.SaveTo(path);
            if (string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase))
                await _viewer.OpenAsync(path);
            else
                await Launcher.Default.OpenAsync(new OpenFileRequest(a.Name, new ReadOnlyFile(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FeatureNotSupportedException or NotImplementedException or InvalidOperationException or PlatformNotSupportedException)
        {
            await _viewer.AlertAsync(a.Name, e.Message);
        }
    }

    private async Task SaveAttachmentAsync()
    {
        if (SelectedAttachment is not { } a)
            return;
        string title = _viewer.Strings["Attachments.SaveAs"];
        PdfSaveTarget? target = await PdfDialogs.SaveFileAsync(_viewer, _viewer.Controller, title, a.Name, pdf: false);
        if (target == null)
            return;
        try
        {
            if (target.Path != null && target.OpenWrite == null)
            {
                a.SaveTo(target.Path);
            }
            else if (target.OpenWrite != null)
            {
                using Stream stream = target.OpenWrite();
                stream.Write(a.GetData());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _viewer.AlertAsync(title, e.Message);
        }
    }

    private async Task AddAttachmentAsync()
    {
        if (Document == null)
            return;
        string title = _viewer.Strings["Attachments.Add"];
        FileResult? file = await PdfDialogs.OpenFileAsync(title, pdf: false);
        if (file == null || Document == null)
            return;
        try
        {
            using Stream stream = await file.OpenReadAsync();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            Document.AddAttachment(file.FileName, buffer.ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PdfException)
        {
            await _viewer.AlertAsync(title, e.Message);
        }
        ReloadAttachments();
    }

    private async Task RemoveAttachmentAsync()
    {
        if (Document == null || SelectedAttachment is not { } a || a.PageIndex >= 0)
            return;
        PdfViewerStrings s = _viewer.Strings;
        string question = string.Format(CultureInfo.CurrentCulture, s["Attachments.RemoveQuestion"], a.Name);
        if (await PdfDialogs.ShowAsync(_viewer, _viewer.Controller, s["Sidebar.Attachments"], question, PdfDialogButtons.YesNo) != true)
            return;
        Document.RemoveAttachment(a);
        ReloadAttachments();
    }

    /// <summary>An attachment: its name, size and date, its description.</summary>
    private sealed class AttachmentItem : ChromeListItem
    {
        public AttachmentItem(PdfAttachment attachment) => Attachment = attachment;

        public PdfAttachment Attachment { get; }

        private string Details
        {
            get
            {
                string date = (Attachment.ModificationDate ?? Attachment.CreationDate)?.ToString("d", CultureInfo.CurrentCulture) ?? string.Empty;
                string page = Attachment.PageIndex >= 0 ? $"p. {Attachment.PageIndex + 1}" : string.Empty;
                return string.Join(" · ", new[] { PdfDialogs.FormatSize(Attachment.Size), date, page }.Where(x => x.Length > 0));
            }
        }

        public override float Measure(ChromeList list, float width)
        {
            float h = 16 + ChromePainter.LineHeight(ChromePainter.TextSize) + ChromePainter.LineHeight(ChromePainter.SmallTextSize);
            if (Attachment.Description.Length > 0)
                h += ChromePainter.Wrap(Attachment.Description, ChromePainter.SmallTextSize, width - 52, false, 2).Count * ChromePainter.LineHeight(ChromePainter.SmallTextSize) + 2;
            return Math.Max(h, 48);
        }

        public override void Paint(ICanvas canvas, ChromeList list, RectF bounds, bool hover, bool selected)
        {
            PdfViewerTheme t = list.Theme;
            var card = new RectF(bounds.X, bounds.Y + 2, bounds.Width, bounds.Height - 4);
            list.PaintRowBack(canvas, card, hover, selected);
            const float s = 20;
            ChromePainter.DrawIcon(canvas, list.Controller.Icons[PdfIcon.Attachment], new RectF(card.X + 10, card.Y + 8, s, s), ChromePainter.C(selected ? t.Accent : t.Muted));
            float x = card.X + 40, y = card.Y + 6, w = card.Right - x - 8;
            float lh = ChromePainter.LineHeight(ChromePainter.TextSize), sh = ChromePainter.LineHeight(ChromePainter.SmallTextSize);
            ChromePainter.DrawText(canvas, Attachment.Name, new RectF(x, y, w, lh), ChromePainter.TextSize, ChromePainter.C(t.Foreground), true);
            y += lh;
            ChromePainter.DrawText(canvas, Details, new RectF(x, y, w, sh), ChromePainter.SmallTextSize, ChromePainter.C(t.Muted));
            y += sh + 2;
            if (Attachment.Description.Length > 0)
                ChromePainter.DrawLines(canvas, ChromePainter.Wrap(Attachment.Description, ChromePainter.SmallTextSize, w, false, 2), x, y, w, ChromePainter.SmallTextSize, ChromePainter.C(t.Muted));
        }
    }
}
