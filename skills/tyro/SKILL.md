---
name: "tyro"
description: "Build or fix pyRevit tools and Dynamo Python nodes with version-safe Revit APIs, a Sunset WPF theme, a Dynamo Run toggle, and clipboard error reports."
---

# TYRO - Revit tool builder

Use whenever someone asks for a new Revit tool (pyRevit button or Dynamo Python node), asks to change one, or pastes an error from one.

## 1. Steps in order
1. Ask: **pyRevit or Dynamo Python?** (skip if already said)
2. Ask: **Revit version(s)**. Write version-safe code either way.
3. For pyRevit, ask for the user's `*.extension` folder, panel, and tool name. If they have no extension, explain how to create `MyTools.extension\MyTools.tab\Tools.panel\`, register the directory containing the extension under pyRevit > Settings > Custom Extension Directories, and reload pyRevit.
4. Read project docs if any, and **verify every Revit API member you are not sure of online** (help.autodesk.com Revit API reference / rvtdocs.com). Say what you checked.
5. Every tool: errors produce a report that is **auto-copied to the clipboard**.
6. Every pyRevit tool has a **WPF form** with the shared Sunset theme. Every Dynamo node has a **Run** Boolean as `IN[0]`.
7. Every tool gets a **hand-drawn icon** (pyRevit: icon.png + icon.dark.png).

## 2. How to work
- **Teach mode (default)**: build in small steps and explain each in 2-3 sentences before moving on:
  1. the window (`ui.xaml` + a script that only opens it), or for Dynamo the Run toggle + inputs/outputs
  2. the Revit logic (collect elements, change them in one transaction)
  3. error handling and remembered settings
  4. `bundle.yaml` and the icon
  If the user says "just give me the whole tool" / "fast", deliver all files at once.
- **Explain-error mode**: when an error is pasted, do not ask questions. Give one plain sentence on why it happened (which line, what Revit/Python expected), then the fix, redeployed or as the updated file.
- No pyRevit output window on success: results go only to the form's status bar (`txt_status`). The output window is used only by `report_error()`.
- IronPython 2.7 safe everywhere: no f-strings, no print statements, `.format()` only.
- Never copy helper functions into a pyRevit script.py: import them from `lib/mytools_utils.py`. If a helper is missing, add it there.

## 3. Folder layout (pyRevit)
```
<extension>.extension\
  lib\mytools_theme.py      (apply_theme / toggle_theme)
  lib\mytools_utils.py      (errors, clipboard, version-safe API helpers)
  lib\Theme.xaml            (Sunset light)
  lib\ThemeDark.xaml        (Sunset dark, same keys)
  <Tab>.tab\<Panel>.panel\<ToolName>.pushbutton\
      script.py  ui.xaml  bundle.yaml  icon.png  icon.dark.png
```
- New buttons or new lib files need **pyRevit > Reload**; edits to an existing script.py do not.
- `bundle.yaml` (every button):
```yaml
title: Tool Name
tooltip: One sentence on what the tool does and what to select first.
author: <author name>
min_revit_version: 2019
```

## 4. Version-safe API rules
- ElementId int: `eid_int()` (`.Value` 2024+, fallback `.IntegerValue`)
- Tag hosts: `tag.GetTaggedLocalElementIds()` (2022+), fallback `tag.TaggedLocalElementId` (older)
- Element/Type name: `get_name()`
- `ColorSelectionDialog`: only trust `SelectedColor` when `Show() == ItemSelectionDialogResult.Confirmed` (Cancel returns black)
- MEP system color: `MEPSystemType.LineColor` (check `.IsValid`); system type from `RBS_PIPING_SYSTEM_TYPE_PARAM` / `RBS_DUCT_SYSTEM_TYPE_PARAM`, `el.MEPSystem`, or `MEPModel.ConnectorManager` connectors
- Revit colors to hex: `color_hex()` (Color.Red/Green/Blue are `System.Byte`; without `int()` IronPython prints `#02X02X...`)
- Revit 2025+ is .NET 8: stick to WPF, XamlReader, pyRevit forms. Target the IronPython engine.

## 5. pyRevit templates

