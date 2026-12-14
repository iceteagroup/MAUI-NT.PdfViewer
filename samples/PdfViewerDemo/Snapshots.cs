// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System.Numerics;
using MauiNt.PdfViewer;
using Microsoft.Maui.Platform.MauiGraphics;
using PdfEngine;

namespace PdfViewerDemo;

/// <summary>
/// The snapshot run (PDFVIEWER_SNAPSHOTS=&lt;folder&gt;, headless): drives the viewer (sidebar panels, search, form
/// filling, editing tools, redaction, the menus, real pointer and keyboard input, a dark theme and the phone layout),
/// saves a PNG per step and exits with 0 when every check passed.
/// </summary>
internal static class Snapshots
{
    private static readonly List<string> s_failures = new();

    public static async Task RunAsync(MainPage page, string folder)
    {
        folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(folder);
        int code;
        try
        {
            await RunStepsAsync(page, folder);
            Console.WriteLine(s_failures.Count == 0 ? "PdfViewerDemo: OK" : $"PdfViewerDemo: FAILED ({s_failures.Count})");
            code = s_failures.Count == 0 ? 0 : 1;
        }
        catch (Exception e)
        {
            Console.WriteLine("PdfViewerDemo: " + e);
            code = 2;
        }
        Environment.Exit(code);
    }

    private static void Check(bool ok, string what)
    {
        if (!ok)
            s_failures.Add(what);
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
    }

    private static async Task Settle(int ms = 250) => await Task.Delay(ms);

    private static async Task Shot(string folder, string name)
    {
        await Settle(350);
        IScreenshotResult? shot = await Screenshot.Default.CaptureAsync();
        if (shot == null)
        {
            Console.WriteLine($"  (no screenshot for {name})");
            return;
        }
        using Stream png = await shot.OpenReadAsync(ScreenshotFormat.Png);
        using FileStream file = File.Create(Path.Combine(folder, name));
        await png.CopyToAsync(file);
        Console.WriteLine($"  shot {name}");
    }

    // ---- pointer and keys through MAUI NT's root (the controls' own handlers) ----

    private static MgRoot Root(PdfViewer viewer) => ((MgView)viewer.PageView.Handler!.PlatformView!).Root!;

    private static Point InWindow(VisualElement element, double x, double y)
    {
        Rect bounds = ((MgView)element.Handler!.PlatformView!).BoundsInRoot();
        return new Point(bounds.X + x, bounds.Y + y);
    }

    private static Point InWindow(PdfViewer viewer, ViewPoint p) => InWindow(viewer.PageView, p.X, p.Y);

    private static async Task Click(MgRoot root, Point p)
    {
        root.OnPointerMoved(1, p, MgPointerDevice.Mouse, MgPointerButtons.None, MgKeyModifiers.None);
        root.OnPointerPressed(1, p, MgPointerDevice.Mouse, MgPointerButtons.Primary, MgKeyModifiers.None);
        root.OnPointerReleased(1, p, MgPointerDevice.Mouse, MgPointerButtons.Primary, MgKeyModifiers.None);
        await Settle(120);
    }

    private static async Task Drag(MgRoot root, Point a, Point b)
    {
        root.OnPointerMoved(1, a, MgPointerDevice.Mouse, MgPointerButtons.None, MgKeyModifiers.None);
        root.OnPointerPressed(1, a, MgPointerDevice.Mouse, MgPointerButtons.Primary, MgKeyModifiers.None);
        for (int i = 1; i <= 8; i++)
            root.OnPointerMoved(1, new Point(a.X + (b.X - a.X) * i / 8, a.Y + (b.Y - a.Y) * i / 8), MgPointerDevice.Mouse, MgPointerButtons.Primary, MgKeyModifiers.None);
        root.OnPointerReleased(1, b, MgPointerDevice.Mouse, MgPointerButtons.Primary, MgKeyModifiers.None);
        await Settle(120);
    }

