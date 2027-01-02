using System.IO;
using System.Windows;
using System.Windows.Threading;
using Essentials.Games;
static class P
{
    [STAThread]
    static void Main(string[] a)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (a.Length > 0 && a[0] == "game")
        {
            var w = new Window { Width = 900, Height = 600, Left = 50, Top = 50, Title = "Pretend game" };
            w.Show();
            if (a.Length > 1) { var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(double.Parse(a[1])) }; t.Tick += (_, _) => app.Shutdown(); t.Start(); }
            app.Run(); return;
        }
        Console.SetOut(new StreamWriter(a.Length > 1 ? a[1] : "check-out.txt") { AutoFlush = true });
        var watcher = GameWatcher.Shared;
        watcher.Log = (m, e) => Console.WriteLine($"LOG {m} {e}");
        watcher.Watch(g => Console.WriteLine($"STARTED {g} (now {DateTime.UtcNow})"), g => Console.WriteLine($"QUIT {g.Name} (now {DateTime.UtcNow})"));
        Task.Run(() => { foreach (var p in watcher.Open()) Console.WriteLine("OPEN " + p); });
        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(16) }; end.Tick += (_, _) => app.Shutdown(); end.Start();
        app.Run();
    }
}
