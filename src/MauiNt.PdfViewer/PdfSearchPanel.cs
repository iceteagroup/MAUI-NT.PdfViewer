// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>
/// The search panel of <see cref="PdfViewer"/>: the search field (previous and next result, "2 of 9"), Match case and
/// Whole words, and the results (page and the text around the hit); a tap on a result shows it.
/// </summary>
internal sealed class PdfSearchPanel : Grid
{
    private readonly PdfViewer _viewer;
    private readonly ChromeBar _header;
    private readonly ChromeLabel _title;
    private readonly ChromeButton _close;
    private readonly ChromeField _field;
    private readonly ChromeLabel _count;
    private readonly ChromeButton _prev, _next;
    private readonly ChromeBar _options;
    private readonly ChromeTextButton _matchCase, _wholeWords;
    private readonly ChromeList _results;
    private readonly BoxView _edge = new() { WidthRequest = 1, HorizontalOptions = LayoutOptions.Start };
    private int _shownCount = -1;
    private int _typingVersion;
    private bool _settingText;

    public PdfSearchPanel(PdfViewer viewer)
    {
        _viewer = viewer;
        PdfViewController c = viewer.Controller;
        PdfViewerStrings s = c.Strings;
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        RowDefinitions.Add(new RowDefinition(GridLength.Star));

        _header = new ChromeBar(c, 48) { CenterOnBar = false, SidePadding = 8, BottomLine = false, BarBackground = () => c.Theme.Background };
        _title = _header.Add(new ChromeLabel(s["Search"]) { Strong = true }, ChromeZone.Left);
        _close = _header.Add(new ChromeButton(() => c.Icons[PdfIcon.Close], s["Close"], _ => viewer.ShowSearch = false) { Name = "Close" }, ChromeZone.Right);

        _field = new ChromeField(c, PdfIcon.Search) { Margin = new Thickness(12, 4, 12, 6) };
        _field.Entry.Placeholder = s["Search.Placeholder"];
        _field.Entry.AutomationId = "PdfSearchBox";
        _count = _field.Buttons.Add(new ChromeLabel(string.Empty) { TextSize = ChromePainter.SmallTextSize }, ChromeZone.Right);
        _prev = _field.Buttons.Add(new ChromeButton(() => c.Icons[PdfIcon.Up], s["Search.Previous"] + " (Shift+F3)", _ => Find(false)) { Size = 28, Name = "Search.Previous" }, ChromeZone.Right);
        _next = _field.Buttons.Add(new ChromeButton(() => c.Icons[PdfIcon.Down], s["Search.Next"] + " (F3)", _ => Find(true)) { Size = 28, Name = "Search.Next" }, ChromeZone.Right);

        _options = new ChromeBar(c, 40) { CenterOnBar = false, SidePadding = 12, BarBackground = () => c.Theme.Background };
        _matchCase = _options.Add(new ChromeTextButton(s["Search.MatchCase"], () => Toggle(_matchCase!)) { Chip = true, Name = "Search.MatchCase" }, ChromeZone.Left);
        _wholeWords = _options.Add(new ChromeTextButton(s["Search.WholeWords"], () => Toggle(_wholeWords!)) { Chip = true, Name = "Search.WholeWords" }, ChromeZone.Left);

        _results = new ChromeList(c) { AutomationId = "PdfSearchResults" };
        _results.ItemClicked += (_, item) =>
        {
            if (item is ResultItem r)
            {
                c.ShowSearchResult(r.Index);
                if (viewer.IsPhoneLayout)
                    viewer.ShowSearch = false;
            }
        };

        this.Add(_header, 0, 0);
        this.Add(_field, 0, 1);
        this.Add(_options, 0, 2);
        this.Add(_results, 0, 3);
        this.Add(_edge, 0, 0);
        Grid.SetRowSpan((BindableObject)_edge, 4);

        _field.KeyDown += (_, e) =>
        {
            if (e.Key == "Enter")
            {
                _typingVersion++;
                Find(!e.Modifiers.HasFlag(MgKeyModifiers.Shift));
                e.Handled = true;
            }
            else if (e.Key == "Escape")
            {
                viewer.ShowSearch = false;
                e.Handled = true;
            }
            else if (e.Key == "F3")
            {
                Find(!e.Modifiers.HasFlag(MgKeyModifiers.Shift));
                e.Handled = true;
            }
        };
        _field.Entry.TextChanged += (_, _) =>
        {
            if (!_settingText)
                _ = SearchAfterTypingAsync();
        };
        c.SearchChanged += (_, _) => UpdateResults();
        c.DocumentChanged += (_, _) => UpdateResults();
        c.Strings.Changed += (_, _) => UpdateTexts();
        c.Theme.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
        UpdateResults();
    }

