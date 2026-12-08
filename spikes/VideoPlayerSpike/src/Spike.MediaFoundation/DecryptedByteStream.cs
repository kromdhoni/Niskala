using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using Spike.Core;

namespace Spike.MediaFoundation;

/// <summary>
/// COM adapter that serves a <see cref="DecryptedReadStream"/> to Media
/// Foundation through hand-built IMFByteStream + IMFAttributes COM objects, so
/// the demuxer reads decrypted bytes without any plaintext file touching the
/// disk.
/// </summary>
/// <remarks>
/// Vtable layout - canonical <c>mfobjects.h</c> order (Windows SDK
/// 10.0.14393). The object exposes IUnknown, IMFByteStream and IMFAttributes;
/// the first three slots of each vtable are IUnknown itself.
///
/// IMFByteStream (slots 3..17):
/// <c>GetCapabilities, GetLength, SetLength, GetCurrentPosition,
/// SetCurrentPosition, IsEndOfStream, Read, BeginRead, EndRead, Write,
/// BeginWrite, EndWrite, Seek, Flush, Close</c>.
/// Two ordering details are easy to get wrong: IsEndOfStream sits between
/// SetCurrentPosition and Read, and Seek comes after the async read/write
/// pairs, immediately before Flush and Close.
///
/// IMFAttributes (slots 3..32): GetItem, GetItemType, CompareItem, Compare,
/// GetUINT32, GetUINT64, GetDouble, GetGUID, GetStringLength, GetString,
/// GetAllocatedString, GetBlobSize, GetBlob, GetAllocatedBlob, GetUnknown,
/// SetItem, DeleteItem, DeleteAllItems, SetUINT32, SetUINT64, SetDouble,
/// SetGUID, SetString, SetBlob, SetUnknown, LockStore, UnlockStore, GetCount,
/// GetItemByIndex, CopyAllItems.
///
/// The IMFAttributes interface is mandatory: the source resolver QIs every
/// byte stream for it before anything else, and MF's own file byte streams all
/// provide one.
///
/// The object is built by hand (raw vtables of function pointers) rather than
/// through a CLR COM-Callable Wrapper: the CCW advertises IProvideClassInfo,
/// and Media Foundation's COM infrastructure calls GetClassInfo on it, which
/// fails on .NET with HRESULT 0x80131165 ("Type library is not registered")
/// before any IMFByteStream method is ever reached. A raw object answers
/// QueryInterface with E_NOINTERFACE for everything except the three intended
/// interfaces, sidestepping typelib machinery entirely.
///
/// Behavioral notes from interop testing on this spike:
/// - The resolver and byte-stream handlers drive the stream through ASYNC
///   reads (BeginRead/EndRead) even on the synchronous resolution path, so
///   BeginRead performs the read inline and signals the caller's
///   IMFAsyncCallback through MFCreateAsyncResult + Invoke.
/// - Close is deliberately non-destructive. The resolver and handlers call
///   Close between failed resolution attempts; a destructive Close made every
///   later handler see E_ACCESSDENIED and the whole resolution fail with
///   MF_E_UNSUPPORTED_BYTESTREAM_TYPE.
/// - Revoking access is exclusively the job of
///   <see cref="DecryptedReadStream.Lock"/>: the Locked event flips the
///   stream into a state where every data method returns E_ACCESSDENIED, and
///   the owning player stops.
///
/// Threading: MF calls the stream from its own work-queue threads while the
/// owning player can call <see cref="MfStreamPlayer.Stop"/> from the UI
/// thread, and <see cref="DecryptedReadStream"/> is not thread-safe - every
/// method therefore serializes on an internal gate. No key material,
/// container paths, or canary bytes ever appear in errors or logs; thunks
/// never let managed exceptions escape (they are translated to HRESULTs).
/// </remarks>
public sealed class DecryptedByteStream : IDisposable
{
    /// <summary>IID_IMFByteStream (mfobjects.h).</summary>
    private static readonly Guid IidImfByteStream =
        new("ad4c1b00-4bf7-422f-9175-756693d9130d");

    /// <summary>IID_IMFAttributes (mfobjects.h).</summary>
    private static readonly Guid IidImfAttributes =
        new("2cd2d921-c447-44a7-a13c-4adabfc247e3");

    private static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000000");

    // VARTYPE values used by MF attributes (wtypes.h).
    private const ushort VtEmpty = 0;
    private const ushort VtI8 = 20;
    private const ushort VtUi4 = 19;
    private const ushort VtUi8 = 21;
    private const ushort VtR8 = 5;
    private const ushort VtLpwstr = 31;
    private const ushort VtClsid = 72;
    private const ushort VtVectorUi1 = 0x1000 | 0x0011; // VT_VECTOR | VT_UI1
    private const ushort VtUnknown = 13;

    // IMFByteStream vtable: IUnknown occupies slots 0..2.
    private const int StreamSlotCount = 18;

    // IMFAttributes vtable: IUnknown occupies slots 0..2, then the 30
    // IMFAttributes methods in header order.
    private const int AttrSlotGetItem = 3;
    private const int AttrSlotGetItemType = 4;
    private const int AttrSlotCompareItem = 5;
    private const int AttrSlotCompare = 6;
    private const int AttrSlotGetUint32 = 7;
    private const int AttrSlotGetUint64 = 8;
    private const int AttrSlotGetDouble = 9;
    private const int AttrSlotGetGuid = 10;
    private const int AttrSlotGetStringLength = 11;
    private const int AttrSlotGetString = 12;
    private const int AttrSlotGetAllocatedString = 13;
    private const int AttrSlotGetBlobSize = 14;
    private const int AttrSlotGetBlob = 15;
    private const int AttrSlotGetAllocatedBlob = 16;
    private const int AttrSlotGetUnknown = 17;
    private const int AttrSlotSetItem = 18;
    private const int AttrSlotDeleteItem = 19;
    private const int AttrSlotDeleteAllItems = 20;
    private const int AttrSlotSetUint32 = 21;
    private const int AttrSlotSetUint64 = 22;
    private const int AttrSlotSetDouble = 23;
    private const int AttrSlotSetGuid = 24;
    private const int AttrSlotSetString = 25;
    private const int AttrSlotSetBlob = 26;
    private const int AttrSlotSetUnknown = 27;
    private const int AttrSlotLockStore = 28;
    private const int AttrSlotUnlockStore = 29;
    private const int AttrSlotGetCount = 30;
    private const int AttrSlotGetItemByIndex = 31;
    private const int AttrSlotCopyAllItems = 32;
    private const int AttrSlotCount = 33;

    // MFBYTESTREAM_* capability bits (mfobjects.h). The 0x800 bit
    // (MFBYTESTREAM_DOES_NOT_USE_NETWORK, Win8+) matches what MF's own file
    // byte stream reports (0x805).
    private const uint ByteStreamIsReadable = 0x00000001;
    private const uint ByteStreamIsSeekable = 0x00000004;
    private const uint ByteStreamDoesNotUseNetwork = 0x00000800;

