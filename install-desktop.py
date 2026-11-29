#!/usr/bin/env python3
import os
from pathlib import Path
from tempfile import NamedTemporaryFile


def desktop_value(value):
    return value.replace("\\", "\\\\").replace("\n", "\\n").replace("\r", "\\r").replace("\t", "\\t")


def exec_argument(value):
    escaped = "".join("\\" + char if char in '\\"$`' else char for char in value)
    return desktop_value('"' + escaped.replace("%", "%%") + '"')


def main():
    project = Path(__file__).resolve().parent
    data_home = Path(os.environ.get("XDG_DATA_HOME", ""))
    if not data_home.is_absolute():
        data_home = Path.home() / ".local" / "share"
    applications = data_home / "applications"
    applications.mkdir(parents=True, exist_ok=True)
    destination = applications / "jarvis.desktop"
    content = (
        "[Desktop Entry]\n"
        "Version=1.0\n"
        "Type=Application\n"
        "Name=JarvisHUD\n"
        "Comment=Голосовой ассистент для Linux\n"
        f"Exec=bash {exec_argument(str(project / 'run-local.sh'))}\n"
        f"Path={desktop_value(str(project))}\n"
        f"Icon={desktop_value(str(project / 'jarvis-icon.png'))}\n"
        "Terminal=false\n"
        "Categories=Utility;\n"
        "StartupWMClass=JarvisHUD\n"
    )
    with NamedTemporaryFile(dir=applications, encoding="utf-8", mode="w", delete=False) as output:
        temporary = Path(output.name)
        output.write(content)
    try:
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)
    print(destination)


if __name__ == "__main__":
    main()
