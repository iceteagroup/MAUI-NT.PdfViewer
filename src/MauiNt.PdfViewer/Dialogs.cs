// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MauiNt.Platform;
using MauiNt.Platform.Dialogs;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using Microsoft.Maui.Storage;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>The buttons of a message dialog.</summary>
public enum PdfDialogButtons
{
    Ok, OkCancel, YesNo, YesNoCancel,
}

/// <summary>Where a document is saved: a file path, or a stream (a mobile platform's document picker).</summary>
internal sealed record PdfSaveTarget(string? Path, Func<Stream>? OpenWrite);

/// <summary>
/// The viewer's dialogs, drawn over its window in the viewer's theme (MAUI NT's overlay layer): messages, text
/// prompts, the signature pad, the color picker, the document properties; and the file dialogs (the platform's, else
/// MAUI NT's drawn one).
/// </summary>
internal static class PdfDialogs
{
    // ---- the card ----

    /// <summary>A dialog shown over the window: a card with a title, a body and buttons, completed with a result.</summary>
    private sealed class Dialog<T>
    {
        private readonly TaskCompletionSource<T> _done = new();
        private readonly T _cancel;
        private MgViewOverlay? _overlay;

        public Dialog(T cancel) => _cancel = cancel;

        public Task<T> Task => _done.Task;

        public void Complete(T value)
        {
            if (_done.Task.IsCompleted)
                return;
            _overlay?.Close();
            _done.TrySetResult(value);
        }

        public void Cancel() => Complete(_cancel);

        public Task<T> Show(VisualElement anchor, PdfViewController c, string title, View? body, IReadOnlyList<(string Text, bool Primary, bool Danger, Func<T> Result)> buttons,
            View? focus = null, double width = 420)
        {
            if (anchor is not { Handler: { PlatformView: MgView node, MauiContext: { } context } } || node.Root is not { } root)
                return System.Threading.Tasks.Task.FromResult(_cancel);
            PdfViewerTheme t = c.Theme;
            var content = new VerticalStackLayout { Spacing = 12 };
            content.Children.Add(new Label
            {
                Text = title, FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = ChromePainter.C(t.Foreground),
                LineBreakMode = LineBreakMode.TailTruncation,
            });
            if (body != null)
                content.Children.Add(body);
            var bar = new ChromeBar(c, 44) { BottomLine = false, SidePadding = 0, CenterOnBar = false, Margin = new Thickness(0, 4, 0, 0) };
            foreach ((string text, bool primary, bool danger, Func<T> result) in buttons)
                bar.Add(new ChromeTextButton(text, () => Complete(result()), danger) { Primary = primary, Name = "Dialog." + text }, ChromeZone.Right);
            content.Children.Add(bar);
            var card = new Border
            {
                Content = content,
                Padding = new Thickness(20, 18, 20, 14),
                BackgroundColor = ChromePainter.C(t.Background),
                Stroke = ChromePainter.C(t.Line),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                Shadow = new Shadow { Brush = Colors.Black, Opacity = t.IsDark ? 0.5f : 0.22f, Radius = 24, Offset = new Point(0, 8) },
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                MaximumWidthRequest = width,
                WidthRequest = width,
                Margin = new Thickness(16),
                AutomationId = "PdfDialog",
            };
            var backdrop = new Grid { BackgroundColor = Color.FromRgba(0, 0, 0, t.IsDark ? 110 : 70) };
            backdrop.Children.Add(card);
            backdrop.Parent = anchor.Window ?? (Element?)Application.Current;
            _overlay = MgViewOverlay.Show(root, backdrop, context, isModal: true);
            _overlay.CardView = card;
            // Escape cancels, wherever the focus is (the dialog is modal).
            void OnPreviewKey(object? sender, MgKeyEventArgs e)
            {
                if (sender == root && e.Key == "Escape" && !e.Handled)
                {
                    e.Handled = true;
                    Cancel();
                }
            }
            MgRoot.PreviewKeyDown += OnPreviewKey;
            _ = _done.Task.ContinueWith(_ => MgRoot.PreviewKeyDown -= OnPreviewKey, TaskScheduler.Default);
            if (focus != null)
                anchor.Dispatcher.Dispatch(() => focus.Focus());
            return Task;
        }
    }

