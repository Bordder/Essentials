using System.Security.Cryptography;
using System.Text;
using Essentials.Tools.Archives.Engine;

// Archives.Tests.exe <fixtures folder> <empty work folder>
var fixtures = args[0];
var work = Path.GetFullPath(args[1]);
var none = CancellationToken.None;
int passed = 0, failed = 0;
var expected = File.ReadAllLines(Path.Combine(fixtures, "expected.sha256"))
    .Select(l => l.Split("  ", 2)).ToDictionary(p => p[1].TrimStart('*')[2..], p => p[0]);

void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine($"ok    {name}"); }
    catch (Exception error) { failed++; Console.WriteLine($"FAIL  {name}: {error.GetType().Name} {error.Message}\n{error.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Archives"))}"); }
}
void Is(bool condition, string what) { if (!condition) throw new Exception(what); }
T Throws<T>(Action body) where T : Exception
{
    try { body(); } catch (T error) { return error; }
    throw new Exception($"expected {typeof(T).Name}");
}
string Fresh(string name) { var path = Path.Combine(work, name.Replace(' ', '_')); Directory.CreateDirectory(path); return path; }
string Fixture(string name) => Path.Combine(fixtures, name);
void SameTree(string root)
{
    foreach (var (file, hash) in expected)
    {
        var path = Path.Combine(root, file);
        Is(File.Exists(path), $"{file} is missing");
        Is(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) == hash, $"{file} differs");
    }
    Is(Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length == expected.Count, "extra files");
}
bool Clean(string folder) => !Directory.EnumerateFileSystemEntries(folder, ".essentials-*").Any();
ExtractResult Extract(string file, string to, string? password = null, ExtractOptions? options = null)
{
    using var archive = ArchiveFile.Open(file, password);
    var progress = new JobProgress();
    return ExtractJob.Run(archive, to, options ?? new(), password, progress, none);
}

// ---- Archives made by other programs ----
foreach (var name in new[] { "plain.rar", "solid.rar", "set.part1.rar", "set.part3.rar", "plain.7z", "split.7z.001", "split.7z.002", "plain.zip", "split.zip.001",
    "plain.tar", "plain.tar.gz", "short.tgz", "plain.tar.bz2", "plain.tar.xz", "plain.tar.zst", "plain.cpio", "really-a-rar.zip" })
    Test($"extract {name}", () =>
    {
        var to = Fresh("x-" + name);
        var result = Extract(Fixture(name), to);
        Is(result.Problems.Count == 0, string.Join("; ", result.Problems));
        SameTree(Path.Combine(to, "tree"));
        Is(Directory.Exists(Path.Combine(to, "tree", "empty")), "empty folder lost");
        Is(result.Created.Count == 1 && Clean(to), "leftovers");
        Is(File.GetLastWriteTimeUtc(Path.Combine(to, "tree", "hello.txt")) == new DateTime(2024, 3, 10, 12, 0, 0), "wrong date " + File.GetLastWriteTimeUtc(Path.Combine(to, "tree", "hello.txt")));
    });
foreach (var name in new[] { "plain.wim", "plain.iso" })
    Test($"extract {name} into a tidy folder", () => { var to = Fresh("x-" + name); Extract(Fixture(name), to); SameTree(Path.Combine(to, "plain")); });
Test("extract a lone .gz", () => { var to = Fresh("x-gz"); Extract(Fixture("hello.txt.gz"), to); Is(File.ReadAllText(Path.Combine(to, "hello.txt")) == "hello\n", "content"); });

// ---- Passwords ----
foreach (var name in new[] { "pass.rar", "hidden.rar", "pass.7z", "hidden.7z", "legacy-pass.zip", "aes-pass.zip" })
    Test($"password {name}", () =>
    {
        var to = Fresh("p-" + name);
        Is(!Throws<ArchivePasswordException>(() => Extract(Fixture(name), to)).WasWrong, "should ask first");
        Is(Throws<ArchivePasswordException>(() => Extract(Fixture(name), to, "nope")).WasWrong, "should say wrong");
        Is(!Directory.EnumerateFileSystemEntries(to).Any(), "wrong password left files");
        Extract(Fixture(name), to, "pass");
        SameTree(Path.Combine(to, "tree"));
    });

