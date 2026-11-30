# Grids, levels and dimensions

## Renumber grids
- Split grids into vertical and horizontal by direction of the grid curve.
- Sort vertical grids left to right (start point X) and number them 1, 2, 3…; sort horizontal grids bottom
  to top (Y) and letter them A, B, C… skipping I and O, then AA, AB… after Z.
- Rename in two passes (temporary names first) because grid names must be unique.

## Dimension grids and levels
- Select the grids (or levels), draw a temporary detail line across them in the active view, build a
  dimension from the references, then delete the helper line.

## 2D / 3D extents in views
- Switch grid and level ends between model (3D) and view-specific (2D) extents for a list of views
  (Revit API: SetDatumExtentType on both ends). Useful before adjusting grid heads view by view.
