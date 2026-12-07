using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using SonosPresence;

class Tests
{
    static int checks;
    static JavaScriptSerializer json = new JavaScriptSerializer();
    static void Check(bool value, string name) { if (!value) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
    static void Write(Stream pipe, int op, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        pipe.Write(BitConverter.GetBytes(op), 0, 4); pipe.Write(BitConverter.GetBytes(bytes.Length), 0, 4);
        // Fragmented frames exercise partial-read handling.
        for (int i = 0; i < bytes.Length; i += 3) pipe.Write(bytes, i, Math.Min(3, bytes.Length - i));
        pipe.Flush();
    }
    static byte[] ReadExact(Stream pipe, int length)
    {
        byte[] data = new byte[length]; int offset = 0;
        while (offset < length) { int n = pipe.Read(data, offset, length - offset); if (n == 0) throw new EndOfStreamException(); offset += n; }
        return data;
    }
    static string Read(Stream pipe, out int opcode)
    {
        byte[] header = ReadExact(pipe, 8); opcode = BitConverter.ToInt32(header, 0);
        return Encoding.UTF8.GetString(ReadExact(pipe, BitConverter.ToInt32(header, 4)));
    }
    static void Main()
    {
        var t = new Track { File = "local.flac", Title = "Été 🎵", Artist = "Artiste", Album = "Album", Playing = true, Duration = 180000, Position = 30000 };
        var s = new Settings();
        for (int mode = 0; mode < 3; mode++)
        {
            s.DisplayMode = mode; var a = ActivityBuilder.Build(t, s, "https://example.org/cover.png", 1700000000);
            Check((string)a["name"] == (mode == 2 ? "Été 🎵 — Artiste" : "Sonos"), "card header " + mode);
            Check((string)a["details"] == t.Title && (string)a["state"] == "Artiste", "separate title and artist " + mode);
            Check(((Dictionary<string, object>)a["assets"])["large_text"].Equals("Album"), "separate album row " + mode);
            Check((int)a["type"] == 2 && (int)a["status_display_type"] == (mode == 0 ? 2 : mode == 1 ? 1 : 0), "listening and display selection " + mode);
            var times = (Dictionary<string, object>)a["timestamps"];
            Check((long)times["end"] - (long)times["start"] == 180, "duration " + mode);
        }
        t.Playing = false; t.Paused = true;
        Check(ActivityBuilder.Build(t, s, "https://example.org/cover.jpg", 0) != null, "pause retained by default");
        s.ShowPaused = false;
        Check(ActivityBuilder.Build(t, s, "", 0) == null, "pause can be hidden");
        s.ShowPaused = true;
        Check(!ActivityBuilder.Build(t, s, "", 0).ContainsKey("timestamps"), "pause removes moving time bar");
        var paused = ActivityBuilder.Build(t, s, "https://example.org/cover.jpg", 0);
        var pausedAssets = (Dictionary<string, object>)paused["assets"];
        Check(paused["details"].Equals(t.Title) && paused["state"].Equals(t.Artist), "pause preserves text rows");
        Check(pausedAssets["large_image"].Equals("https://example.org/cover.jpg") && pausedAssets["small_image"].Equals(ActivityBuilder.PauseImage) && pausedAssets["small_text"].Equals("En pause"), "pause overlay preserves cover");
        t.Paused = false;
        Check(ActivityBuilder.Build(t, s, "", 0) == null, "stop clears activity");
        t.Playing = true; s.Enabled = false;
        Check(ActivityBuilder.Build(t, s, "", 0) == null, "sharing disabled");
        s.Enabled = true; t.Duration = 0;
        Check(!ActivityBuilder.Build(t, s, "", 0).ContainsKey("timestamps"), "live stream has no fake duration");
        Check(!ActivityBuilder.Build(t, s, "", 0).ContainsKey("assets"), "missing cover safe");
        s.FallbackImage = "musicbee";
        Check(((Dictionary<string, object>)ActivityBuilder.Build(t, s, "", 0)["assets"])["large_image"].Equals("musicbee"), "fallback asset");
        Check(ActivityBuilder.Trim(new string('a', 127) + "🎵").Length == 127, "unicode truncation preserves surrogate pairs");
        using (var bitmap = new Bitmap(1200, 800))
        using (var data = new MemoryStream())
        {
            bitmap.Save(data, ImageFormat.Png);
            using (var resized = Image.FromStream(new MemoryStream(CoverCache.Resize(data.ToArray()))))
                Check(resized.Width == 512 && resized.Height == 341, "cover resized with original proportions");
        }
        string prefix = "bee-test-" + Guid.NewGuid().ToString("N") + "-";
        using (var server = new NamedPipeServerStream(prefix + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            var serve = Task.Run(delegate {
                server.WaitForConnection(); int opcode;
                var handshake = json.Deserialize<Dictionary<string, object>>(Read(server, out opcode));
                Check(opcode == 0 && Convert.ToString(handshake["client_id"]) == s.ApplicationId, "public app ID handshake");
                Write(server, 1, "{\"evt\":\"READY\",\"data\":{}}");
                for (int i = 0; i < 3; i++)
                {
                    var command = json.Deserialize<Dictionary<string, object>>(Read(server, out opcode));
                    var args = (Dictionary<string, object>)command["args"];
                    Check(opcode == 1 && command["cmd"].Equals("SET_ACTIVITY"), "activity command " + i);
                    Check(i == 1 ? args["activity"] == null : args["activity"] != null, "activity clear or set " + i);
                    if (i == 0)
                    {
                        Write(server, 3, "ping");
                        Check(Read(server, out opcode) == "ping" && opcode == 4, "heartbeat answered");
                    }
                    Write(server, 1, json.Serialize(new { nonce = command["nonce"], evt = i == 2 ? "ERROR" : null, data = new { message = "test rejection" } }));
                }
            });
            using (var rpc = new DiscordRpc(prefix))
            {
                rpc.Connect(s.ApplicationId); Check(rpc.Connected, "IPC connection established");
                rpc.Set(ActivityBuilder.Build(t, s, "", 0)); rpc.Set(null);
                bool failed = false;
                try { rpc.Set(ActivityBuilder.Build(t, s, "", 0)); } catch (IOException) { failed = true; }
                Check(failed && !rpc.Connected, "Discord errors detected and connection reset");
            }
            if (!serve.Wait(10000)) throw new Exception("Fake IPC server timeout");
            serve.GetAwaiter().GetResult();
        }
        // Reconnect after a server restart / Discord restart.
        using (var server = new NamedPipeServerStream(prefix + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            var serve = Task.Run(delegate { server.WaitForConnection(); int op; Read(server, out op); Write(server, 1, "{\"evt\":\"READY\"}"); });
            using (var rpc = new DiscordRpc(prefix)) { rpc.Connect(s.ApplicationId); Check(rpc.Connected, "connection after restart"); }
            serve.Wait(10000); serve.GetAwaiter().GetResult();
        }
        SonosTests.Run();
        Console.WriteLine("SUCCESS " + checks + " Discord/cover checks and " + SonosTests.Checks + " Sonos checks");
    }
}
