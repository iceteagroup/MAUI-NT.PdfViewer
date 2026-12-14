// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using MauiNt.Modern;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform.MauiGraphics;
using PdfEngine;
using MauiFont = Microsoft.Maui.Graphics.Font;

namespace MauiNt.PdfViewer;

/// <summary>
/// Draws the viewer's chrome with Microsoft.Maui.Graphics: icons from <see cref="PdfIconData"/> (SVG path data on a
/// 24-unit grid), rounded shapes, soft shadows, text in the theme's font, the theme's colors.
/// </summary>
internal static class ChromePainter
{
    // Text sizes of the chrome (device-independent units).
    public const float TextSize = 13f;
    public const float TabTextSize = 13.5f;
    public const float SmallTextSize = 11.5f;
    public const float HeaderTextSize = 11f;

    private static readonly MgGraphicsCanvas s_measure = new();
    private static readonly Dictionary<(PdfIconLayer Layer, float X, float Y, float Size), PathF> s_paths = new();

    public static Color C(PdfColor c) => Color.FromRgba(c.R, c.G, c.B, c.A);

    public static PdfColor ToPdfColor(Color c)
    {
        c.ToRgba(out byte r, out byte g, out byte b, out byte a);
        return PdfColor.FromArgb(a, r, g, b);
    }

    /// <summary>A color with another alpha (0 to 255).</summary>
    public static Color A(Color c, int alpha) => c.WithAlpha(alpha / 255f);

    /// <summary>Mixes two colors (amount of b: 0 to 1).</summary>
    public static Color Mix(Color a, Color b, double amount)
    {
        float t = (float)Math.Clamp(amount, 0, 1);
        return new Color(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t, a.Alpha + (b.Alpha - a.Alpha) * t);
    }

    // ---- icons ----

    /// <summary>The path of an icon layer, scaled from the 24-unit grid into a square.</summary>
    public static PathF ToPath(PdfIconLayer layer, RectF bounds)
    {
        var key = (layer, bounds.X, bounds.Y, bounds.Width);
        if (s_paths.TryGetValue(key, out PathF? cached))
            return cached;
        float s = bounds.Width / (float)PdfIconData.GridSize;
        PointF P(double x, double y) => new(bounds.X + (float)x * s, bounds.Y + (float)y * s);
        var path = new PathF();
        PointF current = default;
        bool open = false;
        foreach (PdfIconSegment seg in layer.Segments)
        {
            switch (seg.Kind)
            {
                case PdfIconSegmentKind.Move:
                    current = P(seg.X3, seg.Y3);
                    path.MoveTo(current);
                    open = false;
                    break;
                case PdfIconSegmentKind.Line:
                {
                    PointF to = P(seg.X3, seg.Y3);
                    // A zero-length line is a dot (".01" segments): a tiny line, so the round cap shows.
                    if (Math.Abs(to.X - current.X) < 0.01f && Math.Abs(to.Y - current.Y) < 0.01f)
                        to = new PointF(to.X + 0.01f * s, to.Y);
                    path.LineTo(to);
                    current = to;
                    open = true;
                    break;
                }
                case PdfIconSegmentKind.Cubic:
                {
                    PointF to = P(seg.X3, seg.Y3);
                    path.CurveTo(P(seg.X1, seg.Y1), P(seg.X2, seg.Y2), to);
                    current = to;
                    open = true;
                    break;
                }
                case PdfIconSegmentKind.Close:
                    if (open)
                        path.Close();
                    current = P(seg.X3, seg.Y3);
                    open = false;
                    break;
            }
        }
        if (s_paths.Count > 4096)
            s_paths.Clear();
        s_paths[key] = path;
        return path;
    }

    /// <summary>Draws an icon in a square (the color for the layers without their own).</summary>
    public static void DrawIcon(ICanvas canvas, PdfIconData icon, RectF bounds, Color color)
    {
        float scale = bounds.Width / (float)PdfIconData.GridSize;
        canvas.SaveState();
        canvas.Antialias = true;
        foreach (PdfIconLayer layer in icon.Layers)
        {
            Color c = layer.Color is PdfColor own && color.Alpha >= 0.99f ? C(own) : color;
            PathF path = ToPath(layer, bounds);
            if (layer.Paint == PdfIconPaint.Fill)
            {
                canvas.FillColor = c;
                canvas.FillPath(path, WindingMode.NonZero);
            }
            else
            {
                canvas.StrokeColor = c;
                canvas.StrokeSize = (float)layer.StrokeWidth * scale;
                canvas.StrokeLineCap = LineCap.Round;
                canvas.StrokeLineJoin = LineJoin.Round;
                canvas.DrawPath(path);
            }
        }
        canvas.RestoreState();
    }

    /// <summary>An icon as an image (menu items).</summary>
    public static RenderImage IconImage(PdfIconData icon, int size, Color color)
    {
        var recording = new MgCanvas(RenderRect.Create(size, size));
        var canvas = new MgGraphicsCanvas { Canvas = recording };
        DrawIcon(canvas, icon, new RectF(0, 0, size, size), color);
        canvas.Canvas = null;
        return RenderImage.FromPicture(recording.EndRecording(), size, size);
    }

