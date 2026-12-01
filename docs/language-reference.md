# ArcticC language reference

This document describes the current development version of ArcticC. The
interpreter and hosted GCC target support the language below. The freestanding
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

## Imports

Imports are allowed only at the top level of a source file. The loader
resolves them before execution. Use `as` to bind a module namespace.

~~~arcticc
import "std:math" as math;
import "./other.arcticc";

izpisi(math.clamp(12, 0, 10));
~~~

ArcticC bundles `std:math`, `std:string`, and `std:fs`. Their source is embedded
in the application and .NET tool package. An unknown `std:` name produces a
diagnostic. Bundled modules may import other bundled modules.

Other import strings are filesystem paths to ArcticC source; local module
filenames should use the `.arcticc` extension. Relative paths are resolved from
the directory containing the importing file; absolute paths are accepted.
Source read from standard input and code entered in the REPL resolve relative
imports from the process's current working directory. The path must be a
nonempty, non-whitespace string literal and supports the usual string escapes.

An import with `as` executes the imported file in its own scope. Access module
variables, functions, types, and nested aliases with `alias.name`. Module
functions can update their own state. The caller can read namespace members
and mutate an array or instance obtained from one, while direct assignment to
a namespace member is an error. Multiple aliases for the same resolved module
share one initialized instance during a run. Repeating the same binding is
allowed. An alias cannot replace a different variable binding in the same
scope.

An import without `as` executes the imported statements in the importer's
scope in source order, as if written at the import site. Repeating such an
import within the same scope executes its body once. A circular import is a
language diagnostic.

The `run` command resolves and executes imports. `tokens` and `ast` inspect only
the requested source and do not load imported files.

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
valid. `null == null` is `true`, and `izpisi(null)` prints an empty string.
`null` is not a Boolean and is therefore invalid as a condition.

### Arrays

Array literals evaluate their elements from left to right. Elements can hold
values of any kind, including other arrays. Integer indices start at zero.
`len(array)` returns the number of elements. An index must be a whole number
in range. Even a numeric string such as `"0"` is invalid as an index.

~~~arcticc
students = ["Ana", "Jan"];
students[1] = "Maja";
izpisi(students[0] + ", " + students[1] + "\n");
izpisi(len(students));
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
izpisi(names[0] + ": " + scores["Ana"]);
~~~

### User-defined types

Declare a type with `type` and a list of unique field names. Call the type by
name with exactly one positional argument per field, in declaration order.
The declaration must execute before the constructor is called.

~~~arcticc
type Point { x; y; }
point = Point(2, 4);
point.y = 5;
izpisi(point.x + ", " + point.y);
~~~

`instance.field` reads a field, and `instance.field = expression;` updates an
existing field. An undeclared field produces a diagnostic. Like arrays,
instances are shared when assigned to another variable or passed to a
function. Types and functions share the same callable-name scope.

## Variables and assignment

Variables are introduced by assignment; there is no separate declaration
keyword:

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
- an `if` or other brace-delimited block does not create another variable
  scope.

Consequently, a function can update an existing outer variable, while a name
first assigned inside that function remains local to the call:

~~~arcticc
total = 0;

func add(value) {
    total = total + value;  ° updates the existing global °
    temporary = value * 2;  ° local to this call °
}

add(5);
izpisi(total);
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
    izpisi("too small\n");
} else if (answer == 42) {
    izpisi("correct\n");
} else {
    izpisi("too large\n");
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
    izpisi(count);
    izpisi("\n");
    count = count + 1;
}
~~~

If the condition is initially `false`, the body is not executed. A `while`
body does not introduce a new variable scope.

A `for` loop has optional initializer, condition, and increment clauses:

~~~arcticc
for (i = 0; i < 6; i = i + 1) {
    if (i == 1) { continue; }
    if (i == 4) { break; }
    izpisi(i);
}
~~~

The initializer runs once. The Boolean condition is checked before each
iteration; omitting it is equivalent to `true`. The increment runs after every
completed iteration and also after `continue`. The initializer and increment
may each be either an assignment or any expression, and every clause may be
omitted, including in `for (;;)`. A `for` loop and its body use the surrounding
scope, so a name created by its initializer remains available after the loop.
Braces are required around the body.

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
        izpisi("ready\n");
    case 1:
        izpisi("working\n");
    default:
        izpisi("unknown\n");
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

## Functions

Declare a function with `func`, followed by its name, parameters, and body:

