# Coordinates and survey data

- Survey data (Easting/Northing) usually arrives in metres from Excel/CSV: convert to millimetres.
- Convert between shared (survey) coordinates and Revit internal coordinates using the project base /
  survey point and the angle to true north; rotate points about the origin by that angle and translate.
- Draw boundary lines from a coordinate table: points -> closed polycurve -> model lines with a chosen line
  style; optionally group them.
- The reverse: read the location of placed families (e.g. boundary markers) and write their Easting/Northing
  into parameters, rounded as required.
