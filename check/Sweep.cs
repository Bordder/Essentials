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
    static int Distance(string a, string b)
    {
        var d = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++) { var p = d[0]; d[0] = i; for (var j = 1; j <= b.Length; j++) { var t = d[j]; d[j] = Math.Min(Math.Min(d[j], d[j - 1]) + 1, p + (a[i - 1] == b[j - 1] ? 0 : 1)); p = t; } }
        return d[^1];
    }
    public static void Run()
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        string[] texts = ["Save", "Cancel", "OK", "45%", "1,284 files", "Error code 0x80070005",
            "The quick brown fox jumps over the lazy dog.\nOpen Settings, then choose Display (2 screens).\nTotal: $1,249.50 on 02/01/2027 at 14:35\nhttps://github.com/alfbaggers/Essentials",
            "Your order has been sent and should arrive by\nTuesday. If you have any questions, reply to this\nmessage or call us on 020 7946 0018.\nThanks, the team at Harbour & Sons"];
        double[] scales = [1, 1.5, 2, 2.5, 3, 4, 5];
        Console.WriteLine("SWEEP errors per font size (short texts | long texts); columns = scale " + string.Join(" ", scales));
        foreach (var size in new[] { 10.0, 12, 13, 14, 16, 20, 28, 40 })
        {
            var cells = new List<string>();
            foreach (var scale in scales)
            {
                int few = 0, many = 0;
                foreach (var font in new[] { "Segoe UI", "Consolas", "Arial" })
                foreach (var dark in new[] { false, true })
                foreach (var t in texts)
                {
                    var v = new DrawingVisual(); int w, h;
                    using (var dc = v.RenderOpen())
                    {
                        var f = new FormattedText(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(font), size, dark ? Brushes.White : Brushes.Black, 1);
                        w = (int)f.Width + 9; h = (int)f.Height + 5;
                        dc.DrawRectangle(dark ? new SolidColorBrush(Color.FromRgb(30, 31, 34)) : Brushes.White, null, new Rect(0, 0, w, h));
                        dc.DrawText(f, new Point(4, 2));
                    }
                    var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v);
                    var s = Shot.From(b);
                    var r = TextPicture.Prepare(s.Pixels, w, h, 10000, scale);
                    using var p = SoftwareBitmap.CreateCopyFromBuffer(r.Pixels.AsBuffer(), BitmapPixelFormat.Bgra8, r.Width, r.Height, BitmapAlphaMode.Premultiplied);
                    var lines = Task.Run(async () => await engine.RecognizeAsync(p)).Result.Lines;
                    var e = Distance(string.Join("\n", lines.Select(l => l.Text)), t);
                    if (t.Length < 30) few += e; else many += e;
                }
                cells.Add($"{few,3}|{many,3}");
            }
            Console.WriteLine($"SWEEP {size,3}px  " + string.Join("   ", cells));
        }
    }
}
