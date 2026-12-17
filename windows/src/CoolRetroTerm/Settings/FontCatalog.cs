// The fonts: those bundled with upstream, with the native sizes and widths upstream's
// FontManager gives them (app/fontmanager.cpp), and the fixed-pitch fonts of Windows.
using System;
using System.Collections.Generic;
using System.IO;
using CoolRetroTerm.Render;
using System.Linq;
using CoolRetroTerm.Native;

namespace CoolRetroTerm.Settings
{
    internal sealed class FontEntry
    {
        public string Name;            // the id kept in profiles, e.g. TERMINESS_SCALED
        public string Text;            // the name shown
        public string File;            // relative to the fonts folder; null for a font of Windows
        public string Family;          // the GDI face name
        public double BaseWidth = 1.0;
        public int PixelSize;
        public bool LowResolution;
        public bool IsSystem;
        public string FallbackName;

        public override string ToString() => Text;
    }

    internal static class FontCatalog
    {
        public const int ModernRasterization = 4;
        public const int BaseFontPixelHeight = 32;
        public const int SystemFontPixelSize = 32;

        static readonly List<FontEntry> all = new List<FontEntry>();
        static readonly HashSet<string> bundledFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static bool loaded;
        static readonly object gate = new object();

        public static string FontsFolder => Path.Combine(AppContext.BaseDirectory, "fonts");

        public static IReadOnlyList<FontEntry> All { get { Load(); return all; } }

        static void Add(string name, string text, string file, double baseWidth, int pixelSize, bool lowRes, string fallback = null)
        {
            string path = Path.Combine(FontsFolder, file);
            if (!System.IO.File.Exists(path)) return;
            string family = FontFile.FamilyName(path);
            if (family == null) return;
            if (Gdi32.AddFontResourceExW(path, Gdi32.FR_PRIVATE, IntPtr.Zero) == 0) return;
            bundledFamilies.Add(family);
            all.Add(new FontEntry
            {
                Name = name, Text = text, File = file, Family = family, BaseWidth = baseWidth,
                PixelSize = pixelSize, LowResolution = lowRes, FallbackName = fallback,
            });
        }

        public static void Load()
        {
            lock (gate)
            {
                if (loaded) return;
                loaded = true;
                Add("TERMINESS_SCALED", "Terminess", "terminus/TerminessNerdFontMono-Regular.ttf", 1.0, 12, true);
                Add("BIGBLUE_TERMINAL_SCALED", "BigBlue Terminal", "bigblue-terminal/BigBlueTerm437NerdFontMono-Regular.ttf", 1.0, 12, true);
                Add("EXCELSIOR_SCALED", "Fixedsys Excelsior", "fixedsys-excelsior/FSEX301-L2.ttf", 1.0, 16, true, "UNSCII_16_SCALED");
                Add("GREYBEARD_SCALED", "Greybeard", "greybeard/Greybeard-16px.ttf", 1.0, 16, true, "UNSCII_16_SCALED");
                Add("COMMODORE_PET_SCALED", "Commodore PET", "pet-me/PetMe.ttf", 0.5, 8, true, "UNSCII_8_SCALED");
                Add("GOHU_11_SCALED", "Gohu 11", "gohu/GohuFont11NerdFontMono-Regular.ttf", 1.0, 11, true);
                Add("COZETTE_SCALED", "Cozette", "cozette/CozetteVector.ttf", 1.0, 13, true);
                Add("UNSCII_8_SCALED", "Unscii 8", "unscii/unscii-8.ttf", 0.5, 8, true, "UNSCII_8_SCALED");
                Add("UNSCII_8_THIN_SCALED", "Unscii 8 Thin", "unscii/unscii-8-thin.ttf", 0.5, 8, true, "UNSCII_8_SCALED");
                Add("UNSCII_16_SCALED", "Unscii 16", "unscii/unscii-16-full.ttf", 1.0, 16, true, "UNSCII_16_SCALED");
                Add("APPLE_II_SCALED", "Apple ][", "apple2/PrintChar21.ttf", 0.5, 8, true, "UNSCII_8_SCALED");
                Add("ATARI_400_SCALED", "Atari 400-800", "atari-400-800/AtariClassic-Regular.ttf", 0.5, 8, true, "UNSCII_8_SCALED");
                Add("COMMODORE_64_SCALED", "Commodore 64", "pet-me/PetMe64.ttf", 0.5, 8, true, "UNSCII_8_SCALED");
                Add("IBM_EGA_8x8", "IBM EGA 8x8", "oldschool-pc-fonts/PxPlus_IBM_EGA_8x8.ttf", 0.5, 8, true, "UNSCII_8_SCALED");
                Add("IBM_VGA_8x16", "IBM VGA 8x16", "oldschool-pc-fonts/PxPlus_IBM_VGA_8x16.ttf", 1.0, 16, true, "UNSCII_16_SCALED");

                Add("TERMINESS", "Terminess", "terminus/TerminessNerdFontMono-Regular.ttf", 1.0, 32, false);
                Add("HACK", "Hack", "hack/HackNerdFontMono-Regular.ttf", 1.0, 32, false);
                Add("FIRA_CODE", "Fira Code", "fira-code/FiraCodeNerdFontMono-Regular.ttf", 1.0, 32, false);
                Add("IOSEVKA", "Iosevka", "iosevka/IosevkaTermNerdFontMono-Regular.ttf", 1.0, 32, false);
                Add("JETBRAINS_MONO", "JetBrains Mono", "jetbrains-mono/JetBrainsMonoNerdFontMono-Regular.ttf", 1.0, 32, false);
                Add("IBM_3278", "IBM 3278", "ibm-3278/3270NerdFontMono-Regular.ttf", 1.0, 32, false);
                Add("SOURCE_CODE_PRO", "Source Code Pro", "source-code-pro/SauceCodeProNerdFontMono-Regular.ttf", 1.0, 32, false);
                Add("DEPARTURE_MONO_SCALED", "Departure Mono", "departure-mono/DepartureMonoNerdFontMono-Regular.otf", 1.0, 11, true);
                Add("OPENDYSLEXIC", "OpenDyslexic", "opendyslexic/OpenDyslexicMNerdFontMono-Regular.otf", 1.0, 32, false);

                // the widths of the low-resolution fonts make their characters half as wide as tall
                foreach (var f in all.Where(f => f.LowResolution))
                    f.BaseWidth = GlyphMetrics.ComputeBaseWidth(f.Family, f.PixelSize, f.BaseWidth);

                foreach (string family in SystemMonospaceFamilies())
                {
                    if (bundledFamilies.Contains(family)) continue;
                    all.Add(new FontEntry
                    {
                        Name = family, Text = family, Family = family, BaseWidth = 1.0,
                        PixelSize = SystemFontPixelSize, LowResolution = false, IsSystem = true,
                    });
                }
            }
        }

