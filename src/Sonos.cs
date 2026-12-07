using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Xml;

namespace SonosPresence
{
    public sealed class Room
    {
        public string Name, Uuid, Ip, CoordinatorIp;
        public override string ToString() { return Name; }
    }
    public static class SonosClient
    {
        const string Topology = "urn:schemas-upnp-org:service:ZoneGroupTopology:1";
        const string Transport = "urn:schemas-upnp-org:service:AVTransport:1";
        public static XmlDocument Xml(string text)
        {
            var document = new XmlDocument { XmlResolver = null };
            using (var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4 * 1024 * 1024 })) document.Load(reader);
            return document;
        }
        public static string Value(XmlNode node, string name)
        {
            var value = node.SelectSingleNode(".//*[local-name()='" + name + "']");
            return value == null ? "" : value.InnerText;
        }
        public static bool ValidIp(string value)
        {
            IPAddress ip;
            return IPAddress.TryParse(value, out ip) && ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip) && !ip.Equals(IPAddress.Any) && ip.GetAddressBytes()[0] < 224;
        }
        static string Endpoint(string ip, string path)
        {
            if (!ValidIp(ip)) throw new IOException("Adresse IPv4 d’enceinte invalide.");
            return "http://" + ip + ":1400" + path;
        }
        public static XmlDocument Soap(string ip, string service, string path, string action, bool instance)
        {
            // All supported SOAP actions are getters. No Sonos playback control is implemented.
            if (action != "GetZoneGroupState" && action != "GetTransportInfo" && action != "GetPositionInfo" && action != "GetMediaInfo") throw new InvalidOperationException("Action Sonos non autorisée.");
            string body = "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body><u:" + action + " xmlns:u=\"" + service + "\">" + (instance ? "<InstanceID>0</InstanceID>" : "") + "</u:" + action + "></s:Body></s:Envelope>";
            var request = (HttpWebRequest)WebRequest.Create(Endpoint(ip, path));
            request.Method = "POST"; request.Proxy = null; request.Timeout = 3500; request.ReadWriteTimeout = 3500;
            request.ContentType = "text/xml; charset=utf-8";
            request.Headers["SOAPACTION"] = "\"" + service + "#" + action + "\"";
            byte[] bytes = Encoding.UTF8.GetBytes(body); request.ContentLength = bytes.Length;
            using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            using (var response = request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8)) return Xml(reader.ReadToEnd());
        }
        public static List<Room> Rooms(string ip)
        {
            return ParseRooms(Value(Soap(ip, Topology, "/ZoneGroupTopology/Control", "GetZoneGroupState", false), "ZoneGroupState"));
        }
        public static List<Room> ParseRooms(string text)
        {
            var result = new List<Room>(); var document = Xml(text);
            foreach (XmlNode group in document.SelectNodes("//*[local-name()='ZoneGroup']"))
            {
                string coordinator = group.Attributes["Coordinator"] == null ? "" : group.Attributes["Coordinator"].Value;
                var members = new List<Room>(); string coordinatorIp = "";
                foreach (XmlNode member in group.SelectNodes("./*[local-name()='ZoneGroupMember']"))
                {
                    var attrs = member.Attributes; Uri location;
                    if (attrs["Location"] == null || !Uri.TryCreate(attrs["Location"].Value, UriKind.Absolute, out location) || !ValidIp(location.Host)) continue;
                    string uuid = attrs["UUID"] == null ? "" : attrs["UUID"].Value;
                    if (uuid == coordinator) coordinatorIp = location.Host;
                    if (attrs["Invisible"] != null && attrs["Invisible"].Value == "1") continue;
                    members.Add(new Room { Name = attrs["ZoneName"] == null ? location.Host : attrs["ZoneName"].Value, Ip = location.Host, Uuid = uuid });
                }
                foreach (var room in members) { room.CoordinatorIp = coordinatorIp.Length > 0 ? coordinatorIp : room.Ip; result.Add(room); }
            }
            result.Sort(delegate(Room a, Room b) { return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name); });
            return result;
        }
        public static int Milliseconds(string value)
        {
            if (string.IsNullOrEmpty(value) || value == "NOT_IMPLEMENTED") return 0;
            string[] parts = value.Split(':'); int hours, minutes; double seconds;
            if (parts.Length != 3 || !int.TryParse(parts[0], out hours) || !int.TryParse(parts[1], out minutes) || !double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out seconds)) return 0;
            double ms = ((double)hours * 3600 + minutes * 60 + seconds) * 1000;
            return ms > 0 && ms <= int.MaxValue ? (int)ms : 0;
        }
        public static Track ParseTrack(XmlDocument position, string state, out string artwork)
        {
            artwork = "";
            var track = new Track { File = Value(position, "TrackURI"), Duration = Milliseconds(Value(position, "TrackDuration")), Position = Milliseconds(Value(position, "RelTime")), Playing = state == "PLAYING", Paused = state == "PAUSED_PLAYBACK", Captured = DateTime.UtcNow };
            string metadata = Value(position, "TrackMetaData");
            if (!string.IsNullOrEmpty(metadata) && metadata != "NOT_IMPLEMENTED")
            {
                var didl = Xml(metadata);
                track.Title = Value(didl, "title"); track.Artist = Value(didl, "creator"); track.Album = Value(didl, "album"); artwork = Value(didl, "albumArtURI");
                string radio = Value(didl, "streamContent");
                if (!string.IsNullOrWhiteSpace(radio))
                {
                    if (radio.Contains("TYPE=SNG|"))
                    {
                        foreach (var item in radio.Split('|'))
                        {
                            if (item.StartsWith("TITLE ")) track.Title = item.Substring(6);
                            if (item.StartsWith("ARTIST ")) track.Artist = item.Substring(7);
                            if (item.StartsWith("ALBUM ")) track.Album = item.Substring(6);
                        }
                    }
                    else if (string.IsNullOrWhiteSpace(track.Artist) && radio.Contains(" - "))
                    {
                        int split = radio.IndexOf(" - ", StringComparison.Ordinal);
                        track.Artist = radio.Substring(0, split); track.Title = radio.Substring(split + 3);
                    }
                }
            }
            if (string.IsNullOrWhiteSpace(track.Title)) { track.File = ""; track.Playing = false; track.Paused = false; }
            if (track.File.Length == 0 && track.Title.Length > 0) track.File = "sonos:" + track.Title;
            return track;
        }
        public static string State(Room room)
        {
            return Value(Soap(room.CoordinatorIp, Transport, "/MediaRenderer/AVTransport/Control", "GetTransportInfo", true), "CurrentTransportState");
        }
        public static Track Read(Room room, out string artwork)
        {
            string state = State(room);
            var track = ParseTrack(Soap(room.CoordinatorIp, Transport, "/MediaRenderer/AVTransport/Control", "GetPositionInfo", true), state, out artwork);
            if ((state == "PLAYING" || state == "PAUSED_PLAYBACK") && (IsRadio(track.File) || track.Title.Length == 0))
            {
                var media = Soap(room.CoordinatorIp, Transport, "/MediaRenderer/AVTransport/Control", "GetMediaInfo", true);
                string uri = Value(media, "CurrentURI");
                if (IsRadio(uri)) ApplyStation(track, state, StationName(Value(media, "CurrentURIMetaData")), uri);
            }
            return track;
        }
        static readonly string[] RadioSchemes = { "x-sonosapi-stream:", "x-sonosapi-radio:", "x-rincon-mp3radio:", "x-sonosapi-hls:", "hls-radio:", "aac:" };
        public static bool IsRadio(string uri)
        {
            foreach (var scheme in RadioSchemes) if ((uri ?? "").StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        public static string StationName(string metadata)
        {
            if (string.IsNullOrEmpty(metadata) || metadata == "NOT_IMPLEMENTED") return "";
            try { return Value(Xml(metadata), "title").Trim(); } catch (XmlException) { return ""; }
        }
        // Radios: the station name fills the album row, or the title when the station sends no song metadata.
        public static void ApplyStation(Track track, string state, string station, string uri)
        {
            if (station.Length == 0 || IsRadio(station)) return;
            track.Station = station;
            if (track.Title.Length == 0 || track.Title == station || IsRadio(track.Title))
            {
                track.Title = station; track.Artist = "Radio"; track.Album = "";
                track.File = uri.Length > 0 ? uri : "sonos:" + station;
                track.Playing = state == "PLAYING"; track.Paused = state == "PAUSED_PLAYBACK";
            }
            else if (track.Album.Length == 0) track.Album = station;
        }
        public static byte[] Artwork(Room room, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            Uri url;
            if (!Uri.TryCreate(new Uri(Endpoint(room.CoordinatorIp, "/")), value, out url) || (url.Scheme != "http" && url.Scheme != "https")) return null;
            var request = (HttpWebRequest)WebRequest.Create(url); request.Timeout = 5000; request.ReadWriteTimeout = 5000;
            if (ValidIp(url.Host)) request.Proxy = null;
            using (var response = request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var buffer = new MemoryStream())
            {
                byte[] chunk = new byte[8192]; int count;
                while ((count = stream.Read(chunk, 0, chunk.Length)) > 0) { if (buffer.Length + count > 4 * 1024 * 1024) throw new IOException("Pochette Sonos trop volumineuse."); buffer.Write(chunk, 0, count); }
                return buffer.ToArray();
            }
        }
        public static List<string> Discover()
        {
            var addresses = new List<IPAddress>();
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                if (adapter.OperationalStatus == OperationalStatus.Up)
                    foreach (var address in adapter.GetIPProperties().UnicastAddresses)
                        if (address.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address.Address)) addresses.Add(address.Address);
            var sockets = new List<UdpClient>(); var found = new HashSet<string>();
            byte[] request = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: urn:schemas-upnp-org:device:ZonePlayer:1\r\n\r\n");
            try
            {
                foreach (var address in addresses) try
                {
                    var socket = new UdpClient(new IPEndPoint(address, 0)); sockets.Add(socket);
                    socket.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, address.GetAddressBytes());
                    socket.Send(request, request.Length, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900));
                } catch { }
                var end = DateTime.UtcNow.AddSeconds(3);
                while (DateTime.UtcNow < end)
                {
                    foreach (var socket in sockets)
                    {
                        if (socket.Available == 0) continue;
                        IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                        string text = Encoding.UTF8.GetString(socket.Receive(ref remote));
                        foreach (var line in text.Split('\n'))
                            if (line.StartsWith("location:", StringComparison.OrdinalIgnoreCase))
                            {
                                Uri location;
                                if (Uri.TryCreate(line.Substring(9).Trim(), UriKind.Absolute, out location) && location.Port == 1400 && ValidIp(location.Host)) found.Add(location.Host);
                            }
                    }
                    System.Threading.Thread.Sleep(30);
                }
            }
            finally { foreach (var socket in sockets) socket.Dispose(); }
            return new List<string>(found);
        }
    }
}

