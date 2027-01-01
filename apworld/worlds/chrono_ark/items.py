from __future__ import annotations

import json
import pkgutil
from typing import Dict, FrozenSet, List, Tuple

from BaseClasses import ItemClassification

from . import item_tags as _item_tags

base_item_id = 80000000

POOL_TABLES = (
    "Item_Passive",
    "Item_Equip",
    "Item_Consume",
    "Item_Active",
    "Item_Scroll",
    "Item_Potions",
    "Item_Friendship",
)

NON_RANDOMIZED_KEYS: FrozenSet[str] = frozenset({"LucysNecklace", "BonFire", "HeavyJewelryBox", "Librariansjournal", "LuckySeven_CasinoDLC", "PotionBag", "ReapersTiara", "blackRabbit", "CheeseCake", "DeliciousCarrot", "OldRule", "PiggyBank", "PortableLunchBox", "SharksFin", "SkeletonKey", "Torch_FanaticBoss", "Torch_FanaticBossUpgrade", "Sunmoonstarcurse_Quest", "DLC_Ticket_CasinoDLC", "DLC_Ticket_SwimDLC", "505Error", "NewPassive8"})

LUCYS_NECKLACE_PREFIX = "LucysNecklace"

NON_RANDOMIZED_PREFIXES: Tuple[str, ...] = (LUCYS_NECKLACE_PREFIX,)

def is_excluded_key(key: str) -> bool:
    if key in NON_RANDOMIZED_KEYS:
        return True
    return any(key.startswith(prefix) for prefix in NON_RANDOMIZED_PREFIXES)

def lucys_necklace_keys() -> Tuple[str, ...]:
    return tuple(sorted(key for key in item_ids if key.startswith(LUCYS_NECKLACE_PREFIX)))

def _load_rows(file_name: str) -> list:
    raw = pkgutil.get_data(__package__, f"data/{file_name}")
    if raw is None:
        raise FileNotFoundError(f"Missing package data: data/{file_name}")
    return json.loads(raw.decode("utf-8"))

_raw_items = _load_rows("items.json")

item_ids: Dict[str, int] = {}
item_classifications: Dict[str, ItemClassification] = {}
tags_by_key: Dict[str, FrozenSet[str]] = {}
tags_by_ap_name: Dict[str, FrozenSet[str]] = {}

_next_id = base_item_id
for _row in sorted(_raw_items, key=lambda r: (r["_table"], r["_id"])):
    if _row["_table"] not in POOL_TABLES:
        continue
    if is_excluded_key(_row["_id"]):
        continue
    _name = _row["_id"]
    tags_by_key[_name] = _item_tags.tags_for_row(_row)
    item_ids[_name] = _next_id
    item_classifications[_name] = ItemClassification.filler
    tags_by_ap_name[_name] = tags_by_key[_name]
    _next_id += 1

CHARACTER_DISPLAY_OVERRIDES: Dict[str, str] = {
    "LucyC": "Lucy",
    "MissChain": "Miss Chain",
    "SilverStein": "Silverstein",
    "Control": "Narhan",
    "ShadowPriest": "Charon",
    "Mement": "Johan",
    "Priest": "Pressel",
    "Prime": "Ironheart",
    "TW_Red": "Helia",
    "TW_Blue": "Selena",
    "Queen": "Huz",
}

def character_display_name(game_key: str) -> str:
    return CHARACTER_DISPLAY_OVERRIDES.get(game_key, game_key)

NON_PLAYABLE_CHARACTER_ROLES = frozenset({"Role_TempAlly"})

def _is_truthy_flag(value) -> bool:
    if isinstance(value, bool):
        return value
    if isinstance(value, int):
        return value != 0
    if isinstance(value, str):
        return value.strip().lower() in ("1", "true", "yes")
    return False

def is_playable_investigator(row) -> bool:
    if _is_truthy_flag(row.get("Off")):
        return False
    role = row.get("Role")
    if isinstance(role, str) and role.strip() in NON_PLAYABLE_CHARACTER_ROLES:
        return False
    return True

excluded_character_keys: List[str] = sorted(
    r["_id"] for r in _raw_items
    if r.get("_table") == "Character" and not is_playable_investigator(r)
)

_character_keys: List[str] = sorted(
    r["_id"] for r in _raw_items
    if r.get("_table") == "Character" and is_playable_investigator(r)
)

_TW_KEYS = ("TW_Red", "TW_Blue")
_TW_COMBINED_KEY = ",".join(_TW_KEYS)
_TW_COMBINED_ITEM_NAME = "Character Data: Twins"

CHARACTER_DATA_PREFIX = "Character Data:"

def character_data_item_name(game_key: str) -> str:
    if game_key in _TW_KEYS:
        return _TW_COMBINED_ITEM_NAME
    return f"Character Data: {character_display_name(game_key)}"

def is_character_data_item(name: str) -> bool:
    return name.startswith(CHARACTER_DATA_PREFIX)

def character_data_item_names() -> Tuple[str, ...]:
    return tuple(sorted({character_data_item_name(key) for key in _character_keys}))

def investigator_group_name() -> str:
    return "Investigators"