### script.py
```python
# -*- coding: utf-8 -*-
"""<What it does>.
Compatible: <Revit versions> (pyRevit, IronPython engine).
"""
import os
import clr
clr.AddReference("PresentationCore"); clr.AddReference("PresentationFramework"); clr.AddReference("WindowsBase")
from pyrevit import revit, forms, script
from mytools_theme import apply_theme, toggle_theme              # lib/
from mytools_utils import report_error, safe_for, eid_int, get_name, color_hex   # lib/
from Autodesk.Revit.Exceptions import OperationCanceledException

doc = revit.doc; uidoc = revit.uidoc; view = doc.ActiveView
TOOL = "ToolName"
XAML = os.path.join(os.path.dirname(__file__), "ui.xaml")
safe = safe_for(TOOL)            # decorator for every WPF event handler
cfg = script.get_config(TOOL)    # remembers last settings between runs

class ToolWindow(forms.WPFWindow):
    def __init__(self):
        forms.WPFWindow.__init__(self, XAML)
        apply_theme(self)
        self.txt_view.Text = "View: {}".format(view.Name)
        self.btn_apply.Click += self.on_apply     # hook events in code, not XAML
        self.btn_close.Click += self.on_close
        self.btn_theme.Click += self.on_theme

    @safe
    def on_apply(self, sender, e):
        with revit.Transaction("Tool Name"):
            pass
        self.txt_status.Text = "Done."

    @safe
    def on_theme(self, sender, e):
        name = toggle_theme(self)
        self.btn_theme.Content = "Light" if name == "dark" else "Dark"
        # re-render any rows built in code here

    @safe
    def on_close(self, sender, e):
        self.Close()

def main():
    ToolWindow().ShowDialog()

try:
    main()
except (OperationCanceledException, SystemExit):
    pass
except Exception:
    report_error(TOOL)
```
- Remember settings: on open read `cfg.get_option("scope", "view")` etc.; on Apply set `cfg.scope = value` then `script.save_config()`. Simple values only (str/int/bool, colors as "#RRGGBB").
- Rows built in code use `FindResource`, which does not follow a theme change: re-render them after `toggle_theme`.
- Picking in the model from a modal window: set a flag, `Close()`, run `PickObjects`, reopen a new window in a `while True` loop with a shared `state` dict.
- Rows built in code: wrap in `Border` (CornerRadius 6, alternate `self.FindResource("RowAlt")`); color buttons get `BorderBrush = FindResource("SwatchEdge")`.

### ui.xaml
```xml
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Tool Name" Width="620" Height="560" MinWidth="520" MinHeight="420"
        WindowStartupLocation="CenterScreen" ResizeMode="CanResizeWithGrip" ShowInTaskbar="False"
        Background="{DynamicResource WindowBg}" Foreground="{DynamicResource Text}"
        FontFamily="Segoe UI" FontSize="12">
  <Grid Margin="16,14,16,14">
    <Grid.RowDefinitions>
      <RowDefinition Height="Auto"/><RowDefinition Height="*"/>
      <RowDefinition Height="Auto"/><RowDefinition Height="Auto"/>
    </Grid.RowDefinitions>
    <StackPanel Grid.Row="0" Margin="0,0,0,12">
      <DockPanel>
        <Button x:Name="btn_theme" Content="Dark" DockPanel.Dock="Right" MinWidth="60" Padding="8,3"/>
        <TextBlock Text="Tool Name" FontSize="19" FontWeight="SemiBold"/>
      </DockPanel>
      <TextBlock x:Name="txt_view" Foreground="{DynamicResource TextMuted}" Margin="0,2,0,8"/>
      <Grid Height="5">
        <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/><ColumnDefinition/><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>
        <Rectangle Grid.Column="0" Fill="{DynamicResource SunYellow}"/>
        <Rectangle Grid.Column="1" Fill="{DynamicResource SunOrange}"/>
        <Rectangle Grid.Column="2" Fill="{DynamicResource SunRed}"/>
        <Rectangle Grid.Column="3" Fill="{DynamicResource SunAqua}"/>
        <Rectangle Grid.Column="4" Fill="{DynamicResource SunBlue}"/>
      </Grid>
    </StackPanel>
    <GroupBox Grid.Row="1" Header="Options"><StackPanel x:Name="sp_body"/></GroupBox>
    <DockPanel Grid.Row="2" LastChildFill="False" Margin="0,0,0,10">
      <Button x:Name="btn_close" Content="Close" DockPanel.Dock="Right"/>
      <Button x:Name="btn_apply" Content="Apply" DockPanel.Dock="Right" Style="{DynamicResource PrimaryButton}"/>
    </DockPanel>
    <Border Grid.Row="3" Background="{DynamicResource StatusBg}" CornerRadius="6" Padding="10,6">
      <TextBlock x:Name="txt_status" Text="Ready." Foreground="{DynamicResource StatusText}" TextWrapping="Wrap"/>
    </Border>
  </Grid>
</Window>
```
- Always `{DynamicResource ...}` (theme is merged after parse). No local `Window.Resources` styles.
- Button styles: default, `PrimaryButton` (blue, main action), `DangerButton` (red, clear/delete), `AccentButton` (yellow, reset/helper), `AquaButton` (pick/select in model).

