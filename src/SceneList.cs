using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace IkeaLampen
{
    // ------------------------------------------------------------------
    // Verticale lijst met scèneknoppen.
    //  - klikken = scène starten
    //  - slepen (vasthouden en omhoog/omlaag schuiven) = volgorde aanpassen
    //  - rechtsklik = Omhoog / Omlaag / Bovenaan / Onderaan
    // ------------------------------------------------------------------
    class SceneList : Control
    {
        List<Scene> items = new List<Scene>();
        HashSet<string> active = new HashSet<string>();
        public event Action<Scene> SceneClicked;
        public event Action<List<string>> OrderChanged;

        int hover = -1, pressed = -1, dragIndex = -1, dropIndex = -1;
        int pressY, dragOffset, dragY;
        bool dragging;
        string flashId; DateTime flashUntil;
        readonly Timer flashTimer = new Timer { Interval = 60 };
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        int menuIndex = -1;

        int ItemH { get { return Theme.S(42); } }
        int Gap { get { return Theme.S(6); } }

        public SceneList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Bg;
            Font = Theme.Font(10f);
            flashTimer.Tick += (s, e) => { if (DateTime.UtcNow > flashUntil) { flashTimer.Stop(); flashId = null; } Invalidate(); };

            menu.Items.Add("Omhoog", null, (s, e) => MoveItem(menuIndex, menuIndex - 1));
            menu.Items.Add("Omlaag", null, (s, e) => MoveItem(menuIndex, menuIndex + 1));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Bovenaan", null, (s, e) => MoveItem(menuIndex, 0));
            menu.Items.Add("Onderaan", null, (s, e) => MoveItem(menuIndex, items.Count - 1));
            menu.Opening += (s, e) =>
            {
                if (menuIndex < 0) { e.Cancel = true; return; }
                menu.Items[0].Enabled = menu.Items[3].Enabled = menuIndex > 0;
                menu.Items[1].Enabled = menu.Items[4].Enabled = menuIndex < items.Count - 1;
            };
        }

        public void SetScenes(List<Scene> scenes)
        {
            if (dragging) return;
            items = scenes.ToList();
            Height = PreferredHeight;
            Invalidate();
        }

        public void SetActive(IEnumerable<string> ids)
        {
            var n = new HashSet<string>(ids);
            if (n.SetEquals(active)) return;
            active = n; Invalidate();
        }

        public bool IsActive(string id) { return active.Contains(id); }

        public int PreferredHeight { get { return Math.Max(1, items.Count * (ItemH + Gap)); } }

        public void Flash(string sceneId)
        {
            flashId = sceneId; flashUntil = DateTime.UtcNow.AddMilliseconds(700);
            flashTimer.Start(); Invalidate();
        }

        int IndexAt(int y)
        {
            if (y < 0) return -1;
            int i = y / (ItemH + Gap);
            return i < items.Count && y - i * (ItemH + Gap) < ItemH ? i : -1;
        }

        Rectangle ItemRect(int i) { return new Rectangle(0, i * (ItemH + Gap), Width - 1, ItemH); }

        void MoveItem(int from, int to)
        {
            if (from < 0 || from >= items.Count) return;
            to = Math.Max(0, Math.Min(items.Count - 1, to));
            if (from == to) return;
            var it = items[from]; items.RemoveAt(from); items.Insert(to, it);
            Invalidate();
            if (OrderChanged != null) OrderChanged(items.Select(x => x.Id).ToList());
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            int i = IndexAt(e.Y);
            if (e.Button == MouseButtons.Right) { menuIndex = i; return; }
            if (e.Button != MouseButtons.Left || i < 0) return;
            pressed = i; pressY = e.Y; dragOffset = e.Y - ItemRect(i).Y;
            Capture = true; Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (pressed >= 0)
            {
                if (!dragging && Math.Abs(e.Y - pressY) > Theme.S(6)) { dragging = true; dragIndex = pressed; Cursor = Cursors.SizeNS; }
                if (dragging)
                {
                    dragY = Math.Max(0, Math.Min(Height - ItemH, e.Y - dragOffset));
                    dropIndex = Math.Max(0, Math.Min(items.Count - 1, (dragY + ItemH / 2) / (ItemH + Gap)));
                    Invalidate();
                }
                return;
            }
            int h = IndexAt(e.Y);
            if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { if (menuIndex >= 0) menu.Show(this, e.Location); return; }
            if (pressed < 0) return;
            Capture = false;
            if (dragging)
            {
                int from = dragIndex, to = dropIndex;
                dragging = false; dragIndex = dropIndex = -1; pressed = -1; Cursor = Cursors.Hand;
                MoveItem(from, to);
                Invalidate();
                return;
            }
            int i = pressed; pressed = -1; Invalidate();
            if (i == IndexAt(e.Y) && SceneClicked != null) SceneClicked(items[i]);
        }

        protected override void OnMouseLeave(EventArgs e) { if (!dragging) { hover = -1; Invalidate(); } base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            // Tijdens slepen: de andere items schuiven op om ruimte te maken
            var order = Enumerable.Range(0, items.Count).ToList();
            if (dragging) { order.Remove(dragIndex); order.Insert(dropIndex, dragIndex); }
            for (int slot = 0; slot < order.Count; slot++)
            {
                int i = order[slot];
                if (dragging && i == dragIndex) continue;
                DrawItem(g, items[i], ItemRect(slot), i == hover && !dragging, i == pressed && !dragging, false);
            }
            if (dragging)
            {
                var r = ItemRect(0); r.Y = dragY;
                DrawItem(g, items[dragIndex], r, true, false, true);
            }
        }

        void DrawItem(Graphics g, Scene s, Rectangle r, bool hot, bool down, bool lifted)
        {
            bool on = active.Contains(s.Id);
            bool flash = s.Id == flashId || on;
            var fill = on ? (down ? Color.FromArgb(225, 165, 45) : hot ? Color.FromArgb(250, 199, 95) : Theme.Accent)
                     : s.Id == flashId ? Theme.Accent : down ? Theme.Line : hot ? Theme.Hover : Theme.Panel2;
            using (var path = Theme.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Theme.S(10)))
            {
                if (lifted)
                    using (var sh = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                    using (var sp = Theme.Rounded(new RectangleF(r.X + 2, r.Y + 4, r.Width - 1, r.Height - 1), Theme.S(10)))
                        g.FillPath(sh, sp);
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(lifted ? Theme.Accent : on ? Theme.Accent : Theme.Line, lifted ? 2 : 1)) g.DrawPath(p, path);
            }

            // sleepgreep (6 puntjes) rechts
            int gx = r.Right - Theme.S(20), gy = r.Y + r.Height / 2 - Theme.S(6);
            using (var b = new SolidBrush(flash ? Color.FromArgb(120, 27, 22, 8) : Color.FromArgb(hot ? 150 : 90, Theme.Muted)))
                for (int row = 0; row < 3; row++)
                    for (int col = 0; col < 2; col++)
                        g.FillEllipse(b, gx + col * Theme.S(5), gy + row * Theme.S(5), Theme.S(3), Theme.S(3));

            var textRect = new Rectangle(r.X + Theme.S(14), r.Y, r.Width - Theme.S(44), r.Height);
            TextRenderer.DrawText(g, s.Name, Font, textRect, flash ? Color.FromArgb(27, 22, 8) : Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
