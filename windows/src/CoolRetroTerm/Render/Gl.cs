// OpenGL 3.3 entry points, looked up through wgl, and small helpers for the passes:
// shader programs, textures and the framebuffers they are drawn into.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using CoolRetroTerm.Native;

namespace CoolRetroTerm.Render
{
    internal static class GLC
    {
        public const uint TEXTURE_2D = 0x0DE1, TEXTURE_MIN_FILTER = 0x2801, TEXTURE_MAG_FILTER = 0x2800;
        public const uint TEXTURE_WRAP_S = 0x2802, TEXTURE_WRAP_T = 0x2803, TEXTURE_BORDER_COLOR = 0x1004;
        public const int NEAREST = 0x2600, LINEAR = 0x2601, LINEAR_MIPMAP_LINEAR = 0x2703, CLAMP_TO_EDGE = 0x812F, CLAMP_TO_BORDER = 0x812D, REPEAT = 0x2901;
        public const uint RGBA = 0x1908, RGBA8 = 0x8058, BGRA = 0x80E1, RGBA16F = 0x881A;
        public const uint UNSIGNED_BYTE = 0x1401, FLOAT = 0x1406, HALF_FLOAT = 0x140B;
        public const uint UNPACK_ALIGNMENT = 0x0CF5, PACK_ALIGNMENT = 0x0D05, UNPACK_ROW_LENGTH = 0x0CF2;
        public const uint TRIANGLE_STRIP = 0x0005, COLOR_BUFFER_BIT = 0x4000, BLEND = 0x0BE2, DEPTH_TEST = 0x0B71;
        public const uint VERSION = 0x1F02, RENDERER = 0x1F01, VENDOR = 0x1F00;
        public const uint FRAGMENT_SHADER = 0x8B30, VERTEX_SHADER = 0x8B31;
        public const uint COMPILE_STATUS = 0x8B81, LINK_STATUS = 0x8B82, INFO_LOG_LENGTH = 0x8B84;
        public const uint TEXTURE0 = 0x84C0;
        public const uint FRAMEBUFFER = 0x8D40, COLOR_ATTACHMENT0 = 0x8CE0, FRAMEBUFFER_COMPLETE = 0x8CD5;
        public const uint ARRAY_BUFFER = 0x8892, STATIC_DRAW = 0x88E4;
        public const uint BACK = 0x0405, FRONT = 0x0404;
    }

    internal sealed unsafe class GlApi
    {
        public readonly string Version, Renderer, Vendor;