    private static Label Text(PdfViewController c, string text, bool muted = false) => new()
    {
        Text = text, FontSize = 13.5, TextColor = ChromePainter.C(muted ? c.Theme.Muted : c.Theme.Foreground), LineBreakMode = LineBreakMode.WordWrap,
    };

    // ---- messages and prompts ----

    /// <summary>Shows a message; true for OK or Yes, false for No, null for Cancel (or closed).</summary>
    public static Task<bool?> ShowAsync(VisualElement anchor, PdfViewController c, string title, string message, PdfDialogButtons buttons = PdfDialogButtons.Ok)
    {
        var dialog = new Dialog<bool?>(buttons == PdfDialogButtons.YesNo ? false : null);
        string ok = c.Strings.Get("Dialog.OK", "OK"), cancel = c.Strings.Get("Dialog.Cancel", "Cancel");
        string yes = c.Strings.Get("Dialog.Yes", "Yes"), no = c.Strings.Get("Dialog.No", "No");
        var list = new List<(string, bool, bool, Func<bool?>)>();
        switch (buttons)
        {
            case PdfDialogButtons.Ok:
                list.Add((ok, true, false, () => true));
                break;
            case PdfDialogButtons.OkCancel:
                list.Add((cancel, false, false, () => null));
                list.Add((ok, true, false, () => true));
                break;
            case PdfDialogButtons.YesNo:
                list.Add((no, false, false, () => false));
                list.Add((yes, true, false, () => true));
                break;
            default:
                list.Add((cancel, false, false, () => null));
                list.Add((no, false, false, () => false));
                list.Add((yes, true, false, () => true));
                break;
        }
        return dialog.Show(anchor, c, title, Text(c, message), list);
    }

    /// <summary>Asks for a text; null when canceled.</summary>
    public static Task<string?> PromptAsync(VisualElement anchor, PdfViewController c, string title, string prompt, string? initial = null, bool multiline = false, bool password = false)
    {
        var dialog = new Dialog<string?>(null);
        var body = new VerticalStackLayout { Spacing = 8 };
        body.Children.Add(Text(c, prompt));
        InputView input;
        if (multiline)
        {
            input = new Editor { Text = initial ?? string.Empty, HeightRequest = 120, AutoSize = EditorAutoSizeOption.Disabled, AutomationId = "PdfDialogText" };
        }
        else
        {
            var entry = new Entry { Text = initial ?? string.Empty, IsPassword = password, AutomationId = "PdfDialogText" };
            entry.Completed += (_, _) => dialog.Complete(entry.Text ?? string.Empty);
            input = entry;
        }
        body.Children.Add(input);
        return dialog.Show(anchor, c, title, body,
        [
            (c.Strings.Get("Dialog.Cancel", "Cancel"), false, false, () => null),
            (c.Strings.Get("Dialog.OK", "OK"), true, false, () => input.Text ?? string.Empty),
        ], input);
    }

    // ---- the signature pad ----