## 6. Dynamo Python template (Run toggle always IN[0])
Works on IronPython 2.7 (Revit 2019 Dynamo) and CPython 3 (newer Dynamo).
```python
# Dynamo Python - <what it does>
# IN[0]: Run (Boolean node)   IN[1]: elements   IN[2..]: options
# OUT: result list, a "not started" message, or the error report (also copied to clipboard)
import clr, traceback
clr.AddReference("RevitAPI"); clr.AddReference("RevitServices"); clr.AddReference("RevitNodes")
from Autodesk.Revit.DB import *
from RevitServices.Persistence import DocumentManager
from RevitServices.Transactions import TransactionManager
import Revit
clr.ImportExtensions(Revit.Elements)

doc = DocumentManager.Instance.CurrentDBDocument
TOOL = "NodeName"

def copy_to_clipboard(text):
    try:
        clr.AddReference("System.Windows.Forms")
        from System.Windows.Forms import Clipboard
        Clipboard.SetText(text); return True
    except Exception:
        return False

def to_list(x):
    return x if isinstance(x, list) else [x]

def main(elems):
    TransactionManager.Instance.EnsureInTransaction(doc)
    result = []
    # ... work on elems ...
    TransactionManager.Instance.TransactionTaskDone()
    return result

if not IN[0]:
    OUT = "Set Run to True to start."
else:
    try:
        OUT = main([UnwrapElement(e) for e in to_list(IN[1])])
    except Exception:
        TransactionManager.Instance.ForceCloseTransaction()
        report = "[{}] ERROR | Revit {}\n{}".format(
            TOOL, doc.Application.VersionNumber, traceback.format_exc())
        copy_to_clipboard(report)
        OUT = report
```
- Every Dynamo node: connect a **Boolean** node to `IN[0]` named Run. Tell the user: set Run back to False after use, or switch Dynamo to Manual run mode, otherwise the node re-runs whenever inputs change.
- Always `UnwrapElement` inputs (Dynamo wraps Revit elements in its own objects); return Dynamo-friendly values.
- WPF form in Dynamo (only when the node needs user choices): pass the theme folder path as an input, load `ui.xaml` with `XamlReader.Parse`, merge Theme.xaml like `apply_theme`, `ShowDialog()`, hook events in code. Open it only when Run is True.

## 7. Shared lib (create once, then reuse)
Check what exists first; create or upgrade missing files, never overwrite working ones without reason (ask before replacing shared files).

