# Hosted native loop optimizations

The GCC target specializes arithmetic in `while`, classic `for`, and
`for (item : values)` loops. No annotations or compiler flags are needed.
`compile --debug` keeps the ordinary call and statement sequence for stepping.
The interpreter and freestanding target use their own execution paths.

## Eligible code

A loop needs a comparison and a body of scalar assignments. A classic
`for` initializer runs once as usual. Its increment, if present, must also
be an assignment. The compiler recognizes integer literals, variables,
`+`, `-`, `*`, `%`, indexed reads, collection lengths and short arithmetic calls.

- A helper can take up to eight required positional parameters and return one
  expression of up to 32 syntax nodes using those parameters, integer literals
  and the four arithmetic operators. Captures, calls inside the helper,
  named arguments and defaults use ordinary dispatch.
- The compiler can read an array or list through a local variable or parameter.
  It checks the collection kind and size once, and checks the index and element
  type at each read. Iteration that might resize or write to the collection
  uses the general loop. Element iteration still evaluates its source once.
- At entry the code checks the bound inputs, call depth and the declaration
  actually visible at each call site. A constructor, a different function
  with the same name or a replacement for `len` can therefore prevent
  specialization. The checks themselves never invoke user code or raise
  an error for a call in a skipped body.

The fast loop borrows storage from rooted collections and does not allocate.
Each iteration stages its assignments, including the increment. Overflow,
a zero divisor, negative zero, a non-integer element or an invalid index
returns control to the normal loop at the start of the unfinished iteration.
Completed iterations stay committed. This preserves dynamic conversions,
the source location of errors, and the original binding of an outer variable.

## Reproducing the measurements

Compile each program with `arcticc compile example.arcticc -o example.exe`.
Use a separate output path for each compiler build. Run the executables
directly, checking the result on every run. Compilation time is excluded.

The helper benchmark prints `6`. For the inline comparison, replace
`step(s, i)` at the call site with `(s + i) % 1000003` and remove the helper.

~~~arcticc
func step(s, i) { return (s + i) % 1000003; }
func sum(n) {
    i = 0;
    s = 0;
    while (i < n) {
        s = step(s, i);
        i = i + 1;
    }
    return s;
}
print(sum(1000000));
~~~

The collection workload visits one million array elements and one million
list elements. Generate its source using PowerShell. Both sums are
`500500000`, printed consecutively.

~~~powershell
$numbers = (1..1000) -join ','
@"
func readList(data) {
    total = 0;
    for (item : data) { total = total + item; }
    return total;
}
func readArray(data) {
    total = 0;
    for (j = 0; j < len(data); j = j + 1) { total = total + data[j]; }
    return total;
}
dataArray = [$numbers];
dataList = list();
for (entry : dataArray) { push(dataList, entry); }
totalArray = 0;
totalList = 0;
for (k = 0; k < 1000; k = k + 1) {
    totalArray = totalArray + readArray(dataArray);
    totalList = totalList + readList(dataList);
}
print(totalArray);
print(totalList);
"@ | Set-Content -Path collections.arcticc -Encoding utf8NoBOM
~~~

To compare two Release builds directly, run this script in PowerShell 7
from the new checkout. Both executables use the same GCC.

~~~powershell
./scripts/Measure-NativeLoops.ps1 -Baseline ../beta/ArcticC/bin/Release/net10.0/ArcticC.dll -Gcc gcc
~~~

Local Windows x64 measurements used GCC 16.1.0 at `-O2`, comparing the
beta (`631f1df`) to the combined 1.0.0 build. Each executable had
one warm-up followed by nine measured runs in shuffled order. Values are
median wall times including process startup and output. Short runs are
sensitive to startup overhead and system load.

| Workload | 0.5.0-beta.2 | 1.0.0 |
| --- | ---: | ---: |
| Inline arithmetic | 28.04 ms | 26.84 ms |
| Arithmetic helper | 244.86 ms | 28.43 ms |
| Array and list sums | 379.87 ms | 30.72 ms |

The regression tests check generated code and behavior without timing
thresholds. Set `ARCTICC_TEST_GCC` to the GCC executable and run
`dotnet test ArcticC.Tests --filter FullyQualifiedName~IntegerLoops`.
