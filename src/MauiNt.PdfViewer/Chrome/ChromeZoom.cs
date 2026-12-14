// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Globalization;
using Microsoft.Maui;
using Microsoft.Maui.Graphics;
using PdfEngine;

namespace MauiNt.PdfViewer;

/// <summary>
/// The zoom control: a fit button (fit width and fit page in turn; its icon shows the active fit, in the accent color
/// while fitting) and a slider (10% to 800% on a log scale, snapping to 100% and the fits; a double click gives 100%;
/// the percentage shows while dragging). No text to translate.
/// </summary>
internal sealed class ChromeZoom : ChromeItem
{
    public const double Min = 0.1, Max = 8;
    private const float FitSize = 32, SliderWidth = 112, Gap = 6;
    private bool _dragging, _overFit;

    public ChromeZoom(PdfViewController controller) => Controller = controller;

    public PdfViewController Controller { get; }

    /// <summary>Shows the slider (narrow screens show the fit button alone).</summary>
    public bool ShowSlider { get; set; } = true;

    public override bool CapturesDrag => true;

    public override float MeasureWidth(ChromeBar bar) => FitSize + (ShowSlider ? Gap + SliderWidth + 4 : 0);

    private RectF FitBounds => new(Bounds.X, Bounds.Y, FitSize, Bounds.Height);

    private RectF TrackBounds => new(Bounds.X + FitSize + Gap + 8, Bounds.Y + Bounds.Height / 2 - 2, SliderWidth - 16, 4);

    public static double ToValue(double zoom) => Math.Clamp(Math.Log(zoom / Min) / Math.Log(Max / Min), 0, 1);

    public static double ToZoom(double value) => Min * Math.Pow(Max / Min, Math.Clamp(value, 0, 1));

    private bool IsFitting => Controller.ZoomMode is PdfZoomMode.FitWidth or PdfZoomMode.FitPage;

    /// <summary>The fit button's next mode: fit width, fit page, fit width…; not fitting: fit width.</summary>
    public static PdfZoomMode NextFit(PdfZoomMode mode) => mode == PdfZoomMode.FitWidth ? PdfZoomMode.FitPage : PdfZoomMode.FitWidth;

    public string FitToolTip => Controller.Strings[NextFit(Controller.ZoomMode) == PdfZoomMode.FitPage ? "Zoom.FitPage" : "Zoom.FitWidth"];

    public override void Paint(ICanvas canvas, ChromeBar bar, bool hover, bool pressed)
    {
        PdfViewerTheme t = bar.Theme;
        bool enabled = Enabled && Controller.PageCount > 0;
        // Fit button.
        RectF fit = FitBounds;
        fit = new RectF(fit.X, Bounds.Y + (Bounds.Height - 32) / 2, fit.Width, 32);
        PaintButtonBack(canvas, bar, fit, hover && _overFit && enabled, pressed && _overFit, IsFitting && enabled);
        PdfIcon icon = Controller.ZoomMode == PdfZoomMode.FitPage ? PdfIcon.FitPage : PdfIcon.FitWidth;
        const float s = 20;
        Color iconColor = !enabled ? ChromePainter.A(C(t.Muted), 110) : IsFitting ? C(t.Accent) : C(t.Foreground);
        ChromePainter.DrawIcon(canvas, Controller.Icons[icon], new RectF(fit.X + (fit.Width - s) / 2, fit.Y + (fit.Height - s) / 2, s, s), iconColor);
        if (!ShowSlider)
            return;

        // Slider: the track, the filled part, the 100% mark, the thumb.
        RectF track = TrackBounds;
        ChromePainter.FillRounded(canvas, C(t.Line), track, track.Height / 2f);
        double value = enabled ? ToValue(Controller.Zoom) : ToValue(1);
        float thumbX = track.X + (float)Math.Round(value * track.Width);
        if (enabled)
            ChromePainter.FillRounded(canvas, C(t.Accent), new RectF(track.X, track.Y, Math.Max(track.Height, thumbX - track.X), track.Height), track.Height / 2f);
        float hx = track.X + (float)(ToValue(1) * track.Width);
        canvas.FillColor = ChromePainter.A(C(t.Muted), 160);
        canvas.FillEllipse(hx - 1.25f, track.Bottom + 4, 2.5f, 2.5f);
        float r = _dragging || (hover && !_overFit) ? 8 : 7;
        var thumb = new RectF(thumbX - r, track.Y + track.Height / 2f - r, 2 * r, 2 * r);
        ChromePainter.DrawShadow(canvas, thumb, r, Color.FromRgba(0, 0, 0, t.IsDark ? 90 : 40), 3);
        ChromePainter.FillRounded(canvas, enabled ? C(t.Background) : C(t.Hover), thumb, r);
        ChromePainter.StrokeRounded(canvas, enabled ? C(t.Accent) : C(t.Line), new RectF(thumb.X + 1, thumb.Y + 1, thumb.Width - 2, thumb.Height - 2), r - 1, 2);
        if (_dragging)
        {
            // The percentage over the thumb.
            string text = string.Format(CultureInfo.CurrentCulture, "{0:0}%", Controller.Zoom * 100);
            ChromePainter.DrawText(canvas, text, new RectF(thumbX - 30, thumb.Y - 15, 60, 13), ChromePainter.HeaderTextSize, C(t.Foreground), true, HorizontalAlignment.Center);
        }
    }