### Theme
- Palette Sunset Boulevard: SunYellow #FFE185, SunOrange #F8A06A, SunRed #F25555, SunAqua #5FF2D5, SunBlue #5BB1FF
- Light (Theme.xaml): WindowBg #FFFAF3, Panel #FFFFFF, RowAlt #FFF6E8, Border #F1E4D3, BorderStrong #E2CDB4, Text #2B2D42, TextMuted #7A7F8F, StatusBg #E3FCF7, StatusText #0B5E52, WarnText #B42318, SwatchEdge #55000000
- Dark (ThemeDark.xaml, copy of Theme.xaml with): WindowBg #1F2230, Panel #2A2E3F, RowAlt #323748, Border #3A3F52, BorderStrong #4A5068, Text #F4EDE4, TextMuted #A3A8B8, StatusBg #163B36, StatusText #8FF5E1, WarnText #FF9B9B, SwatchEdge #88FFFFFF. Palette and keyed button styles stay the same.
- Implicit styles: Button (CornerRadius 6 template, SunOrange 2px border on hover, opacity on press/disabled), GroupBox (rounded Panel-colored card, SemiBold header via ContentPresenter ContentSource=Header), RadioButton, CheckBox.
- Keyed button styles BasedOn the implicit Button: Primary (bg blue, border #3E9BF0, fg #0F2A44, SemiBold), Danger (bg #FFE3E3, border red, fg #9B1C1C), Accent (bg yellow, border #EFC94C, fg #5C4300), Aqua (bg aqua, border #2FD9B9, fg #0B5E52).
- Dark text on palette colors, never white. Students can change the colors at the top of Theme.xaml to restyle every tool.

### mytools_theme.py
```python
import os, clr
clr.AddReference("PresentationFramework")
from System.Windows.Markup import XamlReader
from pyrevit import script
THEME_DIR = os.path.dirname(os.path.abspath(__file__))
THEMES = {"light": "Theme.xaml", "dark": "ThemeDark.xaml"}

def current_theme():
    return script.get_config("MyToolsTheme").get_option("name", "light")

def apply_theme(window, name=None):
    name = name or current_theme()
    with open(os.path.join(THEME_DIR, THEMES[name])) as f:
        rd = XamlReader.Parse(f.read())
    md = window.Resources.MergedDictionaries
    old = getattr(window, "_mt_theme", None)
    if old is not None:
        md.Remove(old)
    md.Add(rd)
    window._mt_theme = rd
    return name

def toggle_theme(window):
    name = "dark" if current_theme() == "light" else "light"
    cfg = script.get_config("MyToolsTheme"); cfg.name = name; script.save_config()
    return apply_theme(window, name)
```

### mytools_utils.py
```python
# -*- coding: utf-8 -*-
import traceback
import clr
from pyrevit import forms, script, HOST_APP
from Autodesk.Revit.DB import BuiltInParameter

def copy_to_clipboard(text):
    try:
        script.clipboard_copy(text); return True
    except Exception:
        pass
    try:
        clr.AddReference("System.Windows.Forms")
        from System.Windows.Forms import Clipboard
        Clipboard.SetText(text); return True
    except Exception:
        return False

def report_error(tool):
    report = "[{}] ERROR | Revit {}\n{}".format(
        tool, HOST_APP.version, traceback.format_exc())
    copied = copy_to_clipboard(report)
    out = script.get_output()
    out.print_md("## {} failed".format(tool))
    out.print_code(report)
    forms.alert("Script failed. Error {}copied to clipboard - share it with your assistant to fix."
                .format("" if copied else "NOT "), expanded=report, warn_icon=True)

def safe_for(tool):
    def deco(func):
        def wrapper(*args):
            try:
                return func(*args)
            except Exception:
                report_error(tool)
        return wrapper
    return deco

def eid_int(eid):
    try:
        return eid.Value          # 2024+
    except AttributeError:
        return eid.IntegerValue

def get_name(el):
    try:
        return el.Name
    except Exception:
        p = el.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_NAME)
        return p.AsString() if p else str(eid_int(el.Id))

def color_hex(c):
    return "#{:02X}{:02X}{:02X}".format(int(c.Red), int(c.Green), int(c.Blue))
```

## 8. Icon (draw it yourself, every tool)
- Write a 96x96 SVG: one simple flat shape that says what the tool does, 5px rounded outline, filled with Sunset colors (stripes/segments). Readable at 32px.
- Two variants: light Revit theme outline `#2B2D42` -> `icon.png`; dark Revit theme outline `#FFFAF3` -> `icon.dark.png`.
- Render: `rsvg-convert -w 96 -h 96 x.svg -o icon.png`.
- Preview at 32px and 48px on `#F0F0F0` and `#3B4453` with ImageMagick, look at it, then deliver next to script.py.
- Draw original icons or use assets supplied by the user. Use the user's own icons if they provide them.

## 9. Delivery
- Give the files in chat or as downloads and say exactly which folder each goes in.
- Use the user's extension path, Revit version and name everywhere.

## 10. Before delivering
- Check syntax: `python3 -c "import ast; ast.parse(open('script.py').read())"`, and parse every .xaml with `xml.dom.minidom`.
- Walk through this test checklist and say what each case does:
  - nothing selected / empty view
  - active view is a template or does not allow overrides (3D, schedule, sheet)
  - elements from a linked model
  - large model (hundreds of elements): no per-element dialogs, one transaction
  - Cancel / Esc in every picker and dialog
  - Dynamo: Run = False changes nothing
  - oldest and newest Revit target
- Say whether pyRevit > Reload is needed.
