"""Lingua's small, offline CTranslate2 translation worker.
Only local model files, stdin and stdout are used. No web server or network client.
Protocol: one JSON object per line. The host owns process lifetime.
"""
import json
import os
import sys
from pathlib import Path

def emit(value):
    print(json.dumps(value, ensure_ascii=True, separators=(",", ":")), flush=True)

def main():
    try:
        import ctranslate2
        import sentencepiece
        root = Path(sys.argv[1]).resolve()
        metadata = json.loads((root / "metadata.json").read_text(encoding="utf-8-sig"))
        if metadata.get("from_code") != "en" or metadata.get("to_code") != "tr":
            raise ValueError("Expected an English-to-Turkish model.")
        sp = sentencepiece.SentencePieceProcessor(model_file=str(root / "sentencepiece.model"))
        threads = max(1, min(6, (os.cpu_count() or 4) // 2))
        translator = ctranslate2.Translator(str(root / "model"), device="cpu", compute_type="auto", intra_threads=threads, inter_threads=1)
        prefix = metadata.get("target_prefix", "")
        emit({"ready": True, "threads": threads})
    except Exception as exc:
        emit({"ready": False, "error": str(exc)})
        return 1

    for line in sys.stdin:
        try:
            data = json.loads(line)
            request_id = data.get("id")
            items = data.get("texts")
            if not isinstance(items, list) or not 1 <= len(items) <= 64 or not all(isinstance(x, str) and 0 < len(x) <= 20000 for x in items):
                raise ValueError("Invalid batch.")
            tokens = [sp.encode(text, out_type=str) for text in items]
            # Avoid silent token truncation. The host treats each failed batch as a draft failure.
            if any(len(row) > 512 for row in tokens):
                raise ValueError("A text exceeds the 512-token limit. Split it into shorter segments.")
            result = translator.translate_batch(tokens, target_prefix=[[prefix]] * len(tokens) if prefix else None,
                beam_size=3, max_input_length=512, max_decoding_length=512, replace_unknowns=True,
                batch_type="tokens", max_batch_size=1024)
            translated = []
            for row in result:
                out = row.hypotheses[0]
                if prefix and out and out[0] == prefix:
                    out = out[1:]
                translated.append(sp.decode(out).strip())
            emit({"id": request_id, "translations": translated})
        except Exception as exc:
            emit({"id": data.get("id") if isinstance(locals().get("data"),dict) else None, "error": str(exc)})
    return 0

if __name__ == "__main__":
    sys.exit(main())
