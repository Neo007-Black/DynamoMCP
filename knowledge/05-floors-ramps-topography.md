# Floors, ramps, slopes and topography

## Sloped ramps / curved ramps
- From two edges (or a path curve) and the level difference, compute the length and gradient; check the
  gradient against the limit before changing anything.
- Divide the path into points at equal spacing and give each point an elevation by linear interpolation,
  then modify the floor's sub-elements (points) or build the ramp from them. Handle arcs and lines separately.
- Ramp symbol lines: take the top face's perimeter, keep the sloped edges, divide and draw the arrow/lines
  as model or detail lines and group them.

## Points under floors / topography
- To set topo points under paths or floors: divide curves at equal chord length, project the points onto the
  floor (bottom face) and export X, Y, Z to CSV, or delete topo points that lie under floors.
- Sub-regions to floors: read each sub-region boundary and create a floor of the chosen type at the topo height.

## Things on slopes
- Place families (trees, columns, fence posts) on topography or sloped floors: project points vertically onto
  the surface (ray or Point.Project along -Z), then place at the projected point; offset from the base level as needed.
- Fences: divide the path at a maximum spacing, project to the ground, place posts, and connect panels between them.
- Roofs on sloped footpaths and parapet heights: measure the vertical distance from the element to the surface above/below.
