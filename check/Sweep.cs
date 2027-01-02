using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Essentials.Tools.Screenshots;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
static class Sweep
{
    // Puts the prepared picture in a bigger canvas, once or several times above each other.
    static (byte[], int, int) Canvas((byte[] P, int W, int H) s, int extra, int copies, int minW, int minH)
    {
        int w = Math.Max(s.W + 2 * extra, minW), h = Math.Max(s.H * copies + 2 * extra, minH);
        var o = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++) Array.Copy(s.P, 0, o, i * 4, 4);
        for (var c = 0; c < copies; c++) for (var y = 0; y < s.H; y++)
            Array.Copy(s.P, y * s.W * 4, o, (((h - s.H * copies) / 2 + c * s.H + y) * w + (w - s.W) / 2) * 4, s.W * 4);
        return (o, w, h);
    }
    public static void Run()
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        string[] texts = ["Save", "Cancel", "OK", "45%", "1,284 files", "Error code 0x80070005", "Settings", "hello@example.com", "Battlefield 6", "7"];
        (string, double, int, int, int, int)[] ways = [("2x", 2, 0, 1, 0, 0), ("3x", 3, 0, 1, 0, 0), ("3x+60", 3, 60, 1, 0, 0), ("3x+200", 3, 200, 1, 0, 0),
            ("3x min800x400", 3, 0, 1, 800, 400), ("3x twice", 3, 0, 2, 0, 0), ("3x three", 3, 0, 3, 0, 0), ("2x three", 2, 0, 3, 0, 0), ("4x twice", 4, 0, 2, 0, 0)];
        foreach (var (name, scale, extra, copies, minW, minH) in ways)
        {
            var line = $"SWEEP {name,-14}"; var wrong = new List<string>();
            foreach (var size in new[] { 11.0, 12, 14, 16, 20, 30 })
            {
                var good = 0; var all = 0;
                foreach (var font in new[] { "Segoe UI", "Consolas", "Arial" })
                foreach (var dark in new[] { false, true })
                foreach (var t in texts)
                {
                    var v = new DrawingVisual(); int w, h;
                    using (var dc = v.RenderOpen())
                    {
                        var f = new FormattedText(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font), size, dark ? Brushes.White : Brushes.Black, 1);
                        w = (int)f.Width + 13; h = (int)f.Height + 9;
                        dc.DrawRectangle(dark ? new SolidColorBrush(Color.FromRgb(30, 31, 34)) : Brushes.White, null, new Rect(0, 0, w, h));
                        dc.DrawText(f, new Point(6, 4));
                    }
                    var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v);
                    var s = Shot.From(b);
                    var (P, W, H) = Canvas(TextPicture.Prepare(s.Pixels, w, h, 10000, scale), extra, copies, minW, minH);
                    using var p = SoftwareBitmap.CreateCopyFromBuffer(P.AsBuffer(), BitmapPixelFormat.Bgra8, W, H, BitmapAlphaMode.Premultiplied);
                    var lines = Task.Run(async () => await engine.RecognizeAsync(p)).Result.Lines.Select(l => l.Text).ToList();
                    all++;
                    if (lines.Count >= 1 && lines.Any(l => l == t)) good++; else wrong.Add($"{t}@{size}{font[0]}=>{string.Join("/", lines)}");
                }
                line += $" {size}px {good}/{all}";
            }
            Console.WriteLine(line);
            Console.WriteLine("SWEEP    wrong: " + string.Join("; ", wrong.Take(14)));
        }
    }
}
