using SpawnDev.SpawnJS.JSObjects;

namespace SpawnDev.SpawnJS.Toolbox
{
    /// <summary>
    /// Reads many small byte ranges of one or more OPFS files in one call, the bytes staying in JS.<br/>
    /// The files form one address space in the order given (a model stored in parts); a range may cross from one file into the next.<br/>
    /// The ranges are read in a small worker through a <see cref="FileSystemSyncAccessHandle"/> per file, opened at the first range in that file:
    /// 3 to 8 us for a 72-byte row in Chrome (two machines, file in the system's cache), against 0.2 to 1 ms for <c>blob.slice().arrayBuffer()</c>.
    /// In a private window, where Chrome keeps OPFS in memory, a row costs ~100 us. When sync handles are not possible (not supported, a file locked by
    /// a writer, workers blocked) the reader uses blob slices from then on; the results are the same.
    /// </summary>
    /// <remarks>
    /// While a file's sync handle is open the file is locked against writers: creating a writable stream on it or removing it fails until this
    /// reader is disposed. <see cref="Dispose"/> closes the handles in the worker, so the locks go shortly after it returns.
    /// </remarks>
    public sealed class OPFSRangeReader : IDisposable
    {
        // [ 'open', reader, handles, starts ], [ 'read', reader, id, offsets, counts (one number or an Int32Array) ], [ 'close', reader ]
        // answers { id, bytes, error }. starts: the first byte of each file, then the total length.
        internal const string WorkerScript = """
            const readers = new Map();
            const handleOf = (r, i) => {
                if (r.closed) throw new Error('the reader is closed');
                return r.handles[i] ??= r.files[i].createSyncAccessHandle({ mode: 'read-only' });
            };
            const read = async (r, offsets, counts) => {
                const n = offsets.length, each = typeof counts === 'number' ? counts : -1;
                let total = n * each;
                if (each < 0) { total = 0; for (let k = 0; k < n; k++) total += counts[k]; }
                const out = new Uint8Array(total), open = [], starts = r.starts;
                let pos = 0;
                for (let k = 0; k < n; k++) {
                    let at = offsets[k], left = each < 0 ? counts[k] : each;
                    let lo = 0, hi = starts.length - 2;     // the last file that starts at or before `at`
                    while (lo < hi) { const mid = (lo + hi + 1) >> 1; if (starts[mid] <= at) lo = mid; else hi = mid - 1; }
                    while (left > 0) {
                        while (at >= starts[lo + 1]) lo++;
                        const take = Math.min(left, starts[lo + 1] - at);
                        const handle = open[lo] ??= await handleOf(r, lo);
                        const got = handle.read(out.subarray(pos, pos + take), { at: at - starts[lo] });
                        if (got !== take) throw new Error(`file ${lo}: ${got} of ${take} bytes at ${at - starts[lo]}`);
                        pos += take; at += take; left -= take;
                    }
                }
                return out;
            };
            self.onmessage = async ({ data: [op, key, a, b, c] }) => {
                if (op === 'open') { readers.set(key, { files: a, starts: b, handles: [], closed: false }); return; }
                const r = readers.get(key);
                if (op === 'close') {
                    if (!r) return;
                    r.closed = true;
                    readers.delete(key);
                    for (const h of r.handles) if (h) h.then(o => o.close(), () => { });
                    return;
                }
                try {
                    const bytes = await read(r, b, c);
                    self.postMessage({ id: a, bytes, error: null }, [bytes.buffer]);
                } catch (e) { self.postMessage({ id: a, bytes: null, error: `${e}` }); }
            };
            """;

        // one worker for every reader of this scope: a reader that is not reading costs it nothing
        private static Worker? s_worker;
        private static bool s_workerFailed;
        private static int s_ids;
        private static readonly Dictionary<int, TaskCompletionSource<Uint8Array>> s_pending = new();

        private readonly int _key = ++s_ids;
        private readonly HashSet<int> _reads = new();
        private readonly List<FileSystemFileHandle> _handles;
        private readonly Blob _blob; // the files, one after another
        private readonly long[] _starts;
        private bool _openedInWorker, _disposed;

