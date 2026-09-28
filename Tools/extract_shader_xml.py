# Builds HSMaterialEditor's shader property XML (Material Editor's default.xml format) by reading
# the Properties block out of HS1's compiled shaders. Unity 5.3 keeps that block as plain text in
# the Shader asset's m_Script, and can't enumerate shader properties at runtime, which is why the
# original Material Editor ships a hand-made XML per game.
import UnityPy, os, re, sys, time, csv
from xml.sax.saxutils import quoteattr

# Usage: python extract_shader_xml.py "<Honey Select folder>" [--exclude <path fragment> ...]
# --exclude leaves bundles whose path contains the fragment out of the Source candidates (e.g. a
# personal mod folder other installs won't have).
GAME = sys.argv[1] if len(sys.argv) > 1 else "."
EXCLUDE = [sys.argv[i + 1].lower() for i in range(2, len(sys.argv) - 1) if sys.argv[i] == "--exclude"]
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Resources", "hs1_shaders.xml")

# Optional: a TSV with a "Shader" column listing shaders known to be in use, only for reporting
# which of them weren't found.
targets = set()
TARGETS_TSV = os.path.join(GAME, "shader_usage.tsv")
if os.path.exists(TARGETS_TSV):
    with open(TARGETS_TSV, encoding="utf-8") as f:
        for row in csv.DictReader(f, delimiter="\t"):
            targets.add(row["Shader"])

prop_re = re.compile(r'^\s*(?:\[[^\]]*\]\s*)*(_\w+)\s*\(\s*"[^"]*"\s*,\s*(\w+)\s*(?:\(([^)]*)\))?\s*\)', re.M)
found = {}
sources = {}  # shader name -> list of (kind, path relative to the game folder, size)

def kind_of(path):
    with open(path, "rb") as fh:
        head = fh.read(8)
    return "bundle" if head.startswith((b"UnityFS", b"UnityRaw", b"UnityWeb")) else "assets"

def parse(script):
    m = re.search(r'Shader\s+"([^"]+)"', script)
    if not m: return None, None
    name = m.group(1)
    pm = re.search(r'Properties\s*\{(.*?)\n\}', script, re.S)
    props = []
    if pm:
        for p in prop_re.finditer(pm.group(1)):
            pname, ptype, prange = p.group(1)[1:], p.group(2), p.group(3)
            if ptype == "Color": props.append((pname, "Color", None))
            elif ptype in ("2D", "3D", "Cube", "Any"): props.append((pname, "Texture", None))
            elif ptype == "Range": props.append((pname, "Float", prange.replace(" ", "")))
            elif ptype in ("Float", "Int"): props.append((pname, "Float", None))
    return name, props

def scan(path):
    try:
        env = UnityPy.load(path)
    except Exception:
        return
    for obj in env.objects:
        if obj.type.name != "Shader": continue
        try:
            s = obj.read_typetree().get("m_Script")
            txt = s if isinstance(s, str) else bytes(s).decode("utf-8", "replace")
            name, props = parse(txt)
            if name and name not in found:
                found[name] = props
            if name:
                sources.setdefault(name, []).append((kind_of(path), os.path.relpath(path, GAME).replace(os.sep, "/"), os.path.getsize(path)))
        except Exception:
            pass

files = [os.path.join(GAME, "StudioNEO_64_Data", f) for f in os.listdir(os.path.join(GAME, "StudioNEO_64_Data")) if f.endswith(".assets")]
# Unity built-ins (Legacy Shaders/*, Sprites/Default...) and mod shaders shipped outside abdata.
for extra in ("StudioNEO_64_Data/Resources", "HoneySelect_64_Data", "Plugins", "UserData"):
    for dp, dn, fn in os.walk(os.path.join(GAME, extra)):
        for f in fn:
            if f.endswith((".dll", ".txt", ".xml", ".csv", ".png", ".jpg", ".log", ".manifest", ".py", ".ini", ".json", ".cfg", ".tsv")): continue
            full = os.path.join(dp, f)
            if os.path.getsize(full) < 200 * 1024 * 1024: files.append(full)
for dp, dn, fn in os.walk(os.path.join(GAME, "abdata")):
    for f in fn:
        if not f.endswith((".manifest", ".txt", ".xml", ".csv")): files.append(os.path.join(dp, f))
t0 = time.time()
for i, f in enumerate(files):
    scan(f)
    if i % 500 == 0:
        print(f"{i}/{len(files)} files, {len(found)} shaders, {len(targets - set(found))} targets missing, {time.time()-t0:.0f}s", flush=True)

with open(OUT, "w", encoding="utf-8") as o:
    o.write("<MaterialEditor>\n")
    for name in sorted(found):
        # Where HSMaterialEditor can load the shader from when nothing in the scene uses it yet: up to
        # 5 candidate bundles (so it still loads on installs lacking some of them), shallow
        # (vanilla-looking) paths first, then smallest. "assets" = only in a plain .assets file,
        # usable only while the game already has it in memory.
        cands = [s for s in sources.get(name, []) if not any(e in s[1].lower() for e in EXCLUDE)]
        bundles = sorted([s for s in cands if s[0] == "bundle"], key=lambda t: (t[1].count("/"), t[2]))
        seen, picks = set(), []
        for b in bundles:
            if b[1] not in seen:
                seen.add(b[1]); picks.append(b[1])
            if len(picks) == 5: break
        if picks:
            attrs = f' Source={quoteattr(";".join(picks))} SourceKind="bundle"'
        elif cands:
            attrs = ' SourceKind="assets"'
        else:
            attrs = ""
        o.write(f"  <Shader Name={quoteattr(name)}{attrs}>\n")
        for pname, ptype, prange in found[name]:
            r = f' Range="{prange}"' if prange else ""
            o.write(f'    <Property Name="{pname}" Type="{ptype}"{r} />\n')
        o.write("  </Shader>\n")
    o.write("</MaterialEditor>\n")
print("DONE", len(found), "shaders written; missing targets:", sorted(targets - set(found)))
