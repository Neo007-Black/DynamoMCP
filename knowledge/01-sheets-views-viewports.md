# Sheets, views and viewports

## Renumber sheets / page numbers
- Get sheets from the selection or all sheets; sort by current sheet number (natural sort, so 2 comes before 10).
- Build new numbers from prefix + running index, padded (e.g. 001) with String.PadLeft.
- Page numbers are usually a separate sheet parameter: set both in one pass, and set the issue date
  (DateTime.Today formatted) when asked.
- Sheet numbers must be unique: renumber in two passes (first to temporary values, then to final) to avoid
  clashes with numbers still in use.

## Duplicate and rename views
- Collect views by type (floor plan, section, 3D…) or selection.
- Renaming supports prefix/suffix and find/replace; show a before/after report first.
- Duplicate with or without detailing as the person chooses; names must be unique, so append a counter if needed.

## Place views or legends on sheets
- One view per sheet, or one legend on many sheets. Legends can be placed on many sheets; ordinary views only on one.
- Position by the sheet's title block: compute a point (e.g. bottom-right corner offset) or reuse the box
  centre of an existing viewport. Offer a "delete placed legends" branch.

## Align viewports
- Read each viewport's box centre; align by X, by Y, or to the top/bottom/left/right edge of the group,
  or to a reference viewport. Set the new box centre.

## Title blocks and revisions
- Find sheets whose title block type is wrong and swap the type; report which sheets changed.
- Revisions: list revisions with their properties; toggle "show" (cloud and tag visibility) per revision;
  build revision schedules from the same data.
