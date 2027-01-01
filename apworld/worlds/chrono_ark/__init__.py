from __future__ import annotations

from typing import ClassVar, Dict, List, Tuple

from BaseClasses import Entrance, Item, ItemClassification, Location, Region
from Options import OptionGroup
from worlds.AutoWorld import World

from . import items as _items
from . import locations as _locations
from . import item_tags as _item_tags
from . import regions as _regions
from . import rules as _rules
from . import traps as _traps
from .options import (
    BossKillsRequired,
    BossType,
    ChronoArkOptions,
    FriendshipMaxTier,
    Goal,
    HighRollerDLC,
    ShadeSliverRequired,
    ShadeSliverTotal,
    ShopChecks,
    StartingInvestigator1,
    StartingInvestigator2,
    StartingStoragePicks,
    TrapFillPercentage,
    TwilightSunsetDLC,
)

# Every item reward location stays active; the full pool count is fixed internally.
_N_ITEM_REWARD_LOCATIONS = 324

_friendship_item_ids: Dict[str, int] = {}
for _tier in (1, 2, 3, 4):
    _friendship_item_ids.update(_locations.friendship_location_ids(_tier, _items._character_keys))

_friendship_name_to_id: Dict[str, int] = {}
for _tier in (1, 2, 3, 4):
    for _key, _id in _locations.friendship_location_ids(_tier, _items._character_keys).items():
        _friendship_name_to_id[_items.friendship_item_name(_tier, _key)] = _id

