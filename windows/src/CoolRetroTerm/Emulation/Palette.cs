// The colors the terminal draws with, before the picture tube turns them into its own:
// upstream's "cool-retro-term" color scheme for the 16 named colors, and xterm's for the rest.
namespace CoolRetroTerm.Emulation
{
    internal static class Palette
    {
        public const uint DefaultForeground = 0xFFFFFF;
        public const uint DefaultBackground = 0x000000;

        public static readonly uint[] Xterm = Build();

        static uint[] Build()
        {
            var p = new uint[256];
            // qmltermwidget/lib/color-schemes/cool-retro-term.colorscheme
            uint[] named =
            {
                0x000000, 0xFF2B2B, 0x1CAC78, 0xF8D568, 0x2B6CC4, 0xFF1DCE, 0x18A7B5, 0xB3B3B3,
                0x6A6A6A, 0xFD5E53, 0xA8E4A0, 0xFEFE22, 0x9ACEEB, 0xFC74FD, 0xECEABE, 0xFFFFFF,
            };
            named.CopyTo(p, 0);
            int[] steps = { 0, 95, 135, 175, 215, 255 };
            for (int i = 0; i < 216; i++)
            {
                int r = steps[i / 36], g = steps[i / 6 % 6], b = steps[i % 6];
                p[16 + i] = (uint)(r << 16 | g << 8 | b);
            }
            for (int i = 0; i < 24; i++)
            {
                int v = 8 + i * 10;
                p[232 + i] = (uint)(v << 16 | v << 8 | v);
            }
            return p;
        }

        /// <summary>The 0xRRGGBB a cell color stands for.</summary>
        public static uint Resolve(uint color, bool foreground, bool bold)
        {
            if (CellColor.IsDefault(color)) return foreground ? DefaultForeground : DefaultBackground;
            if (CellColor.IsRgb(color)) return CellColor.RgbValue(color);
            int i = CellColor.Index(color);
            // bold text in one of the 8 colors is shown in its bright form, as Konsole does
            if (foreground && bold && i < 8) i += 8;
            return Xterm[i];
        }
    }
}