    private static async Task Key(MgRoot root, string key, MgKeyModifiers modifiers = MgKeyModifiers.None)
    {
        root.OnKeyDown(key, modifiers);
        root.OnKeyUp(key, modifiers);
        await Settle(80);
    }

    private static async Task Type(MgRoot root, string text)
    {
        foreach (char c in text)
        {
            string key = c.ToString();
            root.OnKeyDown(key, MgKeyModifiers.None);
            root.OnTextInput(key);
            root.OnKeyUp(key, MgKeyModifiers.None);
        }
        await Settle(120);
    }

    private static Point Center(ChromeBar bar, string name)
    {
        ChromeItem item = bar.Find(name) ?? throw new InvalidOperationException("No item " + name);
        Rect r = bar.AnchorOf(item);
        return new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    // ---- the run ----

    private static async Task RunStepsAsync(MainPage page, string folder)
    {
        PdfViewer viewer = page.Viewer;
        PdfViewController view = viewer.Controller;
        await Settle(500);
        Check(view.Document?.PageCount == 4, "the sample is open (4 pages)");
        PdfDocument doc = view.Document!;
        PdfPage page0 = doc.GetPage(0);

        // 1. The pages, the thumbnails; a search.
        viewer.Search("viewer");
        await Settle(600);
        Check(view.SearchResults.Count >= 4, $"search found {view.SearchResults.Count} results");
        await Shot(folder, "1-pages.png");

        // 2. Editing: a highlight, a drawing, a stamp, a signature, typed text (inline editor); the comments panel.
        viewer.Search("");
        view.GoToPage(0);
        view.Mode = PdfViewerMode.Annotate;
        await Settle();
        MgRoot root = Root(viewer);
        var hit = page0.Find("thumbnails")[0];
        PdfRect r = page0.GetTextRects(hit.Start, hit.Count)[0];
        view.Tool = PdfTool.Highlight;
        await Drag(root, InWindow(viewer, view.PageToView(0, new PdfPoint(r.Left + 0.5, (r.Top + r.Bottom) / 2))),
            InWindow(viewer, view.PageToView(0, new PdfPoint(r.Right - 0.5, (r.Top + r.Bottom) / 2))));
        view.Tool = PdfTool.Ink;
        view.InkColor = PdfColor.Blue;
        ViewPoint from = view.PageToView(0, new PdfPoint(380, 470));
        view.PointerDown(from, PdfPointerButton.Left, PdfKeyModifiers.None);
        for (int i = 1; i <= 24; i++)
            view.PointerMove(new ViewPoint(from.X + i * 6, from.Y + Math.Sin(i / 2.0) * 14), PdfKeyModifiers.None, true);
        view.PointerUp(new ViewPoint(from.X + 144, from.Y), PdfPointerButton.Left, PdfKeyModifiers.None);
        view.Mode = PdfViewerMode.FillAndSign;
        view.Tool = PdfTool.Stamp;
        view.StampKind = PdfStampKind.Approved;
        await Click(root, InWindow(viewer, view.PageToView(0, new PdfPoint(470, 420))));
        view.Tool = PdfTool.Signature;
        view.Signature = PdfSignature.FromName("Jane Doe");
        await Click(root, InWindow(viewer, view.PageToView(0, new PdfPoint(170, 300))));
        view.Tool = PdfTool.Text;
        await Click(root, InWindow(viewer, view.PageToView(0, new PdfPoint(300, 360))));
        await Settle(300);
        Editor? editor = FindEditor(viewer);
        Check(editor != null, "the Text tool shows the inline editor");
        if (editor != null)
        {
            editor.Text = "Typed on the page";
            await Shot(folder, "2-inline-editor.png");
            await Key(root, "Enter");
        }
        view.Tool = PdfTool.Select;
        view.Mode = PdfViewerMode.View;
        viewer.SidebarPanel = PdfSidebarPanel.Comments;
        await Settle(400);
        IReadOnlyList<PdfAnnotation> annotations = page0.Annotations;
        Check(annotations.Any(a => a.Type == PdfAnnotationType.Highlight), "highlight added (mouse drag)");
        Check(annotations.Any(a => a.Type == PdfAnnotationType.Ink), "drawing added");
        Check(annotations.Any(a => a.Subject == "Stamp"), "stamp added (click)");
        Check(annotations.Any(a => a.Subject == "Signature"), "signature added (click)");
        Check(annotations.Any(a => a.Contents == "Typed on the page"), "typed text added (inline editor, Enter)");
        Check(viewer.CommentsPanel.CommentCount > 5, $"comments panel: {viewer.CommentsPanel.CommentCount} comments listed");
        await Shot(folder, "3-editing-comments.png");

        // 3. The form: typed into a field with real keys, a check box ticked; the outline panel.
        viewer.SidebarPanel = PdfSidebarPanel.Outline;
        view.GoToPage(1);
        await Settle(400);
        await Click(root, InWindow(viewer, view.PageToView(1, new PdfPoint(200, 642))));
        await Settle(200);
        await Type(root, "jane@example.com");
        await Click(root, InWindow(viewer, view.PageToView(1, new PdfPoint(89, 504))));
        await Settle(300);
        Check(doc.GetPage(1).Annotations.Any(a => a.FieldName == "email" && a.FieldValue == "jane@example.com"), "the e-mail field has the typed value (keyboard)");
        Check(doc.GetPage(1).Annotations.Any(a => a.FieldName == "accept" && a.FieldValue == "Yes"), "the check box is ticked (click)");
        Check(viewer.Sidebar.Outline.Items.Count > 0, $"outline panel: {viewer.Sidebar.Outline.Items.Count} bookmarks");
        await Shot(folder, "4-form-outline.png");

        // 4. Two pages side by side; the attachments panel.
        view.Layout = PdfPageLayout.TwoPageContinuous;
        view.ZoomMode = PdfZoomMode.FitPage;
        view.GoToPage(1);
        viewer.SidebarPanel = PdfSidebarPanel.Attachments;
        await Settle(400);
        Check(view.GetPageBounds(2).X > view.GetPageBounds(1).Right && view.GetPageBounds(2).Y < view.GetPageBounds(1).Bottom, "two pages side by side");
        Check(viewer.Sidebar.AttachmentList.Items.Count > 0, $"attachments panel: {viewer.Sidebar.AttachmentList.Items.Count} attachments");
        await Shot(folder, "5-two-pages-attachments.png");

        // 5. Redact mode: two areas marked; then applied and saved.
        view.Layout = PdfPageLayout.Continuous;
        view.ZoomMode = PdfZoomMode.FitWidth;
        viewer.SidebarPanel = PdfSidebarPanel.Thumbnails;
        view.GoToPage(0);
        view.Mode = PdfViewerMode.Redact;
        var secret = page0.Find("4111-2222-3333-4444")[0];
        foreach (PdfRect b in page0.GetTextRects(secret.Start, secret.Count))
            view.AddRedaction(0, b.Inflate(1));
        var title = page0.Find("PDF Viewer sample")[0];
        view.AddRedaction(0, page0.GetTextRects(title.Start, title.Count)[0].Inflate(2));
        view.EnsureVisible(0, page0.GetTextRects(secret.Start, secret.Count)[0]);
        await Settle(400);
        Check(viewer.ToolRow.IsVisible && view.PendingRedactions.Count >= 2, "Redact mode: its tool row, areas marked");
        await Shot(folder, "6-redact.png");
        view.ClearPendingRedactions();
        foreach (PdfRect b in page0.GetTextRects(secret.Start, secret.Count))
            view.AddRedaction(0, b.Inflate(1));
        view.ApplyRedactions();
        Check(!page0.GetText().Contains("4111"), "the redacted number is gone from the text");
        var saved = new MemoryStream();
        doc.Save(saved);
        using (PdfDocument again = PdfDocument.Load(saved.ToArray()))
        {
            Check(!again.GetPage(0).GetText().Contains("4111"), "saved: redaction kept");
            Check(again.GetPage(0).Annotations.Any(a => a.Subject == "Stamp"), "saved: stamp kept");
            Check(again.GetPage(1).Annotations.Any(a => a.FieldName == "email" && a.FieldValue == "jane@example.com"), "saved: form value kept");
        }
        view.Mode = PdfViewerMode.View;

        // 6. Ctrl+F, a search typed, Enter; a click on a result.
        view.GoToPage(0);
        viewer.PageView.FocusPages();
        await Settle();
        await Key(root, "f", MgKeyModifiers.Control);
        await Settle(300);
        await Type(root, "landscape");
        await Key(root, "Enter");
        await Settle(600);
        Check(viewer.ShowSearch, "Ctrl+F opens the search panel");
        Check(view.SearchResults.Count >= 1 && view.CurrentPageIndex == 2, $"the typed search finds \"landscape\" on page 3 ({view.SearchResults.Count} results, page {view.CurrentPageIndex + 1})");
        await Shot(folder, "7-keyboard-search.png");
        await Key(root, "Escape");
        await Settle();
        Check(!viewer.ShowSearch, "Escape closes the search panel");

        // 7. The bar: a click on the menu button shows the menu; the page layout submenu.
        viewer.Search("");
        view.GoToPage(0);
        await Settle();
        await Click(root, Center(viewer.Bar, "Menu"));
        await Settle(300);
        Check(viewer.Bar.LastMenu != null, "a click on the menu button shows the menu");
        await Shot(folder, "8-menu.png");
        await Key(root, "Escape");
        viewer.Bar.LastMenu?.Close();

        // 8. Annotate mode with a click on its tab; the color menu.
        await Click(root, Center(viewer.Bar, "Tab.Annotate"));
        await Settle(300);
        Check(view.Mode == PdfViewerMode.Annotate && viewer.ToolRow.IsVisible, "a click on the Annotate tab shows its tool row");
        await Click(root, Center(viewer.ToolRow, "Tool.Highlight"));
        Check(view.Tool == PdfTool.Highlight, "a click on Highlight selects the tool");
        await Click(root, Center(viewer.ToolRow, "Color"));
        await Settle(300);
        Check(viewer.ToolRow.LastMenu != null, "the color swatch shows the colors");
        await Shot(folder, "9-annotate-colors.png");
        viewer.ToolRow.LastMenu?.Close();
        view.Mode = PdfViewerMode.View;

        // 9. A dialog: the document properties.
        _ = viewer.ShowDocumentPropertiesAsync();
        await Settle(400);
        await Shot(folder, "10-properties.png");
        await Key(root, "Escape");
        await Settle();

        // 10. The dark theme.
        viewer.Theme.CopyFrom(PdfViewerTheme.Dark);
        viewer.SidebarPanel = PdfSidebarPanel.Comments;
        await Settle(400);
        await Shot(folder, "11-dark.png");
        viewer.Theme.CopyFrom(PdfViewerTheme.Light);
        viewer.SidebarPanel = PdfSidebarPanel.Thumbnails;

        // 11. The phone layout: the mode selector and the ⋯ menu; the sidebar over the pages.
        Window window = page.Window!;
        double width = window.Width, height = window.Height;
        window.Width = 390;
        window.Height = 780;
        await Settle(700);
        Check(viewer.IsPhoneLayout, "a narrow window gives the phone layout");
        Check(viewer.Bar.Find("Modes") != null && viewer.Bar.Find("More") != null, "phone layout: the mode selector and the More button");
        await Shot(folder, "12-phone.png");
        viewer.ShowSidebar = true;
        await Settle(400);
        await Shot(folder, "13-phone-sidebar.png");
        viewer.ShowSidebar = false;
        window.Width = width;
        window.Height = height;
        await Settle(400);
    }

    private static Editor? FindEditor(Element element)
    {
        if (element is Editor { AutomationId: "PdfInlineEditor" } editor)
            return editor;
        if (element is IVisualTreeElement tree)
        {
            foreach (IVisualTreeElement child in tree.GetVisualChildren())
            {
                if (child is Element e && FindEditor(e) is { } found)
                    return found;
            }
        }
        return null;
    }
}
