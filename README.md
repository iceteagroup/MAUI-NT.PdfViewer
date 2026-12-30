<p align="center">
<a href="https://maui-nt.org"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/banner/banner-dark.svg"><img src="docs/images/banner/banner-light.svg" alt="MAUI-NT.PdfViewer: PDF in your MAUI app. View, sign, redact. Built on PDFium." width="100%"></picture></a>
</p>

# MAUI-NT.PdfViewer

A PDF viewer control for [MAUI-NT](https://github.com/iceteagroup/MAUI-NT) (.NET MAUI on every platform, every control
drawn), built on [PDFium](https://pdfium.googlesource.com/pdfium/) through the bblanchon.PDFium packages. It is the same
viewer as [WPF-NT.PdfViewer](https://github.com/iceteagroup/WPF-NT.PdfViewer) and
[WinForms-NT.PdfViewer](https://github.com/iceteagroup/WinForms-NT.PdfViewer): all three share the engine,
PdfViewer.Core, from [PdfViewer-NT.Core](https://github.com/iceteagroup/PdfViewer-NT.Core) (the core/ submodule), and the
same toolbar options, theme, icons and texts.

![The viewer with the comments panel](docs/images/package-hero.png)

## Features

- **One bar, three zones**: on the left the menu, the sidebar, a fit button (fit width / fit page) with a zoom slider
  (10%–800%, snaps to 100% and to the fits, double click for 100%), hand and select; in the center the modes as tabs
  (View, Annotate, Fill & Sign, Redact, and the application's own); on the right search and comments.
- **Modes**: only the active mode shows its tool row. Annotate: highlight, underline, strikeout, drawing, typed text
  (inline editor), sticky notes, color (with a color picker), thickness or font size, undo, redo, delete. Fill & Sign:
  form field highlighting, signatures (drawn on a pad or typed), stamps (APPROVED, DRAFT, CONFIDENTIAL... or custom),
  text. Redact: mark areas or text, then apply (the content is removed, not covered).
- **Menu**: open, save, save as, print; page layout (single page, continuous, two pages, two pages continuous, cover
  page); rotate; flatten annotations; document properties.
- **Sidebar**: page thumbnails, the outline, attachments (document attachments and file attachment annotations: open,
  save as, add, remove).
- **Panels** (right): search (match case, whole words, every result with its page and the words around it; Ctrl+F,
  F3, Shift+F3, Esc) and comments (by page, replies indented; select, edit, delete).
- **Page navigator**: floating over the pages (previous, page number or label, next).
- **Pages**: rendered in tiles on a background thread at the screen's resolution, sharp at any zoom; text selection
  and copy; links inside the document and to web sites; tooltips with the text of comments.
- **Forms**: text fields, multi-line fields, check boxes, radio buttons, combo boxes and list boxes are filled in
  place, with copy, cut, paste and undo; a hidden entry takes the keyboard while a field is focused, so input methods
  and on-screen keyboards type into it.
- **Configurable**: modes, tools, every part of the viewer, text or icon tabs, the application's own buttons and modes
  (bindable properties and XAML collections, or `Toolbar` in code).
- **Themable**: light and dark (after the application's theme, followed when it changes), every color replaceable, in
  code or with resources; every icon and every text replaceable.
- **Phones** (narrower than 600): the modes become a drop-down, rare items go into a ⋯ menu, the sidebar and the panels
  slide over the pages.
- **Touch**: one finger uses the tool, two fingers pan and pinch-zoom; lists and bars scroll with a finger.
- **Drawn**: the bar, the tool rows, the lists, the menus and the dialogs are drawn with Microsoft.Maui.Graphics and MAUI
  NT's overlay layer, so the viewer looks the same everywhere and needs no platform control.

<p><img src="docs/images/search.png" width="420" alt="Search"> <img src="docs/images/redact.png" width="420" alt="Redact mode"></p>
<p><img src="docs/images/package-desktop.png" width="860" alt="Dark theme, and the phone layout"></p>

## Using it

```xml
<ContentPage xmlns:pdf="clr-namespace:MauiNt.PdfViewer;assembly=MauiNt.PdfViewer" ...>
  <pdf:PdfViewer x:Name="Viewer" />
</ContentPage>
```

```csharp
await Viewer.OpenAsync("document.pdf");     // asks for the password of encrypted files
```

The API follows the WPF viewer's, made asynchronous where MAUI's dialogs are:

| Member | |
|---|---|
| OpenAsync(path), OpenAsync(stream), OpenAsync(FileResult), ShowOpenDialogAsync(), SetDocument(document), CloseAsync() | Opens a document (the file is read into memory); CloseAsync asks to save changes |
| SaveAsync(), SaveAsAsync(), SaveTo(path), SaveTo(stream) | Saves form values, annotations and edits (Save as: the platform's save dialog) |
| PrintAsync(), PrintRequested | MAUI has no printing API: PrintRequested lets the application print; otherwise the document goes to the system's PDF application |
| Modes, Features, TabStyle | Bindable properties: the tabs, the parts shown, text or icon tabs |
| ShowToolbar, ShowSidebar, AllowEditing, SidebarWidth | Bindable properties: the bar, the sidebar, editing (false: a pure viewer) |
| ToolbarItems, CustomModes | The application's buttons and modes, from XAML (bindings see the viewer's binding context) |
| Toolbar, Theme, Icons, Strings | The options, colors, icons and texts, from code (shared with the WPF and WinForms viewers) |
| Search(text, matchCase, wholeWord), ShowSearch, SidebarPanel | Search; the panel shown |
| EditAnnotationAsync, ApplyRedactionsAsync, FlattenAsync, ShowDocumentPropertiesAsync, OpenLinkAsync | The viewer's commands |
| LinkClicked, DocumentChanged, DocumentTitleChanged, DocumentTitle | Events and the window title |
| Controller | The PdfViewController: zoom, layout, rotation, mode, tool, search, selection, navigation, undo, redaction... |
| Document, PageView | The PdfDocument (pages, text, outline, attachments, annotations, form, Save) and the pages view |

### Configuring the toolbar

```xml
<pdf:PdfViewer Modes="Annotate, FillAndSign" Features="All" TabStyle="Icons">
  <pdf:PdfViewer.ToolbarItems>
    <pdf:PdfToolbarButton Zone="Right" ToolTip="Share" Command="{Binding ShareCommand}"
                          IconPath="M4 12v7a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-7M16 6l-4-4-4 4M12 2v13" />
    <pdf:PdfToolbarButton Zone="Menu" ToolTip="Send by e-mail" Clicked="OnSend" />
  </pdf:PdfViewer.ToolbarItems>
  <pdf:PdfViewer.CustomModes>
    <pdf:PdfMode Id="review" Header="Review" IconPath="M9 11l3 3 8-8">
      <pdf:PdfToolItem Tool="Highlight" />
      <pdf:PdfToolItem Tool="Note" />
      <pdf:PdfToolbarButton ToolTip="Approve" IconPath="M5 12l5 5 9-10" Command="{Binding ApproveCommand}" />
    </pdf:PdfMode>
  </pdf:PdfViewer.CustomModes>
</pdf:PdfViewer>
```

In code, through Toolbar (the same PdfToolbarOptions as the other viewers'):

```csharp
Viewer.Toolbar.Modes = PdfModes.Annotate | PdfModes.Redact;            // PdfModes.None: no tabs
Viewer.Toolbar.AnnotateTools = PdfAnnotateTools.All & ~PdfAnnotateTools.Draw;
Viewer.Toolbar.Features = PdfFeatures.All & ~(PdfFeatures.Print | PdfFeatures.Attachments);
Viewer.Toolbar.Items.Add(new PdfToolbarItem
{
    Text = "Share", Zone = PdfToolbarZone.Right, Icon = PdfIconData.FromSvgPath("M4 12v7..."),
    Click = controller => Share(controller.Document),
});
Viewer.Toolbar.AddMode("review", "Review", PdfIconData.FromSvgPath("M9 11l3 3 8-8"),
    PdfToolbarItem.ForTool(PdfTool.Highlight), PdfToolbarItem.ForTool(PdfTool.Note));
```

### Colors, icons and texts

The colors start light or dark after the application's theme (`Application.RequestedTheme`) and follow it while the
application has not changed them. Change any in code, or put colors with the keys of `PdfViewerColors`
(`PdfViewer.Accent`, `PdfViewer.Background`, `PdfViewer.Canvas`...) in the page's or the application's resources.

```csharp
Viewer.Theme.CopyFrom(PdfViewerTheme.Dark);
Viewer.Theme.Accent = PdfColor.FromRgb(0xF5, 0x9E, 0x0B);
Viewer.Icons[PdfIcon.Search] = PdfIconData.FromSvgPath("M10 4a6 6 0 1 0 0 12 6 6 0 0 0 0-12zM20 20l-5.6-5.6");
Viewer.Strings["Mode.Annotate"] = "Kommentieren";                     // or Strings.Load(translation)
```

```xml
<Application.Resources>
  <Color x:Key="PdfViewer.Accent">#0F766E</Color>
  <Color x:Key="PdfViewer.AccentSoft">#CCFBF1</Color>
</Application.Resources>
```

The engine can be used without the control (PdfEngine namespace): PdfDocument.Load, PdfRenderer.Render,
PdfPage.GetText, PdfPage.AddMarkup, PdfPage.Redact, PdfDocument.Save...

## Building

The library references the IceTeaGroup.MAUI-NT package from nuget.org (`MauiNtVersion`, default the newest; NuGet.config
has nuget.org only).

The packages are published under the IceTeaGroup.* prefix on nuget.org: this control is IceTeaGroup.MAUI-NT.PdfViewer
(formerly MauiNt.PdfViewer) and depends on IceTeaGroup.MAUI-NT (formerly MAUI-NT).

```bash
git clone --recursive https://github.com/iceteagroup/MAUI-NT.PdfViewer
cd MAUI-NT.PdfViewer
dotnet test core/tests/PdfViewer.Tests        # the engine and the view controller (34 tests)
tools/snapshot.sh                             # the demo, headless: drives the viewer, checks, writes PNGs
dotnet run --project samples/PdfViewerDemo [file.pdf]
dotnet pack src/MauiNt.PdfViewer -c Release   # the package IceTeaGroup.MAUI-NT.PdfViewer (MauiNt.PdfViewer.nuspec)
```

A release needs passing tests: run `tools/test-release.sh` on Linux with everything committed and merge the record it writes
(`tools/release-tests.txt`) with the pull request. The Publish workflow looks for the record of exactly this source and runs no
tests itself, so any later change needs a new run. A manual run can go without in an emergency ("Publish without
tests"); a tag can not. `--no-record` only runs the tests; `tools/release-tests.sh` lists them.

The engine is the core/ submodule: clone with --recursive, or run git submodule update --init in an existing checkout.
To move to the latest engine: git submodule update --remote core, then commit core.

PDFium comes from bblanchon.PDFium.Win32, .Linux and .macOS for desktop applications, bblanchon.PDFium.Android and
bblanchon.PDFium.iOS for mobile ones. The package carries the control and PdfViewer.Core.dll for each .NET version it targets, and
has a dependency group per platform, so that each application gets the PDFium build of its platform; in iOS
applications its build files embed the PDFium framework.

MAUI-NT.PdfViewer.slnx holds the library, the engine and its tests, and the demo.

## Layout

| Path | |
|---|---|
| core | The engine, the [PdfViewer-NT.Core](https://github.com/iceteagroup/PdfViewer-NT.Core) submodule (shared with the WPF and WinForms viewers) |
| src/MauiNt.PdfViewer | The control: PdfViewer (its chrome in PdfViewer.Chrome.cs), PdfPageView, the sidebar, the search and comments panels, the page navigator, the dialogs |
| src/MauiNt.PdfViewer/Chrome | The drawn chrome: bars and their items, the zoom slider, lists, the text field, the painter |
| samples/PdfViewerDemo | A window with the viewer; PDFVIEWER_SNAPSHOTS=&lt;folder&gt; with MAUINT_PLATFORM=headless runs the checks |
| src/MauiNt.PdfViewer/MauiNt.PdfViewer.nuspec | The package: the control, PdfViewer.Core.dll, IceTeaGroup.MAUI-NT and a PDFium dependency group per platform |

## Status

Verified on Linux with MAUI NT's headless platform (tools/snapshot.sh, 37 checks): every mode and its tool row, every
sidebar panel, search (typed with Ctrl+F), the comments panel, the menu, the color menu, the document properties
dialog, form filling with real keys, the editing tools with real clicks and drags, the inline text editor, redaction,
saving, the dark theme and the phone layout. Not yet run on a desktop display, Android or iOS; touch, pinch, the
on-screen keyboard proxy, the file dialogs and printing (the hand-off to the system's PDF application) are written but
untested. Digital (certificate) signatures are planned, not done.

## Code of conduct

This project follows the [Contributor Covenant](CODE_OF_CONDUCT.md).

## The NT family

| Project | What it is | Website | Source |
|---|---|---|---|
| SystemDrawing-NT | System.Drawing, fully managed: the drawing engine under the other three | [systemdrawing-nt.org](https://systemdrawing-nt.org) | [iceteagroup/System.Drawing.Managed](https://github.com/iceteagroup/System.Drawing.Managed) |
| WinForms-NT | Windows Forms on every platform | [winforms-nt.org](https://winforms-nt.org) | [iceteagroup/WinForms-NT](https://github.com/iceteagroup/WinForms-NT) |
| WPF-NT | WPF on every platform | [wpf-nt.org](https://wpf-nt.org) | [iceteagroup/WPF-NT](https://github.com/iceteagroup/WPF-NT) |
| MAUI-NT | .NET MAUI on every platform, every control drawn | [maui-nt.org](https://maui-nt.org) | [iceteagroup/MAUI-NT](https://github.com/iceteagroup/MAUI-NT) |

Tools for each framework:

| | WinForms-NT | WPF-NT | MAUI-NT |
|---|---|---|---|
| Visual designer | [WinForms-NT-Designer](https://github.com/iceteagroup/WinForms-NT-Designer) | [WPF-NT-Designer](https://github.com/iceteagroup/WPF-NT-Designer) | [MAUI-NT-Designer](https://github.com/iceteagroup/MAUI-NT-Designer) |
| PDF viewer | [WinForms-NT.PdfViewer](https://github.com/iceteagroup/WinForms-NT.PdfViewer) | [WPF-NT.PdfViewer](https://github.com/iceteagroup/WPF-NT.PdfViewer) | **MAUI-NT.PdfViewer** (this repository) |

Benchmarks of the drawing engine: [SDM-Benchmarks](https://github.com/iceteagroup/SDM-Benchmarks).

## Authors

Created by **Gianluca Pivato** ([Ice Tea Group](https://iceteagroup.com)), developed together with **Claude**
(Anthropic's AI model). See [AUTHORS.md](AUTHORS.md).

## License

MIT, Copyright (c) Ice Tea Group LLC: see [LICENSE.txt](LICENSE.txt). PDFium (BSD-3-Clause and Apache-2.0) and the
bblanchon.PDFium packages (Apache-2.0): see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
