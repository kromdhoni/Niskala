using LibVLCSharp.Shared;

namespace Spike.LibVlcHost;

/// <summary>
/// Initializes the native libVLC runtime exactly once per process. Errors are
/// cached so repeated player constructions fail with the same clear message.
/// </summary>
internal static class VlcNative
{
    private static readonly object Gate = new();

    private static bool _initialized;
    private static string? _error;

    public static void EnsureInitialized()
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            if (_error is not null)
            {
                throw new InvalidOperationException(_error);
            }

            try
            {
                LibVLCSharp.Shared.Core.Initialize();
                _initialized = true;
            }
            catch (Exception exception)
            {
                _error = "libVLC native initialization failed (" + exception.GetType().Name + ").";
                throw new InvalidOperationException(_error, exception);
            }
        }
    }

    public static bool TryEnsureInitialized(out string? error)
    {
        try
        {
            EnsureInitialized();
            error = null;
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }
}
