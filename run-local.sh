#!/usr/bin/env bash
set -euo pipefail

project_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
local_ai="$project_dir/.local-ai"
hud="$local_ai/build/bin/JarvisHUD/debug/JarvisHUD"
if [[ -x "$project_dir/JarvisHUD" && ! -f "$project_dir/JarvisHUD.csproj" ]]; then
    hud="$project_dir/JarvisHUD"
fi
signal_running_hud() {
    local signal="$1" mask="$2" pid executable caught attempt
    while read -r pid; do
        executable=$(readlink "/proc/$pid/exe" 2>/dev/null || true)
        if [[ "${executable% (deleted)}" == "$hud" ]]; then
            for (( attempt=0; attempt<20; attempt++ )); do
                caught=$(awk '/^SigCgt:/ {print $2}' "/proc/$pid/status" 2>/dev/null || true)
                if [[ "$caught" =~ ^[0-9a-fA-F]+$ ]] && (( (16#$caught & mask) != 0 )); then
                    if kill -s "$signal" "$pid" 2>/dev/null; then
                        return 0
                    fi
                    break
                fi
                sleep 0.1
            done
        fi
    done < <(pgrep -u "$UID" -x JarvisHUD || true)
    return 1
}

runtime="$local_ai/runtime/usr"
ollama=ollama

if [[ -x "$runtime/bin/ollama" ]]; then
    ollama="$runtime/bin/ollama"
fi
if [[ -x "$runtime/bin/whisper-cli" ]]; then
    export JARVISHUD_WHISPER_EXECUTABLE="${JARVISHUD_WHISPER_EXECUTABLE:-$runtime/bin/whisper-cli}"
    export LD_LIBRARY_PATH="$runtime/lib${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
fi
if [[ -x "$local_ai/venv/bin/python" ]]; then
    export JARVISHUD_SILERO_PYTHON="${JARVISHUD_SILERO_PYTHON:-$local_ai/venv/bin/python}"
fi

ollama_url=http://127.0.0.1:11434
ollama_ready() {
    curl -fsS --noproxy '*' --max-time 1 "$ollama_url/api/version" >/dev/null 2>&1
}

if ollama_ready; then
    :
elif ! command -v "$ollama" >/dev/null; then
    if [[ "${1:-}" == "--pull-model" || "${1:-}" == "--ensure-ollama" ]]; then
        printf '%s\n' 'Установите Ollama для работы с локальной моделью.' >&2
        exit 1
    fi
else
    mkdir -p "$local_ai/ollama-models"
    ollama_unit=jarvishud-ollama.service
    if systemctl --user is-active --quiet "$ollama_unit" 2>/dev/null ||
        systemd-run --user --quiet --collect --unit="$ollama_unit" \
          --property=Restart=on-failure --property=RestartSec=1s \
          --working-directory="$project_dir" \
          --setenv="OLLAMA_MODELS=$local_ai/ollama-models" --setenv="OLLAMA_HOST=$ollama_url" \
          --setenv=OLLAMA_NO_CLOUD=1 --setenv="LD_LIBRARY_PATH=${LD_LIBRARY_PATH:-}" \
          --property="StandardOutput=append:$local_ai/ollama.log" --property=StandardError=inherit \
          "$ollama" serve 2>/dev/null ||
        systemctl --user is-active --quiet "$ollama_unit" 2>/dev/null; then
        ollama_pid=
    else
        if [[ "${1:-}" == "--ensure-ollama" ]]; then
            printf '%s\n' 'Не удалось запустить Ollama как пользовательскую службу.' >&2
            exit 1
        fi
        OLLAMA_MODELS="$local_ai/ollama-models" \
            OLLAMA_HOST="$ollama_url" OLLAMA_NO_CLOUD=1 "$ollama" serve >"$local_ai/ollama.log" 2>&1 &
        ollama_pid=$!
        trap 'kill "$ollama_pid" 2>/dev/null || true; wait "$ollama_pid" 2>/dev/null || true' EXIT
    fi
    for (( attempt=0; attempt<50; attempt++ )); do
        if ollama_ready; then
            break
        fi
        if [[ -n "$ollama_pid" ]] && ! kill -0 "$ollama_pid" 2>/dev/null; then
            break
        fi
        sleep 0.2
    done
    if ! ollama_ready; then
        printf 'Не удалось запустить Ollama. Подробности: %s\n' "$local_ai/ollama.log" >&2
        if [[ "${1:-}" == "--pull-model" || "${1:-}" == "--ensure-ollama" ]]; then
            exit 1
        fi
        printf 'Запускаю HUD. Локальные команды доступны.\n' >&2
    fi
fi

# Start or recover Ollama before handing off to an already open panel.
if [[ "${1:-}" == "--ensure-ollama" ]]; then
    exit 0
fi

case "${1:-}" in
    --record)
        if signal_running_hud USR1 512; then exit 0; fi
        shift
        set -- --record-on-start "$@"
        ;;
    --toggle|"")
        if signal_running_hud USR2 2048; then exit 0; fi
        if [[ "${1:-}" == "--toggle" ]]; then shift; fi
        ;;
esac
if [[ "${1:-}" == "--pull-model" ]]; then
    if ! command -v "$ollama" >/dev/null; then
        printf '%s\n' 'Для загрузки локальной модели нужен клиент Ollama.' >&2
        exit 1
    fi
    OLLAMA_HOST="$ollama_url" "$ollama" pull "${JARVISHUD_OLLAMA_MODEL:-qwen3:4b-instruct}"
elif [[ "$hud" == "$project_dir/JarvisHUD" ]]; then
    "$hud" "$@"
else
    dotnet run --project "$project_dir/JarvisHUD.csproj" --artifacts-path "$local_ai/build" -- "$@"
fi
