[![MAUI-NT.PdfViewer: PDF in your MAUI app. View, sign, redact. Built on PDFium.](https://raw.githubusercontent.com/iceteagroup/MAUI-NT.PdfViewer/main/docs/images/banner/banner-dark.svg)](https://maui-nt.org)

# MauiNt.PdfViewer

**A modern PDF viewer and editor control for [MAUI-NT](https://github.com/iceteagroup/MAUI-NT): one MAUI control,
drawn the same on every platform of MAUI NT, built on Google's PDFium.**

![The PDF viewer with the comments panel](../../docs/images/package-hero.png)

Everything is in the package, including the PDFium native library for each platform: nothing is downloaded at run time.

## Features

| | |
|---|---|
| **View** | Sharp tile rendering at any zoom, continuous and two-page layouts, rotation, zoom slider and fit, back and forward |
| **Navigate** | Page thumbnails, outline (bookmarks), attachments, links, page numbers and labels, a floating page navigator |
| **Search** | Find with match case and whole words; the results listed with their context |
| **Comments** | The annotations of the document in a panel: notes, replies, authors and dates; edit and delete |
| **Fill & Sign** | PDF forms (text, check boxes, radio buttons, combo and list boxes) and drawn or typed signatures |
| **Annotate** | Highlight, underline, strikeout, freehand drawing, typed text, sticky notes and stamps, with undo and redo |
| **Redact** | Mark text or areas, then remove the content for good: text, images and annotations under the marks |
| **Save & print** | Save or save as (the platform's file dialogs), flatten; print hands the document to the system's PDF app, or to your `PrintRequested` handler |
| **Touch** | A phone layout under 600 pixels, touch scrolling, pinch zoom, the on-screen keyboard in form fields |
| **Your look** | Tabs, tools and features as bindable properties, your own buttons and modes in XAML, theme colors, vector icons and texts |

## Get started

```shell
dotnet add package IceTeaGroup.MAUI-NT.PdfViewer --prerelease
```

```xml
<ContentPage xmlns:pdf="clr-namespace:MauiNt.PdfViewer;assembly=MauiNt.PdfViewer" ...>
  <pdf:PdfViewer x:Name="Viewer" />
</ContentPage>
```

```csharp
await Viewer.OpenAsync("document.pdf");     // asks for the password of encrypted files
```

## Make it yours

```xml
<pdf:PdfViewer Modes="Annotate, FillAndSign" TabStyle="Icons">
  <pdf:PdfViewer.ToolbarItems>
    <pdf:PdfToolbarButton Zone="Right" ToolTip="Share" Command="{Binding ShareCommand}"
                          IconPath="M4 12v7a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-7M16 6l-4-4-4 4M12 2v13" />
  </pdf:PdfViewer.ToolbarItems>
  <pdf:PdfViewer.CustomModes>
    <pdf:PdfMode Id="review" Header="Review" IconPath="M9 11l3 3 8-8">
      <pdf:PdfToolItem Tool="Highlight" />
      <pdf:PdfToolItem Tool="Note" />
    </pdf:PdfMode>
  </pdf:PdfViewer.CustomModes>
</pdf:PdfViewer>
```

```csharp
Viewer.Theme.CopyFrom(PdfViewerTheme.Dark);                    // a preset (the default follows the app's theme)...
Viewer.Theme.Accent = PdfColor.FromRgb(0xF5, 0x9E, 0x0B);      // ...and your accent
Viewer.Icons[PdfIcon.Search] = PdfIconData.FromSvgPath("M10 4a6 6 0 1 0 0 12 6 6 0 0 0 0-12zM20 20l-5.6-5.6");
Viewer.Strings["Mode.Annotate"] = "Kommentieren";             // or Strings.Load(translation)
```

Colors also come from resources: a `Color` with a key of `PdfViewerColors` (`PdfViewer.Accent`, `PdfViewer.Canvas`...)
in the page's or the application's resources overrides the theme's.

![Dark theme, and the phone layout](../../docs/images/package-desktop.png)

## Learn more

- [Documentation and samples](../../README.md): configuration, the API, the engine, the demo
- [MAUI-NT](https://github.com/iceteagroup/MAUI-NT): MAUI on every platform, drawn
- The same viewer for WPF-NT and WinForms-NT: [WpfNt.PdfViewer](https://github.com/iceteagroup/WPF-NT.PdfViewer),
  [WinFormsNT.PdfViewer](https://github.com/iceteagroup/WinForms-NT.PdfViewer)
- The engine underneath comes with the package (`PdfViewer.Core.dll`, the `PdfEngine` namespace) and works without the
  control too: load, render, extract text, fill forms, annotate, redact and save. Its source:
  [PdfViewer-NT.Core](https://github.com/iceteagroup/PdfViewer-NT.Core)