namespace SonosPresence
{
    // UPnP event subscription to AVTransport: Sonos pushes a NOTIFY on every play, pause or track change,
    // so the bridge reads the speaker right away instead of waiting for the next poll.
    // Subscribing is read-only: it never controls playback.
    public sealed class SonosEvents : IDisposable
    {
        sealed class Subscription { public string Sid = ""; public DateTime Renew; public bool Notified; }
        readonly object gate = new object();
        readonly Dictionary<string, Subscription> subscriptions = new Dictionary<string, Subscription>();
        readonly Action changed;
        readonly Action<string> log;
        TcpListener listener;
        Thread thread;
        volatile bool closed;
        public SonosEvents(Action onChange, Action<string> report) { changed = onChange; log = report; }
        int Port { get { return listener == null ? 0 : ((IPEndPoint)listener.LocalEndpoint).Port; } }
        // True when every followed coordinator has delivered at least one event: polling can slow down.
        public bool Healthy
        {
            get { lock (gate) { if (subscriptions.Count == 0) return false; foreach (var s in subscriptions.Values) if (!s.Notified) return false; return true; } }
        }
        public void Follow(ICollection<string> coordinators)
        {
            if (closed) return;
            if (listener == null)
            {
                listener = new TcpListener(IPAddress.Any, 0); listener.Start();
                thread = new Thread(Listen) { IsBackground = true, Name = "Sonos events" }; thread.Start();
            }
            List<string> stale = new List<string>();
            lock (gate) foreach (var ip in subscriptions.Keys) if (!coordinators.Contains(ip)) stale.Add(ip);
            foreach (var ip in stale) Drop(ip);
            foreach (var ip in coordinators)
            {
                Subscription current;
                lock (gate) subscriptions.TryGetValue(ip, out current);
                if (current != null && DateTime.UtcNow < current.Renew) continue;
                try
                {
                    string sid = Subscribe(ip, current == null ? "" : current.Sid);
                    lock (gate)
                    {
                        if (current == null || current.Sid != sid) subscriptions[ip] = current = new Subscription { Sid = sid };
                        current.Renew = DateTime.UtcNow.AddMinutes(12);
                    }
                }
                catch (Exception ex)
                {
                    lock (gate) subscriptions[ip] = new Subscription { Renew = DateTime.UtcNow.AddMinutes(1) };
                    log("Événements Sonos indisponibles pour " + ip + " : " + ex.GetBaseException().Message);
                }
            }
        }
        string Subscribe(string ip, string sid)
        {
            if (!SonosClient.ValidIp(ip)) throw new IOException("Adresse IPv4 d’enceinte invalide.");
            var request = (HttpWebRequest)WebRequest.Create("http://" + ip + ":1400/MediaRenderer/AVTransport/Event");
            request.Method = "SUBSCRIBE"; request.Proxy = null; request.Timeout = 3500; request.ReadWriteTimeout = 3500;
            if (sid.Length > 0) request.Headers["SID"] = sid;
            else
            {
                request.Headers["CALLBACK"] = "<http://" + LocalAddress(ip) + ":" + Port + "/notify>";
                request.Headers["NT"] = "upnp:event";
            }
            request.Headers["TIMEOUT"] = "Second-1800";
            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    string result = response.Headers["SID"] ?? "";
                    if (result.Length == 0) throw new IOException("réponse sans SID");
                    return result;
                }
            }
            catch (WebException) { if (sid.Length == 0) throw; return Subscribe(ip, ""); } // expired: subscribe again
        }
        static string LocalAddress(string ip)
        {
            using (var probe = new UdpClient()) { probe.Connect(ip, 1400); return ((IPEndPoint)probe.Client.LocalEndPoint).Address.ToString(); }
        }
        void Drop(string ip)
        {
            Subscription old;
            lock (gate) { if (!subscriptions.TryGetValue(ip, out old)) return; subscriptions.Remove(ip); }
            if (old.Sid.Length == 0) return;
            try
            {
                var request = (HttpWebRequest)WebRequest.Create("http://" + ip + ":1400/MediaRenderer/AVTransport/Event");
                request.Method = "UNSUBSCRIBE"; request.Proxy = null; request.Timeout = 2000; request.Headers["SID"] = old.Sid;
                request.GetResponse().Dispose();
            }
            catch { }
        }
        void Listen()
        {
            while (!closed)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); } catch { if (closed) return; Thread.Sleep(500); continue; }
                ThreadPool.QueueUserWorkItem(delegate { Handle(client); });
            }
        }
        void Handle(TcpClient client)
        {
            using (client)
            try
            {
                client.ReceiveTimeout = 3000; client.SendTimeout = 3000;
                var stream = client.GetStream();
                string sid; bool notify = ReadNotify(stream, out sid);
                bool known = false;
                if (notify) lock (gate) foreach (var s in subscriptions.Values) if (s.Sid == sid) { s.Notified = true; known = true; }
                byte[] reply = Encoding.ASCII.GetBytes(known ? "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n" : "HTTP/1.1 412 Precondition Failed\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                stream.Write(reply, 0, reply.Length);
                if (known) changed();
            }
            catch { }
        }
        // Reads one HTTP request and returns true for a NOTIFY. The body (LastChange) is skipped: the bridge reads the speaker itself.
        public static bool ReadNotify(Stream stream, out string sid)
        {
            sid = "";
            var head = new StringBuilder(); int previous = 0, b;
            while ((b = stream.ReadByte()) >= 0)
            {
                head.Append((char)b);
                if (head.Length > 16384) return false;
                if (b == '\n' && previous == '\n') break;
                if (b != '\r') previous = b;
            }
            string[] lines = head.ToString().Replace("\r", "").Split('\n');
            if (!lines[0].StartsWith("NOTIFY ", StringComparison.Ordinal)) return false;
            int length = 0;
            foreach (var line in lines)
            {
                int colon = line.IndexOf(':'); if (colon <= 0) continue;
                string name = line.Substring(0, colon).Trim(), value = line.Substring(colon + 1).Trim();
                if (name.Equals("SID", StringComparison.OrdinalIgnoreCase)) sid = value;
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) int.TryParse(value, out length);
            }
            if (length < 0 || length > 1024 * 1024) return false;
            byte[] body = new byte[8192];
            for (int left = length; left > 0;) { int n = stream.Read(body, 0, Math.Min(body.Length, left)); if (n <= 0) break; left -= n; }
            return sid.Length > 0;
        }
        public void Dispose()
        {
            closed = true;
            List<string> ips; lock (gate) ips = new List<string>(subscriptions.Keys);
            foreach (var ip in ips) Drop(ip);
            try { if (listener != null) listener.Stop(); } catch { }
        }
    }
}