    private readonly DecryptedReadStream _inner;
    private readonly object _gate = new();
    private readonly EventHandler _lockedHandler;
    private IntPtr _comObject;       // primary (IMFByteStream) interface block
    private IntPtr _attributesBlock; // IMFAttributes interface block
    private IntPtr _streamVtable;
    private IntPtr _attributesVtable;
    private GCHandle _holderHandle;
    private ComHolder? _holder;
    private bool _closed;
    private bool _disposed;

    public DecryptedByteStream(DecryptedReadStream inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _lockedHandler = (_, _) => CloseService();
        inner.Locked += _lockedHandler;
        BuildComObject();
    }

    /// <summary>
    /// IUnknown* of the hand-built COM object, ready to hand to the MF source
    /// resolver. The class holds the object's initial reference; the caller
    /// owns the returned reference and must release it.
    /// </summary>
    internal IntPtr Unknown
    {
        get
        {
            var obj = Volatile.Read(ref _comObject);
            if (obj == IntPtr.Zero)
            {
                throw new ObjectDisposedException(nameof(DecryptedByteStream));
            }

            AddRefInternal();
            return obj;
        }
    }

    /// <summary>False once Lock or Dispose revoked the stream.</summary>
    internal bool IsServing
    {
        get
        {
            lock (_gate)
            {
                return !_closed;
            }
        }
    }

