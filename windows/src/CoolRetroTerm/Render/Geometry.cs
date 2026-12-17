// The sizes of the picture for a window and the settings, computed as upstream's QML
// does (PreprocessedTerminal.qml, ShaderTerminal.qml, fontmanager.cpp). Upstream works in
// logical pixels; here the window is in physical pixels and the DPI scale converts.
using System;
using CoolRetroTerm.Settings;

namespace CoolRetroTerm.Render
{
    internal sealed class Geometry
    {
        public int WindowW, WindowH;     // physical pixels
        public double Dpi;               // physical pixels per logical pixel
        public FontEntry Font;
        public int PixelSize;            // the size the font is drawn at
        public int LineSpacing;          // pixels below each line, at the size the font is drawn
        public double ScreenScaling;     // physical pixels per virtual pixel, vertically
        public double FontWidth;         // horizontal stretch of the virtual picture
        public int VirtualW, VirtualH;   // kterminal.totalWidth/totalHeight
        public int Margin;               // virtual pixels
        public int ScaleTexture;
        public int StaticW, StaticH;     // the picture tube pass, at the texture quality
        public int BloomW, BloomH;
        public int BurnInW, BurnInH;
        public double NormalizedWindowScale;
        public double LogicalW => WindowW / Dpi;
        public double LogicalH => WindowH / Dpi;

        // values for the shaders
        public double ScreenCurvature;
        public double FrameSize;

        public static Geometry Compute(int windowW, int windowH, double dpi, SettingsSnapshot s)
        {
            var g = new Geometry { WindowW = Math.Max(1, windowW), WindowH = Math.Max(1, windowH), Dpi = Math.Max(0.5, dpi) };
            var p = s.Profile;
            var font = FontCatalog.Resolve(p);
            g.Font = font;

            double lw = g.LogicalW, lh = g.LogicalH;
            g.NormalizedWindowScale = 1024.0 / (0.5 * lw + 0.5 * lh);

            double target = FontCatalog.BaseFontPixelHeight * s.TotalFontScaling;   // logical pixels
            double factor = p.LineSpacing;
            if (font.LowResolution)
            {
                g.PixelSize = font.PixelSize;
                // fontmanager.cpp gives Konsole the spacing of the target size, also for a font drawn at its own size
                g.LineSpacing = (int)Math.Round(target * factor);
                double nativeLine = font.PixelSize + Math.Round(font.PixelSize * factor);
                double targetLine = target + Math.Round(target * factor);
                g.ScreenScaling = (nativeLine > 0 ? targetLine / nativeLine : 1.0) * g.Dpi;
            }
            else
            {
                g.PixelSize = Math.Max(4, (int)(target * g.Dpi));
                g.LineSpacing = (int)Math.Round(target * g.Dpi * factor);
                g.ScreenScaling = 1.0;
            }
            g.FontWidth = Math.Max(0.1, font.BaseWidth * p.FontWidth);

            g.VirtualW = Math.Max(16, (int)Math.Floor(g.WindowW / (g.ScreenScaling * g.FontWidth)));
            g.VirtualH = Math.Max(16, (int)Math.Floor(g.WindowH / g.ScreenScaling));
            g.Margin = (int)Math.Round(s.Margin * g.Dpi / g.ScreenScaling);
            g.Margin = Math.Min(g.Margin, Math.Min(g.VirtualW, g.VirtualH) / 4);

            g.ScaleTexture = Math.Max(1, (int)Math.Floor(g.ScreenScaling * s.WindowScaling));
            while (g.ScaleTexture > 1 && (g.VirtualW * g.ScaleTexture > 8192 || g.VirtualH * g.ScaleTexture > 8192)) g.ScaleTexture--;

            g.StaticW = Math.Max(1, (int)Math.Round(g.WindowW * s.WindowScaling));
            g.StaticH = Math.Max(1, (int)Math.Round(g.WindowH * s.WindowScaling));
            g.BloomW = Math.Max(1, (int)Math.Round(g.WindowW * s.BloomQuality / 2));
            g.BloomH = Math.Max(1, (int)Math.Round(g.WindowH * s.BloomQuality / 2));

            if (font.LowResolution)
            {
                int scale = Math.Max(1, (int)(g.ScaleTexture * s.BurnInQuality));
                g.BurnInW = g.VirtualW * scale;
                g.BurnInH = g.VirtualH * scale;
            }
            else
            {
                g.BurnInW = Math.Max(1, (int)Math.Round(g.VirtualW * g.ScaleTexture * s.BurnInQuality));
                g.BurnInH = Math.Max(1, (int)Math.Round(g.VirtualH * g.ScaleTexture * s.BurnInQuality));
            }

            g.ScreenCurvature = p.ScreenCurvature * SettingsSnapshot.ScreenCurvatureSize * g.NormalizedWindowScale;
            g.FrameSize = s.FrameSize * g.NormalizedWindowScale;
            return g;
        }

        /// <summary>Where the picture tube shows a point of the window: the inverse of the curvature, as the
        /// static shader bends the picture. In virtual pixels.</summary>
        public (double x, double y) WindowToVirtual(double wx, double wy)
        {
            double u = wx / WindowW, v = wy / WindowH;
            double px = u * (1 + FrameSize * 2) - FrameSize;
            double py = v * (1 + FrameSize * 2) - FrameSize;
            double cx = px - 0.5, cy = py - 0.5;
            double dist = (cx * cx + cy * cy) * ScreenCurvature;
            px += cx * (1 + dist) * dist;
            py += cy * (1 + dist) * dist;
            return (px * VirtualW, py * VirtualH);
        }

        public bool SameLayout(Geometry o) =>
            o != null && o.WindowW == WindowW && o.WindowH == WindowH && o.Font == Font && o.PixelSize == PixelSize &&
            o.LineSpacing == LineSpacing && Math.Abs(o.ScreenScaling - ScreenScaling) < 1e-9 && Math.Abs(o.FontWidth - FontWidth) < 1e-9 &&
            o.Margin == Margin && o.ScaleTexture == ScaleTexture && o.StaticW == StaticW && o.StaticH == StaticH &&
            o.BloomW == BloomW && o.BloomH == BloomH && o.BurnInW == BurnInW && o.BurnInH == BurnInH;

        public bool SameFont(Geometry o) => o != null && o.Font == Font && o.PixelSize == PixelSize && o.LineSpacing == LineSpacing;
    }
}