    /// <summary>A color dot as an image (the color menu).</summary>
    public static RenderImage DotImage(Color color, int size)
    {
        var recording = new MgCanvas(RenderRect.Create(size, size));
        var canvas = new MgGraphicsCanvas { Canvas = recording };
        canvas.Antialias = true;
        canvas.FillColor = color;
        canvas.FillEllipse(1, 1, size - 2, size - 2);
        canvas.StrokeColor = Color.FromRgba(0, 0, 0, 50);
        canvas.StrokeSize = 1;
        canvas.DrawEllipse(1.5f, 1.5f, size - 3, size - 3);
        canvas.Canvas = null;
        return RenderImage.FromPicture(recording.EndRecording(), size, size);
    }

    // ---- shapes ----

    public static void FillRounded(ICanvas canvas, Color color, RectF r, float radius)
    {
        if (r.Width <= 0 || r.Height <= 0)
            return;
        canvas.FillColor = color;
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        if (radius <= 0.25f)
            canvas.FillRectangle(r);
        else
            canvas.FillRoundedRectangle(r, radius);
    }

    public static void StrokeRounded(ICanvas canvas, Color color, RectF r, float radius, float width = 1)
    {
        if (r.Width <= 0 || r.Height <= 0)
            return;
        canvas.StrokeColor = color;
        canvas.StrokeSize = width;
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        if (radius <= 0.25f)
            canvas.DrawRectangle(r);
        else
            canvas.DrawRoundedRectangle(r, radius);
    }

    /// <summary>A soft shadow under a floating card.</summary>
    public static void DrawShadow(ICanvas canvas, RectF r, float radius, Color shadow, int layers = 6)
    {
        for (int i = layers; i >= 1; i--)
        {
            var s = new RectF(r.X - i + 0.5f, r.Y - i + 2.5f, r.Width + 2 * i - 1, r.Height + 2 * i - 1);
            FillRounded(canvas, shadow.WithAlpha(Math.Max(0.004f, shadow.Alpha / (i * 3))), s, radius + i);
        }
    }

    public static void Line(ICanvas canvas, Color color, float x1, float y1, float x2, float y2, float width = 1)
    {
        canvas.StrokeColor = color;
        canvas.StrokeSize = width;
        canvas.DrawLine(x1, y1, x2, y2);
    }

    // ---- text ----

    public static IFont Font(bool bold = false) => new MauiFont(ModernTheme.FontFamily, bold ? MauiNt.Modern.FontWeights.SemiBold : MauiNt.Modern.FontWeights.Regular);

    /// <summary>The size of single-line text.</summary>
    public static SizeF Measure(string? text, float size, bool bold = false) =>
        string.IsNullOrEmpty(text) ? new SizeF(0, LineHeight(size)) : s_measure.GetStringSize(text, Font(bold), size);

    public static float MeasureWidth(string? text, float size, bool bold = false) => Measure(text, size, bold).Width;

    public static float LineHeight(float size) => (float)Math.Ceiling(size * 1.36f);

    /// <summary>Draws one line of text in a box, vertically centered, shortened with an ellipsis when too long.</summary>
    public static void DrawText(ICanvas canvas, string? text, RectF bounds, float size, Color color, bool bold = false,
        HorizontalAlignment align = HorizontalAlignment.Left)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 1)
            return;
        float width = MeasureWidth(text, size, bold);
        if (width > bounds.Width)
        {
            text = Ellipsize(text, size, bold, bounds.Width);
            width = MeasureWidth(text, size, bold);
        }
        canvas.Font = Font(bold);
        canvas.FontSize = size;
        canvas.FontColor = color;
        float h = LineHeight(size);
        float x = align switch
        {
            HorizontalAlignment.Center => bounds.X + (bounds.Width - width) / 2,
            HorizontalAlignment.Right => bounds.Right - width,
            _ => bounds.X,
        };
        canvas.DrawString(text, x, bounds.Y + (bounds.Height - h) / 2, width + 2, h, HorizontalAlignment.Left, VerticalAlignment.Center);
    }

    /// <summary>Shortens text with an ellipsis to fit a width.</summary>
    public static string Ellipsize(string text, float size, bool bold, float width)
    {
        if (MeasureWidth(text, size, bold) <= width)
            return text;
        int low = 0, high = text.Length;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (MeasureWidth(text[..mid] + "…", size, bold) <= width)
                low = mid;
            else
                high = mid - 1;
        }
        return low == 0 ? "…" : text[..low].TrimEnd() + "…";
    }

    /// <summary>Breaks text into lines that fit a width (at spaces and line breaks), at most some lines.</summary>
    public static List<string> Wrap(string? text, float size, float width, bool bold = false, int maxLines = int.MaxValue)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text))
            return lines;
        foreach (string paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
        {
            string line = string.Empty;
            foreach (string word in paragraph.Split(' '))
            {
                string candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && MeasureWidth(candidate, size, bold) > width)
                {
                    lines.Add(line);
                    line = word;
                }
                else
                {
                    line = candidate;
                }
            }
            lines.Add(line);
        }
        if (lines.Count > maxLines)
        {
            lines = lines.GetRange(0, maxLines);
            lines[^1] = Ellipsize(lines[^1] + "…", size, bold, width);
        }
        return lines;
    }

    /// <summary>Draws wrapped lines from the top of a box.</summary>
    public static void DrawLines(ICanvas canvas, IReadOnlyList<string> lines, float x, float y, float width, float size, Color color, bool bold = false)
    {
        float h = LineHeight(size);
        foreach (string line in lines)
        {
            DrawText(canvas, line, new RectF(x, y, width, h), size, color, bold);
            y += h;
        }
    }
}
