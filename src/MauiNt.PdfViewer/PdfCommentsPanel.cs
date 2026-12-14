// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>
/// The comments panel of <see cref="PdfViewer"/>: the comments (annotations) grouped by page, replies indented, with
/// their author, date, type and text; a tap shows the comment on its page; edit and delete when editing is allowed.
/// </summary>
internal sealed class PdfCommentsPanel : Grid
{
    private readonly PdfViewer _viewer;
    private readonly ChromeBar _header;
    private readonly ChromeLabel _title, _count;
    private readonly ChromeButton _close;
    private readonly ChromeList _list;
    private readonly BoxView _edge = new() { WidthRequest = 1, HorizontalOptions = LayoutOptions.Start };
    private bool _selecting, _dirty = true;

    public PdfCommentsPanel(PdfViewer viewer)
    {
        _viewer = viewer;
        PdfViewController c = viewer.Controller;
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        RowDefinitions.Add(new RowDefinition(GridLength.Star));
        _header = new ChromeBar(c, 48) { CenterOnBar = false, SidePadding = 8, BarBackground = () => c.Theme.Background };
        _title = _header.Add(new ChromeLabel(c.Strings["Comments"]) { Strong = true }, ChromeZone.Left);
        _count = _header.Add(new ChromeLabel(string.Empty), ChromeZone.Left);
        _close = _header.Add(new ChromeButton(() => c.Icons[PdfIcon.Close], c.Strings["Close"], _ => viewer.RightPanel = PdfRightPanel.None) { Name = "Close" }, ChromeZone.Right);
        _list = new ChromeList(c) { EmptyText = c.Strings["Comments.None"], AutomationId = "PdfComments" };
        _list.ItemClicked += (_, item) =>
        {
            if (item is CommentItem ci)
            {
                _selecting = true;
                try
                {
                    c.ShowAnnotation(ci.Annotation);
                }
                finally
                {
                    _selecting = false;
                }
            }
        };
        _list.ItemDoubleClicked += (_, item) =>
        {
            if (item is CommentItem ci)
                _ = viewer.EditAnnotationAsync(ci.Annotation);
        };
        this.Add(_header, 0, 0);
        this.Add(_list, 0, 1);
        this.Add(_edge, 0, 0);
        Grid.SetRowSpan((BindableObject)_edge, 2);

        c.DocumentChanged += (_, _) => Invalidate();
        c.AnnotationsChanged += (_, _) => Invalidate();
        c.SelectedAnnotationChanged += (_, _) => SelectComment(c.SelectedAnnotation);
        c.Strings.Changed += (_, _) =>
        {
            _title.Text = c.Strings["Comments"];
            _close.ToolTip = c.Strings["Close"];
            _list.EmptyText = c.Strings["Comments.None"];
            _header.Relayout();
            _list.Measure();
        };
        c.Theme.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    internal ChromeList List => _list;

    /// <summary>The number of comments.</summary>
    public int CommentCount { get; private set; }

    private void ApplyTheme()
    {
        BackgroundColor = ChromePainter.C(_viewer.Theme.Background);
        _edge.Color = ChromePainter.C(_viewer.Theme.Line);
    }

    /// <summary>The comments changed: read again now when shown, else when shown next.</summary>
    private void Invalidate()
    {
        _dirty = true;
        if (IsVisible)
            Reload();
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(IsVisible) && IsVisible && _dirty)
            Reload();
    }

