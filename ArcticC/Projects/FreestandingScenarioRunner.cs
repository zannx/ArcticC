using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArcticC.Compiler;
using ArcticC.Syntax;

namespace ArcticC.Projects;

internal enum FreestandingScenarioVerdict { Pass, Fail, Skipped }

internal sealed record FreestandingScenarioCaseResult(string Name, FreestandingScenarioVerdict Verdict, string? Failure,
    string? SerialPath = null, long? SerialStart = null, long? SerialEnd = null, string? ScreenshotPath = null);

internal sealed record FreestandingScenarioRunResult(string DirectoryPath, string ReportPath, string? ImageSha256,
    bool Cancelled, string? Failure, IReadOnlyList<FreestandingScenarioCaseResult> Cases);

internal static class FreestandingScenarioRunner
{
    internal const string ManifestFileName = "os-tests.json";
    private const int ReportVersion = 1;
    private const int MaximumManifestBytes = 256 * 1024;
    private const int MaximumCases = 32;
    private const int MaximumInputs = 128;
    private const int MaximumExpectedLines = 16;
    private const int MaximumExpectedLineBytes = 2_048;
    private static readonly TimeSpan CaseDeadline = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan QuitDeadline = TimeSpan.FromSeconds(7);
    private static readonly JsonSerializerOptions ReportJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    internal static async Task<FreestandingScenarioRunResult> RunAsync(string projectRoot, string evidenceParent,
        CancellationToken token, Action<FreestandingScenarioCaseResult>? onCaseCompleted = null)
    {
        token.ThrowIfCancellationRequested();
        string root = Path.GetFullPath(projectRoot);
        Scenario scenario = ReadManifest(root);
        token.ThrowIfCancellationRequested();

        string reportDirectory = CreateReportDirectory(evidenceParent);
        string reportPath = Path.Combine(reportDirectory, "report.json");
        DateTimeOffset started = DateTimeOffset.UtcNow;
        var boots = new List<BootCapture>();
        var results = new List<FreestandingScenarioCaseResult>(scenario.Cases.Count);
        DirectoryInfo? scratch = null;
        FreestandingQemuSession? guest = null;
        BootCapture? activeBoot = null;
        string? failure = null;
        string? imageSha256 = null;
        bool cancelled = false;
        long nextBootOffset = 0;

        try
        {
            string qemu = FreestandingBootPreview.FindQemu();
            scratch = Directory.CreateTempSubdirectory("arcticc-os-tests-");
            string imagePath = await Task.Run(() => FreestandingBootPreview.Compile(root, scratch.FullName, token,
                acknowledgePreviewInput: true), token).ConfigureAwait(false);
            await using var imageLease = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, useAsync: true);
            imageSha256 = Convert.ToHexString(await SHA256.HashDataAsync(imageLease, token).ConfigureAwait(false));
            string? storage = scenario.Storage ? Path.Combine(scratch.FullName, "scenario-storage.img") : null;

            foreach (ScenarioCase item in scenario.Cases)
            {
                string? screenshotPath = null;
                long? serialStart = null;
                long? serialEnd = null;
                FreestandingScenarioCaseResult result;
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (guest is not null && item.RestartBefore)
                    {
                        FreestandingQemuSession previous = guest;
                        guest = null;
                        string? stopFailure = await CloseAndCollectAsync(previous, activeBoot!, reportDirectory).ConfigureAwait(false);
                        if (stopFailure is not null)
                            throw new IOException($"QEMU could not stop cleanly before the requested restart. {stopFailure}");
                    }

                    if (guest is null)
                    {
                        int index = boots.Count + 1;
                        activeBoot = new BootCapture(index, Directory.CreateDirectory(Path.Combine(scratch.FullName, $"boot-{index:D2}")));
                        boots.Add(activeBoot);
                        nextBootOffset = 0;
                        guest = await FreestandingQemuSession.StartAsync(qemu, imagePath, activeBoot.Workspace.FullName,
                            token, storage).ConfigureAwait(false);
                        activeBoot.ProcessId = guest.ProcessId;
                        activeBoot.StartTimeUtc = guest.StartTimeUtc;
                        activeBoot.Arguments = guest.LaunchArguments;
                    }

                    if (!guest.IsRunning)
                        throw new IOException("QEMU stopped before the scenario step began.");
                    serialStart = item.Inputs.Count == 0 ? nextBootOffset : guest.SerialOffset;
                    serialEnd = await RunCaseAsync(guest, item, serialStart.Value, token).ConfigureAwait(false);
                    nextBootOffset = serialEnd.Value;
                    if (item.Screenshot)
                    {
                        byte[] png = await guest.CaptureAsync(token).ConfigureAwait(false);
                        string captureName = $"case-{results.Count + 1:D2}.png";
                        await WriteEvidenceAsync(reportDirectory, captureName, png).ConfigureAwait(false);
                        screenshotPath = captureName;
                    }
                    token.ThrowIfCancellationRequested();
                    result = CreateResult(item.Name, FreestandingScenarioVerdict.Pass, null);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    cancelled = true;
                    serialEnd ??= TryReadSerialOffset(guest);
                    result = CreateResult(item.Name, FreestandingScenarioVerdict.Skipped, "The run was cancelled during this case.");
                }
                catch (Exception exception) when (IsScenarioFailure(exception))
                {
                    serialEnd ??= TryReadSerialOffset(guest);
                    if (guest is null && activeBoot is not null && !activeBoot.Collected)
                        activeBoot.Failure = exception.Message;
                    result = CreateResult(item.Name, FreestandingScenarioVerdict.Fail, exception.Message);
                }

                results.Add(result);
                onCaseCompleted?.Invoke(result);
                if (result.Verdict != FreestandingScenarioVerdict.Pass)
                    break;

                FreestandingScenarioCaseResult CreateResult(string name, FreestandingScenarioVerdict verdict, string? detail) =>
                    new(name, verdict, detail, activeBoot?.SerialPath, serialStart, serialEnd, screenshotPath);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            cancelled = true;
        }
        catch (Exception exception) when (IsScenarioFailure(exception))
        {
            failure = exception.Message;
        }
        finally
        {
            if (activeBoot is { Collected: false })
                AppendFailure(await CloseAndCollectAsync(guest, activeBoot, reportDirectory).ConfigureAwait(false));
            foreach (BootCapture boot in boots)
                AppendFailure(DeleteWorkspace(boot.Workspace));
            if (scratch is not null)
                AppendFailure(DeleteWorkspace(scratch));
        }

