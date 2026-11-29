#!/usr/bin/env bash
set -euo pipefail

panel_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
bundle=$(mktemp --suffix=.zip)
trap 'rm -f -- "$bundle"' EXIT
extension_id=$(python3 - "$panel_dir" "$bundle" <<'PY'
import json
from pathlib import Path
import sys
from zipfile import ZipFile

source = Path(sys.argv[1])
with ZipFile(sys.argv[2], "w") as archive:
    for name in ("metadata.json", "extension.js"):
        archive.write(source / name, arcname=name)
    archive.write(source.parent / "jarvis-icon.png", arcname="jarvis-icon.png")
print(json.loads((source / "metadata.json").read_text())["uuid"])
PY
)
gnome-extensions install --force "$bundle"
if gnome-extensions enable "$extension_id"; then
    gnome-extensions info "$extension_id"
else
    python3 - "$extension_id" <<'PY'
import ast
import subprocess
import sys

key = ["org.gnome.shell", "enabled-extensions"]
raw = subprocess.check_output(["gsettings", "get", *key], text=True).strip()
extensions = ast.literal_eval(raw.removeprefix("@as "))
if sys.argv[1] not in extensions:
    subprocess.run(["gsettings", "set", *key, repr([*extensions, sys.argv[1]])], check=True)
PY
    printf '%s\n' 'Расширение установлено и включено в настройках. Если GNOME ещё не видит кнопку, она появится после повторного входа в сеанс.'
fi
