using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace ArcticC.Compiler;

internal static partial class NativeCompiler
{
    // NativeHosted.c supplies an ABI entry, exit and unwind record, and a
    // reserved read/execute section. Only the staged executable is modified.
    // The emitted functions contain native jumps and calls to typed runtime
    // operations. Their constant pools have no opcodes or branch targets.
    private static class X64
    {
        private const int Capacity = 524288;
        private enum Op
        {
            End, Literal, Get, Unary, Binary, Array, Index, Member, Prepare, PrepareMember,
            Invoke, Truth, False, True, Jump, Equal, Assign, CheckIndex, SetIndex,
            CheckMember, SetMember, Define, DefineType, Module, Return, Safe, CheckReturn
        }

        private static ReadOnlySpan<byte> Widths =>
            [2, 4, 5, 5, 6, 5, 5, 5, 6, 7, 6, 5, 5, 5, 3, 5, 5, 4, 5, 4, 5, 3, 3, 3, 3, 2, 2];

        private static void Require(bool valid)
        {
            if (!valid) throw new NativeCompilationException("Invalid intermediate program for the x64 compiler.");
        }

        internal static bool Emit(Span<byte> runtime, ReadOnlySpan<byte> ir, CEmitter.HostedLayout layout,
            bool debug, CancellationToken token, out byte[]? descriptors)
        {
            descriptors = null;
            ReadOnlySpan<byte> marker = "ArcticC-aot-x641"u8;
            int offset = runtime.IndexOf(marker);
            if (offset < 0) return false; // Older unpacked runtime.
            offset += marker.Length;
            Require(runtime.Length - offset >= Capacity + 6 &&
                !runtime.Slice(offset, Capacity).ContainsAnyExcept((byte)0xcc) &&
                runtime.Slice(offset + Capacity, 6).SequenceEqual<byte>([0x48, 0x83, 0xc4, 0x20, 0x5b, 0xc3]));
            Require(BitConverter.IsLittleEndian && ir.Length >= 24 && ir.Length % 4 == 0);
            ReadOnlySpan<int> words = MemoryMarshal.Cast<byte, int>(ir);
            int count = words[0];
            Require(count > 0 && count <= (words.Length - 1) / 5);
            words = words[1..];
            using var index = new MemoryStream();
            using var table = new BinaryWriter(index);
            table.Write(count);
            using var code = new MemoryStream();
            for (int i = 0; i < count; ++i)
            {
                token.ThrowIfCancellationRequested();
                Require(words.Length >= 5);
                int variables = words[0], registers = words[1], length = words[2];
                Require(length >= 2 && length <= words.Length - 3 &&
                    (uint)variables <= layout.Strings && (uint)registers <= length);
                if (length > Capacity) return false;
                int start = (int)code.Position;
                int calls = EmitBlock(code, words.Slice(3, length), variables, registers, layout, debug);
                if (code.Length > Capacity) return false;
                table.Write(variables);
                table.Write(registers);
                table.Write(calls);
                table.Write(start);
                table.Write((int)code.Length);
                words = words[(length + 3)..];
            }
            Require(words.IsEmpty);
            code.GetBuffer().AsSpan(0, (int)code.Length).CopyTo(runtime[offset..]);
            descriptors = index.ToArray();
            return true;
        }

