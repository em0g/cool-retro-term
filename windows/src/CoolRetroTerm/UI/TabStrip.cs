// The row of tabs above the terminals, shown when a window has more than one
// (upstream's TerminalTabs.qml: a TabBar with a close button on each tab and a "+" button).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CoolRetroTerm.UI
{
    internal sealed class TabStrip : Control
    {
        readonly List<string> titles = new List<string>();
        int current, hover = -1, hoverClose = -1;
        bool hoverAdd;

        public event Action<int> TabSelected;
        public event Action<int> TabClosing;
        public event Action AddClicked;

        static readonly Color Back = Color.FromArgb(24, 24, 24);
        static readonly Color Active = Color.FromArgb(52, 52, 52);
        static readonly Color Hover = Color.FromArgb(38, 38, 38);
        static readonly Color Line = Color.FromArgb(70, 70, 70);
        static readonly Color TextColor = Color.FromArgb(225, 225, 225);
        static readonly Color Dim = Color.FromArgb(150, 150, 150);

        public TabStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            BackColor = Back;
            Font = SystemFonts.MessageBoxFont;
            UpdateHeight();
        }

        void UpdateHeight() => Height = (int)Math.Round(30 * DeviceDpi / 96.0);

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            UpdateHeight();
        }

        public void SetTabs(IReadOnlyList<string> list, int selected)
        {
            titles.Clear();
            titles.AddRange(list);
            current = selected;
            Invalidate();
        }

        int Pad => (int)Math.Round(6 * DeviceDpi / 96.0);
        int AddWidth => Height;

        Rectangle TabRect(int i)
        {
            int n = Math.Max(1, titles.Count);
            int w = (Width - AddWidth) / n;
            return new Rectangle(i * w, 0, i == n - 1 ? Width - AddWidth - i * w : w, Height);
        }

        Rectangle CloseRect(int i)
        {
            var r = TabRect(i);
            int s = Height - 2 * Pad;
            return new Rectangle(r.Right - Pad - s, Pad, s, s);
        }

        Rectangle AddRect => new Rectangle(Width - AddWidth, 0, AddWidth, Height);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Back);
            for (int i = 0; i < titles.Count; i++)
            {
                var r = TabRect(i);
                if (i == current || i == hover)
                    using (var b = new SolidBrush(i == current ? Active : Hover)) g.FillRectangle(b, r);
                if (i > 0)
                    using (var p = new Pen(Line)) g.DrawLine(p, r.Left, r.Top + Pad, r.Left, r.Bottom - Pad);

                var cr = CloseRect(i);
                if (i == hoverClose)
                    using (var b = new SolidBrush(Color.FromArgb(80, 80, 80))) g.FillRectangle(b, cr);
                TextRenderer.DrawText(g, "×", Font, cr, i == current ? TextColor : Dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

                var tr = new Rectangle(r.Left + Pad * 2, r.Top, cr.Left - r.Left - Pad * 3, r.Height);
                string title = string.IsNullOrEmpty(titles[i]) ? "cool-retro-term" : titles[i];
                TextRenderer.DrawText(g, title, Font, tr, i == current ? TextColor : Dim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
            var ar = AddRect;
            if (hoverAdd) using (var b = new SolidBrush(Hover)) g.FillRectangle(b, ar);
            TextRenderer.DrawText(g, "+", Font, ar, TextColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (var p = new Pen(Line)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = -1, hc = -1;
            for (int i = 0; i < titles.Count; i++)
            {
                if (TabRect(i).Contains(e.Location)) h = i;
                if (CloseRect(i).Contains(e.Location)) hc = i;
            }
            bool ha = AddRect.Contains(e.Location);
            if (h != hover || hc != hoverClose || ha != hoverAdd)
            {
                hover = h; hoverClose = hc; hoverAdd = ha;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = hoverClose = -1;
            hoverAdd = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (AddRect.Contains(e.Location))
            {
                if (e.Button == MouseButtons.Left) AddClicked?.Invoke();
                return;
            }
            for (int i = 0; i < titles.Count; i++)
            {
                if (!TabRect(i).Contains(e.Location)) continue;
                if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && CloseRect(i).Contains(e.Location)))
                    TabClosing?.Invoke(i);
                else if (e.Button == MouseButtons.Left)
                    TabSelected?.Invoke(i);
                return;
            }
        }
    }
}
