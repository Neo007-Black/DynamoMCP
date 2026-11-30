# Rooms and areas

## Move rooms and tags to the centre
- Rooms: move the room location point to the centre of its boundary; tags: move each tag to its room's
  location. Filter by level or by the selected tags.

## Copy rooms to another phase
- Read rooms of the source phase (name, number, level, location point), create rooms at the same points in
  the target phase, then copy writable instance parameters (skip read-only ones).

## Delete rooms by phase / clean up
- Filter by phase, then delete; report the count. Also find "not placed" or "not enclosed" rooms and areas
  (area = 0) and offer to delete them.

## Room boundary lines (also from a linked model)
- Get room boundaries (choose finish face or centre), join segments, create room separation lines or model/
  detail lines; for links, transform the boundary curves by the link instance transform.
- Line styles can be created per room (one style per name) when colours per room are wanted.

## Area plans
- Recreate area boundaries from room boundaries or from existing lines on the area plan's sketch plane.
- Draw an area boundary from keyed-in dimensions (width x length at a point).
- Clean areas: delete areas not placed, areas of the wrong area scheme, and boundary lines that no longer
  bound anything. Filter by scheme name first.