    /// <summary>Reads the comments again.</summary>
    public void Reload()
    {
        _dirty = false;
        PdfDocument? document = _viewer.Controller.Document;
        var items = new List<ChromeListItem>();
        int total = 0;
        if (document is { IsDisposed: false })
        {
            for (int i = 0; i < document.PageCount; i++)
            {
                var comments = document.GetPage(i).Annotations.Where(a => a.IsComment).ToList();
                if (comments.Count == 0)
                    continue;
                items.Add(new ChromeListHeader(string.Format(CultureInfo.CurrentCulture, _viewer.Strings["Search.Page"], document.GetPage(i).Label), comments.Count.ToString(CultureInfo.CurrentCulture)));
                // Replies under the comment they answer, in order.
                var byIndex = comments.ToDictionary(a => a.Index);
                int Depth(PdfAnnotation a)
                {
                    int depth = 0;
                    while (a.InReplyToIndex >= 0 && byIndex.TryGetValue(a.InReplyToIndex, out PdfAnnotation? parent) && depth < 4)
                    {
                        a = parent;
                        depth++;
                    }
                    return depth;
                }
                var added = new HashSet<PdfAnnotation>();
                void AddThread(PdfAnnotation a)
                {
                    if (!added.Add(a))
                        return;
                    items.Add(new CommentItem(this, a, Depth(a)));
                    foreach (PdfAnnotation reply in comments.Where(r => r.InReplyToIndex == a.Index && r != a))
                        AddThread(reply);
                }
                foreach (PdfAnnotation a in comments.Where(a => a.InReplyToIndex < 0 || !byIndex.ContainsKey(a.InReplyToIndex)))
                    AddThread(a);
                total += comments.Count;
            }
        }
        CommentCount = total;
        _count.Text = total > 0 ? total.ToString(CultureInfo.CurrentCulture) : string.Empty;
        _header.Relayout();
        _list.SetItems(items, keepScroll: true);
        SelectComment(_viewer.Controller.SelectedAnnotation);
    }

    private void SelectComment(PdfAnnotation? annotation)
    {
        if (annotation == null)
        {
            _list.Select(null, false);
            return;
        }
        ChromeListItem? item = _list.Items.FirstOrDefault(i => i is CommentItem c && c.Annotation.PageIndex == annotation.PageIndex && c.Annotation.Index == annotation.Index);
        _list.Select(item, !_selecting);
    }

    private async void Delete(PdfAnnotation a)
    {
        PdfViewerStrings s = _viewer.Strings;
        string question = string.Format(CultureInfo.CurrentCulture, s["Comments.DeleteConfirm"], a.TypeName.ToLower(CultureInfo.CurrentCulture));
        if (await PdfDialogs.ShowAsync(_viewer, _viewer.Controller, s["Delete"], question, PdfDialogButtons.OkCancel) != true)
            return;
        _viewer.Controller.SelectedAnnotation = a;
        _viewer.Controller.DeleteSelectedAnnotation();
    }

    internal static PdfIcon IconOf(PdfAnnotationType type) => type switch
    {
        PdfAnnotationType.Highlight => PdfIcon.Highlight,
        PdfAnnotationType.Underline or PdfAnnotationType.Squiggly => PdfIcon.Underline,
        PdfAnnotationType.StrikeOut => PdfIcon.StrikeOut,
        PdfAnnotationType.Ink => PdfIcon.Draw,
        PdfAnnotationType.FreeText => PdfIcon.Text,
        PdfAnnotationType.Stamp => PdfIcon.Stamp,
        PdfAnnotationType.FileAttachment => PdfIcon.Attachment,
        PdfAnnotationType.Redact => PdfIcon.RedactArea,
        _ => PdfIcon.Note,
    };

    /// <summary>A comment: its type icon, author, date, type and text; Edit and Delete under the selected one.</summary>
    private sealed class CommentItem : ChromeListItem
    {
        private const int MaxTextLines = 6;
        private readonly PdfCommentsPanel _panel;
        private RectF _edit, _delete;

        public CommentItem(PdfCommentsPanel panel, PdfAnnotation annotation, int depth)
        {
            _panel = panel;
            Annotation = annotation;
            Depth = depth;
        }

        public PdfAnnotation Annotation { get; }
        public int Depth { get; }

        private bool Selected => _panel._list.SelectedItem == this;

        private bool ShowActions => Selected && _panel._viewer.CanEdit;

        private float Indent => Depth * 22;

        private string Header => string.IsNullOrEmpty(Annotation.Author) ? Annotation.TypeName : Annotation.Author;

        private string Date => Annotation.ModificationDate?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? string.Empty;

        private static float TextWidth(float cardWidth) => cardWidth - 8 - 28 - 10 - 10;

        public override float Measure(ChromeList list, float width)
        {
            float lh = ChromePainter.LineHeight(ChromePainter.TextSize), sh = ChromePainter.LineHeight(ChromePainter.SmallTextSize);
            float h = 8 + lh + sh + 2;
            if (Annotation.Contents.Length > 0)
                h += 4 + ChromePainter.Wrap(Annotation.Contents, ChromePainter.TextSize, TextWidth(width - Indent), false, MaxTextLines).Count * lh;
            h += 10;
            if (ShowActions)
                h += 28;
            return Math.Max(h, 48) + 4;
        }

