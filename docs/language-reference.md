# ArcticC language reference

This document describes ArcticC. See the [standard library](standard-library.md)
for module availability and [compiler selection](#hosted-native-target-default)
for the bundled x64 and GCC backends. The freestanding
target has its own [boot profile](#freestanding-target).

## Source text

ArcticC source files use the `.arcticc` extension. Identifiers are
case-sensitive and may contain Unicode:

~~~arcticc
pozdrav = "Živjo";
števec2 = 42;
~~~

An identifier starts with a Unicode letter or underscore and may continue with
Unicode letters, decimal digits, or underscores. Keywords are written in
lowercase.

Whitespace separates tokens and is otherwise ignored. Statements that are not
blocks end with a semicolon.

ArcticC retains the original degree-sign comment syntax. Text between `°`
characters is ignored and may span lines; comments do not nest:

~~~arcticc
° This is a legacy ArcticC comment. °
answer = 42;
~~~

### Slovenian keyword aliases

Place `#jezik sl` on its own line before any code to enable Slovenian
keyword aliases in that source. Whitespace and degree-sign comments may
precede the directive. Use the directive once per source. English keywords
remain available alongside the aliases. Use `func` and `xor` in either mode.

The directive reserves the spellings in the right column as keywords. In
sources without the directive, those spellings can be used as identifiers.
Each imported source controls its own keyword aliases.

| English keyword | Slovenian alias |
| --- | --- |
| `if` | `če` |
| `else` | `sicer` |
| `while` | `dokler` |
| `for` | `za` |
| `switch` | `izberi` |
| `case` | `primer` |
| `default` | `privzeto` |
| `break` | `prekini` |
| `continue` | `nadaljuj` |
| `fallthrough` | `preidi` |
| `import` | `uvozi` |
| `as` | `kot` |
| `type` | `tip` |
| `return` | `vrni` |
| `true` | `res` |
| `false` | `neres` |
| `null` | `nič` |
| `and` | `in` |
| `or` | `ali` |
| `not` | `ne` |

Two contextual declarations also support Slovenian spelling. Use `lokalno`
for `local` and `naštevanje` for `enum`. These words can still be ordinary
identifiers outside declarations. See the [complete example](../Examples/language-tour.arcticc).

## Imports

Imports are allowed only at the top level of a source file. The loader
resolves them before execution. Use `as` to bind a module namespace.

~~~arcticc
import "std:math" as math;
import "./other.arcticc";

izpiši(math.clamp(12, 0, 10));
~~~

The [standard library](standard-library.md) is embedded in the application and
.NET tool package. An unknown `std:` name produces a diagnostic. Bundled
modules may import other bundled modules.

In 1.6 a dotted name also binds a module namespace. The loader replaces dots
with path separators, adds `.arcticc` and looks next to the file containing
the import. The last identifier is the default alias. An explicit `as`
chooses another alias, which is useful when two modules have the same name.

~~~arcticc
import src.billing.tax;
import src.billing.tax as vat;
print(tax.total(100));
~~~

Both imports above name the same module as `import "./src/billing/tax.arcticc" as tax;`.
The short form `import tax;` selects the adjacent `tax.arcticc`. Use quoted
paths for parent directories, filenames with punctuation and the `std:` or
`dep:` schemes. No global module search is performed for dotted names.

Other import strings are filesystem paths to ArcticC source. Local module
filenames should use the `.arcticc` extension. Relative paths are resolved from
the directory containing the importing file. Absolute paths are accepted.
Source read from standard input and code entered in the REPL resolve relative
imports from the process's current working directory. A quoted path must be a
nonempty, non-whitespace string literal and supports the usual string escapes.

A named import executes the imported file in its own scope. For a module
with the default visibility, access variables, functions, types, and nested
aliases with `alias.name`. Module
functions can update their own state. The caller can read namespace members
and mutate an array or instance obtained from one, while direct assignment to
a namespace member is an error. Multiple aliases for the same resolved module
share one initialized instance during a run. Repeating the same binding is
allowed. An alias cannot replace a different variable binding in the same
scope.

A quoted import without `as` executes the imported statements in the importer's
scope in source order, as if written at the import site. Repeating such an
import within the same scope executes its body once. A circular import is a
language diagnostic.

The `run` command resolves and executes imports. `tokens` and `ast` inspect only
the requested source and do not load imported files.

### Public module interface

Use `export func` and `export type` at the top level to declare public
functions and constructors. A file with at least one export has an explicit
public interface and is imported with `as`. Within the module, code can use
private functions, types, variables, and nested aliases. An importer gets a
diagnostic when it tries to access one of those private members.

~~~arcticc
° racun.arcticc °
export type Cena { znesek; valuta; }
export func sestej(a, b) {
    return a + b;
}
~~~

~~~arcticc
import "./racun.arcticc" as racun;
cena = racun.Cena(racun.sestej(2, 3), "EUR");
izpiši(cena.znesek);
~~~

The interpreter and hosted executables enforce the same visibility rules.
Modules with zero export declarations use the default visibility. The
`export` spelling is recognized before `func` and `type` and is available as
an identifier elsewhere. With `#jezik sl`, `export tip` is also valid.

`arcticc api <file|->` parses one source file and prints its public function
signatures and type fields in source order. Fields are listed in the order
that the constructor accepts them. For the default visibility, it lists the
top-level function and type declarations in that source. It reads declarations
directly from the supplied source and leaves imports as declarations. Output
uses the `func` and `type` spellings in both keyword modes.

### Project dependencies

Put `arcticc.json` at the project root and map dependency names to local
`.arcticc` source files.

~~~json
{
  "dependencies": {
    "scores": "lib/scores.arcticc"
  }
}
~~~

~~~arcticc
import "dep:scores" as scores;
~~~

A `dep:` import uses the nearest `arcticc.json` at or above the directory of
the importing source file. Relative dependency paths resolve from that
manifest's directory. Names are case-sensitive. Source entered in the REPL
or read from standard input starts the manifest search in the current working
directory. A dependency can belong to another project and resolve its own
imports from that project's manifest. Loaded dependency files participate in
normal import deduplication and cycle detection.

## Values and literals

ArcticC supports the following value kinds.

| Type | Examples | Notes |
| --- | --- | --- |
| Decimal | `0`, `42`, `3.14` | Uses `.` as the separator. The hosted target uses C `long double` for calculations. |
| Boolean | `true`, `false` | Conditions require an actual Boolean value. |
| String | `"ArcticC"`, `"line\n"` | A sequence of characters. |
| Character | `'A'`, `'\n'` | Exactly one character after escape processing. |
| Null | `null` | The single no-value value. |
| Array | `[1, "two", true]`, `[]` | Fixed-length, mutable sequence. |
| List | `list()` | Growable, mutable sequence. |
| Dictionary | `dict()` | Mutable mapping from string keys to values. |
| Instance | `Point(1, 2)` | Mutable fields defined by a `type` declaration. |
| Module namespace | `math` after `import "std:math" as math;` | Provides access to the module's named members. |

Numeric values and output are culture-invariant. ArcticC uses lowercase
`true` and `false` when printing Boolean values.

String and character literals support these escapes:

| Escape | Meaning |
| --- | --- |
| `\\` | Backslash |
| `\"` | Double quote |
| `\'` | Single quote |
| `\n` | Line feed (LF), on every platform |
| `\r` | Carriage return |
| `\t` | Horizontal tab |
| `\0` | Null character |
| `\e` | ASCII escape (ESC, U+001B) |

`null` represents no value. A function that reaches its closing brace or
executes `return;` produces the same value as `null`; `return null;` is also
valid. `null == null` is `true`, and `izpiši(null)` prints an empty string.
`null` is not a Boolean and is therefore invalid as a condition.

### String interpolation

Prefix a string with `$` to evaluate expressions inside braces. Expressions
run once from left to right with the same conversions as string addition.
Double the braces for literal braces. Inside an expression, strings use their
usual quotes. A result always has string type, even for a single number.

~~~arcticc
scores = [2, 4, 7];
print($"Last score {scores[2]}, total {{ {scores[0] + scores[1] + scores[2]} }}");
~~~

### Arrays

Array literals evaluate their elements from left to right. Elements can hold
values of any kind, including other arrays. Integer indices start at zero.
`len(array)` returns the number of elements. An index must be a whole number
in range. Even a numeric string such as `"0"` is invalid as an index.

~~~arcticc
students = ["Ana", "Jan"];
students[1] = "Maja";
izpiši(students[0] + ", " + students[1] + "\n");
izpiši(len(students));
~~~

Assigning an array to another variable or passing it to a function shares the
same array. Updating an element is visible through either reference.

### Lists and dictionaries

`list()` starts empty. Use `push(list, value)` to append and get the new length.
`pop(list)` removes and returns the last value, or returns `null` when the list
is empty. List reads and writes use zero-based whole-number indices in range.

`dict()` starts empty. `dictionary[key] = value` inserts or updates an entry.
Keys are case-sensitive strings. Indexing a missing key returns `null`, so use
`has(dictionary, key)` to distinguish a missing entry from a stored `null`.
`remove(dictionary, key)` returns `true` if it removed an entry. Otherwise it
returns `false`. `keys(dictionary)` returns a new fixed array of keys in
unspecified order.

`len` returns the number of elements in an array or list, or the number of
entries in a dictionary. Assigning a list or dictionary to another variable
shares that collection.

~~~arcticc
names = list();
push(names, "Ana");
scores = dict();
scores[names[0]] = 3;
izpiši(names[0] + ": " + scores["Ana"]);
~~~

### Optional static types

Use `local count: number = 2;` or `func double(x: number): number { return x * 2; }`
to check known values before the program runs. Fields can also have annotations,
as in `type Point { x: number; y: number; }`. Unannotated values remain dynamic.
See [Optional static types](types.md) for type names, Slovenian aliases,
module types, control flow and the limits of static checking.

### User-defined types

Declare a type with `type` and a list of unique field names. Call the type by
name with exactly one argument per field. Supply values in declaration order
or use labels such as `Point(y: 4, x: 2)`.
The declaration must execute before the constructor is called.

~~~arcticc
type Point { x; y; }
point = Point(2, 4);
point.y = 5;
izpiši(point.x + ", " + point.y);
~~~

`instance.field` reads a field, and `instance.field = expression;` updates an
existing field. An undeclared field produces a diagnostic. Like arrays,
instances are shared when assigned to another variable or passed to a
function. Types and functions share the same callable-name scope.

## Variables and assignment

Ordinary assignment introduces or updates a variable.

~~~arcticc
count = 1;
name = "ArcticC";
enabled = true;
letter = 'A';
nothing = null;
~~~

The assignment operator `=` is distinct from the equality operator `==`.

At the top level, a new assignment creates a global variable. Each function
call has its own local scope:

- parameters are local and may shadow outer variables;
- assignment updates the nearest already-defined variable;
- if no matching variable exists, assignment creates one in the current scope;
- an ordinary assignment inside a block uses its enclosing scope.

Consequently, a function can update an existing outer variable, while a name
first assigned inside that function remains local to the call:

~~~arcticc
total = 0;

func add(value) {
    total = total + value;  ° updates the existing global °
    temporary = value * 2;  ° local to this call °
}

add(5);
izpiši(total);
~~~

Use `local name = expression;` for a fresh binding from that statement to
the end of its block, switch arm or file. The initializer can read the
outer binding. Assignments and nested functions within that region use the
new binding. Declaring the same local twice in one block is an error.

~~~arcticc
i = 99;
{
    local i = i + 1;
    print(i);    ° 100 °
}
print(i);        ° 99 °
~~~

## Expressions

### Arithmetic

`+` adds numbers when both operands are numeric. If either operand is a
string, `+` formats both operands as text and concatenates them. It formats
values like `izpisi`, with lower-case Booleans and an empty string for `null`.
Compound values display as `<array>`, `<list>`, `<dict>`, `<TypeName>`, or
`<module>`.

`-`, `*`, `/`, `%`, unary `+` and `-`, and ordered comparisons accept numbers
and implicitly convert decimal strings. The string may start with `+` or `-`
and may contain one decimal point. It must include at least one ASCII digit.
Whitespace, exponent notation, and thousands separators are invalid. `%`
returns the remainder. Characters and Booleans are not converted to numbers.

Operators are evaluated with the following precedence, from highest to lowest:

| Precedence | Operators | Associativity |
| --- | --- | --- |
| 1 | Parentheses, calls, array indexing, member access | Left for postfix operations |
| 2 | Unary `+`, `-`, `!`, `not` | Right |
| 3 | `*`, `/`, `%` | Left |
| 4 | Binary `+`, `-` | Left |
| 5 | `<`, `<=`, `>`, `>=` | Left |
| 6 | `==`, `!=` | Left |
| 7 | `&&`, `and` | Left |
| 8 | `xor` | Left |
| 9 | `||`, `or` | Left |

For example, `2 + 3 * 4` evaluates to `14`. Parentheses override precedence:

~~~arcticc
first = 2 + 3 * 4;
second = (2 + 3) * 4;
negative = -(second / 2);
~~~

Division or remainder by zero, invalid numeric operands, and numeric overflow
are runtime diagnostics.

### Comparison and equality

`<`, `<=`, `>`, and `>=` compare numeric values using the same numeric
conversions as subtraction. For example, `"10" > "2"` is `true`.

`==` and `!=` compare scalar values of the same type by value. Arrays, lists,
dictionaries, instances, and module namespaces compare by identity. Equality uses the
original types, so `4 == "4"` is `false`.

~~~arcticc
same = 2 + 2 == 4;       ° true °
different = 4 == "4";    ° false °
ordered = 2 < 3;          ° true °
~~~

### Boolean logic

`not`, `and`, and `or` are aliases for `!`, `&&`, and `||`, respectively. They
are strict Boolean operators: every operand that is evaluated must produce a
Boolean. `!`/`not` negates its operand. `&&`/`and` and `||`/`or` short-circuit,
so `false and expression` and `true or expression` do not evaluate their
right-hand expression.

`xor` is also strict Boolean, but eager: it always evaluates both operands and
returns `true` when exactly one is `true`. Its precedence is lower than
`&&`/`and` and higher than `||`/`or`. There are no truthiness conversions;
`true` and `false` are the Boolean literals, while `null`, numbers, strings,
characters, and valueless calls are not Booleans. Single `&` and `|` characters
are not operators.

## Control flow

### Conditional execution

An `if` condition must evaluate to a Boolean. ArcticC has no truthiness rules:
numbers, strings, characters, and valueless function results are not valid
conditions.

~~~arcticc
answer = 42;

if (answer < 42) {
    izpiši("too small\n");
} else if (answer == 42) {
    izpiši("correct\n");
} else {
    izpiši("too large\n");
}
~~~

The `else if` and final `else` clauses are optional. Braces are required around
each branch body. Conditions are evaluated in order until one is `true`.

### Loops

A `while` statement evaluates its condition before every iteration and runs
its body while the result is `true`. The condition must be a Boolean, and
braces are required:

~~~arcticc
count = 0;

while (count < 3) {
    izpiši(count);
    izpiši("\n");
    count = count + 1;
}
~~~

If the condition is initially `false`, the body is not executed.

A `for` loop has optional initializer, condition, and increment clauses:

~~~arcticc
for (i = 0; i < 6; i = i + 1) {
    if (i == 1) { continue; }
    if (i == 4) { break; }
    izpiši(i);
}
~~~

The initializer runs once. The Boolean condition is checked before each
iteration; omitting it is equivalent to `true`. The increment runs after every
completed iteration and also after `continue`. The initializer and increment
may each be either an assignment or any expression, and every clause may be
omitted, including in `for (;;)`. Use `for (local i = 0; i < 6; i = i + 1)`
to keep `i` inside the loop. An ordinary initializer assignment retains its
surrounding scope. Braces are required around the body.

For arrays and lists, use `for (item : collection)`. The source expression
runs once. Each iteration reads the element at the next index, checking the
current length before each read. Assigning to the loop variable leaves the
collection slot unchanged. The loop variable hides any outer variable with
the same name until the loop ends. For dictionaries, iterate over `keys(d)`.

~~~arcticc
local total = 0;
for (score : [2, 4, 7]) {
    total = total + score;
}
print($"Total {total}");
~~~

`break;` exits the nearest enclosing loop or `switch`. `continue;` advances the
nearest enclosing loop; in a `for`, its increment runs before the next
condition check. Using either keyword without an appropriate enclosing
construct is a diagnostic. A nested function starts a new control-flow context,
so it cannot break or continue a construct that encloses its declaration.

### Switch selection

`switch` evaluates its subject exactly once, then compares it with `case`
expressions in source order using the same typed equality rules as `==`. The
first matching arm runs:

~~~arcticc
switch (status) {
    case 0:
        izpiši("ready\n");
    case 1:
        izpiši("working\n");
    default:
        izpiši("unknown\n");
}
~~~

An arm ends at the next label or the closing brace. `break;` exits the switch
immediately. `fallthrough;` leaves the current arm and starts the next arm in
source order without evaluating its label. In the final arm it exits the
switch. It can appear in a loop or conditional inside a switch and applies to
the nearest enclosing switch in the same function.

At most one `default` arm is allowed. It is optional, may appear anywhere, and
is the initial arm when no `case` matches. A `continue;` inside a switch nested
in a loop continues that loop. A switch body must contain at least one `case`
or `default` arm.

### Enum coverage

Declare a file-local enum before using its members. Values start at zero
and increment by one unless set explicitly. Each name and signed 32-bit
integer value must be unique within the enum. The compiler substitutes
the numeric value, so a member can also be used in a kernel or process.

~~~arcticc
enum Action { Add = 1, Subtract }
func calculate(action, a, b) {
    switch (action) {
        case Action.Add: return a + b;
        case Action.Subtract: return a - b;
    }
}
~~~

When the subject or any case is an enum member, list all members or
provide a `default` arm. Missing cases, repeated member values and mixing
different enums are diagnosed while parsing. Coverage is based on explicit
member references and literal labels. Ordinary numeric variables do not
carry an enum type at runtime.

## Functions

Declare a function with `func`, followed by its name, parameters, and body:

~~~arcticc
func twice(value) {
    return value * 2;
}

result = twice(21);
izpiši(result);
~~~

Required parameters come first. A trailing parameter can have a literal
default including a negative number, `null` or an enum member. Callers may
use positional arguments followed by named arguments in any order. Each
expression runs once from left to right in the caller's scope. Its value
is then bound to the corresponding parameter. Omitting a required argument,
supplying it twice or using an unknown label is an error.

~~~arcticc
func formatScore(score, prefix = "Score", suffix = "!") {
    return $"{prefix} {score}{suffix}";
}
print(formatScore(13, suffix: "."));
print(formatScore(prefix: "Total", score: 26));
~~~

User-defined constructors accept field names as labels. Module functions
accept the same syntax, for example `http.get(url, timeoutMs: 2000)`.
Built-ins and target intrinsics take positional arguments only.
See the [function-arguments example](../Examples/function-arguments.arcticc).

`return expression;` returns a value; `return;` returns no value. Reaching the
closing brace without a return also returns no value.

A function declaration becomes available when execution reaches it. Calling a
function before its declaration has executed is therefore an error. Using
`return` outside a function is also an error. A function uses lexical scope: it
remembers the scope in which its declaration executed. An executed user-defined
function declaration shadows a fallback built-in with the same name, such as
`sin`, `pow`, or `print`.
Both `izpiši` and the earlier spelling `izpisi` are reserved for console output.

Calls may be used as expressions or as standalone statements:

~~~arcticc
func announce(message) {
    print(message);
    return;
}

announce("ready\n");
value = twice(5);
~~~

## Console input and output

Use `print(first, ...)` in English and `izpiši(prva, ...)` in Slovenian.
Both keyword modes accept these names and the older spelling `izpisi`.
All three take one or more arguments and write their formatted values to
standard output in order, with a comma and no added spaces between values.
The call returns `null`. Include `\n` explicitly to end a line. It always
represents LF, independently of the host operating system.

~~~arcticc
print("Temperature", 21, "C\n");
~~~

~~~arcticc
#jezik sl
izpiši("Temperatura", 21, "C\n");
~~~

The interpreter and hosted executables provide `readLine()` and its Slovenian
alias `preberi()`. Both take zero arguments, flush pending output so prompts
are visible, and read one line from standard input. The result is a string
with the line ending removed. An empty line returns `""`. End of input returns
`null`.

~~~arcticc
print("Name: ");
name = readLine();
if (name != null) {
    print("Hello, " + name + "!\n");
}
~~~

Use `run <file>` for a program that needs standard input. `run -` reads its
source from standard input to EOF, so line input returns `null` in that mode.
The tic-tac-toe example reads moves from a terminal or redirected input.
[Example source](../Examples/tic-tac-toe.arcticc)

## Math, timing, and length built-ins

ArcticC provides these runtime functions:

| Function | Behavior |
| --- | --- |
| `abs(x)` | Absolute value of decimal `x`. |
| `floor(x)` | Greatest whole decimal less than or equal to `x`. |
| `sin(x)` | Sine of decimal `x`, measured in radians. |
| `cos(x)` | Cosine of decimal `x`, measured in radians. |
| `sqrt(x)` | Square root of nonnegative decimal `x`. |
| `pow(x, y)` | Decimal `x` raised to decimal power `y`. |
| `sleep(ms)` | Wait for `ms` milliseconds and return no value. |
| `len(collection)` | Number of elements in an array or list, or entries in a dictionary. |

The math functions require the shown number of numeric arguments and apply
the arithmetic rules for numeric strings. They return a number. The
interpreter uses `System.Math` and `double` for trigonometry, measures angles
in radians, and converts finite results back to decimal. Invalid domains,
non-finite results, and numeric overflow produce runtime diagnostics.

`sleep` requires one nonnegative whole-number decimal from `0` through `60000`
inclusive. Fractions, negative values, larger delays, and non-decimal values
are runtime diagnostics. Its valueless result behaves like `return;`, including
printing as an empty string if passed to `izpisi`.

## Bundled math library

Use the top-level statement `import "std:math";` to load these case-sensitive
functions, which are implemented in ArcticC itself. With `import "std:math"
as math;`, call them through the alias, for example `math.clamp(12, 0, 10)`.

| Function | Behavior |
| --- | --- |
| `min(a, b)` | Return the smaller decimal. |
| `max(a, b)` | Return the larger decimal. |
| `clamp(value, low, high)` | Limit `value` to the inclusive bounds. |
| `lerp(start, end, amount)` | Linear interpolation or extrapolation. |
| `pi()` | Return the decimal value of pi. |
| `toRadians(degrees)` | Convert degrees to radians. |
| `toDegrees(radians)` | Convert radians to degrees. |

`clamp` normalizes reversed bounds with `min` and `max`, so
`clamp(12, 10, 0)` returns `10`. `lerp` does not restrict `amount` to the range
from `0` through `1`; values outside it extrapolate. The library follows the
same decimal argument and arithmetic rules as the rest of ArcticC.

Run the complete example with:

~~~console
dotnet run --project ArcticC -c Release -- run Examples/math-library.arcticc
~~~

## Bundled string library

Use `import "std:string" as str;` and call the following functions through
`str`.

| Function | Behavior |
| --- | --- |
| `trim(text)` | Remove leading and trailing ASCII whitespace, including space, tab, LF, CR, vertical tab, and form feed. |
| `split(text, delimiter)` | Return an array by splitting at the exact, case-sensitive delimiter. Keeps empty fields. An empty delimiter produces a diagnostic. |
| `parseNumber(text)` | Parse an invariant decimal string and return the number. Returns `null` for invalid syntax or an out-of-range value. Use `trim` first to accept surrounding whitespace. |
| `regexIsMatch(text, pattern)` | Return `true` if the pattern matches anywhere in the text. |
| `regexMatch(text, pattern)` | Return the first match as a string, or `null` when there is no match. |
| `regexGroups(text, pattern)` | Return a list containing the first full match followed by its capture groups, numbered from left to right. An unmatched group is `null`. When there is no match, the function returns `null`. |
| `regexMatches(text, pattern)` | Return a list of nonoverlapping matches in order. |
| `regexReplace(text, pattern, replacement)` | Replace all nonoverlapping matches. `$0` inserts the full match, `$1` and higher numbers insert capture groups, and `$$` inserts a dollar sign. Unmatched groups insert an empty string. References to unknown groups remain literal. |
| `regexSplit(text, pattern)` | Split at each nonoverlapping match and return a list of fields, including empty fields. |

These functions require strings. `parseNumber` uses the decimal-string syntax
described under [arithmetic](#arithmetic).

The interpreter and hosted executables use the same case-sensitive regex
syntax. It supports literal Unicode characters, `.`, character classes and
ranges such as `[a-z]` and `[^0-9]`, alternation (`a|b`), capturing groups
`(...)`, and noncapturing groups `(?:...)`. Use `?`, `*`, `+`, `{n}`, `{min,}`,
or `{min,max}` for repetition. Repetition is greedy by default. A trailing `?`
makes it lazy. Repeated matches advance by one Unicode scalar after an empty
match. An unbounded repetition skips additional iterations at the same
position.

`.` matches one Unicode scalar except LF. `^` and `$` assert the start and end
of the input. The shorthands `\d`, `\w`, `\s` and their inverses `\D`, `\W`,
`\S` use ASCII character classes. `\b` and `\B` test boundaries using the
same ASCII word characters as `\w`. Escape a literal metacharacter with a
backslash. Write that backslash twice in an ArcticC string literal.

~~~arcticc
import "std:string" as str;

pattern = "SI-(\\d+)";
codes = "SI-42 in SI-7";
print(str.regexReplace(codes, pattern, "ID=$1") + "\n");
~~~

This prints `ID=42 in ID=7`. Invalid patterns produce a language diagnostic,
including patterns that use lookaround, named groups, pattern backreferences,
or inline flags. Patterns have a limit of 1,024 Unicode scalars and 4,096 compiled
instructions. Text and replacement templates can contain up to one million
Unicode scalars. Each call shares a work limit across searches and replacement
expansion. Replacement output is limited to 16 MiB of UTF-8.

## Bundled text file library

Use `import "std:fs" as fs;` to work with UTF-8 text files. Relative paths
resolve from the running process's current working directory.

| Function | Result |
| --- | --- |
| `readText(path)` | An instance with `ok`, `text`, `missing`, and `error` fields. On success, `text` contains the contents and `error` is `null`. If the file or a parent directory is missing, `missing` is `true`. Other failures, including invalid UTF-8, report an error string with `missing` set to `false`. |
| `writeText(path, text)` | An instance with `ok` and `error` fields. An unsuccessful write reports an error string. |

`readText` accepts an optional UTF-8 BOM. `writeText` writes UTF-8 without a
BOM. It writes to a temporary sibling file and replaces the destination after
the write succeeds. The parent directory must already exist.

## Animated donut example

The original ArcticC program in `Examples/donut.arcticc` exercises `while`,
math built-ins, `sleep`, and the `\e` escape to draw a 20-frame animated ASCII
donut:

~~~console
dotnet run --project ArcticC -c Release -- run Examples/donut.arcticc
~~~

It requires an ANSI-compatible terminal at least 56 columns by 25 rows. The
example exposes `donut(frameCount)` and its bundled `donut(20);` call ends after
20 frames. Press Ctrl+C to interrupt it sooner.

## Grammar

The following EBNF summarizes the supported syntax using English keyword
spellings. `identifier`, literal, and directive lexing follow the source
text rules above.

~~~ebnf
program              = [ language-directive ], { import-statement | export-declaration | enum-declaration | statement } ;
language-directive   = "#jezik sl" ;

import-statement     = "import", string, [ "as", identifier ], ";" ;
export-declaration   = "export", ( function-declaration | type-declaration ) ;

statement            = assignment
                     | local-declaration, ";"
                     | function-declaration
                     | type-declaration
                     | if-statement
                     | while-statement
                     | for-statement
                     | switch-statement
                     | break-statement
                     | continue-statement
                     | fallthrough-statement
                     | return-statement
                     | block
                     | expression-statement
                     | empty-statement ;

assignment           = assignment-expression, ";" ;
local-declaration    = "local", identifier, [ annotation ], "=", expression ;
annotation           = ":", identifier, [ ".", identifier ] ;
assignment-expression = assignment-target, "=", expression ;
assignment-target     = identifier | index-access | member-access ;

function-declaration = "func", identifier, "(",
                       [ parameter-list ], ")", [ annotation ], block ;
parameter-list       = parameter, { ",", parameter } ;
parameter            = identifier, [ annotation ], [ "=", default-value ] ;
default-value        = literal | ("+" | "-"), decimal | identifier, ".", identifier ;
enum-declaration     = "enum", identifier, "{", enum-member,
                       { ("," | ";"), enum-member }, [ "," | ";" ], "}" ;
enum-member          = identifier, [ "=", [ "+" | "-" ], decimal ] ;

type-declaration     = "type", identifier, "{", { identifier, [ annotation ], ";" }, "}" ;

if-statement         = "if", "(", expression, ")", block,
                       [ "else", ( if-statement | block ) ] ;
while-statement      = "while", "(", expression, ")", block ;
for-statement        = "for", "(", (identifier, ":", expression |
                       [ local-declaration | for-clause ], ";",
                       [ expression ], ";", [ for-clause ]), ")", block ;
for-clause           = assignment-expression | expression ;

switch-statement     = "switch", "(", expression, ")", "{",
                       switch-arm, { switch-arm }, "}" ;
switch-arm           = ( ( "case", expression ) | "default" ), ":",
                       { statement } ;

break-statement      = "break", ";" ;
continue-statement   = "continue", ";" ;
fallthrough-statement = "fallthrough", ";" ;

return-statement     = "return", [ expression ], ";" ;
expression-statement = expression, ";" ;
empty-statement      = ";" ;
block                = "{", { statement }, "}" ;

expression           = logical-or ;
logical-or           = logical-xor,
                       { ( "||" | "or" ), logical-xor } ;
logical-xor          = logical-and, { "xor", logical-and } ;
logical-and          = equality,
                       { ( "&&" | "and" ), equality } ;
equality             = comparison,
                       { ( "==" | "!=" ), comparison } ;
comparison           = additive,
                       { ( "<" | "<=" | ">" | ">=" ), additive } ;
additive             = multiplicative,
                       { ( "+" | "-" ), multiplicative } ;
multiplicative       = unary, { ( "*" | "/" | "%" ), unary } ;
unary                = ( "+" | "-" | "!" | "not" ), unary
                     | postfix ;
postfix              = primary, { index-suffix | member-suffix } ;
primary              = literal
                     | interpolated-string
                     | identifier, call-suffix
                     | identifier
                     | "[", [ expression, { ",", expression } ], "]"
                     | "(", expression, ")" ;

index-access         = postfix, index-suffix ;
member-access        = postfix, ".", identifier ;
index-suffix         = "[", expression, "]" ;
member-suffix        = ".", identifier, [ call-suffix ] ;
call-suffix          = "(", [ argument-list ], ")" ;
argument-list        = argument, { ",", argument } ;
argument             = [ identifier, ":" ], expression ;
interpolated-string  = '$"', { text | "{{" | "}}" | "{", expression, "}" }, '"' ;

literal              = decimal
                     | boolean
                     | string
                     | character
                     | "null" ;
boolean              = "true" | "false" ;
decimal              = digit, { digit },
                       [ ".", digit, { digit } ] ;
~~~

The value of an expression statement is discarded. This form is primarily
useful for function calls.

## Responsive ConstraintLayout

`ConstraintLayout` positions its direct children using relationships. Each
edge can connect to an edge of `parent` or of a sibling with a `LayoutId`.
Use `LeftTo` and `RightTo` for the horizontal axis, and `TopTo` and `BottomTo`
for the vertical axis. Each axis is solved independently. Add at least one
anchor on each axis for predictable placement.

```xml
<Window Title="Responsive example" Width="560">
    <ConstraintLayout Height="180">
        <Guideline LayoutId="inset" Orientation="Vertical" Percent="6" />
        <TextBlock LayoutId="title" Text="Window size changes the layout"
                   LeftTo="inset.Left" RightTo="parent.Right" RightMargin="16"
                   TopTo="parent.Top" TopMargin="12" Width="Match" />
        <Button Text="Next" Click="Next" Width="100" Height="36"
                RightTo="title.Right" TopTo="title.Bottom" TopMargin="12" />
    </ConstraintLayout>
</Window>
```

- `LeftMargin`, `RightMargin`, `TopMargin`, and `BottomMargin` are pixel
  offsets from the corresponding anchor. With two opposing anchors, a fixed
  or content-sized widget is centered at the default bias of `50`.
  `HorizontalBias` and `VerticalBias` range from `0` (left or top) to `100`
  (right or bottom).
- An integer `Width` or `Height` sets a fixed size in pixels. `Content` (also
  the default) measures the content at the available width. `Match` fills the
  space between both anchors. A missing anchor triggers a warning in the
  Designer. `Match` uses the content size until both anchors are defined.
  Invalid references, duplicate IDs and cycles report their XML location.
- `<Guideline LayoutId="guide" Orientation="Vertical" Percent="40" />`
  creates an invisible line at 40 percent of the container width. For pixel
  offsets, use either `Offset` from the start or `EndOffset` from the end.
  `Orientation="Horizontal"` sets a vertical coordinate.
- `<Barrier LayoutId="after" Edge="Right" References="first,second" Margin="8" />`
  follows the rightmost edge of the named widgets or guides. `Bottom` follows
  the lowest edge. `Left` and `Top` follow the smallest coordinate.
- `<Chain Orientation="Horizontal" References="first,second" Style="Spread" />`
  distributes named siblings along one axis. Their anchors on that axis come
  from the chain. `Spread` divides space before, between and after the
  widgets. `SpreadInside` starts and ends at the anchors. `Packed` groups
  widgets with an optional `Gap` and positions them with `Bias`. `StartTo`,
  `EndTo`, `StartMargin` and `EndMargin` set the chain's bounds. By default
  they span the parent. When members use `Match` on the chain axis, use
  `Weights="1,2"` to split the remaining space proportionally.

Open the [hosted example](../Examples/visual-constraints/arcticc.json) in the
Designer or start it with `arcticc serve Examples/visual-constraints`. The
browser rearranges existing controls when its width or height changes, so
the text in an input remains available.

Freestanding builds support one `ConstraintLayout` as the sole content of
an ordinary `Window` or `Form`, with `TextBlock`, `Button`, and the three
layout helpers. The layout follows the live content area when a managed
form changes size or a standalone form is maximized. This target currently
limits constraint-based content to labels and buttons. Boot screen, desktop
shell, and packaged process windows retain their original layout rules.
See the [freestanding example](../Examples/freestanding-visual-constraints/arcticc.json).

## Command-line interface

Use the development form `dotnet run --project ArcticC -- <command>` or install
the `arcticc` .NET tool.

| Command | Behavior |
| --- | --- |
| `run <source> [-- <args...>]` | Execute a file or stdin source, with optional program arguments. |
| `run --trace <source> [-- <args...>]` | Show the lexer/parser trace, then execute the source. |
| `tokens <source>` | Print tokens without execution. |
| `ast <source>` | Print the parsed representation without execution. |
| `api <source>` | Print public function signatures and type fields declared in the source. |
| `check [--strict] <source>` | Check syntax, imports and type annotations. Add `--strict` to check names, arguments and fields. |
| `pkg <command>` | [Manage versioned libraries](packages.md) and lock files. |
| `install [name[@version]]` | [Install a dependency or restore a project](packages.md#install-a-library). Use `--bundled` for offline libraries. |
| `new <template> <directory>` | [Create a starter project](templates.md). See the choices with `new --list`. |
| `lsp` | Run the [language server](lsp.md) on standard input and output. |
| `dap` | Run the source debugger over standard input and output. |
| `compile <file> [--backend auto\|self\|gcc] [--verbose] [--debug] [--arch anycpu\|x86\|x64\|arm64\|riscv64] [-o <output>] [--gcc <path>]` | Build a hosted native executable. |
| `compile --target freestanding <file> [--layout <file.arcticui>] [--boot-layout <file.arcticui>] [--desktop-layout <file.arcticui>] [--keyboard us\|sl] [-o <image>] [--gcc <path>]` | Build a raw Multiboot image with optional visual layouts and keyboard mapping. |
| `new-system <destination>` | Create a freestanding project using the operating-system template. |
| `disk init <image>` | Create a blank, 1 MiB ArcticC storage image. |
| `image <project> [--format bin\|elf] [--hardware-preview] [--keyboard us\|sl] [-o <image>] [--gcc <path>]` | Build all sources and layouts into one Multiboot image. |
| `test [<file\|directory>]` | Run test scripts in the interpreter. |
| `fmt [--check] <file\|directory>` | Format source files or check their formatting. |
| `repl` | Start an interactive session. |

Use `--help`/`-h` for usage and `--version`/`-V` for the installed version.
Invoking ArcticC with no arguments starts the REPL. For `run`, `--trace` may
appear on either side of the source argument before the `--` separator.
For `compile`, `--layout`, `-o`, `--gcc`, and
`--target freestanding` may appear before or after the source file.

`args()` returns a fresh array of strings for every call. With `run`, it holds
the arguments after `--`, including empty arguments and strings that look like
ArcticC flags. For a hosted executable, it holds the arguments given directly
to the executable. The array starts with the first program argument. With no
arguments, including in the REPL, it is empty.

Program output goes to standard output. Trace output and diagnostics go to
standard error. ArcticC uses these process exit codes:

| Code | Meaning |
| --- | --- |
| `0` | The command completed successfully. |
| `1` | Lexing, parsing, import resolution, or evaluation produced a language diagnostic. |
| `2` | Invalid usage, source-file I/O, or native GCC/toolchain/output failure. |

Diagnostics use `<source>:<line>:<column>: error: <message>` with one-based
positions. Standard input is named `<stdin>` and buffered REPL source is named
`<repl>`.

### Syntax and import checks

`arcticc check <file|->` parses source from a file or standard input and resolves
imports using the same rules as `run`. It checks syntax, imports and type
annotations throughout the program, including dependencies.
A successful check prints `Syntax and imports OK.`. On failure it
reports the first diagnostic at its source location, including locations in
imported files.

Use `arcticc check --strict <file|->` to check names, calls and fields after
resolving imports. The IDE also runs these checks in the editor and during
workspace checks. Both modes leave the program unexecuted.

```arcticc
type Reading { temperature; }
sample = Reading(21);
print(sample.temperatrua);
```

Strict mode flags the misspelled field on line 3. It also reports unknown
variables and functions, unavailable module calls, incorrect argument counts
and invalid named arguments. It accounts for parameter defaults.

The checker treats ordinary assignments anywhere in a scope as possible
bindings. It checks fields when a constructor or a single assignment identifies
the type. Reassignment and dynamic values can leave the type unknown.
Use `run` and `test` to verify initialization order and runtime behavior.

### Tests

`assert(condition)` takes one Boolean. A false condition produces a language
diagnostic at the call site. Both the interpreter and hosted executables can
execute assertions.

`arcticc test` looks for `tests/` under the nearest project manifest, or under
the current directory when it finds no manifest. Pass a directory to search
it recursively for `*.test.arcticc` files, or pass one `.arcticc` file to
execute it as a test. Each test runs with fresh interpreter state and empty
standard input. The command reports each result and a summary. Test failures
return exit code `1`. Invalid usage or a missing test path returns `2`.

### Formatting

`arcticc fmt` normalizes spacing and indentation. It accepts a single
`.arcticc` file or recursively processes the `.arcticc` files in a directory.
The formatter validates syntax and preserves comments and literal text.
`arcticc fmt --check` reports files that need formatting and returns `1`
without writing them.

### Native compilation

Use [Linux cross compilation](linux-targets.md) for ARM64 and RV64.
See [native optimizations](optimizations.md) for the conditions under which
short function calls and collection loops can be specialized. Hosted programs
can also use [worker threads](concurrency.md) through `std:async`.

#### Hosted native target (default)

~~~text
arcticc compile <file.arcticc> [--backend auto|self|gcc] [--verbose] [--arch anycpu|x86|x64|arm64|riscv64] [--debug] [--incremental] [-o <output>] [--gcc <path-to-gcc>]
~~~

Omitting `--target` is equivalent to `--target native`.

`compile` accepts a local source file, expands its local imports and bundled
modules such as `std:math`, and includes them in the native build. It only
creates the executable; it never invokes `run` or launches the result. Native
compilation is supported on Windows and Linux.

Without `-o`, the output is placed beside the input with the same base name and
the target's executable suffix (`.exe` for Windows and no suffix for Linux). A
Windows executable path normally ends in `.exe`. Explicit `--backend self` accepts
an extensionless destination. The parent directory must already exist. ArcticC refuses to replace an existing output file. Compiler scratch
data is kept in an isolated temporary directory; cleanup removes only known
scratch files and removes the directory only when it is empty. Unexpected GCC
scratch remnants are left in that isolated directory rather than deleted
recursively.

The full Windows and Linux x64 distributions build ordinary hosted programs
without a local C compiler. Use `--verbose` to identify direct machine code
or bytecode bundled with the native runtime. `--backend self` requires one
of those paths. The separate `selfhost` command exposes the bootstrap
compiler and its [language subset](../compiler/README.md#language-subset).
Starting in ArcticC 2.1 the bundled hosted runtime supports
[SQLite](sqlite.md) and [routed HTTP servers](sdk.md#routed-applications-and-json-apis).
Use the full CLI's default compiler or `--backend self` for these features.
Both are also available with `arcticc run`. The GCC backend does not support them.

For GCC builds, ArcticC looks for GCC on `PATH`. On Windows it also checks common MSYS2 GCC
locations without changing the user's `PATH`; the confirmed UCRT64 compiler is
`C:\msys64\ucrt64\bin\gcc.exe`, targeting `x86_64-w64-mingw32`. Use
`--gcc <path-to-gcc>` to select another GCC executable. GCC is a trusted
toolchain component, must match the requested target, and runs with the current
user's permissions, so provide only a compiler you trust. Linux compilation
uses the selected GCC toolchain's static C development libraries for regular
programs. Programs using `std:http` or `std:crypto` link against the
corresponding system libraries. [Standard library build dependencies](standard-library.md#network-and-http)

The resulting executable does not need ArcticC, .NET, or GCC at runtime. It
uses the platform's standard operating-system runtime libraries. The full hosted runtime uses
C `long double` for non-integer arithmetic. Decimal
comparisons and formatted numeric output can differ from the interpreter's
.NET `decimal` behavior.

Hosted executables automatically collect unreachable strings, arrays, lists,
dictionaries, and instances during execution, including cycles. The runtime
checks for collection between statements and loop iterations. It preserves
objects reachable from variables, active calls, or loaded modules.

From a development checkout, this PowerShell example compiles and then
explicitly runs the fixed output path:

~~~powershell
$arcticBuild = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("arcticc-native-" + [guid]::NewGuid().ToString("N")))
dotnet run --project ArcticC -c Release -- compile Examples/native-smoke.arcticc -o (Join-Path $arcticBuild.FullName 'native-smoke.exe')
if ($LASTEXITCODE -eq 0) { & (Join-Path $arcticBuild.FullName 'native-smoke.exe') }
~~~

The example imports `std:math`, clamps a value, and runs a small loop. Its
program output is:

~~~text
native clamp: 10
native loop: 0 1 2
~~~

#### Freestanding target

~~~text
arcticc compile --target freestanding <file.arcticc> [--layout <file.arcticui>] [--boot-layout <file.arcticui>] [--desktop-layout <file.arcticui>] [--keyboard us|sl] [-o <image>] [--gcc <path-to-gcc>]
~~~

This target produces a raw x86-32 Multiboot v1 kernel image. Without `-o`, its
path is the source path with a `.bin` extension; a custom output path must also
end in `.bin`. As with hosted compilation, the parent directory must exist and
ArcticC refuses to replace an existing file or directory.

The profile supports assignments, explicit locals, top-level functions with
named and positional arguments, literal defaults, return values, `if`/`else`,
`while`, counted `for`, `switch`, `enum`, `break`, `fallthrough` and `continue`.
Kernels and process packages share these control-flow rules. Collection
iteration, dynamic string interpolation and `std:json` require a hosted
runtime. Top-level functions can be called anywhere in the program.
Names assigned at the top level have global storage. A function's parameters
are local and can shadow globals. Assignments to other names inside the
function use local storage unless a matching global exists. Reading a name
before it receives a value produces a runtime diagnostic.

Values include signed 32-bit integers, Booleans, character and string
literals, and `null`. Addition, subtraction, and multiplication wrap at 32
bits. Division truncates toward zero. Division and remainder detect zero
divisors and signed overflow. Conditions require Boolean values.

`print(first, ...)` and `izpiši(prva, ...)` write comma-separated values to the
QEMU debug console and to the first serial port when present. Use ASCII for
serial commands. CR, LF, and CRLF each produce a single newline character at
input. For redirected QEMU standard input on Windows, send commands with LF or
CRLF.

| Freestanding kernel function | Slovenian alias | Result |
| --- | --- | --- |
| `readChar()` | `preberiZnak()` | Reads one character from the first serial port. Returns `null` when the port is absent. |
| `printMemoryMap()` | `izpisiPomnilnik()` | Writes the Multiboot memory map to the consoles. Each hexadecimal range includes its start address and excludes its end address. |
| `allocateMemory(bytes)` | `dodeliPomnilnik(bajti)` | Reserves a block in available guest RAM and returns its address as a signed integer. Returns `null` for an invalid size, unavailable RAM, or insufficient space. |
| `ticks()` | `utripi()` | Starts the PIT on the first call and returns the counter advanced by IRQ0 at about 100 Hz. The counter returns to zero after 2,147,483,647. |

Allocation uses a single contiguous region below the signed 32-bit address
limit and aligns blocks to 16 bytes. The kernel image and boot data are
reserved. Allocations last until the kernel exits. The firmware map printed
by `printMemoryMap()` describes the boot layout, so its entries stay the
same after allocation.

The compiler asks the trusted GCC toolchain to assemble x86-32 source with
`-m32 -x assembler`, then uses the matching GNU `objcopy` to create the raw
image. Both tools are build-time requirements; neither is needed by the image.
The hosted target remains the default when `--target freestanding` is absent.

#### Operating-system projects

Create a project with **Operacijski sistem** in ArcticC IDE or run
`arcticc new-system <destination>`. **F5** opens the graphical preview in
QEMU. **Zgradi sliko OS** (**Ctrl+Shift+B**) exports `.bin` or `.elf` from
any tab. The CLI accepts the project directory or its `arcticc.json`.

~~~powershell
arcticc new-system .\MojOS
arcticc disk init .\MojOS\system.img
arcticc image .\MojOS --format elf
$disk = (Resolve-Path .\MojOS\system.img).Path.Replace(',', ',,')
$drive = "file=$disk,format=raw,if=ide,index=0"
& $env:ARCTICC_QEMU -machine pc,accel=tcg -m 32M -no-user-config -nodefaults -nic none -device VGA -rtc base=localtime,clock=host -drive $drive -kernel .\MojOS\MojOS.elf
~~~

Set `ARCTICC_QEMU` to the full executable path before using the example
command. The default CLI image format is `.bin`. Both outputs are x86-32
Multiboot kernels and can be loaded by QEMU with `-kernel`. The ELF32 format
also describes its load segment and entry point for a Multiboot loader.

Use `image <project> --hardware-preview` to build a separate raw Multiboot
kernel for an external bootloader. The hardware preview requests a
1024 × 768, 32-bit framebuffer and disables ATA storage access. Keyboard
and mouse input still depend on PS/2-compatible hardware.

In the [reference project](../Examples/freestanding-os), edit
`ui/boot.arcticui` for the splash, `ui/desktop.arcticui` for the shell, and
`ui/layout.arcticui` for the system terminal. Each desktop application has
a folder in `ui/apps/` for its layouts, ArcticC code, and local images.
The OS entry point `src/main.arcticc` imports the app handlers and the
shared modules. For layouts with an adjacent, same-name `.arcticc` file,
import that file from the entry point without an alias to let the Designer
open or create button handlers there. The reference terminal uses a
`<Form Title="Terminal" Terminal="true" />` with the console below its title
bar. Resizing rewraps the transcript and preserves the command history.
Open it from its taskbar pin or **Start → Nadzorna plošča → Terminal**. Use **Enter** to
run a command, **Up/Down** to recall commands, and **Page Up/Page Down** to
scroll through output.

The prompt uses `C:\` to represent the guest's ArcticFS volume. Paths accept
forward slashes or backslashes and double quotes around names with spaces.
Run `help` in the terminal for the implemented command list. For example,
with a guest disk attached, these commands create and display a text file.

~~~bat
md Zapisi
cd Zapisi
echo Zivjo iz ArcticC > pozdrav.txt
type pozdrav.txt
dir
exit
~~~

Use `|` to pass the text output of one command into the next. `find` without
a file reads the result of the previous stage. `more` sends the stream to
the terminal's scrollback. A pipeline can contain up to eight stages, with
4096 bytes of intermediate output per stage. Diagnostics stay visible even
when the next stage filters the text.

~~~bat
type pozdrav.txt | find /i "arcticc" | more
~~~

Save a `.bat` text file on ArcticFS and enter its filename in the terminal.
For example, save this as `pozdrav.bat` and run `pozdrav.bat ArcticC`.

~~~bat
@echo off
echo Zivjo %1 | find "Zivjo"
exit /b
~~~

Batch files support `rem`, `@echo off` and `@echo on`, `%0` through `%9`,
`%*`, `%%`, `goto` labels, `call` for other guest `.bat` files, and `exit /b`.
Use `set NAME=value` to assign a session variable, `set NAME=` to remove it,
and `%NAME%` to expand it. `setlocal` and `endlocal` scope changes to a batch
file. Any open local scopes are restored when the script ends.

`if` supports `exist`, `defined`, and string equality with optional `not`
and ASCII case folding with `/I`. A parenthesized `else` can select between
two single commands. `for` iterates a literal list, or a signed integer range
with `/L`. Use `%i` at the terminal and `%%i` in a batch file. For example:

~~~bat
@echo off
setlocal
set NAME=ArcticC
if defined NAME echo %NAME%
for /L %%i in (1,1,3) do echo %%i
endlocal
~~~

`tree /F` displays files and directories, `fc /C` compares text without
ASCII letter case, and `findstr /L` matches literal text in a file or pipe.
`sort /R` sorts file or pipe input in reverse. Use `pushd` to store the
current directory while changing to another, and `popd` to restore it.

| Command | Freestanding ArcticC OS behavior |
| --- | --- |
| `shift [ /0–/8 ]` | Advance positional arguments inside the current batch file. `%*` remains the original argument list. |
| `cmd /c command`, `cmd /k [command]` | Run in a child command environment. `/C` returns immediately after the command. `/K` stays open in the current terminal until `exit`. |
| `path [directories]` | Set a semicolon-separated search path for guest `.bat` filenames. The current directory is searched first. `path ;` clears the extra directories. |
| `comp file1 file2` | Compare two ArcticFS files byte for byte and report the first difference. |
| `replace /y source destination` | Replace one existing guest file with the contents of another. `/Y` confirms the replacement. |
| `xcopy source destination [/s] [/e]` | Copy ArcticFS files and directory trees. `/S` copies nonempty folders and `/E` includes empty folders. Existing destination files cause a preflight error. |
| `chkdsk [C:]` | Reread and validate the ArcticFS catalog and display usage counts. |
| `verify [on\|off]` | Show or set readback verification for writes to ArcticFS. |
| `systeminfo` | Show the guest architecture, available allocator memory, display dimensions, uptime ticks and storage availability. |
| `shutdown /s /t 0`, `shutdown /r /t 0` | Power off or restart the local QEMU reference PC detected by the kernel. |
| `color [hh]`, `prompt [text]`, `title [text]` | Change the terminal palette, prompt or title. With no arguments the command restores its default. |
| `pause`, `doskey /history` | Wait for a key or show session command history. The `pause` wait is capped at 60 seconds. |
| `chcp [65001]`, `mode [con]` | Display the UTF-8 code page or the current console grid dimensions. |
| `attrib [+R\|-R] [+A\|-A] file` | View or change persistent ArcticFS read-only and archive flags. Read-only files cannot be overwritten, moved or deleted through the filesystem APIs. |
| `fsutil volume diskfree C:`, `fsutil fsinfo volumeinfo C:` | Report available record capacity and ArcticFS volume information. |
| `subst [X: path]`, `subst X: /d` | List, add or remove a session drive alias. Explicit paths on the alias stay inside its mapped root. Entering `X:` switches to the mapped directory and the prompt shows its canonical `C:` path. |
| `label [C: [name\|/d]]` | Display, persist or clear the private guest volume label. Label changes are available on the reference QEMU platform. |
| `diskpart /s file` | Run read-only `list`, `select` and `detail` statements for the private ArcticFS disk and volume. The guest image uses an unpartitioned layout. |
| `format C: /q /y` | Explicitly empty the catalog of the private ArcticFS volume on the reference QEMU platform. The volume header and label are preserved. |
| `assoc [.ext[=type]]`, `ftype [type[=command]]` | Manage guest associations and command templates for the current session. An empty assignment removes the entry. |
| `start /wait file [arguments]` | Run a guest `.bat` file or its associated command synchronously. A template can use `%1` for the file and `%*` for the remaining arguments. |
| `driverquery [/v] [/fo table\|list\|csv] [/nh]` | Read the built-in driver registry and report the current state of guest devices and storage. |
| `proc list`, `proc run name-or-path [--background]`, `proc ps`, `proc stop pid` | List the embedded programs, start an embedded program or `.acapp` file in an isolated address space, inspect active background processes or stop one by PID. |
| `proc receive path.acapp` | Receive one package over COM1, validate it and install it on the guest volume. |
| `proc install path.acapp bytes`, `proc data hex`, `proc commit`, `proc cancel` | Stage, validate and install a package through terminal commands, or cancel the current transfer. |
| `print [file]`, `print /d:com1 file`, `print /c job-id`, `print /flush` | List, enqueue, cancel or transmit jobs in the guest RAM print spool. The output transport is COM1. |
| `bcdedit /enum`, `bcdedit /timeout seconds` | Inspect the persistent ArcticC boot profile or set a 0–30 second delay before the desktop appears. |
| `chkntfs C:`, `chkntfs /c C:`, `chkntfs /x C:`, `chkntfs /d` | Inspect the private volume startup check, enable or exclude it, or restore the default. Ordinary filesystem operations still validate the catalog when they open it. |
| `robocopy source destination [/s] [/e] [/l]` | Copy ArcticFS directory trees, preserve equal files and update changed writable destinations. `/L` shows the plan without writing. |
| `recover file` | Read a valid private disk record directly, even when another invalid record prevents ordinary catalog mounting. Recovered text goes to the terminal or pipeline. |
| `openfiles /query` | List the ArcticFS file paths of open guest document tabs. Untitled tabs have no associated file. |
| `wmic os get [properties] [/value]`, `wmic logicaldisk get [properties] [/value]` | Read current local guest system or volume properties. |
| `break [on\|off]` | Control whether Ctrl+C interrupts guest batch execution. |
| `schtasks /create /tn name /tr script.bat`, `/run`, `/query`, `/end`, `/delete` | Manage bounded, session-local batch jobs. An optional `/sc once /st HH:mm` runs once at a matching local time. Jobs advance cooperatively while the terminal is visible. |
| `tasklist`, `taskkill /pid id [/f]` | Show guest script job IDs and states or stop a queued or running job between commands. |
| `icacls file [/deny Everyone:W\|/remove:d Everyone]` | Inspect or change the persistent file mutation policy for the guest's `Everyone` principal. |
| `cacls file [/e /p Everyone:R\|F]` | Inspect the same ACL, or grant read-only or full guest access. |
| `convert C: /fs:arcticfs2` | Upgrade a private ArcticFS v1 volume on the reference QEMU platform. Stamp and verify all record checksums before committing the new header version. |
| `compact [/c\|/u] file` | Query, enable or disable lossless payload compression on an ArcticFS v2 file. A file still occupies one fixed record. |
| `mklink link target` | Create an ArcticFS v2 symbolic link to an existing regular guest file. Reads and writes resolve the target. Removing the link leaves its target intact. |
| `gpresult /r [/scope computer\|user]` | Report the ArcticC startup configuration and last applied boot checks, or the effective local file policy for `Everyone`. |
| `sc create name binpath= script.bat`, `sc start name`, `sc query [name]`, `sc stop name`, `sc delete name` | Register and control session-local guest script services. They run cooperatively through the guest scheduler and have a separate namespace from scheduled tasks. |

Each invocation has a shared budget of 512 processed lines and can run up to
four batch files deep. Scripts use the same ArcticFS text-file limit as other
guest files.
ArcticFS filenames are case-sensitive. The command set covers the compared
Windows `cmd help` names with ArcticC-specific options and data models. File
compression and file links require v2. The IDE can attach v1 and v2 images.
The v2 checksum verifies the contents of each raw catalog sector before the
filesystem interprets its record metadata or decompresses its payload.

#### User processes and drivers

In a freestanding desktop with a terminal, `proc run hello` runs a 32-bit
program at privilege level 3. Each process slot has a separate
page directory, a read-only program page and a writable private stack page.
The kernel and device memory are privileged. A foreground run waits for the
program and ends it after 100 PIT ticks if it fails to exit. The desktop,
its event handlers and batch jobs run in kernel mode.

Start `proc run stevec --background` twice to see two copies of the reference
counter. Up to two background processes share one CPU in round-robin slices
of up to two PIT ticks. The PIT suspends a slice even if the program is busy,
and the desktop handles input between slices. `proc ps` lists active PIDs,
program names and completed slices. `proc stop <pid>` stops that program only.
Background PIDs start at 3 and are not reused in the current boot.

Register ArcticC user applications in the freestanding project's `arcticc.json`.
Each key is a terminal command name and each value is a project-relative
`.arcticc` source path. F5 and `arcticc image` compile these sources separately
and include their executable images. The reference OS project registers
`"applications": { "pozdrav": "pozdrav.arcticc" }`. Run `proc run pozdrav`
in its terminal to see the greeting and process ID.

~~~arcticc
import "std:process" as proces;

izpiši("Živjo iz ArcticC! PID = ");
izpiši(proces.pid());
izpiši("\n");
~~~

The user target supports the core freestanding syntax, `print(first, ...)`, and
`izpiši(prva, ...)`.
`std:process` provides `pid()`, `ticks()` and `exit(code)`. The program exits
with status zero at the end of its top-level code. Each compiled image,
including its runtime and string literals, must fit in a 4 KiB program page.

#### Installing and updating an application on disk

Run the OS with **F5**. In the IDE, open the application's `.arcticc` source
or its ProcessWindow layout in the Designer. Choose **Aplikacija → Namesti
ali posodobi v QEMU**, then set its ID, display name, version and icon.
The IDE builds the package and sends it to the running guest over a separate
local serial channel. The guest validates it and stores it in `/apps/<id>.acapp`
on its ArcticFS v2 disk. The ID is the same when updating an existing app.

In the guest, choose **Start → Nadzorna plošča → Nameščene aplikacije**. Select the app and click
**Zaženi**. To remove an app, close its running windows, select it, and choose
**Odstrani → Potrdi**. Reopening the OS with the same virtual disk preserves
the app list and installed versions. Edit the launcher layout in the Designer
using `aplikacije.arcticui` and its `<InstalledApps>` control.

A freestanding desktop with a terminal can also query the catalog through
`std:system.installedAppCount()` and the zero-based `installedAppName(index)`,
`installedAppVersion(index)`, `installedAppPath(index)` and `installedAppIcon(index)`
functions. An invalid index returns `null`. Use `launchApp(path)` to start a
package and `uninstallApp(path)` to remove a package from `/apps`. Close its
running processes before requesting removal.

##### Manual package transfer

Build an independent package with `arcticc app build pozdrav.arcticc`, or open
the source in the IDE and choose **Aplikacija → Prevedi v .acapp**. Upgrade a
legacy guest volume once using `convert C: /fs:arcticfs2` in its terminal.
Create the destination folder with `md C:\apps` if needed.

While the F5 guest is running, choose **Aplikacija → Pripravi .acapp za QEMU**
and select the package. Run these commands in the guest terminal:

~~~text
proc receive C:\apps\pozdrav.acapp
proc run C:\apps\pozdrav.acapp
~~~

Build and transfer a new package to the same path to update it while the OS
is running. A process that already started keeps its private copy of the
code. The next launch reads the version currently on disk. A successful
installation publishes the new catalog entry only after the new data has
been read back and checked.

`arcticc app script pozdrav.acapp C:\apps\pozdrav.acapp` prints transfer
commands for the guest terminal. If you save them as batch scripts, split them
to fit the normal ArcticFS text record size. An `.acapp` package
contains a 24-byte little-endian header with a format version, code length,
entry offset and CRC-32, followed by user-mode code. The optional CLI
arguments `--name "Števec" --version 1.0 --icon counter` include display
metadata in the package checksum. Icon choices are `app`, `counter`, `tool`
and `document`. Code and metadata must fit in the 4120-byte package limit.
Legacy packages still run and appear under their filename in `/apps`.

#### Windowed applications

Open `ui/apps/stevec-okno/stevec-okno.arcticui` in the IDE Designer to change the title, size,
colors or button of the reference app. A `<Form ProcessWindow="true">`
layout belongs to the `.arcticc` source with the same base name. Keep the two
files together or place the layout in `ui/` and the source in `src/`. A double-click
on a button opens or creates its parameterless `Click` function in that
source. A process window supports a vertical `StackPanel` with a `TextBlock`
and one `Button`. Use **Slika gumba (.png)** in the Designer to give the
button a PNG. The compiler stores the image inside `.acapp`, scaled to fit
24 × 24 pixels and reduced to a palette of up to 16 colors with transparency.
Keep the button's `Text` as the accessible action label and the guest's
taskbar hover hint. The application code and window data share a 4096-byte
process page, so the image contributes to that limit.

Install `ui/apps/stevec-okno/stevec-okno.arcticc` from the IDE and launch it from **Nameščene
aplikacije**. The app opens
its window after its top-level code finishes. Process Forms have title bar
controls and can be restored using their taskbar entry from the desktop.
The desktop delivers the
button's clicks to the process, which calls the function named in `Click`.
`std:ui.setText(value)` updates the window label with a string or integer.
The label holds up to 64 UTF-8 bytes. Closing the window stops the owning
background process. Two instances keep independent state and can remain open
at the same time.

`proc run isolation` checks both stacks after writing different values to
the same virtual address. `proc run fault` and `proc run io` check that the
CPU traps an attempt to read kernel memory or access a hardware port.
`proc run readonly` checks the program page's write protection.
`proc run timeout` checks that the kernel can stop a stuck user program.

User programs enter the kernel with `int 0x80`. EAX holds the call number
and receives the result. EBX and ECX carry arguments when needed.

| EAX | Call | Arguments and result |
| --- | --- | --- |
| 1 | `write` | EBX points to user bytes, ECX gives the count. Returns the byte count accepted for display. Each call accepts up to 256 bytes, with a buffer of 1024 bytes per foreground run or background slice. |
| 2 | `getpid` | Returns the current PID. Foreground runs use 1 or 2. |
| 3 | `exit` | EBX supplies the unsigned status displayed by `proc`. |
| 4 | `ticks` | Returns the current PIT tick count. |

An invalid write range returns `-14`, a write that exceeds the limit returns
`-90`, and an unknown call returns `-38`. Assembly demos and compiled ArcticC
applications use the same process table. The kernel copies each program into
the read-only page at `0x40000000` when it starts. Its stack occupies
`0x403fe000` through `0x403fefff`.

The kernel's static driver registry describes the built-in hardware and the
callbacks they expose. The serial and PIT drivers use it for initialization,
and `driverquery` uses the same registry to show device state. Drivers run
in kernel mode and are included when building the image.

To add an app, give a Start menu button or a button in a desktop application
an `Open` path to an `.arcticui` `Window` or `Form`. Resolve the path from the layout
containing the button. Use **Odpri postavitev** in Designer Properties to pick
the file. The guest returns to the previous window when a linked application
closes.

~~~xml
<Button Text="Beležka" Open="belezka.arcticui" />
~~~

An application Window can use static controls, a counter, or one text input.
A counter handler accepts and returns an integer, displayed as `{counter}`.
A text handler accepts the input and returns text, displayed as `{result}`.
Each app keeps its values while you switch views during the current session.
The desktop shows one app at a time, and all handlers run within the kernel.

Keep UI entry points in `main.arcticc` and extract shared backend logic into
modules. Freestanding builds resolve project-local and manifest dependency
imports. A namespaced module exposes its `export func` declarations and
keeps its other functions and data private to that module. Its top-level
initialization runs once, at its first import.

~~~arcticc
import "./sistem.arcticc" as sistem;

func IzvediUkaz(ukaz) {
    return sistem.obdelajUkaz(ukaz);
}
~~~

`std:system` supplies `uptimeTicks()` (100 Hz), `memoryAvailable()`
(remaining bytes in the contiguous allocation arena), and `localDate()`
and `localTime()` (`YYYYMMDD` and `HHMMSS` integers, or `null` when the RTC
cannot supply a value). `std:memory` supplies checked byte buffers for
application and kernel logic.

| `std:memory` function | Behavior |
| --- | --- |
| `available()` | Largest byte buffer that can currently be allocated. |
| `allocate(bytes)` | Allocate a zero-filled buffer, or return `null` if unavailable. |
| `length(buffer)` | Return the buffer length, or `null` for an invalid handle. |
| `readByte(buffer, offset)` | Return a byte or `null` for an invalid handle or offset. |
| `writeByte(buffer, offset, value)` | Write a byte from 0 to 255 and return success. |
| `copy(destination, destinationOffset, source, sourceOffset, count)` | Copy bytes across valid ranges, including overlapping ranges. |
| `release(buffer)` | Return a buffer to the allocator and invalidate all copies of its handle. |

#### Freestanding logging

Import `std:log` in the kernel or in a module linked into the kernel.

~~~arcticc
import "std:log" as log;

log.info("boot", "Initialising the desktop");
log.warn("storage", "No volume attached");
log.error("display", "Framebuffer unavailable");
~~~

`info(category, message)`, `warn(category, message)`, and
`error(category, message)` accept text and return whether the arguments fit
the record. A category may use up to 64 UTF-8 bytes and a message up to 256.
Each serial record includes the guest's 100 Hz tick counter and severity.
The IDE interprets those ticks on the guest timeline.

`panic(category, message)` attempts to write an error record and raises an
x86 invalid-opcode exception at the call site. Use it for an unrecoverable
kernel condition. **Diagnostika jedra** can archive the exception and its
source location from the matching debug build. This API is available to
kernel code. Isolated `.acapp` programs retain their own process interface.

#### Persistent storage and files

The operating-system template sets `"storage": "system.img"` in `arcticc.json`.
This relative path names a virtual disk file inside the project. The IDE
creates it on the first preview, validates its format, and attaches it as the
primary IDE master in QEMU. The storage image is separate from the exported
Multiboot kernel. Keep the same image to retain files between boots. Projects
without `storage` can continue to boot without a virtual disk.
The IDE creates new preview images as ArcticFS v2. To save drawings or
install packages on an existing v1 guest image, run
`convert C: /fs:arcticfs2` once in its terminal.
The IDE holds an exclusive reservation while its QEMU guest uses the image.
The empty `.arcticc-storage-*.lock` file beside the image may remain after exit.

The reference OS prepares these folders on its ArcticFS volume at startup:

~~~text
/
├── sistem/
│   ├── gonilniki/
│   └── nastavitve/
├── programi/
├── programski-podatki/
└── uporabniki/
    ├── javno/
    └── uporabnik/
        ├── namizje/
        ├── dokumenti/
        ├── prenosi/
        ├── slike/
        ├── glasba/
        └── videi/
~~~

The terminal shows the guest root as `C:\`. Existing folders and files keep
their paths. A volume with an existing `/namizje` folder continues to use it
for desktop items. Missing folders are created at startup when their paths
are available and the catalog has free records.

Open **Datoteke** from **Nadzorna plošča** to browse the guest disk. The left
pane shows the folder tree. Select a folder to see its immediate children on
the right, or use its arrow to expand or collapse that part of the tree. A
double-click in the right pane enters a folder or opens a document in
**Beležka**. Supported PPM drawings open in **Pregledovalnik slik**.
Closing the document or image returns to the same folder. **Upravljanje
datotek** opens the create and move tools.

The Designer's `FileExplorer` widget represents the two panes. The live
folder tree is built from the guest disk in the QEMU preview.

In **Beležka**, click the folder icon to open the document picker. Select a
folder to enter it, use **Nadrejena** to move up, and choose a file to open.
**Shrani kot** uses the same browser and lets you select an existing file or
enter a filename in the chosen folder. Use **Nova mapa** to create a folder
inside the current one. The dialog opens the new folder and keeps the filename
already entered. Replacing an existing file requires confirmation. Use **+**
to open a new tab and **×** to close one.
When a tab contains edits, choose **Shrani**, **Zavrzi**, or **Prekliči**.
Saving an unnamed document opens the save picker. Opening a file while the
current tab has edits uses a free tab so the draft stays available. Each tab
keeps its own path, draft and cursor while the system runs. Only saved files
survive reboot.
From **Datoteke**, use **Upravljanje datotek** to create a folder, choose a
source file, or move it to a destination such as `/arhiv/belezka.txt`. Edit
the explorer layout and its tools in `ui/apps/datoteke/`. The folder holds
`datoteke.arcticui`, `upravljanje-datotek.arcticui`, and the ArcticC handlers.
The Notes layout and its load and save logic are together in
`ui/apps/belezka/`.

The reference desktop also includes an integer calculator, display settings,
system information, a stopwatch, and Help. Display settings can select a
fixed guest display mode for the current boot or restore automatic selection.
The stopwatch shows hundredths of a second and updates when you request a
reading. `ui/desktop.arcticui` defines the Start menu. It opens
`ui/nadzorna-plosca.arcticui`, which groups the built-in applications and contains
their launch buttons. Closing a built-in application launched from that window
returns to the Control Panel. Closing the Control Panel returns to the desktop.
All reference apps use the `Form` title bar with minimize, maximize, and
close controls. Select a minimized form's taskbar
icon to restore its previous size and state, including the selected folder
or an unsaved draft.

| Application | What it does |
| --- | --- |
| **Iskanje datotek** | Find files by part of an ArcticFS path and cycle through the matches. ASCII letters match regardless of case. |
| **Koš** | Move a file to `/kos` on the same virtual disk and restore it to its original path. Restoration preserves existing files at the destination. |
| **Upravitelj opravil** | List active background PIDs, inspect a process, and stop it by PID. |
| **Upravljanje diska** | Inspect the virtual disk size, volume label and free catalog slots, and check the ArcticFS catalog. |
| **Nameščene aplikacije** | Browse packages on the guest disk, view their names and versions, launch them, and confirm removal. |
| **Risanje** | Draw with the mouse, choose a color or eraser, and save or reopen a drawing on ArcticFS v2. |
| **Pregledovalnik slik** | Open a binary PPM image produced by Risanje. Both tools use a 40 × 28 RGB raster and default to `/risba.ppm`. |

The layouts are editable in the ArcticC Designer. Each app's click handlers
and related code live alongside its layout in `ui/apps/`.

The Control Panel displays each application with an icon and name. The reference
desktop shows the Control Panel shortcut by default. The **Pokaži bližnjice**
option in the desktop context menu controls its visibility. Items saved in the
active desktop folder are displayed independently of this option.
Toolbars, installed application
actions and file dialog controls use icons. Move the pointer over an action
to read its name in the taskbar. Button artwork in the layouts can be changed
with the Designer's **Slika gumba (.png)** property.

A desktop layout can enable a right-click menu with `ContextMenu="true"`
on its `Window Role="Desktop"`. On the bare desktop, this menu can resize,
hide and sort application shortcuts from Start, refresh the desktop, change
its background color, and open the console or the configured settings and
New window. The reference **Novo** window creates folders and empty text
documents in the active desktop folder on the guest virtual disk. The reference desktop
shows the new items as soon as creation succeeds. Double-click a folder to
browse its contents or a text file to open it in **Beležka**. Existing names
stay reserved.

In a freestanding program, `import "std:fs" as fs;` provides these operations.
Paths are absolute and case-sensitive. `/` is the root and `entry` enumerates
direct children by zero-based index. Failed operations return `false` or
`null` as appropriate.

| Freestanding `std:fs` function | Behavior |
| --- | --- |
| `available()` | Check that the ArcticC storage image is available. |
| `exists(path)`, `isFile(path)`, `isDirectory(path)` | Check for a path, a file, or a directory. |
| `makeDirectory(path)` | Create a directory under an existing parent. |
| `childPath(directory, name)` | Join an absolute ArcticFS path and a single child name, or return `null` for an invalid result. |
| `readText(path)` | Read UTF-8 text or return `null`. |
| `writeText(path, text)` | Create or replace a text file and report success. |
| `move(source, destination)` | Move a file to a full destination path under an existing parent. |
| `entry(path, index)` | Return a child's absolute path or `null`. |
| `remove(path)` | Remove a file or an empty directory. |
| `findFile(query, index)`, `findFileCount(query)` | Find or count guest files whose paths contain `query`, excluding `/kos`. |
| `trashFile(path)`, `restoreFile(path)` | Move a guest file to the trash or restore it using its original absolute path. |
| `trashEntry(index)`, `trashCount()` | Enumerate original absolute paths in the trash or count them. |

ArcticFS uses a 1 MiB raw image. Sector zero begins with `ARCTICFS` and a
little-endian 32-bit version number. Sectors 1 through 64 hold one entry
each. Each entry can hold up to 64 bytes of path and 432 bytes of UTF-8 text.
The `arcticc disk init` command creates a version 1 image. In version 2 a record also stores its CRC-32,
and the record can store a compressed text payload, a symbolic file link or
a reference to up to 4120 bytes of binary data. Binary entries use sectors
outside the catalog and alternate between two reserved areas during updates.

The example below builds in an isolated output directory and connects the
first QEMU serial port to standard input and output. It runs without a disk
or network device.

~~~powershell
$freestandingBuild = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("arcticc-freestanding-" + [guid]::NewGuid().ToString("N")))
$image = Join-Path $freestandingBuild.FullName 'freestanding-console.bin'
dotnet run --project ArcticC -c Release -- compile --target freestanding Examples/freestanding-console.arcticc -o $image
if ($LASTEXITCODE -eq 0) {
    & qemu-system-i386 -machine 'pc,accel=tcg' -m 32M -no-user-config -nodefaults -display none -monitor none -serial stdio -nic none -no-reboot -device 'isa-debug-exit,iobase=0xf4,iosize=0x04' -kernel $image
    if ($LASTEXITCODE -ne 33) { throw "Unexpected QEMU exit code: $LASTEXITCODE" }
}
~~~

`qemu-system-x86_64` accepts the same flags. At the `arcticc> ` prompt,
`mem` prints the map, `alok` reserves 4096 bytes, and `tick` prints the timer
counter. Change `-m 32M` to `-m 64M` to compare the maps. `quit` returns from
the kernel program. QEMU returns `33` on normal completion and `35` on a
runtime diagnostic through the emulated debug-exit device.

The output-only greeting can also run with `-serial none -debugcon stdio` in
place of `-serial stdio`. [Greeting source](../Examples/freestanding-hello.arcticc)

#### Freestanding visual layouts

With `--layout`, the compiler reads the same `.arcticui` markup used by
the IDE designer. The boot profile supports `Window`, `StackPanel`,
`TextBlock`, one `TextBox`, and `Button`. It uses the layout's text,
dimensions, font sizes, and `#RRGGBB` colors. The reference layout size is
1024 × 768. In the native QEMU window, the framebuffer adapts to the selected
display mode.
`StackPanel` places controls vertically by default. Set `Orientation="Horizontal"`
on an ordinary panel to put controls in a row. Explicit child widths reserve
space in the row, and children without a width share the space left over.
Set `Workspace="true"` on an application window opened from the freestanding
desktop to fill the area above the taskbar with its background and align the
reference content at the top. Set `Multiline="true"` on its `TextBox` for line
breaks, cursor navigation and scrolling to keep the cursor visible. Enter
inserts a line break. The arrow keys, Home and End move the cursor, and
Delete and Backspace remove text. A `Button`
with `ResultTarget="Input"` replaces the editor contents with the handler's
returned text. Returning `null` leaves the editor contents unchanged. A button
without this attribute continues to show its result in `{result}`.

In a desktop application, add one `<PixelCanvas Width="480" Height="336" />`
for drawing, or enable **Samo prikaz slike** in the Designer to add
`ReadOnly="true"` for viewing. Width must be a multiple of 40 from 160 to
640, and height a multiple of 28 from 112 to 448. The dimensions scale the
same 40 × 28 raster. Use freestanding `std:system` functions `canvasColor(rgb)`
and `canvasClear()` to edit it, `canvasSave(path)` and `canvasLoad(path)` to
store and retrieve it, and `imageView(path)` to load the separate read-only
raster.

A desktop application `Form` or workspace `Window` can contain one
`TabStrip` and one editor. Give
the strip two to six labels separated by `|`, for example
`<TabStrip Labels="Dokument 1|Dokument 2|Dokument 3" />`. The runtime gives
each tab its own text, cursor, scroll position and result. An optional
second `TextBox` with `DocumentPath="true"` adds a single-line path field
for each tab. Existing click handlers still receive the editor text.
A three-argument click handler receives the editor text, the path text
(empty when the field is omitted), and the one-based tab number. Return
text from a button with `ResultTarget="Input"` to load a document into the
selected tab.

Set `SaveDocument="ShraniDokument"` on the `TabStrip` to show the new-tab and
close controls. The number of labels sets the capacity. The handler takes
`input`, `path`, and the one-based tab slot, and returns `true` after a successful
save. A toolbar button with the same `Click` handler records whether the save
succeeded. If saving from the close prompt fails, the document stays open.

A managed workspace with a `DocumentPath` TextBox can use a `Button` with
`FileDialog="Open"` or `FileDialog="SaveAs"`. `Open` uses a `Click` handler
that takes the selected path, or takes `input`, `path`, and the one-based tab
slot. It returns the loaded text or `null` when the file cannot be opened.
`SaveAs` uses the tab strip's `SaveDocument` callback. The `DocumentPath`
field displays the active file path and the picker changes it after success.

Set `CornerRadius="12"` on a supported control to round its edges. The radius
is measured in pixels and fits inside the control's bounds. A button can use
`Image="open-note.png"` to display a PNG from the layout's folder or one of its
subfolders. The image keeps its proportions and transparency. An action
button centers it and keeps `Text` as its accessible name and hover hint.
A Start menu entry displays its name alongside the icon.

Use **Razmik med črkami (px)** in the Designer or add `LetterSpacing="-2"`
in markup to set the spacing between glyphs. Values from `-3` to `8`
are supported. An omitted setting inherits from the parent, and `0` restores
the font's standard advance. Freestanding layouts without an authored value
tighten the smallest text by 1 pixel and larger text by 2 pixels. The browser
uses the native CSS `letter-spacing` property for authored values.

The guest renders printable ASCII and `ČčŠšŽž` from precomputed grayscale
glyph coverage derived from Noto Sans Mono. It blends the glyphs with the
colors beneath the text. Text uses an ASCII base letter for other diacritics
when available. Unsupported characters appear as `?`.

In layouts without a `TextBox`, a `TextBlock` can include one `{counter}`
marker in its text. Each marker
displays the same signed integer, starting at `0` on boot. A `Button` with
`Click="Povecaj"` calls the top-level ArcticC function `Povecaj` when the
left mouse button is pressed inside its bounds. The function takes the
current counter as its only argument. Its integer return value replaces
the counter. Other return types keep the current value and print a serial
diagnostic. For example, the following function increases the displayed
value by one on every click.

~~~arcticc
func Povecaj(vrednost) {
    return vrednost + 1;
}
~~~

With a `TextBox`, click the field or press **Tab** to focus it. In the
localhost preview, type `č`, `š` and `ž` using your keyboard layout.
In QEMU's graphical window opened from the IDE, the guest uses Slovenian
QWERTZ. The physical keys immediately to the right of **P** and **L**
type `š` and `č`. The key directly to the left of Enter on a Slovenian
keyboard types `ž`. Select this mapping for a command-line image with
`--keyboard sl`. The default command-line mapping (`--keyboard us`)
offers **AltGr+C**, **AltGr+S**, and **AltGr+Z** for these letters.
Shift and Caps Lock control upper and lower case. **Backspace** deletes
the last character, **Esc** clears focus, and
clicking elsewhere also clears focus. The input is a single line of up to
128 characters. Typed text and the caret default to black on a light field
and white on a dark field. Set **Barva vnosa** in the designer or
`InputForeground` in XML to give the input its own color. `Foreground` sets
the label color. On a button click, its function receives the current input
as an immutable string. Its string return value updates every
`TextBlock` with a `{result}` marker. Each result marker displays as much of
the string as fits on its line. Other return types keep the displayed result
and print a serial diagnostic. The [text input example](../Examples/freestanding-visual-input)
returns the argument unchanged.

The kernel runs top-level ArcticC statements before displaying the main
layout. An optional `boot.arcticui` displays a loading screen during
startup. It accepts a `Window` with `StackPanel` and `TextBlock` widgets for
static design. The IDE includes it automatically when it is next to
`layout.arcticui`. Use `--boot-layout <file.arcticui>` alongside
`--layout <file.arcticui>` when compiling from the command line.

An optional `desktop.arcticui` opens after boot. It uses a `Window` with
`Role="Desktop"`, a `StackPanel` with `Role="Taskbar"` and a button
with `Role="Start"`, plus a `StackPanel` with `Role="StartMenu"`. The
taskbar docks to the bottom, and the Start menu opens above it. A button with
`Role="Settings"` opens the main layout with the handlers in `main.arcticc`.
When the main layout is a terminal, an `Open="layout.arcticui"` route can
open it instead, as in the reference Control Panel. Open `desktop.arcticui` in the designer
to edit its colors, labels and dimensions. The IDE includes it automatically.
From the command line, pass `--desktop-layout <file.arcticui>`.
Run the image with QEMU Standard VGA (`-device VGA`) and the emulated PS/2
mouse and keyboard. The [diskless counter example](../README.md#freestanding-visual-counter)
includes the full QEMU command. In the IDE, set `"target": "freestanding"`
in `arcticc.json`. The IDE looks beside the manifest for `main.arcticc` and
`layout.arcticui`, then looks in `src/` for the source and `ui/` for the layout.
Set `ARCTICC_QEMU` to the full executable path if QEMU is outside PATH, then
press **F5** to build and boot the project.
The [LAN settings example](../Examples/freestanding-visual-lan) demonstrates
an application-style panel and its local button handler.

Use **V brskalniku** (**Ctrl+F5**) or
`arcticc serve <project> --pixels --host localhost` for a 1024 × 768
framebuffer in the browser. The preview builds the project, starts
QEMU with the project's optional storage image and without a network adapter,
and serves its lossless framebuffer on loopback. The browser forwards clicks and supported
keystrokes to the guest. The kernel handles the input and updates
`{counter}` or `{result}`. When the page shrinks to fit the window,
the image retains its aspect ratio.

Save `layout.arcticui`, `main.arcticc`, `boot.arcticui`, or `desktop.arcticui` to reload this pixel preview on
the same localhost address. It keeps the last working guest when a build
fails. On a successful reload it stops that guest, starts the new image, and
resets the guest's state.

The HTML renderer is available through `arcticc serve <project> --host localhost`
without the pixel option. It interprets the handlers for a localhost
preview of the same layout and preserves their state across clicks.
Restart the HTML preview to load design or source edits.

#### Desktop wallpaper

The reference OS and new System projects use the original `ui/antarktika.png`
photo split into six SVG layers in `ui/wallpaper/`. Each
SVG embeds a transparent PNG containing its original pixels. Open
`ui/desktop.arcticui` in the Designer and select **Namizje** to edit the layers.
Layers can use local PNG or SVG files.

~~~xml
<Window Role="Desktop" Title="ArcticC OS" WallpaperCanvasWidth="1672" WallpaperCanvasHeight="941" WallpaperFit="Cover">
    <WallpaperLayer Image="wallpaper/izvirnik-nebo.svg" ZIndex="0" X="0" Y="0" Width="1672" Height="584" />
    <WallpaperLayer Image="wallpaper/izvirnik-luna.svg" ZIndex="10" X="594" Y="153" Width="259" Height="244" />
    <WallpaperLayer Image="wallpaper/izvirnik-utrinki.svg" ZIndex="20" X="822" Y="26" Width="574" Height="379" />
    <WallpaperLayer Image="wallpaper/izvirnik-gore-in-voda.svg" ZIndex="30" X="0" Y="383" Width="1672" Height="558" />
    <WallpaperLayer Image="wallpaper/izvirnik-led.svg" ZIndex="40" X="376" Y="597" Width="1296" Height="344" />
    <WallpaperLayer Image="wallpaper/izvirnik-medved.svg" ZIndex="50" X="939" Y="376" Width="260" Height="284" />
</Window>
~~~

Layer coordinates are pixels within `WallpaperCanvasWidth` and
`WallpaperCanvasHeight`. The default canvas is 1024 × 768. `WallpaperFit="Cover"`
preserves the scene's aspect ratio and crops around the center to fill the screen.
`Stretch` is the default and scales each axis independently.

The desktop draws higher `ZIndex` values in front of lower values. At equal
depth, later layers draw in front. Layers keep their alpha transparency and
sit below desktop controls, files and windows. Use `BackgroundImage` for a
centered PNG or SVG base behind the layers, and `Background` for the color
under transparent pixels. A single legacy PNG wallpaper retains centered cover.

SVG support covers static shapes, common paths, local linear gradients,
transparency, and PNG data embedded in `<image href="data:image/png;base64,…">`.
The build renders the artwork into a single compact framebuffer
image. Save the layout and press **F5** to preview it in QEMU. The browser pixel
preview reloads `desktop.arcticui` and its referenced artwork when they change.
From the running desktop, use **Prilagodi** to switch between the project
wallpaper and the built-in solid colors.

The reference desktop also has a moving comet layered over the photo. Change
its path in `desktop.arcticui` using the wallpaper canvas coordinates. The
first flight starts five minutes after the desktop starts and repeats every
`IntervalSeconds`.

~~~xml
<WallpaperAnimation Image="wallpaper/komet.svg" X="1360" Y="36" ToX="850" ToY="251"
                    Width="112" Height="48" IntervalSeconds="300" DurationMs="1600" />
~~~

Use one `WallpaperAnimation` directly under the desktop `Window`. The sprite
supports transparent PNG or SVG artwork. It moves in a straight line and
disappears after `DurationMs`. The compositor updates the affected areas and
draws windows and desktop controls over the animation.

#### Taskbar application icons

Place a `Button` with `Open` directly inside the desktop `Taskbar` to pin an
application. The reference project pins **Datoteke**, **Beležka**, **Terminal**,
and **Nadzorna plošča**. Set `Image` to choose a project PNG and `Text` for the
hover caption.

~~~xml
<Button Text="Datoteke" Image="icons/files.png" Open="datoteke.arcticui" Width="44" Height="38" />
~~~

Click a pin to launch its application or bring its existing window forward.
Clicking the foreground icon of a `Form` minimizes the window. Open unpinned
desktop applications appear beside the pins while they are open. A bright
indicator marks the foreground app and a shorter muted indicator marks
other open apps.

#### Taskbar clock

Open `desktop.arcticui` in the designer and drag **Ura** into the taskbar.
It docks to the screen's lower-right corner. Select it in the preview and
choose `HH:mm` or `HH:mm:ss` in **Lastnosti**. **Oblika datuma** controls
the second line. Choose `dd.MM.yyyy` (`03.12.2026`), `dd/MM/yyyy` (`03/12/2026`),
`yyyy-MM-dd` (`2026-12-03`), or **Brez datuma**. You can also set the font size
and colors there. The XML equivalent is a single `Clock` inside the taskbar.

~~~xml
<StackPanel Role="Taskbar" Height="56">
    <Button Role="Start" Text="Start" />
    <Clock Align="Right" Format="HH:mm" DateFormat="dd.MM.yyyy" FontSize="16" Foreground="#FFFFFF" />
</StackPanel>
~~~

The clock uses 24-hour time and defaults to `HH:mm`. In XML, omit `DateFormat`
to display just the time. Both graphical and browser pixel previews start
QEMU with `-rtc base=localtime,clock=host` so the kernel's virtual real-time
clock shows the host's local date and time. Include that option when starting
QEMU manually. The taskbar updates the clock's rectangle when the displayed
time or date changes.

#### Taskbar calendar

Click the time or date to open the current month above the taskbar. The
calendar starts the week on Monday and highlights the current local date.
Use the arrows to browse earlier or later months.
Click the clock again, click outside the calendar, or press **Esc** to close it.

In the designer, select the clock and add or select its **Koledar**. In
**Lastnosti** you can change the panel's size, font, background, text color,
and the highlight color for today. An existing clock can open the calendar
with the default style. Add a `Calendar` inside the `Clock` to specify its style.

~~~xml
<Clock Format="HH:mm" DateFormat="dd.MM.yyyy" FontSize="16">
    <Calendar Width="324" Height="260" FontSize="16"
              Background="#172C42" Foreground="#E3EEF6" Accent="#279488" />
</Clock>
~~~

#### Forms

Use a root `<Form>` in a visual application layout for a window with minimize,
maximize, and close controls. In the IDE, choose **Pretvori v obrazec** in the designer.
Set the title and dimensions in **Lastnosti** and drag controls into the form
body. Conversion keeps the existing widgets and event handlers.

~~~xml
<Form Title="Nastavitve" Width="560" Height="320">
    <TextBlock Text="Nastavitve zaslona" />
</Form>
~~~

The freestanding window is centered at its configured size. Maximizing fills
the area above the taskbar and keeps the content layout centered at its
original size. Restore a minimized form from the taskbar. The desktop's Start
menu can reopen a closed form.

#### Custom boot artwork and animation

Select the boot Window in the designer. **Lastnosti** lets you choose a PNG
background and a folder of PNG animation frames inside the project. Either
setting can be used on its own. The same settings can be edited in
`boot.arcticui`.

~~~xml
<Window Title="" Background="#000000"
        Image="assets/boot.png"
        Animation="assets/boot-frames"
        AnimationX="180" AnimationY="200" FrameDurationMs="120" />
~~~

The image is fitted to a **1024 × 768** reference canvas with its proportions
preserved. Animation frames must all have the same size, must fit on the
canvas, and can use transparency. The folder is read in filename order, so
names like `001.png`, `002.png`, and `003.png` give an explicit sequence.
With no coordinates the animation is centered. It plays once, with a default
of 100 ms per frame. A project can use up to 60 frames, 10 seconds of playback,
and 12 MiB of compiled boot media.

Custom media takes precedence over `StarFrom` and `StarTo`. Clear the image
and animation properties to restore the original star flight when those
coordinates are present. Press **F5** to preview the boot screen and animation
in QEMU.

#### Boot animation paths

Use the **XML** tab of `boot.arcticui` to define a `MotionPath`.
`AnimationImage` picks the moving PNG. If you use an `Animation` folder
instead, the sprite cycles through its frames while moving along the path.

~~~xml
<Window Title="" Background="#000000" AnimationImage="assets/star.png">
    <MotionPath>
        <Point X="100" Y="350" />
        <Point X="460" Y="150" DurationMs="800" Easing="EaseIn" />
        <Point X="730" Y="220" DurationMs="650" Easing="EaseOut" />
        <Point X="840" Y="220" DurationMs="450" Easing="Linear" />
    </MotionPath>
</Window>
~~~

`X` and `Y` are the top-left corner of the sprite on the **1024 × 768**
boot canvas. `DurationMs` belongs to the segment ending at that point.
The first point has coordinates only. The sprite must fit inside the canvas
at every point. Repeat the same coordinates with a positive duration to pause.
The entire motion path can last up to 10 seconds.

| Easing | Motion |
| --- | --- |
| `Linear` | Constant speed. This is the default. |
| `EaseIn` | Starts slowly and accelerates. |
| `EaseOut` | Starts quickly and slows down. |
| `EaseInOut` | Starts slowly, accelerates in the middle, and slows toward the end. |

#### Custom colors and freestanding UI events

The designer's **Lastnosti** panel writes the same attributes that can be
edited by hand. Controls support their own foreground and background colors.
The desktop's wallpaper, taskbar, Start menu, and buttons can each have
their own colors. A desktop button can name a function with `Click`.

| Layout | Additional attributes |
| --- | --- |
| `boot.arcticui` | `Accent` sets the star or indicator color. `OnShown` runs after top-level ArcticC code while the splash is visible. `OnReady` runs before the desktop appears. |
| `desktop.arcticui` | `Click` can be set on Start, Settings, or custom buttons in the wallpaper, taskbar, or Start menu. |
| `layout.arcticui` with `<Form>` | `TitleBarBackground`, `TitleBarForeground`, `ControlBackground`, `ControlForeground`, and `CloseBackground` set the chrome colors. `OnMinimize`, `OnMaximize`, `OnRestore`, and `OnClose` name functions for those actions. |

Freestanding system events call zero-argument functions in `main.arcticc`.
Returning `false` cancels a default desktop or form action. The boot hooks
run their code without cancelling the boot transition. A form's ordinary
content buttons still use the existing text or counter handler signature.

~~~xml
<Form Title="Nastavitve" Width="560" Height="320"
      TitleBarBackground="#293A58" CloseBackground="#75253E"
      OnClose="PredZapiranjem">
    <TextBlock Text="Nastavitve zaslona" />
</Form>
~~~

~~~arcticc
func PredZapiranjem() {
    izpiši("Zapiram Nastavitve.\n");
    return true;
}
~~~

#### Freestanding display library

Import `std:display` in a freestanding visual program compiled with
`--layout`. In automatic mode, which is enabled by default, the guest starts
from the preferred EDID mode. When launched with **F5**, it also follows
changes to the QEMU window or fullscreen display.

~~~arcticc
import "std:display" as display;

if (display.available()) {
    display.setLimits(1920, 1200);
    izpiši(display.width());
    izpiši(" x ");
    izpiši(display.height());
    izpiši("\n");
}
~~~

| Function | Behavior |
| --- | --- |
| `display.available()` | Reports whether the guest has an active framebuffer. |
| `display.width()`, `display.height()` | Return the active framebuffer dimensions in pixels, or `0` when unavailable. |
| `display.isAutomatic()` | Reports whether automatic resizing is enabled. |
| `display.setAutomatic(enabled)` | Pass `false` to hold the current size or `true` to resume the last automatic request, subject to the configured limits. |
| `display.setMode(width, height)` | Selects a fixed size and disables automatic resizing. |
| `display.setLimits(maxWidth, maxHeight)` | Caps automatic resizing. The active automatic mode can shrink immediately. A fixed mode keeps its requested size. |

Setters return a Boolean that indicates whether the request succeeded. The
native VGA mode accepts integer widths from 1024 to 2560 in multiples of eight
and integer heights from 768 to 1600, subject to available video memory. Limits
accept integer bounds in the same ranges. Automatic mode fits proportionally
within those bounds and aligns the width to eight pixels. The browser pixel
preview uses the fixed 1024 × 768 mode.
In hosted programs, `available()` returns `false`, the dimensions return
`0`, and the setters return `false`.

### REPL commands

Source lines entered in the REPL are appended to a buffer:

| Command | Behavior |
| --- | --- |
| `run` | Execute the buffer with a fresh runtime; keep the source afterward. |
| `tokens`, `lexer` | Print tokens for the buffered source. |
| `ast` | Print the parsed representation. |
| `clear`, `reset` | Empty the source buffer. |
| `help` | Show the REPL command list. |
| `exit`, `quit` | Leave the REPL. |

End-of-file also leaves the REPL successfully.
