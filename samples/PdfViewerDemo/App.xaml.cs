// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

namespace PdfViewerDemo;

public partial class App : Application
{
    public App() => InitializeComponent();

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var page = new MainPage();
        var window = new Window(page) { Title = "PDF Viewer", Width = 1280, Height = 820 };
        page.Viewer.DocumentTitleChanged += (_, _) => window.Title = Title(page);
        page.Viewer.DocumentChanged += (_, _) => window.Title = Title(page);
        return window;
    }

    private static string Title(MainPage page) =>
        string.IsNullOrEmpty(page.Viewer.DocumentTitle) ? "PDF Viewer" : page.Viewer.DocumentTitle + " - PDF Viewer";
}