        public static FontEntry Find(string name)
        {
            Load();
            return all.FirstOrDefault(f => f.Name == name);
        }

        /// <summary>The fonts the settings offer for a source and a rasterization, as upstream filters them.</summary>
        public static List<FontEntry> Filtered(int fontSource, int rasterization)
        {
            Load();
            bool modern = rasterization == ModernRasterization;
            return all.Where(f => (fontSource == 0 ? !f.IsSystem : f.IsSystem) && (f.IsSystem || modern == !f.LowResolution)).ToList();
        }

        /// <summary>The font a profile means; the first one that fits if its own is not there.</summary>
        public static FontEntry Resolve(Profile p)
        {
            Load();
            var list = Filtered(p.FontSource, p.Rasterization);
            var f = list.FirstOrDefault(x => x.Name == p.FontName) ?? Find(p.FontName);
            return f ?? list.FirstOrDefault() ?? all.FirstOrDefault();
        }

        static List<string> SystemMonospaceFamilies()
        {
            var result = new List<string>();
            IntPtr dc = Gdi32.CreateCompatibleDC(IntPtr.Zero);
            try
            {
                var lf = new Gdi32.LOGFONT { lfCharSet = Gdi32.DEFAULT_CHARSET, lfFaceName = "" };
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Gdi32.EnumFontProc proc = (ref Gdi32.LOGFONT f, IntPtr tm, uint type, IntPtr l) =>
                {
                    string face = f.lfFaceName;
                    // fixed pitch, TrueType or OpenType, and not a vertical (@) font
                    if ((f.lfPitchAndFamily & 0x3) == Gdi32.FIXED_PITCH && (type & 4) != 0 && !face.StartsWith("@") && seen.Add(face))
                        result.Add(face);
                    return 1;
                };
                Gdi32.EnumFontFamiliesExW(dc, ref lf, proc, IntPtr.Zero, 0);
                GC.KeepAlive(proc);
            }
            finally { Gdi32.DeleteDC(dc); }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }
    }

    /// <summary>Reads the family name that GDI knows a font file by, from its 'name' table.</summary>
    internal static class FontFile
    {
        public static string FamilyName(string path)
        {
            try
            {
                byte[] d = System.IO.File.ReadAllBytes(path);
                int U16(int o) => d[o] << 8 | d[o + 1];
                long U32(int o) => (long)d[o] << 24 | (long)d[o + 1] << 16 | (long)d[o + 2] << 8 | d[o + 3];
                int numTables = U16(4);
                for (int i = 0; i < numTables; i++)
                {
                    int rec = 12 + i * 16;
                    string tag = System.Text.Encoding.ASCII.GetString(d, rec, 4);
                    if (tag != "name") continue;
                    int off = (int)U32(rec + 8);
                    int count = U16(off + 2);
                    int strings = off + U16(off + 4);
                    string best = null;
                    int bestScore = -1;
                    for (int j = 0; j < count; j++)
                    {
                        int r = off + 6 + j * 12;
                        int platform = U16(r), encoding = U16(r + 2), language = U16(r + 4), nameId = U16(r + 6);
                        int len = U16(r + 8), so = U16(r + 10);
                        if (nameId != 1) continue;
                        string s;
                        int score;
                        if (platform == 3 && (encoding == 1 || encoding == 0))
                        {
                            s = System.Text.Encoding.BigEndianUnicode.GetString(d, strings + so, len);
                            score = language == 0x409 ? 3 : 2;
                        }
                        else if (platform == 1 && encoding == 0)
                        {
                            s = System.Text.Encoding.Latin1.GetString(d, strings + so, len);
                            score = 1;
                        }
                        else continue;
                        if (score > bestScore) { best = s; bestScore = score; }
                    }
                    return best;
                }
            }
            catch { }
            return null;
        }
    }
}
