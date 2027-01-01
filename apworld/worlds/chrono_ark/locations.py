from __future__ import annotations

import json
import pkgutil
from typing import Dict, FrozenSet, List, Sequence

from . import items as _items

base_location_id = 90000000
shop_location_base_id = 91000000
chest_location_base_id = 92000000
event_location_base_id = 93000000
victory_location_base_id = 94000000
friendship_base_location_id = 95000000
item_pool_slot_base_location_id = 96000000

def _load_rows(file_name: str) -> list:
    raw = pkgutil.get_data(__package__, f"data/{file_name}")
    if raw is None:
        raise FileNotFoundError(f"Missing package data: data/{file_name}")
    return json.loads(raw.decode("utf-8"))

_raw = _load_rows("locations.json")

_boss_enemies = {r["_id"] for r in _raw if r.get("_table") == "Enemy" and r.get("Boss")}

def _wave_list(value) -> list:
    return value if isinstance(value, list) else []

boss_queue_names: List[str] = []
_boss_queues_with_enemies: Dict[str, List[str]] = {}
for _row in sorted((r for r in _raw if r.get("_table") == "EnemyQueue"), key=lambda r: r["_id"]):
    _waves = (
        _wave_list(_row.get("Enemys"))
        + _wave_list(_row.get("Wave2"))
        + _wave_list(_row.get("Wave3"))
    )
    _found = sorted({_e for _e in _waves if _e in _boss_enemies})
    if _found:
        boss_queue_names.append(_row["_id"])
        _boss_queues_with_enemies[_row["_id"]] = _found

location_ids: Dict[str, int] = {
    name: base_location_id + i for i, name in enumerate(boss_queue_names)
}
location_names: FrozenSet[str] = frozenset(location_ids)

_STAGE_BY_BOSS_PREFIX = (("S1_", 1), ("S2_", 2), ("S3_", 3), ("S4_", 4))

_STAGE_BY_BOSS_EXPLICIT: Dict[str, int] = {
    "Prologue_ArmorBoss": 1,
    "Story_Witch": 1,
    "LBossFirst": 1,
    "LBossFirst_OnlyDefeat": 1,
    "MBoss_0": 1,
    "Boss_Golem": 1,
    "MBoss2_0": 2,
    "MBoss2_1": 2,
    "ProgramMaster": 5,
    "ProgramMaster2": 5,
    "TheDealer": 5,
    "SR_GunManBoss": 5,
}

def _stage_of_boss(enemy_key: str) -> int:
    if enemy_key in _STAGE_BY_BOSS_EXPLICIT:
        return _STAGE_BY_BOSS_EXPLICIT[enemy_key]
    for prefix, stage in _STAGE_BY_BOSS_PREFIX:
        if enemy_key.startswith(prefix):
            return stage
    return 1

boss_queue_stage: Dict[str, int] = {}
for _queue in boss_queue_names:
    _stages = {_stage_of_boss(_e) for _e in _boss_queues_with_enemies[_queue]}
    boss_queue_stage[_queue] = min(_stages)

DLC_BOSS_QUEUE_DLC: Dict[str, str] = {
    "Casino_Queue": "High Roller",
    "Shiranui_Queue": "Summer Twilight",
}

SHOP_EVENT_KEYS = (
    "RE_BlackMarket",
    "RE_Casinoroulette",
    "RE_GachaShop",
    "RE_GrandCasino",
    "RE_KeyVending",
    "RE_Souvenirshop",
)

_re_rows = {r["_id"]: r for r in _raw if r.get("_table") == "RandomEvent"}
_missing_shops = sorted(set(SHOP_EVENT_KEYS) - set(_re_rows))
if _missing_shops:
    raise RuntimeError(f"RandomEvent rows missing from data: {_missing_shops}")

shop_location_ids: Dict[str, int] = {
    name: shop_location_base_id + i
    for i, name in enumerate(sorted(SHOP_EVENT_KEYS))
}
shop_location_names: FrozenSet[str] = frozenset(shop_location_ids)

SHOP_CHECK_COUNT = min(12, len(SHOP_EVENT_KEYS))
_sorted_shop_keys = sorted(SHOP_EVENT_KEYS)

def shop_check_names() -> List[str]:
    return [f"Shop Check {i + 1}" for i in range(SHOP_CHECK_COUNT)]