~~~arcticc
func twice(value) {
    return value * 2;
}

result = twice(21);
izpisi(result);
~~~

Parameters and arguments are positional, comma-separated lists. A call must
provide exactly as many arguments as the function declares parameters. Each
argument may be any expression, including another function call; arguments are
evaluated left to right in the caller's scope, then bound by position to fresh
callee-local parameter variables. A function can therefore forward a parameter
or other value directly in another call. See the
[function-arguments example](../Examples/function-arguments.arcticc).

`return expression;` returns a value; `return;` returns no value. Reaching the
closing brace without a return also returns no value.

A function declaration becomes available when execution reaches it. Calling a
function before its declaration has executed is therefore an error. Using
`return` outside a function is also an error. A function uses lexical scope: it
remembers the scope in which its declaration executed. An executed user-defined
function declaration shadows a math or timing built-in with the same name, so
programs remain free to define names such as `sin` and `pow`. The built-in
`izpisi` is reserved and cannot be redefined.

Calls may be used as expressions or as standalone statements:

~~~arcticc
func announce(message) {
    izpisi(message);
    return;
}

announce("ready\n");
value = twice(5);
~~~

## Console input and output

`izpisi(value)` accepts exactly one argument and writes its formatted value to
standard output. It does not append a newline:

~~~arcticc
izpisi("first line\n");
izpisi("second line\n");
~~~

Use `\n` when a newline is required. It always represents LF, independently of
the host operating system.

`preberi()` takes no arguments and reads one line from standard input. It
flushes pending output before reading so prompts are visible. The return
value is a string with the line ending removed. An empty line returns `""`.
End of input returns `null`. The interpreter and hosted GCC target both
support this function.

~~~arcticc
izpisi("Ime: ");
ime = preberi();
if (ime != null) {
    izpisi("Zivjo, " + ime + "!\n");
}
~~~

Use `run <file>` for a program that needs standard input. `run -` reads its
source from standard input to EOF, so `preberi()` returns `null` in that mode.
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