    /// <summary>Asks for a signature: drawn with the mouse, a pen or a finger, or typed. Null when canceled.</summary>
    public static Task<PdfSignature?> SignatureAsync(VisualElement anchor, PdfViewController c)
    {
        var dialog = new Dialog<PdfSignature?>(null);
        PdfViewerStrings s = c.Strings;
        var pad = new SignaturePad(c) { HeightRequest = 170, AutomationId = "SignaturePad" };
        var name = new Entry { Text = Environment.UserName, Placeholder = s.Get("Signature.Name", "Your name"), AutomationId = "SignatureName" };
        var preview = new Label
        {
            Text = name.Text, FontSize = 30, FontAttributes = FontAttributes.Italic | FontAttributes.Bold, TextColor = Color.FromRgb(23, 37, 84),
            FontFamily = "serif", HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center,
            BackgroundColor = Colors.White, HeightRequest = 120, LineBreakMode = LineBreakMode.TailTruncation,
        };
        name.TextChanged += (_, e) => preview.Text = e.NewTextValue;
        var drawPanel = new VerticalStackLayout { Spacing = 6 };
        drawPanel.Children.Add(Text(c, s.Get("Signature.DrawHint", "Sign in the box with the mouse, a pen or a finger."), muted: true));
        drawPanel.Children.Add(new Border { Content = pad, Stroke = ChromePainter.C(c.Theme.Line), StrokeShape = new RoundRectangle { CornerRadius = 8 }, Padding = 0 });
        var clearBar = new ChromeBar(c, 36) { BottomLine = false, SidePadding = 0, CenterOnBar = false };
        clearBar.Add(new ChromeTextButton(s.Get("Signature.Clear", "Clear"), pad.Clear) { Name = "Signature.Clear" }, ChromeZone.Left);
        drawPanel.Children.Add(clearBar);
        var typePanel = new VerticalStackLayout { Spacing = 8, IsVisible = false };
        typePanel.Children.Add(name);
        typePanel.Children.Add(new Border { Content = preview, Stroke = ChromePainter.C(c.Theme.Line), StrokeShape = new RoundRectangle { CornerRadius = 8 }, Padding = 0 });
        var switchBar = new ChromeBar(c, 40) { BottomLine = false, SidePadding = 0, CenterOnBar = false };
        ChromeSegments? segments = null;
        segments = switchBar.Add(new ChromeSegments(i =>
        {
            segments!.Selected = i;
            drawPanel.IsVisible = i == 0;
            typePanel.IsVisible = i == 1;
            switchBar.Invalidate();
        }) { Width = 220, Name = "Signature.Mode" }, ChromeZone.Left);
        segments.Segments.Add((0, s.Get("Signature.Draw", "Draw")));
        segments.Segments.Add((1, s.Get("Signature.Type", "Type")));
        var body = new VerticalStackLayout { Spacing = 10 };
        body.Children.Add(switchBar);
        body.Children.Add(drawPanel);
        body.Children.Add(typePanel);
        return dialog.Show(anchor, c, s.Get("Signature.Title", "Signature"), body,
        [
            (s.Get("Dialog.Cancel", "Cancel"), false, false, () => null),
            (s.Get("Dialog.OK", "OK"), true, false, () => segments.Selected == 0
                ? pad.Strokes.Count == 0 ? null : PdfSignature.FromStrokes(pad.Strokes)
                : string.IsNullOrWhiteSpace(name.Text) ? null : PdfSignature.FromName(name.Text)),
        ], width: 480);
    }

    /// <summary>The drawing area of the signature pad.</summary>
    private sealed class SignaturePad : ChromeView
    {
        private readonly List<List<PdfPoint>> _strokes = new();
        private List<PdfPoint>? _current;

        public SignaturePad(PdfViewController controller) : base(controller)
        {
        }

        public IReadOnlyList<IReadOnlyList<PdfPoint>> Strokes => _strokes;

        public void Clear()
        {
            _strokes.Clear();
            _current = null;
            Invalidate();
        }

        protected override void OnPointerDown(ChromePointer p)
        {
            _current = [new PdfPoint(p.Position.X, p.Position.Y)];
            _strokes.Add(_current);
            Invalidate();
        }

        protected override void OnPointerMove(ChromePointer p, bool pressed)
        {
            SetCursor(MgCursor.Default);
            if (!pressed || _current == null)
                return;
            _current.Add(new PdfPoint(p.Position.X, p.Position.Y));
            Invalidate();
        }

        protected override void OnPointerUp(ChromePointer p) => _current = null;

        protected override void Paint(ICanvas canvas, RectF bounds)
        {
            canvas.FillColor = Colors.White;
            canvas.FillRectangle(bounds);
            ChromePainter.Line(canvas, Color.FromRgba(0, 0, 0, 40), 24, bounds.Height - 36, bounds.Width - 24, bounds.Height - 36);
            canvas.StrokeColor = Color.FromRgb(23, 37, 84);
            canvas.StrokeSize = 2.5f;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;
            foreach (List<PdfPoint> stroke in _strokes)
            {
                var path = new PathF();
                path.MoveTo((float)stroke[0].X, (float)stroke[0].Y);
                for (int i = 1; i < stroke.Count; i++)
                    path.LineTo((float)stroke[i].X, (float)stroke[i].Y);
                if (stroke.Count == 1)
                    path.LineTo((float)stroke[0].X + 0.1f, (float)stroke[0].Y);
                canvas.DrawPath(path);
            }
        }
    }

