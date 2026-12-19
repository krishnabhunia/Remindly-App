#!/usr/bin/env python3
"""Build the English word list of the Windows app's spelling check.

Source: SCOWL (Spell Checker Oriented Word Lists) by Kevin Atkinson, sizes 10 to 60, in the English, American,
British (-ise and -ize) spellings, with their capitalised words, proper names and contractions, plus
tools/wordlist-extra.txt. On Debian or Ubuntu: `apt-get install scowl`, then

    python3 tools/build_wordlist.py

writes windows/src/Remindly.Core/Data/words-en.txt.gz. The file is text: a line "=NN" starts the words of SCOWL
size NN (10 = the most common words), and every word is lower case. A word keeps the smallest size it appears in.
The licence of the lists is in windows/src/Remindly.Core/Data/SCOWL-COPYRIGHT.txt.
"""
import gzip
import io
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SCOWL = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else "/usr/share/dict/scowl")
OUT = ROOT / "windows/src/Remindly.Core/Data/words-en.txt.gz"
SIZES = (10, 20, 35, 40, 50, 55, 60)
GROUPS = ("english", "american", "british", "british_z")
KINDS = ("words", "upper", "proper-names", "contractions")
EXTRA_SIZE = 50


def usable(word: str) -> bool:
    return len(word) >= 2 and all(c.isalpha() or c == "'" for c in word) and word[0].isalpha() and word[-1].isalpha()


def main() -> int:
    if not SCOWL.is_dir():
        print(f"SCOWL lists not found in {SCOWL} (apt-get install scowl)", file=sys.stderr)
        return 1
    size_of: dict[str, int] = {}

    def add(word: str, size: int) -> None:
        word = word.strip().lower()
        if word.endswith("'s"):
            return  # the check drops 's itself
        if usable(word) and size < size_of.get(word, 99):
            size_of[word] = size

    for size in SIZES:
        for group in GROUPS:
            for kind in KINDS:
                path = SCOWL / f"{group}-{kind}.{size}"
                if path.is_file():
                    for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
                        add(line, size)
    for line in (ROOT / "tools/wordlist-extra.txt").read_text(encoding="utf-8").splitlines():
        if line.strip() and not line.startswith("#"):
            add(line, EXTRA_SIZE)

    text = io.StringIO()
    for size in SIZES:
        text.write(f"={size}\n")
        for word in sorted(w for w, s in size_of.items() if s == size):
            text.write(word + "\n")
    OUT.parent.mkdir(parents=True, exist_ok=True)
    with open(OUT, "wb") as raw, gzip.GzipFile(filename="", mode="wb", fileobj=raw, mtime=0, compresslevel=9) as gz:
        gz.write(text.getvalue().encode("utf-8"))
    print(f"{len(size_of)} words -> {OUT} ({OUT.stat().st_size} bytes)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
