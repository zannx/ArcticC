# Hosted compiler ABI 1

All scalars are little-endian u32, table IDs and registers zero-based, no padding. Repetition in [].
The .NET driver builds metadata once. In bytecode mode it appends the output of lower directly after it.
Runtime file layout: [unmodified host bytes] [metadata] [lower output] u32 payloadByteCount ASCII "ACBC0001" (8 bytes). Count covers metadata + lower output only.
Interactive debug images use "ACBC000D" with the same payload. The runtime
enters its line debugger only when the environment also sets ARCTICC_DEBUG=1.

## Native x64 output

The x64 emitter uses the same metadata and register instructions at build
time. It fills the runtime's 524288-byte read/execute section following
`ArcticC-aot-x641` in the staged file. The section has a shared prologue,
epilogue and unwind information. The frame pointer is kept in RBX. Calls
pass the frame and a RIP-relative pointer to the operands in RCX/RDX on
Windows and RDI/RSI on Linux. Native relative branches jump to instruction
boundaries within the same block or to the shared exit. The constant pool
following each block is four-byte aligned and stores span IDs and operands.
Opcodes and jump targets are omitted. Debug builds also emit a stop site
for unconditional jumps.

File layout after the patched host is `metadata blockCount [variableSlotCount
registerCount callCount startOffset endOffset] payloadByteCount magic`.
Offsets are relative to the first code byte following the marker, and
endOffset is exclusive. The payload count covers metadata and descriptors.
The eight-byte magic is `AC64A001` or `AC64A00D` for source debugging.
At startup the runtime reads the tables and calls the selected native block.

## Metadata (not passed to lower)
- numStrings [byteLength UTF-8 bytes] (no terminator, may contain embedded NUL for literals, id 0 is empty)
- numSpans [fileStringId line column]
- numLiterals [kind data] kinds 0=null 1=boolean (data 0/1) 2=int32 (data raw bits) 3=decimal (data string ID invariant) 4=text 5=char (data string ID)
- numTables [count [stringID]] (name tables for parameters, fields, argument labels; 0 string ID in labels = NULL. table 0 has count=0; use NULL)
- numFunctions [nameStringId parameterTableId required exported bodyBlockId [literalId for each optional param, in order]] (count via parameter table, slots via block)
- numTypes [nameStringId fieldTableId exported]
- numModules [keyStringId aliasStringId aliasSlot explicitExports bodyBlockId]

## lower output (host runtime reads this following metadata)
blockCount [variableSlotCount registerCount wordCount [instructions]]
Block 0 is program. Others are module/function bodies. Blocks share immutable tables. Each instruction is opcode spanID followed by operands. All jumps are absolute word index relative to start of instructions in this block. C runtime roots all registers via ac_gc_enter. Prepare uses a separate array of AcCallable indexed like registers. For array and invoke arguments use count contiguous registers starting at base. base ignored if count=0. The value 0xffffffff as variable slot denotes AC_NO_VARIABLE_SLOT.
```
0 end (return AC_NEXT)
1 literal dest literalId
2 get dest slot nameId
3 unary dest opStringId src
4 binary dest opNumber left right (AcBinaryOperator ordinal 0..11)
5 array dest base count
6 index dest target index
7 member dest target nameId
8 prepare callReg nameId count labelsTableId
9 prepareMember callReg target nameId count labelsTableId
10 invoke dest callReg base count
11 truth dest contextStringId src (ac_bool(ac_truth(...)))
12 branchFalse contextStringId src targetPC (test via ac_truth)
13 branchTrue contextStringId src targetPC
14 jump targetPC
15 branchEqual left right targetPC (via ac_equal)
16 assign slot nameId src
17 checkIndex target index
18 setIndex target index src
19 checkMember target nameId (via ac_member_slot)
20 setMember target nameId src
21 define functionId
22 defineType typeId
23 loadModule moduleId
24 return src
25 safe (ac_gc_safepoint clears all registers)
26 checkReturn (fail if call_depth == 0 as in CEmitter, before evaluating return expr)
```
Literals include null at id 0. Branch targets must name instructions. End must be present. No flags.

## lower input (only passed to ArcticC compiler worker via stdin)
blockCount [variableSlotCount statement] where each statement/expression is prefix encoded as opcode spanID operands. Body statement is always a sequence (op 30). Metadata opaque to lower. For tests/loops contextId is a string ID and use condition span on branch. Skip safepoints while there are live regs. Emit a safepoint between statements and on loop backedges to bound GC.
```
1 literal literalId
2 get slot nameId
3 unary opStringId expr
4 binary opNumber expr expr
5 array count [expr]
6 index expr expr
7 member nameId expr
8 call nameId count labelsTableId [expr]
9 memberCall nameId count labelsTableId targetExpr [expr]
10 and opStringId leftExpr rightExpr
11 or opStringId leftExpr rightExpr
30 sequence count [stmt]
31 assign slot nameId expr
32 setIndex targetExpr indexExpr valueExpr
33 setMember nameId targetExpr valueExpr
34 exprStmt expr
35 return expr
36 define functionId
37 defineType typeId
38 loadModule moduleId
39 if contextId conditionExpr thenStmt elseStmt
40 while contextId conditionExpr bodyStmt
41 for contextId initializerStmt hasCondition (conditionExpr iff hasCondition) bodyStmt stepStmt
42 switch valueExpr count [hasLabel (labelExpr iff hasLabel)] [bodyStmt] (all labels precede all bodies)
43 break
44 continue
45 fallthrough
```
Absent statement is an empty sequence. No-value return is literal null. Driver provides well-formed input from resolved parser.
