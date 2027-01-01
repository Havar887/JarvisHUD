"""Run after python scripts/package.py win-x64. Requires Inno Setup 6.7+."""
import hashlib
import pathlib
import subprocess
import sys
import tempfile
import zipfile

scripts = pathlib.Path(__file__).resolve().parent
out = scripts.parent / "website" / "downloads"
source = out / "JarvisHUD-win-x64.zip"
exe = out / "JarvisHUD-Setup-x64.exe"
compiler = sys.argv[1] if len(sys.argv) > 1 else "ISCC.exe"
digest = hashlib.sha256(source.read_bytes()).hexdigest()
if digest != source.with_suffix(".zip.sha256").read_text().split()[0]:
    raise ValueError("Windows package checksum mismatch")
with tempfile.TemporaryDirectory(dir=out) as temp:
    with zipfile.ZipFile(source) as archive:
        archive.extractall(temp)
    payload = pathlib.Path(temp) / source.stem
    for filename in ("JarvisHUD.exe", "libvosk.dll", "Install-Voice.cmd", "LICENSE"):
        if not (payload / filename).is_file():
            raise ValueError(filename)
    subprocess.run([compiler, "/Qp", "/DPayload=" + str(payload),
                    str(scripts / "Windows-Setup.iss")], check=True)
digest = hashlib.sha256(exe.read_bytes()).hexdigest()
exe.with_suffix(".exe.sha256").write_bytes(f"{digest}  {exe.name}\n".encode())
print(exe.name, digest)
