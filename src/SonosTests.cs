using System;
using System.Security;
using SonosPresence;
class SonosTests
{
    public static int Checks;
    static void Check(bool value, string message) { if (!value) throw new Exception(message); Checks++; Console.WriteLine("PASS " + message); }
    static string Position(string metadata, string duration = "0:03:30", string time = "0:01:15")
    {
        return "<s:Envelope xmlns:s='http://schemas.xmlsoap.org/soap/envelope/'><s:Body><Response><TrackURI>x-sonos-http:song</TrackURI><TrackDuration>" + duration + "</TrackDuration><RelTime>" + time + "</RelTime><TrackMetaData>" + SecurityElement.Escape(metadata) + "</TrackMetaData></Response></s:Body></s:Envelope>";
    }
    public static void Run()
    {
        string metadata = "<DIDL-Lite xmlns:dc='http://purl.org/dc/elements/1.1/' xmlns:upnp='urn:schemas-upnp-org:metadata-1-0/upnp/'><item><dc:title>Musique &amp; rêve 🎵</dc:title><dc:creator>Artiste</dc:creator><upnp:album>Album</upnp:album><upnp:albumArtURI>/getaa?x=1&amp;y=2</upnp:albumArtURI></item></DIDL-Lite>";
        string cover; var track = SonosClient.ParseTrack(SonosClient.Xml(Position(metadata)), "PLAYING", out cover);
        Check(track.Title == "Musique & rêve 🎵" && track.Artist == "Artiste" && track.Album == "Album", "escaped Sonos DIDL metadata");
        Check(cover == "/getaa?x=1&y=2", "relative local artwork preserved");
        Check(track.Playing && !track.Paused && track.Duration == 210000 && track.Position == 75000, "Sonos playing timing");
        track = SonosClient.ParseTrack(SonosClient.Xml(Position(metadata)), "PAUSED_PLAYBACK", out cover);
        Check(!track.Playing && track.Paused && track.Title.Length > 0, "Sonos paused metadata retained");
        track = SonosClient.ParseTrack(SonosClient.Xml(Position(metadata)), "STOPPED", out cover);
        Check(!track.Playing && !track.Paused, "Sonos stopped state");
        track = SonosClient.ParseTrack(SonosClient.Xml(Position("NOT_IMPLEMENTED", "NOT_IMPLEMENTED", "NOT_IMPLEMENTED")), "PLAYING", out cover);
        Check(!track.Playing && track.File == "" && track.Duration == 0, "TV/line-in without music metadata is not published");
        Check(SonosClient.Milliseconds("12:00:01.5") == 43201500 && SonosClient.Milliseconds("unknown") == 0, "long and unknown durations");
        bool unsafeXml = false; try { SonosClient.Xml("<!DOCTYPE x [<!ENTITY foo SYSTEM 'file:///C:/Windows/win.ini'>]><x>&foo;</x>"); } catch (System.Xml.XmlException) { unsafeXml = true; }
        Check(unsafeXml, "external XML entities rejected");
        var rooms = SonosClient.ParseRooms("<ZoneGroupState><ZoneGroups><ZoneGroup Coordinator='A'><ZoneGroupMember ZoneName='Salon' UUID='A' Location='http://192.168.1.10:1400/xml/device_description.xml'/><ZoneGroupMember ZoneName='Chambre' UUID='B' Location='http://192.168.1.11:1400/xml/device_description.xml'/><ZoneGroupMember ZoneName='Sub' UUID='C' Invisible='1' Location='http://192.168.1.12:1400/xml/device_description.xml'/></ZoneGroup></ZoneGroups></ZoneGroupState>");
        Check(rooms.Count == 2, "hidden Sonos satellite filtered");
        Check(rooms[0].Name == "Chambre" && rooms[0].CoordinatorIp == "192.168.1.10" && rooms[0].Ip == "192.168.1.11", "grouped room follows group coordinator");
        Check(!SonosClient.ValidIp("file:///test") && !SonosClient.ValidIp("127.0.0.1") && SonosClient.ValidIp("192.168.1.10"), "speaker IP validation");
        string radio = "<DIDL-Lite xmlns:r='urn:schemas-rinconnetworks-com:metadata-1-0/'><item><title>Station</title><r:streamContent>TYPE=SNG|TITLE Le morceau|ARTIST Le groupe|ALBUM Le disque</r:streamContent></item></DIDL-Lite>";
        track = SonosClient.ParseTrack(SonosClient.Xml(Position(radio, "0:00:00")), "PLAYING", out cover);
        Check(track.Title == "Le morceau" && track.Artist == "Le groupe" && track.Album == "Le disque" && track.Duration == 0, "radio metadata without fake duration");
        radio = "<DIDL-Lite><item><title>Station</title><streamContent>Le groupe - Le morceau</streamContent></item></DIDL-Lite>";
        track = SonosClient.ParseTrack(SonosClient.Xml(Position(radio, "0:00:00")), "PLAYING", out cover);
        Check(track.Artist == "Le groupe" && track.Title == "Le morceau", "plain radio artist-title metadata");
        Check(PublicCovers.AppleId("x-sonosprog-http:song%3a1780995309.mp4?sid=204&sn=2") == "1780995309", "Apple song ID extracted without account parameters");
        Check(PublicCovers.AppleId("x-sonos-spotify:track:1780995309") == "", "other service IDs do not become Apple IDs");
        Check(PublicCovers.PublicUrl("https://192.168.1.10/getaa") == "" && PublicCovers.PublicUrl("file:///C:/cover.jpg") == "", "private and local covers not forwarded to Discord");
        Check(SonosClient.IsRadio("x-sonosapi-stream:s24861?sid=254") && !SonosClient.IsRadio("x-sonos-htastream:RINCON_1:spdif") && !SonosClient.IsRadio("x-rincon-stream:RINCON_1"), "radio URIs recognised, TV and line-in excluded");
        string stationMeta = "<DIDL-Lite xmlns:dc='http://purl.org/dc/elements/1.1/'><item><dc:title>FIP</dc:title></item></DIDL-Lite>";
        Check(SonosClient.StationName(stationMeta) == "FIP" && SonosClient.StationName("NOT_IMPLEMENTED") == "", "station name read from media metadata");
        var radioTrack = new SonosPresence.Track { Title = "Chanson", Artist = "Chanteur", File = "x-sonosapi-stream:s1", Playing = true };
        SonosClient.ApplyStation(radioTrack, "PLAYING", "FIP", "x-sonosapi-stream:s1");
        Check(radioTrack.Title == "Chanson" && radioTrack.Album == "FIP", "station shown as album row during a song");
        var talk = new SonosPresence.Track();
        SonosClient.ApplyStation(talk, "PLAYING", "FIP", "x-sonosapi-stream:s1");
        Check(talk.Title == "FIP" && talk.Artist == "Radio" && talk.Playing && talk.File.Length > 0, "station shown as title without song metadata");
        string service;
        Check(PublicCovers.SpotifyId("x-sonos-spotify:spotify%3atrack%3a3n3Ppam7vgaVa1iaRUc9Lp?sid=9&flags=8224&sn=1") == "3n3Ppam7vgaVa1iaRUc9Lp", "Spotify track ID extracted");
        Check(PublicCovers.DeezerId("x-sonos-http:tr%3a3135556.mp3?sid=2&flags=8224&sn=3") == "3135556" && PublicCovers.DeezerId("x-sonos-http:tr%3a3135556.mp3?sid=20") == "", "Deezer track ID extracted only for Deezer");
        Check(PublicCovers.SongLink("x-sonos-spotify:spotify%3atrack%3a3n3Ppam7vgaVa1iaRUc9Lp?sid=9", out service) == "https://open.spotify.com/track/3n3Ppam7vgaVa1iaRUc9Lp" && service == "Spotify", "Spotify song link");
        Check(PublicCovers.SongLink("x-sonosprog-http:song%3a1780995309.mp4?sid=204", out service) == "https://music.apple.com/song/1780995309" && service == "Apple Music", "Apple Music song link");
        Check(PublicCovers.SongLink("x-file-cifs://nas/music/a.flac", out service) == "" && service == "", "no link for local files");
        Check(PublicCovers.SpotifyCover("{\"thumbnail_url\":\"https://i.scdn.co/image/ab67\"}") == "https://i.scdn.co/image/ab67" && PublicCovers.SpotifyCover("{\"thumbnail_url\":\"https://evil.example/x\"}") == "", "Spotify cover host checked");
        Check(PublicCovers.DeezerCover("{\"id\":3135556,\"album\":{\"cover_big\":\"https://cdn-images.dzcdn.net/images/cover/a/500x500.jpg\"}}", "3135556").Length > 0 && PublicCovers.DeezerCover("{\"id\":1,\"album\":{\"cover_big\":\"https://cdn-images.dzcdn.net/x.jpg\"}}", "3135556") == "", "Deezer cover matched to the right track");
        var buttonTrack = new SonosPresence.Track { File = "x-sonos-spotify:spotify%3atrack%3a3n3Ppam7vgaVa1iaRUc9Lp?sid=9", Title = "Titre", Artist = "Artiste", Playing = true };
        var withButton = ActivityBuilder.Build(buttonTrack, new Settings(), "", 0);
        var buttons = withButton["buttons"] as object[];
        var first = buttons[0] as System.Collections.Generic.Dictionary<string, object>;
        Check(buttons.Length == 1 && (string)first["label"] == "Écouter sur Spotify" && System.Text.Encoding.UTF8.GetByteCount((string)first["label"]) <= 31, "listen button within Discord limits");
        Check(!ActivityBuilder.Build(buttonTrack, new Settings { ShowButton = false }, "", 0).ContainsKey("buttons"), "listen button can be disabled");
        string eventSid; string body = "<e:propertyset><LastChange>x</LastChange></e:propertyset>";
        var notify = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes("NOTIFY /notify HTTP/1.1\r\nHOST: 192.168.1.2:3400\r\nNT: upnp:event\r\nSID: uuid:RINCON_1_sub0000001\r\nCONTENT-LENGTH: " + body.Length + "\r\n\r\n" + body));
        Check(SonosEvents.ReadNotify(notify, out eventSid) && eventSid == "uuid:RINCON_1_sub0000001" && notify.Position == notify.Length, "Sonos NOTIFY parsed and body consumed");
        Check(!SonosEvents.ReadNotify(new System.IO.MemoryStream(System.Text.Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nSID: x\r\n\r\n")), out eventSid), "non-NOTIFY requests ignored");
        var roomTrack = new SonosPresence.Track { File = "x-file-cifs://nas/a.flac", Title = "Titre", Artist = "Artiste", Playing = true, Rooms = "Chambre + Salon" };
        var roomAssets = ActivityBuilder.Build(roomTrack, new Settings(), "", 0)["assets"] as System.Collections.Generic.Dictionary<string, object>;
        Check((string)roomAssets["small_text"] == "Chambre + Salon" && (string)roomAssets["small_image"] == ActivityBuilder.SpeakerImage, "room group shown on cover hover");
        Check(!ActivityBuilder.Build(roomTrack, new Settings { ShowRoom = false }, "", 0).ContainsKey("assets"), "room hover can be disabled");
        roomTrack.Paused = true; roomTrack.Playing = false;
        roomAssets = ActivityBuilder.Build(roomTrack, new Settings(), "", 0)["assets"] as System.Collections.Generic.Dictionary<string, object>;
        Check((string)roomAssets["small_text"] == "En pause — Chambre + Salon" && (string)roomAssets["small_image"] == ActivityBuilder.PauseImage, "pause icon keeps room name");
        string holdKey = ""; DateTime holdSince = DateTime.MinValue;
        Check(PresenceEngine.Hold("a", ref holdKey, ref holdSince) && holdKey == "a", "new song held while its cover is looked up");
        holdSince = DateTime.UtcNow.AddSeconds(-4);
        Check(!PresenceEngine.Hold("a", ref holdKey, ref holdSince), "hold released after 3 seconds");
        var original = new Settings(); original.ExcludedRooms.Add("RINCON_TV");
        var copy = original.Copy(); copy.ExcludedRooms.Clear();
        Check(original.ExcludedRooms.Count == 1, "settings copy does not share excluded rooms");
        var publicTrack = new SonosPresence.Track { Title = "Musique", Artist = "Artiste", Album = "Album" };
        string publicJson = "{\"results\":[{\"trackName\":\"Musique\",\"artistName\":\"Artiste\",\"collectionName\":\"Album\",\"artworkUrl100\":\"https://is1-ssl.mzstatic.com/image/cover.jpg\"}]}";
        Check(PublicCovers.Match(publicJson, publicTrack, false).Length > 0, "exact public metadata match");
        publicTrack.Album = "Album Deluxe";
        Check(PublicCovers.Match(publicJson, publicTrack, false) == "", "wrong album edition rejected");
        publicTrack.Album = "Album"; publicTrack.Title = "Autre morceau";
        Check(PublicCovers.Match(publicJson, publicTrack, false) == "", "wrong song lookup rejected");
    }
}
