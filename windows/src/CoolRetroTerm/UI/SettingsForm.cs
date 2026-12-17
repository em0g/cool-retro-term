// The settings window, with upstream's four tabs: General, Terminal, Effects and Advanced
// (SettingsWindow.qml and its Settings*Tab.qml). Every change shows at once in the terminals.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using CoolRetroTerm.Native;
using CoolRetroTerm.Settings;

namespace CoolRetroTerm.UI
{
    /// <summary>A slider with its name and value, and a check box that turns it off (SimpleSlider and CheckableSlider).</summary>
    internal sealed class SliderRow
    {
        public readonly Label Name;
        public readonly CheckBox Check;
        public readonly TrackBar Bar;
        public readonly Label ValueLabel;
        readonly double min, max, step;
        readonly Func<double, string> format;
        bool setting;
        double lastNonZero;

        public event Action<double> Changed;

        public SliderRow(string name, double min, double max, double step, bool checkable, Func<double, string> format = null)
        {
            this.min = min;
            this.max = max;
            this.step = step;
            this.format = format ?? (v => Math.Round((v - min) / (max - min) * 100) + "%");
            Name = new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) };
            if (checkable)
            {
                Check = new CheckBox { Text = name, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) };
                Check.CheckedChanged += (s, e) =>
                {
                    Bar.Enabled = Check.Checked;
                    if (setting) return;
                    double v = Check.Checked ? (lastNonZero > 0 ? lastNonZero : (min + max) / 2) : 0;
                    Set(v);
                    Changed?.Invoke(v);
                };
            }
            int steps = (int)Math.Round((max - min) / step);
            Bar = new TrackBar
            {
                Minimum = 0,
                Maximum = steps,
                TickStyle = TickStyle.None,
                AutoSize = false,
                Height = 28,
                Dock = DockStyle.Fill,
                SmallChange = 1,
                LargeChange = Math.Max(1, steps / 10),
            };
            Bar.ValueChanged += (s, e) =>
            {
                double v = Value;
                ValueLabel.Text = this.format(v);
                if (v != 0) lastNonZero = v;
                if (!setting) Changed?.Invoke(v);
            };
            ValueLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3), MinimumSize = new Size(44, 0) };
        }

        public double Value
        {
            get => Math.Round(min + Bar.Value * step, 4);
            set => Set(value);
        }

        void Set(double v)
        {
            setting = true;
            try
            {
                if (v != 0) lastNonZero = v;
                Bar.Value = Math.Clamp((int)Math.Round((v - min) / step), Bar.Minimum, Bar.Maximum);
                ValueLabel.Text = format(Value);
                if (Check != null)
                {
                    Check.Checked = v != 0;
                    Bar.Enabled = Check.Checked;
                }
            }
            finally { setting = false; }
        }

        public bool Enabled
        {
            set
            {
                Bar.Enabled = value && (Check == null || Check.Checked);
                if (Check != null) Check.Enabled = value;
                Name.Enabled = value;
                ValueLabel.Enabled = value;
            }
        }

        public void AddTo(TableLayoutPanel t)
        {
            t.Controls.Add(Check != null ? Check : Name);
            t.Controls.Add(Bar);
            t.Controls.Add(ValueLabel);
        }
    }

    internal sealed class SettingsForm : Form
    {
        bool loading;
        readonly List<Action> refreshers = new List<Action>();

        // General
        ListBox profiles;
        Button loadButton, removeButton, exportButton;
        // Terminal
        RadioButton bundled, system;
        ComboBox rendering, fontName;
        string fontListKey;
        SliderRow saturation;
        // Advanced
        CheckBox useCustom;
        TextBox customCommand;

        public SettingsForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Settings";
            Icon = AppIcon.Icon;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(640, 640);
            MinimumSize = new Size(560, 520);
            ShowInTaskbar = true;
            Padding = new Padding(8);

            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(GeneralTab());
            tabs.TabPages.Add(TerminalTab());
            tabs.TabPages.Add(EffectsTab());
            tabs.TabPages.Add(AdvancedTab());
            Controls.Add(tabs);

            var close = new Button { Text = "Close", AutoSize = true, Anchor = AnchorStyles.Right };
            close.Click += (s, e) => Close();
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
            bottom.Controls.Add(close);
            Controls.Add(bottom);
            CancelButton = close;
            ResumeLayout(false);

            RefreshAll();
            AppSettings.Current.Changed += OnSettingsChanged;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Application.IsDarkModeEnabled) Dwm.UseDarkTitleBar(Handle);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            AppSettings.Current.Changed -= OnSettingsChanged;
            AppSettings.Current.Save();
            base.OnFormClosed(e);
        }

        void OnSettingsChanged()
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(RefreshAll)); }
            catch (InvalidOperationException) { }
        }

        void RefreshAll()
        {
            if (IsDisposed) return;
            loading = true;
            try { foreach (var r in refreshers) r(); }
            finally { loading = false; }
        }

        static void Change(Action<Profile> a) => AppSettings.Current.Update(a);
        static void ChangeGeneral(Action<AppSettings> a) => AppSettings.Current.UpdateGeneral(a);

        // ------------------------------------------------------------------ helpers

        static TableLayoutPanel Grid(int columns)
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = columns, Padding = new Padding(4) };
            return t;
        }

        static TableLayoutPanel SliderGrid()
        {
            var t = Grid(3);
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return t;
        }

        static GroupBox Group(string title, Control content)
        {
            var g = new GroupBox { Text = title, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 4, 8, 8) };
            content.Dock = DockStyle.Top;
            g.Controls.Add(content);
            return g;
        }

        static TabPage Page(string title, params Control[] groups)
        {
            var page = new TabPage(title) { Padding = new Padding(8), AutoScroll = true, UseVisualStyleBackColor = !Application.IsDarkModeEnabled };
            // docked to the top in reverse, so they read from the top down
            for (int i = groups.Length - 1; i >= 0; i--)
            {
                page.Controls.Add(groups[i]);
                if (i > 0) page.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
            }
            return page;
        }

        SliderRow ProfileSlider(TableLayoutPanel t, string name, Func<Profile, double> get, Action<Profile, double> set,
            double min = 0, double max = 1, double step = 0.01, bool checkable = false, Func<double, string> format = null)
        {
            var row = new SliderRow(name, min, max, step, checkable, format);
            row.AddTo(t);
            row.Changed += v => { if (!loading) Change(p => set(p, v)); };
            refreshers.Add(() => row.Value = get(AppSettings.Current.Profile));
            return row;
        }

        SliderRow GeneralSlider(TableLayoutPanel t, string name, Func<AppSettings, double> get, Action<AppSettings, double> set,
            double min, double max, double step, Func<double, string> format = null)
        {
            var row = new SliderRow(name, min, max, step, false, format);
            row.AddTo(t);
            row.Changed += v => { if (!loading) ChangeGeneral(s => set(s, v)); };
            refreshers.Add(() => row.Value = get(AppSettings.Current));
            return row;
        }

        Control ColorButton(string name, Func<Profile, string> get, Action<Profile, string> set)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(6) };
            var label = new Label { Text = name, AutoSize = true };
            var button = new Button { Width = 90, Height = 30, FlatStyle = FlatStyle.Flat, Text = "" };
            button.Click += (s, e) =>
            {
                using var dlg = new ColorDialog { Color = Rgb.ToColor(get(AppSettings.Current.Profile)), FullOpen = true, AnyColor = true };
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    string hex = Rgb.ToHex(dlg.Color);
                    Change(p => set(p, hex));
                }
            };
            refreshers.Add(() => button.BackColor = Rgb.ToColor(get(AppSettings.Current.Profile)));
            panel.Controls.Add(label);
            panel.Controls.Add(button);
            return panel;
        }

        // ------------------------------------------------------------------ General (SettingsGeneralTab.qml)

        TabPage GeneralTab()
        {
            var t = Grid(2);
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            profiles = new ListBox { Dock = DockStyle.Fill, Height = 190, IntegralHeight = false };
            profiles.DoubleClick += (s, e) => LoadSelected();
            profiles.SelectedIndexChanged += (s, e) => UpdateProfileButtons();
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill };
            Button B(string text, Action a)
            {
                var b = new Button { Text = text, Width = 100, Height = 30 };
                b.Click += (s, e) => a();
                buttons.Controls.Add(b);
                return b;
            }
            B("Save", SaveProfile);
            loadButton = B("Load", LoadSelected);
            removeButton = B("Remove", RemoveSelected);
            B("Import", ImportProfile);
            exportButton = B("Export", ExportSelected);
            t.Controls.Add(profiles);
            t.Controls.Add(buttons);
            refreshers.Add(FillProfiles);

            var screen = SliderGrid();
            ProfileSlider(screen, "Brightness", p => p.Brightness, (p, v) => p.Brightness = v);
            ProfileSlider(screen, "Contrast", p => p.Contrast, (p, v) => p.Contrast = v);
            ProfileSlider(screen, "Margin", p => p.Margin, (p, v) => p.Margin = v);
            ProfileSlider(screen, "Radius", p => p.ScreenRadius, (p, v) => p.ScreenRadius = v);
            ProfileSlider(screen, "Frame size", p => p.FrameSize, (p, v) => p.FrameSize = v);
            ProfileSlider(screen, "Opacity", p => p.WindowOpacity, (p, v) => p.WindowOpacity = v);

            return Page("General", Group("Profile", t), Group("Screen", screen));
        }

        void FillProfiles()
        {
            var selected = profiles.SelectedItem as ProfileItem;
            profiles.BeginUpdate();
            profiles.Items.Clear();
            foreach (var p in AppSettings.Current.Profiles) profiles.Items.Add(p);
            if (selected != null && profiles.Items.Contains(selected)) profiles.SelectedItem = selected;
            profiles.EndUpdate();
            UpdateProfileButtons();
        }

        void UpdateProfileButtons()
        {
            var p = profiles.SelectedItem as ProfileItem;
            loadButton.Enabled = p != null;
            removeButton.Enabled = p != null && !p.Builtin;
            exportButton.Enabled = p != null && !p.Builtin;
        }

        void LoadSelected()
        {
            if (profiles.SelectedItem is ProfileItem p) AppSettings.Current.LoadProfile(p.Json);
        }

        void SaveProfile()
        {
            string name = NameDialog.Ask(this, "Save new profile", "Name:");
            if (string.IsNullOrWhiteSpace(name)) return;
            AppSettings.Current.Profiles.Add(new ProfileItem { Name = name.Trim(), Json = AppSettings.Current.Profile.ToJson().ToJsonString(), Builtin = false });
            AppSettings.Current.Save();
            AppSettings.Current.NotifyProfilesChanged();
        }

        void RemoveSelected()
        {
            if (profiles.SelectedItem is not ProfileItem p || p.Builtin) return;
            AppSettings.Current.Profiles.Remove(p);
            AppSettings.Current.Save();
            AppSettings.Current.NotifyProfilesChanged();
        }

        void ImportProfile()
        {
            using var dlg = new OpenFileDialog { Filter = "Profiles (*.json)|*.json|All files (*.*)|*.*", Title = "Import profile" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var o = JsonNode.Parse(File.ReadAllText(dlg.FileName)) as JsonObject ?? throw new Exception("This is not a profile.");
                string name = (string)o["name"];
                if (string.IsNullOrEmpty(name)) throw new Exception("Profile doesn't have a name");
                int version = o["version"] != null ? (int)(double)o["version"] : 1;
                if (version != Profile.Version) throw new Exception("This profile is not supported on this version of CRT.");
                o.Remove("name");
                AppSettings.Current.Profiles.Add(new ProfileItem { Name = name, Json = o.ToJsonString(), Builtin = false });
                AppSettings.Current.Save();
                AppSettings.Current.NotifyProfilesChanged();
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, "File Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ExportSelected()
        {
            if (profiles.SelectedItem is not ProfileItem p) return;
            using var dlg = new SaveFileDialog { Filter = "Profiles (*.json)|*.json", Title = "Export profile", FileName = p.Name + ".json", AddExtension = true, DefaultExt = "json" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var o = JsonNode.Parse(p.Json) as JsonObject ?? new JsonObject();
                o["name"] = p.Name;
                o["version"] = Profile.Version;
                File.WriteAllText(dlg.FileName, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception e)
            {
                Log.Write("export: " + e.Message);
                MessageBox.Show(this, "There has been an error storing the file.", "File Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ------------------------------------------------------------------ Terminal (SettingsTerminalTab.qml)

        TabPage TerminalTab()
        {
            var font = Grid(3);
            font.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            font.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            font.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var sourcePanel = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            bundled = new RadioButton { Text = "Bundled", AutoSize = true };
            system = new RadioButton { Text = "System", AutoSize = true };
            sourcePanel.Controls.Add(bundled);
            sourcePanel.Controls.Add(system);
            bundled.CheckedChanged += (s, e) => { if (!loading && bundled.Checked) Change(p => p.FontSource = 0); };
            system.CheckedChanged += (s, e) => { if (!loading && system.Checked) Change(p => p.FontSource = 1); };
            AddRow(font, "Source", sourcePanel);

            rendering = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            rendering.Items.AddRange(new object[] { "Default", "Scanlines", "Pixels", "Sub-Pixels", "Modern" });
            rendering.SelectedIndexChanged += (s, e) => { if (!loading) Change(p => p.Rasterization = rendering.SelectedIndex); };
            AddRow(font, "Rendering", rendering);

            fontName = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, DisplayMember = "Text" };
            fontName.SelectedIndexChanged += (s, e) =>
            {
                if (loading || fontName.SelectedItem is not FontEntry f) return;
                Change(p =>
                {
                    if (!f.LowResolution && p.Rasterization != FontCatalog.ModernRasterization) p.Rasterization = FontCatalog.ModernRasterization;
                    if (f.LowResolution && p.Rasterization == FontCatalog.ModernRasterization) p.Rasterization = 0;
                    p.FontName = f.Name;
                });
            };
            AddRow(font, "Name", fontName);
            refreshers.Add(() =>
            {
                var p = AppSettings.Current.Profile;
                bundled.Checked = p.FontSource == 0;
                system.Checked = p.FontSource == 1;
                rendering.SelectedIndex = Math.Clamp(p.Rasterization, 0, 4);
                rendering.Enabled = p.FontSource == 0;
                string key = p.FontSource + "/" + p.Rasterization;
                if (key != fontListKey)
                {
                    // the list changes only with the source and the rendering
                    fontListKey = key;
                    var list = FontCatalog.Filtered(p.FontSource, p.Rasterization);
                    fontName.BeginUpdate();
                    fontName.Items.Clear();
                    foreach (var f in list) fontName.Items.Add(f);
                    fontName.EndUpdate();
                }
                fontName.SelectedItem = fontName.Items.Cast<FontEntry>().FirstOrDefault(f => f.Name == p.FontName);
            });

            GeneralSlider(font, "Scaling", s => s.FontScaling, (s, v) => s.FontScaling = v,
                AppSettings.MinimumFontScaling, AppSettings.MaximumFontScaling, 0.05, v => Math.Round(v * 100) + "%");
            ProfileSlider(font, "Font Width", p => p.FontWidth, (p, v) => p.FontWidth = v, 0.5, 1.5, 0.05, format: v => Math.Round(v * 100) + "%");
            ProfileSlider(font, "Line Spacing", p => p.LineSpacing, (p, v) => p.LineSpacing = v, 0, 1, 0.01, format: v => Math.Round(v * 100) + "%");

            var colors = SliderGrid();
            ProfileSlider(colors, "Chroma Color", p => p.ChromaColor, (p, v) => p.ChromaColor = v, checkable: true);
            saturation = ProfileSlider(colors, "Saturation Color", p => p.SaturationColor, (p, v) => p.SaturationColor = v, checkable: true);
            refreshers.Add(() => saturation.Enabled = AppSettings.Current.Profile.ChromaColor != 0);

            var swatches = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
            swatches.Controls.Add(ColorButton("Font", p => p.FontColor, (p, v) => p.FontColor = v));
            swatches.Controls.Add(ColorButton("Background", p => p.BackgroundColor, (p, v) => p.BackgroundColor = v));
            swatches.Controls.Add(ColorButton("Frame", p => p.FrameColor, (p, v) => p.FrameColor = v));
            var colorBox = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Top };
            colorBox.Controls.Add(colors);
            colorBox.Controls.Add(swatches);
            colors.Dock = DockStyle.Fill;

            return Page("Terminal", Group("Font", font), Group("Colors", colorBox));
        }

        static void AddRow(TableLayoutPanel t, string name, Control c)
        {
            t.Controls.Add(new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) });
            t.Controls.Add(c);
            t.SetColumnSpan(c, 2);
        }

        // ------------------------------------------------------------------ Effects (SettingsEffectsTab.qml)

        TabPage EffectsTab()
        {
            var t = SliderGrid();
            ProfileSlider(t, "Bloom", p => p.Bloom, (p, v) => p.Bloom = v, checkable: true);
            ProfileSlider(t, "BurnIn", p => p.BurnIn, (p, v) => p.BurnIn = v, checkable: true);
            ProfileSlider(t, "Static Noise", p => p.StaticNoise, (p, v) => p.StaticNoise = v, checkable: true);
            ProfileSlider(t, "Jitter", p => p.Jitter, (p, v) => p.Jitter = v, checkable: true);
            ProfileSlider(t, "Glow Line", p => p.GlowingLine, (p, v) => p.GlowingLine = v, checkable: true);
            ProfileSlider(t, "Screen Curvature", p => p.ScreenCurvature, (p, v) => p.ScreenCurvature = v, checkable: true);
            ProfileSlider(t, "Ambient Light", p => p.AmbientLight, (p, v) => p.AmbientLight = v, checkable: true);
            ProfileSlider(t, "Flickering", p => p.Flickering, (p, v) => p.Flickering = v, checkable: true);
            ProfileSlider(t, "Horizontal Sync", p => p.HorizontalSync, (p, v) => p.HorizontalSync = v, checkable: true);
            ProfileSlider(t, "RGB Shift", p => p.RgbShift, (p, v) => p.RgbShift = v, checkable: true);
            ProfileSlider(t, "Frame Shininess", p => p.FrameShininess, (p, v) => p.FrameShininess = v, checkable: true);
            return Page("Effects", Group("Effects", t));
        }

        // ------------------------------------------------------------------ Advanced (SettingsAdvancedTab.qml)

        TabPage AdvancedTab()
        {
            var misc = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Top };
            misc.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            useCustom = new CheckBox { Text = "Use custom command instead of shell at startup", AutoSize = true };
            customCommand = new TextBox { Dock = DockStyle.Fill, PlaceholderText = Session.DefaultShell() };
            useCustom.CheckedChanged += (s, e) =>
            {
                customCommand.Enabled = useCustom.Checked;
                if (!loading) ChangeGeneral(a => a.UseCustomCommand = useCustom.Checked);
            };
            customCommand.Leave += (s, e) => { if (!loading) ChangeGeneral(a => a.CustomCommand = customCommand.Text); };
            customCommand.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { ChangeGeneral(a => a.CustomCommand = customCommand.Text); e.SuppressKeyPress = true; }
            };
            var blinking = new CheckBox { Text = "Blinking Cursor", AutoSize = true };
            blinking.CheckedChanged += (s, e) => { if (!loading) Change(p => p.BlinkingCursor = blinking.Checked); };
            var showSize = new CheckBox { Text = "Show terminal size when resizing", AutoSize = true };
            showSize.CheckedChanged += (s, e) => { if (!loading) ChangeGeneral(a => a.ShowTerminalSize = showSize.Checked); };
            misc.Controls.Add(useCustom);
            misc.Controls.Add(customCommand);
            misc.Controls.Add(blinking);
            misc.Controls.Add(showSize);
            refreshers.Add(() =>
            {
                var a = AppSettings.Current;
                useCustom.Checked = a.UseCustomCommand;
                customCommand.Enabled = a.UseCustomCommand;
                if (!customCommand.Focused) customCommand.Text = a.CustomCommand;
                blinking.Checked = a.Profile.BlinkingCursor;
                showSize.Checked = a.ShowTerminalSize;
            });

            var perf = SliderGrid();
            // "Effects FPS": the slider goes from 5 to 1 frames skipped; upstream shows 100 / skip %
            var fps = new SliderRow("Effects FPS", 0, 4, 1, false, v => Math.Round(100.0 / (5 - v)) + "%");
            fps.AddTo(perf);
            fps.Changed += v => { if (!loading) ChangeGeneral(a => a.EffectsFrameSkip = (int)(5 - Math.Round(v))); };
            refreshers.Add(() => fps.Value = 5 - Math.Clamp(AppSettings.Current.EffectsFrameSkip, 1, 5));
            GeneralSlider(perf, "Texture Quality", a => a.WindowScaling, (a, v) => a.WindowScaling = v, 0.25, 1, 0.05, v => Math.Round(v * 100) + "%");
            GeneralSlider(perf, "Bloom Quality", a => a.BloomQuality, (a, v) => a.BloomQuality = v, 0.25, 1, 0.05, v => Math.Round(v * 100) + "%");
            GeneralSlider(perf, "BurnIn Quality", a => a.BurnInQuality, (a, v) => a.BurnInQuality = v, 0.25, 1, 0.05, v => Math.Round(v * 100) + "%");

            return Page("Advanced", Group("Miscellaneous", misc), Group("Performance", perf));
        }
    }

    /// <summary>Asks for a name (InsertNameDialog.qml).</summary>
    internal static class NameDialog
    {
        public static string Ask(IWin32Window owner, string title, string prompt)
        {
            using var f = new Form
            {
                Text = title,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent,
                AutoScaleDimensions = new SizeF(96F, 96F),
                AutoScaleMode = AutoScaleMode.Dpi,
                ClientSize = new Size(360, 110),
            };
            var label = new Label { Text = prompt, Left = 12, Top = 12, AutoSize = true };
            var box = new TextBox { Left = 12, Top = 34, Width = 336 };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 192, Top = 70, Width = 75 };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 273, Top = 70, Width = 75 };
            f.Controls.AddRange(new Control[] { label, box, ok, cancel });
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
        }
    }
}