// ---- Damage ----
foreach (var name in new[] { "truncated.zip", "truncated.tar.gz" })
    Test($"damage {name}", () =>
    {
        var to = Fresh("d-" + name);
        using var archive = ArchiveFile.Open(Fixture(name));
        var result = ExtractJob.Run(archive, to, new(), null, new(), none);
        Is(archive.Warning is not null || result.Problems.Count > 0, "damage not reported");
        Console.WriteLine($"      {archive.Warning} | {string.Join("; ", result.Problems)} | {result.Files} files");
    });
Test("damage truncated.7z", () => Console.WriteLine("      " + Throws<ArchiveException>(() => ArchiveFile.Open(Fixture("truncated.7z")).Dispose()).Message));
Test("damage corrupt.zip", () =>
{
    var to = Fresh("d-corrupt");
    var result = Extract(Fixture("corrupt.zip"), to);
    Is(result.Problems.Count == 1 && result.Files == expected.Count - 1, $"{result.Problems.Count} problems, {result.Files} files");
    Is(!File.Exists(Path.Combine(to, "tree", "sub folder", "deep", "random.bin")), "kept the broken file");
    using var archive = ArchiveFile.Open(Fixture("corrupt.zip"));
    Is(archive.Test(null, new(), none).Problems.Count == 1, "test missed it");
});
Test("integrity test of a good archive", () => { using var a = ArchiveFile.Open(Fixture("plain.rar")); var r = a.Test(null, new(), none); Is(r.Problems.Count == 0 && r.Files == expected.Count, $"{r.Files}"); });
Test("not an archive", () => Throws<ArchiveException>(() => ArchiveFile.Open(Fixture("not-an-archive.zip"))));
Test("empty file", () => Throws<ArchiveException>(() => ArchiveFile.Open(Fixture("empty.zip"))));
Test("missing part", () => { var f = Fresh("part"); File.Copy(Fixture("set.part2.rar"), Path.Combine(f, "set.part2.rar")); Is(Throws<ArchiveException>(() => ArchiveFile.Open(Path.Combine(f, "set.part2.rar"))).Message.Contains("set.part1.rar"), "message"); });
Test("missing middle part", () =>
{
    var f = Fresh("part-middle"); foreach (var n in new[] { 1, 3 }) File.Copy(Fixture($"set.part{n}.rar"), Path.Combine(f, $"set.part{n}.rar"));
    using var a = ArchiveFile.Open(Path.Combine(f, "set.part1.rar"));
    var r = ExtractJob.Run(a, f, new(), null, new(), none);
    Is(a.Warning is not null || r.Problems.Count > 0, "silent"); Console.WriteLine($"      {a.Warning} | {string.Join("; ", r.Problems)}");
});
Test("archive with nothing in it", () => { var to = Fresh("nothing"); Is(Extract(Fixture("nothing.zip"), to).Created.Count == 0, "created"); });

// ---- Hostile archives ----
foreach (var name in new[] { "hostile.zip", "hostile.tar" })
    Test($"hostile {name} stays inside", () =>
    {
        var parent = Fresh("h-" + name); var to = Path.Combine(parent, "a", "b", "dest"); Directory.CreateDirectory(to);
        var before = Directory.GetFileSystemEntries(parent, "*", SearchOption.AllDirectories).Length;
        var result = Extract(Fixture(name), to);
        var all = Directory.GetFiles(parent, "*", SearchOption.AllDirectories);
        Is(all.All(f => f.StartsWith(to + Path.DirectorySeparatorChar)), "escaped: " + string.Join(", ", all.Where(f => !f.StartsWith(to))));
        var root = Path.Combine(to, "hostile");
        foreach (var file in new[] { "escape.txt", "_CON", "_nul.txt", "dir/_COM1.log", "stream.txt_hidden", "what_.txt", "ok.txt", "same.txt", "SAME (2).txt" })
            Is(File.Exists(Path.Combine(root, file)), $"{file} missing; have {string.Join(", ", all.Select(f => Path.GetRelativePath(root, f)))}");
        if (name.EndsWith("tar")) Is(result.SkippedLinks == 1 && Directory.Exists(Path.Combine(root, "way-out")) && new DirectoryInfo(Path.Combine(root, "way-out")).LinkTarget is null, "link made");
        Console.WriteLine("      " + string.Join("; ", result.Problems));
    });