class ChronoArkWorld(World):
    game: ClassVar[str] = "Chrono Ark"
    options_dataclass = ChronoArkOptions
    item_name_to_id: ClassVar[Dict[str, int]] = {
        **_items.item_ids,
        **_traps.FILLER_ITEMS,
        **_traps.TRAP_ITEMS,
        **_friendship_name_to_id,
        **dict(_locations.victory_location_ids),
    }
    location_name_to_id: ClassVar[Dict[str, int]] = {
        **_locations.all_location_ids,
        **_locations.victory_location_ids,
        **_locations.item_pool_slot_ids,
        **_friendship_name_to_id,
    }
    required_client_version: ClassVar[Tuple[int, int, int]] = (0, 1, 0)
    item_name_groups: ClassVar[Dict[str, frozenset]] = {
        _items.investigator_group_name(): frozenset(_items.character_data_item_names()),
    }

    option_groups: ClassVar[List[OptionGroup]] = [
        OptionGroup("Game Options", [Goal, BossType, BossKillsRequired, ShadeSliverTotal, ShadeSliverRequired]),
        OptionGroup("Starting Options", [StartingInvestigator1, StartingInvestigator2, TwilightSunsetDLC, HighRollerDLC]),
        OptionGroup("Check & Pool Options", [ShopChecks, StartingStoragePicks, FriendshipMaxTier]),
        OptionGroup("Traps", [TrapFillPercentage]),
    ]

    _placed_locations: List[str]
    _placed_pool_slot_names: List[str]
    _resolved_starting_investigator: str
    _resolved_starting_investigators: List[str]
    _early_investigator_item: str
    _stage_plan: Dict[int, List[str]]

    def generate_early(self):
        total = int(self.options.shade_sliver_total)
        required = int(self.options.shade_sliver_required)
        if required > total:
            self.options.shade_sliver_required = total
        if required < 1:
            self.options.shade_sliver_required = 1
        self._resolved_starting_investigators = self._resolve_starting_investigators()
        self._resolved_starting_investigator = self._resolved_starting_investigators[0]

    def _resolve_starting_investigators(self) -> List[str]:
        keys = list(_items._character_keys)
        helia_key, selena_key = _items._TW_KEYS
        v1 = int(self.options.starting_investigator_1)
        v2 = int(self.options.starting_investigator_2)
        first = keys[v1 - 1] if v1 >= 1 else self.random.choice(keys)
        if v2 == 1:
            second = None
        elif v2 >= 2:
            second = keys[v2 - 2]
        else:
            second = self.random.choice(keys)
        if second is not None:
            if first == helia_key and second != selena_key:
                second = selena_key
            elif first == selena_key and second != helia_key:
                second = helia_key
            elif second == helia_key and first != selena_key:
                first = selena_key
            elif second == selena_key and first != helia_key:
                first = helia_key
            elif second == first:
                candidates = [key for key in keys if key != first]
                second = self.random.choice(candidates)
        return [first] if second is None else [first, second]

    def create_item(self, name: str) -> Item:
        return Item(name, _items.item_classifications[name], _items.item_ids[name], self.player)

    def create_items(self):
        dlc_enabled = {
            _items.DLC_HIGH_ROLLER: bool(self.options.high_roller_dlc),
            _items.DLC_SUMMER_TWILIGHT: bool(self.options.twilight_sunset_dlc),
        }
        rotation_excluded = _traps.FILLER_NAMES + _traps.TRAP_ITEM_NAMES
        base = sorted(
            name for name in _items.item_names
            if name not in rotation_excluded
            and _item_tags.TAG_JUNK not in _items.tags_by_ap_name.get(name, frozenset())
            and dlc_enabled.get(_items.dlc_of_key(name) or "", True)
        )

        if not getattr(self, "_resolved_starting_investigators", None):
            self._resolved_starting_investigators = [
                _items.investigator_names[self.random.randrange(len(_items.investigator_names))]
            ]
        start_item_names = []
        for key in self._resolved_starting_investigators:
            item_name = _items.character_data_item_name(key)
            if item_name not in start_item_names:
                start_item_names.append(item_name)
        for item_name in start_item_names:
            self.multiworld.push_precollected(self.create_item(item_name))

        character_data_names = [name for name in base if _items.is_character_data_item(name)]
        repeatable = [name for name in base if not _items.is_character_data_item(name)]
        character_data_names = [name for name in character_data_names if name not in start_item_names]

        goal = int(self.options.goal)
        if goal != _locations.GOAL_SHADE_SLIVER:
            repeatable = [name for name in repeatable if name != _regions.SHADE_SLIVER_ITEM]

        special: List[str] = []
        if goal == _locations.GOAL_SHADE_SLIVER:
            special.extend([_regions.SHADE_SLIVER_ITEM] * int(self.options.shade_sliver_total))

        unfilled = [
            loc for loc in self.multiworld.get_locations(self.player)
            if loc.item is None and not loc.locked
        ]
        n_locations = len(unfilled)

        quota = _traps.filler_quota_for(n_locations)
        filler_names = _traps.build_filler_pool(quota, self.random)

        pool = list(special) + list(character_data_names) + filler_names
        cycle_source = repeatable if repeatable else list(_traps.FILLER_NAMES)
        i = 0
        while len(pool) < n_locations:
            pool.append(cycle_source[i % len(cycle_source)])
            i += 1

        protect = frozenset(special) | frozenset(character_data_names)
        pool = _traps.apply_traps_to_pool(pool, self.options, self.random, protect)
        for name in pool:
            self.multiworld.itempool.append(self.create_item(name))

        self._register_early_investigator(start_item_names)

    def _register_early_investigator(self, start_item_names: List[str]) -> None:
        excluded = set(start_item_names)
        candidates = sorted({
            _items.character_data_item_name(key)
            for key in _items.investigator_names
            if _items.character_data_item_name(key) not in excluded
        })
        if not candidates:
            return
        self._early_investigator_item = self.random.choice(candidates)
        self.multiworld.early_items[self.player][self._early_investigator_item] = 1

    @staticmethod
    def _stage_number_of_region(region_name: str) -> int:
        try:
            return _regions.STAGE_REGION_NAMES.index(region_name) + 1
        except ValueError:
            return 0

    def create_regions(self):
        include_dlc = {
            _items.DLC_HIGH_ROLLER: bool(self.options.high_roller_dlc),
            _items.DLC_SUMMER_TWILIGHT: bool(self.options.twilight_sunset_dlc),
        }
        bosses = _locations.filter_dlc_locations(_locations.boss_queue_names, include_dlc)
        goal = int(self.options.goal)
        victory_name = _locations.victory_name_for_seed(goal, int(self.options.boss_type))
        n_rewards = _N_ITEM_REWARD_LOCATIONS
        self._stage_plan = _regions.pool_slot_stage_plan(n_rewards)

        self._placed_locations = sorted(bosses) + [victory_name]
        self._placed_pool_slot_names = [
            name for stage in range(1, _regions.STAGE_COUNT + 1)
            for name in self._stage_plan[stage]
        ]

        menu = Region("Menu", self.player, self.multiworld)
        region_names = list(_regions.STAGE_REGION_NAMES) + ["Victory"]
        if bool(self.options.shop_checks):
            region_names.append("Shop Checks")
        if int(self.options.friendship_max_tier) >= 1:
            region_names.append("Friendship")
        for region_name in region_names:
            entrance = Entrance(self.player, region_name, menu)
            stage = self._stage_number_of_region(region_name)
            if stage:
                entrance.access_rule = _rules.investigator_count_rule(
                    self.player, _items.investigator_group_name(),
                    _regions.stage_min_investigators(stage))
            menu.exits.append(entrance)
        self.multiworld.regions.append(menu)

        def add_region(region_name: str, names, ids, lock: bool = False) -> None:
            region = Region(region_name, self.player, self.multiworld)
            self.multiworld.regions.append(region)
            self.multiworld.get_entrance(region_name, self.player).connect(region)
            for name in names:
                loc = Location(self.player, name, ids[name], region)
                if lock:
                    loc.place_locked_item(
                        Item(name, ItemClassification.progression, ids[name], self.player))
                region.locations.append(loc)

        bosses_by_stage: Dict[int, List[str]] = {stage: [] for stage in range(1, 6)}
        for queue_name in bosses:
            bosses_by_stage[_locations.boss_queue_stage[queue_name]].append(queue_name)

        for stage in range(1, _regions.STAGE_COUNT + 1):
            names = sorted(bosses_by_stage[stage]) + self._stage_plan[stage]
            add_region(_regions.stage_region_name(stage), names,
                       {**_locations.location_ids, **_locations.item_pool_slot_ids})

        add_region("Victory", [victory_name], _locations.victory_location_ids, lock=True)

        if bool(self.options.shop_checks):
            add_region("Shop Checks",
                      _locations.shop_check_names(), _locations.shop_check_location_ids)

        friendship_names: List[Tuple[int, str, str]] = []
        for tier in range(1, int(self.options.friendship_max_tier) + 1):
            for key in _items.investigator_names:
                friendship_names.append(
                    (tier, _items.character_data_item_name(key),
                     _items.friendship_item_name(tier, key)))

        if friendship_names:
            friendship = Region("Friendship", self.player, self.multiworld)
            self.multiworld.regions.append(friendship)
            self.multiworld.get_entrance("Friendship", self.player).connect(friendship)
            for tier, character_item, name in friendship_names:
                loc_id = _friendship_name_to_id[name]
                loc = Location(self.player, name, loc_id, friendship)
                loc.place_locked_item(Item(name, ItemClassification.progression, loc_id, self.player))
                loc.access_rule = _rules.friendship_access_rule(
                    self.player, _items.investigator_group_name(),
                    _regions.friendship_min_investigators(tier), character_item)
                friendship.locations.append(loc)

    def set_rules(self):
        goal = int(self.options.goal)
        victory_name = _locations.victory_name_for_seed(goal, int(self.options.boss_type))
        self.multiworld.completion_condition[self.player] = \
            lambda state: state.has(victory_name, self.player)
        victory_loc = self.multiworld.get_location(victory_name, self.player)
        victory_loc.access_rule = _rules.victory_access_rule(
            goal, int(self.options.shade_sliver_required), _regions.SHADE_SLIVER_ITEM, self.player)

    def fill_slot_data(self):
        goal = int(self.options.goal)
        target_boss_value = int(self.options.boss_type)
        if goal == _locations.GOAL_SHADE_SLIVER:
            target_boss_value = 2
        target_boss_token = ("forgotten_king", "program_master", "azar")[target_boss_value]
        shade_total = int(self.options.shade_sliver_total) if goal == _locations.GOAL_SHADE_SLIVER else 0
        shade_required = int(self.options.shade_sliver_required) if goal == _locations.GOAL_SHADE_SLIVER else 0

        friendship_locations: Dict[str, Dict[str, int]] = {}
        for tier in range(1, int(self.options.friendship_max_tier) + 1):
            tier_ids = _locations.friendship_location_ids(tier, _items._character_keys)
            friendship_locations[str(tier)] = {
                key: loc_id for key, loc_id in sorted(tier_ids.items())
            }

        pool_ids = [
            _locations.item_pool_slot_ids[name]
            for name in self._placed_pool_slot_names
        ]

        boss_kills_required = max(1, min(50, int(self.options.boss_kills_required)))
        starting_investigators = [
            _items.character_display_name(key) for key in self._resolved_starting_investigators
        ]

        return {
            "goal": goal,
            "boss_type": target_boss_token,
            "target_boss": target_boss_token,
            "boss_kills_required": boss_kills_required,
            "starting_investigators": starting_investigators,
            "victory_location_name": _locations.victory_name_for_seed(goal, target_boss_value),
            "shade_sliver_total": shade_total,
            "shade_sliver_required": shade_required,
            "pool_slot_ids": pool_ids,
            "item_pool_slot_ids": pool_ids,
            "shop_checks": bool(self.options.shop_checks),
            "twilight_sunset_dlc": bool(self.options.twilight_sunset_dlc),
            "high_roller_dlc": bool(self.options.high_roller_dlc),
            "starting_investigator": _items.character_display_name(self._resolved_starting_investigator),
            "starting_storage_picks": int(self.options.starting_storage_picks),
            "friendship_max_tier": int(self.options.friendship_max_tier),
            "friendship_locations": friendship_locations,
            "randomized_item_keys": _items.randomized_item_keys(),
            "lab_skill_keys": self.random.sample(_items.lab_skill_keys, len(_items.lab_skill_keys)),
            "lab_skill_keys_lucy": sorted(_items.lab_skill_keys_lucy),
            "lab_skill_keys_public": sorted(_items.lab_skill_keys_public),
        }