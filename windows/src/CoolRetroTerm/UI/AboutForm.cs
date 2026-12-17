// The About window (upstream's AboutDialog.qml), which also says that this is an unofficial port.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using CoolRetroTerm.Native;

namespace CoolRetroTerm.UI
{
    internal sealed class AboutForm : Form
    {
        static AboutForm open;

        const string LicenseText =
            "Copyright (c) 2013-2025 Filippo Scognamiglio <flscogna@gmail.com>\r\n\r\n" +
            "https://github.com/Swordfish90/cool-retro-term\r\n\r\n" +
            "cool-retro-term is free software: you can redistribute it and/or modify " +
            "it under the terms of the GNU General Public License as published by " +
            "the Free Software Foundation, either version 3 of the License, or " +
            "(at your option) any later version.\r\n\r\n" +
            "This program is distributed in the hope that it will be useful, " +
            "but WITHOUT ANY WARRANTY; without even the implied warranty of " +
            "MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the " +
            "GNU General Public License for more details.\r\n\r\n" +
            "You should have received a copy of the GNU General Public License " +
            "along with this program.  If not, see <http://www.gnu.org/licenses/>.\r\n\r\n" +
            "This Windows port reuses cool-retro-term's shaders, profiles, fonts and images, and is " +
            "released under the same license. The bundled fonts keep their own licenses, which are in " +
            "the fonts folder next to the program.";

        public static void ShowAbout(IWin32Window owner)
        {
            if (open != null && !open.IsDisposed) { open.Activate(); return; }
            open = new AboutForm();
            open.Show();
        }

        AboutForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "About";
            Icon = AppIcon.Icon;
            ClientSize = new Size(600, 440);
            MinimumSize = new Size(420, 360);
            StartPosition = FormStartPosition.CenterScreen;
            Padding = new Padding(15);

            var title = new Label
            {
                Text = "cool-retro-term",
                Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 18, FontStyle.Bold),
                Dock = DockStyle.Top,
                Height = 44,
                TextAlign = ContentAlignment.MiddleCenter,
            };

            var picture = new PictureBox { Image = AppIcon.Image, SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill };
            var info = new LinkLabel
            {
                Dock = DockStyle.Bottom,
                Height = 110,
                TextAlign = ContentAlignment.MiddleCenter,
                Text = Program.Version + " (unofficial Windows port)\n" +
                       "Author: Filippo Scognamiglio\n" +
                       "Email: flscogna@gmail.com\n" +
                       "Source: https://github.com/Swordfish90/cool-retro-term\n",
            };
            string url = "https://github.com/Swordfish90/cool-retro-term";
            info.Links.Add(info.Text.IndexOf(url, StringComparison.Ordinal), url.Length, url);
            info.LinkClicked += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo((string)e.Link.LinkData) { UseShellExecute = true }); } catch { }
            };
            var main = new Panel { Dock = DockStyle.Fill };
            main.Controls.Add(picture);
            main.Controls.Add(info);

            var license = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                Text = LicenseText,
                Visible = false,
            };

            var licenseButton = new Button { Text = "License", AutoSize = true, Dock = DockStyle.Left };
            licenseButton.Click += (s, e) =>
            {
                license.Visible = !license.Visible;
                main.Visible = !license.Visible;
            };
            var close = new Button { Text = "Close", AutoSize = true, Dock = DockStyle.Right };
            close.Click += (s, e) => Close();
            var buttons = new Panel { Dock = DockStyle.Bottom, Height = 34 };
            buttons.Controls.Add(licenseButton);
            buttons.Controls.Add(close);
            CancelButton = close;

            Controls.Add(main);
            Controls.Add(license);
            Controls.Add(buttons);
            Controls.Add(title);
            ResumeLayout(false);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (Application.IsDarkModeEnabled) Dwm.UseDarkTitleBar(Handle);
        }
    }
}
