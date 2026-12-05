namespace ArcticC.Projects;

internal sealed class FreestandingWindowSerial
{
    private FreestandingWindowSerial(string? suffix, bool useStorage)
    {
        if (suffix is null)
            return;

        ConsolePipe = $"arcticc-app-{suffix}";
        if (!useStorage)
            return;

        InstallerPipe = $"arcticc-install-{suffix}";
        DisplayPipe = $"arcticc-display-{suffix}";
    }

    internal string? ConsolePipe { get; }
    internal string? InstallerPipe { get; }
    internal string? DisplayPipe { get; }

    internal static FreestandingWindowSerial Create(bool useStorage, bool useQmp = false) =>
        new(useStorage || useQmp ? Guid.NewGuid().ToString("N") : null, useStorage);

    internal void AppendArguments(ICollection<string> arguments)
    {
        if (ConsolePipe is null)
        {
            arguments.Add("-serial");
            arguments.Add("stdio");
            return;
        }

        AppendPipe(arguments, "arcticc-serial", ConsolePipe);
        if (InstallerPipe is not null && DisplayPipe is not null)
        {
            AppendPipe(arguments, "arcticc-installer", InstallerPipe);
            // With storage, the guest uses COM2 for installation and COM3 for monitor changes.
            AppendPipe(arguments, "arcticc-display", DisplayPipe);
        }
    }

    internal static string EncodeDisplayCommand(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, (int)ushort.MaxValue);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, (int)ushort.MaxValue);
        return FormattableString.Invariant($"\u001eV{width:X4}{height:X4}");
    }

    private static void AppendPipe(ICollection<string> arguments, string id, string name)
    {
        arguments.Add("-chardev");
        arguments.Add($"pipe,id={id},path={name}");
        arguments.Add("-serial");
        arguments.Add($"chardev:{id}");
    }
}
