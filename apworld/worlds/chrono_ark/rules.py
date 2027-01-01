from __future__ import annotations

from typing import Callable

from . import locations as _locations

def _sliver_gate(player: int, required_slivers: int, sliver_item: str) -> Callable:
    if required_slivers <= 0:
        return lambda state: True
    return lambda state: state.has(sliver_item, player, required_slivers)

def victory_access_rule(goal_value: int, required_slivers: int, sliver_item: str, player: int) -> Callable:
    if int(goal_value) == _locations.GOAL_SHADE_SLIVER:
        return _sliver_gate(player, required_slivers, sliver_item)
    return lambda state: True

def investigator_count_rule(player: int, group_name: str, minimum: int) -> Callable:
    if int(minimum) <= 1:
        return lambda state: True
    return lambda state: state.has_group(group_name, player, int(minimum))

def friendship_access_rule(player: int, group_name: str, minimum: int,
                           character_item: str) -> Callable:
    count_rule = investigator_count_rule(player, group_name, minimum)
    return lambda state: count_rule(state) and state.has(character_item, player)