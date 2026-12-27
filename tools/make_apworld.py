"""Package apworld/worlds/chrono_ark into chrono_ark.apworld (single top-level folder).

Usage: python -I tools/make_apworld.py [output_path]
Excludes __pycache__/ and *.pyc. Verifies the archive afterwards.

Per docs/apworld specification.md: the SOURCE folder archipelago.json must not
define version/compatible_version, but the ZIP manifest must. AP's own packager
injects them automatically (worlds/Files.py APWorldContainer.get_manifest:
compatible_version = container_version = 7); we mirror that here.
"""
import json
import sys
import zipfile
from pathlib import Path

CONTAINER_VERSION = 7  # worlds/Files.py: container_version

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "apworld" / "worlds" / "chrono_ark"
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "chrono_ark.apworld"


def main() -> int:
    if not SRC.is_dir():
        print(f"ERROR: world source not found: {SRC}")
        return 1
    if OUT.exists():
        OUT.unlink()
    count = 0
    with zipfile.ZipFile(OUT, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for path in sorted(SRC.rglob("*")):
            if not path.is_file():
                continue
            rel = path.relative_to(SRC)
            if "__pycache__" in rel.parts or path.suffix == ".pyc":
                continue
            arcname = "chrono_ark/" + str(rel).replace("\\", "/")
            if rel == Path("archipelago.json"):
                # inject container fields into the ZIP copy only, like the
                # official "Build APWorlds" component does
                manifest = json.loads(path.read_text(encoding="utf-8"))
                manifest.setdefault("version", CONTAINER_VERSION)
                manifest.setdefault("compatible_version", CONTAINER_VERSION)
                zf.writestr(arcname, json.dumps(manifest, indent=4, ensure_ascii=False))
            else:
                zf.write(path, arcname)
            count += 1
    print(f"Wrote {OUT} ({count} files, {OUT.stat().st_size} bytes)")

    # verify
    problems = []
    with zipfile.ZipFile(OUT) as zf:
        names = zf.namelist()
        bad = zf.testzip()
        if bad is not None:
            problems.append(f"corrupt entry: {bad}")
        for n in names:
            if not n.startswith("chrono_ark/") or n.count("/") < 1:
                problems.append(f"bad top-level entry: {n}")
            if "__pycache__" in n or n.endswith(".pyc"):
                problems.append(f"excluded file leaked in: {n}")
        required = [
            "chrono_ark/__init__.py",
            "chrono_ark/archipelago.json",
            "chrono_ark/options.py",
            "chrono_ark/items.py",
            "chrono_ark/locations.py",
            "chrono_ark/item_tags.py",
            "chrono_ark/data/items.json",
            "chrono_ark/data/locations.json",
            "chrono_ark/data/skills.json",
        ]
        for r in required:
            if r not in names:
                problems.append(f"missing: {r}")
        print("Archive contents:")
        for n in sorted(names):
            print(f"  {n}")
        manifest = json.loads(zf.read("chrono_ark/archipelago.json"))
        print(f"Manifest game: {manifest['game']!r}")
        for key in ("version", "compatible_version"):
            if manifest.get(key) != CONTAINER_VERSION:
                problems.append(f"zip manifest missing {key}={CONTAINER_VERSION}")
        # source-folder manifest must NOT define them (test_world_manifest.py)
        src_manifest = json.loads((SRC / "archipelago.json").read_text(encoding="utf-8"))
        for key in ("version", "compatible_version"):
            if key in src_manifest:
                problems.append(f"source archipelago.json must not define {key}")
        init_src = zf.read("chrono_ark/__init__.py").decode("utf-8")
        if 'game: ClassVar[str] = "Chrono Ark"' not in init_src:
            problems.append("__init__.py game string not found in archive copy")
    if problems:
        print("PROBLEMS:")
        for p in problems:
            print(f"  - {p}")
        return 1
    print("OK: archive verified clean")
    return 0


if __name__ == "__main__":
    sys.exit(main())