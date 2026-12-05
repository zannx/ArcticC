namespace ArcticC.Projects;

internal enum PreviewTarget { HostedBrowser, SystemBrowser, Qemu }

internal enum PreviewPhase { Preparing, Starting, Running, Paused, Stopping, Stopped, Failed }

internal sealed class PreviewSession
{
    internal PreviewSession(string root, PreviewTarget target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (!Enum.IsDefined(target))
            throw new ArgumentOutOfRangeException(nameof(target));

        Root = root;
        Target = target;
    }

    internal string Root { get; }
    internal PreviewTarget Target { get; }
    internal PreviewPhase Phase { get; private set; } = PreviewPhase.Preparing;
    internal string? Detail { get; private set; }
    internal Uri? Address { get; private set; }
    internal bool IsActive => Phase is not (PreviewPhase.Stopped or PreviewPhase.Failed);

    // The owner serializes updates. Stopping cannot be superseded by a late ready callback.
    internal bool TryUpdate(PreviewPhase phase, string? detail = null, Uri? address = null)
    {
        if (!IsActive || phase != Phase && !PermitsTransition(Phase, phase))
            return false;
        if (phase == PreviewPhase.Paused && Target != PreviewTarget.Qemu)
            return false;
        if (address is not null && (phase != PreviewPhase.Running ||
            Target is not (PreviewTarget.HostedBrowser or PreviewTarget.SystemBrowser) ||
            !address.IsAbsoluteUri || address.Scheme is not ("http" or "https") || address.Host.Length == 0))
            return false;

        Phase = phase;
        Detail = detail;
        Address = phase == PreviewPhase.Running ? address ?? Address : null;
        return true;
    }

    private static bool PermitsTransition(PreviewPhase current, PreviewPhase next) => (current, next) switch
    {
        (PreviewPhase.Preparing, PreviewPhase.Starting or PreviewPhase.Stopping or PreviewPhase.Stopped or PreviewPhase.Failed) => true,
        (PreviewPhase.Starting, PreviewPhase.Running or PreviewPhase.Stopping or PreviewPhase.Stopped or PreviewPhase.Failed) => true,
        (PreviewPhase.Running, PreviewPhase.Paused or PreviewPhase.Stopping or PreviewPhase.Stopped or PreviewPhase.Failed) => true,
        (PreviewPhase.Paused, PreviewPhase.Running or PreviewPhase.Stopping or PreviewPhase.Stopped or PreviewPhase.Failed) => true,
        (PreviewPhase.Stopping, PreviewPhase.Stopped or PreviewPhase.Failed) => true,
        _ => false,
    };
}
