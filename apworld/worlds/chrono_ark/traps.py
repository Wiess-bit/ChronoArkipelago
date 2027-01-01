from __future__ import annotations

from random import Random
from typing import Dict, FrozenSet, List, Sequence, Tuple

from BaseClasses import ItemClassification

from . import items as _items

FILLER_QUOTA_PERCENT = 25

_NEW_FILLER_NAMES: Tuple[str, ...] = (
    "Chest Key",
    "Gold Bundle (300)",
    "Gold Bundle (600)",
    "Soulstone Bundle (2)",
    "Soulstone Bundle (4)",
)

TRAP_CONTEXT_FIELD = "FieldOutOfCombat"
TRAP_CONTEXT_BATTLE = "BattlePlayerTurn"
TRAP_CONTEXT_CAMPFIRE = "CampfireStage"
TRAP_CONTEXT_CHAR_SELECT = "CharSelectMain"

TRAP_SPECS: Tuple[Tuple[str, int, str, bool], ...] = (
    ("Costume Change Trap", 80000426, TRAP_CONTEXT_FIELD, True),
    ("Lucy Rocket Trap", 80000427, TRAP_CONTEXT_FIELD, True),
    ("Bunny Trap", 80000428, TRAP_CONTEXT_FIELD, True),
    ("Well-Bread Trap", 80000429, TRAP_CONTEXT_BATTLE, False),
    ("Let's Go Gambling! Trap", 80000430, TRAP_CONTEXT_BATTLE, False),
    ("Investigator Swap Trap", 80000431, TRAP_CONTEXT_CAMPFIRE, False),
    ("Oops! All Lucy Trap", 80000432, TRAP_CONTEXT_CHAR_SELECT, True),
)

TRAP_NAMES: Tuple[str, ...] = tuple(spec[0] for spec in TRAP_SPECS)

TRAP_CONTEXTS: Dict[str, str] = {spec[0]: spec[2] for spec in TRAP_SPECS}

TRAP_DISABLED_BY_DEFAULT: Tuple[str, ...] = tuple(spec[0] for spec in TRAP_SPECS if not spec[3])

TRAP_IDS: Dict[str, int] = {spec[0]: spec[1] for spec in TRAP_SPECS}

# Oops! All Lucy replaces the whole party, so it rolls rarer than the others
_TRAP_WEIGHTS: Dict[str, int] = {"Oops! All Lucy Trap": 1}
_DEFAULT_TRAP_WEIGHT = 4

def trap_weight_of(name: str) -> int:
    return _TRAP_WEIGHTS.get(name, _DEFAULT_TRAP_WEIGHT)

_filler_classifications: Dict[str, ItemClassification] = {
    _items.TIME_MONEY_SMALL: ItemClassification.filler,
    _items.TIME_MONEY_LARGE: ItemClassification.filler,
}

_trap_classifications: Dict[str, ItemClassification] = {}

# Import-time mutation: traps extend the shared items.item_ids table, so every entry point that
# generates or embeds the item table must import this module (see tools/make_ap_tables.py).
_next_id = max(_items.item_ids.values()) + 1
for _name in _NEW_FILLER_NAMES:
    if _name not in _items.item_ids:
        _items.item_ids[_name] = _next_id
        _items.item_classifications[_name] = ItemClassification.filler
        _items.tags_by_ap_name[_name] = frozenset()
        _next_id += 1

for _name in _NEW_FILLER_NAMES:
    _filler_classifications[_name] = _items.item_classifications[_name]

for _name, _id, _context, _default_on in TRAP_SPECS:
    _existing = _items.item_ids.get(_name)
    if _existing is not None and _existing != _id:
        raise ValueError(f"Trap '{_name}' already registered with id {_existing}, expected {_id}")
    if _existing is None:
        _items.item_ids[_name] = _id
    _items.item_classifications[_name] = ItemClassification.trap
    _items.tags_by_ap_name[_name] = frozenset()
    _trap_classifications[_name] = ItemClassification.trap

_items.sync_derived_maps()

FILLER_ITEMS: Dict[str, int] = {name: _items.item_ids[name] for name in sorted(_filler_classifications)}

TRAP_ITEMS: Dict[str, int] = {name: _items.item_ids[name] for name in sorted(_trap_classifications, key=lambda n: _items.item_ids[n])}

FILLER_NAMES: Tuple[str, ...] = tuple(FILLER_ITEMS)

TRAP_ITEM_NAMES: Tuple[str, ...] = tuple(TRAP_ITEMS)

def option_attr_for(name: str) -> str:
    slug = "".join(c.lower() if c.isalnum() else "_" for c in name)
    while "__" in slug:
        slug = slug.replace("__", "_")
    return slug.strip("_")

_TRAP_DEFAULT_ON: Dict[str, bool] = {spec[0]: bool(spec[3]) for spec in TRAP_SPECS}

def trap_is_enabled(options, name: str) -> bool:
    value = getattr(options, option_attr_for(name), None)
    if value is None:
        return _TRAP_DEFAULT_ON.get(name, False)
    return bool(value.value if hasattr(value, "value") else value)

def enabled_trap_names(options) -> Tuple[str, ...]:
    return tuple(name for name in TRAP_ITEM_NAMES if trap_is_enabled(options, name))

def trap_context_of(name: str) -> str:
    return TRAP_CONTEXTS.get(name, "")

def filler_quota_for(count: int) -> int:
    if count <= 0:
        return 0
    return max(0, min(int(count * FILLER_QUOTA_PERCENT / 100), count))

def build_filler_pool(count: int, rng: Random) -> List[str]:
    names: List[str] = list(FILLER_NAMES)
    if count <= 0 or not names:
        return []
    order: List[str] = list(names)
    rng.shuffle(order)
    pool: List[str] = []
    index = 0
    while len(pool) < count:
        pool.append(order[index % len(order)])
        index += 1
    rng.shuffle(pool)
    return pool

def add_trap_item(name: str, classification: ItemClassification) -> int:
    if name in _items.item_ids:
        raise ValueError(f"Trap item name already registered: {name}")
    item_id = max(_items.item_ids.values()) + 1
    _items.item_ids[name] = item_id
    _items.item_classifications[name] = classification
    _items.tags_by_ap_name[name] = frozenset()
    _trap_classifications[name] = classification
    _items.sync_derived_maps()
    return item_id

def trap_fill_percentage(options) -> int:
    value = getattr(options, "trap_fill_percentage", None)
    if value is None:
        return 0
    raw = value.value if hasattr(value, "value") else value
    try:
        percent = int(raw)
    except (TypeError, ValueError):
        return 0
    return max(0, min(100, percent))

def apply_traps_to_pool(filler_pool: Sequence[str], options, rng: Random,
                        protect: FrozenSet[str] = frozenset()) -> List[str]:
    pool = list(filler_pool)
    names = enabled_trap_names(options)
    if not pool or not names:
        return pool
    slots = int(round(len(pool) * (trap_fill_percentage(options) / 100.0)))
    slots = max(0, min(slots, len(pool)))
    if slots <= 0:
        return pool
    chosen: List[str] = rng.choices(names, weights=[trap_weight_of(n) for n in names], k=slots)
    positions = [i for i, name in enumerate(pool) if name not in protect]
    rng.shuffle(positions)
    for slot, name in zip(positions[:slots], chosen):
        pool[slot] = name
    return pool