// A profile: the look of the terminal, with the same keys and values as upstream's
// profiles, so that profiles exported from cool-retro-term load here and the other way.
using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoolRetroTerm.Settings
{
    internal sealed class Profile
    {
        public const int Version = 2;

        public string BackgroundColor = "#000000";
        public string FontColor = "#ff8100";
        public double Flickering = 0.1;
        public double HorizontalSync = 0.08;
        public double StaticNoise = 0.12;
        public double ChromaColor = 0.25;
        public double SaturationColor = 0.25;
        public double ScreenCurvature = 0.3;
        public double GlowingLine = 0.2;
        public double BurnIn = 0.25;
        public double Bloom = 0.55;
        public int Rasterization = 0;
        public double Jitter = 0.2;
        public double RgbShift = 0.0;
        public double Brightness = 0.5;
        public double Contrast = 0.80;
        public double AmbientLight = 0.2;
        public double WindowOpacity = 1.0;
        public string FontName = "TERMINESS_SCALED";
        public int FontSource = 0;
        public double FontWidth = 1.0;
        public double LineSpacing = 0.1;
        public double Margin = 0.5;
        public bool BlinkingCursor = false;
        public double FrameSize = 0.2;
        public double ScreenRadius = 0.2;
        public string FrameColor = "#ffffff";
        public double FrameShininess = 0.2;

        public Profile Clone() => (Profile)MemberwiseClone();

        public JsonObject ToJson()
        {
            return new JsonObject
            {
                ["backgroundColor"] = BackgroundColor,
                ["fontColor"] = FontColor,
                ["flickering"] = R(Flickering),
                ["horizontalSync"] = R(HorizontalSync),
                ["staticNoise"] = R(StaticNoise),
                ["chromaColor"] = R(ChromaColor),
                ["saturationColor"] = R(SaturationColor),
                ["screenCurvature"] = R(ScreenCurvature),
                ["glowingLine"] = R(GlowingLine),
                ["burnIn"] = R(BurnIn),
                ["bloom"] = R(Bloom),
                ["rasterization"] = Rasterization,
                ["jitter"] = R(Jitter),
                ["rgbShift"] = R(RgbShift),
                ["brightness"] = R(Brightness),
                ["contrast"] = R(Contrast),
                ["ambientLight"] = R(AmbientLight),
                ["windowOpacity"] = R(WindowOpacity),
                ["fontName"] = FontName,
                ["fontSource"] = FontSource,
                ["fontWidth"] = R(FontWidth),
                ["lineSpacing"] = R(LineSpacing),
                ["margin"] = R(Margin),
                ["blinkingCursor"] = BlinkingCursor,
                ["frameSize"] = R(FrameSize),
                ["screenRadius"] = R(ScreenRadius),
                ["frameColor"] = FrameColor,
                ["frameShininess"] = R(FrameShininess),
            };
        }

        static double R(double v) => Math.Round(v, 4);

        public string ToJsonString() => ToJson().ToJsonString(new JsonSerializerOptions { WriteIndented = true });

        /// <summary>Takes the values that the JSON has and keeps the others, as upstream does.</summary>
        public void Load(JsonObject o)
        {
            if (o == null) return;
            BackgroundColor = Str(o, "backgroundColor", BackgroundColor);
            FontColor = Str(o, "fontColor", FontColor);
            HorizontalSync = Num(o, "horizontalSync", HorizontalSync);
            Flickering = Num(o, "flickering", Flickering);
            StaticNoise = Num(o, "staticNoise", StaticNoise);
            ChromaColor = Num(o, "chromaColor", ChromaColor);
            SaturationColor = Num(o, "saturationColor", SaturationColor);
            ScreenCurvature = Num(o, "screenCurvature", ScreenCurvature);
            GlowingLine = Num(o, "glowingLine", GlowingLine);
            BurnIn = Num(o, "burnIn", BurnIn);
            Bloom = Num(o, "bloom", Bloom);
            Rasterization = (int)Num(o, "rasterization", Rasterization);
            Jitter = Num(o, "jitter", Jitter);
            RgbShift = Num(o, "rgbShift", RgbShift);
            AmbientLight = Num(o, "ambientLight", AmbientLight);
            Contrast = Num(o, "contrast", Contrast);
            Brightness = Num(o, "brightness", Brightness);
            WindowOpacity = Num(o, "windowOpacity", WindowOpacity);
            FontSource = (int)Num(o, "fontSource", FontSource);
            FontName = Str(o, "fontName", FontName);
            FontWidth = Num(o, "fontWidth", FontWidth);
            LineSpacing = Num(o, "lineSpacing", LineSpacing);
            Margin = Num(o, "margin", Margin);
            FrameSize = Num(o, "frameSize", FrameSize);
            ScreenRadius = Num(o, "screenRadius", ScreenRadius);
            FrameColor = Str(o, "frameColor", FrameColor);
            FrameShininess = Num(o, "frameShininess", FrameShininess);
            BlinkingCursor = Bool(o, "blinkingCursor", BlinkingCursor);
            Rasterization = Math.Clamp(Rasterization, 0, 4);
        }

        public static Profile Parse(string json)
        {
            var p = new Profile();
            p.Load(JsonNode.Parse(json) as JsonObject);
            return p;
        }

        internal static string Str(JsonObject o, string key, string def)
        {
            var n = o[key];
            if (n is JsonValue v && v.TryGetValue(out string s)) return s;
            return def;
        }

        internal static double Num(JsonObject o, string key, double def)
        {
            var n = o[key];
            if (n is JsonValue v)
            {
                if (v.TryGetValue(out double d)) return d;
                if (v.TryGetValue(out int i)) return i;
                if (v.TryGetValue(out bool b)) return b ? 1 : 0;
                if (v.TryGetValue(out string s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            }
            return def;
        }

        internal static bool Bool(JsonObject o, string key, bool def)
        {
            var n = o[key];
            if (n is JsonValue v)
            {
                if (v.TryGetValue(out bool b)) return b;
                if (v.TryGetValue(out double d)) return d != 0;
            }
            return def;
        }
    }

    internal readonly struct Rgb
    {
        public readonly float R, G, B;
        public Rgb(float r, float g, float b) { R = r; G = g; B = b; }

        public static Rgb Parse(string s)
        {
            if (string.IsNullOrEmpty(s) || s[0] != '#' || s.Length < 7) return new Rgb(0, 0, 0);
            int r = int.Parse(s.Substring(1, 2), NumberStyles.HexNumber);
            int g = int.Parse(s.Substring(3, 2), NumberStyles.HexNumber);
            int b = int.Parse(s.Substring(5, 2), NumberStyles.HexNumber);
            // upstream's strToColor divides by 256
            return new Rgb(r / 256f, g / 256f, b / 256f);
        }

        public static Rgb Mix(Rgb a, Rgb b, double t)
        {
            float f = (float)t;
            return new Rgb(a.R * (1 - f) + b.R * f, a.G * (1 - f) + b.G * f, a.B * (1 - f) + b.B * f);
        }

        public static Rgb Sum(Rgb a, Rgb b) =>
            new Rgb(Math.Clamp(a.R + b.R, 0, 1), Math.Clamp(a.G + b.G, 0, 1), Math.Clamp(a.B + b.B, 0, 1));

        public Rgb Scale(double v) => new Rgb(Math.Clamp(R * (float)v, 0, 1), Math.Clamp(G * (float)v, 0, 1), Math.Clamp(B * (float)v, 0, 1));

        public static string ToHex(System.Drawing.Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

        public static System.Drawing.Color ToColor(string hex)
        {
            var c = Parse(hex);
            return System.Drawing.Color.FromArgb((int)Math.Round(c.R * 256), (int)Math.Round(c.G * 256), (int)Math.Round(c.B * 256));
        }
    }
}
