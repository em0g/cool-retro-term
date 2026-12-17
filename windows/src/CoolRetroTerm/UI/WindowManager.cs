// The windows of the program: it runs while one is open (upstream's main.qml creates
// windows with appRoot.createWindow, and quits with the last one).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using CoolRetroTerm.Settings;

namespace CoolRetroTerm.UI
{
    internal sealed class WindowManager : ApplicationContext
    {
        static WindowManager instance;
        readonly List<TerminalWindow> windows = new List<TerminalWindow>();
        SettingsForm settings;

        public WindowManager() { instance = this; }

        public static IReadOnlyList<TerminalWindow> Windows => instance.windows;

        public static TerminalWindow Open(StartOptions o)
        {
            var w = new TerminalWindow(o);
            instance.windows.Add(w);
            w.FormClosed += (s, e) =>
            {
                instance.windows.Remove(w);
                if (instance.windows.Count == 0)
                {
                    instance.settings?.Close();
                    instance.ExitThread();
                }
            };
            w.Show();
            return w;
        }

        public static void ShowSettings(IWin32Window owner)
        {
            if (instance.settings == null || instance.settings.IsDisposed)
            {
                instance.settings = new SettingsForm();
                instance.settings.Show();
            }
            else
            {
                if (instance.settings.WindowState == FormWindowState.Minimized) instance.settings.WindowState = FormWindowState.Normal;
                instance.settings.Activate();
            }
        }

        /// <summary>The program a new terminal runs: the custom command of the settings, or the shell.</summary>
        public static string DefaultCommand()
        {
            var s = AppSettings.Current;
            if (s.UseCustomCommand && !string.IsNullOrWhiteSpace(s.CustomCommand)) return s.CustomCommand.Trim();
            return Session.DefaultShell();
        }
    }

    internal static class AppIcon
    {
        static Icon icon;
        static Image image;

        public static Icon Icon
        {
            get
            {
                if (icon == null)
                {
                    using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icons.cool-retro-term.ico");
                    icon = s != null ? new Icon(s) : SystemIcons.Application;
                }
                return icon;
            }
        }

        public static Image Image
        {
            get
            {
                if (image == null)
                {
                    using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icons.cool-retro-term-256.png");
                    if (s != null)
                    {
                        var ms = new MemoryStream();
                        s.CopyTo(ms);
                        ms.Position = 0;
                        image = Image.FromStream(ms);
                    }
                }
                return image;
            }
        }
    }
}
