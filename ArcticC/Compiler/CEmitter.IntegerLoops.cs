using System.Globalization;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Compiler;

internal static partial class CEmitter
{
    private sealed partial class Emitter
    {
        private sealed class IntegerLoop
        {
            internal Dictionary<string, IntegerLoopVariable> Variables { get; } = new(StringComparer.Ordinal);
            internal Dictionary<string, IntegerSequence> Sequences { get; } = new(StringComparer.Ordinal);
            internal Dictionary<string, InlineFunction?> Calls { get; } = new(StringComparer.Ordinal);
        }

        private sealed record IntegerLoopVariable(int Slot, string Value, bool NeedsInitialValue)
        {
            internal string Storage => $"scope->variables[(size_t){Slot}]";
            internal string? Pending { get; set; }
            internal AssignmentStatement? FirstWrite { get; set; }
        }

        private sealed record IntegerSequence(int Slot, string View);
        private sealed record InlineFunction(FunctionInfo Info, Expression Result);
        private Dictionary<string, InlineFunction>? _inlineFunctions;

        private string? EmitIntegerLoop(Expression? test, BlockStatement body, Statement? increment)
        {
            if (_debug || test is not BinaryExpression condition ||
                condition.Operator is not ("<" or "<=" or ">" or ">=" or "==" or "!=") ||
                body.Statements.Count == 0)
                return null;

            var loop = new IntegerLoop();
            if (!DiscoverIntegerArithmetic(condition.Left, loop) || !DiscoverIntegerArithmetic(condition.Right, loop))
                return null;

            // Treat a classic for increment as the last assignment. No control
            // flow or side effects may intervene between the staged writes.
            IEnumerable<Statement> statements = body.Statements;
            if (increment is not null)
                statements = statements.Append(increment);
            var assignments = new List<AssignmentStatement>();
            foreach (Statement statement in statements)
            {
                if (statement is not AssignmentStatement assignment ||
                    !DiscoverIntegerArithmetic(assignment.Value, loop) ||
                    !DiscoverIntegerVariable(assignment.Name, loop, read: false))
                    return null;

                IntegerLoopVariable variable = loop.Variables[assignment.Name];
                variable.FirstWrite ??= assignment;
                variable.Pending ??= Local("pending_integer");
                assignments.Add(assignment);
            }

            var guards = new List<string>();
            foreach (IntegerLoopVariable variable in loop.Variables.Values)
            {
                if (variable.NeedsInitialValue)
                    guards.Add($"{variable.Storage}.name != NULL && {variable.Storage}.value.is_integer");
            }
            foreach (IntegerSequence sequence in loop.Sequences.Values)
            {
                Line($"AcIntegerSequence {sequence.View};");
                guards.Add($"ac_integer_sequence(&scope->variables[(size_t){sequence.Slot}], &{sequence.View})");
            }
            if (loop.Calls.Values.Any(call => call != null))
                guards.Add("call_depth < AC_MAX_CALL_DEPTH");
            foreach ((string name, InlineFunction? function) in loop.Calls)
                guards.Add($"ac_matches_call(scope, {CString(name)}, {function?.Info.Callback ?? "NULL"})");

            string done = Local("integer_loop_done");
            string retry = Local("integer_loop_retry");
            // A variable first written before it is read (e.g. the binding
            // in for (item : values)) need not be bound at loop entry.
            string? completed = loop.Variables.Values.Any(v => !v.NeedsInitialValue)
                ? Local("integer_loop_completed") : null;
            Line($"if ({(guards.Count == 0 ? "1" : string.Join(" && ", guards))})");
            OpenBrace();
            Line("ac_gc_safepoint(&frame);");
            foreach (IntegerLoopVariable variable in loop.Variables.Values)
            {
                string initial = variable.NeedsInitialValue ? $"{variable.Storage}.value.as.integer" : "0";
                Line($"int32_t {variable.Value} = {initial};");
            }
            Line($"int {retry} = 0;");
            if (completed is not null)
                Line($"int {completed} = 0;");

            // A constant controlling expression preserves intentional infinite loops.
            Line("for (;;)");
            OpenBrace();
            string left = EmitIntegerArithmetic(condition.Left, loop, retry, staged: false);
            string right = EmitIntegerArithmetic(condition.Right, loop, retry, staged: false);
            Line($"if (!({left} {condition.Operator} {right})) break;");

            // The generic loop will replay an unfinished iteration. Its writes must remain staged.
            foreach (IntegerLoopVariable variable in loop.Variables.Values)
            {
                if (variable.Pending is not null)
                    Line($"int32_t {variable.Pending} = {variable.Value};");
            }
            foreach (AssignmentStatement assignment in assignments)
            {
                string value = EmitIntegerArithmetic(assignment.Value, loop, retry, staged: true);
                Line($"{loop.Variables[assignment.Name].Pending} = {value};");
            }
            foreach (IntegerLoopVariable variable in loop.Variables.Values)
            {
                if (variable.Pending is not null)
                    Line($"{variable.Value} = {variable.Pending};");
            }
            if (completed is not null)
                Line($"{completed} = 1;");
            CloseBrace();

            foreach (IntegerLoopVariable variable in loop.Variables.Values)
            {
                if (variable.FirstWrite is not { } write)
                    continue;
                if (variable.NeedsInitialValue)
                    Line($"{variable.Storage}.value = ac_int({variable.Value});");
                else
                    Line($"if ({completed}) ac_assign(scope, (size_t){variable.Slot}, {CString(write.Name)}, " +
                        $"ac_int({variable.Value}), {Span(write.Span)});");
            }
            Line($"if (!{retry}) goto {done};");
            CloseBrace();
            return done;
        }

