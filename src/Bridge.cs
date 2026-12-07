using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace SonosPresence
{
    public sealed class Bridge : IDisposable
    {
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SonosPresence");
        public static readonly string ConfigPath = Path.Combine(Folder, "settings.json");
        readonly object gate = new object(), logGate = new object();
        readonly PresenceEngine engine;
        readonly PublicCovers publicCovers;
        readonly SonosEvents events;
        readonly Thread worker;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile bool closed, refreshRequested = true;
        Settings settings;
        List<Room> rooms = new List<Room>();
        Track current = new Track();
        public string SourceStatus = "Connexion à Sonos…", DiscordStatus = "En attente";
        string lastSource = "", lastDiscord = "";
        public Bridge(Settings initial)
        {
            settings = initial; Directory.CreateDirectory(Folder);
            publicCovers = new PublicCovers(Log, delegate { wake.Set(); });
            events = new SonosEvents(delegate { wake.Set(); }, Log);
            engine = new PresenceEngine(delegate(string state) { DiscordStatus = state; if (lastDiscord != state) { lastDiscord = state; Log("Discord : " + state); } });
            worker = new Thread(Run) { IsBackground = true, Name = "Sonos metadata" }; worker.Start();
        }
        public Settings Settings { get { lock (gate) return settings; } }
        public List<Room> Rooms { get { lock (gate) return new List<Room>(rooms); } }
        public Track Current { get { lock (gate) return current; } }
        public void Configure(Settings value)
        {
            lock (gate) settings = value;
            Directory.CreateDirectory(Folder);
            File.WriteAllText(ConfigPath, new JavaScriptSerializer().Serialize(value));
            refreshRequested = true; wake.Set();
        }
        public void Discover() { refreshRequested = true; wake.Set(); }
        void State(string value) { SourceStatus = value; if (lastSource != value) { lastSource = value; Log("Sonos : " + value); } }
        void Log(string value)
        {
            try { lock (logGate) {
                string file = Path.Combine(Folder, "presence.log");
                if (File.Exists(file) && new FileInfo(file).Length > 200000)
                {
                    string old = Path.Combine(Folder, "presence.old.log");
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(file, old);
                }
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + value + Environment.NewLine);
            } } catch { }
        }
        void Run()
        {
            DateTime refresh = DateTime.MinValue, coverRetry = DateTime.MinValue;
            string artKey = ""; byte[] art = null;
            var activeSince = new Dictionary<string, DateTime>();
            while (!closed)
            {
                Settings s = Settings; bool idle = false;
                try
                {
                    List<Room> known = Rooms;
                    if (refreshRequested || known.Count == 0 || DateTime.UtcNow >= refresh)
                    {
                        refreshRequested = false; refresh = DateTime.UtcNow.AddSeconds(30);
                        List<Room> detected = null;
                        if (SonosClient.ValidIp(s.SpeakerIp)) try { detected = SonosClient.Rooms(s.SpeakerIp); } catch { }
                        if (detected == null && known.Count > 0) try { detected = SonosClient.Rooms(known[0].Ip); } catch { }
                        if (detected == null)
                        {
                            State("Recherche des enceintes sur le réseau local…");
                            foreach (string ip in SonosClient.Discover()) try { detected = SonosClient.Rooms(ip); if (detected.Count > 0) break; } catch { }
                        }
                        if (detected != null) { lock (gate) rooms = detected; known = detected; }
                        else { lock (gate) rooms = new List<Room>(); known = Rooms; }
                    }
                    if (known.Count == 0) throw new IOException("Aucune enceinte trouvée. Vérifier le réseau ou renseigner son IP.");
                    Room selected = null; Track track = null; string artUrl = "";
                    if (!string.IsNullOrEmpty(s.RoomUuid)) selected = known.Find(delegate(Room room) { return room.Uuid == s.RoomUuid; });
                    else if (known.Count == 1) selected = known[0];
                    else
                    {
                        Follow(AllCoordinators(known));
                        // Automatic mode: follow the group that most recently started playing, and keep it while it stays active.
                        Room latest = null; DateTime latestSince = DateTime.MinValue; var seen = new HashSet<string>();
                        foreach (var room in known) if (!s.ExcludedRooms.Contains(room.Uuid) && seen.Add(room.CoordinatorIp))
                        {
                            string state = SonosClient.State(room);
                            bool on = state == "PLAYING" || (state == "PAUSED_PLAYBACK" && s.ShowPaused);
                            DateTime since;
                            if (!on) { activeSince.Remove(room.CoordinatorIp); continue; }
                            if (!activeSince.TryGetValue(room.CoordinatorIp, out since)) activeSince[room.CoordinatorIp] = since = DateTime.UtcNow;
                            if (latest == null || since > latestSince) { latest = room; latestSince = since; }
                        }
                        if (latest == null)
                        {
                            lock (gate) current = new Track(); engine.Update(new Track(), s);
                            State("Aucune lecture en cours");
                            wake.WaitOne(events.Healthy ? 30000 : 5000); continue;
                        }
                        selected = latest;
                    }
                    if (selected == null) throw new IOException("La pièce choisie est indisponible. Choisir une autre pièce ou le mode automatique.");
                    if (!string.IsNullOrEmpty(s.RoomUuid) || known.Count == 1) Follow(new List<string> { selected.CoordinatorIp });
                    track = SonosClient.Read(selected, out artUrl);
                    string newArtKey = selected.CoordinatorIp + "\n" + artUrl;
                    if (newArtKey != artKey) { artKey = newArtKey; art = null; coverRetry = DateTime.MinValue; }
                    if (s.UseCovers && (track.Playing || track.Paused) && art == null && artUrl.Length > 0 && DateTime.UtcNow >= coverRetry)
                    {
                        coverRetry = DateTime.UtcNow.AddSeconds(15);
                        try { art = PublicCovers.LocalArtwork(selected, artUrl); if (art != null) Log("Pochette Sonos disponible dans le cache local (" + art.Length + " octets)"); }
                        catch (Exception ex) { Log("Lecture pochette : " + ex.GetBaseException().Message); }
                    }
                    track.Cover = art;
                    track.Rooms = GroupName(known, selected);
                    bool pending = false;
                    if (s.UseCovers && s.Enabled && (track.Playing || (track.Paused && s.ShowPaused))) track.PublicCover = publicCovers.Resolve(track, artUrl, out pending);
                    track.CoverPending = pending;
                    lock (gate) current = track;
                    engine.Update(track, s);
                    idle = !track.Playing && !track.Paused;
                    State(selected.Name + (track.Playing ? " — lecture en cours" : track.Paused ? " — en pause" : " — à l’arrêt"));
                }
                catch (Exception ex)
                {
                    var empty = new Track(); lock (gate) current = empty; engine.Update(empty, s);
                    State(ex.GetBaseException().Message); idle = true;
                }
                // Sonos events wake this loop at once; polling stays as a safety net, faster when events do not arrive.
                bool pushed = events.Healthy;
                wake.WaitOne(pushed ? (idle ? 30000 : 10000) : (idle ? 5000 : 2000));
            }
            events.Dispose();
            engine.Dispose();
        }
        bool eventsFailed;
        void Follow(List<string> coordinators)
        {
            if (eventsFailed) return;
            try { events.Follow(coordinators); }
            catch (Exception ex) { eventsFailed = true; Log("Événements Sonos désactivés, lecture périodique seule : " + ex.GetBaseException().Message); }
        }
        // "Chambre" or "Chambre + Salon" for a group, shown when hovering the Discord card.
        static string GroupName(List<Room> rooms, Room selected)
        {
            var names = new List<string>();
            foreach (var room in rooms) if (room.CoordinatorIp == selected.CoordinatorIp && !names.Contains(room.Name)) names.Add(room.Name);
            if (!names.Contains(selected.Name)) names.Insert(0, selected.Name);
            return string.Join(" + ", names.ToArray());
        }
        static List<string> AllCoordinators(List<Room> rooms)
        {
            var result = new List<string>();
            foreach (var room in rooms) if (!result.Contains(room.CoordinatorIp)) result.Add(room.CoordinatorIp);
            return result;
        }
        // Quitting clears the Discord card and ends the Sonos subscriptions before the process exits.
        public void Dispose()
        {
            if (closed) return;
            closed = true; wake.Set();
            engine.Dispose();
            worker.Join(1500);
        }
    }

}
