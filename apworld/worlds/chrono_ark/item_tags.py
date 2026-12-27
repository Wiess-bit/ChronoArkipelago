from __future__ import annotations

from typing import Dict, FrozenSet, List

TAG_JUNK = "Junk"
TAG_FILLER = "Filler"
TAG_USEFUL = "Useful"
TAG_PROGRESSION = "Progression"
TAG_LORE = "Lore"

TAG_VOCABULARY = (
    TAG_JUNK,
    TAG_FILLER,
    TAG_USEFUL,
    TAG_PROGRESSION,
    TAG_LORE,
)

_USEFUL_EQUIP_CLASSES = frozenset({"UnCommon", "Rare", "Unique", "Legendary"})

_USEFUL_TABLES = frozenset({"Item_Passive", "Item_Active", "Item_Scroll"})

def tags_for_row(row: dict) -> FrozenSet[str]:
    table = row.get("_table")
    if table == "Character":
        return frozenset({TAG_PROGRESSION})
    if bool(row.get("Off")):
        return frozenset({TAG_JUNK})
    if table == "Item_Friendship":
        return frozenset({TAG_LORE})
    if table in _USEFUL_TABLES:
        return frozenset({TAG_USEFUL})
    if table == "Item_Equip" and row.get("Itemclass") in _USEFUL_EQUIP_CLASSES:
        return frozenset({TAG_USEFUL})
    return frozenset({TAG_FILLER})

def build_item_tags(rows: List[dict]) -> Dict[str, FrozenSet[str]]:
    return {row["_id"]: tags_for_row(row) for row in rows}