        public override void Paint(ICanvas canvas, ChromeList list, RectF bounds, bool hover, bool selected)
        {
            PdfViewerTheme t = list.Theme;
            var card = new RectF(bounds.X + Indent, bounds.Y + 2, bounds.Width - Indent, bounds.Height - 4);
            list.PaintRowBack(canvas, card, hover, selected);
            if (Depth > 0)
                ChromePainter.Line(canvas, ChromePainter.C(t.Line), card.X - 10, card.Y + 4, card.X - 10, card.Bottom - 4, 2);

            // The type icon in a circle of the annotation's color.
            const float d = 28, s = 16;
            var circle = new RectF(card.X + 8, card.Y + 8, d, d);
            Color color = Annotation.Color is PdfColor pc ? ChromePainter.C(PdfColor.FromRgb(pc.R, pc.G, pc.B)) : ChromePainter.C(t.Accent);
            ChromePainter.FillRounded(canvas, ChromePainter.Mix(ChromePainter.C(t.Background), color, t.IsDark ? 0.35 : 0.3), circle, d / 2);
            ChromePainter.DrawIcon(canvas, list.Controller.Icons[IconOf(Annotation.Type)], new RectF(circle.X + (d - s) / 2, circle.Y + (d - s) / 2, s, s), ChromePainter.C(t.Foreground));

            float lh = ChromePainter.LineHeight(ChromePainter.TextSize), sh = ChromePainter.LineHeight(ChromePainter.SmallTextSize);
            float x = circle.Right + 10, y = card.Y + 8;
            float w = card.Right - x - 10;
            string date = Date;
            float dateWidth = ChromePainter.MeasureWidth(date, ChromePainter.SmallTextSize);
            ChromePainter.DrawText(canvas, Header, new RectF(x, y, Math.Max(10, w - dateWidth - 6), lh), ChromePainter.TextSize, ChromePainter.C(t.Foreground), bold: true);
            ChromePainter.DrawText(canvas, date, new RectF(x, y + 1, w, lh), ChromePainter.SmallTextSize, ChromePainter.C(t.Muted), align: HorizontalAlignment.Right);
            y += lh;
            ChromePainter.DrawText(canvas, Annotation.TypeName, new RectF(x, y, w, sh), ChromePainter.SmallTextSize, ChromePainter.C(t.Muted));
            y += sh + 2;
            if (Annotation.Contents.Length > 0)
            {
                y += 4;
                List<string> lines = ChromePainter.Wrap(Annotation.Contents, ChromePainter.TextSize, w, false, MaxTextLines);
                ChromePainter.DrawLines(canvas, lines, x, y, w, ChromePainter.TextSize, ChromePainter.C(t.Foreground));
                y += lines.Count * lh;
            }
            _edit = _delete = RectF.Zero;
            if (ShowActions)
            {
                y += 8;
                PdfViewerStrings strings = list.Controller.Strings;
                string edit = strings["Comments.Edit"], delete = strings["Delete"];
                float ew = ChromePainter.MeasureWidth(edit, ChromePainter.TextSize, true), dw = ChromePainter.MeasureWidth(delete, ChromePainter.TextSize, true);
                _edit = new RectF(x, y, ew + 2, lh);
                _delete = new RectF(x + ew + 18, y, dw + 2, lh);
                ChromePainter.DrawText(canvas, edit, _edit, ChromePainter.TextSize, ChromePainter.C(t.Accent), bold: true);
                ChromePainter.DrawText(canvas, delete, _delete, ChromePainter.TextSize, ChromePainter.C(t.Danger), bold: true);
                // Relative to the row (the list scrolls).
                _edit = new RectF(_edit.X, _edit.Y - bounds.Y, _edit.Width, _edit.Height);
                _delete = new RectF(_delete.X, _delete.Y - bounds.Y, _delete.Width, _delete.Height);
            }
        }

        public override bool Click(ChromeList list, PointF p, RectF bounds)
        {
            if (!ShowActions)
                return false;
            var local = new PointF(p.X, p.Y - bounds.Y);
            if (_edit.Inflate(6, 6).Contains(local))
            {
                _ = _panel._viewer.EditAnnotationAsync(Annotation);
                return true;
            }
            if (_delete.Inflate(6, 6).Contains(local))
            {
                _panel.Delete(Annotation);
                return true;
            }
            return false;
        }
    }
}