    private void UpdateToolTip(PointF p)
    {
        _overFit = FitBounds.Contains(p);
        ToolTip = _overFit ? FitToolTip : Controller.Strings["Zoom"] + string.Format(CultureInfo.CurrentCulture, " ({0:0}%)", Controller.Zoom * 100);
    }

    public override void OnPointerDown(ChromeBar bar, PointF p, int clicks)
    {
        UpdateToolTip(p);
        if (_overFit || !ShowSlider || Controller.PageCount == 0)
            return;
        if (clicks >= 2)
        {
            Controller.SetZoom(1, null);
            _dragging = false;
            return;
        }
        _dragging = true;
        Drag(bar, p);
    }

    public override void OnPointerMove(ChromeBar bar, PointF p)
    {
        if (_dragging)
        {
            Drag(bar, p);
            return;
        }
        bool over = _overFit;
        UpdateToolTip(p);
        if (over != _overFit)
            bar.Invalidate();
    }

    public override void OnPointerUp(ChromeBar bar, PointF p)
    {
        if (_dragging)
        {
            _dragging = false;
            bar.Invalidate();
        }
    }

    public override void OnClick(ChromeBar bar, PointF p)
    {
        if (!FitBounds.Contains(p) || Controller.PageCount == 0)
            return;
        Controller.ZoomMode = NextFit(Controller.ZoomMode);
        UpdateToolTip(p);
    }

    /// <summary>The zoom for a slider position: snapped to 100%, fit width or fit page when near.</summary>
    internal (double Zoom, PdfZoomMode Mode) Snap(double value)
    {
        double zoom = ToZoom(value);
        foreach ((double z, PdfZoomMode mode) in new[] { (1.0, PdfZoomMode.Custom), (Controller.GetFitZoom(PdfZoomMode.FitWidth), PdfZoomMode.FitWidth), (Controller.GetFitZoom(PdfZoomMode.FitPage), PdfZoomMode.FitPage) })
        {
            if (Math.Abs(ToValue(z) - value) < 0.025)
                return (z, mode);
        }
        return (zoom, PdfZoomMode.Custom);
    }

    private void Drag(ChromeBar bar, PointF p)
    {
        RectF track = TrackBounds;
        double value = (p.X - track.X) / Math.Max(1, track.Width);
        (double zoom, PdfZoomMode mode) = Snap(value);
        if (mode != PdfZoomMode.Custom)
            Controller.ZoomMode = mode;
        else
            Controller.SetZoom(zoom, null);
        bar.Invalidate();
    }
}
