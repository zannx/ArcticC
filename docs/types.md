# Optional static types

Use a colon after a local name, parameter, field or function parameter list.
You can annotate just one of these. Existing declarations without annotations
keep their dynamic behavior.

```arcticc
type Reading { value: number; unit: string; }

func adjust(reading: Reading, offset: number = 0): Reading {
    return Reading(value: reading.value + offset, unit: reading.unit);
}

local current: Reading = Reading(20, "C");
current = adjust(offset: 2, reading: current);
print(current.value);
```

Try the [runnable example](../Examples/typed.arcticc) with
`arcticc check Examples/typed.arcticc` and `arcticc run Examples/typed.arcticc`.
The example prints `22 C`. Change `offset: 2` to `offset: "2"` to get an
error at the argument. Argument names and evaluation order are unchanged.

## Available types

| Type | With `#jezik sl` | Example |
| --- | --- | --- |
| `number` | `število` | `42`, `-1.5`, an enum member |
| `string` | `niz` | `"red"` |
| `bool` | `logično` | `true`, `false` |
| `char` | `znak` | `'A'` |
| `array` | `polje` | `[1, "two"]` |
| `list` | `seznam` | `list()` |
| `dict` | `slovar` | `dict()` |
| `any` | `karkoli` | Any value, including `null` |
| `void` | `brez` | A function without a result |

The spellings `boolean`, `character` and `dictionary` are also accepted.
Type names are case-sensitive. Built-in names have special meaning only
inside annotations. English type names work in both keyword modes.

```arcticc
#jezik sl
func podvoji(x: število): število {
    vrni x * 2;
}

lokalno rezultat: število = podvoji(4);
izpiši(rezultat);
```

A declared `type` introduces a named instance type. Use `shapes.Point` for a
public type in a module imported with `as shapes`. Two aliases of the same
module refer to the same declaration. Two different modules can export
types with identical names and fields, and their instances remain distinct.

## What gets checked

`check`, `run`, `test` and `compile` check annotations after resolving imports
and before executing the source or generating native code. `check --strict`
also checks names, calls and fields in unannotated code. The same annotations
work in the freestanding subset, subject to that target's existing restrictions.

- A typed local requires a compatible initializer. Later writes to a typed
  local or parameter, including writes through a closure, must also agree.
  Use `local` for a declaration. An ordinary assignment introduces no annotation.
- Defaults are checked even if the function is never called. Positional and
  named arguments are matched to the declared parameters or constructor fields.
  Reading a typed field supplies its type and a write checks its new value.
- A function returning a concrete type needs a value on every path that
  reaches its end. Include an `else` or a trailing return when necessary.
  Switches need a default arm or a return on the unmatched path. The checker
  treats `while (true)` and `for (;;)` without a reachable break as non-ending.
  A `void` function may finish normally or use `return;`.
- The checker recognizes literals, operators, annotated results, constructors,
  selected built-ins such as `len` and `list`, and unambiguous single assignments.
  A typed condition must be Boolean. A typed array or list needs a numeric
  index and a typed dictionary needs a string key.
- Known values must match the declared type. For example, `"2"` is a string
  even though a numeric operator can parse decimal text at runtime.

## Dynamic boundaries

Annotations are static and add no runtime casts or guards. The checker accepts
values whose type it cannot establish, such as unannotated function results,
collection elements, ambiguous reassignments and calls through a dynamic
namespace. It cannot prove that such a value will have the declared type at
runtime. Use `any` to leave a value deliberately dynamic. Collections can
hold mixed values. Bounds, numeric text, initialization order and other
runtime conditions are still checked when the program executes.
