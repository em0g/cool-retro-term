// A program running in the terminal: the pseudo console and the emulator that reads it
// (upstream's QMLTermSession).
using System;
using System.IO;
using System.Text;
using CoolRetroTerm.Emulation;
using CoolRetroTerm.Pty;

namespace CoolRetroTerm
{
    internal sealed class Session : IDisposable
    {
        public readonly Terminal Terminal;
        PseudoConsole pty;
        readonly Decoder decoder = new UTF8Encoding(false).GetDecoder();
        char[] chars = new char[65536];

        /// <summary>The program wrote something; the picture needs drawing.</summary>
        public event Action Output;
        public event Action<uint> Finished;
        public event Action<string> TitleChanged;

        public string CommandLine { get; private set; }

        public Session(int cols, int rows)
        {
            Terminal = new Terminal(cols, rows);
            Terminal.Reply = s => pty?.Write(s);
            Terminal.TitleChanged = t => TitleChanged?.Invoke(t);
        }

        public void Start(string commandLine, string workingDirectory)
        {
            CommandLine = commandLine;
            Environment.SetEnvironmentVariable("TERM", "xterm-256color");
            Environment.SetEnvironmentVariable("COLORTERM", "truecolor");
            Environment.SetEnvironmentVariable("TERM_PROGRAM", "cool-retro-term");
            pty = PseudoConsole.Start(commandLine, workingDirectory, Terminal.Cols, Terminal.Rows);
            pty.Output += OnOutput;
            pty.Exited += code => Finished?.Invoke(code);
            pty.Run();
        }

        void OnOutput(byte[] data, int count)
        {
            if (Log.Verbose) DumpOutput(data, count);
            int need = decoder.GetCharCount(data, 0, count);
            if (need > chars.Length) chars = new char[need * 2];
            int n = decoder.GetChars(data, 0, count, chars, 0);
            lock (Terminal.Lock) Terminal.Feed(new ReadOnlySpan<char>(chars, 0, n));
            Output?.Invoke();
        }

        /// <summary>With --verbose, what the pseudo console sends is kept in %TEMP%\\cool-retro-term-pty.log.</summary>
        static void DumpOutput(byte[] data, int count)
        {
            try
            {
                lock (typeof(Session))
                    using (var f = new FileStream(Path.Combine(Path.GetTempPath(), "cool-retro-term-pty.log"), FileMode.Append))
                        f.Write(data, 0, count);
            }
            catch { }
        }

        public void Write(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            pty?.Write(text);
        }

        public void Resize(int cols, int rows)
        {
            lock (Terminal.Lock)
            {
                if (cols == Terminal.Cols && rows == Terminal.Rows) return;
                Terminal.Resize(cols, rows);
            }
            pty?.Resize(cols, rows);
        }

        public void Dispose()
        {
            pty?.Dispose();
            pty = null;
        }

        /// <summary>The program started when no command is given: PowerShell 7 if it is there, else Windows PowerShell, else cmd.</summary>
        public static string DefaultShell()
        {
            string pwsh = FindOnPath("pwsh.exe");
            if (pwsh != null) return Quote(pwsh) + " -NoLogo";
            string root = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
            string ps = Path.Combine(root, @"System32\WindowsPowerShell\v1.0\powershell.exe");
            if (File.Exists(ps)) return Quote(ps) + " -NoLogo";
            return Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
        }

        static string FindOnPath(string exe)
        {
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    string p = Path.Combine(dir.Trim().Trim('"'), exe);
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        public static string Quote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { backslashes++; continue; }
                if (c == '"') sb.Append('\\', backslashes * 2 + 1);
                else sb.Append('\\', backslashes);
                backslashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }
    }
}
