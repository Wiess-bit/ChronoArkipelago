from __future__ import annotations

from dataclasses import dataclass

from Options import AssembleOptions, Choice, PerGameCommonOptions, Range, Toggle

from . import items as _items

class Goal(Choice):
    """Victory goal for this seed."""
    display_name = "Victory goal"
    option_defeat_boss = 0
    option_shade_sliver = 1
    default = option_defeat_boss

class BossType(Choice):
    """Which boss must be defeated to win. Ignored when Victory goal = Shade Slivers."""
    display_name = "Boss type"
    option_forgotten_king = 0
    option_program_master = 1
    option_azhar = 2
    alias_azar = 2
    default = option_forgotten_king

class BossKillsRequired(Range):
    """How many defeats of the chosen Boss type count toward Victory. Ignored when Victory goal = Shade Slivers."""
    display_name = "Boss kills required"
    range_start = 1
    range_end = 50
    default = 1

class ShopChecks(Toggle):
    """Whether shops require checks."""
    display_name = "Shop checks"
    option_true = 1
    option_false = 0
    default = 0

class TwilightSunsetDLC(Toggle):
    """Include Summer Twilight DLC content."""
    display_name = "Summer Twilight DLC content"
    option_true = 1
    option_false = 0
    default = 1

class HighRollerDLC(Toggle):
    """Include High Roller DLC content."""
    display_name = "High Roller DLC content"
    option_true = 1
    option_false = 0
    default = 1

def _starting_investigator_attrs(display_name, any_value, extra_options):
    attrs = {"display_name": display_name, "default": any_value, "option_any": any_value}
    attrs.update(extra_options)
    offset = 0
    if any_value == 0 and "option_none" in attrs:
        offset = 2
    else:
        offset = 1
    for _i, _key in enumerate(_items._character_keys):
        attrs["option_" + _items.character_display_name(_key).lower().replace(" ", "_")] = offset + _i
    return attrs

StartingInvestigator1 = AssembleOptions(
    "StartingInvestigator1",
    (Choice,),
    _starting_investigator_attrs("Starting investigator 1", 0, {"option_any": 0}),
)
StartingInvestigator1.__doc__ = """First investigator unlocked at seed start. "any" picks a random one."""

StartingInvestigator2 = AssembleOptions(
    "StartingInvestigator2",
    (Choice,),
    _starting_investigator_attrs("Starting investigator 2", 0, {"option_any": 0, "option_none": 1}),
)
StartingInvestigator2.__doc__ = """Second investigator unlocked at seed start. "any" picks a random one; "none" unlocks only the first."""

class FriendshipMaxTier(Choice):
    """Maximum friendship tier reachable."""
    display_name = "Friendship max tier"
    option_none = 0
    option_tier_1 = 1
    option_tier_2 = 2
    option_tier_3 = 3
    option_tier_4 = 4
    default = option_tier_4

class StartingStoragePicks(Range):
    """How many starting storage picks the player may claim per run."""
    display_name = "Starting storage picks"
    range_start = 1
    range_end = 15
    default = 5

class ShadeSliverTotal(Range):
    """Total Shade Slivers placed in the world. Clamped up to Shade Slivers required."""
    display_name = "Shade sliver total"
    range_start = 1
    range_end = 30
    default = 10

class ShadeSliverRequired(Range):
    """Shade Slivers needed to win when Victory goal = Shade Slivers."""
    display_name = "Shade slivers required"
    range_start = 1
    range_end = 30
    default = 7

class TrapFillPercentage(Range):
    """Share of the filler pool replaced by comical traps. Traps are lighthearted visual gags, never gameplay hindrances; all implemented traps are always enabled when this is above 0."""
    display_name = "Trap fill percentage"
    range_start = 0
    range_end = 100
    default = 15

@dataclass
class ChronoArkOptions(PerGameCommonOptions):
    goal: Goal
    boss_type: BossType
    boss_kills_required: BossKillsRequired
    shop_checks: ShopChecks
    twilight_sunset_dlc: TwilightSunsetDLC
    high_roller_dlc: HighRollerDLC
    starting_investigator_1: StartingInvestigator1
    starting_investigator_2: StartingInvestigator2
    starting_storage_picks: StartingStoragePicks
    friendship_max_tier: FriendshipMaxTier
    shade_sliver_total: ShadeSliverTotal
    shade_sliver_required: ShadeSliverRequired
    trap_fill_percentage: TrapFillPercentage