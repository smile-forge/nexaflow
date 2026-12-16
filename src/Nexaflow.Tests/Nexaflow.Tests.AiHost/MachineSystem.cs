using Nexaflow.AiHost.Contracts;
using Nexaflow.AiHost.Windows;

namespace Nexaflow.Tests.AiHost;

/// <summary>This machine's AI host system, as the app hands it to the SDK and the host executable uses it: one for the suite.</summary>
internal static class MachineSystem
{
    public static IAiHostSystem Instance { get; } = new WindowsAiHostSystem();
}
