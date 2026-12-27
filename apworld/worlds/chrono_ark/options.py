from __future__ import annotations

from dataclasses import dataclass

from Options import AssembleOptions, Choice, PerGameCommonOptions, Range, Toggle

class Goal(Choice):

    display_name = "Victory goal"
    option_forgotten_king = 0
    option_program_master = 1
    option_azhar = 2
    default = option_forgotten_king

class ShopChecks(Toggle):

    display_name = "Shop checks"
    option_true = 1
    option_false = 0
    default = 0

class TwilightSunsetDLC(Toggle):

    display_name = "Summer Twilight DLC content"
    option_true = 1
    option_false = 0
    default = 1

class HighRollerDLC(Toggle):

    display_name = "High Roller DLC content"
    option_true = 1
    option_false = 0
    default = 1

from . import items as _items

_si_attrs = {"display_name": "Starting investigator", "default": -1, "option_any": -1}
for _i, _key in enumerate(_items._character_keys):
    _si_attrs["option_" + _items.character_display_name(_key).lower().replace(" ", "_")] = _i
StartingInvestigator = AssembleOptions("StartingInvestigator", (Choice,), _si_attrs)

class FriendshipMaxTier(Choice):

    display_name = "Friendship max tier"
    option_none = 0
    option_tier_1 = 1
    option_tier_2 = 2
    option_tier_3 = 3
    option_tier_4 = 4
    default = option_tier_4

class ItemRewardCount(Range):

    display_name = "Item reward count"
    range_start = 1
    range_end = 500
    default = 40

class StartingStoragePicks(Range):

    display_name = "Starting storage picks"
    range_start = 1
    range_end = 15
    default = 5

@dataclass
class ChronoArkOptions(PerGameCommonOptions):
    goal: Goal
    shop_checks: ShopChecks
    twilight_sunset_dlc: TwilightSunsetDLC
    high_roller_dlc: HighRollerDLC
    starting_investigator: StartingInvestigator
    item_reward_count: ItemRewardCount
    starting_storage_picks: StartingStoragePicks
    friendship_max_tier: FriendshipMaxTier
