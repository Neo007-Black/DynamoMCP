# Python node patterns

Use Python only when built-in nodes and packages can't do it, or when the person asks for Python.

## Skeleton
- Import the Revit API and Dynamo services (RevitServices DocumentManager, TransactionManager, RevitNodes).
- doc = DocumentManager.Instance.CurrentDBDocument
- Unwrap inputs: UnwrapElement(IN[0]); accept a single item or a list (wrap a single item in a list).
- Wrap every model change in TransactionManager.Instance.EnsureInTransaction(doc) ... TransactionTaskDone().
- Return results (and a report of failures) through OUT.

## Habits
- Comment the purpose at the top; keep one job per node.
- Lengths: Revit API uses feet (mm / 304.8); angles in radians.
- Catch errors per element and collect messages instead of stopping at the first failure.
- Collect elements with FilteredElementCollector (OfCategory / OfClass, WhereElementIsNotElementType).
- For simple messages, a Windows Forms MessageBox is fine; for real input forms prefer a form package.
- Create folders with os.makedirs(path) when exporting.
