# How to use this library (read first)

General guidance distilled from a working Revit/Dynamo script library (about 100 production scripts for
architecture and site work). It describes *approaches*, not exact graphs. Use it to choose a sensible plan,
then build with the person's rules (built-in nodes first, then a package, then Python).

## House style seen across the scripts
- **One switch to run.** Changes to the model are behind a single Boolean "Run" toggle so the graph can be
  opened and inspected safely. Default it to False.
- **Inputs first, in a form when there are several.** Simple scripts use titled Number/String/Boolean inputs on
  the left. Scripts for other people collect inputs in one pop-up form (dropdowns, text boxes, list views,
  radio buttons, file pickers) before anything runs.
- **Groups per step, titled in capitals:** e.g. INPUT, GET ELEMENTS, CHECK, CREATE, SET PARAMETER, DELETE.
- **Check before change.** A CHECK / REPORT step lists what will be changed (counts, names, a Watch) so the
  person can verify, then the change step runs.
- **Separate "create" and "delete/clean up" branches,** each with its own toggle, so a script can undo its
  own output (e.g. delete the legends or lines it placed earlier).
- **Millimetres** for lengths; convert metres explicitly when data comes from survey or Excel (x 1000).
  Python using the Revit API works in feet: divide mm by 304.8.
- **Reports at the end:** a message or Watch telling what was changed, and what was skipped and why.

## Packages the library leans on (only when built-in nodes don't cover it)
Clockwork, Rhythm, Data-Shapes (forms), archi-lab, Springs, SteamNodes, bimorphNodes (clash/intersection),
Genius Loci (links, areas). Prefer built-in nodes whenever they can do the job.

## Topics
- 01 Sheets, views and viewports
- 02 Filters, graphics and materials
- 03 Rooms and areas
- 04 Grids, levels and dimensions
- 05 Floors, ramps, slopes and topography
- 06 Placing and editing elements
- 07 Coordinates and survey data
- 08 Schedules, parameters and data exchange
- 09 Python node patterns
