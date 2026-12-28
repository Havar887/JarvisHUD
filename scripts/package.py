"""Create a portable package from a fresh publish, without an SDK on the target."""
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile, ZIP_DEFLATED
import argparse
import subprocess
import tarfile

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument("rid", choices=["win-x64", "linux-x64"])
rid = parser.parse_args().rid
windows = rid == "win-x64"
out = root / "website" / "downloads"
out.mkdir(parents=True, exist_ok=True)
name = "JarvisHUD-" + rid
package = out / (name + (".zip" if windows else ".tar.gz"))

with TemporaryDirectory(dir=out) as tmp:
    stage = Path(tmp) / name
    subprocess.run(["dotnet", "publish", "JarvisHUD.csproj", "-c", "Release", "-r", rid,
                    "--self-contained", "true", "-o", str(stage), "-p:BundleWhisper=false",
                    "-p:DebugType=None", "-p:CopyOutputSymbolsToPublishDirectory=false"], cwd=root, check=True)
    native = "libvosk.dll" if windows else "libvosk.so"
    binary = "JarvisHUD.exe" if windows else "JarvisHUD"
    for item in (native, binary):
        with (stage / item).open("rb") as handle:
            if not handle.read(4).startswith(b"MZ" if windows else b"\x7fELF"):
                raise ValueError(item)
    if (stage / ("libvosk.so" if windows else "libvosk.dll")).exists():
        raise ValueError("Foreign Vosk runtime")
    for path in stage.rglob("*"):
        if path.suffix == ".pdb":
            path.unlink()
        elif path.is_file() and path.name not in {
            "JarvisHUD.deps.json", "JarvisHUD.runtimeconfig.json", "JarvisHUD", "createdump",
            "LICENSE", "LICENSE.txt", "silero_worker.py", "JarvisHUD.exe", "createdump.exe"
        } and path.suffix not in {".so", ".dll"}:
            raise ValueError(f"Unexpected file {path.name}")
    docs = ["README.md", "CHANGELOG.md", "docs/INSTALL.md", "docs/BUILD.md", "WINDOWS.md"]
    extras = (["scripts/Install-Voice.cmd", "scripts/Install-Voice.ps1"]
              if windows else ["run-local.sh", "jarvis-icon.png", "install-desktop.py",
                               "gnome-panel/metadata.json", "gnome-panel/extension.js", "gnome-panel/install.sh"])
    for item in docs + extras:
        path = stage / (item if item.startswith(("gnome-panel/", "docs/")) else Path(item).name)
        path.parent.mkdir(parents=True, exist_ok=True)
        data = (root / item).read_bytes()
        if path.suffix in (".py", ".sh"):
            data = data.replace(b"\r\n", b"\n")
        path.write_bytes(data)
    (stage / "INSTALL.md").write_bytes((stage / "docs/INSTALL.md").read_bytes())
    target = Path(tmp) / package.name
    if windows:
        with ZipFile(target, "w", compression=ZIP_DEFLATED) as archive:
            for file in sorted(stage.rglob("*")):
                if file.is_file():
                    archive.write(file, file.relative_to(tmp))
    else:
        def permissions(entry):
            entry.uid = entry.gid = 0
            entry.uname = entry.gname = ""
            entry.mode = 0o755 if entry.isdir() or Path(entry.name).name in {
                "JarvisHUD", "createdump", "run-local.sh", "install.sh"} else 0o644
            return entry
        with tarfile.open(target, "w:gz", compresslevel=6) as archive:
            archive.add(stage, arcname=name, filter=permissions)
    target.replace(package)

digest = sha256(package.read_bytes()).hexdigest()
out.joinpath(package.name + ".sha256").write_bytes(f"{digest}  {package.name}\n".encode())
print(package.name, digest)
