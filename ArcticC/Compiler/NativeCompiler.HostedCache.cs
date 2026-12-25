using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ArcticC.Tooling;

namespace ArcticC.Compiler;

internal static partial class NativeCompiler
{
    private static void LowerTree(byte[] tree, Stream output, CancellationToken token)
    {
        int exit = SelfHostCommand.Lower(tree, output, token, out string diagnostic);
        if (exit != 0)
            throw new NativeCompilationException($"Hosted compiler exited with {exit}. {diagnostic}");
    }

    // Only lowering is cached. Parse and link on every build, including fresh
    // literal, slot, span and declaration tables. lower.arcticc resets all
    // instruction state for each block and sees only its serialized input.
    private static void LowerIncrementally(string source, byte[] tree, List<int> starts, Stream output,
        CancellationToken token, Action<string>? report)
    {
        var path = HostedCachePath(source);
        var previous = ReadHostedCache(path);
        int count = starts.Count;
        var keys = new byte[count][];
        var blocks = new byte[count][];
        List<int> needed = [];
        using var request = new MemoryStream();
        request.Write(new byte[4]);
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            int end = i + 1 == count ? tree.Length : starts[i + 1];
            var input = tree.AsSpan(starts[i], end - starts[i]);
            keys[i] = SHA256.HashData(input);
            if (previous.TryGetValue(Convert.ToHexString(keys[i]), out var block))
                blocks[i] = block;
            else
            {
                needed.Add(i);
                request.Write(input);
            }
        }

        if (needed.Count != 0)
        {
            BinaryPrimitives.WriteInt32LittleEndian(request.GetBuffer(), needed.Count);
            using var response = new MemoryStream();
            LowerTree(request.ToArray(), response, token);
            var data = response.GetBuffer().AsSpan(0, checked((int)response.Length));
            if (data.Length < 4 || BinaryPrimitives.ReadInt32LittleEndian(data) != needed.Count)
                throw new NativeCompilationException("Invalid hosted block count.");
            data = data[4..];
            foreach (int i in needed)
            {
                int size = HostedBlockLength(data);
                if (size == 0) throw new NativeCompilationException("Invalid hosted block size.");
                blocks[i] = data[..size].ToArray();
                data = data[size..];
            }
            if (!data.IsEmpty) throw new NativeCompilationException("Trailing hosted instructions.");
        }
        token.ThrowIfCancellationRequested();
        output.Write(tree, 0, 4);
        foreach (var block in blocks) output.Write(block);
        if (needed.Count > 0) WriteHostedCache(path, keys, blocks);
        report?.Invoke($"Hosted incremental: lowered {needed.Count}, reused {count - needed.Count}, linked {count}.");
    }

    private const int CacheLimit = 64 * 1024 * 1024;

    private static int HostedBlockLength(ReadOnlySpan<byte> data)
    {
        if (data.Length < 20) return 0;
        int words = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        return words >= 2 && words <= (data.Length - 12) / 4 ? 12 + words * 4 : 0;
    }

    private static string? HostedCachePath(string source)
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (!Path.IsPathFullyQualified(root)) return null;
        string compiler = Convert.ToHexString(SelfHostCommand.LowerFingerprint());
        string entry = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        return Path.Combine(root, "ArcticC", "lower-v1", compiler, entry + ".bin");
    }

    private static Dictionary<string, byte[]> ReadHostedCache(string? path)
    {
        if (path is null) return [];
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is < 32 or > CacheLimit) return [];
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            var data = bytes.AsSpan(32);
            if (!SHA256.HashData(data).AsSpan().SequenceEqual(bytes.AsSpan(0, 32))) return [];
            Dictionary<string, byte[]> entries = new(StringComparer.Ordinal);
            while (!data.IsEmpty)
            {
                if (data.Length < 32 || entries.Count >= 100000) return [];
                int size = HostedBlockLength(data[32..]);
                if (size == 0) return [];
                entries[Convert.ToHexString(data[..32])] = data.Slice(32, size).ToArray();
                data = data[(32 + size)..];
            }
            return entries;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static void WriteHostedCache(string? path, byte[][] keys, byte[][] blocks)
    {
        if (path is null || blocks.Sum(b => b.LongLength + 32) + 32 > CacheLimit) return;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Position = 32;
                for (int i = 0; i < blocks.Length; i++)
                {
                    hash.AppendData(keys[i]);
                    hash.AppendData(blocks[i]);
                    file.Write(keys[i]);
                    file.Write(blocks[i]);
                }
                file.Position = 0;
                file.Write(hash.GetHashAndReset());
            }
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { DeleteTemporaryFile(temp); }
    }
}
