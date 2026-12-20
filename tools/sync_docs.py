"""Bundle the existing guides with the Unity package. Keep index.md hand-written."""
import argparse
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
PACKAGE = "Unity/co.moholo.universalgaussiansplatting/"
DEST = ROOT / PACKAGE / "Documentation~"
REPO = "https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/"
DOCS = ROOT / "docs"


def package_link(match):
    path = match[1]
    if path.startswith("../" + PACKAGE):
        path = "../" + path[len("../" + PACKAGE):]
        path = path.removeprefix("../Documentation~/")
    elif path.startswith("../") and path != "../LICENSE":
        path = REPO + path[3:]
    elif path.startswith("devices/") and not bundled(path):
        path = REPO + "docs/" + path
        if match[0].startswith("!"):
            path = path.replace("github.com/", "raw.githubusercontent.com/").replace("/blob/", "/")
    return match[0].replace(match[1], path)


def bundled(path):
    return path.startswith("devices/transparent-") or path.endswith(".csv")


def files():
    for src in sorted(DOCS.glob("*.md")):
        text = re.sub(r"!?\[[^\]\n]*\]\(([^)\s]+)\)", package_link, src.read_text(encoding="utf-8"))
        yield src.name, text.encode("utf-8")
    for src in sorted(DOCS.glob("images/*.png")) + sorted(DOCS.glob("devices/*")):
        path = src.relative_to(DOCS).as_posix()
        if path.startswith("images/") or bundled(path):
            yield path, src.read_bytes()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true")
    check = parser.parse_args().check
    expected = {"index.md"}
    for name, data in files():
        expected.add(name)
        target = DEST / name
        if check:
            if not target.is_file() or target.read_bytes() != data:
                raise SystemExit(f"Run python3 tools/sync_docs.py to update {name}")
        else:
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
    for target in DEST.rglob("*"):
        if target.is_file() and target.relative_to(DEST).as_posix() not in expected:
            raise SystemExit(f"Check for obsolete package documentation in {target}")
