// A window of the terminal with its tabs (upstream's TerminalWindow.qml and TerminalTabs.qml).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CoolRetroTerm.Native;
using CoolRetroTerm.Settings;

namespace CoolRetroTerm.UI
{
    internal sealed class StartOptions
    {
        public string CommandLine;          // null: the shell
        public string WorkingDirectory;
        public bool Fullscreen;
        public string Screenshot;           // test mode: save the screen to this file and quit
        public int ScreenshotDelay = 4000;
        public Size? Size;                  // logical pixels

        public StartOptions ForNewWindow() => new StartOptions
        {
            CommandLine = CommandLine,
            WorkingDirectory = WorkingDirectory,
        };
    }

    internal sealed class TerminalWindow : Form
    {
        readonly StartOptions options;
        readonly TabStrip strip = new TabStrip { Dock = DockStyle.Top, Visible = false };
        readonly Panel host = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
        readonly List<TerminalView> views = new List<TerminalView>();
        int current = -1;
        ContextMenuStrip menu;

        bool fullscreen;
        Rectangle restoreBounds;
        FormWindowState restoreState;

        public TerminalWindow(StartOptions o)
        {
            options = o;
            Text = "cool-retro-term";
            Icon = AppIcon.Icon;
            BackColor = Color.Black;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.WindowsDefaultLocation;
            var size = o.Size ?? new Size(1024, 768);
            ClientSize = LogicalToDeviceUnits(size);
            MinimumSize = SizeFromClientSize(LogicalToDeviceUnits(new Size(320, 240)));

            Controls.Add(host);
            Controls.Add(strip);
            strip.TabSelected += SelectTab;
            strip.TabClosing += i => { if (i < views.Count) CloseTab(views[i]); };
            strip.AddClicked += () => AddTab();

            AppSettings.Current.Changed += OnSettingsChanged;
            ApplyOpacity();
            AddTab();
        }

        public IReadOnlyList<TerminalView> Views => views;
        public TerminalView Current => current >= 0 && current < views.Count ? views[current] : null;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Dwm.UseDarkTitleBar(Handle);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (options.Fullscreen) ToggleFullscreen();
            Current?.Focus();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            Current?.Focus();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            AppSettings.Current.Changed -= OnSettingsChanged;
            menu?.Dispose();
            base.OnFormClosed(e);
        }

        void OnSettingsChanged()
        {
            try { if (IsHandleCreated) BeginInvoke(new Action(ApplyOpacity)); }
            catch (InvalidOperationException) { }
        }

        void ApplyOpacity()
        {
            // TerminalContainer.qml: opacity: appSettings.windowOpacity * 0.3 + 0.7
            double opacity = Math.Clamp(AppSettings.Current.Profile.WindowOpacity, 0, 1) * 0.3 + 0.7;
            if (Math.Abs(Opacity - opacity) > 0.001) Opacity = opacity;
        }

        // ------------------------------------------------------------------ tabs

        public TerminalView AddTab()
        {
            string command = options.CommandLine ?? WindowManager.DefaultCommand();
            var v = new TerminalView(command, options.WorkingDirectory) { Dock = DockStyle.Fill, Visible = false };
            v.TitleChanged += _ => UpdateTitles();
            v.Finished += CloseTab;
            v.MenuRequested += ShowMenu;
            v.Command = Execute;
            v.KeepOnExit = options.Screenshot != null;
            host.Controls.Add(v);
            views.Add(v);
            SelectTab(views.Count - 1);
            return v;
        }

        void SelectTab(int index)
        {
            if (index < 0 || index >= views.Count) return;
            current = index;
            // the new one is shown before the old one is hidden, so the window never shows nothing
            views[index].Visible = true;
            for (int i = 0; i < views.Count; i++)
                if (i != index) views[i].Visible = false;
            strip.Visible = views.Count > 1;
            UpdateTitles();
            if (ContainsFocus || Form.ActiveForm == this) views[index].Focus();
        }

        void CloseTab(TerminalView v)
        {
            int i = views.IndexOf(v);
            if (i < 0) return;
            if (views.Count == 1)
            {
                Close();
                return;
            }
            views.RemoveAt(i);
            host.Controls.Remove(v);
            v.Dispose();
            SelectTab(Math.Min(current >= i && current > 0 ? current - 1 : current, views.Count - 1));
        }