    void IDisposable.Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _closed = true;
            _inner.Locked -= _lockedHandler;
        }

        // Drop the class's own reference; the native object is freed when the
        // last external COM reference (e.g. held by MF) is released.
        ReleaseInternal();
    }

    // ---- COM object construction and lifetime ----

    private void BuildComObject()
    {
        var streamThunks = new object[StreamSlotCount];
        _streamVtable = Marshal.AllocHGlobal(StreamSlotCount * IntPtr.Size);
        streamThunks[0] = new ComQueryInterface(QueryInterfaceThunk);
        streamThunks[1] = new ComAddRefRelease(AddRefThunk);
        streamThunks[2] = new ComAddRefRelease(ReleaseThunk);
        streamThunks[3] = new ComGetCapabilities(GetCapabilitiesThunk);
        streamThunks[4] = new ComGetLength(GetLengthThunk);
        streamThunks[5] = new ComSetLength(SetLengthThunk);
        streamThunks[6] = new ComGetCurrentPosition(GetCurrentPositionThunk);
        streamThunks[7] = new ComSetCurrentPosition(SetCurrentPositionThunk);
        streamThunks[8] = new ComIsEndOfStream(IsEndOfStreamThunk);
        streamThunks[9] = new ComRead(ReadThunk);
        streamThunks[10] = new ComBeginEndAsync(BeginReadThunk);
        streamThunks[11] = new ComEndAsync(EndReadThunk);
        streamThunks[12] = new ComWrite(WriteThunk);
        streamThunks[13] = new ComBeginEndAsync(BeginWriteThunk);
        streamThunks[14] = new ComEndAsync(EndWriteThunk);
        streamThunks[15] = new ComSeek(SeekThunk);
        streamThunks[16] = new ComNoArgs(FlushThunk);
        streamThunks[17] = new ComNoArgs(CloseThunk);
        WriteVtable(_streamVtable, streamThunks);

        var attributeThunks = new object[AttrSlotCount];
        _attributesVtable = Marshal.AllocHGlobal(AttrSlotCount * IntPtr.Size);
        attributeThunks[0] = new ComQueryInterface(QueryInterfaceThunk);
        attributeThunks[1] = new ComAddRefRelease(AddRefThunk);
        attributeThunks[2] = new ComAddRefRelease(ReleaseThunk);
        attributeThunks[AttrSlotGetItem] = new ComGetItem(GetItemThunk);
        attributeThunks[AttrSlotGetItemType] = new ComGetItemType(GetItemTypeThunk);
        attributeThunks[AttrSlotCompareItem] = new ComCompareItem(CompareItemThunk);
        attributeThunks[AttrSlotCompare] = new ComCompare(CompareThunk);
        attributeThunks[AttrSlotGetUint32] = new ComGetUint32(GetUint32Thunk);
        attributeThunks[AttrSlotGetUint64] = new ComGetUint64(GetUint64Thunk);
        attributeThunks[AttrSlotGetDouble] = new ComGetDouble(GetDoubleThunk);
        attributeThunks[AttrSlotGetGuid] = new ComGetGuid(GetGuidThunk);
        attributeThunks[AttrSlotGetStringLength] = new ComGetStringLength(GetStringLengthThunk);
        attributeThunks[AttrSlotGetString] = new ComGetString(GetStringThunk);
        attributeThunks[AttrSlotGetAllocatedString] = new ComGetAllocatedString(GetAllocatedStringThunk);
        attributeThunks[AttrSlotGetBlobSize] = new ComGetBlobSize(GetBlobSizeThunk);
        attributeThunks[AttrSlotGetBlob] = new ComGetBlob(GetBlobThunk);
        attributeThunks[AttrSlotGetAllocatedBlob] = new ComGetAllocatedBlob(GetAllocatedBlobThunk);
        attributeThunks[AttrSlotGetUnknown] = new ComGetUnknown(GetUnknownThunk);
        attributeThunks[AttrSlotSetItem] = new ComSetItem(SetItemThunk);
        attributeThunks[AttrSlotDeleteItem] = new ComDeleteKey(DeleteItemThunk);
        attributeThunks[AttrSlotDeleteAllItems] = new ComNoArgs(DeleteAllItemsInternalThunk);
        attributeThunks[AttrSlotSetUint32] = new ComSetUint32(SetUint32Thunk);
        attributeThunks[AttrSlotSetUint64] = new ComSetUint64(SetUint64Thunk);
        attributeThunks[AttrSlotSetDouble] = new ComSetDouble(SetDoubleThunk);
        attributeThunks[AttrSlotSetGuid] = new ComSetGuid(SetGuidThunk);
        attributeThunks[AttrSlotSetString] = new ComSetString(SetStringThunk);
        attributeThunks[AttrSlotSetBlob] = new ComSetBlob(SetBlobThunk);
        attributeThunks[AttrSlotSetUnknown] = new ComSetUnknown(SetUnknownThunk);
        attributeThunks[AttrSlotLockStore] = new ComNoArgs(NoOpThunk);
        attributeThunks[AttrSlotUnlockStore] = new ComNoArgs(NoOpThunk);
        attributeThunks[AttrSlotGetCount] = new ComGetCount(GetCountThunk);
        attributeThunks[AttrSlotGetItemByIndex] = new ComGetItemByIndex(GetItemByIndexThunk);
        attributeThunks[AttrSlotCopyAllItems] = new ComCopyAllItems(CopyAllItemsThunk);
        WriteVtable(_attributesVtable, attributeThunks);

        _holder = new ComHolder
        {
            Owner = this,
            StreamThunks = streamThunks,
            AttributeThunks = attributeThunks,
            RefCount = 1,
        };
        _holderHandle = GCHandle.Alloc(_holder);

        _comObject = AllocInterfaceBlock(_streamVtable);
        _attributesBlock = AllocInterfaceBlock(_attributesVtable);
        _holder.PrimaryBlock = _comObject;
        _holder.AttributesBlock = _attributesBlock;
    }

    private static void WriteVtable(IntPtr vtable, object[] thunks)
    {
        for (var slot = 0; slot < thunks.Length; slot++)
        {
            Marshal.WriteIntPtr(vtable, slot * IntPtr.Size,
                Marshal.GetFunctionPointerForDelegate(thunks[slot]));
        }
    }

    private IntPtr AllocInterfaceBlock(IntPtr vtable)
    {
        var block = Marshal.AllocHGlobal(2 * IntPtr.Size);
        Marshal.WriteIntPtr(block, 0, vtable);
        Marshal.WriteIntPtr(block, IntPtr.Size, GCHandle.ToIntPtr(_holderHandle));
        return block;
    }

    private static ComHolder HolderFrom(IntPtr self)
    {
        var state = Marshal.ReadIntPtr(self, IntPtr.Size);
        return (ComHolder)GCHandle.FromIntPtr(state).Target!;
    }

    private void AddRefInternal()
    {
        if (_holder is not null)
        {
            Interlocked.Increment(ref _holder.RefCount);
        }
    }

    private void ReleaseInternal()
    {
        var holder = _holder;
        if (holder is null)
        {
            return;
        }

        if (Interlocked.Decrement(ref holder.RefCount) != 0)
        {
            return;
        }

        // Last reference released: free the native object and unpin state.
        var primary = Interlocked.Exchange(ref _comObject, IntPtr.Zero);
        var attributes = Interlocked.Exchange(ref _attributesBlock, IntPtr.Zero);
        var streamVtable = Interlocked.Exchange(ref _streamVtable, IntPtr.Zero);
        var attributesVtable = Interlocked.Exchange(ref _attributesVtable, IntPtr.Zero);

        FreeIfAllocated(streamVtable);
        FreeIfAllocated(attributesVtable);
        FreeIfAllocated(primary);
        FreeIfAllocated(attributes);

        holder.Owner.ClearStoredUnknowns();
        _holder = null;
        if (_holderHandle.IsAllocated)
        {
            _holderHandle.Free();
        }
    }

    private static void FreeIfAllocated(IntPtr pointer)
    {
        if (pointer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    // ---- Byte stream thunks (run on MF's threads) ----

    private static int QueryInterfaceThunk(IntPtr self, ref Guid iid, out IntPtr ppv)
    {
        ppv = IntPtr.Zero;
        try
        {
            var holder = HolderFrom(self);
            if (iid == IidIUnknown || iid == IidImfByteStream)
            {
                ppv = holder.PrimaryBlock;
            }
            else if (iid == IidImfAttributes)
            {
                ppv = holder.AttributesBlock;
            }
            else
            {
                return Hresult.ENoInterface;
            }

            Interlocked.Increment(ref holder.RefCount);
            return Hresult.SOk;
        }
        catch
        {
            return Hresult.EFail;
        }
    }

    private static uint AddRefThunk(IntPtr self)
    {
        try
        {
            var holder = HolderFrom(self);
            return (uint)Interlocked.Increment(ref holder.RefCount);
        }
        catch
        {
            return 0;
        }
    }

    private static uint ReleaseThunk(IntPtr self)
    {
        try
        {
            var holder = HolderFrom(self);
            var remaining = Interlocked.Decrement(ref holder.RefCount);
            if (remaining == 0)
            {
                holder.Owner.ReleaseInternal();
            }

            return (uint)remaining;
        }
        catch
        {
            return 0;
        }
    }

    private static int GetCapabilitiesThunk(IntPtr self, out uint capabilities)
        => HolderFrom(self).Owner.HrGetCapabilities(out capabilities);

    private static int GetLengthThunk(IntPtr self, out ulong length)
        => HolderFrom(self).Owner.HrGetLength(out length);

    private static int SetLengthThunk(IntPtr self, ulong length) => Hresult.ENotImpl;

    private static int GetCurrentPositionThunk(IntPtr self, out ulong position)
        => HolderFrom(self).Owner.HrGetCurrentPosition(out position);

    private static int SetCurrentPositionThunk(IntPtr self, ulong position)
        => HolderFrom(self).Owner.HrSetCurrentPosition(position);

    private static int IsEndOfStreamThunk(IntPtr self, out int isEndOfStream)
        => HolderFrom(self).Owner.HrIsEndOfStream(out isEndOfStream);

    private static int ReadThunk(IntPtr self, IntPtr buffer, uint count, out uint bytesRead)
        => HolderFrom(self).Owner.HrRead(buffer, count, out bytesRead);

    private static int BeginReadThunk(IntPtr self, IntPtr buffer, uint count, IntPtr callback, IntPtr state)
    {
        Console.Error.WriteLine($"BeginRead: entry cb={count} state=0x{state:X8}");
        if (callback == IntPtr.Zero)
        {
            return Hresult.EPointer;
        }

        try
        {
            var owner = HolderFrom(self).Owner;
            Console.Error.WriteLine("BeginRead: holder ok");

            // Perform the read synchronously, then signal completion through
            // the caller's IMFAsyncCallback with an IMFAsyncResult. MF's own
            // byte streams use the same pattern; completing the read inline is
            // legal (the async machinery only requires the callback to run).
            var hr = owner.HrRead(buffer, count, out var bytesRead);
            Console.Error.WriteLine($"BeginRead: read hr=0x{hr:X8} got={bytesRead}");
            if (Hresult.Failed(hr))
            {
                return hr;
            }

            var hrResult = MfNative.MFCreateAsyncResult(
                state, callback, state, out var asyncResult);
            Console.Error.WriteLine($"BeginRead: MFCreateAsyncResult hr=0x{hrResult:X8} ptr=0x{asyncResult:X8}");
            if (Hresult.Failed(hrResult))
            {
                return hrResult;
            }

            try
            {
                // Remember the byte count for EndRead, keyed by the async
                // result pointer. EndRead consumes the entry and may run on
                // another thread from inside the Invoke callback.
                var pending = new PendingAsyncRead(bytesRead);
                var resultPointer = asyncResult;
                lock (owner._pendingReads)
                {
                    owner._pendingReads[resultPointer] = pending;
                }

                // IMFAsyncCallback::Invoke is vtable slot 4.
                var invoke = ComVtable.GetMethod<ComInvokeCallback>(callback, 4);
                Console.Error.WriteLine("BeginRead: invoking callback");
                invoke(callback, asyncResult);
                Console.Error.WriteLine("BeginRead: invoke returned");
                return Hresult.SOk;
            }
            finally
            {
                ComVtable.Release(ref asyncResult);
            }
        }
        catch
        {
            return Hresult.EFail;
        }
    }

    private static int EndReadThunk(IntPtr self, IntPtr result, out uint bytesRead)
    {
        bytesRead = 0;
        try
        {
            if (result == IntPtr.Zero)
            {
                return Hresult.EPointer;
            }

            var owner = HolderFrom(self).Owner;

            // IMFAsyncResult::GetStatus is vtable slot 4.
            var getStatus = ComVtable.GetMethod<ComGetStatus>(result, 4);
            var hr = getStatus(result, out var status);
            if (Hresult.Failed(hr) || Hresult.Failed(status))
            {
                return Hresult.Failed(hr) ? hr : status;
            }

            if (!owner.TryRemovePendingRead(result, out var pending))
            {
                return Hresult.EFail;
            }

            bytesRead = pending.BytesRead;
            return Hresult.SOk;
        }
        catch
        {
            return Hresult.EFail;
        }
    }

    private static int WriteThunk(IntPtr self, IntPtr buffer, uint count, out uint bytesWritten)
    {
        bytesWritten = 0;
        return Hresult.ENotImpl;
    }

    private static int BeginWriteThunk(IntPtr self, IntPtr buffer, uint count, IntPtr callback, IntPtr state)
        => Hresult.ENotImpl;

    private static int EndWriteThunk(IntPtr self, IntPtr result, out uint bytesWritten)
    {
        bytesWritten = 0;
        return Hresult.ENotImpl;
    }

    private static int SeekThunk(IntPtr self, uint origin, long offset, uint flags, out ulong position)
        => HolderFrom(self).Owner.HrSeek(origin, offset, out position);

    private static int FlushThunk(IntPtr self) => Hresult.SOk;

    private static int CloseThunk(IntPtr self)
    {
        // Deliberately non-destructive: MF's source resolver and byte-stream
        // handlers call Close between failed resolution attempts (observed -
        // a destructive Close made every later handler see E_ACCESSDENIED and
        // resolution fail with MF_E_UNSUPPORTED_BYTESTREAM_TYPE; MF's own
        // file byte stream survives the same sequence). Revoking access is
        // exclusively the job of DecryptedReadStream.Lock, which flips the
        // stream into the E_ACCESSDENIED state via the Locked event.
        return Hresult.SOk;
    }

    private static int NoOpThunk(IntPtr self) => Hresult.SOk;

    private static int DeleteAllItemsInternalThunk(IntPtr self)
    {
        try
        {
            var owner = HolderFrom(self).Owner;
            lock (owner._gate)
            {
                foreach (var item in owner._attributes.Values)
                {
                    if (item.ValueType == VtUnknown && item.Unknown != IntPtr.Zero)
                    {
                        Marshal.Release(item.Unknown);
                    }
                }

                owner._attributes.Clear();
                owner._attributeKeys.Clear();
            }

            return Hresult.SOk;
        }
        catch
        {
            return Hresult.EFail;
        }
    }

    // ---- IMFAttributes thunks ----

    private static int GetItemThunk(IntPtr self, ref Guid key, IntPtr value)
        => HolderFrom(self).Owner.HrGetItem(ref key, value);

    private static int GetItemTypeThunk(IntPtr self, ref Guid key, out ushort itemType)
        => HolderFrom(self).Owner.HrGetItemType(ref key, out itemType);

    private static int CompareItemThunk(IntPtr self, ref Guid key, IntPtr value, out int result)
    {
        result = 0;
        return Hresult.ENotImpl;
    }

    private static int CompareThunk(IntPtr self, ref Guid key, IntPtr value, uint matchType, out int result)
    {
        result = 0;
        return Hresult.ENotImpl;
    }

    private static int GetUint32Thunk(IntPtr self, ref Guid key, out uint value)
        => HolderFrom(self).Owner.HrGetUint32(ref key, out value);

    private static int GetUint64Thunk(IntPtr self, ref Guid key, out ulong value)
        => HolderFrom(self).Owner.HrGetUint64(ref key, out value);

    private static int GetDoubleThunk(IntPtr self, ref Guid key, out double value)
        => HolderFrom(self).Owner.HrGetDouble(ref key, out value);

    private static int GetGuidThunk(IntPtr self, ref Guid key, out Guid value)
        => HolderFrom(self).Owner.HrGetGuid(ref key, out value);

    private static int GetStringLengthThunk(IntPtr self, ref Guid key, out uint length)
        => HolderFrom(self).Owner.HrGetStringLength(ref key, out length);

    private static int GetStringThunk(IntPtr self, ref Guid key, IntPtr buffer, uint bufferSize, IntPtr lengthOut)
        => HolderFrom(self).Owner.HrGetString(ref key, buffer, bufferSize, lengthOut);

    private static int GetAllocatedStringThunk(IntPtr self, ref Guid key, out IntPtr buffer, out uint length)
        => HolderFrom(self).Owner.HrGetAllocatedString(ref key, out buffer, out length);

    private static int GetBlobSizeThunk(IntPtr self, ref Guid key, out uint blobSize)
        => HolderFrom(self).Owner.HrGetBlobSize(ref key, out blobSize);

    private static int GetBlobThunk(IntPtr self, ref Guid key, IntPtr buffer, uint bufferSize, IntPtr blobSizeOut)
        => HolderFrom(self).Owner.HrGetBlob(ref key, buffer, bufferSize, blobSizeOut);

    private static int GetAllocatedBlobThunk(IntPtr self, ref Guid key, out IntPtr buffer, out uint blobSize)
        => HolderFrom(self).Owner.HrGetAllocatedBlob(ref key, out buffer, out blobSize);

    private static int GetUnknownThunk(IntPtr self, ref Guid key, ref Guid iid, out IntPtr unknown)
        => HolderFrom(self).Owner.HrGetUnknown(ref key, ref iid, out unknown);

    private static int SetItemThunk(IntPtr self, ref Guid key, IntPtr value)
        => HolderFrom(self).Owner.HrSetItem(ref key, value);

    private static int DeleteItemThunk(IntPtr self, ref Guid key)
        => HolderFrom(self).Owner.HrDeleteItem(ref key);

    private static int SetUint32Thunk(IntPtr self, ref Guid key, uint value)
        => HolderFrom(self).Owner.HrSetUint32(ref key, value);

    private static int SetUint64Thunk(IntPtr self, ref Guid key, ulong value)
        => HolderFrom(self).Owner.HrSetUint64(ref key, value);

    private static int SetDoubleThunk(IntPtr self, ref Guid key, double value)
        => HolderFrom(self).Owner.HrSetDouble(ref key, value);

    private static int SetGuidThunk(IntPtr self, ref Guid key, ref Guid value)
        => HolderFrom(self).Owner.HrSetGuid(ref key, value);

    private static int SetStringThunk(IntPtr self, ref Guid key, IntPtr value)
        => HolderFrom(self).Owner.HrSetString(ref key, value);

    private static int SetBlobThunk(IntPtr self, ref Guid key, IntPtr buffer, uint bufferSize)
        => HolderFrom(self).Owner.HrSetBlob(ref key, buffer, bufferSize);

    private static int SetUnknownThunk(IntPtr self, ref Guid key, IntPtr unknown)
        => HolderFrom(self).Owner.HrSetUnknown(ref key, unknown);

    private static int GetCountThunk(IntPtr self, out uint count)
        => HolderFrom(self).Owner.HrGetCount(out count);

    private static int GetItemByIndexThunk(IntPtr self, uint index, out Guid key, IntPtr value)
        => HolderFrom(self).Owner.HrGetItemByIndex(index, out key, value);

    private static int CopyAllItemsThunk(IntPtr self, IntPtr destination)
        => HolderFrom(self).Owner.HrCopyAllItems(destination);

    // ---- Pending async reads ----

    private sealed class PendingAsyncRead
    {
        public PendingAsyncRead(uint bytesRead)
        {
            BytesRead = bytesRead;
        }

        public uint BytesRead { get; }
    }

    private readonly Dictionary<IntPtr, PendingAsyncRead> _pendingReads = new();

    private bool TryRemovePendingRead(IntPtr key, out PendingAsyncRead pending)
    {
        lock (_pendingReads)
        {
            return _pendingReads.Remove(key, out pending!);
        }
    }

    // ---- HRESULT-returning byte stream core (shared with unit tests) ----

    internal int HrGetCapabilities(out uint pdwCapabilities)
    {
        pdwCapabilities = 0;
        lock (_gate)
        {
            if (_closed)
            {
                return Hresult.EAccessDenied;
            }

            try
            {
                if (!_inner.CanRead || !_inner.CanSeek)
                {
                    return Hresult.EAccessDenied;
                }

                pdwCapabilities = ByteStreamIsReadable | ByteStreamIsSeekable | ByteStreamDoesNotUseNetwork;
                return Hresult.SOk;
            }
            catch
            {
                return Hresult.EFail;
            }
        }
    }

    internal int HrGetLength(out ulong pqwLength)
    {
        pqwLength = 0;
        lock (_gate)
        {
            if (_closed)
            {
                return Hresult.EAccessDenied;
            }

            try
            {
                pqwLength = (ulong)_inner.Length;
                return Hresult.SOk;
            }
            catch
            {
                return Hresult.EFail;
            }
        }
    }

    internal int HrGetCurrentPosition(out ulong pqwPosition)
    {
        pqwPosition = 0;
        lock (_gate)
        {
            if (_closed)
            {
                return Hresult.EAccessDenied;
            }

            try
            {
                pqwPosition = (ulong)_inner.Position;
                return Hresult.SOk;
            }
            catch
            {
                return Hresult.EFail;
            }
        }
    }

    internal int HrSetCurrentPosition(ulong qwPosition)
    {
        return HrSeek(MfConstants.StreamSeekBegin, unchecked((long)qwPosition), out _);
    }

    internal int HrIsEndOfStream(out int pfEndOfStream)
    {
        pfEndOfStream = 0;
        lock (_gate)
        {
            if (_closed)
            {
                return Hresult.EAccessDenied;
            }

            try
            {
                pfEndOfStream = _inner.Position >= _inner.Length ? 1 : 0;
                return Hresult.SOk;
            }
            catch
            {
                return Hresult.EFail;
            }
        }
    }

    internal int HrRead(IntPtr pb, uint cb, out uint pcbRead)
    {
        pcbRead = 0;
        if (pb == IntPtr.Zero)
        {
            return cb == 0 ? Hresult.SOk : Hresult.EPointer;
        }

        if (cb == 0)
        {
            return Hresult.SOk;
        }

        var scratch = ArrayPool<byte>.Shared.Rent(unchecked((int)cb));
        try
        {
            lock (_gate)
            {
                if (_closed)
                {
                    return Hresult.EAccessDenied;
                }

                int read;
                try
                {
                    read = _inner.Read(scratch, 0, unchecked((int)cb));
                }
                catch
                {
                    // ObjectDisposedException after Lock, IOException on
                    // corruption, and so on: the demuxer just needs a failure.
                    return Hresult.EAccessDenied;
                }

                if (read > 0)
                {
                    Marshal.Copy(scratch, 0, pb, read);
                }

                pcbRead = (uint)read;
                return Hresult.SOk;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    internal int HrSeek(uint seekOrigin, long llSeekOffset, out ulong pqwCurrentPosition)
    {
        pqwCurrentPosition = 0;
        if (seekOrigin != MfConstants.StreamSeekBegin && seekOrigin != MfConstants.StreamSeekCurrent)
        {
            return Hresult.EFail;
        }

        lock (_gate)
        {
            if (_closed)
            {
                return Hresult.EAccessDenied;
            }

            try
            {
                var origin = seekOrigin == MfConstants.StreamSeekBegin ? SeekOrigin.Begin : SeekOrigin.Current;
                pqwCurrentPosition = (ulong)_inner.Seek(llSeekOffset, origin);
                return Hresult.SOk;
            }
            catch
            {
                // Out-of-range seeks are a normal probe during type sniffing.
                return Hresult.EFail;
            }
        }
    }

    internal int HrClose()
    {
        // Non-destructive by design (see CloseThunk): resolution attempts may
        // Close the stream before the matching handler is found.
        return Hresult.SOk;
    }

    private void CloseService()
    {
        lock (_gate)
        {
            _closed = true;
        }
    }

    // ---- Attribute store ----

    /// <summary>MF_BYTESTREAM_ORIGIN_NAME (mfobjects.h).</summary>
    private static readonly Guid ByteStreamOriginName =
        new(0xfc358288, 0x3cb6, 0x460c, 0xa4, 0x24, 0xb6, 0x68, 0x12, 0x60, 0x37, 0x5a);

    private readonly Dictionary<Guid, AttributeItem> _attributes = new();
    private readonly List<Guid> _attributeKeys = new();

    private static int NotFound => unchecked((int)0xC00D36E6);    // MF_E_ATTRIBUTENOTFOUND
    private static int InvalidType => unchecked((int)0xC00D36BD); // MF_E_INVALIDTYPE
    private static int BufferTooSmall => unchecked((int)0xC00D36B1); // MF_E_BUFFERTOOSMALL

    /// <summary>
    /// Sets MF_BYTESTREAM_ORIGIN_NAME. The source resolver shortlists
    /// byte-stream handlers from this name (it does not sniff content when the
    /// attribute store is anonymous), so the player provides its playback URL
    /// (including a media extension) before resolving.
    /// </summary>
    internal void SetOriginName(string originName)
    {
        lock (_gate)
        {
            StoreItem(ByteStreamOriginName, new AttributeItem
            {
                ValueType = VtLpwstr,
                Str = originName,
            });
        }
    }

    private AttributeItem? FindItem(ref Guid key)
    {
        return _attributes.TryGetValue(key, out var item) ? item : null;
    }

    private void StoreItem(Guid key, AttributeItem item)
    {
        if (!_attributes.ContainsKey(key))
        {
            _attributeKeys.Add(key);
        }

        _attributes[key] = item;
    }

    private void ClearStoredUnknowns()
    {
        foreach (var item in _attributes.Values)
        {
            if (item.ValueType == VtUnknown && item.Unknown != IntPtr.Zero)
            {
                Marshal.Release(item.Unknown);
                item.Unknown = IntPtr.Zero;
            }
        }

        _attributes.Clear();
        _attributeKeys.Clear();
    }

    private int HrGetItem(ref Guid key, IntPtr value)
    {
        if (value == IntPtr.Zero)
        {
            // Existence check.
            lock (_gate)
            {
                return FindItem(ref key) is null ? NotFound : Hresult.SOk;
            }
        }

        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            WritePropVariant(value, item);
            return Hresult.SOk;
        }
    }

    private int HrGetItemType(ref Guid key, out ushort itemType)
    {
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                itemType = VtEmpty;
                return NotFound;
            }

            itemType = item.ValueType;
            return Hresult.SOk;
        }
    }

    private int HrGetUint32(ref Guid key, out uint value)
    {
        value = 0;
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtUi4)
            {
                return InvalidType;
            }

            value = item.Ui4;
            return Hresult.SOk;
        }
    }

    private int HrGetUint64(ref Guid key, out ulong value)
    {
        value = 0;
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtUi8 && item.ValueType != VtI8)
            {
                return InvalidType;
            }

            value = item.Ui8;
            return Hresult.SOk;
        }
    }

    private int HrGetDouble(ref Guid key, out double value)
    {
        value = 0;
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtR8)
            {
                return InvalidType;
            }

            value = item.R8;
            return Hresult.SOk;
        }
    }

    private int HrGetGuid(ref Guid key, out Guid value)
    {
        value = Guid.Empty;
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtClsid)
            {
                return InvalidType;
            }

            value = item.Clsid;
            return Hresult.SOk;
        }
    }

    private int HrGetStringLength(ref Guid key, out uint length)
    {
        length = 0;
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtLpwstr)
            {
                return InvalidType;
            }

            length = (uint)(item.Str.Length + 1); // including the terminator
            return Hresult.SOk;
        }
    }

    private int HrGetString(ref Guid key, IntPtr buffer, uint bufferSize, IntPtr lengthOut)
    {
        if (buffer == IntPtr.Zero)
        {
            return Hresult.EPointer;
        }

        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtLpwstr)
            {
                return InvalidType;
            }

            var required = item.Str.Length + 1;
            if (bufferSize < (uint)required)
            {
                return BufferTooSmall;
            }

            WriteString(buffer, item.Str);
            if (lengthOut != IntPtr.Zero)
            {
                Marshal.WriteInt32(lengthOut, 0, required);
            }

            return Hresult.SOk;
        }
    }

    private int HrGetAllocatedString(ref Guid key, out IntPtr buffer, out uint length)
    {
        buffer = IntPtr.Zero;
        length = 0;
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtLpwstr)
            {
                return InvalidType;
            }

            buffer = Marshal.StringToCoTaskMemUni(item.Str);
            length = (uint)(item.Str.Length + 1);
            return Hresult.SOk;
        }
    }

    private int HrGetBlobSize(ref Guid key, out uint blobSize)
    {
        blobSize = 0;
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtVectorUi1)
            {
                return InvalidType;
            }

            blobSize = (uint)item.Blob.Length;
            return Hresult.SOk;
        }
    }

    private int HrGetBlob(ref Guid key, IntPtr buffer, uint bufferSize, IntPtr blobSizeOut)
    {
        if (buffer == IntPtr.Zero)
        {
            return Hresult.EPointer;
        }

        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtVectorUi1)
            {
                return InvalidType;
            }

            if (bufferSize < (uint)item.Blob.Length)
            {
                return BufferTooSmall;
            }

            Marshal.Copy(item.Blob, 0, buffer, item.Blob.Length);
            if (blobSizeOut != IntPtr.Zero)
            {
                Marshal.WriteInt32(blobSizeOut, 0, item.Blob.Length);
            }

            return Hresult.SOk;
        }
    }

    private int HrGetAllocatedBlob(ref Guid key, out IntPtr buffer, out uint blobSize)
    {
        buffer = IntPtr.Zero;
        blobSize = 0;
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                return NotFound;
            }

            if (item.ValueType != VtVectorUi1)
            {
                return InvalidType;
            }

            buffer = Marshal.AllocCoTaskMem(Math.Max(1, item.Blob.Length));
            Marshal.Copy(item.Blob, 0, buffer, item.Blob.Length);
            blobSize = (uint)item.Blob.Length;
            return Hresult.SOk;
        }
    }

    private int HrGetUnknown(ref Guid key, ref Guid iid, out IntPtr unknown)
    {
        IntPtr stored;
        lock (_gate)
        {
            var item = FindItem(ref key);
            if (item is null)
            {
                unknown = IntPtr.Zero;
                return NotFound;
            }

            if (item.ValueType != VtUnknown || item.Unknown == IntPtr.Zero)
            {
                unknown = IntPtr.Zero;
                return InvalidType;
            }

            stored = item.Unknown;
        }

        // QueryInterface the stored object for the requested interface.
        var vtable = Marshal.ReadIntPtr(stored);
        var queryInterface = Marshal.GetDelegateForFunctionPointer<ComQueryInterface>(
            Marshal.ReadIntPtr(vtable, 0));
        var iidCopy = iid;
        return queryInterface(stored, ref iidCopy, out unknown);
    }

    private int HrSetItem(ref Guid key, IntPtr value)
    {
        if (value == IntPtr.Zero)
        {
            return Hresult.EPointer;
        }

        lock (_gate)
        {
            var valueType = (ushort)Marshal.ReadInt16(value, 0);
            if (valueType == VtEmpty)
            {
                return HrDeleteItemLocked(ref key);
            }

            AttributeItem item;
            switch (valueType)
            {
                case VtUi4:
                    item = new AttributeItem
                    {
                        ValueType = VtUi4,
                        Ui4 = unchecked((uint)Marshal.ReadInt32(value, 8)),
                    };
                    break;
                case VtI8:
                case VtUi8:
                    item = new AttributeItem
                    {
                        ValueType = VtUi8,
                        Ui8 = unchecked((ulong)Marshal.ReadInt64(value, 8)),
                    };
                    break;
                case VtR8:
                    item = new AttributeItem
                    {
                        ValueType = VtR8,
                        R8 = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(value, 8)),
                    };
                    break;
                case VtLpwstr:
                    var str = Marshal.PtrToStringUni(Marshal.ReadIntPtr(value, 8)) ?? string.Empty;
                    item = new AttributeItem { ValueType = VtLpwstr, Str = str };
                    break;
                case VtClsid:
                    var clsidPointer = Marshal.ReadIntPtr(value, 8);
                    if (clsidPointer == IntPtr.Zero)
                    {
                        return Hresult.EPointer;
                    }

                    var clsidBytes = new byte[16];
                    Marshal.Copy(clsidPointer, clsidBytes, 0, 16);
                    item = new AttributeItem { ValueType = VtClsid, Clsid = new Guid(clsidBytes) };
                    break;
                case VtVectorUi1:
                    var blobStruct = Marshal.ReadIntPtr(value, 8);
                    if (blobStruct == IntPtr.Zero)
                    {
                        return Hresult.EPointer;
                    }

                    var blobLength = Marshal.ReadInt32(blobStruct, 0);
                    var data = Marshal.ReadIntPtr(blobStruct, IntPtr.Size);
                    var blob = new byte[Math.Max(0, blobLength)];
                    if (blobLength > 0 && data != IntPtr.Zero)
                    {
                        Marshal.Copy(data, blob, 0, blobLength);
                    }

                    item = new AttributeItem { ValueType = VtVectorUi1, Blob = blob };
                    break;
                case VtUnknown:
                    var unknown = Marshal.ReadIntPtr(value, 8);
                    if (unknown != IntPtr.Zero)
                    {
                        Marshal.AddRef(unknown);
                    }

                    item = new AttributeItem { ValueType = VtUnknown, Unknown = unknown };
                    break;
                default:
                    return InvalidType;
            }

            StoreItem(key, item);
            return Hresult.SOk;
        }
    }

    private int HrDeleteItem(ref Guid key)
    {
        lock (_gate)
        {
            return HrDeleteItemLocked(ref key);
        }
    }

    private int HrDeleteItemLocked(ref Guid key)
    {
        if (!_attributes.TryGetValue(key, out var item))
        {
            return NotFound;
        }

        if (item.ValueType == VtUnknown && item.Unknown != IntPtr.Zero)
        {
            Marshal.Release(item.Unknown);
        }

        _attributes.Remove(key);
        _attributeKeys.Remove(key);
        return Hresult.SOk;
    }

    private int HrSetUint32(ref Guid key, uint value)
    {
        lock (_gate)
        {
            StoreItem(key, new AttributeItem { ValueType = VtUi4, Ui4 = value });
            return Hresult.SOk;
        }
    }

    private int HrSetUint64(ref Guid key, ulong value)
    {
        lock (_gate)
        {
            StoreItem(key, new AttributeItem { ValueType = VtUi8, Ui8 = value });
            return Hresult.SOk;
        }
    }

    private int HrSetDouble(ref Guid key, double value)
    {
        lock (_gate)
        {
            StoreItem(key, new AttributeItem { ValueType = VtR8, R8 = value });
            return Hresult.SOk;
        }
    }

    private int HrSetGuid(ref Guid key, Guid value)
    {
        lock (_gate)
        {
            StoreItem(key, new AttributeItem { ValueType = VtClsid, Clsid = value });
            return Hresult.SOk;
        }
    }

    private int HrSetString(ref Guid key, IntPtr value)
    {
        if (value == IntPtr.Zero)
        {
            return Hresult.EPointer;
        }

        lock (_gate)
        {
            StoreItem(key, new AttributeItem
            {
                ValueType = VtLpwstr,
                Str = Marshal.PtrToStringUni(value) ?? string.Empty,
            });
            return Hresult.SOk;
        }
    }

    private int HrSetBlob(ref Guid key, IntPtr buffer, uint bufferSize)
    {
        if (buffer == IntPtr.Zero)
        {
            return Hresult.EPointer;
        }

        var blob = new byte[bufferSize];
        if (bufferSize > 0)
        {
            Marshal.Copy(buffer, blob, 0, (int)bufferSize);
        }

        lock (_gate)
        {
            StoreItem(key, new AttributeItem { ValueType = VtVectorUi1, Blob = blob });
            return Hresult.SOk;
        }
    }

    private int HrSetUnknown(ref Guid key, IntPtr unknown)
    {
        lock (_gate)
        {
            if (unknown != IntPtr.Zero)
            {
                Marshal.AddRef(unknown);
            }

            if (_attributes.TryGetValue(key, out var existing)
                && existing.ValueType == VtUnknown
                && existing.Unknown != IntPtr.Zero)
            {
                Marshal.Release(existing.Unknown);
            }

            StoreItem(key, new AttributeItem { ValueType = VtUnknown, Unknown = unknown });
            return Hresult.SOk;
        }
    }

    private int HrGetCount(out uint count)
    {
        lock (_gate)
        {
            count = (uint)_attributeKeys.Count;
            return Hresult.SOk;
        }
    }

    private int HrGetItemByIndex(uint index, out Guid key, IntPtr value)
    {
        key = Guid.Empty;
        lock (_gate)
        {
            if (index >= (uint)_attributeKeys.Count)
            {
                return Hresult.EInvalidArg;
            }

            key = _attributeKeys[(int)index];
            if (value != IntPtr.Zero)
            {
                WritePropVariant(value, _attributes[key]);
            }

            return Hresult.SOk;
        }
    }

    private int HrCopyAllItems(IntPtr destination)
    {
        if (destination == IntPtr.Zero)
        {
            return Hresult.EPointer;
        }

        var setItem = ComVtable.GetMethod<ComSetItemForeign>(destination, AttrSlotSetItem);
        (Guid key, AttributeItem item)[] snapshot;
        lock (_gate)
        {
            snapshot = _attributeKeys
                .Select(k => (k, _attributes[k]))
                .ToArray();
        }

        foreach (var (key, item) in snapshot)
        {
            var scratch = Marshal.AllocHGlobal(24); // PROPVARIANT
            try
            {
                WritePropVariant(scratch, item);
                var k = key;
                setItem(destination, ref k, scratch);
            }
            finally
            {
                FreePropVariantAllocations(scratch, item);
                Marshal.FreeHGlobal(scratch);
            }
        }

        return Hresult.SOk;
    }

    private static void WritePropVariant(IntPtr value, AttributeItem item)
    {
        Marshal.WriteInt16(value, 0, (short)item.ValueType);
        Marshal.WriteInt16(value, 2, 0);
        Marshal.WriteInt16(value, 4, 0);
        Marshal.WriteInt16(value, 6, 0);
        Marshal.WriteInt64(value, 8, 0);
        Marshal.WriteInt64(value, 16, 0);

        switch (item.ValueType)
        {
            case VtUi4:
                Marshal.WriteInt32(value, 8, unchecked((int)item.Ui4));
                break;
            case VtI8:
            case VtUi8:
                Marshal.WriteInt64(value, 8, unchecked((long)item.Ui8));
                break;
            case VtR8:
                Marshal.WriteInt64(value, 8, BitConverter.DoubleToInt64Bits(item.R8));
                break;
            case VtLpwstr:
                Marshal.WriteIntPtr(value, 8, Marshal.StringToCoTaskMemUni(item.Str));
                break;
            case VtClsid:
                var clsid = Marshal.AllocCoTaskMem(16);
                Marshal.Copy(item.Clsid.ToByteArray(), 0, clsid, 16);
                Marshal.WriteIntPtr(value, 8, clsid);
                break;
            case VtVectorUi1:
                var blobStruct = Marshal.AllocCoTaskMem(2 * IntPtr.Size);
                var data = Marshal.AllocCoTaskMem(Math.Max(1, item.Blob.Length));
                if (item.Blob.Length > 0)
                {
                    Marshal.Copy(item.Blob, 0, data, item.Blob.Length);
                }

                Marshal.WriteInt32(blobStruct, 0, item.Blob.Length);
                Marshal.WriteIntPtr(blobStruct, IntPtr.Size, data);
                Marshal.WriteIntPtr(value, 8, blobStruct);
                break;
            case VtUnknown:
                if (item.Unknown != IntPtr.Zero)
                {
                    Marshal.AddRef(item.Unknown);
                }

                Marshal.WriteIntPtr(value, 8, item.Unknown);
                break;
        }
    }

    private static void FreePropVariantAllocations(IntPtr value, AttributeItem item)
    {
        switch (item.ValueType)
        {
            case VtLpwstr:
                Marshal.FreeCoTaskMem(Marshal.ReadIntPtr(value, 8));
                break;
            case VtClsid:
                Marshal.FreeCoTaskMem(Marshal.ReadIntPtr(value, 8));
                break;
            case VtVectorUi1:
                var blobStruct = Marshal.ReadIntPtr(value, 8);
                if (blobStruct != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(Marshal.ReadIntPtr(blobStruct, IntPtr.Size));
                    Marshal.FreeCoTaskMem(blobStruct);
                }

                break;
            case VtUnknown:
                if (item.Unknown != IntPtr.Zero)
                {
                    Marshal.Release(item.Unknown);
                }

                break;
        }
    }

    private static void WriteString(IntPtr destination, string text)
    {
        foreach (var ch in text)
        {
            Marshal.WriteInt16(destination, 0, ch);
            destination += 2;
        }

        Marshal.WriteInt16(destination, 0, 0);
    }

    private sealed class AttributeItem
    {
        public ushort ValueType;
        public uint Ui4;
        public ulong Ui8;
        public double R8;
        public Guid Clsid = Guid.Empty;
        public string Str = string.Empty;
        public byte[] Blob = Array.Empty<byte>();
        public IntPtr Unknown;
    }

    private sealed class ComHolder
    {
        public DecryptedByteStream Owner = null!;
        public object[] StreamThunks = null!;
        public object[] AttributeThunks = null!;
        public IntPtr PrimaryBlock;
        public IntPtr AttributesBlock;
        public int RefCount;
    }

    // ---- Thunk delegate shapes (StdCall, this-pointer first) ----

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComQueryInterface(IntPtr self, ref Guid iid, out IntPtr ppv);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ComAddRefRelease(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetCapabilities(IntPtr self, out uint capabilities);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetLength(IntPtr self, out ulong length);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetLength(IntPtr self, ulong length);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetCurrentPosition(IntPtr self, out ulong position);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetCurrentPosition(IntPtr self, ulong position);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComIsEndOfStream(IntPtr self, out int isEndOfStream);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComRead(IntPtr self, IntPtr buffer, uint count, out uint bytesRead);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComBeginEndAsync(IntPtr self, IntPtr buffer, uint count, IntPtr callback, IntPtr state);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComEndAsync(IntPtr self, IntPtr result, out uint count);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComWrite(IntPtr self, IntPtr buffer, uint count, out uint bytesWritten);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSeek(IntPtr self, uint origin, long offset, uint flags, out ulong position);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComNoArgs(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetItem(IntPtr self, ref Guid key, IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetItemType(IntPtr self, ref Guid key, out ushort itemType);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComCompareItem(IntPtr self, ref Guid key, IntPtr value, out int result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComCompare(IntPtr self, ref Guid key, IntPtr value, uint matchType, out int result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetUint32(IntPtr self, ref Guid key, out uint value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetUint64(IntPtr self, ref Guid key, out ulong value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetDouble(IntPtr self, ref Guid key, out double value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetGuid(IntPtr self, ref Guid key, out Guid value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetStringLength(IntPtr self, ref Guid key, out uint length);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetString(IntPtr self, ref Guid key, IntPtr buffer, uint bufferSize, IntPtr lengthOut);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetAllocatedString(IntPtr self, ref Guid key, out IntPtr buffer, out uint length);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetBlobSize(IntPtr self, ref Guid key, out uint blobSize);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetBlob(IntPtr self, ref Guid key, IntPtr buffer, uint bufferSize, IntPtr blobSizeOut);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetAllocatedBlob(IntPtr self, ref Guid key, out IntPtr buffer, out uint blobSize);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetUnknown(IntPtr self, ref Guid key, ref Guid iid, out IntPtr unknown);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetItem(IntPtr self, ref Guid key, IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComDeleteKey(IntPtr self, ref Guid key);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetUint32(IntPtr self, ref Guid key, uint value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetUint64(IntPtr self, ref Guid key, ulong value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetDouble(IntPtr self, ref Guid key, double value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetGuid(IntPtr self, ref Guid key, ref Guid value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetString(IntPtr self, ref Guid key, IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetBlob(IntPtr self, ref Guid key, IntPtr buffer, uint bufferSize);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetUnknown(IntPtr self, ref Guid key, IntPtr unknown);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetCount(IntPtr self, out uint count);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetItemByIndex(IntPtr self, uint index, out Guid key, IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComCopyAllItems(IntPtr self, IntPtr destination);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComSetItemForeign(IntPtr self, ref Guid key, IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComInvokeCallback(IntPtr self, IntPtr asyncResult);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ComGetStatus(IntPtr self, out int status);
}
