using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nexaflow.Media.Audio;

/// <summary>
/// Says when Windows makes another device the default for music — chosen by the listener, or because the one in use went away —
/// through an endpoint notification registered with the device enumerator. The callback comes on a thread of Windows' own, so it
/// only flags the change for the playback thread to act on.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class DefaultDeviceWatch : IMMNotificationClient, IDisposable
{
    private readonly IMMDeviceEnumerator _enumerator;
    private readonly Action _changed;

    public DefaultDeviceWatch(Action changed)
    {
        _changed = changed;
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        try { WasapiStreams.Check(_enumerator.RegisterEndpointNotificationCallback(this)); }
        catch
        {
            Marshal.ReleaseComObject(_enumerator);
            throw;
        }
    }

    public void Dispose()
    {
        _enumerator.UnregisterEndpointNotificationCallback(this);
        Marshal.ReleaseComObject(_enumerator);
    }

    int IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId)
    {
        if (flow == WasapiStreams.RenderFlow && role == WasapiStreams.MultimediaRole) _changed();
        return 0;
    }

    int IMMNotificationClient.OnDeviceStateChanged(string deviceId, int newState) => 0;

    int IMMNotificationClient.OnDeviceAdded(string deviceId) => 0;

    int IMMNotificationClient.OnDeviceRemoved(string deviceId) => 0;

    int IMMNotificationClient.OnPropertyValueChanged(string deviceId, EndpointPropertyKey key) => 0;
}