foreach (var name in new[] { "links.tar", "links.zip", "links.7z" })
    Test($"links {name}", () =>
    {
        var to = Fresh("l-" + name); var r = Extract(Fixture(name), to); var root = Path.Combine(to, "links");
        Is(r.SkippedLinks == 2 && !File.Exists(Path.Combine(root, "soft.txt")) && !SafePath.Exists(Path.Combine(root, "root")), $"links {r.SkippedLinks}");
        Is(File.ReadAllText(Path.Combine(root, "hard.txt")) == "data\n", "hard link");
        Is(Directory.GetFiles(root, "read*").Length == 2, "capitals clash");
    });
Test("names", () =>
{
    foreach (var (raw, clean) in new[] { ("a/b", "a/b"), ("../x", "x"), ("C:\\x", "C_/x"), ("con.txt", "_con.txt"), ("CON .txt", "_CON .txt"), ("a.", "a_"), ("a. .", "a___"), ("..", ""), ("...", "___"), ("a\0b", "a_b"), ("console", "console"), ("com¹", "_com¹") })
        Is(SafePath.Clean(raw) == clean, $"{raw} -> {SafePath.Clean(raw)}");
    foreach (var (file, folder) in new[] { ("a.tar.gz", "a"), ("a.b.zip", "a.b"), ("a.part01.rar", "a"), ("a.7z.001", "a"), ("a.tgz", "a"), ("a", "a") })
        Is(ExtractJob.FolderNameFor("C:/" + file) == folder, file + " -> " + ExtractJob.FolderNameFor("C:/" + file));
});

Test("name repair leaves good names alone", () =>
{
    Is(NameRepair.FromUtf8("├╝n├» µùÑµ£¼.txt") == "ünï 日本.txt", NameRepair.FromUtf8("├╝n├» µùÑµ£¼.txt")!);
    foreach (var name in new[] { "plain.txt", "über.txt", "日本.txt", "é", "" }) Is(NameRepair.FromUtf8(name) == name, name);
});

// ---- Existing files ----
Test("clashes", () =>
{
    var to = Fresh("clash");
    File.WriteAllText(Path.Combine(to, "one.txt"), "mine"); File.SetAttributes(Path.Combine(to, "one.txt"), FileAttributes.ReadOnly);
    var here = new ExtractOptions { TidyFolder = false };
    Extract(Fixture("loose.zip"), to, options: here with { WhenExists = Clash.Skip });
    Is(File.ReadAllText(Path.Combine(to, "one.txt")) == "mine" && File.Exists(Path.Combine(to, "two.txt")), "skip");
    Extract(Fixture("loose.zip"), to, options: here);
    Is(File.ReadAllText(Path.Combine(to, "one (2).txt")) == "1", "keep both");
    Extract(Fixture("loose.zip"), to, options: here with { WhenExists = Clash.Replace });
    Is(File.ReadAllText(Path.Combine(to, "one.txt")) == "1", "replace");
    Extract(Fixture("loose.zip"), to); Extract(Fixture("loose.zip"), to);
    Is(Directory.Exists(Path.Combine(to, "loose")) && Directory.Exists(Path.Combine(to, "loose (2)")), "tidy folders");
});
Test("only some files, from a folder inside", () =>
{
    var to = Fresh("some"); using var a = ArchiveFile.Open(Fixture("solid.rar"));
    ExtractJob.Run(a, to, new(), null, new(), none, [.. a.Entries.Where(e => e.IsInside("tree/sub folder/deep"))], "tree/sub folder/deep");
    Is(Directory.GetFileSystemEntries(to).Single().EndsWith("random.bin"), "wrong files");
});
Test("cancel leaves nothing", () =>
{
    var to = Fresh("cancel"); using var stop = new CancellationTokenSource(); using var a = ArchiveFile.Open(Fixture("plain.7z"));
    stop.Cancel();
    Throws<OperationCanceledException>(() => ExtractJob.Run(a, Path.Combine(to, "new"), new(), null, new(), stop.Token));
    Is(!Directory.EnumerateFileSystemEntries(to).Any(), "left something");
    var sources = new[] { Path.Combine(work, "x-plain.rar", "tree") };
    Throws<OperationCanceledException>(() => ArchiveWriter.Create(sources, to, "c", new() { Kind = ArchiveKind.SevenZip }, new(), stop.Token));
    Is(!Directory.EnumerateFileSystemEntries(to).Any(), "left something");
});

