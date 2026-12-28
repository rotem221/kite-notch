using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Kitte.App;

/// <summary>A drawing as a picture file: on its paper, or see-through when it was
/// drawn right on the screen.</summary>
public static class DrawingPicture
{
    /// <summary>For the brain: large enough to see what is wrong, small enough to be quick.</summary>
    public static ImagePayload? Look(ScreenCard card) =>
        Image(card, longSide: 720) is { } image ? new ImagePayload(Convert.ToBase64String(Png(image)), "image/png", image.PixelWidth, image.PixelHeight) : null;

    public static byte[]? Png(ScreenCard card) => Image(card, longSide: 2400) is { } image ? Png(image) : null;

    private static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = new MemoryStream();
        encoder.Save(file);
        return file.ToArray();
    }

    private static RenderTargetBitmap? Image(ScreenCard card, double longSide)
    {
        if (card.Picture is not { } picture) return null;
        var size = card.PictureSize;
        if (!(size.Width > 0) || !(size.Height > 0)) return null;
        var paper = card.BackgroundHex == "none" ? null : card.BackgroundHex ?? "#FFFFFF";
        var margin = paper is null ? 0 : Math.Max(size.Width, size.Height) * 0.04;
        var ink = paper is not null && CardView.Luminance(paper) < 0.5 ? Colors.White : Colors.Black;
        var whole = new CGSize(size.Width + 2 * margin, size.Height + 2 * margin);
        var scale = DrawingFile.Scale(whole, longSide);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            if (paper is not null) dc.DrawRectangle(Theme.Brush(paper), null, new Rect(0, 0, whole.Width + 1, whole.Height + 1));
            var k = size.Width / picture.Box.Width;
            dc.PushClip(new RectangleGeometry(new Rect(margin, margin, size.Width, size.Height)));
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, margin - picture.Box.MinX * k, margin - picture.Box.MinY * k));
            foreach (var element in picture.Elements) PenStrokes.Paint(dc, new PenStroke(element), 1, ink);
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }
        var image = new RenderTargetBitmap(Math.Max(1, (int)Math.Round(whole.Width * scale)), Math.Max(1, (int)Math.Round(whole.Height * scale)), 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
    }

    /// <summary>The path of the new file.</summary>
    public static Outcome<string, DrawingFile.SaveError> Save(ScreenCard card, string? name, string? folder, string? home = null)
    {
        static Outcome<string, DrawingFile.SaveError> Failed(string why) => Outcome<string, DrawingFile.SaveError>.Failure(new(why));
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (Png(card) is not { } png) return Failed("The drawing could not be made into a picture.");
        try
        {
            var place = DrawingFile.Folder(folder, home);
            if (folder is null || Path.GetFileName(place.TrimEnd('\\', '/')) == "Kitte")
            {
                try { Directory.CreateDirectory(place); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            if (!Directory.Exists(place)) return Failed($"There is no folder {DrawingFile.Shown(place, home)}.");
            var words = string.IsNullOrEmpty(name) ? card.Text : name;
            var path = DrawingFile.Free(DrawingFile.Name(words), place, File.Exists);
            try
            {
                // (Never over another file.)
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                file.Write(png);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Failed($"Could not save there: {e.Message}"); }
            return Outcome<string, DrawingFile.SaveError>.Success(path);
        }
        catch (DrawingFile.SaveError e) { return Outcome<string, DrawingFile.SaveError>.Failure(e); }
    }
}
