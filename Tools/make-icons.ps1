# Draws the TapSync icon (matches Web/logo.svg) and writes AppIcon.ico plus the package tile images.
# Usage (Windows PowerShell 5.1, which has System.Drawing built in):
#   powershell -ExecutionPolicy Bypass -File Tools\make-icons.ps1 -Out <folder>
# then copy AppIcon.ico to TapSync\ and the PNGs to "TapSync (Package)\Images\".
param([Parameter(Mandatory)] [string] $Out)
New-Item -ItemType Directory -Force $Out | Out-Null

Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class TapSyncIcon
{
    // Geometry on a 64-unit grid (same numbers as logo.svg).
    const float Cx = 20f, Cy = 32f, SweepHalf = 48f;
    static readonly Color From = Color.FromArgb(0x4F, 0x46, 0xE5);
    static readonly Color To = Color.FromArgb(0x06, 0xB6, 0xD4);

    /// Full-colour icon: gradient rounded square + white waves. Drawn at 4x, then scaled down.
    public static Bitmap Icon(int size)
    {
        int s = size * 4;
        using (var big = new Bitmap(s, s, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(big))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float k = s / 64f;
                using (var path = RoundedRect(0, 0, s, s, 16 * k))
                using (var brush = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), From, To))
                    g.FillPath(brush, path);
                DrawWaves(g, k, Color.White, size <= 24);
            }
            return Downscale(big, size, size);
        }
    }

    /// White waves only, on transparent (lock screen badge).
    public static Bitmap Glyph(int size)
    {
        int s = size * 4;
        using (var big = new Bitmap(s, s, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(big))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // Centre the glyph: shift right so the waves sit in the middle.
                g.TranslateTransform(s * 0.06f, 0);
                DrawWaves(g, s / 64f, Color.White, true);
            }
            return Downscale(big, size, size);
        }
    }

    /// Icon of iconSize centred on a transparent canvas (tiles, splash screen).
    public static Bitmap Centered(int width, int height, int iconSize)
    {
        var canvas = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var icon = Icon(iconSize))
        using (var g = Graphics.FromImage(canvas))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(icon, (width - iconSize) / 2, (height - iconSize) / 2, iconSize, iconSize);
        }
        return canvas;
    }

    static void DrawWaves(Graphics g, float k, Color color, bool small)
    {
        // Small sizes: two thicker waves so they stay readable at 16-24 px.
        float[] radii = small ? new[] { 12f, 22f } : new[] { 11f, 19f, 27f };
        float stroke = (small ? 6.5f : 4.5f) * k;
        for (int i = 0; i < radii.Length; i++)
        {
            float r = radii[i] * k;
            int alpha = (!small && i == radii.Length - 1) ? 140 : 255; // outer wave fades, like the SVG
            using (var pen = new Pen(Color.FromArgb(alpha, color), stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(pen, Cx * k - r, Cy * k - r, 2 * r, 2 * r, -SweepHalf, 2 * SweepHalf);
        }
        float dot = (small ? 6f : 5f) * k;
        using (var b = new SolidBrush(color))
            g.FillEllipse(b, Cx * k - dot, Cy * k - dot, 2 * dot, 2 * dot);
    }

    static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = 2 * r;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Bitmap Downscale(Bitmap src, int w, int h)
    {
        var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            using (var attrs = new ImageAttributes())
            {
                attrs.SetWrapMode(WrapMode.TileFlipXY); // no dark fringe at the edges
                g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
            }
        }
        return dst;
    }

    /// Writes a multi-size .ico with PNG-compressed frames.
    public static void WriteIco(string path, int[] sizes)
    {
        var frames = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
            using (var bmp = Icon(sizes[i]))
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                frames[i] = ms.ToArray();
            }

        using (var fs = File.Create(path))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(frames[i].Length); w.Write(offset);
                offset += frames[i].Length;
            }
            foreach (var f in frames) w.Write(f);
        }
    }
}
"@

function Save($bmp, $name) { $bmp.Save((Join-Path $Out $name), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose(); "wrote $name" }

[TapSyncIcon]::WriteIco((Join-Path $Out "AppIcon.ico"), [int[]](16, 20, 24, 32, 40, 48, 64, 96, 128, 256)); "wrote AppIcon.ico"
Save ([TapSyncIcon]::Icon(88)) "Square44x44Logo.scale-200.png"
Save ([TapSyncIcon]::Icon(24)) "Square44x44Logo.targetsize-24_altform-unplated.png"
Save ([TapSyncIcon]::Icon(48)) "Square44x44Logo.targetsize-48_altform-lightunplated.png"
Save ([TapSyncIcon]::Icon(50)) "StoreLogo.png"
Save ([TapSyncIcon]::Centered(300, 300, 192)) "Square150x150Logo.scale-200.png"
Save ([TapSyncIcon]::Centered(620, 300, 176)) "Wide310x150Logo.scale-200.png"
Save ([TapSyncIcon]::Centered(1240, 600, 240)) "SplashScreen.scale-200.png"
Save ([TapSyncIcon]::Glyph(48)) "LockScreenLogo.scale-200.png"
# Preview sheet of all icon sizes on light and dark backgrounds
$sizes = 16, 24, 32, 48, 64, 128, 256
$sheet = New-Object System.Drawing.Bitmap 900, 620
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.FillRectangle([System.Drawing.Brushes]::WhiteSmoke, 0, 0, 900, 310)
$g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(32,32,32))), 0, 310, 900, 310)
foreach ($row in 0, 1) { $x = 20; foreach ($sz in $sizes) { $b = [TapSyncIcon]::Icon($sz); $g.DrawImage($b, $x, 20 + 310 * $row + (256 - $sz) / 2); $x += $sz + 24; $b.Dispose() } }
$g.Dispose(); Save $sheet "preview.png"
