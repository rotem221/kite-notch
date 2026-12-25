using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Kitte.Tests;

/// <summary>Asks the real brain for drawings and keeps what it wrote, and when, in
/// the folder KITTE_DRAWINGS (uses the key, touches no screen), only on request:
/// KITTE_LIVE=1 and that folder.</summary>
[Live("KITTE_DRAWINGS")]
public sealed class LiveDrawingTests
{
    private static readonly (string Name, string Wish)[] Wishes = [("cat", "תצייר לי חתול יושב"), ("house", "תצייר לי בית כפרי עם עץ ושמש"), ("diagram", "תצייר לי תרשים שמסביר איך מים מתאדים ויורדים כגשם")];

    /// <summary>An empty screen, as a PNG file.</summary>
    private static byte[] Empty(int width, int height)
    {
        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        void Chunk(string name, byte[] data)
        {
            byte[] body = [.. Encoding.ASCII.GetBytes(name), .. data];
            Span<byte> four = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(four, data.Length);
            file.Write(four);
            file.Write(body);
            var crc = 0xFFFFFFFFu;
            foreach (var b in body)
            {
                crc ^= b;
                for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
            BinaryPrimitives.WriteUInt32BigEndian(four, ~crc);
            file.Write(four);
        }
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        head[8] = 8; head[9] = 6; // eight bits, red green blue and alpha
        Chunk("IHDR", head);
        using (var packed = new MemoryStream())
        {
            using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zip.Write(new byte[(width * 4 + 1) * height]);
            Chunk("IDAT", packed.ToArray());
        }
        Chunk("IEND", []);
        return file.ToArray();
    }

    [Test] public async Task Draws()
    {
        static string? Env(string name) => Environment.GetEnvironmentVariable(name);
        if (Env("KITTE_DRAWINGS") is not { } folder) { Console.WriteLine("LiveDrawing: set KITTE_DRAWINGS to a folder"); return; }
        bool old = Env("KITTE_DRAWINGS_OLD") == "1", codex = Env("KITTE_DRAWINGS_CODEX") == "1";
        foreach (var (name, wish) in Wishes)
        {
            var config = codex ? ProviderConfig.CodexDefault : ProviderConfig.ClaudeCodeDefault;
            var choice = RequestTier.Classify(wish).Choice(config);
            config = config with { Model = Env("KITTE_DRAWINGS_MODEL") ?? choice.Model, Effort = Env("KITTE_DRAWINGS_EFFORT") ?? choice.Effort };
            var screen = new ImagePayload(Convert.ToBase64String(Empty(1440, 900)), "image/png", 1440, 900);
            var tools = old ? KitteTools.All.Where(t => t.Name != KitteTools.Draw).ToList() : [.. KitteTools.All];
            var session = (IEarlyModelSession)SessionFactory.Make(config, SystemPrompt.Build(contextNotes: [], displays: [], activeIndex: 0), tools);
            var start = DateTime.UtcNow;
            double Since() => (DateTime.UtcNow - start).TotalSeconds;
            List<JSONValue> steps = [];
            var turn = await session.Send(new TurnInput(userText: [wish], images: [screen]), part =>
            {
                if (part is EarlyPart.Drawing(var c)) steps.Add(JSONValue.Object(("at", Since()), ("svg", c.Input["svg"] ?? "")));
            });
            if (turn.ToolCalls.FirstOrDefault()?.Name == "screenshot")
                turn = await session.Send(new TurnInput(toolResults: [.. turn.ToolCalls.Select(c => new ToolResult(c.Id, c.Toolset, [new ResultContent.Image(screen)]))]));
            var end = Since();
            foreach (var c in turn.ToolCalls.Where(c => c.Name == KitteTools.Draw)) steps.Add(JSONValue.Object(("at", end), ("svg", c.Input["svg"] ?? ""), ("done", true)));
            var all = JSONValue.Object(("model", config.Model + " " + config.Effort), ("steps", new JSONValue.Array([.. steps])),
                                       ("calls", new JSONValue.Array([.. turn.ToolCalls.Select(c => JSONValue.Object(("name", c.Name), ("input", c.Input)))])));
            await File.WriteAllTextAsync(Path.Combine(folder, name + ".json"), all.ToString());
            Console.WriteLine($"LIVE {name} {config.Model} {config.Effort} first stroke {(steps.Skip(1).FirstOrDefault()?["at"]?.DoubleValue ?? -1).Plain("0.0")} all {end.Plain("0.0")} {turn.Text} {turn.ToolCalls.Select(c => c.Name).Joined(", ")}");
            Expect(turn.ToolCalls.Count > 0, name);
        }
    }
}