        cancelled |= token.IsCancellationRequested;
        ClampSerialRanges(results, boots);
        while (results.Count != scenario.Cases.Count)
        {
            string reason = cancelled ? "The run was cancelled." : failure ?? "An earlier case failed.";
            var skipped = new FreestandingScenarioCaseResult(scenario.Cases[results.Count].Name,
                FreestandingScenarioVerdict.Skipped, reason);
            results.Add(skipped);
            onCaseCompleted?.Invoke(skipped);
        }

        await WriteReportAsync(reportDirectory, started, imageSha256, scenario.Storage, cancelled, failure, boots, results)
            .ConfigureAwait(false);
        return new(reportDirectory, reportPath, imageSha256, cancelled, failure, results.AsReadOnly());

        void AppendFailure(string? detail)
        {
            if (detail is not null)
                failure = failure is null ? detail : $"{failure} {detail}";
        }
    }

    private static async Task<long> RunCaseAsync(FreestandingQemuSession guest, ScenarioCase item, long offset, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(CaseDeadline);
        try
        {
            foreach (ScenarioInput input in item.Inputs)
            {
                if (input is ClickInput click)
                    await guest.ClickAsync(click.X, click.Y, deadline.Token, rightButton: click.RightButton).ConfigureAwait(false);
                else if (input is KeyInput keys)
                {
                    foreach (string key in keys.Keys)
                        await guest.KeyAsync(key, deadline.Token).ConfigureAwait(false);
                }
            }

            foreach (string line in item.ExpectedLines)
                offset = await guest.WaitForSerialLineAsync(line, offset, deadline.Token).ConfigureAwait(false);
            FreestandingSerialEvidence evidence = await guest.ReadSerialEvidenceAsync(deadline.Token).ConfigureAwait(false);
            if (offset > evidence.Bytes.LongLength)
                throw new IOException("The matching serial output exceeds the durable evidence limit.");
            return offset;
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The case deadline elapsed before all input and serial evidence was confirmed.", exception);
        }
    }

    private static async Task<string?> CloseAndCollectAsync(FreestandingQemuSession? guest, BootCapture boot, string reportDirectory)
    {
        string? failure = null;
        if (guest is not null)
        {
            using var timeout = new CancellationTokenSource(QuitDeadline);
            try
            {
                bool running = guest.IsRunning;
                boot.ExitCode = await guest.QuitAsync(timeout.Token).ConfigureAwait(false);
                boot.ExitTimeUtc = guest.ExitTimeUtc;
                boot.GracefulExit = running && boot.ExitCode == 0;
                if (!boot.GracefulExit)
                    failure = $"QEMU exited unexpectedly with code {boot.ExitCode}.";
            }
            catch (Exception exception) when (IsScenarioFailure(exception) || exception is OperationCanceledException)
            {
                failure = timeout.IsCancellationRequested ? "QEMU did not confirm a graceful shutdown in time." : exception.Message;
            }
            finally
            {
                try
                {
                    await guest.DisposeAsync().ConfigureAwait(false);
                    boot.ExitCode ??= await guest.Exit.ConfigureAwait(false);
                }
                catch (Exception exception) when (IsScenarioFailure(exception))
                {
                    failure ??= exception.Message;
                }
            }
        }

        try
        {
            FreestandingSerialEvidence serial = await FreestandingQemuSession.ReadSerialEvidenceAsync(boot.Workspace.FullName,
                CancellationToken.None).ConfigureAwait(false);
            await WriteEvidenceAsync(reportDirectory, boot.SerialPath, serial.Bytes).ConfigureAwait(false);
            boot.SerialBytes = serial.Bytes.LongLength;
            boot.SerialTruncated = serial.Truncated;
        }
        catch (Exception exception) when (IsScenarioFailure(exception))
        {
            failure ??= exception.Message;
        }

        boot.Collected = true;
        boot.Failure ??= failure;
        return failure;
    }

    private static long? TryReadSerialOffset(FreestandingQemuSession? guest)
    {
        try { return guest?.SerialOffset; }
        catch (Exception exception) when (IsScenarioFailure(exception)) { return null; }
    }

    private static void ClampSerialRanges(List<FreestandingScenarioCaseResult> results, List<BootCapture> boots)
    {
        var serialFiles = boots.ToDictionary(boot => boot.SerialPath, StringComparer.Ordinal);
        for (int i = 0; i < results.Count; i++)
        {
            FreestandingScenarioCaseResult result = results[i];
            long? length = result.SerialPath is { } path && serialFiles.TryGetValue(path, out BootCapture? boot)
                ? boot.SerialBytes : null;
            if (length is not { } available)
            {
                results[i] = result with { SerialPath = null, SerialStart = null, SerialEnd = null };
            }
            else if (result.SerialStart is { } start)
                results[i] = result with { SerialStart = Math.Min(start, available),
                    SerialEnd = Math.Min(Math.Max(start, result.SerialEnd ?? start), available) };

            if (result.Verdict == FreestandingScenarioVerdict.Pass &&
                (length is null || result.SerialEnd is null || result.SerialEnd > length))
                results[i] = results[i] with { Verdict = FreestandingScenarioVerdict.Fail,
                    Failure = "The confirmed serial evidence could not be saved." };
        }
    }

    private static async Task WriteReportAsync(string directory, DateTimeOffset started, string? sha256, bool storage,
        bool cancelled, string? failure, List<BootCapture> boots, List<FreestandingScenarioCaseResult> results)
    {
        var report = new
        {
            schemaVersion = ReportVersion,
            startedAtUtc = started,
            finishedAtUtc = DateTimeOffset.UtcNow,
            imageSha256 = sha256,
            storage,
            cancelled,
            failure,
            boots = boots.Select(boot => new { boot.Index, boot.ProcessId, boot.StartTimeUtc, boot.ExitTimeUtc, boot.Arguments,
                boot.SerialPath, boot.SerialBytes, boot.SerialTruncated, boot.ExitCode, boot.GracefulExit, boot.Failure }),
            cases = results.Select(item => new { item.Name, verdict = item.Verdict.ToString().ToUpperInvariant(), item.Failure,
                item.SerialPath, item.SerialStart, item.SerialEnd, item.ScreenshotPath }),
        };
        await WriteEvidenceAsync(directory, "report.json", JsonSerializer.SerializeToUtf8Bytes(report, ReportJson)).ConfigureAwait(false);
    }

    private static async Task WriteEvidenceAsync(string directory, string name, byte[] bytes)
    {
        string destination = Path.Combine(directory, name);
        string temporary = destination + ".partial";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, useAsync: true))
                await file.WriteAsync(bytes).ConfigureAwait(false);
            File.Move(temporary, destination);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string CreateReportDirectory(string parent)
    {
        string directory = Path.GetFullPath(parent);
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException($"The OS scenario evidence folder does not exist: {directory}");
        string name = $"arcticc-os-test-{DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}";
        return Directory.CreateDirectory(Path.Combine(directory, name)).FullName;
    }

    private static string? DeleteWorkspace(DirectoryInfo workspace)
    {
        try
        {
            FreestandingBootPreview.DeleteWorkspace(workspace);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"Could not remove temporary OS scenario files. {exception.Message}";
        }
    }

    private static bool IsScenarioFailure(Exception exception) => exception is IOException or UnauthorizedAccessException or
        NativeCompilationException or ProjectManifestException or LanguageException or TimeoutException or InvalidOperationException or Win32Exception;

    private static Scenario ReadManifest(string root)
    {
        string path = Path.Combine(root, ManifestFileName);
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint)) != 0)
            throw Invalid("The manifest must be a regular file in the project.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is <= 0 or > MaximumManifestBytes)
            throw Invalid($"The manifest must contain between 1 and {MaximumManifestBytes} bytes.");
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);

        try
        {
            int prefix = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            using JsonDocument document = JsonDocument.Parse(bytes.AsMemory(prefix),
                new JsonDocumentOptions { MaxDepth = 8 });
            CheckObject(document.RootElement, "storage", "cases");
            bool storage = OptionalBoolean(document.RootElement, "storage");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cases = new List<ScenarioCase>();
            foreach (JsonElement element in ReadArray(Required(document.RootElement, "cases"), "cases", MaximumCases, allowEmpty: false))
            {
                CheckObject(element, "name", "restartBefore", "inputs", "expectSerial", "screenshot");
                string name = ReadText(Required(element, "name"), "name", 80);
                if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) || !names.Add(name))
                    throw Invalid($"The case name '{name}' is not a unique, printable name.");
                bool restart = OptionalBoolean(element, "restartBefore");
                if (restart && cases.Count == 0)
                    throw Invalid("The first case cannot request a restart before the first boot.");
                IReadOnlyList<ScenarioInput> inputs = ReadInputs(element);
                var lines = new List<string>();
                foreach (JsonElement line in ReadArray(Required(element, "expectSerial"), "expectSerial", MaximumExpectedLines, allowEmpty: false))
                {
                    string expected = ReadText(line, "expectSerial", MaximumExpectedLineBytes);
                    if (expected.Length == 0 || expected.Any(ch => ch != '\t' && char.IsControl(ch)))
                        throw Invalid("expectSerial entries must each be one complete, nonempty line.");
                    lines.Add(expected);
                }
                cases.Add(new(name, restart, inputs, lines, OptionalBoolean(element, "screenshot")));
            }
            return new(storage, cases);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw Invalid("The manifest contains invalid or too deeply nested JSON.", exception);
        }
    }

    // Keep the declarative input surface limited to the commands the isolated guest accepts.
    private static List<ScenarioInput> ReadInputs(JsonElement element)
    {
        var inputs = new List<ScenarioInput>();
        if (!element.TryGetProperty("inputs", out JsonElement list))
            return inputs;
        int count = 0;
        foreach (JsonElement input in ReadArray(list, "inputs", MaximumInputs, allowEmpty: true))
        {
            CheckObject(input, "click", "rightClick", "keys");
            if (input.EnumerateObject().Count() != 1)
                throw Invalid("Each input must contain exactly one of click, rightClick or keys.");
            bool rightButton = input.TryGetProperty("rightClick", out JsonElement coordinates);
            if (rightButton || input.TryGetProperty("click", out coordinates))
            {
                if (coordinates.ValueKind != JsonValueKind.Array || coordinates.GetArrayLength() != 2 ||
                    !TryReadCoordinate(coordinates[0], FreestandingVisualLayout.ScreenWidth, out int x) ||
                    !TryReadCoordinate(coordinates[1], FreestandingVisualLayout.ScreenHeight, out int y))
                    throw Invalid($"{(rightButton ? "rightClick" : "click")} must contain a pair of integer coordinates inside the guest framebuffer.");
                inputs.Add(new ClickInput(x, y, rightButton));
                count++;
            }
            else
            {
                var values = new List<string>();
                foreach (JsonElement key in ReadArray(Required(input, "keys"), "keys", MaximumInputs, allowEmpty: false))
                {
                    string value = ReadText(key, "keys", 16);
                    if (!FreestandingQemuSession.IsSupportedKey(value))
                        throw Invalid("keys contains an unsupported guest key.");
                    values.Add(value);
                }
                inputs.Add(new KeyInput(values));
                count += values.Count;
            }
            if (count > MaximumInputs)
                throw Invalid($"A case accepts at most {MaximumInputs} clicks and keys in total.");
        }
        return inputs;
    }

    private static bool TryReadCoordinate(JsonElement item, int limit, out int value)
    {
        value = -1;
        return item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out value) && value >= 0 && value < limit;
    }

    private static void CheckObject(JsonElement element, params string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw Invalid("Expected an object.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal) || !seen.Add(property.Name))
                throw Invalid($"Unexpected or duplicate property '{property.Name}'.");
        }
    }

    private static JsonElement Required(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) ? value : throw Invalid($"Missing required property '{property}'.");

    private static bool OptionalBoolean(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out JsonElement value))
            return false;
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw Invalid($"'{property}' must be a boolean.");
        return value.GetBoolean();
    }

    private static JsonElement.ArrayEnumerator ReadArray(JsonElement item, string property, int limit, bool allowEmpty)
    {
        if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() > limit || !allowEmpty && item.GetArrayLength() == 0)
            throw Invalid($"'{property}' must be an array of {(allowEmpty ? 0 : 1)} to {limit} items.");
        return item.EnumerateArray();
    }

    private static string ReadText(JsonElement item, string property, int byteLimit)
    {
        if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } text || Encoding.UTF8.GetByteCount(text) > byteLimit)
            throw Invalid($"'{property}' must be a string of at most {byteLimit} UTF-8 bytes.");
        return text;
    }

    private static InvalidDataException Invalid(string detail, Exception? inner = null) =>
        new($"Invalid {ManifestFileName}. {detail}", inner);

    private sealed record Scenario(bool Storage, IReadOnlyList<ScenarioCase> Cases);
    private sealed record ScenarioCase(string Name, bool RestartBefore, IReadOnlyList<ScenarioInput> Inputs,
        IReadOnlyList<string> ExpectedLines, bool Screenshot);
    private abstract record ScenarioInput;
    private sealed record ClickInput(int X, int Y, bool RightButton) : ScenarioInput;
    private sealed record KeyInput(IReadOnlyList<string> Keys) : ScenarioInput;

    private sealed class BootCapture(int index, DirectoryInfo workspace)
    {
        internal int Index { get; } = index;
        internal DirectoryInfo Workspace { get; } = workspace;
        internal string SerialPath { get; } = $"boot-{index:D2}.serial.log";
        internal long? SerialBytes { get; set; }
        internal int? ProcessId { get; set; }
        internal DateTimeOffset? StartTimeUtc { get; set; }
        internal DateTimeOffset? ExitTimeUtc { get; set; }
        internal string[]? Arguments { get; set; }
        internal bool SerialTruncated { get; set; }
        internal int? ExitCode { get; set; }
        internal bool GracefulExit { get; set; }
        internal bool Collected { get; set; }
        internal string? Failure { get; set; }
    }
}