These functions require strings. `parseNumber` uses the decimal-string syntax
described under [arithmetic](#arithmetic).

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

The following EBNF summarizes the supported syntax. `identifier` and literal
lexing follow the rules described above.

~~~ebnf
program              = { import-statement | statement } ;

import-statement     = "import", string, [ "as", identifier ], ";" ;

statement            = assignment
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
assignment-expression = assignment-target, "=", expression ;
assignment-target     = identifier | index-access | member-access ;

function-declaration = "func", identifier, "(",
                       [ parameter-list ], ")", block ;
parameter-list       = identifier, { ",", identifier } ;

type-declaration     = "type", identifier, "{", { identifier, ";" }, "}" ;

if-statement         = "if", "(", expression, ")", block,
                       [ "else", ( if-statement | block ) ] ;
while-statement      = "while", "(", expression, ")", block ;
for-statement        = "for", "(", [ for-clause ], ";",
                       [ expression ], ";", [ for-clause ], ")",
                       block ;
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
                     | identifier, call-suffix
                     | identifier
                     | "[", [ argument-list ], "]"
                     | "(", expression, ")" ;

index-access         = postfix, index-suffix ;
member-access        = postfix, ".", identifier ;
index-suffix         = "[", expression, "]" ;
member-suffix        = ".", identifier, [ call-suffix ] ;
call-suffix          = "(", [ argument-list ], ")" ;
argument-list        = expression, { ",", expression } ;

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

## Command-line interface

Use the development form `dotnet run --project ArcticC -- <command>` or install
the `arcticc` .NET tool.

| Command | Behavior |
| --- | --- |
| `run <source> [-- <args...>]` | Execute a file or stdin source, with optional program arguments. |
| `run --trace <source> [-- <args...>]` | Show the lexer/parser trace, then execute the source. |
| `tokens <source>` | Print tokens without execution. |
| `ast <source>` | Print the parsed representation without execution. |
| `compile <file> [-o <output>] [--gcc <path>]` | Build a hosted native executable. |
| `compile --target freestanding <file> [-o <image>] [--gcc <path>]` | Build a raw Multiboot image. |
| `test [<file\|directory>]` | Run test scripts in the interpreter. |
| `fmt [--check] <file\|directory>` | Format source files or check their formatting. |
| `repl` | Start an interactive session. |

Use `--help`/`-h` for usage and `--version`/`-V` for the installed version.
Invoking ArcticC with no arguments starts the REPL. For `run`, `--trace` may
appear on either side of the source argument before the `--` separator.
For `compile`, `-o`, `--gcc`, and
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
| `1` | Lexing, parsing, or evaluation produced a language diagnostic. |
| `2` | Invalid usage, source-file I/O, or native GCC/toolchain/output failure. |

Diagnostics use `<source>:<line>:<column>: error: <message>` with one-based
positions. Standard input is named `<stdin>` and buffered REPL source is named
`<repl>`.

### Tests

`assert(condition)` takes one Boolean. A false condition produces a language
diagnostic at the call site. Both the interpreter and hosted GCC target can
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

#### Hosted native target (default)

~~~text
arcticc compile <file.arcticc> [-o <output>] [--gcc <path-to-gcc>]
~~~

Omitting `--target` is equivalent to `--target native`.

`compile` accepts a local source file, expands its local imports and bundled
modules such as `std:math`, and includes them in the native build. It only
creates the executable; it never invokes `run` or launches the result. Native
compilation is supported on Windows and Linux.

Without `-o`, the output is placed beside the input with the same base name and
the platform's executable suffix (`.exe` on Windows and no suffix on Linux). A
Windows `-o` path must also end in `.exe`, and its parent directory must already
exist. ArcticC refuses to replace an existing output file. Compiler scratch
data is kept in an isolated temporary directory; cleanup removes only known
scratch files and removes the directory only when it is empty. Unexpected GCC
scratch remnants are left in that isolated directory rather than deleted
recursively.

ArcticC looks for GCC on `PATH`. On Windows it also checks common MSYS2 GCC
locations without changing the user's `PATH`; the confirmed UCRT64 compiler is
`C:\msys64\ucrt64\bin\gcc.exe`, targeting `x86_64-w64-mingw32`. Use
`--gcc <path-to-gcc>` to select another GCC executable. GCC is a trusted
toolchain component, must target the current platform, and runs with the current
user's permissions, so provide only a compiler you trust. Linux compilation is
static and therefore also needs the selected GCC toolchain's static C
development libraries at build time.

The resulting executable does not need ArcticC, .NET, or GCC at runtime. It
uses the platform's standard operating-system runtime libraries. Native numeric
arithmetic uses C `long double`: it offers high precision, but decimal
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
arcticc compile --target freestanding <file.arcticc> [-o <image>] [--gcc <path-to-gcc>]
~~~

This target produces a raw x86-32 Multiboot v1 kernel image. Without `-o`, its
path is the source path with a `.bin` extension; a custom output path must also
end in `.bin`. As with hosted compilation, the parent directory must exist and
ArcticC refuses to replace an existing file or directory.

The first freestanding profile accepts only top-level `izpisi` statements. Each
call must have exactly one string or character literal argument. Variables,
expressions, control flow, functions, imports, and other syntax receive an
explicit compilation diagnostic rather than being silently omitted.

The compiler asks the trusted GCC toolchain to assemble x86-32 source with
`-m32 -x assembler`, then uses the matching GNU `objcopy` to create the raw
image. Both tools are build-time requirements; neither is needed by the image.
The hosted target remains the default when `--target freestanding` is absent.

Use QEMU only—do not attach a physical disk, create a disk image, or write this
image to physical media. This PowerShell example creates an isolated output
directory and starts the emulator only if compilation succeeds:

~~~powershell
$freestandingBuild = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("arcticc-freestanding-" + [guid]::NewGuid().ToString("N")))
$image = Join-Path $freestandingBuild.FullName 'freestanding-hello.bin'
dotnet run --project ArcticC -c Release -- compile --target freestanding Examples/freestanding-hello.arcticc -o $image
if ($LASTEXITCODE -eq 0) {
    & qemu-system-i386 -machine 'pc,accel=tcg' -m 32M -nodefaults -no-user-config -display none -monitor none -serial none -nic none -debugcon stdio -device 'isa-debug-exit,iobase=0xf4,iosize=0x04' -kernel $image
    if ($LASTEXITCODE -ne 33) { throw "Unexpected QEMU exit code: $LASTEXITCODE" }
}
~~~

The exact emulator flags disable default devices, displays, monitors, serial
ports, and networking; no disk is attached. `qemu-system-x86_64` may be used
with the same arguments. Successful output is:

~~~text
Zivjo iz ArcticC
~~~

QEMU then exits with code `33`, the expected success code produced through the
emulated debug-exit device. No test on physical hardware is required or
recommended.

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
