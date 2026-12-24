"""The authored Masterkey parts. Dimensions come from assets_src/reference and the 870 nodes.

Scale of the side photo: the 240 mm barrel spans 985 px, so 1 px = 0.244 mm.
Each part's origin sits on the 870 node it attaches to.
"""
from __future__ import annotations

import math

from .common import ANODIZED, METAL, POLYMER, add_node, extrude_x, extrude_y, finish_mesh, lathe, loft, merge, new_scene

# Forend, measured from the photo: 105 mm long, 39 mm wide, 34 mm behind the muzzle.
# The 870 mod_handguard node is 22 mm behind the muzzle and the forend must sit behind it.
FOREND_LENGTH = 105.0
FOREND_RADIUS = 20.5
FOREND_GROOVE = 19.0
FOREND_BORE = 17.6
FOREND_OFFSET = 12.0  # front of the forend, behind the mod_handguard node
FOREND_RIBS = 11
RING_Y = 106.55  # ring centre, behind the mod_magazine node
RING_THICKNESS = 20.0
RING_BARREL_Z = 33.2  # barrel axis above the tube axis
RING_BARREL_RADIUS = 15.5  # barrel radius 11.8
RING_TUBE_RADIUS = 17.5  # tube radius 13.2
HOOK_HALF_WIDTH = 7.0
# Side profile (y from the ring centre, z from the tube axis). The tip points at the muzzle.
HOOK_PROFILE = [(-9.0, -14.0), (9.0, -14.0), (8.0, -30.0), (3.0, -37.0), (-4.0, -40.0), (-13.0, -41.0),
                (-14.0, -37.0), (-7.0, -35.0), (-3.0, -30.0), (-5.0, -22.0)]
ADAPTER_TOP = 2.0  # leaves about 6 mm between the bracket and the barrel, as in the photo


def bracket_adapter() -> str:
    """Spacer between the 870 receiver top and the bracket. Its top is mk_mount_point."""
    collection = new_scene()
    # Side profile (y, z): flat on the receiver top, then following its rear slope.
    profile = [(-66.0, -2.0), (-66.0, ADAPTER_TOP), (118.0, ADAPTER_TOP), (118.0, -13.0), (85.0, -2.0)]
    obj = finish_mesh(extrude_x(profile, 15.0), "mk_bracket_adapter", collection, ANODIZED)
    add_node("mk_mount_point", collection, obj, (0, 0, ADAPTER_TOP))
    return "mk_bracket_adapter"


def forend() -> str:
    """Ribbed pump grip around the magazine tube."""
    collection = new_scene()
    front, length = FOREND_OFFSET, FOREND_LENGTH
    pitch = length / FOREND_RIBS
    outer = [(FOREND_RADIUS - 1.0, front), (FOREND_RADIUS, front + 1.5)]
    for rib in range(FOREND_RIBS):
        y = front + rib * pitch
        if rib:
            outer += [(FOREND_GROOVE, y - 0.7), (FOREND_GROOVE, y + 0.7), (FOREND_RADIUS, y + 1.5)]
        outer.append((FOREND_RADIUS, y + pitch - 1.5))
    outer.append((FOREND_RADIUS - 1.0, front + length))
    profile = [*outer, (FOREND_BORE, front + length), (FOREND_BORE, front)]
    obj = finish_mesh(lathe(profile), "mk_forend", collection, POLYMER)
    add_node("mk_forend_attach", collection, obj, (0, 0, 0))
    return "mk_forend"


def rear_cap() -> str:
    """Rounded end that replaces the stock interface."""
    collection = new_scene()
    sections = [
        (-6.0, 16.5, 26.0, -26.0, 3.0),
        (3.0, 16.5, 22.0, -26.0, 3.0),
        (10.0, 15.5, 16.0, -25.0, 2.8),
        (15.0, 13.0, 9.0, -22.0, 2.5),
        (18.0, 8.0, 1.0, -15.0, 2.2),
    ]
    obj = finish_mesh(loft(sections), "mk_rear_cap", collection, METAL)
    add_node("mk_rear_cap_attach", collection, obj, (0, 0, 0))
    return "mk_rear_cap"


def muzzle_ring() -> str:
    """Ring joining the barrel and magazine tube, with the finger hook below it.

    The origin is the 870 mod_magazine node, on the tube axis. From the side photo: the ring
    is 20 mm thick, its centre 24 mm behind the muzzle, and the hook reaches 41 mm below
    the tube axis. The barrel and tube pass through it, so it has no bores.
    """
    collection = new_scene()
    y0, y1 = RING_Y - RING_THICKNESS / 2, RING_Y + RING_THICKNESS / 2
    outline = [(RING_BARREL_RADIUS * math.cos(math.pi * s / 16), RING_BARREL_Z + RING_BARREL_RADIUS * math.sin(math.pi * s / 16))
               for s in range(17)]
    outline += [(RING_TUBE_RADIUS * math.cos(math.pi * s / 16), RING_TUBE_RADIUS * math.sin(math.pi * s / 16))
                for s in range(16, 33)][:-1]
    hook = [(RING_Y + y, z) for y, z in HOOK_PROFILE]
    obj = finish_mesh(merge(extrude_y(outline, y0, y1), extrude_x(hook, HOOK_HALF_WIDTH)), "mk_muzzle_ring", collection, METAL)
    add_node("mk_muzzle_ring_attach", collection, obj, (0, 0, 0))
    return "mk_muzzle_ring"


PARTS = {"bracket_adapter": bracket_adapter, "forend": forend, "rear_cap": rear_cap, "muzzle_ring": muzzle_ring}
