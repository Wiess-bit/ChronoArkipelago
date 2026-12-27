from __future__ import annotations

from typing import ClassVar, Dict, List, Tuple

from BaseClasses import Entrance, Item, ItemClassification, Location, Region
from worlds.AutoWorld import World

from . import items as _items
from . import locations as _locations
from . import item_tags as _item_tags
from .options import ChronoArkOptions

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

    _placed_locations: List[str]
    _placed_pool_slot_names: List[str]
    _resolved_starting_investigator: str

    def create_item(self, name: str) -> Item:
        return Item(name, _items.item_classifications[name], _items.item_ids[name], self.player)

    def create_items(self):
        dlc_enabled = {
            _items.DLC_HIGH_ROLLER: bool(self.options.high_roller_dlc),
            _items.DLC_SUMMER_TWILIGHT: bool(self.options.twilight_sunset_dlc),
        }
        filler = sorted(
            name for name in _items.item_names
            if _item_tags.TAG_JUNK not in _items.tags_by_ap_name.get(name, frozenset())
            and dlc_enabled.get(_items.dlc_of_key(name) or "", True)
        )

        start = int(self.options.starting_investigator)
        if start < 0:
            start = self.random.randrange(len(_items.investigator_names))
        self._resolved_starting_investigator = _items.investigator_names[start]
        start_name = f"Character Data: {_items.character_display_name(self._resolved_starting_investigator)}"
        self.multiworld.push_precollected(self.create_item(start_name))
        if start_name in filler:
            filler.remove(start_name)

        n_locations = len(self.multiworld.get_locations(self.player))
        i = 0
        while len(filler) < n_locations:
            filler.append(filler[i % len(filler)])
            i += 1
        for name in filler[:n_locations]:
            self.multiworld.itempool.append(self.create_item(name))

    def create_regions(self):
        include_dlc = {
            _items.DLC_HIGH_ROLLER: bool(self.options.high_roller_dlc),
            _items.DLC_SUMMER_TWILIGHT: bool(self.options.twilight_sunset_dlc),
        }
        bosses = _locations.filter_dlc_locations(_locations.boss_queue_names, include_dlc)
        victory = sorted(_locations.victory_location_ids)
        pool_keys = _locations.filter_pool_slot_keys(_locations._item_pool_keys, include_dlc)
        n_rewards = min(int(self.options.item_reward_count), len(pool_keys))
        reward_names = _locations.pool_slot_names(n_rewards)

        self._placed_locations = bosses + victory
        self._placed_pool_slot_names = reward_names

        menu = Region("Menu", self.player, self.multiworld)
        for region_name in ("Bosses", "Victory", "Item Rewards"):
            menu.exits.append(Entrance(self.player, region_name, menu))
        if bool(self.options.shop_checks):
            menu.exits.append(Entrance(self.player, "Shop Checks", menu))
        if int(self.options.friendship_max_tier) >= 1:
            menu.exits.append(Entrance(self.player, "Friendship", menu))
        self.multiworld.regions.append(menu)

        def add_region(region_name: str, names, ids, lock: bool = False) -> None:
            if not names:
                return
            region = Region(region_name, self.player, self.multiworld)
            self.multiworld.regions.append(region)
            self.multiworld.get_entrance(region_name, self.player).connect(region)
            for name in names:
                loc = Location(self.player, name, ids[name], region)
                if lock:
                    loc.place_locked_item(
                        Item(name, ItemClassification.progression, ids[name], self.player))
                region.locations.append(loc)

        add_region("Bosses", bosses, _locations.location_ids)
        add_region("Victory", victory, _locations.victory_location_ids, lock=True)
        add_region("Item Rewards", reward_names, _locations.item_pool_slot_ids)

        if bool(self.options.shop_checks):
            add_region("Shop Checks",
                      _locations.shop_check_names(), _locations.shop_check_location_ids)

        friendship_names: List[str] = []
        for tier in range(1, int(self.options.friendship_max_tier) + 1):
            for key in _items.investigator_names:
                friendship_names.append(_items.friendship_item_name(tier, key))

        if friendship_names:
            friendship = Region("Friendship", self.player, self.multiworld)
            self.multiworld.regions.append(friendship)
            self.multiworld.get_entrance("Friendship", self.player).connect(friendship)
            for name in friendship_names:
                loc_id = _friendship_name_to_id[name]
                loc = Location(self.player, name, loc_id, friendship)
                loc.place_locked_item(Item(name, ItemClassification.progression, loc_id, self.player))
                friendship.locations.append(loc)

    def set_rules(self):
        goal = int(self.options.goal)
        victory_name = _locations.victory_goal_names[goal]
        self.multiworld.completion_condition[self.player] = \
            lambda state: state.has(victory_name, self.player)

    def fill_slot_data(self):
        friendship_locations: Dict[str, Dict[str, int]] = {}
        for tier in range(1, int(self.options.friendship_max_tier) + 1):
            tier_ids = _locations.friendship_location_ids(tier, _items._character_keys)
            friendship_locations[str(tier)] = {
                key: loc_id for key, loc_id in sorted(tier_ids.items())
            }

        return {
            "goal": int(self.options.goal),
            "victory_location_name": _locations.victory_goal_names[int(self.options.goal)],
            "shop_checks": bool(self.options.shop_checks),
            "item_pool_slot_ids": [
                _locations.item_pool_slot_ids[name]
                for name in self._placed_pool_slot_names
            ],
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
