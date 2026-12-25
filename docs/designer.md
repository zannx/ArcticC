# Desktop Designer

Arrange a desktop app visually in ArcticC IDE 1.4.0 for Windows. The IDE edits
the same `layout.arcticui` file that the local browser host renders. Commands
in this guide use the Slovenian interface labels.

## Build a temperature converter

~~~sh
arcticc new desktop Thermometer
arcticc test Thermometer
~~~

1. Open `Thermometer/arcticc.json` in the IDE. Open `layout.arcticui` and
   select **Oblikovalnik**. The tree on the left shows the nested controls.
2. Select **Celsius to Fahrenheit**. Hold **Ctrl** and click **Fahrenheit
   to Celsius**. The panel beneath **Drevo gradnikov** now shows **Uredi
   izbor (2)**. You can also select controls on the canvas.
3. Choose **Združi v vrstico** and check the new horizontal group in **XML**.
   Use **Ctrl+Z** to undo and **Ctrl+Y** to redo. Save with **Ctrl+S**.
4. Run `arcticc serve Thermometer`. Open the address it prints and convert
   `21.5` from Celsius. Expect `70.7 °F`. Stop the host with Ctrl+C.

Double-click a button in the designer to open or prepare its event handler.
The converter already has handlers in [main.arcticc](../Examples/starters/desktop/main.arcticc).
Editing layout groups preserves those bindings.

## Edit a selection

Select controls with the same immediate parent. Ctrl+click extends the
selection or removes one of several selected controls. Choosing a different
parent starts another selection. The solid outline identifies the control in
the properties panel. Dashed outlines mark the other selected controls.
Property fields edit the active control only.

Right-click a selected control or choose **Uredi izbor** below the tree.
The following shortcuts work with focus in the tree or on the canvas.
Text fields in the properties panel keep their own editing keys.

- **Ctrl+A** selects visible siblings, excluding guidelines, barriers and chains.
- **Alt+↑** and **Alt+↓** shift the selection one position in XML order.
  In a stack this also changes the display order. In a constraint layout,
  anchors determine the coordinates.
- **Ctrl+D** inserts copies after the last selected control and selects them.
  Copies retain handlers and constraints. A copy can overlap its original.
  Use the tree to select it and adjust its margins. The IDE creates fresh
  layout IDs and redirects links between copies within the same group.
- **Del** removes selected controls and their descendants.
- **Ctrl+G** wraps consecutive controls in a horizontal stack.
  **Ctrl+Shift+G** creates a vertical stack. Select a plain, nonempty
  stack and use **Razdruži** to bring its children back up one level.
  Remove custom styling and sizes before ungrouping.
- **Ctrl+Z** reverses an entire selection command in one step.

These commands work in ordinary app windows and forms. A window root,
a boot layout, the OS desktop and a terminal layout are protected. A
selection containing an input field cannot be duplicated because a window
supports a single main input. The IDE validates the resulting XML before
applying it. Deleting the target of an existing anchor, for example, leaves
the project unchanged.

## Keep a row responsive

To try the same controls at different widths, replace just the two
conversion buttons in the original [converter layout](../Examples/starters/desktop/layout.arcticui)
with this block in the **XML** view.

~~~xml
<ConstraintLayout Height="76">
    <Button Text="°C → °F" Click="FromCelsius" Width="108" Height="40"
            LeftTo="parent.Left" TopTo="parent.Top" TopMargin="12" />
    <Button Text="°F → °C" Click="FromFahrenheit" Width="108" Height="40"
            RightTo="parent.Right" TopTo="parent.Top" TopMargin="24" />
</ConstraintLayout>
~~~

1. Switch to **Oblikovalnik**, select the two buttons and choose **Poravnaj
   zgoraj**. The reference is the first selected control **in tree order**.
   The second button follows its top edge, including after a margin change.
   Left, right and bottom alignment work the same way.
2. Choose **Razporedi vodoravno**. The IDE inserts a horizontal **Chain**
   with **Spread** spacing and generates missing layout IDs. Vertical
   distribution is available through **Razporedi navpično**.
3. Compare narrow and wide previews. The two buttons share the free width
   as equal gaps. Save and restart the host to try the updated form.

Both commands change anchors, margins and bias on the chosen axis.
The perpendicular axis stays independent. A chain controls one axis at a
time. Select the chain in the tree and delete it before assigning new
anchors on that axis. Use a fixed or content size for controls being
aligned to a single edge.

## Hiter začetek

V projektu odpri **layout.arcticui** in izberi **Oblikovalnik**. S tipko
**Ctrl** in klikom izberi več gradnikov v isti skupini. V meniju **Uredi
izbor** pod drevesom jih lahko podvojiš, premakneš, združiš ali odstraniš.
V skupini **ConstraintLayout** jih lahko poravnaš po robu prvega izbranega
gradnika v drevesu ali enakomerno razporediš po širini oziroma višini.
S **Ctrl+Z** razveljaviš celoten ukaz. S **Ctrl+S** shraniš spremembe.