character_data_name_to_key: Dict[str, str] = {}
for _key in _character_keys:
    _name = character_data_item_name(_key)
    if _key in _TW_KEYS:
        character_data_name_to_key[f"Character Data: {character_display_name(_key)}"] = _TW_COMBINED_KEY
        continue
    item_ids[_name] = _next_id
    item_classifications[_name] = ItemClassification.progression
    tags_by_ap_name[_name] = frozenset()
    character_data_name_to_key[_name] = _key
    _next_id += 1

if _TW_COMBINED_ITEM_NAME not in item_ids:
    item_ids[_TW_COMBINED_ITEM_NAME] = _next_id
    item_classifications[_TW_COMBINED_ITEM_NAME] = ItemClassification.progression
    tags_by_ap_name[_TW_COMBINED_ITEM_NAME] = frozenset()
    character_data_name_to_key[_TW_COMBINED_ITEM_NAME] = _TW_COMBINED_KEY
    _next_id += 1

_raw_skills = _load_rows("skills.json")

_LAB_SKILL_CATEGORIES = ("LucySkill", "PublicSkill")

def _is_lab_skill_row(row) -> bool:
    _id = row.get("_id")
    if not isinstance(_id, str) or not _id.startswith("S_"):
        return False
    if str(row.get("Category")) not in _LAB_SKILL_CATEGORIES:
        return False
    return bool(row.get("Lock")) and not row.get("NoDrop") and not row.get("SpecialUnlock")

_lab_skill_rows = sorted((r for r in _raw_skills if _is_lab_skill_row(r)), key=lambda r: r["_id"])

lab_skill_name_to_key: Dict[str, str] = {}
for _row in _lab_skill_rows:
    _name = f"Skill Unlock: {_row['Name']}"
    item_ids[_name] = _next_id
    item_classifications[_name] = ItemClassification.useful
    tags_by_ap_name[_name] = frozenset()
    lab_skill_name_to_key[_name] = _row["_id"]
    _next_id += 1

lab_skill_keys: List[str] = sorted(_row["_id"] for _row in _lab_skill_rows)

SHADE_SLIVER_ITEM = "Shade Sliver"
TIME_MONEY_SMALL = "Time Money (5)"
TIME_MONEY_LARGE = "Time Money (10)"

_EXTRA_ITEM_CLASSIFICATIONS = {
    SHADE_SLIVER_ITEM: ItemClassification.progression,
    TIME_MONEY_SMALL: ItemClassification.filler,
    TIME_MONEY_LARGE: ItemClassification.filler,
}
for _name, _classification in _EXTRA_ITEM_CLASSIFICATIONS.items():
    item_ids[_name] = _next_id
    item_classifications[_name] = _classification
    tags_by_ap_name[_name] = frozenset()
    _next_id += 1

_lab_keys_lucy = {
    r["_id"] for r in _lab_skill_rows
    if str(r.get("Category")) == "LucySkill" and str(r.get("User")) == "Lucy"
}
lab_skill_keys_lucy: List[str] = sorted(_lab_keys_lucy)
lab_skill_keys_public: List[str] = sorted(set(lab_skill_keys) - _lab_keys_lucy)

item_names: FrozenSet[str] = frozenset(item_ids)

ap_id_to_key: Dict[int, str] = {iid: key for key, iid in item_ids.items()}
key_to_ap_id: Dict[str, int] = dict(item_ids)

def sync_derived_maps() -> None:
    global item_names, ap_id_to_key, key_to_ap_id
    item_names = frozenset(item_ids)
    ap_id_to_key = {iid: key for key, iid in item_ids.items()}
    key_to_ap_id = dict(item_ids)

def randomized_item_keys() -> Dict[int, str]:
    return dict(ap_id_to_key)

DLC_HIGH_ROLLER = "High Roller"
DLC_SUMMER_TWILIGHT = "Summer Twilight"

HIGH_ROLLER_KEY_SUFFIXES = ("_CasinoDLC",)
SUMMER_TWILIGHT_KEY_SUFFIXES = ("_SwimDLC",)

EXPLICIT_DLC_ROWS: Dict[str, str] = {"Shiranui_Relic": DLC_SUMMER_TWILIGHT}

def dlc_of_key(game_key: str):
    if game_key in EXPLICIT_DLC_ROWS:
        return EXPLICIT_DLC_ROWS[game_key]
    if game_key.endswith(HIGH_ROLLER_KEY_SUFFIXES):
        return DLC_HIGH_ROLLER
    if game_key.endswith(SUMMER_TWILIGHT_KEY_SUFFIXES):
        return DLC_SUMMER_TWILIGHT
    return None

dlc_names_by_dlc: Dict[str, List[str]] = {
    DLC_HIGH_ROLLER: [],
    DLC_SUMMER_TWILIGHT: [],
}
for _key in sorted(item_ids):
    _dlc = dlc_of_key(_key)
    if _dlc is not None:
        dlc_names_by_dlc[_dlc].append(_key)

investigator_names: List[str] = list(_character_keys)

def friendship_item_name(tier: int, game_key: str) -> str:
    return f"Friendship Tier {tier}: {character_display_name(game_key)}"