// ---- Making archives ----
var tree = Path.Combine(work, "x-plain.rar", "tree");
var made = Fresh("made");
foreach (var (name, options) in new (string, CompressOptions)[]
{
    ("zip", new()), ("zip-store", new() { Strength = Strength.Store }), ("zip-best", new() { Strength = Strength.Best }), ("zip-pass", new() { Password = "p4ss word!" }),
    ("7z", new() { Kind = ArchiveKind.SevenZip }), ("7z-best", new() { Kind = ArchiveKind.SevenZip, Strength = Strength.Best }),
    ("7z-pass", new() { Kind = ArchiveKind.SevenZip, Password = "pässwörd 日" }), ("7z-hidden", new() { Kind = ArchiveKind.SevenZip, Password = "pass", HideNames = true }),
    ("tar", new() { Kind = ArchiveKind.Tar }), ("targz", new() { Kind = ArchiveKind.TarGz }), ("targz-best", new() { Kind = ArchiveKind.TarGz, Strength = Strength.Best }),
    ("zip-parts", new() { PartSize = 1_000_000 }), ("7z-parts", new() { Kind = ArchiveKind.SevenZip, PartSize = 1_000_000 }), ("targz-parts", new() { Kind = ArchiveKind.TarGz, PartSize = 700_000 }),
    ("one-part", new() { PartSize = 100_000_000 }),
})
    Test($"make {name}", () =>
    {
        var progress = new JobProgress();
        var result = ArchiveWriter.Create([tree], made, name, options, progress, none);
        Is(result.Problems.Count == 0 && Clean(made) && result.Files == expected.Count, $"files {result.Files} {string.Join("; ", result.Problems)}");
        Is(options.PartSize is 0 or 100_000_000 ? result.Created.Count == 1 : result.Created.Count > 2, $"parts {result.Created.Count}");
        if (options.HideNames) Throws<ArchivePasswordException>(() => ArchiveFile.Open(result.Created[0]));
        else if (options.Password is not null) { using var a = ArchiveFile.Open(result.Created[0]); Is(a.IsEncrypted && a.Entries.Count > 0, "names should show"); }
        var to = Fresh("back-" + name);
        Is(Extract(result.Created[0], to, options.Password).Problems.Count == 0, "problems");
        SameTree(Path.Combine(to, "tree"));
        Is(Directory.Exists(Path.Combine(to, "tree", "empty")), "empty folder lost");
        Console.WriteLine($"      {result.OriginalSize} -> {result.PackedSize}, progress {progress.Fraction:0.00}");
    });
