using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers;

/// <summary>
/// Reads what is there before a step changes it (D-177): only when a later step uses <c>previous</c>, and fail-soft, since a step
/// that can do its job must not fail because the old state couldn't be read (the value is then missing, like any other).
/// </summary>
internal static class Before
{
    public static async Task<T?> ReadAsync<T>(StepContext context, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        if (!context.Wants(StepReports.Previous))
            return default;
        try
        {
            return await read().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // fail-soft, see above
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return default;
        }
    }

    public static T? Read<T>(StepContext context, Func<T> read)
    {
        if (!context.Wants(StepReports.Previous))
            return default;
        try
        {
            return read();
        }
#pragma warning disable CA1031 // fail-soft, see above
        catch (Exception)
#pragma warning restore CA1031
        {
            return default;
        }
    }
}
