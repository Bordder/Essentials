using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Essentials.Tools.Screenshots;
using Windows.Graphics.Imaging;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;
using Windows.Media.Ocr;
using System.Runtime.InteropServices.WindowsRuntime;

static class P
{
    [DllImport("user32")] static extern void keybd_event(byte k, byte s, uint f, nint e);
    [DllImport("user32")] static extern void mouse_event(uint f, int x, int y, uint d, nint e);
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);

    static Shot Draw(string text, double size, Brush fore, Brush back, int w, int h)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(back, null, new Rect(0, 0, w, h));
            dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, fore, 1), new Point(4, 2));
        }
        var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v);
        return Shot.From(b);
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0) { EndToEnd(args[0]); return; }
        Console.WriteLine("Languages: " + string.Join(", ", WindowsTextReader.Languages()) + " max " + OcrEngine.MaxImageDimension);
        var para = "The quick brown fox jumps over the lazy dog.\nOpen Settings, then choose Display (2 screens).\nTotal: $1,249.50 on 02/01/2027 at 14:35\nhttps://github.com/alfbaggers/Essentials";
        var table = new[] { ("Name", "Size", "Date"), ("report.pdf", "120 KB", "Monday"), ("holiday.png", "3 MB", "Friday") };
        foreach (var size in new[] { 11.0, 12, 14, 20, 40 })
        foreach (var dark in new[] { false, true })
            Show($"{size}px dark={dark}", Draw(para, size, dark ? Brushes.White : Brushes.Black, dark ? Brushes.Black : Brushes.White, (int)(size * 27), (int)(size * 6)), para);
        Show("one word", Draw("Save", 12, Brushes.Black, Brushes.White, 36, 20), "Save");
        Show("blank", Draw("", 12, Brushes.Black, Brushes.White, 300, 200), "");
        var vis = new DrawingVisual();
        using (var dc = vis.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 600, 100));
            for (var i = 0; i < 3; i++)
            foreach (var (t, x) in new[] { (table[i].Item1, 5), (table[i].Item2, 250), (table[i].Item3, 450) })
                dc.DrawText(new FormattedText(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, Brushes.Black, 1), new Point(x, 5 + i * 28));
        }
        var b = new RenderTargetBitmap(600, 100, 96, 96, PixelFormats.Pbgra32); b.Render(vis);
        Show("table", Shot.From(b), "");
        var big = System.Diagnostics.Stopwatch.StartNew();
        Show("full 2560x1440", Draw(string.Join("\n", Enumerable.Repeat(para, 18)), 14, Brushes.Black, Brushes.White, 2560, 1440), null);
        Console.WriteLine($"took {big.ElapsedMilliseconds} ms");
    }

    static void Show(string name, Shot s, string? want)
    {
        var got = ReadText.Join(TextRows.Arrange(Task.Run(() => WindowsTextReader.ReadAsync(s.Pixels, s.Width, s.Height, "")).Result!), false, "\n");
        var plain = Task.Run(async () =>
        {
            using var p = SoftwareBitmap.CreateCopyFromBuffer(s.Pixels.AsBuffer(), BitmapPixelFormat.Bgra8, s.Width, s.Height, BitmapAlphaMode.Premultiplied);
            try { return string.Join("\n", (await OcrEngine.TryCreateFromUserProfileLanguages().RecognizeAsync(p)).Lines.Select(l => l.Text)); } catch (Exception e) { return e.Message; }
        }).Result;
        if (want is null) { Console.WriteLine($"== {name}: {got.Length} chars, lines {got.Split('\n').Length}"); return; }
        Console.WriteLine($"== {name}: {(got == want ? "EXACT" : "DIFFERENT")}; without preparing: {(plain == want ? "EXACT" : "DIFFERENT")}");
        if (got != want) Console.WriteLine(got);
        if (plain != want) Console.WriteLine("-- plain:\n" + plain);
    }

    static void Snap(string path)
    {
        var d = Desktop.Take(false);
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(d.Shot.Bitmap));
        using var f = File.Create(path); e.Save(f);
    }

    static void EndToEnd(string folder)
    {
        // A window with text, then the real app's shortcut and a real drag over it.
        var w = new Window { Left = 100, Top = 100, Width = 500, Height = 220, Topmost = true, WindowStyle = WindowStyle.None, Content = new System.Windows.Controls.TextBlock { Text = "Essentials can copy this line\nand this one too.", FontSize = 15, Margin = new Thickness(20) } };
        w.Show();
        void Wait(int ms) { var f = new System.Windows.Threading.DispatcherFrame(); _ = Task.Delay(ms).ContinueWith(_ => f.Continue = false); System.Windows.Threading.Dispatcher.PushFrame(f); }
        void Press(params byte[] keys) { foreach (var k in keys) keybd_event(k, 0, 0, 0); foreach (var k in keys.Reverse()) keybd_event(k, 0, 2, 0); }
        try { Clipboard.SetDataObject("before", true); } catch (Exception e) { Console.WriteLine(e.Message); }
        Wait(1500);
        SetCursorPos(105, 105); Press(0x11, 0x12, 0x54); Wait(2500); Snap(Path.Combine(folder, "picker.png"));
        mouse_event(2, 0, 0, 0, 0); Wait(200);
        for (var i = 1; i <= 10; i++) { SetCursorPos(105 + i * 40, 105 + i * 10); mouse_event(1, 0, 0, 0, 0); Wait(40); }
        Snap(Path.Combine(folder, "drag.png"));
        mouse_event(4, 0, 0, 0, 0); Wait(2500); Snap(Path.Combine(folder, "done.png"));
        Console.WriteLine("Clipboard now: " + Clipboard.GetText());
        // Cancel with the keyboard: the clipboard must stay.
        Press(0x11, 0x12, 0x54); Wait(1500); Press(0x1B); Wait(1000); Snap(Path.Combine(folder, "cancelled.png"));
        // An empty part: the clipboard must stay as well.
        SetCursorPos(300, 230); Press(0x11, 0x12, 0x54); Wait(1500); mouse_event(2, 0, 0, 0, 0); Wait(100);
        for (var i = 1; i <= 5; i++) { SetCursorPos(300 + i * 30, 230 + i * 12); mouse_event(1, 0, 0, 0, 0); Wait(40); }
        mouse_event(4, 0, 0, 0, 0); Wait(2500); Snap(Path.Combine(folder, "cancelled.png"));
        Console.WriteLine("After empty: " + Clipboard.GetText());
        // The editor's own shortcut, on a picture of the same text.
        Press(0x10, 0x2C); Wait(1500); SetCursorPos(105, 105); Wait(100); mouse_event(2, 0, 0, 0, 0); Wait(100);
        for (var i = 1; i <= 10; i++) { SetCursorPos(105 + i * 40, 105 + i * 5); mouse_event(1, 0, 0, 0, 0); Wait(40); }
        mouse_event(4, 0, 0, 0, 0); Wait(2500); w.Topmost = false; Press(0x11, 0x54); Wait(2500); Snap(Path.Combine(folder, "done.png"));
        Console.WriteLine("From editor: " + Clipboard.GetText());
        Console.WriteLine("After Esc: " + Clipboard.GetText());
    }
}
