# Desktop Designer

Arrange a desktop app visually in ArcticC IDE 1.5.0 for Windows. The IDE edits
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

## Collect multiple values in one form

Start a new hosted project with `arcticc new desktop Contact`. Open the
project in the Windows IDE and edit `layout.arcticui` in **Oblikovalnik**.
Keep one **TextBox** for the main input. Drag **Poimenovano polje** from
**Gradniki** into the stack twice. Set **Ime polja v kodi** to `city` and
`notes` respectively. Give each a visible label and turn on multiline
editing for the notes. Double-click a new button to create a handler
that receives `input` and `fields`.

For a complete example, replace the contents of `layout.arcticui` and
`main.arcticc` with these two files.

~~~xml
<Window Title="Contact" Width="480">
    <StackPanel>
        <TextBox Name="input" Label="Name" Placeholder="Eva" />
        <TextBox Field="city" Label="City" Placeholder="Bled" />
        <TextBox Field="notes" Label="Notes" Multiline="true" />
        <Button Text="Preview" Click="Preview" />
        <Button Text="Clear name" Click="Clear" ResultTarget="Input" />
    </StackPanel>
</Window>
~~~

~~~arcticc
func Preview(input, fields) {
    if (input == "" or fields["city"] == "") {
        return "Enter your name and city.";
    }
    return input + " from " + fields["city"] + " · " + fields["notes"];
}

func Clear(input) { return ""; }
~~~

Save both files, run `arcticc serve Contact` and open the printed address.
Enter `Eva`, `Bled` and `Call on Friday`. **Preview** returns
`Eva from Bled · Call on Friday`. **Clear name** empties the main input
and leaves both additional fields intact. This example keeps the values
on the form until you reload the page. It does not save contacts to disk.

- A named input uses `Field` instead of `Name`. Each key must be a unique
  ArcticC identifier within the form. The key `input` is reserved for the
  main TextBox. Labels can change without affecting the keys. When you
  rename a key, update the matching dictionary lookups in your code.
- A one-parameter handler keeps receiving the main input. If you have
  named fields, a second parameter receives a dictionary of their text
  values in layout order. An absent main input or omitted field supplies
  an empty string. Editing the dictionary in code changes only that copy.
  `ResultTarget="Input"` requires a main TextBox and replaces only its value.
- The live layout inspector restores drafts by key when the layout changes.
  The local server accepts up to 16 KiB for the whole URL-encoded submission.
  Named fields apply to hosted forms. Freestanding projects, document
  tabs and process windows keep their original input model.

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
selection containing the main input cannot be duplicated. Named fields
can be copied, even as part of a group. The designer assigns unused keys
such as `cityCopy` and `cityCopy2`. The IDE validates the resulting XML before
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

V obrazcu za `arcticc serve` lahko poleg glavnega vnosa **TextBox** dodaš
več gradnikov **Poimenovano polje**. Pri vsakem v **Lastnosti** nastavi
**Ime polja v kodi**. Če polje poimenuješ `mesto`, v funkciji
`func Prikazi(vnos, polja)` do njegove vrednosti dostopaš s
`polja["mesto"]`. Stare funkcije z enim parametrom še naprej dobijo glavni
vnos. Če preimenuješ polje v oblikovalniku, popravi tudi ključ v kodi.
