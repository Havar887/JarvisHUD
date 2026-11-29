#!/usr/bin/env python3
import os
from hashlib import sha256
from pathlib import Path
from tempfile import NamedTemporaryFile


def desktop_value(value):
    return value.replace("\\", "\\\\").replace("\n", "\\n").replace("\r", "\\r").replace("\t", "\\t")


def exec_argument(value):
    escaped = "".join("\\" + char if char in '\\"$`' else char for char in value)
    return desktop_value('"' + escaped.replace("%", "%%") + '"')


def write_atomically(destination, content):
    with NamedTemporaryFile(dir=destination.parent, mode="wb", delete=False) as output:
        temporary = Path(output.name)
    try:
        temporary.write_bytes(content)
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)


def main():
    project = Path(__file__).resolve().parent
    data_home = Path(os.environ.get("XDG_DATA_HOME", ""))
    if not data_home.is_absolute():
        data_home = Path.home() / ".local" / "share"
    applications = data_home / "applications"
    applications.mkdir(parents=True, exist_ok=True)

    icon = (project / "jarvis-icon.png").read_bytes()
    icon_directory = data_home / "jarvishud" / "icons"
    icon_directory.mkdir(parents=True, exist_ok=True)
    # GNOME caches file icons by path. A changed image needs a new path.
    icon_path = icon_directory / f"jarvishud-{sha256(icon).hexdigest()[:16]}.png"
    write_atomically(icon_path, icon)

    destination = applications / "jarvis.desktop"
    content = (
        "[Desktop Entry]\n"
        "Version=1.0\n"
        "Type=Application\n"
        "Name=JarvisHUD\n"
        "Comment=Голосовой ассистент для Linux\n"
        f"Exec=bash {exec_argument(str(project / 'run-local.sh'))}\n"
        f"Path={desktop_value(str(project))}\n"
        f"Icon={desktop_value(str(icon_path))}\n"
        "Terminal=false\n"
        "Categories=Utility;\n"
        "StartupWMClass=JarvisHUD\n"
    )
    write_atomically(destination, content.encode("utf-8"))
    print(destination)


if __name__ == "__main__":
    main()