Test("ZIP refuses a password it can't store", () => Throws<ArchiveException>(() => ArchiveWriter.Create([tree], made, "bad", new() { Password = "pässword" }, new(), none)));
Test("never overwrites", () => Is(ArchiveWriter.Create([tree], made, "zip", new(), new(), none).Created[0].EndsWith("zip (2).zip"), "name"));
Test("same name twice", () =>
{
    var a = Fresh("dup/a"); var b = Fresh("dup/b"); File.WriteAllText(a + "/n.txt", "a"); File.WriteAllText(b + "/n.txt", "b");
    var r = ArchiveWriter.Create([a + "/n.txt", b + "/n.txt"], made, "dup", new(), new(), none);
    using var x = ArchiveFile.Open(r.Created[0]); Is(x.Entries.Select(e => e.Path).SequenceEqual(["n.txt", "n (2).txt"]), string.Join(",", x.Entries.Select(e => e.Path)));
});
Test("a file locked by another program is reported", () =>
{
    var f = Fresh("locked"); File.WriteAllText(f + "/open.txt", "x"); File.WriteAllText(f + "/fine.txt", "y");
    using var hold = new FileStream(f + "/open.txt", FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    foreach (var kind in new[] { ArchiveKind.Zip, ArchiveKind.SevenZip, ArchiveKind.TarGz })
    {
        var r = ArchiveWriter.Create([f], made, "locked", new() { Kind = kind }, new(), none);
        Is(r.Problems.Count == 1 && r.Files == 1, $"{kind} {r.Problems.Count} {r.Files}");
        using var a = ArchiveFile.Open(r.Created[0]); Is(a.Warning is null && a.Entries.Count(e => !e.IsFolder && e.Size > 0) == 1, $"{kind} " + string.Join(",", a.Entries.Select(e => e.Path)));
    }
});

// ---- Changing archives ----
foreach (var (name, password) in new[] { ("plain.zip", null), ("plain.7z", null), ("plain.tar", null), ("aes-pass.zip", "pass"), ("pass.7z", "pass"), ("hidden.7z", "pass") })
    Test($"change {name}", () =>
    {
        var f = Fresh("c-" + name); var path = Path.Combine(f, name); File.Copy(Fixture(name), path);
        var extra = Path.Combine(f, "hello.txt"); File.WriteAllText(extra, "changed");
        using (var a = ArchiveFile.Open(path, password))
            ArchiveWriter.Change(a, [extra], "tree", [.. a.Entries.Where(e => e.Path == "tree/zeros.bin" || e.Path == "tree/sub folder" || e.IsInside("tree/sub folder"))], password, new(), none);
        if (name == "hidden.7z") Throws<ArchivePasswordException>(() => ArchiveFile.Open(path));
        using var b = ArchiveFile.Open(path, password);
        Is(b.Entries.Count(e => !e.IsFolder) == 2, string.Join(",", b.Entries.Select(e => e.Path)));
        if (password is not null) Is(b.Entries.Single(e => e.Name == "hello.txt").IsEncrypted, "new file is not encrypted");
        var r = ExtractJob.Run(b, f, new(), password, new(), none);
        Is(r.Problems.Count == 0 && File.ReadAllText(Path.Combine(f, "tree", "hello.txt")) == "changed" && Clean(f), "content");
    });
Test("RAR and split sets can't be changed", () => { foreach (var n in new[] { "plain.rar", "split.7z.001", "plain.tar.gz" }) { using var a = ArchiveFile.Open(Fixture(n)); Is(!a.CanChange, n); } });

Test("many small files", () =>
{
    var f = Fresh("many"); for (var i = 0; i < 5000; i++) File.WriteAllText($"{f}/{i}.txt", new string('x', i));
    foreach (var kind in new[] { ArchiveKind.Zip, ArchiveKind.SevenZip })
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var r = ArchiveWriter.Create([f], made, "many", new() { Kind = kind }, new(), none);
        var to = Fresh("many-back-" + kind); Is(Extract(r.Created[0], to).Files == 5000 && r.Files == 5000, "count");
        Is(new FileInfo($"{to}/many/4999.txt").Length == 4999, "size"); Console.WriteLine($"      {kind} {clock.ElapsedMilliseconds} ms");
    }
});
if (args.Contains("--speed")) Test("speed", () =>
{
    var f = Fresh("speed"); var random = new Random(1); var words = Enumerable.Range(0, 4000).Select(_ => random.Next().ToString("x")).ToArray();
    using (var w = new StreamWriter(f + "/text.log")) for (var i = 0; i < 12_000_000; i++) { w.Write(words[(int)(Math.Pow(random.NextDouble(), 2) * 4000)]); w.Write(' '); }
    foreach (var (kind, password) in new[] { (ArchiveKind.SevenZip, (string?)null), (ArchiveKind.SevenZip, "pass"), (ArchiveKind.Zip, null) })
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var r = ArchiveWriter.Create([f + "/text.log"], made, "speed", new() { Kind = kind, Password = password, Strength = Strength.Fast }, new(), none);
        var write = clock.Elapsed.TotalSeconds; clock.Restart();
        using var a = ArchiveFile.Open(r.Created[0], password); Is(a.Test(password, new(), none).Problems.Count == 0, "test");
        Console.WriteLine($"      {kind} {(password is null ? "" : "with password ")}{r.OriginalSize >> 20} MB: compress {write:0.0} s, extract {clock.Elapsed.TotalSeconds:0.0} s, size {r.PackedSize}");
    }
});
if (args.Contains("--large")) Test("over 4 GB", () =>
{
    var f = Fresh("large"); using (var s = File.Create(f + "/big.bin")) { s.SetLength(4_500_000_000); s.Position = 4_499_999_990; s.Write("the end"u8); }
    foreach (var kind in new[] { ArchiveKind.Zip, ArchiveKind.TarGz, ArchiveKind.SevenZip })
    {
        var r = ArchiveWriter.Create([f + "/big.bin"], made, "large", new() { Kind = kind, Strength = Strength.Fast }, new(), none);
        using var a = ArchiveFile.Open(r.Created[0]); Is(a.TotalSize == 4_500_000_000 && a.Test(null, new(), none).Problems.Count == 0, kind.ToString());
        Console.WriteLine($"      {kind} {r.PackedSize}");
    }
});

Console.WriteLine($"\n{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
