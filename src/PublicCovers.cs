using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SonosPresence
{
    public sealed class PublicCovers
    {
        public static readonly string CacheFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SonosPresence", "cache");
        sealed class Entry { public string Url; public DateTime Expires; }
        readonly object gate = new object();
        readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>();
        readonly HashSet<string> lookups = new HashSet<string>();
        readonly Action<string> log;
        DateTime nextRequest = DateTime.MinValue;
        readonly Action lookupDone;
        public PublicCovers(Action<string> report, Action onLookupDone = null) { log = report; lookupDone = onLookupDone; Directory.CreateDirectory(CacheFolder); }
        public static string Hash(string value)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }
        public static string PublicUrl(string value)
        {
            Uri uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || uri.Scheme != "https" || uri.UserInfo.Length > 0) return "";
            IPAddress address;
            if (IPAddress.TryParse(uri.Host, out address)) return "";
            if (uri.Host.IndexOf('.') < 0 || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return "";
            return uri.AbsoluteUri;
        }
        public static string Normalize(string value)
        {
            var result = new StringBuilder();
            foreach (char c in (value ?? "").Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
            return result.ToString();
        }
        public static string AppleId(string source)
        {
            if (!(source ?? "").StartsWith("x-sonosprog-http:", StringComparison.OrdinalIgnoreCase)) return "";
            source = Unescape(source);
            var match = Regex.Match(source, @"song:(\d{6,})", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : "";
        }
        static string Unescape(string source)
        {
            for (int i = 0; i < 2; i++) source = Uri.UnescapeDataString(source ?? "");
            return source;
        }
        public static string SpotifyId(string source)
        {
            if (!(source ?? "").StartsWith("x-sonos-spotify:", StringComparison.OrdinalIgnoreCase)) return "";
            var match = Regex.Match(Unescape(source), @"spotify:track:([A-Za-z0-9]{22})\b");
            return match.Success ? match.Groups[1].Value : "";
        }
        public static string DeezerId(string source)
        {
            var match = Regex.Match(Unescape(source), @"^x-sonos-http:tr:(\d{3,})\.mp3\?sid=2(&|$)", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : "";
        }
        // Public page of the playing song, for the Discord button. Empty when the service is unknown.
        public static string SongLink(string source, out string service)
        {
            string id = AppleId(source);
            if (id.Length > 0) { service = "Apple Music"; return "https://music.apple.com/song/" + id; }
            id = SpotifyId(source);
            if (id.Length > 0) { service = "Spotify"; return "https://open.spotify.com/track/" + id; }
            id = DeezerId(source);
            if (id.Length > 0) { service = "Deezer"; return "https://www.deezer.com/track/" + id; }
            service = ""; return "";
        }
        static string HostUrl(string value, params string[] hosts)
        {
            string url = PublicUrl(value); Uri parsed;
            if (!Uri.TryCreate(url, UriKind.Absolute, out parsed)) return "";
            foreach (var host in hosts) if (parsed.Host.Equals(host.TrimStart('.'), StringComparison.OrdinalIgnoreCase) || parsed.Host.EndsWith(host, StringComparison.OrdinalIgnoreCase)) return url;
            return "";
        }
        public static string SpotifyCover(string json)
        {
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            return root == null ? "" : HostUrl(Text(root, "thumbnail_url"), ".scdn.co", ".spotifycdn.com");
        }
        public static string DeezerCover(string json, string id)
        {
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            if (root == null || Text(root, "id") != id) return "";
            var album = root.ContainsKey("album") ? root["album"] as Dictionary<string, object> : null;
            return album == null ? "" : HostUrl(Text(album, "cover_big"), ".dzcdn.net");
        }
        static string Text(Dictionary<string, object> item, string key) { return item.ContainsKey(key) ? Convert.ToString(item[key]) : ""; }
        public static string Match(string json, Track track, bool albumOnly)
        {
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            var results = root.ContainsKey("results") ? root["results"] as IEnumerable : null;
            if (results == null) return "";
            string primaryArtist = track.Artist.Split(',')[0].Trim();
            if (Normalize(primaryArtist).Length == 0 || Normalize(track.Album).Length == 0) return "";
            foreach (var value in results)
            {
                var item = value as Dictionary<string, object>; if (item == null) continue;
                if (Normalize(Text(item, "artistName")) != Normalize(primaryArtist) || Normalize(Text(item, "collectionName")) != Normalize(track.Album)) continue;
                if (!albumOnly && Normalize(Text(item, "trackName")) != Normalize(track.Title)) continue;
                string url = PublicUrl(Text(item, "artworkUrl100"));
                Uri parsed;
                if (!Uri.TryCreate(url, UriKind.Absolute, out parsed) || !parsed.Host.EndsWith(".mzstatic.com", StringComparison.OrdinalIgnoreCase)) continue;
                // Apple returns its official thumbnail URL. Use it unchanged to avoid guessing a CDN URL.
                return url;
            }
            return "";
        }
        public string Resolve(Track track, string supplied) { bool pending; return Resolve(track, supplied, out pending); }
        // pending is true while a lookup for this track is still running: the caller can hold the Discord update briefly.
        public string Resolve(Track track, string supplied, out bool pending)
        {
            pending = false;
            string direct = PublicUrl(supplied);
            if (direct.Length > 0) return direct;
            string service; string key = Hash(track.Title + "\n" + track.Artist + "\n" + track.Album + "\n" + SongLink(track.File, out service));
            lock (gate)
            {
                Entry entry;
                if (cache.TryGetValue(key, out entry) && entry.Expires > DateTime.UtcNow) return entry.Url;
                string path = Path.Combine(CacheFolder, "public-" + key + ".json");
                if (!cache.ContainsKey(key) && File.Exists(path)) try
                {
                    var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                    DateTime expiry = DateTime.Parse(Convert.ToString(data["expires"]), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                    string url = PublicUrl(Convert.ToString(data["url"]));
                    if (expiry > DateTime.UtcNow) { cache[key] = new Entry { Url = url, Expires = expiry }; return url; }
                } catch { }
                pending = true;
                if (lookups.Contains(key)) return "";
                lookups.Add(key);
            }
            Task.Run(async delegate {
                string found = "";
                try
                {
                    log("Recherche d’une pochette déjà publique — aucun envoi d’image");
                    using (var handler = new HttpClientHandler { SslProtocols = System.Security.Authentication.SslProtocols.Tls12 })
                    using (var client = new HttpClient(handler))
                    {
                        client.Timeout = TimeSpan.FromSeconds(12);
                        string spotify = SpotifyId(track.File), deezer = DeezerId(track.File);
                        if (spotify.Length > 0) try { found = SpotifyCover(await Query(client, "https://open.spotify.com/oembed?url=" + Uri.EscapeDataString("https://open.spotify.com/track/" + spotify))); } catch (Exception ex) { log("Pochette Spotify indisponible : " + ex.GetBaseException().Message); }
                        if (found.Length == 0 && deezer.Length > 0) try { found = DeezerCover(await Query(client, "https://api.deezer.com/track/" + deezer), deezer); } catch (Exception ex) { log("Pochette Deezer indisponible : " + ex.GetBaseException().Message); }
                        string id = AppleId(track.File);
                        if (found.Length == 0) foreach (string country in new[] { "fr", "us" })
                        {
                            if (id.Length > 0) found = Match(await Query(client, "https://itunes.apple.com/lookup?id=" + id + "&country=" + country), track, false);
                            if (found.Length > 0) break;
                            string term = Uri.EscapeDataString(track.Artist.Split(',')[0].Trim() + " " + track.Album);
                            if (track.Artist.Length > 0 && track.Album.Length > 0) found = Match(await Query(client, "https://itunes.apple.com/search?term=" + term + "&entity=album&media=music&limit=30&country=" + country), track, true);
                            if (found.Length > 0) break;
                        }
                    }
                    log(found.Length > 0 ? "Pochette publique trouvée et mise en cache — aucun envoi d’image" : "Aucune pochette publique correspondante : fiche sans pochette");
                }
                catch (Exception ex) { log("Recherche de pochette publique indisponible : " + ex.GetBaseException().Message); }
                finally
                {
                    var expiry = DateTime.UtcNow.Add(found.Length > 0 ? TimeSpan.FromDays(7) : TimeSpan.FromMinutes(10));
                    lock (gate) { if (cache.Count > 200) cache.Clear(); cache[key] = new Entry { Url = found, Expires = expiry }; lookups.Remove(key); }
                    try { File.WriteAllText(Path.Combine(CacheFolder, "public-" + key + ".json"), new JavaScriptSerializer().Serialize(new { url = found, expires = expiry.ToString("o", CultureInfo.InvariantCulture) })); } catch { }
                    if (lookupDone != null) lookupDone();
                }
            });
            return "";
        }
        async Task<string> Query(HttpClient client, string url)
        {
            int delay;
            lock (gate) {
                DateTime reserved = nextRequest > DateTime.UtcNow ? nextRequest : DateTime.UtcNow;
                delay = (int)Math.Min(int.MaxValue, (reserved - DateTime.UtcNow).TotalMilliseconds);
                nextRequest = reserved.AddMilliseconds(3500);
            }
            if (delay > 0) await Task.Delay(delay);
            return await client.GetStringAsync(url);
        }
        public static byte[] LocalArtwork(Room room, string url)
        {
            Directory.CreateDirectory(CacheFolder);
            string path = Path.Combine(CacheFolder, "sonos-" + Hash(room.CoordinatorIp + "\n" + url) + ".img");
            if (File.Exists(path) && File.GetLastWriteTimeUtc(path) > DateTime.UtcNow.AddDays(-7)) return File.ReadAllBytes(path);
            byte[] bytes = SonosClient.Artwork(room, url);
            if (bytes != null) { File.WriteAllBytes(path, bytes); Prune("sonos-*.img"); }
            return bytes;
        }
        static void Prune(string pattern)
        {
            try {
                var files = new DirectoryInfo(CacheFolder).GetFiles(pattern);
                Array.Sort(files, delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
                for (int i = 200; i < files.Length; i++) files[i].Delete();
            } catch { }
        }
    }
}