        private static int EmitBlock(MemoryStream code, ReadOnlySpan<int> words, int variables,
            int registers, CEmitter.HostedLayout layout, bool debug)
        {
            using var constants = new MemoryStream();
            var branches = new List<(int Site, int Target)>();
            var loads = new List<(int Site, int Data)>();
            int[] labels = new int[words.Length];
            int calls = 0;
            bool windows = OperatingSystem.IsWindows();
            code.Write([0xf3, 0x0f, 0x1e, 0xfa]); // endbr64 at each function entry
            for (int pc = 0; pc < words.Length;)
            {
                labels[pc] = (int)code.Position;
                Require((uint)words[pc] < Widths.Length);
                Op op = (Op)words[pc];
                int width = Widths[(int)op];
                Require(width <= words.Length - pc && (uint)words[pc + 1] < layout.Spans);
                var args = words.Slice(pc + 2, width - 2);
                pc += width;
                Require((op == Op.End) == (pc == words.Length));
                bool conditional = op is Op.False or Op.True or Op.Equal;
                // A break or continue can be the only instruction on a line.
                // Give the debugger a stop site before the native jump.
                if (op != Op.End && (op != Op.Jump || debug))
                {
                    Validate(op, args, registers, variables, layout, ref calls);
                    // RBX is the saved frame. Pass (frame, constants) using
                    // Win64 RCX/RDX or System V RDI/RSI.
                    code.Write(windows ? [0x48,0x89,0xd9, 0x48,0x8d,0x15] : [0x48,0x89,0xdf, 0x48,0x8d,0x35]);
                    loads.Add(((int)code.Position, (int)constants.Position));
                    code.Write([0,0,0,0]); // RIP-relative address of the operands
                    var data = words.Slice(pc - width + 1, width - (conditional || op == Op.Jump ? 2 : 1));
                    constants.Write(MemoryMarshal.AsBytes(data));
                    code.Write([0x48,0x8b,0x03]); // mov rax, [rbx] (immutable operation table)
                    int displacement = 8 * (int)op;
                    if (displacement < 128) code.Write([0xff,0x50,(byte)displacement]);
                    else code.Write([0xff,0x90,(byte)displacement,0,0,0]);
                }
                if (conditional || op is Op.Jump or Op.Return or Op.End)
                {
                    if (conditional) code.Write([0x85,0xc0,0x0f,0x85]); // test eax,eax; jnz
                    else code.WriteByte(0xe9);
                    int target = op is Op.Return or Op.End ? -1 : args[^1];
                    Require(op is Op.Return or Op.End || (uint)target < words.Length);
                    branches.Add(((int)code.Position, target));
                    code.Write([0,0,0,0]);
                }
                if (code.Length + constants.Length > Capacity)
                {
                    code.SetLength(Capacity + 1);
                    return 0;
                }
            }

            while (code.Position % 4 != 0) code.WriteByte(0xcc);
            foreach (var (site, target) in branches)
            {
                int destination = target < 0 ? Capacity : labels[target];
                Require(destination != 0); // target must be an instruction boundary
                Patch(code, site, destination);
            }
            foreach (var (site, data) in loads) Patch(code, site, (int)code.Position + data);
            constants.WriteTo(code);
            return calls;
        }

        private static void Patch(MemoryStream code, int site, int address) =>
            BinaryPrimitives.WriteInt32LittleEndian(code.GetBuffer().AsSpan(site, 4), address - site - 4);

        // Validate the lowering pass (including any cached blocks) before
        // converting indices to native call arguments. See ac_host_validate.
        private static void Validate(Op op, ReadOnlySpan<int> a, int r, int variables,
            CEmitter.HostedLayout layout, ref int calls)
        {
            bool Reg(int n) => (uint)n < r;
            bool Str(int n) => (uint)n < layout.Strings;
            bool Range(int start, int count) => count == 0 || (Reg(start) && (uint)count <= r - start);
            if (op is Op.Prepare or Op.PrepareMember)
            {
                var call = a[(op == Op.PrepareMember ? 2 : 1)..];
                Require(Reg(a[0]) && (op == Op.Prepare || Reg(a[1])) && Str(call[0]) &&
                    (uint)call[1] <= r && (uint)call[2] < layout.TableLengths.Length &&
                    (call[2] == 0 || layout.TableLengths[call[2]] == call[1]));
                calls = Math.Max(calls, a[0] + 1);
                return;
            }
            Require(op switch
            {
                Op.Literal => Reg(a[0]) && (uint)a[1] < layout.Literals,
                Op.Get => Reg(a[0]) && (a[1] == -1 || (uint)a[1] < variables) && Str(a[2]),
                Op.Unary or Op.Truth or Op.SetMember => Reg(a[0]) && Str(a[1]) && Reg(a[2]),
                Op.Binary => Reg(a[0]) && (uint)a[1] <= 11 && Reg(a[2]) && Reg(a[3]),
                Op.Array => Reg(a[0]) && Range(a[1], a[2]),
                Op.Index or Op.SetIndex => Reg(a[0]) && Reg(a[1]) && Reg(a[2]),
                Op.Member => Reg(a[0]) && Reg(a[1]) && Str(a[2]),
                Op.Invoke => Reg(a[0]) && (uint)a[1] < calls && Range(a[2], a[3]),
                Op.False or Op.True => Str(a[0]) && Reg(a[1]),
                Op.Equal or Op.CheckIndex => Reg(a[0]) && Reg(a[1]),
                Op.Assign => (uint)a[0] < variables && Str(a[1]) && Reg(a[2]),
                Op.CheckMember => Reg(a[0]) && Str(a[1]),
                Op.Define => (uint)a[0] < layout.Functions,
                Op.DefineType => (uint)a[0] < layout.Types,
                Op.Module => (uint)a[0] < layout.ModuleSlots.Length && (uint)layout.ModuleSlots[a[0]] < variables,
                Op.Return => Reg(a[0]),
                Op.Safe or Op.CheckReturn or Op.Jump => true,
                _ => false
            });
        }
    }
}
