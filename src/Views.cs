using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace IkeaLampen
{
    // ------------------------------------------------------------------
    // Kaart voor één lamp
    // ------------------------------------------------------------------
    class LampCard : Panel
    {
        public Lamp Lamp;
        readonly Func<HubClient> hub;
        readonly Action onChanged;
        readonly Throttler throttle;
        DateTime lastTouch = DateTime.MinValue;

        readonly Label name;
        readonly ToggleSwitch toggle;
        readonly List<Row> rows = new List<Row>();
        Row level, temp, hue, sat;

        class Row { public Label Caption, Value; public GradientSlider Slider; public Func<double, string> Fmt; }

        public LampCard(Lamp lamp, Func<HubClient> hub, Action<Exception> onError, Action onChanged)
        {
            Lamp = lamp; this.hub = hub; this.onChanged = onChanged;
            throttle = new Throttler(250, onError);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;

            name = new Label { AutoSize = false, AutoEllipsis = true, ForeColor = Theme.Text, BackColor = Color.Transparent,
                               Font = Theme.Font(10f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(name);

            toggle = new ToggleSwitch();
            toggle.Toggled += (s, e) =>
            {
                Touch(); Lamp.IsOn = toggle.Checked; UpdateLook();
                var on = Lamp.IsOn;
                Send(new Dictionary<string, object> { { "isOn", on } });
            };
            Controls.Add(toggle);

            if (lamp.Level != null)
            {
                level = AddRow("Licht", 1, 100, x => Math.Round(x) + "%", new[] { Theme.Track, Color.FromArgb(255, 242, 214) });
                level.Slider.Changing += v =>
                {
                    Touch(); Lamp.Level = Math.Round(v);
                    var attrs = new Dictionary<string, object> { { "lightLevel", (int)Math.Round(v) } };
                    if (!Lamp.IsOn) { Lamp.IsOn = true; toggle.Checked = true; attrs["isOn"] = true; }
                    UpdateLook(); Send(attrs);
                };
            }
            if (lamp.Temp != null)
            {
                temp = AddRow("Wit", lamp.TempMin.Value, lamp.TempMax.Value, x => (Math.Round(x / 100) / 10).ToString("0.0") + "k",
                              new[] { Color.FromArgb(255, 179, 92), Color.FromArgb(255, 244, 229), Color.FromArgb(214, 230, 255) });
                temp.Slider.Changing += v =>
                {
                    Touch();
                    Lamp.Temp = Math.Max(Math.Ceiling(Lamp.TempMin.Value), Math.Min(Math.Floor(Lamp.TempMax.Value), Math.Round(v / 10) * 10));
                    Lamp.ColorMode = "temperature"; UpdateLook();
                    Send(new Dictionary<string, object> { { "colorTemperature", (int)Lamp.Temp.Value } });
                };
            }
            if (lamp.Hue != null)
            {
                hue = AddRow("Kleur", 0, 359, x => Math.Round(x) + "°", new[] {
                    Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta, Color.Red });
                sat = AddRow("Verzad.", 0, 100, x => Math.Round(x) + "%", new[] { Color.White, Color.Red });
                Action sendColor = () =>
                {
                    Touch(); Lamp.ColorMode = "color"; UpdateLook();
                    Send(new Dictionary<string, object> { { "colorHue", Math.Round(Lamp.Hue.Value, 1) }, { "colorSaturation", Math.Round(Lamp.Sat.Value, 3) } });
                };
                hue.Slider.Changing += v => { Lamp.Hue = v; sendColor(); };
                sat.Slider.Changing += v => { Lamp.Sat = v / 100; sendColor(); };
            }
            foreach (var r in rows) r.Slider.Changing += v => r.Value.Text = r.Fmt(v);

            ApplyValues();
            Height = Theme.S(56) + rows.Count * Theme.S(30) + (rows.Count > 0 ? Theme.S(8) : 0);
        }

        Row AddRow(string caption, double min, double max, Func<double, string> fmt, Color[] colors)
        {
            var r = new Row
            {
                Caption = new Label { Text = caption, AutoSize = false, ForeColor = Theme.Muted, BackColor = Color.Transparent,
                                      Font = Theme.Font(8.5f), TextAlign = ContentAlignment.MiddleLeft },
                Value = new Label { AutoSize = false, ForeColor = Theme.Muted, BackColor = Color.Transparent,
                                    Font = Theme.Font(8.5f), TextAlign = ContentAlignment.MiddleRight },
                Slider = new GradientSlider { Min = min, Max = max, Colors = colors },
                Fmt = fmt,
            };
            Controls.Add(r.Caption); Controls.Add(r.Slider); Controls.Add(r.Value);
            rows.Add(r);
            return r;
        }

        void Touch() { lastTouch = DateTime.UtcNow; }
        public void Release() { lastTouch = DateTime.MinValue; } // na een scène of Alles aan/uit meteen de nieuwe stand tonen

        public bool Busy
        {
            get { return (DateTime.UtcNow - lastTouch).TotalMilliseconds < 2500 || rows.Any(r => r.Slider.Dragging); }
        }

        readonly Dictionary<string, object> pending = new Dictionary<string, object>();

        // Wijzigingen die kort na elkaar komen worden samengevoegd, zodat er niets verloren gaat
        // (bijv. eerst aanzetten en direct daarna dimmen).
        void Send(Dictionary<string, object> attrs)
        {
            var id = Lamp.Id;
            lock (pending) foreach (var kv in attrs) pending[kv.Key] = kv.Value;
            throttle.Push(() =>
            {
                Dictionary<string, object> batch;
                lock (pending) { if (pending.Count == 0) return; batch = new Dictionary<string, object>(pending); pending.Clear(); }
                var h = hub(); if (h == null) return;
                // Kleur en kleurtemperatuur apart versturen: de hub verwerkt dat het betrouwbaarst los van aan/uit en helderheid.
                var color = new Dictionary<string, object>();
                foreach (var k in new[] { "colorTemperature", "colorHue", "colorSaturation" })
                    if (batch.ContainsKey(k)) { color[k] = batch[k]; batch.Remove(k); }
                if (batch.Count > 0) h.SetAttributes(id, batch);
                if (color.Count > 0) h.SetAttributes(id, color);
            });
            if (onChanged != null) onChanged();
        }

        // Nieuwe stand van de hub overnemen
        public void UpdateFrom(Lamp l)
        {
            if (Busy) return;
            Lamp = l;
            ApplyValues();
        }

        void ApplyValues()
        {
            name.Text = Lamp.Name + (Lamp.Reachable ? "" : "  (niet bereikbaar)");
            toggle.Checked = Lamp.IsOn;
            if (level != null) level.Slider.Value = Lamp.Level ?? 1;
            if (temp != null) temp.Slider.Value = Lamp.Temp ?? temp.Slider.Min;
            if (hue != null) { hue.Slider.Value = Lamp.Hue ?? 0; sat.Slider.Value = (Lamp.Sat ?? 1) * 100; }
            foreach (var r in rows) r.Value.Text = r.Fmt(r.Slider.Value);
            UpdateLook();
        }

        Color Glow
        {
            get
            {
                if (Lamp.Type == "outlet") return Color.FromArgb(159, 211, 168);
                if (Lamp.Hue != null && Lamp.ColorMode == "color") return Theme.Hsl(Lamp.Hue.Value, Lamp.Sat ?? 1, 0.6);
                if (Lamp.Temp != null) return Theme.Kelvin(Lamp.Temp.Value);
                return Color.FromArgb(255, 208, 138);
            }
        }

        void UpdateLook()
        {
            if (sat != null) sat.Slider.Colors = new[] { Color.White, Theme.Hsl(Lamp.Hue ?? 0, 1, 0.5) };
            name.ForeColor = Lamp.Reachable ? Theme.Text : Theme.Muted;
            foreach (var r in rows) { r.Slider.Invalidate(); }
            Invalidate(true);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int pad = Theme.S(14), bulb = Theme.S(30);
            name.SetBounds(pad + bulb + Theme.S(10), Theme.S(14), Width - pad * 2 - bulb - Theme.S(10) - toggle.Width - Theme.S(8), bulb);
            toggle.Location = new Point(Width - pad - toggle.Width, Theme.S(14) + (bulb - toggle.Height) / 2);
            int y = Theme.S(56), capW = Theme.S(52), valW = Theme.S(40);
            foreach (var r in rows)
            {
                r.Caption.SetBounds(pad, y, capW, Theme.S(24));
                r.Slider.SetBounds(pad + capW, y + 1, Width - pad * 2 - capW - valW, Theme.S(22));
                r.Value.SetBounds(Width - pad - valW, y, valW, Theme.S(24));
                y += Theme.S(30);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            bool on = Lamp.IsOn && Lamp.Reachable;
            var glow = Glow;
            using (var path = Theme.Rounded(rect, Theme.S(14)))
            {
                using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, path);
                int bulb = Theme.S(30); float cx = Theme.S(14) + bulb / 2f, cy = Theme.S(14) + bulb / 2f;
                if (on)
                {
                    var clip = g.Clip; g.SetClip(path);
                    float rad = Math.Max(Width, Height) * 0.9f;
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddEllipse(cx - rad, cy - rad, rad * 2, rad * 2);
                        using (var pb = new PathGradientBrush(gp))
                        {
                            int alpha = (int)(22 + (Lamp.Level ?? 70) / 100.0 * 45);
                            pb.CenterPoint = new PointF(cx, cy);
                            pb.CenterColor = Color.FromArgb(alpha, glow);
                            pb.SurroundColors = new[] { Color.FromArgb(0, glow) };
                            g.FillPath(pb, gp);
                        }
                    }
                    g.Clip = clip;
                }
                using (var pen = new Pen(on ? Color.FromArgb(62, 67, 74) : Theme.Line)) g.DrawPath(pen, path);

                if (on)
                {
                    using (var b = new SolidBrush(Color.FromArgb(70, glow))) g.FillEllipse(b, cx - bulb / 2f - 4, cy - bulb / 2f - 4, bulb + 8, bulb + 8);
                    using (var b = new SolidBrush(glow)) g.FillEllipse(b, cx - bulb / 2f, cy - bulb / 2f, bulb, bulb);
                }
                else
                {
                    using (var b = new SolidBrush(Color.FromArgb(43, 47, 54))) g.FillEllipse(b, cx - bulb / 2f, cy - bulb / 2f, bulb, bulb);
                    using (var pen = new Pen(Theme.Line)) g.DrawEllipse(pen, cx - bulb / 2f, cy - bulb / 2f, bulb, bulb);
                }
            }
        }
    }

    // ------------------------------------------------------------------
    // Een kamer met kop (naam, aantal aan, Aan/Uit) en een raster kaarten
    // ------------------------------------------------------------------
    class RoomSection : Panel
    {
        public readonly string RoomId;
        public readonly List<LampCard> Cards = new List<LampCard>();
        readonly Label title, count;
        readonly FlatBtn onBtn, offBtn;

        public RoomSection(string roomId, string roomName, Action<IEnumerable<string>, bool> setMany)
        {
            RoomId = roomId;
            BackColor = Theme.Bg;
            title = new Label { Text = roomName, AutoSize = true, ForeColor = Theme.Text, Font = Theme.Font(12f, FontStyle.Bold) };
            count = new Label { AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Font(9f) };
            onBtn = new FlatBtn("Aan"); offBtn = new FlatBtn("Uit");
            onBtn.Click += (s, e) => setMany(Cards.Select(c => c.Lamp.Id), true);
            offBtn.Click += (s, e) => setMany(Cards.Select(c => c.Lamp.Id), false);
            Controls.AddRange(new Control[] { title, count, onBtn, offBtn });
        }

        public void AddCard(LampCard c) { Cards.Add(c); Controls.Add(c); }

        public void UpdateCount()
        {
            count.Text = Cards.Count(c => c.Lamp.IsOn) + " van " + Cards.Count + " aan";
        }

        public void Relayout(int width)
        {
            Width = width;
            int head = Theme.S(46);
            title.Location = new Point(0, (head - title.Height) / 2);
            count.Location = new Point(title.Right + Theme.S(10), (head - count.Height) / 2 + Theme.S(1));
            offBtn.Location = new Point(width - offBtn.Width, (head - offBtn.Height) / 2);
            onBtn.Location = new Point(offBtn.Left - onBtn.Width - Theme.S(6), offBtn.Top);

            int gap = Theme.S(12), minW = Theme.S(270);
            int cols = Math.Max(1, (width + gap) / (minW + gap));
            int cw = (width - gap * (cols - 1)) / cols;
            int y = head, i = 0;
            while (i < Cards.Count)
            {
                int rowH = 0;
                for (int c = 0; c < cols && i < Cards.Count; c++, i++)
                {
                    var card = Cards[i];
                    card.SetBounds(c * (cw + gap), y, cw, card.Height);
                    rowH = Math.Max(rowH, card.Height);
                }
                y += rowH + gap;
            }
            Height = y + Theme.S(10);
        }
    }

    // ------------------------------------------------------------------
    // Koppelscherm
    // ------------------------------------------------------------------
    class SetupView : Panel
    {
        readonly Panel card;
        readonly FlowLayoutPanel flow;
        readonly Action<string, string> onPaired; // ip, token
        string ip, code, verifier;
        Label status;

        public SetupView(Action<string, string> onPaired)
        {
            this.onPaired = onPaired;
            BackColor = Theme.Bg;
            card = new Panel { BackColor = Theme.Panel, Padding = new Padding(Theme.S(26)) };
            card.Paint += (s, e) => { using (var p = new Pen(Theme.Line)) e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1); };
            flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill, BackColor = Theme.Panel };
            card.Controls.Add(flow);
            Controls.Add(card);
            ShowStep1();
        }

        int InnerW { get { return Theme.S(520) - Theme.S(52); } }

        Label Text_(string t, float size = 9.5f, FontStyle st = FontStyle.Regular, Color? c = null, int bottom = 8)
        {
            return new Label { Text = t, AutoSize = true, MaximumSize = new Size(InnerW, 0), Font = Theme.Font(size, st),
                               ForeColor = c ?? Theme.Muted, Margin = new Padding(0, 0, 0, Theme.S(bottom)) };
        }

        void SetStatus(string t, bool err)
        {
            status.Text = t; status.ForeColor = err ? Theme.Danger : Theme.Muted;
            RelayoutCard();
        }

        public void ShowStep1()
        {
            ClearFlow();
            flow.Controls.Add(Text_("Koppel met je DIRIGERA-hub", 15f, FontStyle.Bold, Theme.Text, 4));
            flow.Controls.Add(Text_("Eenmalig. Je pc moet in hetzelfde netwerk zitten als de hub.", 9.5f, FontStyle.Regular, null, 16));

            var find = new FlatBtn("Hub zoeken in mijn netwerk", true) { Margin = new Padding(0, 0, 0, Theme.S(8)) };
            var results = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false,
                                                Margin = new Padding(0), BackColor = Theme.Panel };
            flow.Controls.Add(find);
            flow.Controls.Add(results);

            flow.Controls.Add(Text_("Of vul het IP-adres zelf in. Dat vind je in je router, bij een apparaat met de naam DIRIGERA of gw2-…", 9.5f, FontStyle.Regular, null, 6));
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), BackColor = Theme.Panel };
            var box = new TextBox { Width = Theme.S(240), Font = Theme.Font(10.5f), BackColor = Theme.Panel2, ForeColor = Theme.Text,
                                    BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, Theme.S(5), Theme.S(8), 0) };
            var next = new FlatBtn("Verder");
            row.Controls.Add(box); row.Controls.Add(next);
            flow.Controls.Add(row);
            status = Text_("", 9f, FontStyle.Regular, null, 0);
            status.Margin = new Padding(0, Theme.S(10), 0, 0);
            flow.Controls.Add(status);

            next.Click += (s, e) => { if (box.Text.Trim().Length > 0) StartPair(box.Text.Trim()); };
            box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; next.PerformClick(); } };
            find.Click += (s, e) =>
            {
                find.Enabled = false; results.Controls.Clear();
                SetStatus("Zoeken in je netwerk… (kan zo'n 15 seconden duren)", false);
                Run(() => HubClient.Discover(), res =>
                {
                    find.Enabled = true;
                    var scanned = "Doorzocht: " + (res.Subnets.Count == 0 ? "geen netwerk gevonden" : string.Join(", ", res.Subnets)) + ".";
                    if (res.Hubs.Count == 0) { SetStatus("Geen hub gevonden. " + scanned + " Vul het IP-adres hierboven zelf in.", true); return; }
                    SetStatus((res.Hubs.Any(x => x.Confirmed) ? "Klik op de hub met het vinkje. " : "Geen apparaat herkend als DIRIGERA; je kunt ze proberen. ") + scanned, false);
                    foreach (var h in res.Hubs)
                    {
                        var label = h.Ip + (string.IsNullOrEmpty(h.Name) || h.Name == h.Ip ? "" : "  (" + h.Name + ")");
                        var b = new FlatBtn((h.Confirmed ? "✔ DIRIGERA  —  " : "Ander apparaat  —  ") + label, h.Confirmed) { Margin = new Padding(0, 0, 0, Theme.S(6)) };
                        var found = h;
                        if (h.Confirmed) Remember(h.Ip, h.Code, h.Verifier);
                        b.Click += (s2, e2) => StartPair(found.Ip);
                        results.Controls.Add(b);
                        if (!h.Confirmed && h.Note != null) results.Controls.Add(Text_(h.Note, 8.5f, FontStyle.Regular, null, 8));
                    }
                    RelayoutCard();
                }, ex => { find.Enabled = true; SetStatus(ex.Message, true); });
            };
            RelayoutCard();
        }

        // Openstaande koppelverzoeken per hub. De hub weigert een tweede verzoek (fout 404)
        // zolang het eerste nog loopt, dus een bestaande code gebruiken we opnieuw.
        class Pending { public string Code, Verifier; public DateTime At; }
        readonly Dictionary<string, Pending> pendings = new Dictionary<string, Pending>();

        void Remember(string address, string c, string v)
        {
            pendings[address] = new Pending { Code = c, Verifier = v, At = DateTime.UtcNow };
        }

        // Oude knoppen en invoervelden echt opruimen; anders houden ze onzichtbaar de toetsenbordfocus.
        void ClearFlow()
        {
            var old = flow.Controls.Cast<Control>().ToList();
            flow.Controls.Clear();
            foreach (var c in old) c.Dispose();
        }

        void StartPair(string address)
        {
            Pending p;
            if (pendings.TryGetValue(address, out p) && (DateTime.UtcNow - p.At).TotalMinutes < 4)
            {
                ip = address; code = p.Code; verifier = p.Verifier; ShowStep2();
                return;
            }
            SetStatus("Verbinding maken met " + address + "…", false);
            var v = HubClient.NewVerifier();
            Run(() => HubClient.StartPairing(address, v),
                c => { Remember(address, c, v); ip = address; code = c; verifier = v; ShowStep2(); },
                ex =>
                {
                    var he = ex as HubException;
                    if (he != null && he.Status == 404)
                        SetStatus("De hub heeft nog een eerder koppelverzoek openstaan en weigert een nieuwe. Wacht 2 minuten en probeer het opnieuw; helpt dat niet, haal dan de stekker van de hub er even uit. " +
                                  (he.Detail.Length > 0 ? "(antwoord van de hub: " + he.Detail + ")" : ""), true);
                    else SetStatus(he != null ? he.Full : ex.Message, true);
                });
        }

        void ShowStep2()
        {
            ClearFlow();
            flow.Controls.Add(Text_("Druk op de knop van de hub", 15f, FontStyle.Bold, Theme.Text, 10));
            flow.Controls.Add(Text_("1.  Draai de hub om en druk één keer kort op de knop aan de onderkant.", 10f, FontStyle.Regular, Theme.Text, 6));
            flow.Controls.Add(Text_("2.  Klik daarna binnen een minuut op Klaar.", 10f, FontStyle.Regular, Theme.Text, 16));
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), BackColor = Theme.Panel };
            var done = new FlatBtn("Klaar, ik heb gedrukt", true) { Margin = new Padding(0, 0, Theme.S(8), 0) };
            var back = new FlatBtn("Terug") { Margin = new Padding(0) };
            row.Controls.Add(done); row.Controls.Add(back);
            flow.Controls.Add(row);
            status = Text_("", 9f, FontStyle.Regular, null, 0);
            status.Margin = new Padding(0, Theme.S(10), 0, 0);
            flow.Controls.Add(status);
            back.Click += (s, e) => ShowStep1();
            done.Select();
            done.Click += (s, e) =>
            {
                done.Enabled = false;
                SetStatus("Koppelen…", false);
                Run(() => HubClient.FinishPairing(ip, code, verifier), token => { pendings.Remove(ip); onPaired(ip, token); }, ex =>
                {
                    var he = ex as HubException;
                    if (he == null || he.Status < 400 || he.Status >= 500) { done.Enabled = true; SetStatus(ex.Message, true); return; }
                    var why = he.Detail.Length > 0 ? " (antwoord van de hub: " + he.Status + " " + he.Detail + ")" : " (antwoord van de hub: " + he.Status + ")";
                    // Mogelijk is de code verlopen: vraag stilletjes een nieuwe aan. Lukt dat niet, dan geldt de oude nog.
                    var address = ip; var v = HubClient.NewVerifier();
                    Run(() => HubClient.StartPairing(address, v), c =>
                    {
                        Remember(address, c, v); code = c; verifier = v; done.Enabled = true;
                        SetStatus("Nog niet gelukt. Druk nu kort op de knop onder op de hub en klik dan meteen op Klaar." + why, true);
                    }, ex2 =>
                    {
                        done.Enabled = true;
                        SetStatus("Nog niet gelukt. Druk kort op de knop onder op de hub en klik dan meteen op Klaar." + why, true);
                    });
                });
            };
            RelayoutCard();
        }

        void Run<T>(Func<T> work, Action<T> done, Action<Exception> fail)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { var r = work(); BeginInvoke((Action)(() => done(r))); }
                catch (Exception ex) { try { BeginInvoke((Action)(() => fail(ex))); } catch { } }
            });
        }

        void RelayoutCard()
        {
            int w = Theme.S(520);
            card.Width = w;
            foreach (Control c in flow.Controls) c.PerformLayout();
            flow.PerformLayout();
            int bottom = 0;
            foreach (Control c in flow.Controls) bottom = Math.Max(bottom, c.Bottom + c.Margin.Bottom);
            int h = bottom + Theme.S(52) + Theme.S(4);
            card.Size = new Size(w, h);
            card.Location = new Point(Math.Max(Theme.S(20), (ClientSize.Width - w) / 2), Math.Max(Theme.S(20), (ClientSize.Height - h) / 3));
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (card != null) RelayoutCard(); }
    }
}
