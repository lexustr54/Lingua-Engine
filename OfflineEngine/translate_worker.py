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
    "relief": "Rahatlama", "yes": "Evet", "no": "Hayır", "today": "Bugün",
    "yesterday": "Dün", "tomorrow": "Yarın", "thanks": "Teşekkürler",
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
            if not isinstance(items, list) or not 1 <= len(items) <= 64 or not all(isinstance(x, str) for x in items):
                raise ValueError("Invalid batch.")
            # Each input has its own outcome. Invalid or oversized entries cannot
            # make a valid neighbouring entry fail or restart the local model.
            translations = [None] * len(items)
            errors = [None] * len(items)
            token_rows = {}
            long_rows = {}
            for i, text in enumerate(items):
                try:
                    if not 0 < len(text) <= 20000:
                        errors[i] = "Metin uzunluğu sınırı; daha kısa parçalara böl."
                        continue
                    row = sp.encode(text, out_type=str)
                    if not row:
                        errors[i] = "Boş metin."
                    elif len(row) > 512:
                        long_rows[i] = row
                    else:
                        token_rows[i] = row
                except Exception as exc:
                    errors[i] = str(exc)[:200]

            def decode(index, row):
                out = row.hypotheses[0]
                if prefix and out and out[0] == prefix:
                    out = out[1:]
                candidate = sp.decode(out).strip()
                source = items[index]
                # Keep punctuation surrounding a known isolated UI word.
                match = re.fullmatch(r"([^\w]*)([A-Za-z]+)([^\w]*)", source)
                if match and match[2].casefold() in GLOSSARY:
                    known = GLOSSARY[match[2].casefold()]
                    candidate = match[1] + (known if match[2][:1].isupper() else known.lower()) + match[3]
                return candidate
            def infer(indices, beam):
                batch = [token_rows[i] for i in indices]
                try:
                    result = translator.translate_batch(batch, target_prefix=[[prefix]] * len(batch) if prefix else None,
                        beam_size=beam, max_input_length=512,
                        max_decoding_length=min(512, max(24, max(len(t) for t in batch) * 3 + 16)),
                        repetition_penalty=1.15, no_repeat_ngram_size=3, replace_unknowns=True,
                        batch_type="tokens", max_batch_size=1024)
                    for index, row in zip(indices, result):
                        candidate = decode(index, row)
                        if acceptable(items[index], candidate):
                            translations[index] = candidate
                            errors[index] = None
                        else:
                            errors[index] = "Çeviri kalite sınırı (tekrar veya uzunluk)."
                except Exception as exc:
                    if len(indices) > 1:
                        pivot = len(indices)//2
                        infer(indices[:pivot], beam)
                        infer(indices[pivot:], beam)
                    else:
                        errors[indices[0]] = str(exc)[:200]
            # Similar-length rows reduce padding and long-running outliers.
            indices = sorted(token_rows, key=lambda index: len(token_rows[index]))
            for start in range(0, len(indices), 16):
                infer(indices[start:start+16], 3)
            retry = [index for index in indices if translations[index] is None]
            for start in range(0, len(retry), 8):
                infer(retry[start:start+8], 1)
            # Last safe attempt: split long/failed fragments at tokenized word
            # boundaries, never silently truncate a sentence.
            fallback = dict(long_rows)
            fallback.update({i: token_rows[i] for i in retry if translations[i] is None and len(token_rows[i]) >= 12})
            for index, row in fallback.items():
                try:
                    size = min(240, max(8, len(row)//2))
                    parts = []
                    start = 0
                    while start < len(row):
                        end = min(start+size, len(row))
                        if end < len(row):
                            while end > start+3 and not row[end].startswith("▁"):
                                end -= 1
                        parts.append(row[start:end])
                        start = end
                    if len(parts) > 64:
                        raise ValueError("Metin çok uzun, elle bölünmeli.")
                    answer = translator.translate_batch(parts, target_prefix=[[prefix]] * len(parts) if prefix else None,
                        beam_size=1, max_input_length=512, max_decoding_length=512,
                        repetition_penalty=1.15, no_repeat_ngram_size=3, replace_unknowns=True,
                        batch_type="tokens", max_batch_size=1024)
                    output = []
                    for fragment, result in zip(parts, answer):
                        hypo = result.hypotheses[0]
                        if prefix and hypo and hypo[0] == prefix:
                            hypo = hypo[1:]
                        text = sp.decode(hypo).strip()
                        if not acceptable(sp.decode(fragment), text):
                            raise ValueError("Bölünmüş çeviri kalite kontrolünden geçemedi.")
                        output.append(text)
                    candidate = " ".join(output)
                    if acceptable(items[index], candidate):
                        translations[index] = candidate
                        errors[index] = None
                    else:
                        errors[index] = "Bölünmüş çeviri kalite kontrolünden geçemedi."
                except Exception as exc:
                    errors[index] = str(exc)[:200]
            emit({"id": request_id, "translations": translations, "errors": errors})
        except Exception as exc:
            emit({"id": data.get("id") if isinstance(locals().get("data"),dict) else None, "error": str(exc)})
    return 0

if __name__ == "__main__":
    sys.exit(main())
