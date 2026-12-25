# Working across modules in ArcticC IDE

Open a project or a folder in the Windows IDE. Save the source files with the
`.arcticc` extension so that the editor can resolve paths between them. Press
**Ctrl+Shift+P** to find these commands in the palette.

| Command | Shortcut | Action |
| --- | --- | --- |
| Samodejno uvozi simbol | Ctrl+. | Resolve a call by importing a project module |
| Premakni funkcijo v modul | Ctrl+Shift+R | Move a top-level function and update its callers |
| Graf odvisnosti | | Inspect module dependencies |
| Shrani vse | Ctrl+Shift+S | Save all modified tabs, including unrelated changes |

## Add an import

Create `src/calc.arcticc` with this function.

```arcticc
export func total(x, y) {
    return x + y;
}
```

In `main.arcticc`, type `print(total(20, 22));`. Place the caret on `total`
and press **Ctrl+.**. If several modules export a compatible function, select
the one you want. Check the preview and click **Uporabi v zavihkih**. The
result in `main.arcticc` is

```arcticc
import "./src/calc.arcticc" as calc;
print(calc.total(20, 22));
```

The editor also recognizes calls to type constructors. It qualifies matching
bare calls in the current file, reuses an existing module alias where possible
and chooses a fresh name on conflicts. To request a particular alias, write
`print(cost.total(20, 22));` and invoke the command on `total`. The editor
checks the entire edited file, so fix unrelated errors first.

## Move a function

1. Create an empty `src/sums.arcticc` file in the project explorer.
2. Place the caret on `total` in the declaration in `src/calc.arcticc`.
3. Press **Ctrl+Shift+R** and choose `src/sums.arcticc`.
4. Use the preview dropdown to compare each file before and after the move.
   **Prekliči** cancels the entire operation. **Uporabi v zavihkih** applies
   the edits to tabs. Neither action writes the changes to disk.
5. Review the tabs, save the set together, then run the program and tests.
   Here the program should still print `42`.

In this example, the old module contains only one function, so the IDE can
keep the caller's `calc` alias and redirect its import to
`./src/sums.arcticc`. When other functions remain, the IDE keeps their
imports, adds or reuses the destination import and rewrites just the
affected calls. It also checks calls inside the original file and test files.
Recursive calls stay local. Qualified helper imports follow the moved function
with paths relative to its new home. The original source file remains in place.
Review any unused imports and comments outside the declaration afterwards.

A moved function becomes public in the target module. The editor follows
the target's existing explicit or implicit export convention. An empty module
gets an explicit `export` and, when needed, the source's `#jezik sl` directive.

## Scope and safeguards

- The IDE reads the open buffers and project files, checks syntax, resolves
  imports and validates types and calls without running project code. It
  checks the snapshot again after preview. Saving uses the normal conflict
  prompts, one file at a time. Undo is per tab.
- The scan covers ordinary project sources under the nearest `arcticc.json`
  or the open folder. It skips nested projects, hidden files, links and build
  directories. Other repositories, external consumers and dynamically chosen
  function names require manual review.
- Use named imports such as `import src.calc;` or
  `import "./src/calc.arcticc" as calc;`. Inline imports, external package
  dependencies and modules that run setup code can prevent an operation.
  Eligible target modules contain functions, types and named imports only.
- Moves require a top-level function whose dependencies can be resolved
  independently. Global state, unqualified local helpers, module-specific
  type annotations, ambiguous aliases, import cycles and a target with a
  different keyword language can block a move. The editor refuses a move
  that would expose other private declarations by removing the last export.
- Both commands target hosted projects. Projects with visual layout files
  also omit function moves because event bindings can name a function outside
  the source code. The IDE limits scans to 512 source files and previews to
  24 changed files, with additional text-size limits.
