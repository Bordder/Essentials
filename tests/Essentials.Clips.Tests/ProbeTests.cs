using Essentials.Tools.Clips.Engine;
using FFmpeg.AutoGen;
namespace Essentials.Clips.Tests;
public unsafe class ProbeTests(ClipFixture clips) : IClassFixture<ClipFixture> { [Fact] public void Probe() {
  using var s = new MediaReader(clips.Clip); var t = clips.Out("p.mp4");
  var o = new ExportOptions { Source = clips.Clip, Target = t, Start = 0, End = 4, Kind = ExportKind.FitSize, MaxBytes = 200_000 };
  var notes = ""; Exporter.Run(o with { Log = m => notes += m }, null, default);
  using var r = new MediaReader(t); var st = r.Format->streams[r.VideoStream];
  Assert.Fail($"source {s.Details.FrameRate} {s.Details.Height}; {Exporter.Plan(o, s.Details)}; out pictures {MediaTests.Measure(t).Pictures} rate {r.Details.FrameRate} {r.Details.Height} avg {st->avg_frame_rate.num}/{st->avg_frame_rate.den} r {st->r_frame_rate.num}/{st->r_frame_rate.den} par {st->codecpar->framerate.num}/{st->codecpar->framerate.den} {notes}"); } }
