using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SonosPresence
{
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(30, 31, 34), Panel = Color.FromArgb(43, 45, 49), Field = Color.FromArgb(56, 58, 64);
        public static readonly Color Text = Color.FromArgb(242, 243, 245), Muted = Color.FromArgb(181, 186, 193), Faint = Color.FromArgb(128, 132, 142);
        public static readonly Color Accent = Color.FromArgb(88, 101, 242), Green = Color.FromArgb(35, 165, 90), Red = Color.FromArgb(242, 63, 67), Orange = Color.FromArgb(240, 178, 50);
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var path = new GraphicsPath(); float d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure(); return path;
        }
    }

    // Draws the Discord card from the exact activity that is sent, so what you see here is what your friends see.
    public sealed class DiscordPreview : Control
    {
        Dictionary<string, object> activity;
        Track track = new Track();
        Settings settings = new Settings();
        bool coverOnDiscord;
        string empty = "";
        byte[] coverBytes; Image cover;
        public DiscordPreview()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Back;
        }
        public void Display(Track t, Settings s, string reason)
        {
            track = t; settings = s;
            string publicCover = s.UseCovers ? PublicCovers.PublicUrl(t.PublicCover) : "";
            coverOnDiscord = publicCover.Length > 0 || (s.UseCovers && t.CoverPending);
            activity = ActivityBuilder.Build(t, s, publicCover, 0);
            empty = reason;
            if (!ReferenceEquals(coverBytes, t.Cover))
            {
                coverBytes = t.Cover; var old = cover; cover = null;
                if (coverBytes != null) try { using (var buffer = new MemoryStream(coverBytes)) using (var image = Image.FromStream(buffer)) cover = new Bitmap(image); } catch { }
                if (old != null) old.Dispose();
            }
            Invalidate();
        }
        static string Get(Dictionary<string, object> d, string key) { object v; return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : ""; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Back);
            float scale = Width / 400f; g.ScaleTransform(scale, scale);
            float height = Height / scale;
            using (var panel = new SolidBrush(Theme.Panel)) using (var path = Theme.Round(new RectangleF(0, 0, 400, height - 1), 10)) g.FillPath(panel, path);
            using (var small = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var body = new Font("Segoe UI", 9.5f))
            using (var bold = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            using (var text = new SolidBrush(Theme.Text)) using (var muted = new SolidBrush(Theme.Muted)) using (var faint = new SolidBrush(Theme.Faint))
            {
                var ellipsis = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                if (activity == null)
                {
                    g.DrawString("Rien n’est affiché sur Discord", bold, text, new RectangleF(20, 24, 360, 24), ellipsis);
                    g.DrawString(empty, body, muted, new RectangleF(20, 52, 360, 60));
                    return;
                }
                var assets = activity.ContainsKey("assets") ? activity["assets"] as Dictionary<string, object> : null;
                g.DrawString(Get(activity, "name") == "Sonos" ? "ÉCOUTE SONOS" : ("ÉCOUTE " + Get(activity, "name")).ToUpperInvariant(), small, muted, new RectangleF(16, 14, 368, 18), ellipsis);
                // Cover: the local copy is shown only when Discord also gets a public cover, as on Discord itself.
                var art = new RectangleF(16, 40, 92, 92);
                using (var clip = Theme.Round(art, 8))
                {
                    if (cover != null && coverOnDiscord) { g.SetClip(clip); g.DrawImage(cover, art); g.ResetClip(); }
                    else using (var placeholder = new SolidBrush(Theme.Field)) using (var note = new Font("Segoe UI Symbol", 30)) { g.FillPath(placeholder, clip); g.DrawString("♪", note, faint, art, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }); }
                }
                string smallText = assets == null ? "" : Get(assets, "small_text");
                if (smallText.Length > 0)
                {
                    var badge = new RectangleF(art.Right - 22, art.Bottom - 22, 28, 28);
                    using (var ring = new SolidBrush(Theme.Panel)) g.FillEllipse(ring, badge);
                    using (var dot = new SolidBrush(Theme.Field)) g.FillEllipse(dot, RectangleF.Inflate(badge, -3, -3));
                    using (var glyph = new Font("Segoe UI Emoji", 9)) g.DrawString(track.Paused ? "⏸" : track.Station.Length > 0 ? "📻" : "🔊", glyph, text, badge, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
                }
                float x = 122, w = 262;
                g.DrawString(Get(activity, "details"), bold, text, new RectangleF(x, 42, w, 22), ellipsis);
                g.DrawString(Get(activity, "state"), body, muted, new RectangleF(x, 66, w, 20), ellipsis);
                string album = assets == null ? "" : Get(assets, "large_text");
                if (album.Length > 0) g.DrawString(album, body, muted, new RectangleF(x, 88, w, 20), ellipsis);
                if (smallText.Length > 0) g.DrawString(smallText, small, faint, new RectangleF(x, 112, w, 18), ellipsis);
                float y = 146;
                if (activity.ContainsKey("timestamps") && track.Duration > 0)
                {
                    int position = (int)Math.Min(track.Duration, track.Position + (DateTime.UtcNow - track.Captured).TotalMilliseconds);
                    using (var rail = new SolidBrush(Theme.Field)) using (var rp = Theme.Round(new RectangleF(16, y + 8, 368, 4), 2)) g.FillPath(rail, rp);
                    float done = Math.Max(4, 368f * position / track.Duration);
                    using (var fill = new SolidBrush(Theme.Text)) using (var fp = Theme.Round(new RectangleF(16, y + 8, done, 4), 2)) g.FillPath(fill, fp);
                    g.DrawString(Clock(position), small, muted, 14, y + 16);
                    var right = new StringFormat { Alignment = StringAlignment.Far };
                    g.DrawString(Clock(track.Duration), small, muted, new RectangleF(16, y + 16, 368, 18), right);
                    y += 44;
                }
                else if (track.Paused) { g.DrawString("En pause", small, muted, 16, y); y += 26; }
                var buttons = activity.ContainsKey("buttons") ? activity["buttons"] as object[] : null;
                if (buttons != null && buttons.Length > 0)
                {
                    var b = buttons[0] as Dictionary<string, object>;
                    var box = new RectangleF(16, y, 368, 32);
                    using (var fill = new SolidBrush(Theme.Field)) using (var bp = Theme.Round(box, 6)) g.FillPath(fill, bp);
                    g.DrawString(Get(b, "label"), body, text, box, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
                    y += 40;
                }
                // Member list line under the nickname, following the "Sous le pseudo" setting.
                y += 6;
                using (var line = new Pen(Theme.Field)) g.DrawLine(line, 16, y, 384, y);
                y += 12;
                using (var avatar = new SolidBrush(Theme.Accent)) g.FillEllipse(avatar, 16, y, 34, 34);
                using (var online = new SolidBrush(Theme.Green)) using (var ring = new Pen(Theme.Panel, 3)) { g.FillEllipse(online, 40, y + 24, 11, 11); g.DrawEllipse(ring, 40, y + 24, 11, 11); }
                g.DrawString("Ton pseudo", bold, text, 60, y - 1);
                int display = Convert.ToInt32(activity["status_display_type"]);
                string under = display == 2 ? Get(activity, "details") : display == 1 ? Get(activity, "state") : Get(activity, "name");
                g.DrawString("Écoute " + under, small, muted, new RectangleF(60, y + 19, 320, 18), ellipsis);
                if (settings.UseCovers && !coverOnDiscord)
                    g.DrawString("Pas de pochette publique pour ce titre : Discord l’affiche sans image.", small, faint, new RectangleF(16, height - 26, 368, 18), ellipsis);
                else if (buttons != null && buttons.Length > 0)
                    g.DrawString("Le bouton n’est visible que par les autres.", small, faint, new RectangleF(16, height - 26, 368, 18), ellipsis);
            }
        }
        static string Clock(int ms) { var t = TimeSpan.FromMilliseconds(ms); return ((int)t.TotalMinutes) + ":" + t.Seconds.ToString("00"); }
        protected override void Dispose(bool disposing) { if (disposing && cover != null) cover.Dispose(); base.Dispose(disposing); }
    }

    public sealed class MainForm : Form
    {
        readonly Bridge bridge;
        readonly NotifyIcon tray;
        readonly Icon appIcon;
        readonly Timer timer = new Timer();
        readonly DiscordPreview preview = new DiscordPreview();
        readonly Label source = new Label(), discord = new Label(), error = new Label();
        readonly ComboBox room = new ComboBox(), mode = new ComboBox();
        readonly CheckedListBox excluded = new CheckedListBox();
        readonly CheckBox enabled = new CheckBox(), paused = new CheckBox(), cover = new CheckBox(), button = new CheckBox(), roomHover = new CheckBox(), startup = new CheckBox();
        readonly TextBox id = new TextBox(), ip = new TextBox();
        bool exiting, loading;
        string roomSignature = "";
        public MainForm(Bridge value)
        {
            bridge = value;
            Text = "Sonos Presence"; Font = new Font("Segoe UI", 9.5f); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(900, 600); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; BackColor = Theme.Back; ForeColor = Theme.Text;
            appIcon = MakeIcon(); Icon = appIcon;

            var title = Add(new Label { Text = "Sonos Presence", Font = new Font("Segoe UI", 16, FontStyle.Bold) }, 24, 16, 300, 34);
            Add(new Label { Text = "v" + Program.Version, ForeColor = Theme.Faint }, 24 + TextRenderer.MeasureText("Sonos Presence", title.Font).Width, 28, 60, 20);
            Add(Section("APERÇU SUR DISCORD"), 24, 64, 400, 20);
            Add(preview, 24, 88, 400, 380);
            Add(source, 24, 480, 400, 40); Add(discord, 24, 522, 400, 40);
            source.ForeColor = discord.ForeColor = Theme.Muted;

            int x = 460, w = 416;
            Add(Section("PIÈCE"), x, 64, w, 20);
            Style(room); Add(room, x, 88, w, 28);
            Add(new Label { Text = "Pièces ignorées en mode automatique", ForeColor = Theme.Muted }, x, 124, w, 20);
            excluded.BackColor = Theme.Panel; excluded.ForeColor = Theme.Text; excluded.BorderStyle = BorderStyle.None; excluded.CheckOnClick = true; excluded.IntegralHeight = false;
            Add(excluded, x, 146, w, 62);

            Add(Section("AFFICHAGE"), x, 222, w, 20);
            Add(new Label { Text = "Sous le pseudo", ForeColor = Theme.Muted }, x, 250, 130, 22);
            Style(mode); mode.Items.AddRange(new object[] { "Titre", "Artiste", "Titre + artiste" }); Add(mode, x + 140, 246, w - 140, 28);
            Toggle(enabled, "Partager mon écoute", x, 284); Toggle(paused, "Garder la fiche en pause", x + 210, 284);
            Toggle(cover, "Pochettes", x, 312); Toggle(button, "Bouton « Écouter sur… »", x + 210, 312);
            Toggle(roomHover, "Pièce au survol de la pochette", x, 340); Toggle(startup, "Démarrer avec Windows", x + 210, 340);

            Add(Section("AVANCÉ"), x, 384, w, 20);
            Add(new Label { Text = "Application ID Discord", ForeColor = Theme.Muted }, x, 412, 160, 22); Field(id, x + 170, 408, w - 170);
            Add(new Label { Text = "IP d’une enceinte", ForeColor = Theme.Muted }, x, 448, 160, 22); Field(ip, x + 170, 444, w - 170 - 112);
            var discover = Flat("Rechercher", false); Add(discover, x + w - 104, 443, 104, 28); discover.Click += delegate { bridge.Discover(); };
            error.ForeColor = Theme.Red; Add(error, x, 480, w, 40);
            Add(new Label { Text = "Les réglages s’appliquent tout de suite.", ForeColor = Theme.Faint }, x, 548, 260, 22);
            var hide = Flat("Réduire", true); Add(hide, x + w - 120, 540, 120, 34); hide.Click += delegate { Hide(); };

            LoadSettings(bridge.Settings);
            room.SelectedIndexChanged += delegate { Apply(); };
            mode.SelectedIndexChanged += delegate { Apply(); };
            excluded.ItemCheck += delegate { if (!loading) BeginInvoke(new Action(Apply)); }; // checked state changes after the event
            foreach (var box in new[] { enabled, paused, cover, button, roomHover, startup }) box.CheckedChanged += delegate { Apply(); };
            foreach (var field in new[] { id, ip })
            {
                field.Leave += delegate { Apply(); };
                field.KeyDown += delegate(object sender, KeyEventArgs args) { if (args.KeyCode == Keys.Enter) { args.SuppressKeyPress = true; Apply(); } };
            }

            var menu = new ContextMenuStrip(); menu.Opening += delegate { BuildMenu(menu); }; BuildMenu(menu);
            tray = new NotifyIcon { Icon = appIcon, Text = "Sonos Presence", ContextMenuStrip = menu, Visible = true }; tray.DoubleClick += delegate { Open(); };
            FormClosing += delegate(object sender, FormClosingEventArgs args) { if (!exiting && args.CloseReason == CloseReason.UserClosing) { args.Cancel = true; Hide(); } };
            timer.Interval = 1000; timer.Tick += delegate { RefreshState(); }; timer.Start(); RefreshState();
        }

        T Add<T>(T control, int x, int y, int width, int height) where T : Control { control.SetBounds(x, y, width, height); Controls.Add(control); return control; }
        static Label Section(string text) { return new Label { Text = text, ForeColor = Theme.Faint, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) }; }
        static void Style(ComboBox box) { box.DropDownStyle = ComboBoxStyle.DropDownList; box.FlatStyle = FlatStyle.Flat; box.BackColor = Theme.Field; box.ForeColor = Theme.Text; }
        void Toggle(CheckBox box, string text, int x, int y) { box.Text = text; box.ForeColor = Theme.Text; box.FlatStyle = FlatStyle.Flat; Add(box, x, y, 205, 26); }
        void Field(TextBox box, int x, int y, int width) { box.BackColor = Theme.Field; box.ForeColor = Theme.Text; box.BorderStyle = BorderStyle.FixedSingle; Add(box, x, y, width, 28); }
        static Button Flat(string text, bool primary)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = primary ? Theme.Accent : Theme.Field, ForeColor = Color.White, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = 0; return b;
        }

        void LoadSettings(Settings s)
        {
            loading = true;
            id.Text = s.ApplicationId; ip.Text = s.SpeakerIp; mode.SelectedIndex = Math.Max(0, Math.Min(2, s.DisplayMode));
            enabled.Checked = s.Enabled; paused.Checked = s.ShowPaused; cover.Checked = s.UseCovers; button.Checked = s.ShowButton; roomHover.Checked = s.ShowRoom; startup.Checked = s.AutoStart;
            loading = false;
        }
        void Apply()
        {
            if (loading) return;
            string appId = id.Text.Trim(), speaker = ip.Text.Trim(); ulong number;
            if (!ulong.TryParse(appId, out number) || appId.Length < 17 || appId.Length > 20) { error.Text = "Application ID Discord invalide : réglage non appliqué."; return; }
            if (speaker.Length > 0 && !SonosClient.ValidIp(speaker)) { error.Text = "Adresse IPv4 d’enceinte invalide, ou laisse le champ vide."; return; }
            var s = bridge.Settings.Copy();
            var selected = room.SelectedItem as Room;
            s.ApplicationId = appId; s.SpeakerIp = speaker; s.RoomUuid = selected == null ? "" : selected.Uuid; s.DisplayMode = mode.SelectedIndex;
            s.Enabled = enabled.Checked; s.ShowPaused = paused.Checked; s.UseCovers = cover.Checked; s.ShowButton = button.Checked; s.ShowRoom = roomHover.Checked; s.AutoStart = startup.Checked;
            s.ExcludedRooms = new List<string>();
            foreach (var item in excluded.CheckedItems) { var r = item as Room; if (r != null) s.ExcludedRooms.Add(r.Uuid); }
            Save(s);
        }
        void Save(Settings s)
        {
            try
            {
                using (var run = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run"))
                {
                    if (s.AutoStart) run.SetValue("SonosPresence", "\"" + Application.ExecutablePath + "\" --tray"); else run.DeleteValue("SonosPresence", false);
                }
                bridge.Configure(s); error.Text = "";
            }
            catch (Exception ex) { error.Text = "Enregistrement impossible : " + ex.Message; }
        }

        void BuildMenu(ContextMenuStrip menu)
        {
            var s = bridge.Settings; var current = bridge.Current;
            menu.Items.Clear();
            if (current.Title.Length > 0) menu.Items.Add(new ToolStripMenuItem((current.Paused ? "⏸ " : "♪ ") + ActivityBuilder.Compact(current, 2)) { Enabled = false });
            var share = new ToolStripMenuItem("Partager mon écoute") { Checked = s.Enabled };
            share.Click += delegate { Quick(delegate(Settings x) { x.Enabled = !x.Enabled; }); };
            menu.Items.Add(share);
            var rooms = new ToolStripMenuItem("Pièce à suivre");
            var auto = new ToolStripMenuItem("Automatique — dernière pièce lancée") { Checked = s.RoomUuid.Length == 0 };
            auto.Click += delegate { Quick(delegate(Settings x) { x.RoomUuid = ""; }); };
            rooms.DropDownItems.Add(auto);
            foreach (var entry in bridge.Rooms)
            {
                string uuid = entry.Uuid;
                var item = new ToolStripMenuItem(entry.Name) { Checked = uuid == s.RoomUuid };
                item.Click += delegate { Quick(delegate(Settings x) { x.RoomUuid = uuid; }); };
                rooms.DropDownItems.Add(item);
            }
            menu.Items.Add(rooms);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Ouvrir Sonos Presence", null, delegate { Open(); });
            menu.Items.Add("Rechercher les enceintes", null, delegate { bridge.Discover(); });
            menu.Items.Add("Quitter et retirer l’activité", null, delegate { exiting = true; Close(); });
        }
        void Quick(Action<Settings> change)
        {
            var s = bridge.Settings.Copy(); change(s); Save(s);
            LoadSettings(s); roomSignature = "";
        }
        void Open() { Show(); WindowState = FormWindowState.Normal; Activate(); }

        void RefreshState()
        {
            var current = bridge.Current; var s = bridge.Settings;
            source.Text = "● Sonos : " + bridge.SourceStatus; discord.Text = "● Discord : " + bridge.DiscordStatus;
            preview.Display(current, s, s.Enabled ? bridge.SourceStatus : "Le partage est désactivé.");
            string tip = current.Title.Length > 0 ? (current.Paused ? "⏸ " : "♪ ") + ActivityBuilder.Compact(current, 2) : "Sonos Presence";
            tray.Text = tip.Length > 63 ? tip.Substring(0, 62) + "…" : tip; // Windows limit
            List<Room> rooms = bridge.Rooms;
            string signature = string.Join("|", rooms.ConvertAll(delegate(Room r) { return r.Uuid + r.Name; }).ToArray()) + "#" + s.RoomUuid + "#" + string.Join(",", s.ExcludedRooms.ToArray());
            if (signature == roomSignature) return;
            roomSignature = signature; loading = true;
            room.Items.Clear(); room.Items.Add("Automatique — dernière pièce lancée"); room.SelectedIndex = 0;
            excluded.Items.Clear();
            foreach (var entry in rooms)
            {
                room.Items.Add(entry); if (entry.Uuid == s.RoomUuid) room.SelectedIndex = room.Items.Count - 1;
                excluded.Items.Add(entry, s.ExcludedRooms.Contains(entry.Uuid));
            }
            excluded.Enabled = room.SelectedIndex == 0;
            loading = false;
        }

        static Icon MakeIcon()
        {
            using (var bitmap = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bitmap))
            using (var brush = new SolidBrush(Theme.Accent))
            using (var font = new Font("Segoe UI Symbol", 17, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.FillEllipse(brush, 1, 1, 30, 30);
                g.DrawString("♪", font, Brushes.White, new RectangleF(0, 1, 32, 32), format);
                return Icon.FromHandle(bitmap.GetHicon()); // created once, lives as long as the process
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); tray.Visible = false; tray.Dispose(); bridge.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
