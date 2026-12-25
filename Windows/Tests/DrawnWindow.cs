using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Kitte.Tests;

/// <summary>A drawn window with a Save button at a known place, for the live tests: made
/// here point by point, because Core and its tests draw without Windows.</summary>
internal static class DrawnWindow
{
    public static ImagePayload Of(int width, int height, CGRect button)
    {
        var points = new byte[width * height * 3];
        void Fill(CGRect r, (byte R, byte G, byte B) c)
        {
            for (var y = Math.Max(0, (int)r.MinY); y < Math.Min(height, (int)r.MaxY); y++)
                for (var x = Math.Max(0, (int)r.MinX); x < Math.Min(width, (int)r.MaxX); x++)
                    (points[(y * width + x) * 3], points[(y * width + x) * 3 + 1], points[(y * width + x) * 3 + 2]) = c;
        }
        void Box(CGRect r, (byte, byte, byte) color, string text)
        {
            Fill(r, color);
            // Hebrew goes from the right; each point of a letter is two by two.
            var x = r.MinX + (r.Width - text.Length * 16 + 2) / 2;
            foreach (var letter in text.Reverse())
            {
                for (var row = 0; row < 8; row++)
                    for (var column = 0; column < 7; column++)
                        if (Letters[letter][row * 8 + column] == '#') Fill(new CGRect(x + column * 2, r.MinY + 7 + row * 2, 2, 2), (0, 0, 0));
                x += 16;
            }
        }
        Fill(new CGRect(0, 0, width, height), (237, 237, 237));
        Box(new CGRect(300, 120, 900, 700), (255, 255, 255), "");
        Box(button, (120, 180, 255), "שמירה");
        Box(new CGRect(button.MinX - 140, button.MinY, button.Width, button.Height), (170, 170, 170), "ביטול");
        return new ImagePayload(Convert.ToBase64String(Png(width, height, points)), "image/png", width, height);
    }

    private static readonly Dictionary<char, string> Letters = new()
    {
        ['ש'] = "#..#..#/#..#..#/#..#..#/#..#..#/#..#.#./#..##../###..../##.....",
        ['מ'] = "#..###./.##..#./.#....#/.#....#/.#....#/#.....#/#.....#/#..####",
        ['י'] = "...##../....#../....#../....#../......./......./......./.......",
        ['ר'] = "#####../.....#./.....#./.....#./.....#./.....#./.....#./.....#.",
        ['ה'] = "######./.....#./.....#./.#...#./.#...#./.#...#./.#...#./.#...#.",
        ['ב'] = "#####../.....#./.....#./.....#./.....#./.....#./.....#./#######",
        ['ט'] = "#..###./#.#...#/#.....#/#.....#/#.....#/#.....#/#.....#/.#####.",
        ['ו'] = "..##.../...#.../...#.../...#.../...#.../...#.../...#.../...#...",
        ['ל'] = "#....../#....../######./.....#./.....#./....#../...#.../..#....",
    };

    private static byte[] Png(int width, int height, byte[] points)
    {
        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        void Part(string name, byte[] data)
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
        (head[8], head[9]) = (8, 2); // eight bits each of red, green and blue
        Part("IHDR", head);
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            for (var y = 0; y < height; y++)
            {
                zip.WriteByte(0);
                zip.Write(points, y * width * 3, width * 3);
            }
        Part("IDAT", packed.ToArray());
        Part("IEND", []);
        return file.ToArray();
    }
}