        public GlApi()
        {
            void* P(string name)
            {
                IntPtr p = Wgl.Proc(name);
                if (p == IntPtr.Zero) throw new Exception("OpenGL function missing: " + name);
                return (void*)p;
            }
            viewport = (delegate* unmanaged[Stdcall]<int, int, int, int, void>)P("glViewport");
            clearColor = (delegate* unmanaged[Stdcall]<float, float, float, float, void>)P("glClearColor");
            clear = (delegate* unmanaged[Stdcall]<uint, void>)P("glClear");
            genTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)P("glGenTextures");
            deleteTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)P("glDeleteTextures");
            bindTexture = (delegate* unmanaged[Stdcall]<uint, uint, void>)P("glBindTexture");
            texParameteri = (delegate* unmanaged[Stdcall]<uint, uint, int, void>)P("glTexParameteri");
            texParameterfv = (delegate* unmanaged[Stdcall]<uint, uint, float*, void>)P("glTexParameterfv");
            texImage2D = (delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void>)P("glTexImage2D");
            texSubImage2D = (delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void>)P("glTexSubImage2D");
            pixelStorei = (delegate* unmanaged[Stdcall]<uint, int, void>)P("glPixelStorei");
            disable = (delegate* unmanaged[Stdcall]<uint, void>)P("glDisable");
            readPixels = (delegate* unmanaged[Stdcall]<int, int, int, int, uint, uint, void*, void>)P("glReadPixels");
            readBuffer = (delegate* unmanaged[Stdcall]<uint, void>)P("glReadBuffer");
            finish = (delegate* unmanaged[Stdcall]<void>)P("glFinish");
            getError = (delegate* unmanaged[Stdcall]<uint>)P("glGetError");
            getString = (delegate* unmanaged[Stdcall]<uint, byte*>)P("glGetString");
            drawArrays = (delegate* unmanaged[Stdcall]<uint, int, int, void>)P("glDrawArrays");
            createShader = (delegate* unmanaged[Stdcall]<uint, uint>)P("glCreateShader");
            shaderSource = (delegate* unmanaged[Stdcall]<uint, int, byte**, int*, void>)P("glShaderSource");
            compileShader = (delegate* unmanaged[Stdcall]<uint, void>)P("glCompileShader");
            getShaderiv = (delegate* unmanaged[Stdcall]<uint, uint, int*, void>)P("glGetShaderiv");
            getShaderInfoLog = (delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void>)P("glGetShaderInfoLog");
            createProgram = (delegate* unmanaged[Stdcall]<uint>)P("glCreateProgram");
            attachShader = (delegate* unmanaged[Stdcall]<uint, uint, void>)P("glAttachShader");
            bindAttribLocation = (delegate* unmanaged[Stdcall]<uint, uint, byte*, void>)P("glBindAttribLocation");
            linkProgram = (delegate* unmanaged[Stdcall]<uint, void>)P("glLinkProgram");
            getProgramiv = (delegate* unmanaged[Stdcall]<uint, uint, int*, void>)P("glGetProgramiv");
            getProgramInfoLog = (delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void>)P("glGetProgramInfoLog");
            useProgram = (delegate* unmanaged[Stdcall]<uint, void>)P("glUseProgram");
            getUniformLocation = (delegate* unmanaged[Stdcall]<uint, byte*, int>)P("glGetUniformLocation");
            uniform1i = (delegate* unmanaged[Stdcall]<int, int, void>)P("glUniform1i");
            uniform1f = (delegate* unmanaged[Stdcall]<int, float, void>)P("glUniform1f");
            uniform2f = (delegate* unmanaged[Stdcall]<int, float, float, void>)P("glUniform2f");
            uniform4f = (delegate* unmanaged[Stdcall]<int, float, float, float, float, void>)P("glUniform4f");
            deleteShader = (delegate* unmanaged[Stdcall]<uint, void>)P("glDeleteShader");
            deleteProgram = (delegate* unmanaged[Stdcall]<uint, void>)P("glDeleteProgram");
            activeTexture = (delegate* unmanaged[Stdcall]<uint, void>)P("glActiveTexture");
            genBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)P("glGenBuffers");
            bindBuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)P("glBindBuffer");
            bufferData = (delegate* unmanaged[Stdcall]<uint, IntPtr, void*, uint, void>)P("glBufferData");
            vertexAttribPointer = (delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, void*, void>)P("glVertexAttribPointer");
            enableVertexAttribArray = (delegate* unmanaged[Stdcall]<uint, void>)P("glEnableVertexAttribArray");
            genVertexArrays = (delegate* unmanaged[Stdcall]<int, uint*, void>)P("glGenVertexArrays");
            bindVertexArray = (delegate* unmanaged[Stdcall]<uint, void>)P("glBindVertexArray");
            genFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)P("glGenFramebuffers");
            deleteFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)P("glDeleteFramebuffers");
            bindFramebuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)P("glBindFramebuffer");
            framebufferTexture2D = (delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void>)P("glFramebufferTexture2D");
            checkFramebufferStatus = (delegate* unmanaged[Stdcall]<uint, uint>)P("glCheckFramebufferStatus");
            generateMipmap = (delegate* unmanaged[Stdcall]<uint, void>)P("glGenerateMipmap");

            Version = GetString(GLC.VERSION);
            Renderer = GetString(GLC.RENDERER);
            Vendor = GetString(GLC.VENDOR);
        }

        readonly delegate* unmanaged[Stdcall]<int, int, int, int, void> viewport;
        readonly delegate* unmanaged[Stdcall]<float, float, float, float, void> clearColor;
        readonly delegate* unmanaged[Stdcall]<uint, void> clear;
        readonly delegate* unmanaged[Stdcall]<int, uint*, void> genTextures, deleteTextures;
        readonly delegate* unmanaged[Stdcall]<uint, uint, void> bindTexture;
        readonly delegate* unmanaged[Stdcall]<uint, uint, int, void> texParameteri;
        readonly delegate* unmanaged[Stdcall]<uint, uint, float*, void> texParameterfv;
        readonly delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void> texImage2D;
        readonly delegate* unmanaged[Stdcall]<uint, int, int, int, int, int, uint, uint, void*, void> texSubImage2D;
        readonly delegate* unmanaged[Stdcall]<uint, int, void> pixelStorei;
        readonly delegate* unmanaged[Stdcall]<uint, void> disable;
        readonly delegate* unmanaged[Stdcall]<int, int, int, int, uint, uint, void*, void> readPixels;
        readonly delegate* unmanaged[Stdcall]<uint, void> readBuffer;
        readonly delegate* unmanaged[Stdcall]<void> finish;
        readonly delegate* unmanaged[Stdcall]<uint> getError;
        readonly delegate* unmanaged[Stdcall]<uint, byte*> getString;
        readonly delegate* unmanaged[Stdcall]<uint, int, int, void> drawArrays;
        readonly delegate* unmanaged[Stdcall]<uint, uint> createShader;
        readonly delegate* unmanaged[Stdcall]<uint, int, byte**, int*, void> shaderSource;
        readonly delegate* unmanaged[Stdcall]<uint, void> compileShader;
        readonly delegate* unmanaged[Stdcall]<uint, uint, int*, void> getShaderiv;
        readonly delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void> getShaderInfoLog;
        readonly delegate* unmanaged[Stdcall]<uint> createProgram;
        readonly delegate* unmanaged[Stdcall]<uint, uint, void> attachShader;
        readonly delegate* unmanaged[Stdcall]<uint, uint, byte*, void> bindAttribLocation;
        readonly delegate* unmanaged[Stdcall]<uint, void> linkProgram;
        readonly delegate* unmanaged[Stdcall]<uint, uint, int*, void> getProgramiv;
        readonly delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void> getProgramInfoLog;
        readonly delegate* unmanaged[Stdcall]<uint, void> useProgram;
        readonly delegate* unmanaged[Stdcall]<uint, byte*, int> getUniformLocation;
        readonly delegate* unmanaged[Stdcall]<int, int, void> uniform1i;
        readonly delegate* unmanaged[Stdcall]<int, float, void> uniform1f;
        readonly delegate* unmanaged[Stdcall]<int, float, float, void> uniform2f;
        readonly delegate* unmanaged[Stdcall]<int, float, float, float, float, void> uniform4f;
        readonly delegate* unmanaged[Stdcall]<uint, void> deleteShader, deleteProgram;
        readonly delegate* unmanaged[Stdcall]<uint, void> activeTexture;
        readonly delegate* unmanaged[Stdcall]<int, uint*, void> genBuffers;
        readonly delegate* unmanaged[Stdcall]<uint, uint, void> bindBuffer;
        readonly delegate* unmanaged[Stdcall]<uint, IntPtr, void*, uint, void> bufferData;
        readonly delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, void*, void> vertexAttribPointer;
        readonly delegate* unmanaged[Stdcall]<uint, void> enableVertexAttribArray;
        readonly delegate* unmanaged[Stdcall]<int, uint*, void> genVertexArrays;
        readonly delegate* unmanaged[Stdcall]<uint, void> bindVertexArray;
        readonly delegate* unmanaged[Stdcall]<int, uint*, void> genFramebuffers, deleteFramebuffers;
        readonly delegate* unmanaged[Stdcall]<uint, uint, void> bindFramebuffer;
        readonly delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void> framebufferTexture2D;
        readonly delegate* unmanaged[Stdcall]<uint, uint> checkFramebufferStatus;
        readonly delegate* unmanaged[Stdcall]<uint, void> generateMipmap;

        public void GenerateMipmap() => generateMipmap(GLC.TEXTURE_2D);

        public string GetString(uint name)
        {
            byte* s = getString(name);
            return s == null ? "" : Marshal.PtrToStringAnsi((IntPtr)s);
        }

        public void Viewport(int x, int y, int w, int h) => viewport(x, y, w, h);
        public void ClearColor(float r, float g, float b, float a) => clearColor(r, g, b, a);
        public void Clear(uint mask) => clear(mask);
        public void Disable(uint cap) => disable(cap);
        public void Finish() => finish();
        public uint GetError() => getError();
        public void DrawArrays(uint mode, int first, int count) => drawArrays(mode, first, count);
        public void UseProgram(uint p) => useProgram(p);
        public void ActiveTexture(uint unit) => activeTexture(unit);
        public void BindTexture(uint target, uint tex) => bindTexture(target, tex);
        public void BindFramebuffer(uint target, uint fb) => bindFramebuffer(target, fb);
        public void PixelStore(uint name, int value) => pixelStorei(name, value);
        public void TexParameter(uint target, uint name, int value) => texParameteri(target, name, value);
        public void Uniform1i(int loc, int v) { if (loc >= 0) uniform1i(loc, v); }
        public void Uniform1f(int loc, float v) { if (loc >= 0) uniform1f(loc, v); }
        public void Uniform2f(int loc, float a, float b) { if (loc >= 0) uniform2f(loc, a, b); }
        public void Uniform4f(int loc, float a, float b, float c, float d) { if (loc >= 0) uniform4f(loc, a, b, c, d); }

        public uint GenTexture()
        {
            uint t;
            genTextures(1, &t);
            return t;
        }

        public void DeleteTexture(uint t)
        {
            if (t != 0) deleteTextures(1, &t);
        }

        public void TexImage(int w, int h, uint internalFormat, uint format, uint type, void* data) =>
            texImage2D(GLC.TEXTURE_2D, 0, (int)internalFormat, w, h, 0, format, type, data);

        public void TexSubImage(int x, int y, int w, int h, uint format, uint type, void* data) =>
            texSubImage2D(GLC.TEXTURE_2D, 0, x, y, w, h, format, type, data);

        public void TexBorderColor(float r, float g, float b, float a)
        {
            float* c = stackalloc float[] { r, g, b, a };
            texParameterfv(GLC.TEXTURE_2D, GLC.TEXTURE_BORDER_COLOR, c);
        }

        public void ReadPixels(int x, int y, int w, int h, uint format, uint type, void* data) => readPixels(x, y, w, h, format, type, data);
        public void ReadBuffer(uint mode) => readBuffer(mode);

        public uint GenFramebuffer()
        {
            uint f;
            genFramebuffers(1, &f);
            return f;
        }

        public void DeleteFramebuffer(uint f)
        {
            if (f != 0) deleteFramebuffers(1, &f);
        }

        public void FramebufferTexture(uint tex) => framebufferTexture2D(GLC.FRAMEBUFFER, GLC.COLOR_ATTACHMENT0, GLC.TEXTURE_2D, tex, 0);
        public uint CheckFramebuffer() => checkFramebufferStatus(GLC.FRAMEBUFFER);

        public int UniformLocation(uint program, string name)
        {
            byte[] b = Encoding.ASCII.GetBytes(name + "\0");
            fixed (byte* p = b) return getUniformLocation(program, p);
        }

        uint Compile(uint kind, string source, string label)
        {
            uint s = createShader(kind);
            byte[] b = Encoding.UTF8.GetBytes(source);
            fixed (byte* p = b)
            {
                byte* ptr = p;
                int len = b.Length;
                shaderSource(s, 1, &ptr, &len);
            }
            compileShader(s);
            int ok;
            getShaderiv(s, GLC.COMPILE_STATUS, &ok);
            if (ok == 0)
            {
                string log = ShaderLog(s);
                deleteShader(s);
                throw new Exception("Shader " + label + " did not compile:\n" + log);
            }
            return s;
        }

        string ShaderLog(uint s)
        {
            int len;
            getShaderiv(s, GLC.INFO_LOG_LENGTH, &len);
            if (len <= 1) return "";
            byte[] buf = new byte[len];
            fixed (byte* p = buf) getShaderInfoLog(s, len, &len, p);
            return Encoding.UTF8.GetString(buf, 0, Math.Max(0, len));
        }

        public uint Program(string vertex, string fragment, string label)
        {
            uint vs = Compile(GLC.VERTEX_SHADER, vertex, label + " (vertex)");
            uint fs = Compile(GLC.FRAGMENT_SHADER, fragment, label + " (fragment)");
            uint p = createProgram();
            attachShader(p, vs);
            attachShader(p, fs);
            byte[] name = Encoding.ASCII.GetBytes("aPos\0");
            fixed (byte* n = name) bindAttribLocation(p, 0, n);
            linkProgram(p);
            deleteShader(vs);
            deleteShader(fs);
            int ok;
            getProgramiv(p, GLC.LINK_STATUS, &ok);
            if (ok == 0)
            {
                int len;
                getProgramiv(p, GLC.INFO_LOG_LENGTH, &len);
                byte[] buf = new byte[Math.Max(1, len)];
                fixed (byte* b = buf) getProgramInfoLog(p, buf.Length, &len, b);
                deleteProgram(p);
                throw new Exception("Shader " + label + " did not link:\n" + Encoding.UTF8.GetString(buf, 0, Math.Max(0, len)));
            }
            return p;
        }

        public void DeleteProgram(uint p)
        {
            if (p != 0) deleteProgram(p);
        }

        /// <summary>A vertex array with the square from (0,0) to (1,1), drawn as a triangle strip.</summary>
        public uint QuadVertexArray()
        {
            uint vao, vbo;
            genVertexArrays(1, &vao);
            bindVertexArray(vao);
            genBuffers(1, &vbo);
            bindBuffer(GLC.ARRAY_BUFFER, vbo);
            float* v = stackalloc float[] { 0, 0, 1, 0, 0, 1, 1, 1 };
            bufferData(GLC.ARRAY_BUFFER, (IntPtr)(8 * sizeof(float)), v, GLC.STATIC_DRAW);
            vertexAttribPointer(0, 2, GLC.FLOAT, 0, 2 * sizeof(float), null);
            enableVertexAttribArray(0);
            return vao;
        }

        public void BindVertexArray(uint vao) => bindVertexArray(vao);
    }

    /// <summary>A texture that a pass draws into.</summary>
    internal sealed class RenderTarget
    {
        public uint Texture, Framebuffer;
        public int Width, Height;

        public static RenderTarget Create(GlApi gl, int w, int h, bool linear, int wrap = GLC.CLAMP_TO_EDGE)
        {
            var t = new RenderTarget { Width = Math.Max(1, w), Height = Math.Max(1, h) };
            t.Texture = gl.GenTexture();
            gl.BindTexture(GLC.TEXTURE_2D, t.Texture);
            gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_MIN_FILTER, linear ? GLC.LINEAR : GLC.NEAREST);
            gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_MAG_FILTER, linear ? GLC.LINEAR : GLC.NEAREST);
            gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_WRAP_S, wrap);
            gl.TexParameter(GLC.TEXTURE_2D, GLC.TEXTURE_WRAP_T, wrap);
            if (wrap == GLC.CLAMP_TO_BORDER) gl.TexBorderColor(0, 0, 0, 0);
            unsafe { gl.TexImage(t.Width, t.Height, GLC.RGBA8, GLC.RGBA, GLC.UNSIGNED_BYTE, null); }
            t.Framebuffer = gl.GenFramebuffer();
            gl.BindFramebuffer(GLC.FRAMEBUFFER, t.Framebuffer);
            gl.FramebufferTexture(t.Texture);
            if (gl.CheckFramebuffer() != GLC.FRAMEBUFFER_COMPLETE) throw new Exception("framebuffer incomplete");
            gl.ClearColor(0, 0, 0, 0);
            gl.Clear(GLC.COLOR_BUFFER_BIT);
            gl.BindFramebuffer(GLC.FRAMEBUFFER, 0);
            return t;
        }

        public void Bind(GlApi gl)
        {
            gl.BindFramebuffer(GLC.FRAMEBUFFER, Framebuffer);
            gl.Viewport(0, 0, Width, Height);
        }

        public void Delete(GlApi gl)
        {
            gl.DeleteFramebuffer(Framebuffer);
            gl.DeleteTexture(Texture);
            Framebuffer = Texture = 0;
        }
    }

    /// <summary>A shader program and the places of its uniforms.</summary>
    internal sealed class Shader
    {
        public readonly uint Program;
        readonly GlApi gl;
        readonly Dictionary<string, int> locations = new Dictionary<string, int>();

        public Shader(GlApi gl, string vertex, string fragment, string label)
        {
            this.gl = gl;
            Program = gl.Program(vertex, fragment, label);
        }

        public int this[string name]
        {
            get
            {
                if (!locations.TryGetValue(name, out int loc))
                {
                    loc = gl.UniformLocation(Program, name);
                    locations[name] = loc;
                }
                return loc;
            }
        }

        public void Use() => gl.UseProgram(Program);
        public void Set(string name, float v) => gl.Uniform1f(this[name], v);
        public void Set(string name, float a, float b) => gl.Uniform2f(this[name], a, b);
        public void Set(string name, float a, float b, float c, float d) => gl.Uniform4f(this[name], a, b, c, d);
        public void SetInt(string name, int v) => gl.Uniform1i(this[name], v);

        public void Texture(string name, int unit, uint texture)
        {
            gl.ActiveTexture(GLC.TEXTURE0 + (uint)unit);
            gl.BindTexture(GLC.TEXTURE_2D, texture);
            gl.Uniform1i(this[name], unit);
        }

        public void Delete() => gl.DeleteProgram(Program);
    }

    /// <summary>OpenGL on a window: a pixel format, a 3.3 core context, and the entry points.</summary>
    internal static unsafe class Wgl
    {
        [DllImport("opengl32.dll")] static extern IntPtr wglCreateContext(IntPtr hdc);
        [DllImport("opengl32.dll")] static extern bool wglMakeCurrent(IntPtr hdc, IntPtr hglrc);
        [DllImport("opengl32.dll")] static extern bool wglDeleteContext(IntPtr hglrc);
        [DllImport("opengl32.dll", CharSet = CharSet.Ansi)] static extern IntPtr wglGetProcAddress(string name);

        static IntPtr opengl32;

        public static IntPtr Proc(string name)
        {
            IntPtr p = wglGetProcAddress(name);
            long v = p.ToInt64();
            if (v == 0 || v == 1 || v == 2 || v == 3 || v == -1)
            {
                if (opengl32 == IntPtr.Zero) opengl32 = Kernel32.LoadLibraryW("opengl32.dll");
                p = opengl32 == IntPtr.Zero ? IntPtr.Zero : Kernel32.GetProcAddress(opengl32, name);
            }
            return p;
        }

        /// <summary>Makes an OpenGL 3.3 context current on the calling thread for the window's device context.</summary>
        public static IntPtr Create(IntPtr hdc)
        {
            var pfd = new Gdi32.PIXELFORMATDESCRIPTOR
            {
                nSize = (ushort)Marshal.SizeOf<Gdi32.PIXELFORMATDESCRIPTOR>(),
                nVersion = 1,
                dwFlags = Gdi32.PFD_DRAW_TO_WINDOW | Gdi32.PFD_SUPPORT_OPENGL | Gdi32.PFD_DOUBLEBUFFER | Gdi32.PFD_SUPPORT_COMPOSITION,
                iPixelType = 0,
                cColorBits = 32,
                cAlphaBits = 8,
            };
            if (Gdi32.GetPixelFormat(hdc) == 0)
            {
                int pf = Gdi32.ChoosePixelFormat(hdc, ref pfd);
                if (pf == 0) throw new Exception("No pixel format for OpenGL");
                var got = new Gdi32.PIXELFORMATDESCRIPTOR();
                Gdi32.DescribePixelFormat(hdc, pf, (uint)Marshal.SizeOf<Gdi32.PIXELFORMATDESCRIPTOR>(), ref got);
                if ((got.dwFlags & Gdi32.PFD_GENERIC_FORMAT) != 0 && (got.dwFlags & Gdi32.PFD_GENERIC_ACCELERATED) == 0)
                    throw new Exception("Only the software OpenGL 1.1 of Windows is available; a graphics driver with OpenGL 3.3 is needed.");
                if (!Gdi32.SetPixelFormat(hdc, pf, ref pfd)) throw new Exception("SetPixelFormat failed");
            }

            IntPtr legacy = wglCreateContext(hdc);
            if (legacy == IntPtr.Zero) throw new Exception("wglCreateContext failed");
            if (!wglMakeCurrent(hdc, legacy)) { wglDeleteContext(legacy); throw new Exception("wglMakeCurrent failed"); }

            var make = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int*, IntPtr>)(void*)Proc("wglCreateContextAttribsARB");
            if (make != null)
            {
                // 3.3, core profile
                int* attribs = stackalloc int[] { 0x2091, 3, 0x2092, 3, 0x9126, 1, 0 };
                IntPtr modern = make(hdc, IntPtr.Zero, attribs);
                if (modern != IntPtr.Zero && wglMakeCurrent(hdc, modern))
                {
                    wglDeleteContext(legacy);
                    return modern;
                }
                if (modern != IntPtr.Zero) wglDeleteContext(modern);
                wglMakeCurrent(hdc, legacy);
            }
            // The old kind of context still runs GLSL 3.30 where the driver has OpenGL 3.3.
            return legacy;
        }

        public static void SwapInterval(int interval)
        {
            var swap = (delegate* unmanaged[Stdcall]<int, int>)(void*)Proc("wglSwapIntervalEXT");
            if (swap != null) swap(interval);
        }

        public static void Destroy(IntPtr ctx)
        {
            wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
            if (ctx != IntPtr.Zero) wglDeleteContext(ctx);
        }
    }
}