shop_check_location_ids: Dict[str, int] = {
    f"Shop Check {i + 1}": shop_location_ids[_sorted_shop_keys[i]]
    for i in range(SHOP_CHECK_COUNT)
}

chest_stages: List[str] = ["Stage1_1", "Stage1_2", "Stage2_1", "Stage2_2", "Stage3", "Stage4"]
_stage_ids = {r["_id"] for r in _raw if r.get("_table") == "Stage"}
_missing_stages = [s for s in chest_stages if s not in _stage_ids]
if _missing_stages:
    raise RuntimeError(f"Stage rows missing from data: {_missing_stages}")

CHESTS_PER_STAGE = 3

def chest_name(stage: str, index: int) -> str:
    return f"{stage}: Chest {index}"

ITEM_KEYWORDS: Sequence[str] = (
    "물약",
    "유물",
    "장비",
    "스킬북",
    "스크롤",
    "약초",
    "알약",
    "빵",
    "고철",
)

CURATED_ITEM_GRANTING_EVENTS: FrozenSet[str] = frozenset({
    "RE_SwordSanctuary",
})

def _event_text_fields(row: dict) -> str:
    parts: List[str] = []
    for field in ("Desc", "Desc_2Stage", "Desc_3Stage", "OrderStrings"):
        value = row.get(field)
        if isinstance(value, str):
            parts.append(value)
        elif isinstance(value, list):
            parts.extend(str(v) for v in value)
    return " ".join(parts)

def _grants_items(key: str) -> bool:
    if key in CURATED_ITEM_GRANTING_EVENTS:
        return True
    text = _event_text_fields(_re_rows[key])
    return any(kw in text for kw in ITEM_KEYWORDS)

event_names: List[str] = sorted(k for k in _re_rows if k not in shop_location_names and _grants_items(k))

GOAL_DEFEAT_BOSS = 0
GOAL_SHADE_SLIVER = 1

VICTORY_NAME_BY_TARGET_BOSS: Dict[int, str] = {
    0: "Forgotten King Defeated",
    1: "Program Master Defeated",
    2: "Azar Defeated",
}

SHADE_SLIVER_VICTORY_NAME = "Shade Slivers Collected"

VICTORY_ID_OFFSETS: Dict[str, int] = {
    "Forgotten King Defeated": 0,
    "Program Master Defeated": 1,
    "Azar Defeated": 2,
    SHADE_SLIVER_VICTORY_NAME: 3,
}

victory_location_ids: Dict[str, int] = {
    name: victory_location_base_id + offset for name, offset in VICTORY_ID_OFFSETS.items()
}

def victory_name_for_seed(goal_value: int, target_boss_value: int) -> str:
    if int(goal_value) == GOAL_SHADE_SLIVER:
        return SHADE_SLIVER_VICTORY_NAME
    return VICTORY_NAME_BY_TARGET_BOSS[int(target_boss_value)]

POOL_SLOT_NAME_PREFIX = "Item Reward "

_item_pool_keys: List[str] = sorted(
    key for key in _items.item_ids if not key.startswith("Character Data:")
)

def pool_slot_names(count: int) -> List[str]:
    return [f"{POOL_SLOT_NAME_PREFIX}{i + 1}" for i in range(count)]

item_pool_slot_ids: Dict[str, int] = {
    name: item_pool_slot_base_location_id + i for i, name in enumerate(pool_slot_names(500))
}

def filter_pool_slot_keys(keys: Sequence[str], include_dlc: Dict[str, bool]) -> List[str]:
    out = []
    for key in keys:
        dlc = _items.dlc_of_key(key)
        if dlc is None or include_dlc.get(dlc, False):
            out.append(key)
    return out

all_location_ids: Dict[str, int] = {
    **location_ids,
    **shop_location_ids,
}

def filter_dlc_locations(names: List[str], include_dlc: Dict[str, bool]) -> List[str]:
    return [n for n in names
            if n not in DLC_BOSS_QUEUE_DLC or include_dlc.get(DLC_BOSS_QUEUE_DLC[n], False)]

def friendship_location_ids(tier: int, investigator_names: Sequence[str]) -> Dict[str, int]:
    return {name: friendship_base_location_id + (tier - 1) * 1000 + i
            for i, name in enumerate(sorted(investigator_names))}