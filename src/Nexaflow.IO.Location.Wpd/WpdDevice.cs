using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using ComStream = System.Runtime.InteropServices.ComTypes.IStream;

namespace Nexaflow.IO.Location.Wpd;

/// <summary>A storage a portable device shares — internal storage, an SD card — the top folders of its location.</summary>
internal sealed record WpdStorage(string Id, string Name, string? FileSystem, long? Capacity, long? Free, bool IsReadOnly);

/// <summary>An object on a portable device: a folder, or a file with its size and the time it was last changed.</summary>
internal sealed record WpdObject(string Id, string Name, bool IsFolder, long Size, DateTime? Modified);

/// <summary>
/// A phone's or camera's objects over MTP, through Windows Portable Devices, each named by its WPD object id: the storages it shares,
/// what each folder holds, a file's bytes, and new files, folders, renames and deletes.
/// </summary>
/// <remarks>
/// A phone shares nothing while it is locked or set to charge only; its storages appear when it is unlocked and allows file
/// transfer, which the device announces as an event — raised here as <see cref="Changed"/>. The device is opened through the
/// free-threaded <c>PortableDeviceFTM</c>, so calls may come from any thread.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class WpdDevice : IDisposable
{
    const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    const uint SecurityImpersonation = 0x20000;
    const uint DeleteWithRecursion = 1, DeleteNoRecursion = 0;
    const int AccessDenied = unchecked((int)0x80070005);
    const int EnumerateBatch = 64;
    const int BufferSize = 256 * 1024;

    readonly IPortableDevice _device;
    readonly IPortableDeviceContent _content;
    readonly IPortableDeviceProperties _properties;
    readonly IPortableDeviceResources _resources;
    readonly IPortableDeviceKeyCollection _listKeys;
    readonly Events _events;
    readonly string? _cookie;
    bool _disposed;

    WpdDevice(IPortableDevice device, bool readOnly)
    {
        _device = device;
        IsReadOnly = readOnly;
        _device.Content(out _content);
        _content.Properties(out _properties);
        _content.Transfer(out _resources);
        _listKeys = Keys(WpdKeys.ObjectName, WpdKeys.ObjectOriginalFileName, WpdKeys.ObjectContentType, WpdKeys.ObjectSize,
            WpdKeys.ObjectDateModified, WpdKeys.ObjectIsHidden, WpdKeys.ObjectIsSystem);
        Name = DeviceName();
        Facts = DeviceFacts();
        _events = new Events(this);
        try { _device.Advise(0, _events, null, out var cookie); _cookie = cookie; }
        catch (COMException) { _cookie = null; }
    }

    /// <summary>Opens the device for reading and writing, or for reading only where it allows no more.</summary>
    public static WpdDevice Open(string devicePath)
    {
        var device = WpdGuids.Create<IPortableDevice>(WpdGuids.PortableDeviceFtm);
        try
        {
            device.Open(devicePath, ClientInfo(GenericRead | GenericWrite));
            return new WpdDevice(device, readOnly: false);
        }
        catch (COMException e) when (e.HResult == AccessDenied)
        {
            device.Open(devicePath, ClientInfo(GenericRead));
            return new WpdDevice(device, readOnly: true);
        }
    }

    public string Name { get; }

    /// <summary>Opened for reading only: the device would not let it write.</summary>
    public bool IsReadOnly { get; }

    /// <summary>The device object's own account of itself: manufacturer, model, firmware, the MTP version it speaks, its type.</summary>
    public IReadOnlyDictionary<string, string> Facts { get; }

    /// <summary>Raised when anything on the device is added, removed or changed — a storage shared on unlocking among them. May
    /// fire on any thread.</summary>
    public event Action? Changed;

    public IReadOnlyList<WpdStorage> Storages()
    {
        var keys = Keys(WpdKeys.ObjectName, WpdKeys.ObjectContentType, WpdKeys.FunctionalObjectCategory, WpdKeys.StorageDescription,
            WpdKeys.StorageFileSystemType, WpdKeys.StorageCapacity, WpdKeys.StorageFreeSpace, WpdKeys.StorageAccessCapability);
        var storages = new List<WpdStorage>();
        foreach (var id in Children(WpdGuids.DeviceObjectId, CancellationToken.None))
        {
            _properties.GetValues(id, keys, out var values);
            if (GuidOf(values, WpdKeys.ObjectContentType) != WpdGuids.ContentFunctionalObject
                || GuidOf(values, WpdKeys.FunctionalObjectCategory) != WpdGuids.CategoryStorage)
                continue;
            storages.Add(new WpdStorage(id,
                TextOf(values, WpdKeys.StorageDescription) ?? TextOf(values, WpdKeys.ObjectName) ?? id,
                TextOf(values, WpdKeys.StorageFileSystemType),
                LongOf(values, WpdKeys.StorageCapacity), LongOf(values, WpdKeys.StorageFreeSpace),
                IsReadOnly || UIntOf(values, WpdKeys.StorageAccessCapability) is > 0));
        }
        return storages;
    }

    /// <summary>What a folder or storage holds, the device's own hidden system objects left out.</summary>
    public IReadOnlyList<WpdObject> List(string folderId, CancellationToken ct)
    {
        var objects = new List<WpdObject>();
        foreach (var id in Children(folderId, ct))
        {
            _properties.GetValues(id, _listKeys, out var values);
            if (BoolOf(values, WpdKeys.ObjectIsHidden) && BoolOf(values, WpdKeys.ObjectIsSystem)) continue;
            objects.Add(ObjectOf(id, values));
        }
        return objects;
    }

    /// <summary>A file's bytes, front to back.</summary>
    public Stream OpenRead(string fileId)
    {
        uint optimal = BufferSize;
        var key = WpdKeys.ResourceDefault;
        _resources.GetStream(fileId, ref key, 0 /* STGM_READ */, ref optimal, out var stream);
        return new ComReadStream(stream);
    }

    /// <summary>Makes a file of <paramref name="length"/> bytes read from <paramref name="content"/> in a folder: a device is told
    /// the size of a file before its bytes.</summary>
    public async Task<WpdObject> WriteAsync(string folderId, string name, long length, DateTime? modified, Stream content, CancellationToken ct)
    {
        var values = NewObject(folderId, name, WpdGuids.ContentGenericFile, WpdGuids.FormatUnspecified);
        var size = WpdKeys.ObjectSize;
        values.SetUnsignedLargeIntegerValue(ref size, (ulong)length);
        if (modified is { } when)
        {
            var date = PropVariant.OleDate(when);
            var key = WpdKeys.ObjectDateModified;
            values.SetValue(ref key, ref date);
        }

        uint optimal = BufferSize;
        IntPtr cookie = IntPtr.Zero;
        _content.CreateObjectWithPropertiesAndData(values, out var data, ref optimal, ref cookie);
        if (cookie != IntPtr.Zero) Marshal.FreeCoTaskMem(cookie);
        try
        {
            var buffer = new byte[Math.Max(optimal, 64 * 1024)];
            int read;
            while ((read = await content.ReadAsync(buffer, ct)) > 0) data.Write(buffer, read, IntPtr.Zero);
            data.Commit(0);
            ((IPortableDeviceDataStream)data).GetObjectID(out var id);
            return new WpdObject(id, name, IsFolder: false, length, modified);
        }
        catch
        {
            ((IPortableDeviceDataStream)data).Cancel();
            throw;
        }
        finally
        {
            Marshal.ReleaseComObject(data);
        }
    }

    public WpdObject CreateFolder(string folderId, string name)
    {
        var values = NewObject(folderId, name, WpdGuids.ContentFolder, WpdGuids.FormatPropertiesOnly);
        IntPtr made = IntPtr.Zero;
        _content.CreateObjectWithPropertiesOnly(values, ref made);
        try { return new WpdObject(Marshal.PtrToStringUni(made)!, name, IsFolder: true, 0, DateTime.Now); }
        finally { Marshal.FreeCoTaskMem(made); }
    }

    /// <summary>Gives an object a new name in its folder. The file name is what a phone shows and keeps.</summary>
    public void Rename(string id, string name)
    {
        var values = WpdGuids.Create<IPortableDeviceValues>(WpdGuids.PortableDeviceValues);
        var original = WpdKeys.ObjectOriginalFileName;
        values.SetStringValue(ref original, name);
        _properties.SetValues(id, values, out var results);
        var error = WpdKeys.ObjectOriginalFileName;
        try { results.GetErrorValue(ref error, out var hr); Marshal.ThrowExceptionForHR(hr); }
        catch (COMException e) when (e.HResult == unchecked((int)0x80070490)) { } // ERROR_NOT_FOUND: no error recorded for the key
    }

    /// <summary>Deletes an object — a folder only with what it holds when <paramref name="recursive"/>.</summary>
    public void Delete(string id, bool recursive)
    {
        var ids = WpdGuids.Create<IPortableDevicePropVariantCollection>(WpdGuids.PortableDevicePropVariantCollection);
        var value = PropVariant.Text(id);
        try { ids.Add(ref value); }
        finally { PropVariant.PropVariantClear(ref value); }
        _content.Delete(recursive ? DeleteWithRecursion : DeleteNoRecursion, ids, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_cookie is not null) _device.Unadvise(_cookie);
            _device.Close();
        }
        catch (COMException) { }
        Marshal.ReleaseComObject(_device);
    }

    // ── Reading the device ─────────────────────────────────────────────────────────────────────────────────

    IEnumerable<string> Children(string parentId, CancellationToken ct)
    {
        _content.EnumObjects(0, parentId, null, out var objects);
        var batch = new IntPtr[EnumerateBatch];
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            uint fetched = 0;
            int hr = objects.Next(EnumerateBatch, batch, ref fetched);
            for (int i = 0; i < fetched; i++)
            {
                string id = Marshal.PtrToStringUni(batch[i])!;
                Marshal.FreeCoTaskMem(batch[i]);
                yield return id;
            }
            if (hr != 0 || fetched == 0) yield break;   // S_FALSE: the last of them
        }
    }

    string DeviceName()
    {
        try
        {
            _properties.GetValues(WpdGuids.DeviceObjectId, Keys(WpdKeys.DeviceFriendlyName, WpdKeys.DeviceModel), out var values);
            return TextOf(values, WpdKeys.DeviceFriendlyName) ?? TextOf(values, WpdKeys.DeviceModel) ?? "Portable device";
        }
        catch (COMException) { return "Portable device"; }
    }

    /// <summary>The device object's own account of itself, each property it answers: "protocol" is the MTP version it speaks
    /// ("MTP: 1.10"), "type" the WPD_DEVICE_TYPES value (0 generic, 1 camera, 2 media player, 3 phone …).</summary>
    Dictionary<string, string> DeviceFacts()
    {
        var facts = new Dictionary<string, string>();
        try
        {
            _properties.GetValues(WpdGuids.DeviceObjectId,
                Keys(WpdKeys.DeviceManufacturer, WpdKeys.DeviceModel, WpdKeys.DeviceFirmwareVersion, WpdKeys.DeviceProtocol, WpdKeys.DeviceType),
                out var values);
            foreach (var (name, key) in new[] { ("manufacturer", WpdKeys.DeviceManufacturer), ("model", WpdKeys.DeviceModel),
                         ("firmware", WpdKeys.DeviceFirmwareVersion), ("protocol", WpdKeys.DeviceProtocol) })
                if (TextOf(values, key) is { } text) facts[name] = text;
            if (UIntOf(values, WpdKeys.DeviceType) is { } type) facts["type"] = type.ToString();
        }
        catch (COMException e) { facts["error"] = $"0x{e.HResult:X8} {e.Message}"; }
        return facts;
    }

    static WpdObject ObjectOf(string id, IPortableDeviceValues values)
    {
        var type = GuidOf(values, WpdKeys.ObjectContentType);
        bool folder = type == WpdGuids.ContentFolder || type == WpdGuids.ContentFunctionalObject;
        return new WpdObject(id,
            TextOf(values, WpdKeys.ObjectOriginalFileName) ?? TextOf(values, WpdKeys.ObjectName) ?? id,
            folder, folder ? 0 : LongOf(values, WpdKeys.ObjectSize) ?? 0, DateOf(values, WpdKeys.ObjectDateModified));
    }

    IPortableDeviceValues NewObject(string parentId, string name, Guid contentType, Guid format)
    {
        var values = WpdGuids.Create<IPortableDeviceValues>(WpdGuids.PortableDeviceValues);
        var parent = WpdKeys.ObjectParentId;
        var objectName = WpdKeys.ObjectName;
        var original = WpdKeys.ObjectOriginalFileName;
        var type = WpdKeys.ObjectContentType;
        var formatKey = WpdKeys.ObjectFormat;
        values.SetStringValue(ref parent, parentId);
        values.SetStringValue(ref objectName, name);
        values.SetStringValue(ref original, name);
        values.SetGuidValue(ref type, ref contentType);
        values.SetGuidValue(ref formatKey, ref format);
        return values;
    }

    static IPortableDeviceValues ClientInfo(uint access)
    {
        var info = WpdGuids.Create<IPortableDeviceValues>(WpdGuids.PortableDeviceValues);
        var version = typeof(WpdDevice).Assembly.GetName().Version ?? new Version(1, 0, 0);
        var name = WpdKeys.ClientName;
        var major = WpdKeys.ClientMajorVersion;
        var minor = WpdKeys.ClientMinorVersion;
        var revision = WpdKeys.ClientRevision;
        var quality = WpdKeys.ClientSecurityQualityOfService;
        var desired = WpdKeys.ClientDesiredAccess;
        info.SetStringValue(ref name, "Nexaflow");
        info.SetUnsignedIntegerValue(ref major, (uint)version.Major);
        info.SetUnsignedIntegerValue(ref minor, (uint)version.Minor);
        info.SetUnsignedIntegerValue(ref revision, (uint)Math.Max(0, version.Build));
        info.SetUnsignedIntegerValue(ref quality, SecurityImpersonation);
        info.SetUnsignedIntegerValue(ref desired, access);
        return info;
    }

    static IPortableDeviceKeyCollection Keys(params PropertyKey[] keys)
    {
        var collection = WpdGuids.Create<IPortableDeviceKeyCollection>(WpdGuids.PortableDeviceKeyCollection);
        for (int i = 0; i < keys.Length; i++) collection.Add(ref keys[i]);
        return collection;
    }

    // A value the device did not give is absent, which the typed getters report as an error: read as null.

    static string? TextOf(IPortableDeviceValues values, PropertyKey key)
    {
        try { values.GetStringValue(ref key, out var text); return string.IsNullOrEmpty(text) ? null : text; }
        catch (COMException) { return null; }
    }

    static Guid? GuidOf(IPortableDeviceValues values, PropertyKey key)
    {
        try { values.GetGuidValue(ref key, out var guid); return guid; }
        catch (COMException) { return null; }
    }

    static long? LongOf(IPortableDeviceValues values, PropertyKey key)
    {
        try { values.GetUnsignedLargeIntegerValue(ref key, out var value); return (long)value; }
        catch (COMException) { return null; }
    }

    static uint? UIntOf(IPortableDeviceValues values, PropertyKey key)
    {
        try { values.GetUnsignedIntegerValue(ref key, out var value); return value; }
        catch (COMException) { return null; }
    }

    static bool BoolOf(IPortableDeviceValues values, PropertyKey key)
    {
        try { values.GetBoolValue(ref key, out var value); return value; }
        catch (COMException) { return false; }
    }

    static DateTime? DateOf(IPortableDeviceValues values, PropertyKey key)
    {
        try
        {
            values.GetValue(ref key, out var value);
            try { return value.Type == PropVariant.Date ? DateTime.FromOADate(value.Double) : null; }
            finally { PropVariant.PropVariantClear(ref value); }
        }
        catch (COMException) { return null; }
    }

    /// <summary>The device's events: anything added, removed or changed on it is the device changing.</summary>
    [ComVisible(true)]
    sealed class Events(WpdDevice device) : IPortableDeviceEventCallback
    {
        public void OnEvent(IPortableDeviceValues eventParameters)
        {
            if (!device._disposed) device.Changed?.Invoke();
        }
    }

    /// <summary>A WPD resource read as a .NET stream.</summary>
    sealed class ComReadStream(ComStream stream) : Stream
    {
        readonly IntPtr _read = Marshal.AllocCoTaskMem(sizeof(int));

        public override int Read(byte[] buffer, int offset, int count)
        {
            var chunk = offset == 0 ? buffer : new byte[count];
            stream.Read(chunk, count, _read);
            int read = Marshal.ReadInt32(_read);
            if (offset != 0) Array.Copy(chunk, 0, buffer, offset, read);
            return read;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            Marshal.FreeCoTaskMem(_read);
            Marshal.ReleaseComObject(stream);
            base.Dispose(disposing);
        }
    }
}
