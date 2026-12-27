"""Extract Chrono Ark game tables from gdata.json into AP world data files.

Usage:
    python -I tools/extract_gdata.py "<GameDir>\\ChronoArk_Data\\StreamingAssets\\gdata.json" [-o apworld/worlds/chrono_ark/data]

gdata.json is a GDE (GameDataEditor) dump. Top-level shape (verified 2026-12-25):
  - keys starting with "_gdeSchema_"  -> field-name/type template for one table
    (e.g. "_gdeSchema_Character": {"name": "", "Skills": [], "_gdeType_name": "String", ...})
  - every other key -> one record (a dict of fieldName -> value), keyed by record id
    (e.g. "S_Azar_0", "HolySwordKarsaga", "Hein", "Stage2_1").

Records are classified against the schema templates by field-name overlap and
grouped into output files per TABLE_GROUPS below.

Run with `python -I` (isolated mode) per the untrusted-data policy.
"""

import argparse
import json
import os
import sys
from collections import Counter

# Output file -> schema suffixes whose records belong there.
TABLE_GROUPS = {
    "items.json": ["Character", "Character_Skin", "Item_Passive", "Item_Equip",
                   "Item_Active", "Item_Consume", "Item_Scroll", "Item_Potions",
                   "Item_Misc", "Item_Friendship"],
    "locations.json": ["Enemy", "EnemyQueue", "EnemyCategory", "Stage", "StageList",
                       "Reward", "RandomDrop", "RandomEvent"],
    "skills.json": ["Skill", "SkillEffect", "SkillExtended", "SkillUpgrade",
                    "SkillCategory", "SkillUser", "Buff", "BuffTag", "VFXSkill"],
}


def classify(records, schemas):
    """Assign each record to its best-matching schema by field-name overlap."""
    schema_fields = {}
    for sname, sv in schemas.items():
        if isinstance(sv, dict):
            schema_fields[sname] = {x for x in sv if not x.startswith("_gde")}

    families = {}   # record id -> schema name (or None)
    for rid, rec in records.items():
        if not isinstance(rec, dict):
            continue
        fkeys = set(rec)
        best, best_overlap = None, 0
        for sname, sk in schema_fields.items():
            overlap = len(fkeys & sk)
            if overlap > best_overlap:
                best, best_overlap = sname, overlap
        # require at least half the schema's fields to be present-ish
        if best is not None and best_overlap >= max(3, len(schema_fields[best]) // 4):
            families[rid] = best
        else:
            families[rid] = None
    return families


def group_label(schema_name):
    """AP item group for a schema-derived table name."""
    if schema_name is None:
        return "unclassified"
    table = schema_name[len("_gdeSchema_"):]
    if table in ("Character", "Character_Skin"):
        return "investigator"
    return table


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("gdata", help="path to gdata.json")
    ap.add_argument("-o", "--out", default=None,
                    help="output data dir (default: apworld/worlds/chrono_ark/data)")
    args = ap.parse_args()

    if not os.path.isfile(args.gdata):
        print(f"error: no such file: {args.gdata}", file=sys.stderr)
        return 2

    repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out_dir = args.out or os.path.join(repo_root, "apworld", "worlds", "chrono_ark", "data")
    os.makedirs(out_dir, exist_ok=True)

    print(f"reading {args.gdata} ...")
    with open(args.gdata, encoding="utf-8-sig") as f:
        data = json.load(f)

    schemas = {k: v for k, v in data.items() if k.startswith("_gdeSchema_")}
    records = {k: v for k, v in data.items() if not k.startswith("_gdeSchema_")}
    print(f"{len(records)} records, {len(schemas)} schema templates")

    families = classify(records, schemas)

    # schema suffix -> set of wanted output files
    wanted_by_schema = {}
    for out_file, wanted in TABLE_GROUPS.items():
        for table in wanted:
            wanted_by_schema["_gdeSchema_" + table] = out_file

    out_rows = {name: [] for name in TABLE_GROUPS}
    for rid, fam in families.items():
        if fam is None:
            continue
        out_file = wanted_by_schema.get(fam)
        if out_file is None:
            continue
        rec = dict(records[rid])
        rec["_id"] = rid
        rec["_table"] = fam[len("_gdeSchema_"):]
        rec["group"] = group_label(fam)
        out_rows[out_file].append(rec)

    for out_file, rows in out_rows.items():
        rows.sort(key=lambda r: r["_id"])
        path = os.path.join(out_dir, out_file)
        with open(path, "w", encoding="utf-8") as f:
            json.dump(rows, f, ensure_ascii=False, indent=1)
        by_table = Counter(r["_table"] for r in rows)
        print(f"  {out_file}: {len(rows)} rows  {dict(by_table)}")

    unclassified = [rid for rid, fam in families.items() if fam is None]
    if unclassified:
        print(f"\nunclassified records ({len(unclassified)}): {sorted(unclassified)[:20]}")

    print(f"\nwrote {sum(len(v) for v in out_rows.values())} rows to {out_dir}")
    return 0


if __name__ == "__main__":
    sys.exit(main())