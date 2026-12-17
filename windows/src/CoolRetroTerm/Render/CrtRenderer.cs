// The picture tube: the passes of upstream's ShaderTerminal.qml, TerminalContainer.qml,
// BurnInEffect.qml and TerminalFrame.qml, in OpenGL.
//
//   text   the terminal's picture at the virtual resolution (TextLayer), enlarged
//          ScaleTexture times without smoothing, as kterminalSource
//   bloom  that picture blurred, as FastBlur in TerminalContainer.qml
//   burn   the afterglow of what was shown, accumulated in BurnInEffect.qml
//   static curvature, RGB shift, bloom and brightness (terminal_static.frag)
//   frame  the frame round the screen, drawn when its settings change (terminal_frame.frag)
//   dynamic noise, flicker, jitter, scanlines and the phosphor color, onto the window
//          (terminal_dynamic.vert/frag)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using CoolRetroTerm.Settings;

namespace CoolRetroTerm.Render
{
    internal sealed unsafe class CrtRenderer : IDisposable
    {
        readonly GlApi gl;
        readonly uint quad;
        readonly uint noise;
        readonly Dictionary<string, Shader> shaders = new Dictionary<string, Shader>();
        readonly string quadVert, dynamicVert;

        uint textTex;                    // the TextLayer's picture
        int textW, textH;
        bool textLinear;
        RenderTarget scaled;             // that picture enlarged
        RenderTarget bloomA, bloomB;
        RenderTarget burnA, burnB;       // ping-pong
        RenderTarget staticTarget;
        RenderTarget frameTarget;

        Geometry geo;
        SettingsSnapshot set;

        public double BurnInLastUpdate, BurnInPrevLastUpdate;
        bool staticDirty = true, frameDirty = true, sourceDirty = true;

        public string Info => gl.Renderer + " | OpenGL " + gl.Version;

        public CrtRenderer()
        {
            gl = new GlApi();
            quad = gl.QuadVertexArray();
            quadVert = Source("quad.vert");
            dynamicVert = Source("terminal_dynamic.vert");
            noise = LoadNoise();
            gl.Disable(GLC.BLEND);
            gl.Disable(GLC.DEPTH_TEST);
        }

        static string Source(string name)
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("shaders." + name)
                ?? throw new Exception("missing shader " + name);
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }

        Shader Program(string vert, string frag, params (string, int)[] defines)
        {
            string key = frag + "|" + vert;
            foreach (var (n, v) in defines) key += "|" + n + "=" + v;
            if (shaders.TryGetValue(key, out var sh)) return sh;
            string header = "#version 330 core\n";
            foreach (var (n, v) in defines) header += "#define " + n + " " + v + "\n";
            string vs = header + (vert == "terminal_dynamic.vert" ? dynamicVert : quadVert);
            string fs = header + Source(frag);
            sh = new Shader(gl, vs, fs, frag);
            shaders[key] = sh;
            return sh;
        }

