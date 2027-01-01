from __future__ import annotations

from typing import Dict, List

STAGE_COUNT = 5

STAGE_REGION_NAMES: List[str] = [
    "Stage 1 (Misty Garden)",
    "Stage 2 (Bloody Park)",
    "Stage 3 (White Grave)",
    "Stage 4 (Sanctuary)",
    "Stage 5 (Clock Tower / Final)",
]

STAGE_DISPLAY_NAMES: Dict[int, str] = {
    1: "Misty Garden",
    2: "Bloody Park",
    3: "White Grave",
    4: "Sanctuary",
    5: "Clock Tower / Final",
}

PYRAMID_RATIOS = (100, 80, 60, 50, 34)

STAGE_MIN_INVESTIGATORS: Dict[int, int] = {1: 1, 2: 2, 3: 3, 4: 4, 5: 4}

FRIENDSHIP_MIN_INVESTIGATORS_BY_TIER: Dict[int, int] = {1: 2, 2: 2, 3: 3, 4: 4}

def stage_min_investigators(stage: int) -> int:
    return int(STAGE_MIN_INVESTIGATORS.get(int(stage), 1))

def friendship_min_investigators(tier: int) -> int:
    return int(FRIENDSHIP_MIN_INVESTIGATORS_BY_TIER.get(int(tier), 1))

from . import items as _items

SHADE_SLIVER_ITEM = _items.SHADE_SLIVER_ITEM
TIME_MONEY_SMALL = _items.TIME_MONEY_SMALL
TIME_MONEY_LARGE = _items.TIME_MONEY_LARGE

def pyramid_split(total: int) -> List[int]:
    total = max(0, int(total))
    ratios = PYRAMID_RATIOS
    denom = sum(ratios)
    if total == 0:
        return [0] * STAGE_COUNT
    exact = [total * ratio / denom for ratio in ratios]
    counts = [int(value) for value in exact]
    remainder = total - sum(counts)
    order = sorted(range(STAGE_COUNT), key=lambda i: exact[i] - counts[i], reverse=True)
    for i in order[:remainder]:
        counts[i] += 1
    return counts

def stage_region_name(stage: int) -> str:
    return STAGE_REGION_NAMES[stage - 1]

def pool_slot_stage_plan(total: int) -> Dict[int, List[str]]:
    counts = pyramid_split(total)
    from . import locations as _locations
    names = _locations.pool_slot_names(total)
    plan: Dict[int, List[str]] = {stage: [] for stage in range(1, STAGE_COUNT + 1)}
    index = 0
    for stage in range(1, STAGE_COUNT + 1):
        count = counts[stage - 1]
        plan[stage] = names[index:index + count]
        index += count
    return plan