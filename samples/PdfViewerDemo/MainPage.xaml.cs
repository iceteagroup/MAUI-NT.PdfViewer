// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using MauiNt.PdfViewer;

namespace PdfViewerDemo;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            string? snapshots = Environment.GetEnvironmentVariable("PDFVIEWER_SNAPSHOTS");
            string[] args = Environment.GetCommandLineArgs();
            string? file = args.Skip(1).FirstOrDefault(a => a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(a));
            file ??= Path.Combine(AppContext.BaseDirectory, "sample.pdf");
            if (File.Exists(file))
                await Viewer.OpenAsync(file);
            if (!string.IsNullOrEmpty(snapshots))
                await Snapshots.RunAsync(this, snapshots);
        };
    }

    /// <summary>The viewer.</summary>
    public PdfViewer Viewer => PdfView;
}
