"""Rewrites docs/translation-template.json from the Portuguese reference. Run from the android folder after adding text."""
import json
from pathlib import Path

reference = json.loads(Path("app/src/main/assets/lang/pt-PT.json").read_text(encoding="utf-8"))
template = {"_name": "", **{key: "" for key in reference if key != "_name"}}
Path("docs/translation-template.json").write_text(json.dumps(template, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
print(len(template) - 1, "texts")
