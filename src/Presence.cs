using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SonosPresence
{
    public class Settings
    {
        public string ApplicationId = "1556654451274678362";
        public string SpeakerIp = "";
        public string RoomUuid = "";
        public bool AutoStart = false;
        public int DisplayMode = 0;
        public bool Enabled = true;
        public bool ShowPaused = true;
        public bool UseCovers = true;
        public bool ShowButton = true;
        public bool ShowRoom = true;
        public List<string> ExcludedRooms = new List<string>();
        public string FallbackImage = "";
        public Settings Copy() { var copy = (Settings)MemberwiseClone(); copy.ExcludedRooms = new List<string>(ExcludedRooms ?? new List<string>()); return copy; }
    }

    public class Track
    {
        public string File = "", Title = "", Artist = "", Album = "", Station = "", Rooms = "";
        public bool CoverPending;
        public int Position, Duration;
        public bool Playing, Paused;
        public byte[] Cover;
        public string PublicCover = "";
        public DateTime Captured = DateTime.UtcNow;
        public string Key { get { return File + "\n" + Title + "\n" + Artist + "\n" + Album; } }
    }

    public static class ActivityBuilder
    {
        public const string PauseImage = "https://cdn.jsdelivr.net/gh/jdecked/twemoji@17.0.2/assets/72x72/23f8.png";
        public const string SpeakerImage = "https://cdn.jsdelivr.net/gh/jdecked/twemoji@17.0.2/assets/72x72/1f50a.png";
        public const string RadioImage = "https://cdn.jsdelivr.net/gh/jdecked/twemoji@17.0.2/assets/72x72/1f4fb.png";
        public static string Trim(string value)
        {
            value = (value ?? "").Replace('\0', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (value.Length > 128) value = value.Substring(0, char.IsHighSurrogate(value[127]) ? 127 : 128);
            return value;
        }
        public static string Compact(Track t, int mode)
        {
            return Trim(mode == 0 ? t.Title : mode == 1 ? t.Artist : t.Title + " — " + t.Artist);
        }
        public static Dictionary<string, object> Build(Track t, Settings s, string cover, long start)
        {
            if (!s.Enabled || (!t.Playing && !(t.Paused && s.ShowPaused)) || string.IsNullOrEmpty(t.File)) return null;
            var activity = new Dictionary<string, object> {
                {"type", 2}, {"name", s.DisplayMode == 2 ? Compact(t, 2) : "Sonos"}, {"status_display_type", s.DisplayMode == 0 ? 2 : s.DisplayMode == 1 ? 1 : 0},
                {"details", Trim(t.Title)},
                {"state", Trim(t.Artist)},
                {"instance", false}
            };
            // Listening cards render large_text as the album row in current Discord.
            var assets = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(cover)) assets["large_image"] = cover;
            else if (!string.IsNullOrWhiteSpace(s.FallbackImage)) assets["large_image"] = s.FallbackImage;
            assets["large_text"] = Trim(t.Album);
            if (t.Paused) { assets["small_image"] = PauseImage; assets["small_text"] = "En pause" + (s.ShowRoom && t.Rooms.Length > 0 ? " — " + Trim(t.Rooms) : ""); }
            else if (s.ShowRoom && t.Rooms.Length > 0) { assets["small_image"] = t.Station.Length > 0 ? RadioImage : SpeakerImage; assets["small_text"] = Trim(t.Rooms); }
            if (assets.ContainsKey("large_image") || assets.ContainsKey("small_image")) activity["assets"] = assets;
            string service = "", link = s.ShowButton ? PublicCovers.SongLink(t.File, out service) : "";
            if (link.Length > 0) // Discord shows activity buttons to other people, not on your own profile.
                activity["buttons"] = new object[] { new Dictionary<string, object> { {"label", "Écouter sur " + service}, {"url", link} } };
            if (t.Playing && t.Duration > 0)
                activity["timestamps"] = new Dictionary<string, object> { {"start", start}, {"end", start + (long)Math.Ceiling(t.Duration / 1000.0)} };
            return activity;
        }
    }

    // No account token or OAuth secret is read. Only the local Discord IPC pipe is used.
    public sealed class DiscordRpc : IDisposable
    {
        NamedPipeClientStream pipe;
        readonly string prefix;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        public DiscordRpc(string pipePrefix = "discord-ipc-") { prefix = pipePrefix; }
        public bool Connected { get { return pipe != null && pipe.IsConnected; } }
        public Dictionary<string, object> LastResponse { get; private set; }
        public void Connect(string applicationId)
        {
            Dispose();
            for (int i = 0; i < 10; i++)
            {
                var candidate = new NamedPipeClientStream(".", prefix + i, PipeDirection.InOut, PipeOptions.Asynchronous);
                try { candidate.Connect(100); pipe = candidate; break; }
                catch (TimeoutException) { candidate.Dispose(); }
                catch (IOException) { candidate.Dispose(); }
            }
            if (pipe == null) throw new IOException("Discord desktop n’est pas ouvert ou son accès est indisponible.");
            try
            {
                Write(0, json.Serialize(new { v = 1, client_id = applicationId }));
                var ready = Read();
                if (!ready.ContainsKey("evt") || Convert.ToString(ready["evt"]) != "READY")
                    throw new IOException("Discord a refusé la connexion. Vérifier l’Application ID.");
            }
            catch { Dispose(); throw; }
        }
        public void Set(Dictionary<string, object> activity)
        {
            string nonce = Guid.NewGuid().ToString("N");
            try
            {
                Write(1, json.Serialize(new { cmd = "SET_ACTIVITY", args = new { pid = Process.GetCurrentProcess().Id, activity = activity }, nonce = nonce }));
                for (int i = 0; i < 20; i++)
                {
                    var response = Read();
                    if (!response.ContainsKey("nonce") || Convert.ToString(response["nonce"]) != nonce) continue;
                    if (response.ContainsKey("evt") && Convert.ToString(response["evt"]) == "ERROR")
                    {
                        var data = response.ContainsKey("data") ? response["data"] as Dictionary<string, object> : null;
                        throw new IOException("Discord : " + (data != null && data.ContainsKey("message") ? Convert.ToString(data["message"]) : "commande refusée"));
                    }
                    LastResponse = response;
                    return;
                }
                throw new IOException("Réponse Discord inattendue.");
            }
            catch { Dispose(); throw; }
        }
        void Wait(Task task)
        {
            if (!task.Wait(2500)) { Dispose(); throw new IOException("Discord ne répond pas."); }
            task.GetAwaiter().GetResult();
        }
        void Write(int opcode, string text) { WriteBytes(opcode, Encoding.UTF8.GetBytes(text)); }
        void WriteBytes(int opcode, byte[] bytes)
        {
            byte[] frame = new byte[8 + bytes.Length];
            Buffer.BlockCopy(BitConverter.GetBytes(opcode), 0, frame, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(bytes.Length), 0, frame, 4, 4);
            Buffer.BlockCopy(bytes, 0, frame, 8, bytes.Length);
            Wait(pipe.WriteAsync(frame, 0, frame.Length));
        }
        byte[] ReadBytes(int count)
        {
            byte[] bytes = new byte[count];
            for (int offset = 0; offset < count;)
            {
                var read = pipe.ReadAsync(bytes, offset, count - offset);
                Wait(read);
                if (read.Result == 0) throw new IOException("Discord déconnecté.");
                offset += read.Result;
            }
            return bytes;
        }
        Dictionary<string, object> Read()
        {
            for (int n = 0; n < 20; n++)
            {
                byte[] header = ReadBytes(8);
                int opcode = BitConverter.ToInt32(header, 0), length = BitConverter.ToInt32(header, 4);
                if (length < 0 || length > 1024 * 1024) throw new IOException("Trame Discord invalide.");
                byte[] body = ReadBytes(length);
                if (opcode == 3) { WriteBytes(4, body); continue; }
                if (opcode == 2) throw new IOException("Discord a fermé la connexion.");
                if (opcode != 1) throw new IOException("Trame Discord inattendue.");
                return json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(body));
            }
            throw new IOException("Trop de trames Discord.");
        }
        public void Dispose() { var old = pipe; pipe = null; if (old != null) old.Dispose(); }
    }

    public static class CoverCache
    {
        public static byte[] Resize(byte[] bytes)
        {
            using (var input = new MemoryStream(bytes))
            using (var source = Image.FromStream(input))
            {
                double ratio = Math.Min(1.0, 512.0 / Math.Max(source.Width, source.Height));
                using (var bitmap = new Bitmap(Math.Max(1, (int)(source.Width * ratio)), Math.Max(1, (int)(source.Height * ratio))))
                using (var graphics = Graphics.FromImage(bitmap))
                using (var output = new MemoryStream())
                {
                    graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    graphics.Clear(Color.White);
                    graphics.DrawImage(source, 0, 0, bitmap.Width, bitmap.Height);
                    ImageCodecInfo codec = null;
                    foreach (var item in ImageCodecInfo.GetImageEncoders()) if (item.MimeType == "image/jpeg") codec = item;
                    using (var parameters = new EncoderParameters(1))
                    {
                        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                        bitmap.Save(output, codec, parameters);
                    }
                    return output.ToArray();
                }
            }
        }
    }

    public sealed class PresenceEngine : IDisposable
    {
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Thread worker;
        readonly Action<string> status;
        readonly DiscordRpc rpc = new DiscordRpc();
        volatile bool closed;
        Settings settings = new Settings();
        Track track = new Track();
        public PresenceEngine(Action<string> report)
        {
            status = report;
            worker = new Thread(Run) { IsBackground = true, Name = "Sonos Discord Presence" }; worker.Start();
        }
        public void Update(Track t, Settings s) { lock (gate) { track = t; settings = s; } wake.Set(); }
        void Run()
        {
            string client = "", sent = "", anchorKey = "", sentTrack = "", holdKey = "";
            DateTime holdSince = DateTime.MinValue;
            long start = 0;
            // Discord accepts about 5 activity updates per 20 seconds: wait 4.5 s only after a command or an error.
            DateTime next = DateTime.MinValue;
            var json = new JavaScriptSerializer();
            while (!closed)
            {
                TimeSpan wait = next - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) { wake.WaitOne(wait); continue; }
                Settings s; Track t;
                lock (gate) { s = settings; t = track; }
                bool throttle = false;
                try
                {
                    if (client != s.ApplicationId) { rpc.Dispose(); client = s.ApplicationId; sent = ""; }
                    bool active = s.Enabled && (t.Playing || (t.Paused && s.ShowPaused)) && !string.IsNullOrEmpty(t.File) && (DateTime.UtcNow - t.Captured).TotalSeconds < 15;
                    ulong id;
                    if (!active)
                    {
                        if (rpc.Connected && sent != "null") { rpc.Set(null); sent = "null"; throttle = true; }
                        status(s.Enabled ? "En attente de lecture" : "Partage désactivé");
                    }
                    else if (!ulong.TryParse(client, out id) || client.Length < 17 || client.Length > 20) status("Renseigner l’Application ID dans les réglages");
                    else if (s.UseCovers && t.CoverPending && t.Key != sentTrack && Hold(t.Key, ref holdKey, ref holdSince))
                        status("Recherche de la pochette…"); // new song: wait up to 3 s so title and cover appear together
                    else
                    {
                        if (!rpc.Connected) { throttle = true; rpc.Connect(client); sent = ""; }
                        long candidate = (long)(t.Captured - new DateTime(1970, 1, 1)).TotalSeconds - t.Position / 1000;
                        string key = t.Key + "\n" + t.Playing;
                        if (key != anchorKey || Math.Abs(candidate - start) > 2) { start = candidate; anchorKey = key; }
                        string cover = s.UseCovers ? PublicCovers.PublicUrl(t.PublicCover) : "";
                        var activity = ActivityBuilder.Build(t, s, cover, start);
                        string signature = json.Serialize(activity);
                        if (signature != sent) { rpc.Set(activity); sent = signature; sentTrack = t.Key; holdKey = ""; throttle = true; }
                        status("Connecté à Discord — " + (s.UseCovers ? cover.Length > 0 ? "pochette publique" : "pochette publique en recherche ou indisponible" : "pochettes désactivées"));
                    }
                }
                catch (Exception ex) { status(ex.GetBaseException().Message); rpc.Dispose(); sent = ""; throttle = true; }
                if (throttle) next = DateTime.UtcNow.AddMilliseconds(4500);
                else wake.WaitOne(holdKey.Length > 0 ? 250 : 1000);
            }
            try { if (rpc.Connected) rpc.Set(null); } catch { }
            rpc.Dispose();
        }
        public static bool Hold(string key, ref string holdKey, ref DateTime holdSince)
        {
            if (holdKey != key) { holdKey = key; holdSince = DateTime.UtcNow; }
            if ((DateTime.UtcNow - holdSince).TotalSeconds < 3) return true;
            return false;
        }
        public void Dispose()
        {
            if (closed) return;
            closed = true; wake.Set();
            if (Thread.CurrentThread != worker) worker.Join(2500); // lets the worker clear the Discord card
        }
    }
}

