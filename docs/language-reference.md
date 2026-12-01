# ArcticC language reference

This document describes the language implemented by ArcticC 0.1.0-alpha.
ArcticC is experimental; syntax not listed here should be treated as
unsupported.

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

Imports are allowed only at the top level of a source file. Before execution,
the loader resolves them and expands their statements at each import location:

~~~arcticc
import "std:math";
import "./other.arcticc";
~~~

`std:math` is the bundled math library described below and is the only
supported `std:` alias. Other `std:` names are diagnostics. Its ArcticC source
is embedded in the executable and .NET tool package, so it does not depend on a
`Lib` directory beside the installed program. A bundled standard-library module
cannot itself import a local filesystem path.

Other import strings are filesystem paths to ArcticC source; local module
filenames should use the `.arcticc` extension. Relative paths are resolved from
the directory containing the importing file; absolute paths are accepted.
Source read from standard input and code entered in the REPL resolve relative
imports from the process's current working directory. The path must be a
nonempty, non-whitespace string literal and supports the usual string escapes.

Imported statements use the same scope as the importer and imports do not
create namespaces. The expanded statements execute in source order at the
location of the `import`, so declarations, assignments, and output behave as
if written there. Each normalized local path or standard module is loaded at
most once during a run. A circular import is a language diagnostic.

The `run` command resolves and executes imports. `tokens` and `ast` inspect only
the requested source and do not load imported files.

## Values and literals

ArcticC has five source-level value kinds.

| Type | Examples | Notes |
| --- | --- | --- |
| Decimal | `0`, `42`, `3.14` | Uses .NET `decimal` and `.` as the separator. |
| Boolean | `true`, `false` | Conditions require an actual Boolean value. |
| String | `"ArcticC"`, `"line\n"` | A sequence of characters. |
| Character | `'A'`, `'\n'` | Exactly one character after escape processing. |
| Null | `null` | The single no-value value. |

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

`+`, `-`, `*`, `/`, and `%` operate on decimals. `%` returns the decimal
remainder. Unary `+` and `-` also require a decimal. ArcticC does not implicitly
convert strings, characters, or Booleans to numbers.

Operators are evaluated with the following precedence, from highest to lowest:

| Precedence | Operators | Associativity |
| --- | --- | --- |
| 1 | Parentheses, function calls | — |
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

Division or remainder by zero, arithmetic applied to non-decimal values, and
numeric overflow are runtime diagnostics.

### Comparison and equality

`<`, `<=`, `>`, and `>=` compare decimal values. Their operands must both be
decimals; ArcticC does not order strings, characters, or Booleans.

`==` and `!=` compare values of the same type by value. Values of different
types compare unequal rather than being converted, so `==` produces `false`
and `!=` produces `true`:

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

There is no fallthrough: execution stops at the next `case`, `default`, or the
closing brace, so `break;` at the end of an arm is optional. An explicit
`break;` exits the switch immediately. Adjacent labels still form separate
arms; an empty `case` does not share the following arm's statements.

At most one `default` arm is allowed. It is optional, may appear anywhere, and
runs only if no `case` matches, regardless of its position. A `continue;`
inside a switch nested in a loop continues that loop because `switch` itself is
not a continuation target. A switch body must contain at least one `case` or
`default` arm.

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

## Built-in output

`izpisi(value)` accepts exactly one argument and writes its formatted value to
standard output. It does not append a newline:

~~~arcticc
izpisi("first line\n");
izpisi("second line\n");
~~~

Use `\n` when a newline is required. It always represents LF, independently of
the host operating system.

## Math and timing built-ins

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

The math functions require the shown number of .NET `decimal` arguments and
return a .NET `decimal`. Trigonometric calculations use `System.Math` through
`double`, treat angles as radians, require a finite intermediate result, and
convert the result back to decimal. Invalid domains, non-finite results, and
conversion or numeric overflow produce runtime diagnostics rather than a
value.

`sleep` requires one nonnegative whole-number decimal from `0` through `60000`
inclusive. Fractions, negative values, larger delays, and non-decimal values
are runtime diagnostics. Its valueless result behaves like `return;`, including
printing as an empty string if passed to `izpisi`.

## Bundled math library

Use the top-level statement `import "std:math";` to load these case-sensitive
functions, which are implemented in ArcticC itself:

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

import-statement     = "import", string, ";" ;

statement            = assignment
                     | function-declaration
                     | if-statement
                     | while-statement
                     | for-statement
                     | switch-statement
                     | break-statement
                     | continue-statement
                     | return-statement
                     | block
                     | expression-statement
                     | empty-statement ;

assignment           = assignment-expression, ";" ;
assignment-expression = identifier, "=", expression ;

function-declaration = "func", identifier, "(",
                       [ parameter-list ], ")", block ;
parameter-list       = identifier, { ",", identifier } ;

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
                     | primary ;
primary              = literal
                     | call
                     | identifier
                     | "(", expression, ")" ;

call                 = identifier, "(", [ argument-list ], ")" ;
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
the `arcticc` .NET tool:

| Command | Behavior |
| --- | --- |
| `run <source>` | Execute a file, or read standard input when `<source>` is `-`. |
| `run --trace <source>` | Show the lexer/parser trace, then execute the source. |
| `tokens <source>` | Print tokens without execution. |
| `ast <source>` | Print the parsed representation without execution. |
| `repl` | Start an interactive session. |

Use `--help`/`-h` for usage and `--version`/`-V` for the installed version.
Invoking ArcticC with no arguments starts the REPL. For `run`, `--trace` may
appear before or after the source argument.

Program output goes to standard output. Trace output and diagnostics go to
standard error. ArcticC uses these process exit codes:

| Code | Meaning |
| --- | --- |
| `0` | The command completed successfully. |
| `1` | Lexing, parsing, or evaluation produced a language diagnostic. |
| `2` | Command usage was invalid or the source file could not be read. |

Diagnostics use `<source>:<line>:<column>: error: <message>` with one-based
positions. Standard input is named `<stdin>` and buffered REPL source is named
`<repl>`.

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

## Deliberate limitations

Version 0.1.0-alpha does not define arrays, user-defined types, implicit
conversions, string concatenation, namespaces, or fallthrough between `switch`
arms. A word recognized by an older lexer is not part of the language unless
it appears in this reference.
