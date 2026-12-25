using ArcticC.Tooling;

internal static class AdapterHost
{
    public static int Main(string[] args) => args is ["dap"]
        ? DebugAdapter.Run(Console.OpenStandardInput(), Console.OpenStandardOutput(), Console.Error)
        : 2;
}
