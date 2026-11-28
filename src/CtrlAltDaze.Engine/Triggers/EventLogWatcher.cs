using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CtrlAltDaze.Runtime.Triggers;

namespace CtrlAltDaze.Engine.Triggers;

/// <summary>
/// <c>windows.event</c> subscriptions (D-160): <c>EvtSubscribe</c> to future events with a callback, so the event log service
/// pushes each event and nothing polls. No admin: a user may read the System and Application logs and most others (not Security).
/// The callback's context is a number looked up in a table, never a pointer, so a callback that races the close finds nothing.
/// </summary>
internal sealed unsafe partial class EventLogWatcher : IEventLogWatcher
{
    private const uint EvtSubscribeToFutureEvents = 1;
    private const uint EvtRenderEventXml = 1;
    private const int EvtSubscribeActionDeliver = 1;
    private const int ErrorInsufficientBuffer = 122;

    private static readonly ConcurrentDictionary<nint, Action<string>> Callbacks = new();
    private static long _next;

    public IDisposable Watch(string? log, string query, Action<string> onEvent)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(onEvent);
        var id = (nint)Interlocked.Increment(ref _next);
        Callbacks[id] = onEvent;
        var handle = EvtSubscribe(0, 0, log, query, 0, id, &OnEvent, EvtSubscribeToFutureEvents);
        if (handle == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            Callbacks.TryRemove(id, out _);
            throw new InvalidOperationException(Sentence(error, log));
        }
        return new Subscription(id, handle);
    }

    /// <summary>What Windows' refusal means, in words.</summary>
    internal static string Sentence(int error, string? log) => error switch
    {
        5 => $"Windows won't let this account read the {log ?? "named"} log without admin rights.",
        15000 or 15007 => $"There is no Windows log named {log ?? "as the query says"} on this PC.",
        15001 => "Windows doesn't accept this query; check it in Event Viewer (Filter Current Log, XML tab).",
        _ => $"Windows refused the subscription (error {error}).",
    };

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint OnEvent(int action, nint context, nint evt)
    {
        try
        {
            if (action == EvtSubscribeActionDeliver && Callbacks.TryGetValue(context, out var onEvent) && Render(evt) is { } xml)
                onEvent(xml);
        }
        catch
        {
            // Never unwind into the event log service.
        }
        return 0;
    }

    private static string? Render(nint evt)
    {
        uint used = 0, count = 0;
        if (EvtRender(0, evt, EvtRenderEventXml, 0, null, &used, &count) == 0 && Marshal.GetLastPInvokeError() != ErrorInsufficientBuffer)
            return null;
        if (used is 0 or > 1024 * 1024)
            return null;
        var buffer = new char[(used + 1) / 2];
        fixed (char* chars = buffer)
        {
            if (EvtRender(0, evt, EvtRenderEventXml, (uint)buffer.Length * 2, chars, &used, &count) == 0)
                return null;
        }
        return new string(buffer, 0, Math.Max(0, (int)(used / 2) - 1)); // used counts the closing zero
    }

    private sealed class Subscription(nint id, nint handle) : IDisposable
    {
        private nint _handle = handle;

        public void Dispose()
        {
            Callbacks.TryRemove(id, out _);
            var open = Interlocked.Exchange(ref _handle, 0);
            if (open != 0)
                _ = EvtClose(open); // a failed close leaves nothing to retry: the table entry is gone, so no callback acts
        }
    }

    [LibraryImport("wevtapi.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint EvtSubscribe(nint session, nint signalEvent, string? channelPath, string query, nint bookmark, nint context,
        delegate* unmanaged[Stdcall]<int, nint, nint, uint> callback, uint flags);

    [LibraryImport("wevtapi.dll", SetLastError = true)]
    private static partial int EvtRender(nint context, nint fragment, uint flags, uint bufferSize, char* buffer, uint* bufferUsed, uint* propertyCount);

    [LibraryImport("wevtapi.dll")]
    private static partial int EvtClose(nint handle);
}