    // ---- colors ----

    /// <summary>Asks for a color (the "More colors…" of the color menu); null when canceled.</summary>
    public static Task<PdfColor?> ColorAsync(VisualElement anchor, PdfViewController c, PdfColor initial)
    {
        var dialog = new Dialog<PdfColor?>(null);
        var picker = new MauiNt.Modern.ColorPicker { Color = ChromePainter.C(PdfColor.FromRgb(initial.R, initial.G, initial.B)), AutomationId = "PdfColorPicker" };
        return dialog.Show(anchor, c, c.Strings.Get("Color.Title", "Color"), picker,
        [
            (c.Strings.Get("Dialog.Cancel", "Cancel"), false, false, () => null),
            (c.Strings.Get("Dialog.OK", "OK"), true, false, () => ChromePainter.ToPdfColor(picker.Color.WithAlpha(1))),
        ], width: 360);
    }

    // ---- document properties ----

    public static Task PropertiesAsync(VisualElement anchor, PdfViewController c, PdfDocument document)
    {
        PdfViewerStrings strings = c.Strings;
        var dialog = new Dialog<bool>(false);
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        void Row(string key, string english, string? value)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Add(Text(c, strings.Get(key, english), muted: true), 0, row);
            grid.Add(Text(c, string.IsNullOrWhiteSpace(value) ? "—" : value), 1, row);
        }
        string? fileName = document.FileName;
        long? fileSize = null;
        try
        {
            if (fileName != null && File.Exists(fileName))
                fileSize = new FileInfo(fileName).Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
        Row("Properties.FileName", "File", fileName == null ? null : System.IO.Path.GetFileName(fileName) + (fileSize is long n ? $" ({FormatSize(n)})" : string.Empty));
        Row("Properties.Title", "Title", document.GetMetadata("Title"));
        Row("Properties.Author", "Author", document.GetMetadata("Author"));
        Row("Properties.Subject", "Subject", document.GetMetadata("Subject"));
        Row("Properties.Keywords", "Keywords", document.GetMetadata("Keywords"));
        Row("Properties.Creator", "Creator", document.GetMetadata("Creator"));
        Row("Properties.Producer", "Producer", document.GetMetadata("Producer"));
        Row("Properties.Created", "Created", FormatPdfDate(document.GetMetadata("CreationDate")));
        Row("Properties.Modified", "Modified", FormatPdfDate(document.GetMetadata("ModDate")));
        Row("Properties.Version", "PDF version", document.Version > 0 ? $"{document.Version / 10}.{document.Version % 10}" : null);
        Row("Properties.Pages", "Pages", document.PageCount.ToString(CultureInfo.CurrentCulture));
        if (document.PageCount > 0)
        {
            PdfSize size = document.GetPageSize(0);
            Row("Properties.PageSize", "Page size", FormatPageSize(size.Width, size.Height));
        }
        return dialog.Show(anchor, c, strings.Get("Menu.Properties", "Document properties"), grid,
            [(strings.Get("Dialog.OK", "OK"), true, false, () => true)], width: 480);
    }

    public static string FormatSize(long bytes) =>
        bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / 1048576.0:0.#} MB";

    internal static string? FormatPdfDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        string s = value.StartsWith("D:", StringComparison.Ordinal) ? value[2..] : value;
        string digits = new(s.TakeWhile(char.IsDigit).ToArray());
        if (digits.Length < 4)
            return value;
        int Part(int start, int length, int fallback) => digits.Length >= start + length ? int.Parse(digits.Substring(start, length), CultureInfo.InvariantCulture) : fallback;
        try
        {
            var date = new DateTime(Part(0, 4, 1), Math.Max(1, Part(4, 2, 1)), Math.Max(1, Part(6, 2, 1)), Part(8, 2, 0), Part(10, 2, 0), Part(12, 2, 0));
            return date.ToString("g", CultureInfo.CurrentCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return value;
        }
    }

