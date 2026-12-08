namespace Spike.MediaFoundation;

/// <summary>
/// Process-lifetime Media Foundation startup guard. <see cref="EnsureStarted"/>
/// initializes COM (MTA, tolerated if the thread is already STA) and calls
/// <c>MFStartup</c> exactly once; Media Foundation is intentionally never shut
/// down so the platform stays valid for the remaining process lifetime.
/// </summary>
public static class MediaFoundationInit
{
    private static readonly object Gate = new();
    private static bool _started;

    public static void EnsureStarted()
    {
        if (_started)
        {
            return;
        }

        lock (Gate)
        {
            if (_started)
            {
                return;
            }

            // MFStartup requires COM to be initialized first. S_FALSE and
            // RPC_E_CHANGED_MODE both mean the thread already has a valid COM
            // apartment, which is acceptable for the spike.
            MfNative.CoInitializeEx(IntPtr.Zero, MfConstants.CoInitMultithreaded);

            var hr = MfNative.MFStartup(MfConstants.MfVersion, MfConstants.MfStartupLite);
            if (Hresult.Failed(hr))
            {
                throw new InvalidOperationException(
                    $"MFStartup failed with HRESULT {Hresult.Format(hr)}.");
            }

            _started = true;
        }
    }
}