    /// <summary>The search field.</summary>
    public Entry SearchBox => _field.Entry;

    public string Text => _field.Text;

    /// <summary>Only matches of the same case.</summary>
    public bool MatchCase
    {
        get => _matchCase.Checked;
        set
        {
            _matchCase.Checked = value;
            _options.Invalidate();
        }
    }

    /// <summary>Only whole words.</summary>
    public bool WholeWords
    {
        get => _wholeWords.Checked;
        set
        {
            _wholeWords.Checked = value;
            _options.Invalidate();
        }
    }

    internal ChromeList Results => _results;

    internal ChromeBar Options => _options;

    private void ApplyTheme()
    {
        BackgroundColor = ChromePainter.C(_viewer.Theme.Background);
        _edge.Color = ChromePainter.C(_viewer.Theme.Line);
    }

    private void UpdateTexts()
    {
        PdfViewerStrings s = _viewer.Strings;
        _title.Text = s["Search"];
        _close.ToolTip = s["Close"];
        _field.Entry.Placeholder = s["Search.Placeholder"];
        _prev.ToolTip = s["Search.Previous"] + " (Shift+F3)";
        _next.ToolTip = s["Search.Next"] + " (F3)";
        _matchCase.Text = s["Search.MatchCase"];
        _wholeWords.Text = s["Search.WholeWords"];
        _results.EmptyText = EmptyText;
        _header.Relayout();
        _options.Relayout();
        UpdateCount();
    }

    private void Toggle(ChromeTextButton chip)
    {
        chip.Checked = !chip.Checked;
        _options.Invalidate();
        if (Text.Length > 0)
            _viewer.Controller.Search(Text, MatchCase, WholeWords);
    }

    private async Task SearchAfterTypingAsync()
    {
        int version = ++_typingVersion;
        await Task.Delay(350);
        if (version != _typingVersion)
            return;
        if (Text != _viewer.Controller.SearchText)
            _viewer.Find(Text);
    }

    private void Find(bool forward) => _viewer.Find(Text, forward);

    /// <summary>Puts the text in the field (without searching).</summary>
    internal void SetText(string text)
    {
        if (Text == text)
            return;
        _settingText = true;
        try
        {
            _field.Text = text;
        }
        finally
        {
            _settingText = false;
        }
        _typingVersion++;
    }

    /// <summary>Focuses the field and selects its text.</summary>
    public void FocusSearchBox() => _field.FocusEntry();

    private string EmptyText
    {
        get
        {
            PdfViewController c = _viewer.Controller;
            return c.SearchText.Length == 0 ? string.Empty : c.IsSearching ? "…" : c.Strings["Search.None"];
        }
    }

    private void UpdateCount()
    {
        PdfViewController c = _viewer.Controller;
        int count = c.SearchResults.Count;
        _count.Text = count == 0 ? string.Empty
            : string.Format(CultureInfo.CurrentCulture, c.Strings["Search.Count"], Math.Max(0, c.CurrentSearchIndex) + 1, count) + (c.IsSearching ? "+" : string.Empty);
        _count.Visible = _count.Text.Length > 0;
        _prev.Enabled = _next.Enabled = count > 0;
        _field.RelayoutButtons();
    }

    private void UpdateResults()
    {
        PdfViewController c = _viewer.Controller;
        UpdateCount();
        _results.EmptyText = EmptyText;
        IReadOnlyList<PdfSearchResult> results = c.SearchResults;
        int shown = Math.Min(results.Count, 1000);
        if (shown != _shownCount)
        {
            _shownCount = shown;
            var items = new List<ChromeListItem>();
            for (int i = 0; i < shown; i++)
                items.Add(new ResultItem(c, results[i], i));
            _results.SetItems(items, keepScroll: true);
        }
        if (c.CurrentSearchIndex >= 0 && c.CurrentSearchIndex < _results.Items.Count)
            _results.Select(_results.Items[c.CurrentSearchIndex]);
    }

    /// <summary>A result: its page and the text around it, the hit marked.</summary>
    private sealed class ResultItem : ChromeListItem
    {
        private const int MaxLines = 2;
        private readonly PdfViewController _controller;
        private readonly PdfSearchResult _result;
        private (string Before, string Hit, string After)? _snippet;
        private float _layoutWidth = -1;
        private List<(string Text, RectF Bounds, bool Hit)> _words = new();
        private int _lines = 1;

