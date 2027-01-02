using System.Diagnostics; using System.Windows.Forms; using Vortice.Direct3D; using Vortice.Direct3D11; using Vortice.DXGI; using Vortice.Mathematics;
static class P {
 [STAThread] static void Main(string[] a) {
  var seconds = double.Parse(a[0]); var fps = double.Parse(a[1]);
  var f = new Form { Text = "Pretend Game", ClientSize = new(800, 500), StartPosition = FormStartPosition.Manual, Location = new(20, 20) }; f.Show(); f.Activate();
  var d = new SwapChainDescription { BufferCount = 2, BufferDescription = new ModeDescription(800, 500, Format.B8G8R8A8_UNorm), BufferUsage = Usage.RenderTargetOutput, OutputWindow = f.Handle, SampleDescription = new(1, 0), Windowed = true, SwapEffect = SwapEffect.FlipDiscard };
  D3D11.D3D11CreateDeviceAndSwapChain(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, null!, d, out var chain, out var dev, out _, out var ctx).CheckError();
  var w = Stopwatch.StartNew(); var next = 0.0; var hitch = 30.0; var n = 0; var own = new List<double>(); var last = 0.0;
  while (w.Elapsed.TotalSeconds < seconds && f.Visible) {
   Application.DoEvents();
   using (var t = chain!.GetBuffer<ID3D11Texture2D>(0)) using (var v = dev!.CreateRenderTargetView(t)) ctx!.ClearRenderTargetView(v, new Color4((n % 60) / 60f, .3f, .5f, 1));
   chain!.Present(0, 0); n++; var now = w.Elapsed.TotalMilliseconds; if (now > 5000) own.Add(now - last); last = now;
   if (w.Elapsed.TotalSeconds > hitch) { Thread.Sleep(300); hitch += 30; }
   next = Math.Max(next + 1000 / fps, w.Elapsed.TotalMilliseconds - 20);
   while (w.Elapsed.TotalMilliseconds < next) Thread.SpinWait(200);
  }
  own.Sort(); var low = own.Skip(own.Count * 99 / 100).Average();
  File.WriteAllText(Path.Combine(Path.GetTempPath(), "own.txt"), $"own counter: {own.Count * 1000 / own.Sum():0.0} FPS, 1% low {1000 / low:0.0}, worst {own[^1]:0.0} ms");
 } }
