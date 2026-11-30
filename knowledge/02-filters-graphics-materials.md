# Filters, graphics and materials

## View filters from a table (Excel/CSV)
- Each row: filter name, category, parameter, rule (equals, contains, greater…), value, colour, fill pattern.
- Steps: read the table -> create (or reuse) parameter filters with rules -> add them to the chosen views or
  view templates -> set overrides (projection/cut colour, fill pattern by name, line weight).
- Include a "delete filters" branch that removes filters created by this script.
- Colours: parse "R,G,B" text into numbers; look up fill patterns by name (solid fill is common).

## Schedule filters
- Make sure the field exists in the schedule (add it if missing), then add a schedule filter on that field;
  count existing filters first, as schedules allow a limited number.

## Presentation / VR materials
- Swap materials on elements by category for presentation or VR models; keep a mapping table (old -> new).
- "Remove paint": remove painted faces from walls, columns, structural framing and floors (Python using
  Document.RemovePaint on each face) before swapping materials.