        void UpdateTitles()
        {
            strip.SetTabs(views.Select(v => v.Title).ToList(), current);
            string title = Current?.Title;
            Text = string.IsNullOrEmpty(title) ? "cool-retro-term" : title;
        }

        // ------------------------------------------------------------------ actions

        bool Execute(AppCommand c, int arg)
        {
            switch (c)
            {
                case AppCommand.NewWindow: WindowManager.Open(options.ForNewWindow()); return true;
                case AppCommand.NewTab: AddTab(); return true;
                case AppCommand.CloseTab: if (Current != null) CloseTab(Current); return true;
                case AppCommand.Quit: Close(); return true;
                case AppCommand.Fullscreen: ToggleFullscreen(); return true;
                case AppCommand.ZoomIn: AppSettings.Current.ZoomIn(); return true;
                case AppCommand.ZoomOut: AppSettings.Current.ZoomOut(); return true;
                case AppCommand.Settings: WindowManager.ShowSettings(this); return true;
                case AppCommand.SelectTab:
                    if (views.Count < 2 || arg >= views.Count) return false;
                    SelectTab(arg);
                    return true;
            }
            return false;
        }

        public bool IsFullscreen => fullscreen;

        public void ToggleFullscreen()
        {
            if (!fullscreen)
            {
                restoreState = WindowState;
                if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
                restoreBounds = Bounds;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.FromControl(this).Bounds;
                fullscreen = true;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = restoreBounds;
                WindowState = restoreState;
                fullscreen = false;
                Dwm.UseDarkTitleBar(Handle);
            }
        }

        // ------------------------------------------------------------------ the context menu (FullContextMenu.qml)

        void ShowMenu(TerminalView v, Point p)
        {
            menu?.Dispose();
            menu = new ContextMenuStrip();
            var items = menu.Items;

            ToolStripMenuItem Item(string text, string keys, Action a, bool enabled = true)
            {
                var it = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys, Enabled = enabled };
                it.Click += (s, e) => a();
                return it;
            }

            bool selection = v.HasSelection;
            items.Add(Item("Copy", "Ctrl+Shift+C", v.Copy, selection));
            items.Add(Item("Paste", "Ctrl+Shift+V", v.Paste));
            items.Add(Item("Settings", null, () => WindowManager.ShowSettings(this)));

            var file = new ToolStripMenuItem("File");
            file.DropDownItems.Add(Item("New Window", "Ctrl+Shift+N", () => Execute(AppCommand.NewWindow, 0)));
            file.DropDownItems.Add(Item("New Tab", "Ctrl+Shift+T", () => AddTab()));
            file.DropDownItems.Add(Item("Close Tab", "Ctrl+Shift+W", () => CloseTab(v)));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("Quit", "Ctrl+Shift+Q", Close));
            items.Add(file);

            var edit = new ToolStripMenuItem("Edit");
            edit.DropDownItems.Add(Item("Copy", "Ctrl+Shift+C", v.Copy, selection));
            edit.DropDownItems.Add(Item("Paste", "Ctrl+Shift+V", v.Paste));
            edit.DropDownItems.Add(Item("Select All", null, v.SelectAll));
            edit.DropDownItems.Add(new ToolStripSeparator());
            edit.DropDownItems.Add(Item("Settings", null, () => WindowManager.ShowSettings(this)));
            items.Add(edit);

            var view = new ToolStripMenuItem("View");
            var fs = Item("Fullscreen", "F11", ToggleFullscreen);
            fs.Checked = fullscreen;
            view.DropDownItems.Add(fs);
            view.DropDownItems.Add(Item("Zoom In", "Ctrl++", AppSettings.Current.ZoomIn));
            view.DropDownItems.Add(Item("Zoom Out", "Ctrl+-", AppSettings.Current.ZoomOut));
            items.Add(view);

            var profiles = new ToolStripMenuItem("Profiles");
            foreach (var pi in AppSettings.Current.Profiles.ToList())
            {
                var json = pi.Json;
                profiles.DropDownItems.Add(Item(pi.Name, null, () => AppSettings.Current.LoadProfile(json)));
            }
            items.Add(profiles);

            var help = new ToolStripMenuItem("Help");
            help.DropDownItems.Add(Item("About", null, () => AboutForm.ShowAbout(this)));
            items.Add(help);

            menu.Closed += (s, e) => v.Focus();
            menu.Show(v, p);
        }
    }
}