        private bool DiscoverIntegerVariable(string name, IntegerLoop loop, bool read)
        {
            if (loop.Variables.ContainsKey(name))
                return true;
            if (loop.Sequences.ContainsKey(name) || !_currentLayout.TryGetSlot(name, out int slot))
                return false;
            loop.Variables.Add(name, new IntegerLoopVariable(slot, Local("integer"), read));
            return true;
        }

        private bool DiscoverIntegerSequence(string name, IntegerLoop loop)
        {
            if (loop.Sequences.ContainsKey(name))
                return true;
            if (loop.Variables.ContainsKey(name) || !_currentLayout.TryGetSlot(name, out int slot))
                return false;
            loop.Sequences.Add(name, new IntegerSequence(slot, Local("integer_sequence")));
            return true;
        }

        private bool DiscoverIntegerArithmetic(Expression expression, IntegerLoop loop)
        {
            switch (expression)
            {
                case LiteralExpression { Value: decimal number }:
                    return TryGetInt32(number, out _);
                case NameExpression name:
                    return DiscoverIntegerVariable(name.Name, loop, read: true);
                case BinaryExpression { Operator: "+" or "-" or "*" or "%" } binary:
                    return DiscoverIntegerArithmetic(binary.Left, loop) &&
                        DiscoverIntegerArithmetic(binary.Right, loop);
                case IndexExpression { Target: NameExpression target } index:
                    return DiscoverIntegerSequence(target.Name, loop) &&
                        DiscoverIntegerArithmetic(index.Index, loop);
                case CallExpression { ArgumentNames.Count: 0 } call:
                    if (call.Name is "len" or "$count" && call.Arguments is [NameExpression sequence])
                    {
                        loop.Calls.TryAdd(call.Name, null);
                        return DiscoverIntegerSequence(sequence.Name, loop);
                    }
                    if (call.Name is "len" or "$count" || Interpreter.IsPrintAlias(call.Name))
                        return false;
                    _inlineFunctions ??= FindInlineFunctions();
                    if (!_inlineFunctions.TryGetValue(call.Name, out InlineFunction? function) ||
                        function.Info.Function.Parameters.Count != call.Arguments.Count)
                        return false;
                    loop.Calls.TryAdd(call.Name, function);
                    return call.Arguments.All(argument => DiscoverIntegerArithmetic(argument, loop));
                default:
                    return false;
            }
        }