        public ResultItem(PdfViewController controller, PdfSearchResult result, int index)
        {
            _controller = controller;
            _result = result;
            Index = index;
        }

        public int Index { get; }

        private (string Before, string Hit, string After) Snippet => _snippet ??= ReadSnippet();

        private (string, string, string) ReadSnippet()
        {
            try
            {
                PdfPage page = _controller.Document!.GetPage(_result.PageIndex);
                int from = Math.Max(0, _result.Start - 48);
                string before = page.GetText(from, _result.Start - from);
                string hit = page.GetText(_result.Start, _result.Count);
                string after = page.GetText(_result.Start + _result.Count, 96);
                static string Clean(string s) => Regex.Replace(s, @"\s+", " ");
                before = Clean(before);
                after = Clean(after);
                // Whole words at the start.
                int space = before.IndexOf(' ');
                if (from > 0 && space >= 0 && space < before.Length - 1)
                    before = "…" + before[(space + 1)..];
                return (before, Clean(hit), after);
            }
            catch (Exception e) when (e is PdfException or ObjectDisposedException or NullReferenceException or ArgumentException)
            {
                return (string.Empty, _controller.SearchText, string.Empty);
            }
        }

        private void Layout(float width)
        {
            if (Math.Abs(width - _layoutWidth) < 0.5f)
                return;
            _layoutWidth = width;
            const float size = ChromePainter.TextSize;
            float lh = ChromePainter.LineHeight(size);
            float space = ChromePainter.MeasureWidth("a a", size) - ChromePainter.MeasureWidth("aa", size);
            var words = new List<(string, RectF, bool)>();
            (string before, string hit, string after) = Snippet;
            float x = 0;
            int line = 0;
            bool full = false;
            foreach ((string text, bool isHit) in new[] { (before, false), (hit, true), (after, false) })
            {
                foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (full)
                        break;
                    float w = ChromePainter.MeasureWidth(word, size, isHit);
                    if (x > 0 && x + space + w > width)
                    {
                        if (line + 1 >= MaxLines)
                        {
                            full = true;
                            break;
                        }
                        line++;
                        x = 0;
                    }
                    if (x > 0)
                        x += space;
                    words.Add((word, new RectF(x, line * lh, Math.Min(w, width), lh), isHit));
                    x += w;
                }
            }
            if (full && words.Count > 0)
            {
                var last = words[^1];
                words[^1] = (last.Item1 + "…", new RectF(last.Item2.X, last.Item2.Y, last.Item2.Width + space * 2, last.Item2.Height), last.Item3);
            }
            _words = words;
            _lines = line + 1;
        }

        public override float Measure(ChromeList list, float width)
        {
            Layout(width - 20);
            return 14 + ChromePainter.LineHeight(ChromePainter.SmallTextSize) + 4 + _lines * ChromePainter.LineHeight(ChromePainter.TextSize) + 4;
        }

        public override void Paint(ICanvas canvas, ChromeList list, RectF bounds, bool hover, bool selected)
        {
            PdfViewerTheme t = list.Theme;
            var card = new RectF(bounds.X, bounds.Y + 2, bounds.Width, bounds.Height - 4);
            list.PaintRowBack(canvas, card, hover, selected);
            float x = card.X + 10, y = card.Y + 6;
            string page = _controller.Document is { IsDisposed: false } doc && _result.PageIndex < doc.PageCount ? doc.GetPage(_result.PageIndex).Label : (_result.PageIndex + 1).ToString(CultureInfo.CurrentCulture);
            float sh = ChromePainter.LineHeight(ChromePainter.SmallTextSize);
            ChromePainter.DrawText(canvas, string.Format(CultureInfo.CurrentCulture, _controller.Strings["Search.Page"], page),
                new RectF(x, y, card.Width - 20, sh), ChromePainter.SmallTextSize, ChromePainter.C(selected ? t.Accent : t.Muted));
            y += sh + 4;
            Layout(card.Width - 20);
            Color mark = t.IsDark ? Color.FromRgb(120, 98, 26) : Color.FromRgb(253, 230, 138);
            foreach ((string text, RectF r, bool hit) in _words)
            {
                var wr = new RectF(x + r.X, y + r.Y, r.Width, r.Height);
                if (hit)
                    ChromePainter.FillRounded(canvas, mark, new RectF(wr.X - 2, wr.Y, wr.Width + 4, wr.Height), 3);
                ChromePainter.DrawText(canvas, text, new RectF(wr.X, wr.Y, wr.Width + 4, wr.Height), ChromePainter.TextSize, ChromePainter.C(t.Foreground), hit);
            }
        }
    }
}