        uint LoadNoise()
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("images.allNoise512.png");
            using var bmp = new Bitmap(s);
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            uint tex = gl.GenTexture();
            gl.BindTexture(GLC.TEXTURE_2D, tex);
            gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_MIN_FILTER, GLC.LINEAR);
            gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_MAG_FILTER, GLC.LINEAR);
            gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_WRAP_S, GLC.REPEAT);
            gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_WRAP_T, GLC.REPEAT);
            gl.PixelStore(GLC.UNPACK_ALIGNMENT, 4);
            gl.PixelStore(GLC.UNPACK_ROW_LENGTH, data.Stride / 4);
            gl.TexImage(bmp.Width, bmp.Height, GLC.RGBA8, GLC.BGRA, GLC.UNSIGNED_BYTE, (void*)data.Scan0);
            gl.PixelStore(GLC.UNPACK_ROW_LENGTH, 0);
            bmp.UnlockBits(data);
            return tex;
        }

        // ------------------------------------------------------------------ sizes

        public void Configure(Geometry g, SettingsSnapshot s)
        {
            bool layout = !g.SameLayout(geo);
            set = s;
            if (layout)
            {
                var old = geo;
                geo = g;
                Recreate(old);
            }
            else geo = g;
            staticDirty = frameDirty = true;
        }

        void Recreate(Geometry old)
        {
            bool lowRes = geo.Font.LowResolution;
            if (textTex == 0 || textW != geo.VirtualW || textH != geo.VirtualH || textLinear != (geo.ScaleTexture == 1))
            {
                gl.DeleteTexture(textTex);
                textTex = gl.GenTexture();
                textW = geo.VirtualW;
                textH = geo.VirtualH;
                textLinear = geo.ScaleTexture == 1;
                gl.BindTexture(GLC.TEXTURE_2D, textTex);
                // enlarged without smoothing; read directly, smoothed as a ShaderEffectSource is
                gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_MIN_FILTER, textLinear ? GLC.LINEAR_MIPMAP_LINEAR : GLC.NEAREST);
                gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_MAG_FILTER, textLinear ? GLC.LINEAR : GLC.NEAREST);
                gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_WRAP_S, GLC.CLAMP_TO_BORDER);
                gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_WRAP_T, GLC.CLAMP_TO_BORDER);
                gl.TexBorderColor(0, 0, 0, 0);
                gl.TexImage(textW, textH, GLC.RGBA8, GLC.RGBA, GLC.UNSIGNED_BYTE, null);
            }

            Replace(ref scaled, geo.ScaleTexture > 1 ? geo.VirtualW * geo.ScaleTexture : 0, geo.VirtualH * geo.ScaleTexture, true, GLC.CLAMP_TO_BORDER, mip: true);
            Replace(ref bloomA, geo.BloomW, geo.BloomH, true, GLC.CLAMP_TO_BORDER);
            Replace(ref bloomB, geo.BloomW, geo.BloomH, true, GLC.CLAMP_TO_BORDER);
            bool burnSize = burnA == null || burnA.Width != geo.BurnInW || burnA.Height != geo.BurnInH;
            Replace(ref burnA, geo.BurnInW, geo.BurnInH, true, GLC.CLAMP_TO_EDGE);
            Replace(ref burnB, geo.BurnInW, geo.BurnInH, true, GLC.CLAMP_TO_EDGE);
            Replace(ref staticTarget, geo.StaticW, geo.StaticH, true, GLC.CLAMP_TO_EDGE);
            Replace(ref frameTarget, geo.StaticW, geo.StaticH, true, GLC.CLAMP_TO_EDGE);
            if (burnSize) ClearBurnIn();
            sourceDirty = true;
        }

        void Replace(ref RenderTarget t, int w, int h, bool linear, int wrap, bool mip = false)
        {
            if (w <= 0)
            {
                t?.Delete(gl);
                t = null;
                return;
            }
            if (t != null && t.Width == w && t.Height == h) return;
            t?.Delete(gl);
            t = RenderTarget.Create(gl, w, h, linear, wrap);
            if (mip)
            {
                gl.BindTexture(GLC.TEXTURE_2D, t.Texture);
                gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_MIN_FILTER, GLC.LINEAR_MIPMAP_LINEAR);
                gl.GenerateMipmap();
            }
        }

        public void ClearBurnIn()
        {
            foreach (var t in new[] { burnA, burnB })
            {
                if (t == null) continue;
                t.Bind(gl);
                gl.ClearColor(0, 0, 0, 0);
                gl.Clear(GLC.COLOR_BUFFER_BIT);
            }
            gl.BindFramebuffer(GLC.FRAMEBUFFER, 0);
        }

        public void SettingsChanged() { staticDirty = frameDirty = true; }

        // ------------------------------------------------------------------ the text

        /// <summary>Puts the rows of the TextLayer that changed into the texture.</summary>
        public void Upload(TextLayer layer, int top, int bottom)
        {
            if (layer.Width != textW || layer.Height != textH) return;
            gl.BindTexture(GLC.TEXTURE_2D, textTex);
            gl.PixelStore(GLC.UNPACK_ALIGNMENT, 4);
            fixed (byte* p = layer.Pixels)
                gl.TexSubImage(0, top, textW, bottom - top, GLC.RGBA, GLC.UNSIGNED_BYTE, p + (long)top * textW * 4);
            sourceDirty = true;
        }

        uint SourceTexture => scaled != null ? scaled.Texture : textTex;
        int SourceW => scaled != null ? scaled.Width : textW;

        void Draw()
        {
            gl.BindVertexArray(quad);
            gl.DrawArrays(GLC.TRIANGLE_STRIP, 0, 4);
        }

        /// <summary>The passes that only change with the text: the enlarged picture, the bloom and the burn-in.</summary>
        void UpdateSource(double time)
        {
            var p = set.Profile;
            if (scaled != null)
            {
                var copy = Program("quad.vert", "copy.frag");
                copy.Use();
                copy.Set("flipY", 1f);
                copy.Texture("source", 0, textTex);
                scaled.Bind(gl);
                Draw();
                gl.BindTexture(GLC.TEXTURE_2D, scaled.Texture);
                gl.GenerateMipmap();
            }
            else
            {
                gl.BindTexture(GLC.TEXTURE_2D, textTex);
                if (textLinear) gl.GenerateMipmap();
            }

            if (LoadBloom)
            {
                // as FastBlur with a radius of lint(16, 64, bloomQuality), in the item's pixels
                double radius = SettingsSnapshot.Lint(16, 64, set.BloomQuality);
                float sigma = (float)Math.Max(0.5, radius * geo.Dpi / 2.0 / 2.0);
                var blur = Program("quad.vert", "blur.frag");
                blur.Use();
                blur.Set("flipY", 1f);
                float lod = (float)Math.Max(0, Math.Log2((double)SourceW / geo.BloomW));
                if (scaled == null && !textLinear) lod = 0;
                blur.Texture("source", 0, SourceTexture);
                blur.Set("direction", 1f / SourceW * (SourceW / (float)geo.BloomW), 0);
                blur.Set("sigma", sigma);
                blur.Set("lod", lod);
                bloomA.Bind(gl);
                Draw();
                blur.Texture("source", 0, bloomA.Texture);
                blur.Set("direction", 0, 1f / geo.BloomH);
                blur.Set("lod", 0f);
                bloomB.Bind(gl);
                Draw();
            }

            if (p.BurnIn > 0)
            {
                // BurnInEffect.completelyUpdate
                if (time > BurnInLastUpdate)
                {
                    BurnInPrevLastUpdate = BurnInLastUpdate;
                    BurnInLastUpdate = time;
                }
                var burn = Program("quad.vert", "burn_in.frag");
                burn.Use();
                burn.Set("flipY", 1f);
                burn.Set("qt_Opacity", 1f);
                burn.Set("burnInLastUpdate", (float)BurnInLastUpdate);
                burn.Set("prevLastUpdate", (float)BurnInPrevLastUpdate);
                burn.Set("burnInTime", (float)BurnInFadeTime);
                burn.Texture("txt_source", 0, SourceTexture);
                burn.Texture("burnInSource", 1, burnA.Texture);
                burnB.Bind(gl);
                Draw();
                (burnA, burnB) = (burnB, burnA);
            }
            staticDirty = true;
        }

        bool LoadBloom => set.Profile.Bloom > 0 || set.Profile.FrameShininess > 0;
        double BurnInFadeTime => 1.0 / SettingsSnapshot.Lint(SettingsSnapshot.MinBurnInFadeTime, SettingsSnapshot.MaxBurnInFadeTime, set.Profile.BurnIn);

        /// <summary>The time after which the burn-in has faded and nothing moves any more.</summary>
        public double BurnInSettledAt => BurnInLastUpdate + 1.0 / BurnInFadeTime;

        void StaticPass()
        {
            var p = set.Profile;
            var sh = Program("quad.vert", "terminal_static.frag",
                ("CRT_RGB_SHIFT", p.RgbShift > 0 ? 1 : 0),
                ("CRT_BLOOM", p.Bloom > 0 ? 1 : 0),
                ("CRT_CURVATURE", p.ScreenCurvature > 0 || p.FrameSize > 0 ? 1 : 0),
                ("CRT_FRAME_SHININESS", p.FrameShininess > 0 ? 1 : 0));
            sh.Use();
            sh.Set("flipY", 1f);
            sh.Set("qt_Opacity", 1f);
            sh.Set("screenCurvature", (float)geo.ScreenCurvature);
            sh.Set("rgbShift", (float)(p.RgbShift * (4.0 / (geo.LogicalW * set.WindowScaling)) * set.TotalFontScaling));
            sh.Set("frameShininess", (float)set.FrameShininess);
            sh.Set("frameSize", (float)geo.FrameSize);
            sh.Set("screen_brightness", (float)SettingsSnapshot.Lint(0.5, 1.5, p.Brightness));
            sh.Set("bloom", LoadBloom ? (float)(p.Bloom * 2.5) : 0f);
            sh.Texture("source", 0, SourceTexture);
            sh.Texture("bloomSource", 1, bloomB.Texture);
            staticTarget.Bind(gl);
            Draw();
            staticDirty = false;
        }

        void FramePass()
        {
            var p = set.Profile;
            var sh = Program("quad.vert", "terminal_frame.frag");
            // TerminalFrame.qml
            var staticFrame = Rgb.Sum(set.FrameColor, new Rgb(0.1f, 0.1f, 0.1f));
            var light = Rgb.Mix(set.FontColor, set.BackgroundColor, 0.2);
            var frameColor = Rgb.Mix(light.Scale(0.2), staticFrame, 0.125 + 0.750 * p.AmbientLight);
            sh.Use();
            sh.Set("flipY", 1f);
            sh.Set("qt_Opacity", 1f);
            sh.Set("screenCurvature", (float)geo.ScreenCurvature);
            sh.Set("frameColor", frameColor.R, frameColor.G, frameColor.B, 1f);
            sh.Set("frameSize", (float)geo.FrameSize);
            sh.Set("screenRadius", (float)set.ScreenRadius);
            sh.Set("viewportSize", (float)geo.LogicalW, (float)geo.LogicalH);
            sh.Set("ambientLight", (float)p.AmbientLight);
            sh.Set("frameShininess", (float)set.FrameShininess);
            frameTarget.Bind(gl);
            Draw();
            frameDirty = false;
        }

        /// <summary>Draws a frame onto the window's back buffer.</summary>
        public void Render(double time, bool textChanged)
        {
            if (geo == null || set == null) return;
            var p = set.Profile;
            if (textChanged || sourceDirty) { UpdateSource(time); sourceDirty = false; }
            if (staticDirty) StaticPass();
            if (frameDirty && set.FrameEnabled) FramePass();

            var sh = Program("terminal_dynamic.vert", "terminal_dynamic.frag",
                ("CRT_RASTER_MODE", Math.Clamp(p.Rasterization, 0, 4)),
                ("CRT_BURN_IN", p.BurnIn > 0 ? 1 : 0),
                ("CRT_DISPLAY_FRAME", set.FrameEnabled ? 1 : 0),
                ("CRT_CHROMA", p.ChromaColor > 0 ? 1 : 0));
            sh.Use();
            var fc = set.FontColor;
            var bc = set.BackgroundColor;
            double tfs = set.TotalFontScaling;
            double ws = set.WindowScaling;
            double density = Math.Min(geo.WindowW * ws / geo.VirtualW, geo.WindowH * ws / geo.VirtualH);
            double hsync = p.HorizontalSync;

            sh.Set("flipY", -1f);
            sh.Set("qt_Opacity", 1f);
            sh.Set("time", (float)time);
            sh.Set("fontColor", fc.R, fc.G, fc.B, 1f);
            sh.Set("backgroundColor", bc.R, bc.G, bc.B, 1f);
            sh.Set("virtualResolution", geo.VirtualW, geo.VirtualH);
            sh.Set("rasterizationIntensity", (float)SmoothStep(2.0, 4.0, density));
            sh.Set("burnInLastUpdate", (float)BurnInLastUpdate);
            sh.Set("burnInTime", (float)BurnInFadeTime);
            sh.Set("burnIn", (float)p.BurnIn);
            sh.Set("staticNoise", (float)p.StaticNoise);
            sh.Set("screenCurvature", (float)geo.ScreenCurvature);
            sh.Set("glowingLine", (float)(p.GlowingLine * 0.2));
            sh.Set("chromaColor", (float)p.ChromaColor);
            sh.Set("jitterDisplacement", (float)(0.007 * p.Jitter), (float)(0.002 * p.Jitter));
            sh.Set("jitter", (float)p.Jitter);
            sh.Set("horizontalSync", (float)hsync);
            sh.Set("horizontalSyncStrength", (float)SettingsSnapshot.Lint(0.05, 0.35, hsync));
            sh.Set("flickering", (float)p.Flickering);
            sh.Set("scaleNoiseSize", (float)(geo.LogicalW * 0.75 / (512 * ws * tfs)), (float)(geo.LogicalH * 0.75 / (512 * ws * tfs)));
            sh.Set("frameShininess", (float)set.FrameShininess);
            sh.Set("frameSize", (float)geo.FrameSize);
            sh.Set("bloom", LoadBloom ? (float)(p.Bloom * 2.5) : 0f);
            sh.Texture("noiseSource", 0, noise);
            sh.Texture("screenBuffer", 1, staticTarget.Texture);
            sh.Texture("burnInSource", 2, burnA.Texture);
            sh.Texture("frameSource", 3, frameTarget.Texture);

            gl.BindFramebuffer(GLC.FRAMEBUFFER, 0);
            gl.Viewport(0, 0, geo.WindowW, geo.WindowH);
            Draw();
        }

        static double SmoothStep(double min, double max, double v)
        {
            double x = Math.Clamp((v - min) / (max - min), 0, 1);
            return x * x * (3 - 2 * x);
        }

        /// <summary>The back buffer as a picture, for --screenshot.</summary>
        public Bitmap ReadBack()
        {
            int w = geo.WindowW, h = geo.WindowH;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            byte[] row = new byte[w * 4];
            gl.BindFramebuffer(GLC.FRAMEBUFFER, 0);
            gl.ReadBuffer(GLC.BACK);
            gl.PixelStore(GLC.PACK_ALIGNMENT, 4);
            byte[] all = new byte[w * h * 4];
            fixed (byte* a = all) gl.ReadPixels(0, 0, w, h, GLC.BGRA, GLC.UNSIGNED_BYTE, a);
            for (int y = 0; y < h; y++)
            {
                Array.Copy(all, (h - 1 - y) * w * 4, row, 0, row.Length);
                for (int x = 0; x < w; x++) row[x * 4 + 3] = 255;
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
            }
            bmp.UnlockBits(data);
            return bmp;
        }

        public void Dispose()
        {
            foreach (var s in shaders.Values) s.Delete();
            shaders.Clear();
            foreach (var t in new[] { scaled, bloomA, bloomB, burnA, burnB, staticTarget, frameTarget }) t?.Delete(gl);
            gl.DeleteTexture(textTex);
            gl.DeleteTexture(noise);
        }
    }
}
