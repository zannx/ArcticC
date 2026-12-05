using System.Globalization;
using ArcticC.Syntax;

namespace ArcticC.Compiler;

internal static partial class CEmitter
{
    private sealed partial class Emitter
    {
        private string? EmitIntegerWhile(WhileStatement loop)
        {
            if (loop.Condition is not BinaryExpression condition ||
                condition.Operator is not ("<" or "<=" or ">" or ">=" or "==" or "!=") ||
                loop.Body.Statements.Count == 0)
                return null;

            var slots = new Dictionary<string, int>(StringComparer.Ordinal);
            if (!DiscoverIntegerAtom(condition.Left, slots) || !DiscoverIntegerAtom(condition.Right, slots))
                return null;

            var assignments = new List<AssignmentStatement>();
            var targets = new HashSet<string>(StringComparer.Ordinal);
            foreach (Statement statement in loop.Body.Statements)
            {
                if (statement is not AssignmentStatement assignment ||
                    !DiscoverIntegerVariable(assignment.Name, slots) ||
                    !DiscoverIntegerArithmetic(assignment.Value, slots))
                    return null;

                assignments.Add(assignment);
                targets.Add(assignment.Name);
            }

            var variables = new Dictionary<string, IntegerLoopVariable>(StringComparer.Ordinal);
            foreach ((string name, int slot) in slots)
            {
                string value = Local("integer");
                string? pending = targets.Contains(name) ? Local("pending_integer") : null;
                variables.Add(name, new IntegerLoopVariable(slot, value, pending));
            }

            string guard = string.Join(" && ", variables.Values.Select(variable =>
                $"{variable.Storage}.name != NULL && {variable.Storage}.value.is_integer"));
            string done = Local("integer_loop_done");
            string retry = Local("integer_loop_retry");
            Line($"if ({guard})");
            OpenBrace();
            Line("ac_gc_safepoint(&frame);");
            foreach (IntegerLoopVariable variable in variables.Values)
                Line($"int32_t {variable.Value} = {variable.Storage}.value.as.integer;");
            Line($"int {retry} = 0;");

            // A constant controlling expression preserves intentional infinite loops.
            Line("for (;;)");
            OpenBrace();
            string left = IntegerAtom(condition.Left, variables, staged: false);
            string right = IntegerAtom(condition.Right, variables, staged: false);
            Line($"if (!({left} {condition.Operator} {right})) break;");

            // The generic loop will replay an unfinished iteration. Its writes must remain staged.
            foreach (IntegerLoopVariable variable in variables.Values)
            {
                if (variable.Pending is not null)
                    Line($"int32_t {variable.Pending} = {variable.Value};");
            }
            foreach (AssignmentStatement assignment in assignments)
            {
                string value = EmitIntegerArithmetic(assignment.Value, variables, retry);
                Line($"{variables[assignment.Name].Pending} = {value};");
            }
            foreach (IntegerLoopVariable variable in variables.Values)
            {
                if (variable.Pending is not null)
                    Line($"{variable.Value} = {variable.Pending};");
            }
            CloseBrace();

            foreach (IntegerLoopVariable variable in variables.Values)
            {
                if (variable.Pending is not null)
                    Line($"{variable.Storage}.value = ac_int({variable.Value});");
            }
            Line($"if (!{retry}) goto {done};");
            CloseBrace();
            return done;
        }

        private bool DiscoverIntegerArithmetic(Expression expression, Dictionary<string, int> slots) =>
            expression is BinaryExpression binary
                ? binary.Operator is "+" or "-" or "*" or "%" &&
                    DiscoverIntegerArithmetic(binary.Left, slots) &&
                    DiscoverIntegerArithmetic(binary.Right, slots)
                : DiscoverIntegerAtom(expression, slots);

        private bool DiscoverIntegerAtom(Expression expression, Dictionary<string, int> slots) => expression switch
        {
            LiteralExpression { Value: decimal number } => TryGetInt32(number, out _),
            NameExpression name => DiscoverIntegerVariable(name.Name, slots),
            _ => false,
        };

        private bool DiscoverIntegerVariable(string name, Dictionary<string, int> slots)
        {
            if (!_currentLayout.TryGetSlot(name, out int slot))
                return false;
            slots.TryAdd(name, slot);
            return true;
        }

        private string EmitIntegerArithmetic(
            Expression expression,
            Dictionary<string, IntegerLoopVariable> variables,
            string retry)
        {
            if (expression is not BinaryExpression binary)
                return IntegerAtom(expression, variables, staged: true);

            string left = EmitIntegerArithmetic(binary.Left, variables, retry);
            string right = EmitIntegerArithmetic(binary.Right, variables, retry);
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

        private static string IntegerAtom(
            Expression expression,
            Dictionary<string, IntegerLoopVariable> variables,
            bool staged)
        {
            if (expression is LiteralExpression { Value: decimal number })
                return IntegerLiteral((int)number);

            IntegerLoopVariable variable = variables[((NameExpression)expression).Name];
            return staged ? variable.Pending ?? variable.Value : variable.Value;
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

        private sealed record IntegerLoopVariable(int Slot, string Value, string? Pending)
        {
            internal string Storage => $"scope->variables[(size_t){Slot}]";
        }
    }
}
