using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace IkeaLampen
{
    class MainForm : Form
    {
        Config config;
        HubClient hub;

        readonly Panel header, scroll;
        readonly Panel side, sideScroll, sideButtons;
        readonly SceneList sceneList;
        readonly Label sideTitle, sideHint, title;
        readonly FlatBtn viewBtn, sideAllOn, sideAllOff;
        readonly ToolStripMenuItem topMostItem;
        readonly Panel updateBar;
        readonly Label updateLabel;
        readonly FlatBtn updateNow, updateLater;
        readonly System.Windows.Forms.Timer updateTimer;
        Updater.Release pendingUpdate;
        bool updating;
        readonly Label statusLabel;
        readonly FlatBtn allOn, allOff, menuBtn;
        readonly SetupView setup;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip trayMenu, settingsMenu;
        readonly ToolStripMenuItem trayScenes, autostartItem, autostartItem2;
        readonly System.Windows.Forms.Timer poll, statusTimer;

        readonly List<RoomSection> sections = new List<RoomSection>();
        string structure = "";
        List<Scene> scenes = new List<Scene>();
        int refreshing;
        bool exiting;

        public MainForm(bool demo)
        {
            
            config = Config.Load();

            Text = "IKEA Lampen";
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Font(9.5f);
            Icon = AppIcon.Make(32);
            MinimumSize = new Size(Theme.S(380), Theme.S(400));
            Size = new Size(Theme.S(980), Theme.S(760));
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;

            // ---------- kopbalk ----------
            header = new Panel { Dock = DockStyle.Top, Height = Theme.S(60), BackColor = Theme.Bg, Padding = new Padding(Theme.S(20), 0, Theme.S(20), 0) };
            header.Paint += (s, e) => { using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1); };
            title = new Label { Text = "IKEA Lampen" + (demo ? "   ·  DEMO" : ""), AutoSize = true, ForeColor = Theme.Text,
                                    Font = Theme.Font(13f, FontStyle.Bold) };
            var logo = new PictureBox { Image = AppIcon.Bitmap(Theme.S(26)), SizeMode = PictureBoxSizeMode.AutoSize };
            menuBtn = new FlatBtn("⚙"); allOff = new FlatBtn("Alles uit"); allOn = new FlatBtn("Alles aan");
            viewBtn = new FlatBtn("Alleen scènes");
            header.Controls.AddRange(new Control[] { logo, title, allOn, allOff, viewBtn, menuBtn });
            EventHandler place = (s, e) =>
            {
                logo.Location = new Point(Theme.S(20), (header.Height - logo.Height) / 2);
                title.Location = new Point(logo.Right + Theme.S(10), (header.Height - title.Height) / 2);
                int x = header.Width - Theme.S(20);
                foreach (var b in new Control[] { menuBtn, viewBtn, allOff, allOn })
                {
                    if (!b.Visible) continue;
                    x -= b.Width;
                    b.Location = new Point(x, (header.Height - b.Height) / 2);
                    x -= Theme.S(8);
                }
            };
            header.Resize += place;
            allOn.SizeChanged += place; allOff.SizeChanged += place; menuBtn.SizeChanged += place; viewBtn.SizeChanged += place;
            allOn.VisibleChanged += place; allOff.VisibleChanged += place; viewBtn.VisibleChanged += place;
            viewBtn.Click += (s, e) => SetCompact(!config.Compact);
            title.SizeChanged += place;

            // ---------- scènes ----------
            side = new Panel { Dock = DockStyle.Left, Width = Theme.S(250), BackColor = Theme.Bg };
            side.Paint += (s, e) => { if (side.Dock == DockStyle.Left) using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, side.Width - 1, 0, side.Width - 1, side.Height); };
            sideTitle = new Label { Text = "Scènes", AutoSize = true, ForeColor = Theme.Text, Font = Theme.Font(12f, FontStyle.Bold) };
            sideHint = new Label { Text = "Sleep om de volgorde te wijzigen", AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Font(8.5f) };
            sideScroll = new Panel { AutoScroll = true, BackColor = Theme.Bg };
            sceneList = new SceneList();
            sceneList.SceneClicked += sc => ToggleScene(sc);
            sceneList.OrderChanged += ids => { config.SceneOrder = ids; SaveConfig(); scenes = Ordered(scenes); BuildTrayScenes(); };
            sideScroll.Controls.Add(sceneList);
            sideButtons = new Panel { BackColor = Theme.Bg, Visible = false };
            sideAllOn = new FlatBtn("Alles aan") { Margin = new Padding(0) };
            sideAllOff = new FlatBtn("Alles uit") { Margin = new Padding(0) };
            sideAllOn.AutoSize = sideAllOff.AutoSize = false;
            sideAllOn.Click += (s, e) => SetAll(true);
            sideAllOff.Click += (s, e) => SetAll(false);
            sideButtons.Controls.AddRange(new Control[] { sideAllOn, sideAllOff });
            side.Controls.AddRange(new Control[] { sideTitle, sideHint, sideScroll, sideButtons });
            side.Resize += (s, e) => LayoutSide();
            sideScroll.Resize += (s, e) => LayoutSide();

            // ---------- kamers ----------
            scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg };
            scroll.Resize += (s, e) => LayoutRooms();

            // ---------- statusregel ----------
            statusLabel = new Label { Dock = DockStyle.Bottom, Height = Theme.S(26), ForeColor = Theme.Muted, BackColor = Theme.Panel,
                                      Padding = new Padding(Theme.S(16), 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft, Font = Theme.Font(9f) };
            statusTimer = new System.Windows.Forms.Timer { Interval = 6000 };
            statusTimer.Tick += (s, e) => { statusTimer.Stop(); SetStatus("", false); };

            // ---------- koppelscherm ----------
            setup = new SetupView(OnPaired) { Dock = DockStyle.Fill, Visible = false };

            // ---------- updatebalk ----------
            updateBar = new Panel { Dock = DockStyle.Top, Height = Theme.S(48), BackColor = Color.FromArgb(58, 48, 22), Visible = false };
            updateLabel = new Label { AutoSize = true, ForeColor = Theme.Text, Font = Theme.Font(9.5f), BackColor = Color.Transparent };
            updateNow = new FlatBtn("Nu bijwerken", true);
            updateLater = new FlatBtn("Later");
            updateBar.Controls.AddRange(new Control[] { updateLabel, updateNow, updateLater });
            EventHandler placeUpdate = (s, e) =>
            {
                updateLabel.Location = new Point(Theme.S(20), (updateBar.Height - updateLabel.Height) / 2);
                updateLater.Location = new Point(updateBar.Width - Theme.S(20) - updateLater.Width, (updateBar.Height - updateLater.Height) / 2);
                updateNow.Location = new Point(updateLater.Left - Theme.S(8) - updateNow.Width, updateLater.Top);
                updateLabel.MaximumSize = new Size(Math.Max(60, updateNow.Left - Theme.S(30)), 0);
            };
            updateBar.Resize += placeUpdate; updateNow.SizeChanged += placeUpdate; updateLabel.SizeChanged += placeUpdate;
            updateNow.Click += (s, e) => InstallUpdate();
            updateLater.Click += (s, e) => updateBar.Visible = false;

            // Volgorde bepaalt het docken: als laatste toegevoegd = buitenste
            Controls.Add(scroll);
            Controls.Add(setup);
            Controls.Add(side);
            Controls.Add(statusLabel);
            Controls.Add(updateBar);
            Controls.Add(header);

            // ---------- menu's ----------
            settingsMenu = new ContextMenuStrip();
            autostartItem = new ToolStripMenuItem("Starten met Windows", null, (s, e) => ToggleAutostart());
            settingsMenu.Items.Add(autostartItem);
            topMostItem = new ToolStripMenuItem("Altijd op de voorgrond", null, (s, e) => { config.TopMost = !config.TopMost; TopMost = config.TopMost; SaveConfig(); });
            settingsMenu.Items.Add(topMostItem);
            settingsMenu.Items.Add("Opnieuw koppelen met de hub", null, (s, e) => Unpair());
            settingsMenu.Items.Add("Zoeken naar updates", null, (s, e) => CheckUpdates(true));
            settingsMenu.Items.Add(new ToolStripMenuItem("Versie " + Updater.CurrentText) { Enabled = false });
            settingsMenu.Items.Add(new ToolStripSeparator());
            settingsMenu.Items.Add("Afsluiten", null, (s, e) => ExitApp());
            settingsMenu.Opening += (s, e) => { autostartItem.Checked = Autostart; topMostItem.Checked = config.TopMost; };
            menuBtn.Click += (s, e) => settingsMenu.Show(menuBtn, new Point(0, menuBtn.Height));

            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("Openen", null, (s, e) => ShowWindow());
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Alles aan", null, (s, e) => SetAll(true));
            trayMenu.Items.Add("Alles uit", null, (s, e) => SetAll(false));
            trayScenes = new ToolStripMenuItem("Scènes");
            trayMenu.Items.Add(trayScenes);
            trayMenu.Items.Add(new ToolStripSeparator());
            autostartItem2 = new ToolStripMenuItem("Starten met Windows", null, (s, e) => ToggleAutostart());
            trayMenu.Items.Add(autostartItem2);
            trayMenu.Items.Add("Afsluiten", null, (s, e) => ExitApp());
            trayMenu.Opening += (s, e) =>
            {
                autostartItem2.Checked = Autostart;
                trayScenes.Enabled = trayScenes.DropDownItems.Count > 0;
                foreach (ToolStripItem it in trayScenes.DropDownItems)
                {
                    var mi = it as ToolStripMenuItem;
                    if (mi != null) mi.Checked = sceneList.IsActive(mi.Tag as string);
                }
            };
            tray = new NotifyIcon { Icon = AppIcon.Make(16), Text = "IKEA Lampen", ContextMenuStrip = trayMenu, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ToggleWindow(); };

            allOn.Click += (s, e) => SetAll(true);
            allOff.Click += (s, e) => SetAll(false);

            // Updates: kort na het starten en daarna elke 6 uur kijken
            updateTimer = new System.Windows.Forms.Timer { Interval = 8000 };
            updateTimer.Tick += (s, e) => { updateTimer.Interval = 6 * 60 * 60 * 1000; CheckUpdates(false); };
            if (!demo) updateTimer.Start();

            poll = new System.Windows.Forms.Timer { Interval = 4000 };
            poll.Tick += (s, e) => RefreshState(false);

            TopMost = config.TopMost;
            var fb = ParseBounds(config.Compact ? config.CompactBounds : config.FullBounds);
            if (fb != Rectangle.Empty) { StartPosition = FormStartPosition.Manual; Bounds = fb; }
            else if (config.Compact) Size = new Size(Theme.S(280), Theme.S(560));
            var forceHandle = Handle; // venster-handle nu al aanmaken, zodat het eerste antwoord van de hub niet verloren gaat
            if (demo) { hub = new DemoHub(); ShowMain(); }
            else if (config.HasHub) { hub = new HubClient(config.Ip, config.Token); ShowMain(); }
            else ShowSetup();
            if (Program.Args.Contains("--updated")) SetStatus("Bijgewerkt naar versie " + Updater.CurrentText + ".", false);
        }

        // ================= schermen =================
        void ShowMain()
        {
            setup.Visible = false;
            header.Visible = side.Visible = true;
            ApplyMode();
            RefreshState(true);
            poll.Start();
        }

        void ShowSetup()
        {
            poll.Stop();
            header.Visible = true; side.Visible = scroll.Visible = false;
            allOn.Visible = allOff.Visible = viewBtn.Visible = false;
            title.Visible = true;
            MinimumSize = new Size(Theme.S(560), Theme.S(480));
            if (Width < Theme.S(600)) Size = new Size(Theme.S(980), Theme.S(760));
            setup.ShowStep1();
            setup.Visible = true;
        }

        void OnPaired(string ip, string token)
        {
            config.Ip = ip; config.Token = token; config.Save();
            hub = new HubClient(ip, token);
            structure = "";
            ShowMain();
            SetStatus("Gekoppeld met de hub.", false);
        }

        void Unpair()
        {
            if (MessageBox.Show(this, "Koppeling met de hub verwijderen en opnieuw koppelen?", "IKEA Lampen",
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            config.Ip = null; config.Token = null; config.Save();
            hub = null; ClearRooms(); structure = ""; BuildScenes(new List<Scene>()); ShowSetup();
        }

        // ================= gegevens ophalen =================
        HubClient Hub() { return hub; }

        void RefreshState(bool force)
        {
            // Verborgen in het systeemvak: niet blijven verversen, behalve zolang er nog niets geladen is
            // (bijv. als Windows net is opgestart en het netwerk er nog niet was).
            bool hidden = !Visible || WindowState == FormWindowState.Minimized;
            if (!force && hidden && (sections.Count > 0 || hub == null)) return;
            if (!force && sections.Any(s => s.Cards.Any(c => c.Busy))) return;
            if (Interlocked.Exchange(ref refreshing, 1) == 1) return;
            var h = hub;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (h == null) return;
                    var lamps = h.GetLamps(); var sc = h.GetScenes();
                    BeginInvoke((Action)(() => Apply(lamps, sc)));
                }
                catch (Exception ex)
                {
                    try { BeginInvoke((Action)(() => ShowError(ex))); } catch { }
                }
                finally { Interlocked.Exchange(ref refreshing, 0); }
            });
        }

        void Apply(List<Lamp> lamps, List<Scene> sc)
        {
            var rooms = lamps.GroupBy(l => l.RoomId)
                .OrderBy(g => g.Key == "_none").ThenBy(g => g.First().RoomName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            var sig = string.Join(";", rooms.SelectMany(g => g.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)
                                                             .Select(l => l.Signature)))
                      + "#" + string.Join(";", rooms.Select(g => g.First().RoomName));

            if (sig != structure)
            {
                structure = sig;
                scroll.SuspendLayout();
                ClearRooms();
                foreach (var g in rooms)
                {
                    var sec = new RoomSection(g.Key, g.First().RoomName, SetMany);
                    foreach (var l in g.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
                        sec.AddCard(new LampCard(l, Hub, ShowErrorAsync, () => sec.UpdateCount()));
                    sec.UpdateCount();
                    sections.Add(sec);
                    scroll.Controls.Add(sec);
                }
                if (rooms.Count == 0)
                {
                    var empty = new Label { Text = "Geen lampen gevonden op de hub.", AutoSize = true, ForeColor = Theme.Muted,
                                            Location = new Point(Theme.S(20), Theme.S(30)) };
                    scroll.Controls.Add(empty);
                }
                LayoutRooms();
                scroll.ResumeLayout();
            }
            else
            {
                var byId = lamps.ToDictionary(l => l.Id);
                foreach (var sec in sections)
                {
                    foreach (var c in sec.Cards) { Lamp l; if (byId.TryGetValue(c.Lamp.Id, out l)) c.UpdateFrom(l); }
                    sec.UpdateCount();
                }
            }

            sc = Ordered(sc);
            lastLamps = lamps;
            UpdateActiveScenes(lamps, sc);
            var sceneSig = string.Join(";", sc.Select(s => s.Id + s.Name));
            if (sceneSig != string.Join(";", scenes.Select(s => s.Id + s.Name))) BuildScenes(sc);
            scenes = sc;
        }

        // Scènes in de volgorde die je zelf hebt gekozen; nieuwe scènes komen onderaan (op naam).
        List<Scene> Ordered(List<Scene> sc)
        {
            var pos = new Dictionary<string, int>();
            for (int i = 0; i < config.SceneOrder.Count; i++) pos[config.SceneOrder[i]] = i;
            return sc.OrderBy(s => pos.ContainsKey(s.Id) ? pos[s.Id] : int.MaxValue)
                     .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        void BuildScenes(List<Scene> sc)
        {
            scenes = sc;
            sceneList.SetScenes(sc);
            sideHint.Text = sc.Count == 0 ? "Nog geen scènes. Maak ze aan in de IKEA-app." : "Sleep om de volgorde te wijzigen";
            sideHint.MaximumSize = new Size(side.Width - Theme.S(36), 0);
            LayoutSide();
            BuildTrayScenes();
        }

        void BuildTrayScenes()
        {
            trayScenes.DropDownItems.Clear();
            foreach (var s in scenes)
            {
                var sceneCopy = s;
                var item = new ToolStripMenuItem(s.Name, null, (o, e) => ToggleScene(sceneCopy)) { Tag = s.Id };
                trayScenes.DropDownItems.Add(item);
            }
        }

        void LayoutSide()
        {
            int pad = Theme.S(18);
            int w = side.Width - pad * 2 - (side.Dock == DockStyle.Left ? 1 : 0);
            sideTitle.Location = new Point(pad, Theme.S(16));
            sideHint.MaximumSize = new Size(Math.Max(50, w), 0);
            sideHint.Location = new Point(pad, sideTitle.Bottom + Theme.S(2));
            int bottom = side.Height - Theme.S(12);
            if (sideButtons.Visible)
            {
                int bh = Theme.S(36), gap = Theme.S(8);
                sideButtons.SetBounds(pad, side.Height - bh - Theme.S(14), w, bh);
                int half = (w - gap) / 2;
                sideAllOn.SetBounds(0, 0, half, bh);
                sideAllOff.SetBounds(half + gap, 0, w - half - gap, bh);
                bottom = sideButtons.Top - Theme.S(12);
            }
            int top = sideHint.Bottom + Theme.S(14);
            sideScroll.SetBounds(pad, top, w + Theme.S(4), Math.Max(10, bottom - top));
            bool needsBar = sceneList.PreferredHeight > sideScroll.ClientSize.Height;
            int listW = sideScroll.ClientSize.Width - (needsBar ? 0 : Theme.S(4)) - Theme.S(2);
            sceneList.SetBounds(sceneList.Left, sceneList.Top, Math.Max(50, listW), sceneList.PreferredHeight);
        }

        // ================= weergave: volledig of alleen scènes =================
        void SetCompact(bool compact)
        {
            if (compact == config.Compact) return;
            if (WindowState == FormWindowState.Normal)
            {
                if (config.Compact) config.CompactBounds = FormatBounds(Bounds); else config.FullBounds = FormatBounds(Bounds);
            }
            config.Compact = compact;
            WindowState = FormWindowState.Normal;
            ApplyMode();
            var target = ParseBounds(compact ? config.CompactBounds : config.FullBounds);
            if (target != Rectangle.Empty) Bounds = target;
            else if (compact) Bounds = new Rectangle(Right - Theme.S(280), Top, Theme.S(280), Math.Min(Height, Theme.S(600)));
            else { var w = Theme.S(980); Bounds = new Rectangle(Math.Max(0, Right - w), Top, w, Math.Max(Height, Theme.S(700))); }
            SaveConfig();
        }

        void ApplyMode()
        {
            bool c = config.Compact;
            SuspendLayout();
            MinimumSize = c ? new Size(Theme.S(220), Theme.S(320)) : new Size(Theme.S(560), Theme.S(480));
            scroll.Visible = !c;
            side.Dock = c ? DockStyle.Fill : DockStyle.Left;
            if (!c) side.Width = Theme.S(250);
            sideButtons.Visible = c;
            allOn.Visible = allOff.Visible = !c;
            title.Visible = !c;
            viewBtn.Visible = true;
            viewBtn.Text = c ? "Volledig" : "Alleen scènes";
            ResumeLayout(true);
            LayoutSide();
            side.Invalidate();
            if (!c) LayoutRooms();
        }

        static string FormatBounds(Rectangle r) { return r.X + "," + r.Y + "," + r.Width + "," + r.Height; }

        static Rectangle ParseBounds(string s)
        {
            if (string.IsNullOrEmpty(s)) return Rectangle.Empty;
            var p = s.Split(',');
            int x, y, w, h;
            if (p.Length != 4 || !int.TryParse(p[0], out x) || !int.TryParse(p[1], out y) || !int.TryParse(p[2], out w) || !int.TryParse(p[3], out h))
                return Rectangle.Empty;
            var r = new Rectangle(x, y, w, h);
            // Alleen gebruiken als het venster nog (grotendeels) op een scherm valt
            foreach (var scr in Screen.AllScreens)
            {
                var i = Rectangle.Intersect(scr.WorkingArea, r);
                if (i.Width > Math.Min(150, w / 2) && i.Height > Math.Min(100, h / 2)) return r;
            }
            return Rectangle.Empty;
        }

        void SaveConfig() { try { config.Save(); } catch { } }

        void RememberBounds()
        {
            if (WindowState != FormWindowState.Normal || !Visible || setup.Visible) return;
            if (config.Compact) config.CompactBounds = FormatBounds(Bounds); else config.FullBounds = FormatBounds(Bounds);
            SaveConfig();
        }

        protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); RememberBounds(); }

        void ClearRooms()
        {
            foreach (Control c in scroll.Controls.Cast<Control>().ToList()) { scroll.Controls.Remove(c); c.Dispose(); }
            sections.Clear();
        }

        void LayoutRooms()
        {
            if (sections.Count == 0) return;
            int pad = Theme.S(20);
            int width = scroll.ClientSize.Width - pad * 2;
            if (width < 100) return;
            int y = Theme.S(8);
            foreach (var s in sections)
            {
                s.Relayout(width);
                s.Location = new Point(pad + scroll.AutoScrollPosition.X, y + scroll.AutoScrollPosition.Y);
                y += s.Height + Theme.S(6);
            }
            scroll.AutoScrollMinSize = new Size(0, y + Theme.S(20));
        }

        // ================= acties =================
        void SetMany(IEnumerable<string> ids, bool on) { SetMany(() => ids.ToList(), on); }

        void SetMany(Func<List<string>> getIds, bool on)
        {
            var h = hub;
            Run(() =>
            {
                var list = getIds();
                var errors = 0;
                var threads = list.Select(id => new Thread(() =>
                {
                    try { h.SetAttributes(id, new Dictionary<string, object> { { "isOn", on } }); }
                    catch { Interlocked.Increment(ref errors); }
                })).ToList();
                threads.ForEach(t => t.Start());
                threads.ForEach(t => t.Join());
                if (errors > 0) throw new HubException(errors + " van de " + list.Count + " lampen reageerden niet.", 0);
            });
        }

        // Alles aan/uit haalt de lampenlijst vers van de hub, zodat het ook vanuit het systeemvak
        // werkt als het venster nog niet geopend is geweest. Onbereikbare lampen slaan we over.
        void SetAll(bool on)
        {
            var h = hub;
            if (h == null) return;
            SetMany(() => h.GetLamps().Where(l => l.Reachable).Select(l => l.Id).ToList(), on);
        }

        // ================= welke scènes staan aan? =================
        // De hub kent geen "aan/uit" voor scènes. Een scène geldt als aan als:
        //  - hij gestart is (via deze app, de IKEA-app of een afstandsbediening) en daarna niet ongedaan gemaakt,
        //  - alle lampen die hij aanzet nog aan staan,
        //  - en er daarna geen andere scène is gestart die dezelfde lampen aanstuurt.
        // Scènes die alleen dingen uitzetten (zoals "Alles uit") blijven niet geel staan.
        readonly Dictionary<string, DateTime> localStarted = new Dictionary<string, DateTime>();
        readonly Dictionary<string, DateTime> localStopped = new Dictionary<string, DateTime>();
        List<Lamp> lastLamps = new List<Lamp>();

        HashSet<string> Expand(IEnumerable<string> targets, List<Lamp> lamps)
        {
            var ids = new HashSet<string>();
            foreach (var t in targets)
            {
                bool isDevice = false;
                foreach (var l in lamps)
                {
                    if (l.Id == t) { ids.Add(l.Id); isDevice = true; }
                    else if (l.Sets.Contains(t)) ids.Add(l.Id);
                }
                if (!isDevice && !lamps.Any(l => l.Sets.Contains(t))) ids.Add(t); // onbekend apparaat (bijv. speaker): wel meetellen voor overlap
            }
            return ids;
        }

        DateTime? Started(Scene s)
        {
            DateTime? t = s.LastTriggered;
            DateTime local;
            if (localStarted.TryGetValue(s.Id, out local) && (t == null || local > t.Value)) t = local;
            if (t == null) return null;
            if (s.LastUndo != null && s.LastUndo.Value >= t.Value) return null;
            DateTime stopped;
            if (localStopped.TryGetValue(s.Id, out stopped) && stopped >= t.Value) return null;
            return t;
        }

        void UpdateActiveScenes(List<Lamp> lamps, List<Scene> sc)
        {
            var byId = lamps.ToDictionary(l => l.Id);
            var candidates = sc.Select(s => new { Scene = s, Start = Started(s), On = Expand(s.OnTargets, lamps), All = Expand(s.AllTargets, lamps) })
                               .Where(x => x.Start != null && x.On.Count > 0)
                               .OrderByDescending(x => x.Start.Value).ToList();
            var claimed = new HashSet<string>();
            var active = new List<string>();
            foreach (var c in candidates)
            {
                bool overlaps = c.All.Any(claimed.Contains);
                foreach (var id in c.All) claimed.Add(id);
                if (overlaps) continue; // een nieuwere scène heeft deze lampen overgenomen
                bool stillOn = c.On.All(id => { Lamp l; return !byId.TryGetValue(id, out l) || !l.Reachable || l.IsOn; });
                if (stillOn) active.Add(c.Scene.Id);
            }
            sceneList.SetActive(active);
        }

        // Klik op een scène: starten, of (als hij al aan staat) de lampen van die scène weer uitzetten.
        void ToggleScene(Scene s)
        {
            if (hub == null) return;
            if (sceneList.IsActive(s.Id))
            {
                localStopped[s.Id] = DateTime.UtcNow.AddSeconds(5); // ruim, voor als de klok van de hub iets voorloopt
                var ids = Expand(s.OnTargets, lastLamps).ToList();
                sceneList.SetActive(sceneListActiveWithout(s.Id));
                SetMany(ids, false);
                SetStatus("Scène \"" + s.Name + "\" uitgezet.", false);
                return;
            }
            localStarted[s.Id] = DateTime.UtcNow.AddSeconds(5);
            localStopped.Remove(s.Id);
            TriggerScene(s);
        }

        IEnumerable<string> sceneListActiveWithout(string id)
        {
            return scenes.Where(x => x.Id != id && sceneList.IsActive(x.Id)).Select(x => x.Id).ToList();
        }

        void TriggerScene(Scene s)
        {
            Run(() =>
            {
                hub.TriggerScene(s.Id);
                Thread.Sleep(700);
            });
            sceneList.Flash(s.Id);
            bool staysOn = Expand(s.OnTargets, lastLamps).Count > 0;
            SetStatus("Scène \"" + s.Name + "\" gestart." + (staysOn ? " Klik nog een keer om hem uit te zetten." : ""), false);
        }

        void Run(Action a)
        {
            if (hub == null) return;
            foreach (var sec in sections) foreach (var c in sec.Cards) c.Release();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { a(); }
                catch (Exception ex) { ShowErrorAsync(ex); }
                try { BeginInvoke((Action)(() => { Interlocked.Exchange(ref refreshing, 0); RefreshState(true); })); } catch { }
            });
        }

        // ================= updates =================
        void CheckUpdates(bool manual)
        {
            if (updating) return;
            if (manual) SetStatus("Zoeken naar updates…", false);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var rel = Updater.CheckForUpdate();
                    BeginInvoke((Action)(() =>
                    {
                        if (rel == null) { if (manual) SetStatus("Je hebt de nieuwste versie (" + Updater.CurrentText + ").", false); return; }
                        pendingUpdate = rel;
                        var notes = rel.Notes.Split('\n').Select(l => l.Trim().TrimStart('-', '*', ' ')).FirstOrDefault(l => l.Length > 0);
                        updateLabel.Text = "Nieuwe versie " + rel.Tag.TrimStart('v') + " is beschikbaar." + (notes != null ? "  " + notes : "");
                        updateBar.Visible = true;
                        updateNow.Enabled = true;
                        if (!Visible)
                            tray.ShowBalloonTip(5000, "IKEA Lampen: update beschikbaar",
                                "Versie " + rel.Tag.TrimStart('v') + " staat klaar. Open het programma en klik op Nu bijwerken.", ToolTipIcon.Info);
                        if (manual) SetStatus("", false);
                    }));
                }
                catch (Exception ex)
                {
                    if (manual) try { BeginInvoke((Action)(() => SetStatus("Kon niet zoeken naar updates: " + ex.Message, true))); } catch { }
                }
            });
        }

        void InstallUpdate()
        {
            var rel = pendingUpdate;
            if (rel == null || updating) return;
            if (!Updater.CanWriteOwnFolder())
            {
                SetStatus("Bijwerken lukt niet in deze map. Zet IkeaLampen.exe bijvoorbeeld in Documenten en probeer opnieuw.", true);
                return;
            }
            updating = true; updateNow.Enabled = false;
            updateLabel.Text = "Versie " + rel.Tag.TrimStart('v') + " downloaden…";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var exe = Updater.Install(rel);
                    BeginInvoke((Action)(() =>
                    {
                        RememberBounds();
                        Program.ReleaseSingleInstance();
                        System.Diagnostics.Process.Start(exe, "--updated" + (Visible ? "" : " --tray"));
                        ExitApp();
                    }));
                }
                catch (Exception ex)
                {
                    BeginInvoke((Action)(() =>
                    {
                        updating = false; updateNow.Enabled = true;
                        updateLabel.Text = "Bijwerken mislukt: " + ex.Message;
                    }));
                }
            });
        }

        // ================= meldingen =================
        void ShowErrorAsync(Exception ex) { try { BeginInvoke((Action)(() => ShowError(ex))); } catch { } }

        void ShowError(Exception ex)
        {
            var he = ex as HubException;
            if (he != null && (he.Status == 401 || he.Status == 403))
            {
                SetStatus("De hub accepteert de koppeling niet meer. Kies ⚙ → Opnieuw koppelen.", true);
                return;
            }
            SetStatus(ex.Message, true);
        }

        void SetStatus(string text, bool error)
        {
            statusLabel.Text = text;
            statusLabel.ForeColor = error ? Theme.Danger : Theme.Muted;
            statusTimer.Stop();
            if (text.Length > 0) statusTimer.Start();
        }

        // ================= venster en systeemvak =================
        void ShowWindow()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            RefreshState(true);
        }

        void ToggleWindow()
        {
            if (Visible && WindowState != FormWindowState.Minimized && ContainsFocus) Hide(); else ShowWindow();
        }

        public void BringToFrontFromOtherInstance() { BeginInvoke((Action)ShowWindow); }

        void ExitApp() { RememberBounds(); exiting = true; tray.Visible = false; Application.Exit(); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            RememberBounds();
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!config.TrayHintShown)
                {
                    tray.ShowBalloonTip(4000, "IKEA Lampen draait door",
                        "Je vindt het programma rechtsonder bij de klok. Afsluiten doe je via rechtsklik → Afsluiten.", ToolTipIcon.Info);
                    config.TrayHintShown = true;
                    try { config.Save(); } catch { }
                }
                return;
            }
            tray.Visible = false;
            base.OnFormClosing(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4); } catch { } // donkere titelbalk (Win10/11)
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // ================= starten met Windows =================
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        static bool Autostart
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("IkeaLampen") != null; }
                catch { return false; }
            }
        }

        void ToggleAutostart()
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (Autostart) { k.DeleteValue("IkeaLampen", false); SetStatus("Start niet meer automatisch met Windows.", false); }
                    else { k.SetValue("IkeaLampen", "\"" + Application.ExecutablePath + "\" --tray"); SetStatus("Start voortaan met Windows (in het systeemvak).", false); }
                }
            }
            catch (Exception ex) { SetStatus("Kon dit niet instellen: " + ex.Message, true); }
        }
    }

    // ------------------------------------------------------------------
    // Icoon: gloeilamp op een donker vlak, getekend in code
    // ------------------------------------------------------------------
    static class AppIcon
    {
        public static Bitmap Bitmap(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float s = size;
                using (var p = Theme.Rounded(new RectangleF(0, 0, s - 1, s - 1), s * 0.22f))
                using (var b = new SolidBrush(Color.FromArgb(38, 42, 48))) g.FillPath(b, p);
                using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, s * 0.26f, s * 0.14f, s * 0.48f, s * 0.48f);
                using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, s * 0.38f, s * 0.52f, s * 0.24f, s * 0.14f);
                using (var b = new SolidBrush(Color.FromArgb(200, 205, 212)))
                {
                    g.FillRectangle(b, s * 0.38f, s * 0.68f, s * 0.24f, s * 0.07f);
                    g.FillRectangle(b, s * 0.41f, s * 0.77f, s * 0.18f, s * 0.07f);
                }
            }
            return bmp;
        }

        public static Icon Make(int size)
        {
            using (var bmp = Bitmap(size)) return Icon.FromHandle(bmp.GetHicon());
        }
    }

    // ------------------------------------------------------------------
    // Nep-hub om de app te bekijken zonder lampen (start met --demo)
    // ------------------------------------------------------------------
    class DemoHub : HubClient
    {
        readonly List<Lamp> lamps = new List<Lamp>();
        readonly List<Scene> scenes = new List<Scene>();
        readonly Dictionary<string, Dictionary<string, Dictionary<string, object>>> actions = new Dictionary<string, Dictionary<string, Dictionary<string, object>>>();

        void DemoScene(string id, string name, params object[] devAttrs)
        {
            var sc = new Scene { Id = id, Name = name };
            var acts = new Dictionary<string, Dictionary<string, object>>();
            for (int i = 0; i < devAttrs.Length; i += 2)
            {
                var dev = (string)devAttrs[i]; var at = (Dictionary<string, object>)devAttrs[i + 1];
                acts[dev] = at; sc.AllTargets.Add(dev);
                if ((bool)at["isOn"]) sc.OnTargets.Add(dev);
            }
            scenes.Add(sc); actions[id] = acts;
        }

        static Dictionary<string, object> On(int level) { return new Dictionary<string, object> { { "isOn", true }, { "lightLevel", level } }; }
        static Dictionary<string, object> Off() { return new Dictionary<string, object> { { "isOn", false } }; }

        public DemoHub() : base(null, null)
        {
            Add("1", "Plafondlamp", "r1", "Woonkamer", true, 80, true, false);
            Add("2", "Leeslamp", "r1", "Woonkamer", false, 40, true, false);
            Add("3", "Sfeerlamp", "r1", "Woonkamer", true, 55, true, true);
            Add("4", "Nachtkastje", "r2", "Slaapkamer", false, 20, false, false);
            Add("5", "Kleurlamp bed", "r2", "Slaapkamer", false, 70, true, true);
            Add("6", "Spots aanrecht", "r3", "Keuken", true, 100, true, false);
            lamps.Add(new Lamp { Id = "7", Type = "outlet", Name = "Kerstboom", RoomId = "r1", RoomName = "Woonkamer", Reachable = true, IsOn = true });
            DemoScene("s1", "Alles uit", "1", Off(), "2", Off(), "3", Off(), "4", Off(), "5", Off(), "6", Off(), "7", Off());
            DemoScene("s2", "Film kijken", "1", Off(), "2", Off(), "3", On(25), "7", On(100));
            DemoScene("s3", "Ontspannen", "1", On(40), "3", On(60), "2", On(30));
            DemoScene("s4", "Koken", "6", On(100));
            DemoScene("s5", "Welterusten", "4", On(10), "5", Off(), "1", Off(), "2", Off(), "3", Off(), "6", Off());
            DemoScene("s6", "Thuiswerken", "2", On(100), "1", On(70));
        }

        void Add(string id, string name, string roomId, string room, bool on, double level, bool temp, bool color)
        {
            lamps.Add(new Lamp
            {
                Id = id, Type = "light", Name = name, RoomId = roomId, RoomName = room, Reachable = true, IsOn = on, Level = level,
                Temp = temp ? 2700 : (double?)null, TempMin = temp ? 2202 : (double?)null, TempMax = temp ? 4000 : (double?)null,
                Hue = color ? 30 : (double?)null, Sat = color ? 0.8 : (double?)null, ColorMode = color ? "color" : "temperature",
            });
        }

        static Lamp Copy(Lamp l)
        {
            return new Lamp { Id = l.Id, Type = l.Type, Name = l.Name, RoomId = l.RoomId, RoomName = l.RoomName, ColorMode = l.ColorMode,
                              Reachable = l.Reachable, IsOn = l.IsOn, Level = l.Level, Temp = l.Temp, TempMin = l.TempMin,
                              TempMax = l.TempMax, Hue = l.Hue, Sat = l.Sat };
        }

        public override List<Lamp> GetLamps() { lock (lamps) return lamps.Select(Copy).ToList(); }
        public override List<Scene> GetScenes()
        {
            lock (lamps) return scenes.Select(x => new Scene { Id = x.Id, Name = x.Name, OnTargets = x.OnTargets, AllTargets = x.AllTargets,
                                                               LastTriggered = x.LastTriggered, LastUndo = x.LastUndo }).ToList();
        }

        public override void SetAttributes(string id, Dictionary<string, object> a)
        {
            lock (lamps)
            {
                var l = lamps.First(x => x.Id == id);
                object v;
                if (a.TryGetValue("isOn", out v)) l.IsOn = (bool)v;
                if (a.TryGetValue("lightLevel", out v)) l.Level = Convert.ToDouble(v);
                if (a.TryGetValue("colorTemperature", out v)) { l.Temp = Convert.ToDouble(v); l.ColorMode = "temperature"; }
                if (a.TryGetValue("colorHue", out v)) { l.Hue = Convert.ToDouble(v); l.Sat = Convert.ToDouble(a["colorSaturation"]); l.ColorMode = "color"; }
            }
        }

        public override void TriggerScene(string id)
        {
            foreach (var kv in actions[id]) SetAttributes(kv.Key, kv.Value);
            lock (lamps) scenes.First(x => x.Id == id).LastTriggered = DateTime.UtcNow;
        }
    }
}