        private Dictionary<string, InlineFunction> FindInlineFunctions()
        {
            var candidates = new Dictionary<string, InlineFunction>(StringComparer.Ordinal);
            foreach (FunctionInfo info in _functions)
            {
                FunctionStatement function = info.Function;
                // Only leaf expressions with no captures or side effects.
                // The runtime guard checks the actual declaration in scope.
                int budget = 32;
                if (function.Defaults.Count == 0 && function.Parameters.Count <= 8 &&
                    function.Body.Statements is [ReturnStatement { Value: { } result }] &&
                    IsInlineResult(result, function.Parameters, ref budget))
                    candidates.TryAdd(function.Name, new InlineFunction(info, result));
            }
            return candidates;
        }

        private static bool IsInlineResult(Expression expression, IReadOnlyList<string> parameters, ref int budget)
        {
            if (--budget < 0)
                return false;
            return expression switch
            {
                LiteralExpression { Value: decimal number } => TryGetInt32(number, out _),
                NameExpression name => parameters.Contains(name.Name, StringComparer.Ordinal),
                BinaryExpression { Operator: "+" or "-" or "*" or "%" } binary =>
                    IsInlineResult(binary.Left, parameters, ref budget) &&
                    IsInlineResult(binary.Right, parameters, ref budget),
                _ => false,
            };
        }

        private string EmitIntegerArithmetic(
            Expression expression, IntegerLoop loop, string retry, bool staged,
            Dictionary<string, string>? parameters = null)
        {
            switch (expression)
            {
                case LiteralExpression { Value: decimal number }:
                    return IntegerLiteral((int)number);
                case NameExpression name:
                    if (parameters is not null)
                        return parameters[name.Name];
                    IntegerLoopVariable variable = loop.Variables[name.Name];
                    return staged ? variable.Pending ?? variable.Value : variable.Value;
                case IndexExpression { Target: NameExpression target } index:
                {
                    string view = loop.Sequences[target.Name].View;
                    string position = EmitIntegerArithmetic(index.Index, loop, retry, staged);
                    EmitIntegerBailout($"{position} < 0 || {position} >= {view}.count", retry);
                    string element = Local("integer_element");
                    Line($"const AcValue *{element} = &{view}.values[(size_t)({position})];");
                    EmitIntegerBailout($"!{element}->is_integer", retry);
                    return $"{element}->as.integer";
                }
                case CallExpression call:
                {
                    if (loop.Calls[call.Name] is not { } function)
                        return loop.Sequences[((NameExpression)call.Arguments[0]).Name].View + ".count";

                    // Evaluate even unused arguments once in source order. In
                    // particular an unused argument can still trigger fallback.
                    var bindings = new Dictionary<string, string>(StringComparer.Ordinal);
                    for (int i = 0; i < call.Arguments.Count; i++)
                    {
                        string argument = EmitIntegerArithmetic(call.Arguments[i], loop, retry, staged);
                        bindings.Add(function.Info.Function.Parameters[i], argument);
                    }
                    return EmitIntegerArithmetic(function.Result, loop, retry, staged, bindings);
                }
            }

            var binary = (BinaryExpression)expression;
            string left = EmitIntegerArithmetic(binary.Left, loop, retry, staged, parameters);
            string right = EmitIntegerArithmetic(binary.Right, loop, retry, staged, parameters);
            if (binary.Operator == "%")
                EmitIntegerBailout($"{right} == 0", retry);
            else if (binary.Operator == "*")
                EmitIntegerBailout($"({left} == 0 && {right} < 0) || ({left} < 0 && {right} == 0)", retry);

            string result = Local("integer_result");
            Line($"int64_t {result} = (int64_t)({left}) {binary.Operator} (int64_t)({right});");
            if (binary.Operator == "%")
                EmitIntegerBailout($"{result} == 0 && {left} < 0", retry);
            else
                EmitIntegerBailout($"{result} < INT32_MIN || {result} > INT32_MAX", retry);

            return $"(int32_t){result}";
        }

        private void EmitIntegerBailout(string condition, string retry)
        {
            Line($"if ({condition}) {{ {retry} = 1; break; }}");
        }

        private static bool TryGetInt32(decimal number, out int integer)
        {
            if (number >= int.MinValue && number <= int.MaxValue && decimal.Truncate(number) == number)
            {
                integer = (int)number;
                return true;
            }

            integer = default;
            return false;
        }

        private static string IntegerLiteral(int number) => number.ToString(CultureInfo.InvariantCulture);
    }
}
