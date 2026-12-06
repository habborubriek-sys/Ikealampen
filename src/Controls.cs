using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace IkeaLampen
{
    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(21, 23, 27);
        public static readonly Color Panel = Color.FromArgb(30, 33, 38);
        public static readonly Color Panel2 = Color.FromArgb(38, 42, 48);
        public static readonly Color Hover = Color.FromArgb(47, 52, 59);
        public static readonly Color Line = Color.FromArgb(48, 53, 61);
        public static readonly Color Text = Color.FromArgb(236, 238, 241);
        public static readonly Color Muted = Color.FromArgb(139, 146, 156);
        public static readonly Color Accent = Color.FromArgb(245, 185, 66);
        public static readonly Color Danger = Color.FromArgb(229, 103, 92);
        public static readonly Color Track = Color.FromArgb(58, 63, 71);

        public static float ScaleFactor = 1f;
        public static int S(int px) { return (int)Math.Round(px * ScaleFactor); }

        public static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font("Segoe UI", size, style, GraphicsUnit.Point);
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Kelvin(double k)
        {
            double t = k / 100, r, g, b;
            r = t <= 66 ? 255 : 329.7 * Math.Pow(t - 60, -0.1332);
            g = t <= 66 ? 99.47 * Math.Log(t) - 161.12 : 288.12 * Math.Pow(t - 60, -0.0755);
            b = t >= 66 ? 255 : t <= 19 ? 0 : 138.52 * Math.Log(t - 10) - 305.04;
            return Color.FromArgb(Clamp(r), Clamp(g), Clamp(b));
        }

        public static Color Hsl(double h, double s, double l)
        {
            h = ((h % 360) + 360) % 360 / 360.0;
            Func<double, double, double, double> f = (p, q, t) =>
            {
                if (t < 0) t += 1; if (t > 1) t -= 1;
                if (t < 1.0 / 6) return p + (q - p) * 6 * t;
                if (t < 0.5) return q;
                if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
                return p;
            };
            double qq = l < 0.5 ? l * (1 + s) : l + s - l * s, pp = 2 * l - qq;
            return Color.FromArgb(Clamp(f(pp, qq, h + 1.0 / 3) * 255), Clamp(f(pp, qq, h) * 255), Clamp(f(pp, qq, h - 1.0 / 3) * 255));
        }

        static int Clamp(double v) { return Math.Max(0, Math.Min(255, (int)Math.Round(v))); }
    }

    // Platte, donkere knop
    class FlatBtn : Button
    {
        public FlatBtn(string text, bool primary = false)
        {
            Text = text;
            FlatStyle = FlatStyle.Flat;
            UseVisualStyleBackColor = false;
            BackColor = primary ? Theme.Accent : Theme.Panel2;
            ForeColor = primary ? Color.FromArgb(27, 22, 8) : Theme.Text;
            FlatAppearance.BorderColor = primary ? Theme.Accent : Theme.Line;
            FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(250, 199, 95) : Theme.Hover;
            FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(230, 170, 50) : Theme.Line;
            Font = Theme.Font(9.5f, primary ? FontStyle.Bold : FontStyle.Regular);
            Cursor = Cursors.Hand;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(Theme.S(8), Theme.S(3), Theme.S(8), Theme.S(3));
            Margin = new Padding(Theme.S(4));
            TabStop = true;
        }
    }

    // Aan/uit-schakelaar
    class ToggleSwitch : Control
    {
        bool isChecked;
        public event EventHandler Toggled;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            Size = new Size(Theme.S(44), Theme.S(24));
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
        }

        public bool Checked { get { return isChecked; } set { if (isChecked != value) { isChecked = value; Invalidate(); } } }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Checked = !Checked;
            if (Toggled != null) Toggled(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Rounded(r, r.Height / 2))
            using (var b = new SolidBrush(isChecked ? Theme.Accent : Theme.Track)) g.FillPath(b, p);
            float d = Height - Theme.S(6);
            float x = isChecked ? Width - d - Theme.S(3) - 1 : Theme.S(3);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x, Theme.S(3), d, d);
        }
    }

    // Schuifregelaar met kleurverloop
    class GradientSlider : Control
    {
        public double Min = 0, Max = 100;
        double value;
        public Color[] Colors = { Theme.Track, Color.FromArgb(255, 242, 214) };
        bool dragging;

        public event Action<double> Changing;   // tijdens het slepen
        public event Action<double> Committed;  // bij loslaten

        public GradientSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            Height = Theme.S(22);
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
        }

        public bool Dragging { get { return dragging; } }

        public double Value
        {
            get { return value; }
            set { var v = Math.Max(Min, Math.Min(Max, value)); if (v != this.value) { this.value = v; Invalidate(); } }
        }

        float Pad { get { return Height / 2f; } }

        double FromX(int x)
        {
            float w = Width - 2 * Pad;
            double t = w <= 0 ? 0 : Math.Max(0, Math.Min(1, (x - Pad) / w));
            return Min + t * (Max - Min);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            dragging = true; Capture = true;
            Value = FromX(e.X); if (Changing != null) Changing(Value);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) return;
            var v = FromX(e.X);
            if (v != Value) { Value = v; if (Changing != null) Changing(Value); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging) return;
            dragging = false; Capture = false;
            if (Committed != null) Committed(Value);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var step = (Max - Min) / 20 * Math.Sign(e.Delta);
            Value = Value + step;
            if (Changing != null) Changing(Value);
            if (Committed != null) Committed(Value);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            float th = Theme.S(8);
            var track = new RectangleF(Pad - th / 2, (Height - th) / 2f, Width - 2 * Pad + th, th);
            if (track.Width > 2)
            {
                using (var p = Theme.Rounded(track, th / 2))
                using (var b = new LinearGradientBrush(new RectangleF(track.X - 1, track.Y, track.Width + 2, track.Height), Color.Black, Color.Black, 0f))
                {
                    var blend = new ColorBlend(Colors.Length);
                    for (int i = 0; i < Colors.Length; i++)
                    {
                        var c = Colors[i];
                        blend.Colors[i] = Enabled ? c : Color.FromArgb(110, c);
                        blend.Positions[i] = Colors.Length == 1 ? 0 : (float)i / (Colors.Length - 1);
                    }
                    b.InterpolationColors = blend;
                    g.FillPath(b, p);
                }
            }
            double t = Max > Min ? (Value - Min) / (Max - Min) : 0;
            float cx = Pad + (float)t * (Width - 2 * Pad);
            float r = Height / 2f - 2;
            using (var sh = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillEllipse(sh, cx - r, Height / 2f - r + 1, 2 * r, 2 * r);
            using (var b = new SolidBrush(Enabled ? Color.White : Color.FromArgb(150, 150, 150)))
                g.FillEllipse(b, cx - r, Height / 2f - r, 2 * r, 2 * r);
            using (var pen = new Pen(Theme.Bg, Theme.S(2))) g.DrawEllipse(pen, cx - r, Height / 2f - r, 2 * r, 2 * r);
        }
    }
}
