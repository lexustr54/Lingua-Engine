"""Lingua's small, offline CTranslate2 translation worker.
Only local model files, stdin and stdout are used. No web server or network client.
Protocol: one JSON object per line. The host owns process lifetime.
"""
import json
import os
import re
from collections import Counter
import sys
from pathlib import Path

def emit(value):
    print(json.dumps(value, ensure_ascii=True, separators=(",", ":")), flush=True)

# Small deterministic glossary for isolated UI verbs. Sentence context still goes
# through the learned model; this only covers exact single-word commands.
GLOSSARY = {
    "find": "Bul", "open": "Aç", "close": "Kapat", "save": "Kaydet",
    "load": "Yükle", "exit": "Çık", "start": "Başlat",
    "continue": "Devam et", "cancel": "İptal et", "retry": "Tekrar dene",
    "delete": "Sil", "confirm": "Onayla", "back": "Geri",
}

def acceptable(source, target):
    if not target or len(target) > max(90, len(source) * 5 + 30):
        return False
    words = re.findall(r"\w+", target.casefold())
    source_words = re.findall(r"\w+", source.casefold())
    if len(words) >= 6 and max(Counter(words).values()) >= 4:
        # Detect model loops but allow legitimate repeated words in the input.
        for word, count in Counter(words).items():
            if count >= 4 and count > max(3, Counter(source_words).get(word, 0) + 2) and count / len(words) >= 0.4:
                return False
    return True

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
                beam_size=3, max_input_length=512,
                max_decoding_length=min(512, max(24, max(len(t) for t in tokens) * 4 + 12)),
                repetition_penalty=1.15, no_repeat_ngram_size=3, replace_unknowns=True,
                batch_type="tokens", max_batch_size=1024)
            translated = []
            for source, row in zip(items, result):
                out = row.hypotheses[0]
                if prefix and out and out[0] == prefix:
                    out = out[1:]
                candidate = sp.decode(out).strip()
                known = GLOSSARY.get(source.casefold())
                if known:
                    candidate = known if source[:1].isupper() else known.lower()
                if not acceptable(source, candidate):
                    # Failing this call leaves the affected row blank in batch mode,
                    # rather than silently keeping a broken or hallucinated result.
                    raise ValueError("Translation quality check failed (excessive repetition or length).")
                translated.append(candidate)
            emit({"id": request_id, "translations": translated})
        except Exception as exc:
            emit({"id": data.get("id") if isinstance(locals().get("data"),dict) else None, "error": str(exc)})
    return 0

if __name__ == "__main__":
    sys.exit(main())
