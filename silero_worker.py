import os
from pathlib import Path
import sys

import torch


SAMPLE_RATE = 24000


def main():
    output = Path(sys.argv[1])
    speaker = os.environ.get("JARVISHUD_SILERO_SPEAKER", "aidar")
    configured_model = os.environ.get("JARVISHUD_SILERO_MODEL")
    hub_dir = Path(torch.hub.get_dir())
    model_path = Path(configured_model) if configured_model else (
        hub_dir / "snakers4_silero-models_master/src/silero/model/v4_ru.pt"
    )
    torch.set_num_threads(min(3, os.cpu_count() or 1))
    model = torch.package.PackageImporter(str(model_path)).load_pickle("tts_models", "model")
    if speaker not in model.speakers:
        raise ValueError(f"Голос {speaker} отсутствует в {model_path.name}.")
    model.to(torch.device("cpu"))

    def synthesize(text):
        return model.apply_tts(text=text, speaker=speaker, sample_rate=SAMPLE_RATE,
                               put_accent=True, put_yo=True)

    with torch.inference_mode():
        synthesize("Готов помочь.")
        print("READY", flush=True)
        for line in sys.stdin:
            phrase = line.strip()
            try:
                audio = synthesize(phrase)
                pcm = audio.clamp(-1, 1).mul(32767).round().to(torch.int16)
                output.write_bytes(pcm.numpy().astype("<i2", copy=False).tobytes())
                print("DONE", flush=True)
            except Exception as error:
                print(f"Ошибка Silero: {error}", file=sys.stderr, flush=True)
                print("ERROR", flush=True)


if __name__ == "__main__":
    main()
