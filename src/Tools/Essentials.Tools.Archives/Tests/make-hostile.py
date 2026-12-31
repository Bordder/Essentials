"""Archives with names that try to escape the destination or upset Windows."""
import io, sys, tarfile, zipfile
out = sys.argv[1]
names = ["../../escape.txt", "/absolute.txt", "C:/Windows/evil.txt", "..\\..\\back.txt", "a/../../b.txt", "CON", "nul.txt",
         "dir/COM1.log", "trail. ", "stream.txt:hidden", "what?.txt", "ok.txt", "\\\\server\\share\\x.txt", "same.txt", "SAME.txt"]
with zipfile.ZipFile(f"{out}/hostile.zip", "w") as z:
    for n in names: z.writestr(zipfile.ZipInfo(n), n)
with tarfile.open(f"{out}/hostile.tar", "w") as t:
    for n in names:
        i = tarfile.TarInfo(n); i.size = len(n); t.addfile(i, io.BytesIO(n.encode()))
    # A link out of the folder, followed by a file written through it.
    l = tarfile.TarInfo("way-out"); l.type = tarfile.SYMTYPE; l.linkname = "../.."; t.addfile(l)
    i = tarfile.TarInfo("way-out/through.txt"); i.size = 1; t.addfile(i, io.BytesIO(b"x"))
    h = tarfile.TarInfo("steal.txt"); h.type = tarfile.LNKTYPE; h.linkname = "../../secret.txt"; t.addfile(h)
data = bytearray(open(f"{out}/plain.zip", "rb").read())
data[len(data) // 2] ^= 0xFF
open(f"{out}/corrupt.zip", "wb").write(data)
open(f"{out}/not-an-archive.zip", "wb").write(b"just some text " * 100)
open(f"{out}/empty.zip", "wb").close()
with zipfile.ZipFile(f"{out}/loose.zip", "w") as z: z.writestr("one.txt", "1"); z.writestr("two.txt", "2")
with zipfile.ZipFile(f"{out}/nothing.zip", "w"): pass
