# Builds windows/src/LxCore/Resources/UnicodeSymbols.txt from the Unicode Character Database
# (Ubuntu's unicode-data package): what Symbols.swift reads from Swift's Unicode.Scalar.Properties.
import sys
ucd, emoji_data, out = sys.argv[1:4]
names, cats = {}, {}
for line in open(ucd, encoding="utf-8"):
    f = line.split(";")
    if not f[0]: continue
    code = int(f[0], 16)
    cats[code] = f[2]
    if not f[1].startswith("<"):
        names[code] = f[1]
pres = set()
for line in open(emoji_data, encoding="utf-8"):
    line = line.split("#")[0].strip()
    if not line: continue
    rng, prop = [s.strip() for s in line.split(";")]
    if prop != "Emoji_Presentation": continue
    a, _, b = rng.partition("..")
    for c in range(int(a, 16), int(b or a, 16) + 1): pres.add(c)
blocks = [(0xA1,0xBF),(0xD7,0xD7),(0xF7,0xF7),(0x391,0x3C9),(0x2010,0x205E),(0x2070,0x209C),
          (0x20A0,0x20C0),(0x2100,0x218B),(0x2190,0x23FF),(0x2460,0x27FF),(0x2900,0x2BFF)]
skipped = {"Zs","Cf","Cc","Cn","Co","Cs"}
with open(out, "w", encoding="utf-8", newline="\n") as o:
    o.write("# Generated from the Unicode Character Database 15.1 by windows/tools/unicode_symbols.py.\n")
    o.write("# E: emoji presentation scalars in U+2300...U+1FAFF; S: symbols in Symbols.blocks.\n")
    for c in range(0x2300, 0x1FB00):
        if c in pres and c in names: o.write(f"E {c:X} {names[c]}\n")
    for a, b in blocks:
        for c in range(a, b + 1):
            if c in names and cats.get(c, "Cn") not in skipped: o.write(f"S {c:X} {names[c]}\n")
