"""Generate the embedded ap_tables.json mapping (game key <-> AP id).

Imports the AP world's own item/location table modules so the ids the mod
embeds are guaranteed identical to what the generator produces.

Usage (from the Archipelago venv):
    python -I make_ap_tables.py <archipelago_repo_root> <worlds_dir> <output.json>

  <archipelago_repo_root>  e.g. C:/Users/comba/source/repos/Archipelago
  <worlds_dir>             e.g. C:/Users/comba/source/repos/ChronoArkAP/apworld/worlds
  <output.json>            e.g. .../mod/src/ChronoArkAP/assets/ap_tables.json

Note: friendship location ids are NOT embedded here -- the world exports them in
slot_data["friendship_locations"] (per enabled tier) at connect time, so the mod
always sees the ids matching the live generation.
"""
import importlib.util
import json
import sys
import types
from pathlib import Path


def load_module(name: str, path: Path):
    """Import a world module under a synthetic package so relative imports
    (``from . import item_tags``) resolve against the world directory."""
    if "." in name:
        pkg_name = name.rsplit(".", 1)[0]
        if pkg_name not in sys.modules:
            pkg = types.ModuleType(pkg_name)
            pkg.__path__ = [str(path.parent)]
            pkg.__file__ = str(path.parent / "__init__.py")
            pkg.__spec__ = importlib.util.spec_from_file_location(
                pkg_name, str(path.parent / "__init__.py"),
                submodule_search_locations=[str(path.parent)])
            sys.modules[pkg_name] = pkg
    spec = importlib.util.spec_from_file_location(name, path)
    mod = importlib.util.module_from_spec(spec)
    sys.modules[name] = mod
    spec.loader.exec_module(mod)
    return mod


def main() -> int:
    ap_repo = Path(sys.argv[1])
    worlds_dir = Path(sys.argv[2])
    out_path = Path(sys.argv[3])

    # items.py imports BaseClasses from the Archipelago repo root.
    sys.path.insert(0, str(ap_repo))

    items = load_module("chrono_ark.items", worlds_dir / "chrono_ark" / "items.py")
    locations = load_module("chrono_ark.locations", worlds_dir / "chrono_ark" / "locations.py")

    investigators = sorted(items.investigator_names)

    def by_id(mapping):
        return {name: loc_id for name, loc_id in sorted(mapping.items(), key=lambda kv: kv[1])}

    tables = {
        "version": 8,
        # boss-kill location name (EnemyQueue gdata key) -> AP location id
        "locations": by_id(locations.location_ids),
        # NOTE: Itemsanity check locations are the numbered pool slots
        # ("Item Reward 1".."Item Reward N"). Their per-seed count comes
        # from slot_data["item_pool_slot_ids"] at connect time, so no
        # name->id table for them is embedded here.
        # shop random-event key -> AP location id
        "shops": by_id(locations.shop_location_ids),
        # NOTE: chests and field events are NOT AP locations in the current
        # world (locations.py exports chest_name()/event_names but no id
        # tables; the world places only bosses, victory, pool slots, shop
        # checks, friendship). The mod never reads these keys either.
        # victory goal name -> AP location id (goal choice)
        "victory": by_id(locations.victory_location_ids),
        # story stage progression order (for chest naming)
        "chest_stages": locations.chest_stages,
        "chests_per_stage": locations.CHESTS_PER_STAGE,
        # AP item id (string key for JSON) -> game key. AP pool item names ARE
        # the game keys; no display-name mapping needed on the mod side.
        "items": {str(item_id): key for key, item_id in
                  sorted(items.item_ids.items(), key=lambda kv: kv[1])},
        "investigators": investigators,
        # "Character Data: <display>" -> game key (received-item routing)
        "character_data": dict(sorted(items.character_data_name_to_key.items())),
        # "Skill Unlock: <name>" -> game Skill `_id` (Part 2 lab-skill routing)
        "lab_skills": dict(sorted(items.lab_skill_name_to_key.items())),
        # tier -> {game key: friendship location id}, over the FULL character
        # list so ids always match generator placement; the enabled-tier filter
        # is the world's job at fill_slot_data time.
        "friendship_locations": {
            str(tier): by_id(locations.friendship_location_ids(tier, items._character_keys))
            for tier in (1, 2, 3, 4)
        },
    }

    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(tables, ensure_ascii=False, indent=1) + "\n",
                        encoding="utf-8")
    print(f"wrote {out_path}: version {tables['version']}, "
          f"{len(tables['lab_skills'])} lab skills, "
          f"{len(tables['locations'])} boss locations, "
          f"{len(locations.item_pool_slot_ids)} pool slots, "
          f"{len(tables['shops'])} shops, {len(tables['victory'])} victory, "
          f"{len(tables['items'])} items, {len(investigators)} investigators, "
          f"{len(tables['character_data'])} character-data names")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())