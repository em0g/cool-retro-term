// cool-retro-term for Windows: the start of the program and its command line (upstream's main.cpp).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using CoolRetroTerm.Native;
using CoolRetroTerm.Settings;
using CoolRetroTerm.UI;

namespace CoolRetroTerm
{
    internal static class Program
    {
        public static string Version =>
            Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.1.0";

        const string Usage =
            "Usage: cool-retro-term [--default-settings] [--workdir <dir>] [-p|--profile <prof>] [--fullscreen] [-h|--help] [-e <cmd>]\n" +
            "  --default-settings  Run cool-retro-term with the default settings\n" +
            "  --workdir <dir>     Change working directory to 'dir'\n" +
            "  -e <cmd>            Command to execute. This option will catch all following arguments, so use it as the last option.\n" +
            "  --fullscreen        Run cool-retro-term in fullscreen.\n" +
            "  -p|--profile <prof> Run cool-retro-term with the given profile.\n" +
            "  -h|--help           Print this help.\n" +
            "  -v|--version        Print the version.\n" +
            "  --verbose           Print additional information such as profiles and settings.\n" +
            "Testing:\n" +
            "  --size <w>x<h>      The size of the window, in logical pixels.\n" +
            "  --screenshot <png>  Save a picture of the screen after a few seconds, then quit.\n" +
            "  --screenshot-delay <ms>\n";

        [STAThread]
        static int Main(string[] args)
        {
            var o = new StartOptions();
            bool defaults = false, verbose = false;
            string profile = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string Next() => i + 1 < args.Length ? args[++i] : null;
                switch (a)
                {
                    case "-h": case "--help": case "/?":
                        Print(Usage);
                        return 0;
                    case "-v": case "--version":
                        Print("cool-retro-term " + Version + " (unofficial Windows port)\n");
                        return 0;
                    case "--default-settings": defaults = true; break;
                    case "--verbose": verbose = true; break;
                    case "--fullscreen": o.Fullscreen = true; break;
                    case "--workdir": o.WorkingDirectory = Next(); break;
                    case "-p": case "--profile": profile = Next(); break;
                    case "--program": o.CommandLine = Next(); break;
                    case "--screenshot": o.Screenshot = Next(); break;
                    case "--screenshot-delay":
                        if (int.TryParse(Next(), out int d)) o.ScreenshotDelay = d;
                        break;
                    case "--size":
                        {
                            var parts = (Next() ?? "").Split('x');
                            if (parts.Length == 2 && int.TryParse(parts[0], out int w) && int.TryParse(parts[1], out int h))
                                o.Size = new Size(w, h);
                            break;
                        }
                    case "-e":
                        {
                            var rest = args.Skip(i + 1).ToArray();
                            // one argument is a command line as it is; several are quoted and joined
                            if (rest.Length == 1) o.CommandLine = rest[0];
                            else if (rest.Length > 1) o.CommandLine = string.Join(" ", rest.Select(Session.Quote));
                            i = args.Length;
                            break;
                        }
                    default:
                        Log.Write("Unknown argument: " + a);
                        break;
                }
            }

            Log.Verbose = verbose;
            o.WorkingDirectory = WorkingDirectory(o.WorkingDirectory);

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetColorMode(SystemColorMode.System);
            Application.ThreadException += (s, e) => Fatal(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Unhandled: " + e.ExceptionObject);

            FontCatalog.Load();
            var settings = AppSettings.Current;
            settings.Load(defaults);
            if (profile != null)
            {
                var p = settings.Profiles.FirstOrDefault(x => string.Equals(x.Name, profile, StringComparison.OrdinalIgnoreCase));
                if (p != null) settings.LoadProfile(p.Json);
                else Log.Write("Warning: selected profile is not valid; ignoring it");
            }
            if (verbose) Log.Write("Settings: " + settings.Profile.ToJsonString());

            var manager = new WindowManager();
            var window = WindowManager.Open(o);
            if (o.Screenshot != null) ScreenshotTest(window, o);
            Application.Run(manager);

            if (o.Screenshot == null) settings.Save();
            return 0;
        }

        static string WorkingDirectory(string requested)
        {
            if (!string.IsNullOrEmpty(requested))
            {
                try
                {
                    string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(requested));
                    if (Directory.Exists(full)) return full;
                }
                catch { }
                Log.Write("No such folder: " + requested);
            }
            // upstream starts in the current folder; a program started from the Start menu
            // has its own folder or System32 there, so the home folder is taken instead
            string cwd = Environment.CurrentDirectory;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string exe = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            string sys = Environment.SystemDirectory;
            if (string.Equals(Path.TrimEndingDirectorySeparator(cwd), exe, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.TrimEndingDirectorySeparator(cwd), sys, StringComparison.OrdinalIgnoreCase))
                return home;
            return cwd;
        }

        static void ScreenshotTest(TerminalWindow window, StartOptions o)
        {
            var view = window.Current;
            view.Started += v =>
            {
                var timer = new Timer { Interval = Math.Max(100, o.ScreenshotDelay) };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    timer.Dispose();
                    view.RequestScreenshot(Path.GetFullPath(o.Screenshot), path =>
                    {
                        Log.Write("Screenshot: " + path);
                        try { window.BeginInvoke(new Action(window.Close)); } catch { }
                    });
                };
                timer.Start();
            };
        }

        static void Fatal(Exception e)
        {
            Log.Write("Error: " + e);
            MessageBox.Show(e.Message, "cool-retro-term", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        /// <summary>Writes to the console the program was started from, if there is one.</summary>
        static void Print(string text)
        {
            if (Kernel32.AttachConsole(-1))
            {
                try
                {
                    var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
                    stdout.Write("\n" + text);
                }
                catch { }
            }
            else
            {
                MessageBox.Show(text, "cool-retro-term");
            }
        }
    }
}