        /// <summary>The bytes of all files together.</summary>
        public long Length => _starts[^1];
        /// <summary>True until this reader had to fall back to blob slices.</summary>
        public bool UsesSyncAccess { get; private set; }
        /// <summary>False: readers opened from now on use blob slices only (to compare, or for tests).</summary>
        public static bool SyncAccessEnabled { get; set; } = true;

        private OPFSRangeReader(List<FileSystemFileHandle> handles, Blob blob, long[] starts)
        {
            _handles = handles; _blob = blob; _starts = starts;
            UsesSyncAccess = SyncAccessEnabled && !s_workerFailed && SpawnJSRuntime.Instance!.Has("Worker");
        }

        /// <summary>Opens a reader over one file.</summary>
        /// <param name="file">The file. The reader keeps its own reference.</param>
        public static Task<OPFSRangeReader> Open(FileSystemFileHandle file) => Open(new[] { file });

        /// <summary>Opens a reader over files that follow one another. Their sizes are taken now; a file that changes later makes reads fail.</summary>
        /// <param name="files">The files in order. The reader keeps its own references.</param>
        public static async Task<OPFSRangeReader> Open(IReadOnlyList<FileSystemFileHandle> files)
        {
            if (files == null || files.Count == 0) throw new ArgumentException("At least one file is needed", nameof(files));
            var handles = new List<FileSystemFileHandle>(files.Count);
            var parts = new List<Blob>(files.Count);
            var starts = new long[files.Count + 1];
            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    handles.Add(files[i].JSRefCopy<FileSystemFileHandle>());
                    var part = await handles[i].GetFile();
                    parts.Add(part);
                    starts[i + 1] = starts[i] + part.Size;
                }
                return new OPFSRangeReader(handles, new Blob((IEnumerable<Blob>)parts), starts);
            }
            catch
            {
                foreach (var h in handles) h.Dispose();
                throw;
            }
            finally { foreach (var p in parts) p.Dispose(); }
        }

        /// <summary>
        /// Reads <paramref name="count"/> bytes at each offset and returns them one after another in the order of <paramref name="offsets"/>.
        /// Calls may overlap. The caller disposes the result.
        /// </summary>
        /// <param name="offsets">Byte offsets into the files as one address space, in any order.</param>
        /// <param name="count">The bytes to read at each offset.</param>
        /// <exception cref="ArgumentOutOfRangeException">A range is not inside [0, <see cref="Length"/>).</exception>
        public Task<Uint8Array> ReadRangesAsync(long[] offsets, int count) => ReadAsync(offsets, null, count);

        /// <summary>Reads <paramref name="counts"/>[i] bytes at <paramref name="offsets"/>[i]; see <see cref="ReadRangesAsync(long[], int)"/>.</summary>
        /// <param name="offsets">Byte offsets into the files as one address space, in any order.</param>
        /// <param name="counts">The bytes to read at each offset.</param>
        /// <exception cref="ArgumentOutOfRangeException">A range is not inside [0, <see cref="Length"/>).</exception>
        public Task<Uint8Array> ReadRangesAsync(long[] offsets, int[] counts)
        {
            ArgumentNullException.ThrowIfNull(counts);
            ArgumentNullException.ThrowIfNull(offsets);
            if (counts.Length != offsets.Length) throw new ArgumentException($"{offsets.Length} offsets, {counts.Length} counts", nameof(counts));
            return ReadAsync(offsets, counts, 0);
        }

        private async Task<Uint8Array> ReadAsync(long[] offsets, int[]? counts, int each)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(offsets);
            long total = 0;
            for (int i = 0; i < offsets.Length; i++)
            {
                int count = counts == null ? each : counts[i];
                if (offsets[i] < 0 || count < 0 || offsets[i] > Length - count)
                    throw new ArgumentOutOfRangeException(nameof(offsets), $"Range {i} ({count} bytes at {offsets[i]}) is not inside the {Length} bytes of the file(s)");
                total += count;
            }
            if (total > int.MaxValue) throw new ArgumentException($"{total} bytes in one call; the most is {int.MaxValue}", nameof(offsets));
            if (total == 0) return new Uint8Array(0);
            if (UsesSyncAccess)
            {
                try { return await ReadInWorkerAsync(offsets, counts, each); }
                catch (Exception) when (!_disposed)
                {
                    // from now on slices, which check every range's size again; the worker gives its handles (and locks) back
                    UsesSyncAccess = false;
                    CloseInWorker();
                }
            }
            return await ReadSlicesAsync(offsets, counts, each, (int)total);
        }

        private async Task<Uint8Array> ReadInWorkerAsync(long[] offsets, int[]? counts, int each)
        {
            var worker = GetWorker();
            if (!_openedInWorker)
            {
                using var starts = new Float64Array(System.Array.ConvertAll(_starts, o => (double)o));
                worker.PostMessage(new object[] { "open", _key, _handles.ToArray(), starts });
                _openedInWorker = true;
            }
            int id = ++s_ids;
            var done = new TaskCompletionSource<Uint8Array>();
            s_pending[id] = done;
            _reads.Add(id);
            try
            {
                using var at = new Float64Array(System.Array.ConvertAll(offsets, o => (double)o)); // exact below 2^53
                using var sizes = counts == null ? null : new Int32Array(counts);
                worker.PostMessage(new object[] { "read", _key, id, at, sizes == null ? each : sizes });
                return await done.Task;
            }
            finally { s_pending.Remove(id); _reads.Remove(id); }
        }

        private async Task<Uint8Array> ReadSlicesAsync(long[] offsets, int[]? counts, int each, int total)
        {
            var result = new Uint8Array(total);
            try
            {
                var batch = new List<Task>();
                long pos = 0;
                for (int i = 0; i < offsets.Length; i++)
                {
                    int count = counts == null ? each : counts[i];
                    if (count > 0) batch.Add(ReadSliceAsync(offsets[i], count, result, pos));
                    pos += count;
                    if (batch.Count == 32 || i == offsets.Length - 1)
                    {
                        await Task.WhenAll(batch);
                        batch.Clear();
                        ObjectDisposedException.ThrowIf(_disposed, this); // disposed while the slices were read
                    }
                }
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        private async Task ReadSliceAsync(long offset, int count, Uint8Array result, long pos)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var slice = _blob.Slice(offset, offset + count);
            using var buffer = await slice.ArrayBuffer();
            using var bytes = new Uint8Array(buffer);
            if (bytes.Length != count) throw new IOException($"{bytes.Length} of {count} bytes at {offset}: the file changed");
            result.Set(bytes, pos);
        }

        private static Worker GetWorker()
        {
            if (s_worker != null) return s_worker;
            if (s_workerFailed) throw new NotSupportedException("The range reader's worker could not start");
            try
            {
                var worker = QuickWorker.CreateWorkerFromJS(WorkerScript);
                worker.OnMessage += OnWorkerMessage;
                worker.OnError += OnWorkerError;
                return s_worker = worker;
            }
            catch { s_workerFailed = true; throw; }
        }

        private static void OnWorkerMessage(MessageEvent message)
        {
            using var _ = message;
            if (!s_pending.TryGetValue(message.JSRef!.Get<int>("data.id"), out var done)) return; // its reader was disposed
            var error = message.JSRef!.Get<string?>("data.error");
            if (error != null) done.TrySetException(new IOException(error));
            else done.TrySetResult(message.JSRef!.Get<Uint8Array>("data.bytes"));
        }

        // The script catches what a read throws, so this is a worker that did not start (a content security policy without blob: workers)
        private static void OnWorkerError(Event error)
        {
            using var _ = error;
            s_workerFailed = true;
            s_worker?.Terminate();
            s_worker?.Dispose();
            s_worker = null;
            foreach (var done in new List<TaskCompletionSource<Uint8Array>>(s_pending.Values)) done.TrySetException(new NotSupportedException("The range reader's worker failed"));
        }

        private void CloseInWorker()
        {
            if (!_openedInWorker) return;
            _openedInWorker = false;
            s_worker?.PostMessage(new object[] { "close", _key });
        }

        /// <summary>Closes the files (their locks go shortly after). Reads still running throw <see cref="ObjectDisposedException"/>.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CloseInWorker();
            foreach (var id in new List<int>(_reads))
                if (s_pending.TryGetValue(id, out var done)) done.TrySetException(new ObjectDisposedException(nameof(OPFSRangeReader)));
            foreach (var h in _handles) h.Dispose();
            _blob.Dispose();
        }
    }
}