    internal static string FormatPageSize(double widthPoints, double heightPoints)
    {
        double wmm = widthPoints / 72 * 25.4, hmm = heightPoints / 72 * 25.4;
        string? name = null;
        foreach ((string n, double w, double h) in new[] { ("A3", 297.0, 420.0), ("A4", 210.0, 297.0), ("A5", 148.0, 210.0), ("Letter", 215.9, 279.4), ("Legal", 215.9, 355.6) })
        {
            if ((Math.Abs(wmm - w) < 2 && Math.Abs(hmm - h) < 2) || (Math.Abs(wmm - h) < 2 && Math.Abs(hmm - w) < 2))
                name = n;
        }
        string text = string.Format(CultureInfo.CurrentCulture, "{0:0} × {1:0} mm ({2:0.##} × {3:0.##} in)", wmm, hmm, widthPoints / 72, heightPoints / 72);
        return name != null ? $"{name}, {text}" : text;
    }

    // ---- files ----

    private static FilePickerFileType PdfFileType(bool any)
    {
        var types = new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.Android] = any ? ["*/*"] : ["application/pdf"],
            [DevicePlatform.iOS] = any ? ["public.data"] : ["com.adobe.pdf"],
            [DevicePlatform.MacCatalyst] = any ? ["public.data"] : ["com.adobe.pdf"],
            [DevicePlatform.WinUI] = any ? ["*"] : [".pdf"],
        };
        DevicePlatform current = DeviceInfo.Current.Platform;
        if (!types.ContainsKey(current))
            types[current] = any ? ["*"] : [".pdf"];
        return new FilePickerFileType(types);
    }

    /// <summary>Picks a file to open (a PDF document, or any file); null when canceled.</summary>
    public static async Task<FileResult?> OpenFileAsync(string title, bool pdf = true)
    {
        try
        {
            return await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = title, FileTypes = PdfFileType(!pdf) });
        }
        catch (Exception e) when (e is FeatureNotSupportedException or NotImplementedException or PermissionException)
        {
            return null;
        }
    }

    /// <summary>Asks where to save a file: the platform's save dialog, else a path typed in a prompt. Null when canceled.</summary>
    public static async Task<PdfSaveTarget?> SaveFileAsync(VisualElement anchor, PdfViewController c, string title, string fileName, bool pdf = true)
    {
        IPlatformDialogs? dialogs = null;
        try
        {
            dialogs = PlatformDialogs.For(PlatformServices.Current);
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException)
        {
        }
        if (dialogs != null)
        {
            var request = new PlatformFileDialogRequest
            {
                Kind = PlatformFileDialogKind.Save,
                Title = title,
                FileName = System.IO.Path.GetFileName(fileName),
                InitialDirectory = System.IO.Path.GetDirectoryName(fileName) ?? string.Empty,
                Filters = pdf ? [new PlatformFileFilter("PDF documents", ["*.pdf"]), new PlatformFileFilter("All files", ["*"])] : [new PlatformFileFilter("All files", ["*"])],
                DefaultExtension = pdf ? "pdf" : string.Empty,
                OverwritePrompt = true,
            };
            try
            {
                PlatformFileDialogResult result = await dialogs.ShowFileDialogAsync(request);
                if (result.Status == PlatformDialogStatus.Cancelled)
                    return null;
                if (result.Status == PlatformDialogStatus.Accepted && (result.Paths.Count > 0 || result.OpenWrite != null))
                    return new PdfSaveTarget(result.Paths.FirstOrDefault(), result.OpenWrite);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // The platform's dialog failed: ask for a path instead.
            }
        }
        string initial = System.IO.Path.IsPathRooted(fileName) ? fileName
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), fileName);
        string? path = await PromptAsync(anchor, c, title, c.Strings.Get("Save.Path", "Save to (path of the file):"), initial);
        if (string.IsNullOrWhiteSpace(path))
            return null;
        path = path.Trim();
        if (File.Exists(path) && await ShowAsync(anchor, c, title, string.Format(CultureInfo.CurrentCulture,
                c.Strings.Get("Save.Overwrite", "{0} exists. Replace it?"), System.IO.Path.GetFileName(path)), PdfDialogButtons.YesNo) != true)
            return null;
        return new PdfSaveTarget(path, null);
    }
}
