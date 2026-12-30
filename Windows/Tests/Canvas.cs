using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Kitte.Tests;

/// <summary>The drawn screens of the live tests. (AppKit draws them on the Mac; the tests
/// of Core run without Windows too, so this draws point by point, with small
/// letters of its own.)</summary>
internal sealed partial class Canvas
{
    private readonly int width, height;
    private readonly byte[] points;

    public Canvas(int width, int height)
    {
        this.width = width;
        this.height = height;
        points = new byte[width * height * 3];
        Array.Fill(points, (byte)255);
    }

    public void Fill(CGRect r, int color)
    {
        for (var y = Math.Max(0, Near(r.MinY)); y < Math.Min(height, Near(r.MaxY)); y++)
            for (var x = Math.Max(0, Near(r.MinX)); x < Math.Min(width, Near(r.MaxX)); x++)
            {
                var i = (y * width + x) * 3;
                (points[i], points[i + 1], points[i + 2]) = ((byte)(color >> 16), (byte)(color >> 8), (byte)color);
            }
    }
    private static int Near(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    /// <summary>The inside of closed lines, see-through as told.</summary>
    public void Area(IReadOnlyList<IReadOnlyList<CGPoint>> runs, int color, double alpha = 1, bool evenOdd = false)
    {
        for (var y = 0; y < height; y++)
        {
            List<(double X, int Way)> cuts = [];
            foreach (var r in runs)
                for (var i = 0; i < r.Count; i++)
                {
                    CGPoint a = r[i], b = r[(i + 1) % r.Count];
                    if (a.Y <= y + 0.5 == b.Y <= y + 0.5) continue;
                    cuts.Add((a.X + (y + 0.5 - a.Y) / (b.Y - a.Y) * (b.X - a.X), b.Y > a.Y ? 1 : -1));
                }
            cuts.Sort();
            var turns = 0;
            for (var k = 0; k + 1 < cuts.Count; k++)
            {
                turns += evenOdd ? 1 : cuts[k].Way;
                if (evenOdd ? turns % 2 == 0 : turns == 0) continue;
                for (var x = Math.Max(0, Near(cuts[k].X)); x < Math.Min(width, Near(cuts[k + 1].X)); x++)
                    for (var c = 0; c < 3; c++)
                    {
                        var i = (y * width + x) * 3 + c;
                        points[i] = (byte)Near(points[i] * (1 - alpha) + (color >> (16 - 8 * c) & 255) * alpha);
                    }
            }
        }
    }

    public void Line(CGPoint a, CGPoint b, double thick = 3, int color = 0)
    {
        var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y))));
        for (var i = 0; i <= steps; i++)
        {
            var part = (double)i / steps;
            Fill(new CGRect(a.X + (b.X - a.X) * part - thick / 2, a.Y + (b.Y - a.Y) * part - thick / 2, thick, thick), color);
        }
    }
    public void Path(IReadOnlyList<CGPoint> corners, double thick = 3, int color = 0)
    {
        for (var i = 0; i < corners.Count; i++) Line(corners[i], corners[(i + 1) % corners.Count], thick, color);
    }
    public void Box(CGRect r, double thick = 3, int color = 0) => Path([r.Origin, new(r.MaxX, r.MinY), new(r.MaxX, r.MaxY), new(r.MinX, r.MaxY)], thick, color);
    public void Oval(CGRect r, double thick = 3) =>
        Path([.. Enumerable.Range(0, 72).Select(i => new CGPoint(r.MidX + r.Width / 2 * Math.Cos(i * Math.PI / 36), r.MidY + r.Height / 2 * Math.Sin(i * Math.PI / 36)))], thick);

    /// <summary>One letter is five points wide and eight high; <paramref name="size"/> is the font's.</summary>
    private static int Dot(double size) => Math.Max(1, Near(size / 10));
    public static double WidthOf(string text, double size) => text.Length * 6 * Dot(size);

    /// <summary>One line, its left end at <paramref name="x"/>, its letters from <paramref name="top"/> down.</summary>
    public void Text(string text, double x, double top, double size)
    {
        var dot = Dot(size);
        foreach (var letter in AsSeen(text))
        {
            for (var column = 0; column < 5; column++)
                for (var row = 0; row < 8; row++)
                    if (Has(letter, column, row)) Fill(new CGRect(Near(x) + column * dot, Near(top) + row * dot, dot, dot), 0);
            x += 6 * dot;
        }
    }

    private static bool Has(char letter, int column, int row)
    {
        if (Hebrew.TryGetValue(letter, out var rows)) return rows.Length > row * 6 + column && rows[row * 6 + column] == '#';
        var i = letter is >= ' ' and <= '~' ? letter - ' ' : letter is '—' or '–' ? '-' - ' ' : '?' - ' ';
        return (Convert.ToInt32(Latin.Substring(i * 10 + column * 2, 2), 16) >> row & 1) == 1;
    }

    [GeneratedRegex(@"[A-Za-z0-9](?:[^א-ת\s]*[A-Za-z0-9])*")] private static partial Regex LeftToRight();
    [GeneratedRegex(@"[א-ת](?:.*[א-ת])?")] private static partial Regex FromTheRight();
    /// <summary>The letters from left to right as they show: Hebrew goes the other way.
    /// (Enough for the lines of these tests, not the whole rule.)</summary>
    internal static string AsSeen(string text)
    {
        if (!text.HasHebrew()) return text;
        static string Turned(string s) => LeftToRight().Replace(new string([.. s.Reverse()]), m => new string([.. m.Value.Reverse()]));
        var hebrewFirst = text.FirstOrDefault(c => char.IsLetter(c)) is >= 'א' and <= 'ת';
        return hebrewFirst ? Turned(text) : FromTheRight().Replace(text, m => Turned(m.Value));
    }

    /// <summary>Five columns for each letter from space to tilde, the lowest bit on top.</summary>
    private const string Latin =
        "000000000000005F00000007000700147F147F14242A7F2A12231308646236495620500008070300001C2241000041221C002A1C7F1C2A08083E080800807030000808080808" +
        "00006060002010080402" + "3E5149453E00427F400072494949462141494D331814127F1027454545393C4A49493141211109073649494936464949291E" +
        "0000140000004034000000081422411414141414004122140802015909063E415D594E" +
        "7C1211127C7F494949363E414141227F4141413E7F494949417F090909013E414151737F0808087F00417F41002040413F017F081422417F404040407F021C027F7F0408107F" +
        "3E4141413E7F090909063E4151215E7F0919294626494949320301" + "7F01033F4040403F1F2040201F3F4038403F63140814630304780403615949" + "4D43" +
        "007F4141410204081020004141417F04020102044040404040" + "0003070800" +
        "20545478407F2844443838444444283844" + "44287F385454541800087E090218A4A49C787F0804047800447D40002040403D007F1028440000417F40007C047804787C08040478" +
        "3844444438FC1824241818242418FC7C080404084854545424" + "04043F44243C4040207C1C2040201C3C4030403C44281028444C9090907C4464544C44" +
        "000836410000007700000041360800" + "0201020402";

    private static readonly Dictionary<char, string> Hebrew = new()
    {
        ['א'] = "#...#/##..#/.#.##/.###./##.#./#..##/#...#",
        ['ב'] = "####./...#./...#./...#./...#./...#./#####",
        ['ג'] = ".##../..#../..#../..##./.#.#./#..#./#..##",
        ['ד'] = "#####/...#./...#./...#./...#./...#./...#.",
        ['ה'] = "#####/....#/....#/#...#/#...#/#...#/#...#",
        ['ו'] = ".##../..#../..#../..#../..#../..#../..#..",
        ['ז'] = ".###./..#../..##./..#../..#../..#../..#..",
        ['ח'] = "#####/#...#/#...#/#...#/#...#/#...#/#...#",
        ['ט'] = "#.##./#...#/#...#/#...#/#...#/#...#/####.",
        ['י'] = ".##../..#../..#../...../...../...../.....",
        ['ך'] = "#####/....#/....#/....#/....#/....#/....#/....#",
        ['כ'] = "####./....#/....#/....#/....#/....#/####.",
        ['ל'] = "#..../#..../#####/....#/....#/...#./..#..",
        ['ם'] = "#####/#...#/#...#/#...#/#...#/#...#/#####",
        ['מ'] = "#.##./.#..#/##..#/#...#/#...#/#...#/#.###",
        ['ן'] = ".##../..#../..#../..#../..#../..#../..#../..#..",
        ['נ'] = "..##./...#./...#./...#./...#./...#./.####",
        ['ס'] = "#####/#...#/#...#/#...#/#...#/.#.#./..#..",
        ['ע'] = "#...#/#...#/#...#/.#..#/..#.#/...##/####.",
        ['ף'] = "####./#...#/##..#/....#/....#/....#/....#/....#",
        ['פ'] = "####./#...#/##..#/....#/....#/....#/####.",
        ['ץ'] = "#...#/#...#/.#.#./.##../.#.../.#.../.#.../.#...",
        ['צ'] = "#...#/#...#/.#.#./..##./...#./....#/#####",
        ['ק'] = "#####/....#/#...#/#...#/#..#./#..../#..../#....",
        ['ר'] = "####./....#/....#/....#/....#/....#/....#",
        ['ש'] = "#.#.#/#.#.#/#.#.#/#.#.#/#.#.#/##..#/####.",
        ['ת'] = ".####/.#..#/.#..#/.#..#/.#..#/.#..#/##..#",
    };

    public PictureDots Dots() => new(width, height, points);
    public ImagePayload Image() => new(Convert.ToBase64String(Png()), "image/png", width, height);

    public byte[] Png()
    {
        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        void Part(string name, byte[] data)
        {
            byte[] body = [.. Encoding.ASCII.GetBytes(name), .. data];
            var four = new byte[4];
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
        using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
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
