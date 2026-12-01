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

## Values and literals

ArcticC has four source-level value types.

| Type | Examples | Notes |
| --- | --- | --- |
| Decimal | `0`, `42`, `3.14` | Uses `.` as the decimal separator. |
| Boolean | `true`, `false` | Conditions require an actual Boolean value. |
| String | `"ArcticC"`, `"line\n"` | A sequence of characters. |
| Character | `'A'`, `'\n'` | Exactly one character after escape processing. |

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

ArcticC has no source-level `null` literal. A function that reaches its closing
brace or executes `return;` produces no value. Passing that result to `izpisi`
prints an empty string.

## Variables and assignment

Variables are introduced by assignment; there is no separate declaration
keyword:

~~~arcticc
count = 1;
name = "ArcticC";
enabled = true;
letter = 'A';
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

`+`, `-`, `*`, and `/` operate on decimals. Unary `+` and `-` also require a
decimal. ArcticC does not implicitly convert strings, characters, or Booleans
to numbers.

Operators are evaluated with the following precedence, from highest to lowest:

| Precedence | Operators | Associativity |
| --- | --- | --- |
| 1 | Parentheses, function calls | — |
| 2 | Unary `+`, `-` | Right |
| 3 | `*`, `/` | Left |
| 4 | Binary `+`, `-` | Left |
| 5 | `==` | Left |

For example, `2 + 3 * 4` evaluates to `14`. Parentheses override precedence:

~~~arcticc
first = 2 + 3 * 4;
second = (2 + 3) * 4;
negative = -(second / 2);
~~~

Division by zero and arithmetic applied to non-decimal values are runtime
diagnostics.

### Equality

`left == right` compares values of the same type by value. Values of different
types compare unequal rather than being converted:

~~~arcticc
same = 2 + 2 == 4;       ° true °
different = 4 == "4";    ° false °
~~~

`==` is currently the only comparison operator.

## Conditional execution

An `if` condition must evaluate to a Boolean. ArcticC has no truthiness rules:
numbers, strings, characters, and valueless function results are not valid
conditions.

~~~arcticc
answer = 42;

if (answer == 42) {
    izpisi("correct\n");
} else {
    izpisi("incorrect\n");
}
~~~

The `else` block is optional. Braces are required.

## Functions

Declare a function with `func`, followed by its name, parameters, and body:

~~~arcticc
func twice(value) {
    return value * 2;
}

result = twice(21);
izpisi(result);
~~~

Arguments are expressions. A function call creates fresh locals for its
parameters. `return expression;` returns a value; `return;` returns no value.
Reaching the closing brace without a return also returns no value.

A function declaration becomes available when execution reaches it. Calling a
function before its declaration has executed is therefore an error. Using
`return` outside a function is also an error. A function uses lexical scope: it
remembers the scope in which its declaration executed. The built-in `izpisi`
cannot be redefined.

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

## Grammar

The following EBNF summarizes the supported syntax. `identifier` and literal
lexing follow the rules described above.

~~~ebnf
program              = { statement } ;

statement            = assignment
                     | function-declaration
                     | if-statement
                     | return-statement
                     | block
                     | expression-statement
                     | empty-statement ;

assignment           = identifier, "=", expression, ";" ;

function-declaration = "func", identifier, "(",
                       [ parameter-list ], ")", block ;
parameter-list       = identifier, { ",", identifier } ;

if-statement         = "if", "(", expression, ")", block,
                       [ "else", block ] ;

return-statement     = "return", [ expression ], ";" ;
expression-statement = expression, ";" ;
empty-statement      = ";" ;
block                = "{", { statement }, "}" ;

expression           = equality ;
equality             = additive, { "==", additive } ;
additive             = multiplicative,
                       { ( "+" | "-" ), multiplicative } ;
multiplicative       = unary, { ( "*" | "/" ), unary } ;
unary                = ( "+" | "-" ), unary | primary ;
primary              = literal
                     | identifier
                     | call
                     | "(", expression, ")" ;

call                 = identifier, "(", [ argument-list ], ")" ;
argument-list        = expression, { ",", expression } ;

literal              = decimal
                     | boolean
                     | string
                     | character ;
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

Version 0.1.0-alpha does not define loops, `switch`, `break`, `continue`, imports,
arrays, user-defined types, implicit conversions, string concatenation, or
comparison operators other than `==`. A word recognized by an older lexer is
not part of the language unless it appears in this reference.
