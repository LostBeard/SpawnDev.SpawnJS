using SpawnDev.SpawnJS.JSObjects;

namespace SpawnDev.SpawnJS.Toolbox
{
    /// <summary>
    /// Reads many small byte ranges of one or more OPFS files in one call, the bytes staying in JS.<br/>
    /// The files form one address space in the order given (a model stored in parts); a range may cross from one file into the next.<br/>
    /// The ranges are read in small workers (<see cref="WorkerCount"/>) through a <see cref="FileSystemSyncAccessHandle"/> per file, opened at the first
    /// range in that file.<br/>
    /// Files in the system's cache, one worker: 3 to 11 us for a 72-byte row in Chrome (two machines), against 0.2 to 1 ms for <c>blob.slice().arrayBuffer()</c>.
    /// Files on a cold SATA SSD: 0.25 ms a row for each worker (11.8 GB in 88 files).<br/>
    /// In a private window, where Chrome keeps OPFS in memory, a row costs ~100 us. When sync handles are not possible (not supported, a file locked by
    /// a writer, workers blocked) the reader uses blob slices from then on; the results are the same.<br/>
    /// A shared worker can have no workers of its own. A page can lend it some: <see cref="LendWorkersAsync"/>, <see cref="BorrowWorkers"/>.
    /// </summary>
    /// <remarks>
    /// While a file's sync handle is open the file is locked against writers: creating a writable stream on it or removing it fails until this
    /// reader is disposed. <see cref="Dispose"/> closes the handles in the worker, so the locks go shortly after it returns.
    /// </remarks>
    public sealed class OPFSRangeReader : IDisposable
    {
        // Every worker runs this script. The page talks to the first one only:
        // [ 'open', reader, files, starts, workers, alone, modified ], [ 'read', reader, id, offsets, counts (one number or an Int32Array), shared ], [ 'close', reader ],
        // [ 'kid', port ], [ 'lend', port ] (what comes through that port is served like what comes from the page), [ 'end' ] (closes every reader); answers { id, bytes, error }. starts: the first byte of each file, then the total length.
        // files: their handles, or their paths, each an array of names from the root of the page's file system, where the browser does not send handles to a worker.
        // modified: when each file was changed last, as the reader saw it.
        // The first worker splits a read over the others, through their ports, and puts the bytes in the caller's order. A sync handle reads one
        // range at a time, so the workers are what gives a cold disk several reads to do at once.
        // shared: the result lies over a SharedArrayBuffer and every worker reads straight into its places there; the first one only waits. true: over one of
        // its own; a SharedArrayBuffer: at the beginning of that one.
        // Firefox now and then cannot read a message that one worker sent to another through a port: the receiver gets a "messageerror" that says neither what was in it nor from which read
        // (159 on macOS: 5 of about 250 page loads with this reader's tests hung; what sets it off is not known; never seen in Chrome). The first worker would wait forever. So every worker counts what comes through its port, tells
        // the number of a message that was lost, and gets it again; that is why the first one keeps what it sent until a later answer shows that it has arrived.
        // When an answer was lost, the first one asks what the worker is still reading; the answers to all other reads are gone, and those are read again. They do not fail: a read
        // that is still running would write into memory the caller has back already.
        internal const string WorkerScript = """
            const readers = new Map(), kids = [], calls = new Map();
            const busy = new Set();        // the reads for the first worker that run here
            let callIds = 0, lose = 0, loseAnswers = 0;     // so many messages to other workers, and answers of this one, are lost on purpose (tests)
            // kid: { port, sent, log }, log: the number of a message -> { message, tries }
            const tell = (kid, message, tries = 0) => {
                kid.log.set(++kid.sent, { message, tries });
                const call = calls.get(message[2]);
                if (call) { call.at = kid.sent; call.message = message; }
                kid.port.postMessage(lose > 0 && lose-- ? 'lose' : message);     // nothing is transferred: it may be needed again
            };
            const openMessage = r => ['open', r.key, r.files, r.starts, r.workers, r.alone, r.modified];
            const fromKid = (kid, { id, bytes, error, lost, unknown, at, reading }) => {
                if (reading) {      // see onmessageerror; what was sent after the question is none of its business
                    for (const [other, call] of [...calls]) {
                        if (call.kid !== kid || call.at > at || reading.includes(other)) continue;
                        if ((call.asked = (call.asked ?? 0) + 1) < 6) tell(kid, call.message);
                        else fromKid(kid, { id: other, error: 'the answers of a worker are lost' });
                    }
                    return;
                }
                if (lost) {
                    const was = kid.log.get(lost);
                    kid.log.delete(lost);
                    if (!was || (was.message[0] === 'open' && !readers.has(was.message[1]))) return;     // closed since then: it would stay open there
                    // these are sent until they arrive: without the close the files stay locked, and without the question reads wait forever
                    if (was.tries < 5 || was.message[0] === 'close' || was.message[0] === 'reading') { tell(kid, was.message, was.tries + 1); return; }
                    id = was.message[2]; error = 'a message to a worker was lost six times';
                }
                const call = calls.get(id);
                if (!call) return;
                if (unknown) {      // the read came, but not the message that opens the reader
                    const r = readers.get(call.message[1]);
                    call.asked = (call.asked ?? 0) + 1;
                    if (r && !r.closed && call.asked < 6) { tell(kid, openMessage(r)); tell(kid, call.message); return; }
                    error = 'the reader is closed';
                }
                calls.delete(id);
                for (const at of kid.log.keys()) { if (at > call.at) break; kid.log.delete(at); }    // they come in order: whatever was sent before has arrived, or was reported
                if (error) call.fail(new Error(error)); else call.done(bytes);
            };
            let shares = false;     // read-only handles: several workers can have the same file open. Elsewhere a handle locks it for everyone
            const mode = { get mode() { shares = true; return 'read-only'; } };
            const byPath = async path => {
                let at = await navigator.storage.getDirectory();
                for (const name of path.slice(0, -1)) at = await at.getDirectoryHandle(name);
                return at.getFileHandle(path[path.length - 1]);
            };
            // A handle and a path both stand for a name: another file can have taken its place since the reader was made, and would give wrong bytes. It is locked by now, so what getFile says is what will be read
            const ours = async (r, i, file, opening) => {
                const handle = await opening;
                try {
                    const now = await (await file).getFile();
                    if (now.size !== r.starts[i + 1] - r.starts[i] || now.lastModified !== r.modified[i]) throw new Error(`file ${i} has changed since the reader was opened`);
                    return handle;
                } catch (e) { handle.close(); throw e; }
            };
            const handleOf = (r, i) => {
                if (!r || r.closed) throw new Error('the reader is closed');
                if (r.handles[i]) return r.handles[i];
                const options = r.alone ? undefined : mode;
                const file = Array.isArray(r.files[i]) ? byPath(r.files[i]) : r.files[i];
                // with a handle it is asked for at once: the browser reads the mode during the call, and the reads below look at it
                const handle = r.handles[i] = ours(r, i, file, Array.isArray(r.files[i]) ? file.then(f => f.createSyncAccessHandle(options)) : file.createSyncAccessHandle(options));
                handle.catch(() => { r.handles[i] = null; });   // locked now, perhaps not at the next read
                return handle;
            };
            // reads part k = counts[k] bytes at ats[k] of file files[k] to out[to[k]], for all parts
            const readParts = async (r, files, ats, counts, to, out) => {
                const open = [];
                for (let k = 0; k < files.length; k++) {
                    const f = files[k], n = counts[k];
                    const handle = open[f] ??= await handleOf(r, f);
                    const got = handle.read(out.subarray(to[k], to[k] + n), { at: ats[k] });
                    if (got !== n) throw new Error(`file ${f}: ${got} of ${n} bytes at ${ats[k]}`);
                }
            };
            const read = async (r, offsets, counts) => {
                if (!r || r.closed) throw new Error('the reader is closed');
                const n = offsets.length, each = typeof counts === 'number' ? counts : -1, starts = r.starts, nFiles = r.files.length;
                const workers = Math.min(r.workers, kids.length + 1);
                // file f belongs to worker f % workers; with fewer files than workers, to every worker w with w % files = f, in turn
                if (nFiles < workers && (r.alone || !shares)) handleOf(r, 0);    // the browser asks for the mode during the call, or it does not know it
                const spread = nFiles < workers && shares && !r.alone, turn = spread ? new Int32Array(nFiles) : null;
                const parts = Array.from({ length: workers }, () => ({ files: [], ats: [], counts: [], to: [], bytes: 0 }));
                let pos = 0;
                for (let k = 0; k < n; k++) {
                    let at = offsets[k], left = each < 0 ? counts[k] : each;
                    let f = 0, hi = nFiles - 1;     // the last file that starts at or before `at`
                    while (f < hi) { const mid = (f + hi + 1) >> 1; if (starts[mid] <= at) f = mid; else hi = mid - 1; }
                    while (left > 0) {
                        while (at >= starts[f + 1]) f++;
                        const take = Math.min(left, starts[f + 1] - at);
                        let w = f % workers;
                        if (spread) { w = f + nFiles * turn[f]++; if (w + nFiles >= workers) turn[f] = 0; }
                        const p = parts[w];
                        p.files.push(f); p.ats.push(at - starts[f]); p.counts.push(take); p.to.push(pos); p.bytes += take;
                        pos += take; at += take; left -= take;
                    }
                }
                const out = new Uint8Array(pos), waits = [];
                for (let w = 1; w < workers; w++) {
                    const p = parts[w];
                    if (!p.files.length) continue;
                    const id = ++callIds, files = Int32Array.from(p.files), ats = Float64Array.from(p.ats), sizes = Int32Array.from(p.counts);
                    waits.push(new Promise((done, fail) => calls.set(id, { done, fail, kid: kids[w - 1] })).then(bytes => {
                        for (let k = 0, from = 0; k < p.to.length; from += p.counts[k++]) out.set(bytes.subarray(from, from + p.counts[k]), p.to[k]);
                    }));
                    tell(kids[w - 1], ['parts', r.key, id, files, ats, sizes, p.bytes]);
                }
                const own = parts[0];
                waits.push(readParts(r, own.files, own.ats, own.counts, own.to, out));
                await Promise.all(waits);
                return out;
            };
            // the same into shared memory: nothing is collected and nothing copied. The ranges go to the workers in turn, whatever file they are in; where a handle
            // locks its file for everyone, a file stays with one worker
            const readShared = async (r, offsets, counts, into) => {
                if (!r || r.closed) throw new Error('the reader is closed');
                const n = offsets.length, each = typeof counts === 'number' ? counts : -1, starts = r.starts, nFiles = r.files.length;
                const workers = Math.min(r.workers, kids.length + 1);
                const fileOf = at => { let f = 0, hi = nFiles - 1; while (f < hi) { const mid = (f + hi + 1) >> 1; if (starts[mid] <= at) f = mid; else hi = mid - 1; } return f; };
                // the browser asks for the mode during the call, or it does not know it: then this handle locks its file, so it has to be a file of this worker's own
                if (r.alone || !shares) handleOf(r, 0);
                const inTurn = shares && !r.alone;
                const parts = Array.from({ length: workers }, () => ({ files: [], ats: [], counts: [], to: [] }));
                let pos = 0, turn = 0;
                for (let k = 0; k < n; k++) {
                    let at = offsets[k], left = each < 0 ? counts[k] : each;
                    if (left === 0) continue;
                    let f = fileOf(at);
                    const mine = turn++ % workers;
                    while (left > 0) {
                        while (at >= starts[f + 1]) f++;
                        const take = Math.min(left, starts[f + 1] - at), p = parts[inTurn ? mine : f % workers];
                        p.files.push(f); p.ats.push(at - starts[f]); p.counts.push(take); p.to.push(pos);
                        pos += take; at += take; left -= take;
                    }
                }
                const out = into === true ? new Uint8Array(new SharedArrayBuffer(pos)) : new Uint8Array(into, 0, pos), waits = [];
                for (let w = 1; w < workers; w++) {
                    const p = parts[w];
                    if (!p.files.length) continue;
                    const id = ++callIds, files = Int32Array.from(p.files), ats = Float64Array.from(p.ats), sizes = Int32Array.from(p.counts), to = Float64Array.from(p.to);
                    waits.push(new Promise((done, fail) => calls.set(id, { done, fail, kid: kids[w - 1] })));
                    tell(kids[w - 1], ['into', r.key, id, files, ats, sizes, to, out]);
                }
                const own = parts[0];
                waits.push(readParts(r, own.files, own.ats, own.counts, own.to, out));
                // also when one fails: the memory may be the caller's, and after the answer nobody writes into it any more
                const failed = (await Promise.allSettled(waits)).find(w => w.status === 'rejected');
                if (failed) throw failed.reason;
                return out;
            };
            // what another worker does for the first one
            const readForFirst = async (r, files, ats, counts, total) => {
                const out = new Uint8Array(total), to = new Float64Array(files.length);
                for (let k = 1; k < to.length; k++) to[k] = to[k - 1] + counts[k - 1];
                await readParts(r, files, ats, counts, to, out);
                return out;
            };
            const close = key => {
                for (const kid of kids) tell(kid, ['close', key]);
                const r = readers.get(key);
                if (!r) return;
                r.closed = true;
                readers.delete(key);
                for (const h of r.handles) if (h) h.then(o => o.close(), () => { });
            };
            const serve = answerTo => async ({ data }) => {
                const [op, key, a, b, c, d, e, g] = data;
                if (op === 'hub') {
                    const take = serve(key);
                    let got = 0;
                    const lost = () => key.postMessage({ lost: ++got });
                    key.onmessage = e => {
                        if (e.data === 'lose') { lost(); return; }
                        got++;
                        if (e.data[0] === 'reading') key.postMessage({ at: got, reading: [...busy] }); else take(e);
                    };
                    key.onmessageerror = lost;
                    return;
                }
                if (op === 'lend') { key.onmessage = serve(key); return; }
                if (op === 'kid') {
                    const kid = { port: key, sent: 0, log: new Map() };
                    kids.push(kid);
                    key.onmessageerror = () => tell(kid, ['reading']);      // an answer that was lost: nobody knows whose
                    key.onmessage = e => { if (e.data === 'lose') key.onmessageerror(); else fromKid(kid, e.data); };
                    return;
                }
                if (op === 'lose') {
                    if (answerTo === self) { lose = 0; for (const kid of kids) tell(kid, ['lose', a]); lose = key; } else loseAnswers = key;
                    return;
                }
                if (op === 'open') {
                    if (readers.has(key)) return;       // sent twice, see fromKid
                    readers.set(key, { key, files: a, starts: b, workers: c, alone: d, modified: e, handles: [], closed: false });
                    for (const kid of kids) tell(kid, data);
                    return;
                }
                if (op === 'close') { close(key); return; }
                if (op === 'end') { for (const each of [...readers.keys()]) close(each); return; }
                const r = readers.get(key);
                if (op === 'into' || op === 'parts') {      // for the first worker
                    let answer = { id: a, unknown: true };
                    if (r) {
                        busy.add(a);
                        try { answer = { id: a, bytes: op === 'into' ? (await readParts(r, b, c, d, e, g), null) : await readForFirst(r, b, c, d, e) }; }
                        catch (x) { answer = { id: a, error: `${x}` }; }
                        busy.delete(a);
                    }
                    if (loseAnswers > 0) { loseAnswers--; answer = 'lose'; }
                    answerTo.postMessage(answer, answer.bytes ? [answer.bytes.buffer] : []);
                    return;
                }
                try {
                    if (d) {
                        answerTo.postMessage({ id: a, bytes: await readShared(r, b, c, d), error: null });
                        return;
                    }
                    const bytes = await read(r, b, c);
                    answerTo.postMessage({ id: a, bytes, error: null }, [bytes.buffer]);
                } catch (x) { answerTo.postMessage({ id: a, bytes: null, error: `${x}` }); }
            };
            self.onmessage = serve(self);
            """;

        // the workers of every reader of this scope: a reader that is not reading costs them nothing
        private static readonly List<Worker> s_workers = new();
        private static bool s_workerFailed;
        private static int s_ids;
        private static readonly Dictionary<int, TaskCompletionSource<Uint8Array>> s_pending = new();
        // the workers that pages lend to this scope, the first one is used
        private static readonly List<Lender> s_lenders = new();
        private static bool? s_hasWorkers;
        private static bool OwnWorkers => OwnWorkersEnabled && !s_workerFailed && (s_hasWorkers ??= SpawnJSRuntime.Instance!.Has("Worker"));

        private sealed class Lender(MessagePort port)
        {
            public MessagePort Port => port;
            public HashSet<int> Reads { get; } = new();
            public bool Gone { get; set; }
        }

        private sealed class LenderGoneException() : IOException("The page that lent its workers is gone");

        private readonly int _key = ++s_ids;
        private readonly HashSet<int> _reads = new();
        private readonly List<FileSystemFileHandle> _handles;
        private readonly Blob _blob; // the files, one after another
        private readonly long[] _starts;
        private readonly long[] _modified;     // when each file was changed last, in ms
        private readonly int _workers = WorkerCount;
        private bool _disposed, _sync;
        private IMessagePort? _openedIn, _openingIn;    // the first worker, or the port of a page that lends its workers
        private Task? _opening;

        /// <summary>The bytes of all files together.</summary>
        public long Length => _starts[^1];
        /// <summary>True until this reader had to fall back to blob slices. In a scope without workers of its own (a shared worker): while a page lends it some (<see cref="BorrowWorkers"/>).</summary>
        public bool UsesSyncAccess => _sync && (OwnWorkers || s_lenders.Count > 0);
        /// <summary>False: readers opened from now on use blob slices only (to compare, or for tests).</summary>
        public static bool SyncAccessEnabled { get; set; } = true;
        /// <summary>False: this scope has no workers of its own, as in a shared worker (to compare, or for tests).</summary>
        public static bool OwnWorkersEnabled { get; set; } = true;
        /// <summary>
        /// False: readers opened from now on open every file for themselves alone, as browsers do that have no read-only handles: a file is then read by
        /// one worker (to compare, or for tests).
        /// </summary>
        public static bool ReadOnlyHandlesEnabled { get; set; } = true;
        /// <summary>
        /// Whether the workers get each file's handle (true) or its path, and open it themselves (false). Null until the first reader has asked the browser: Safari does not send handles. Set it for tests or to compare. A file outside
        /// the page's own file system has no such path and is read through blob slices then.
        /// </summary>
        public static bool? SendHandles { get; set; }
        /// <summary>
        /// For tests: the next <paramref name="messages"/> messages of the first worker to the others are lost, and the next <paramref name="answers"/> answers of each of these, as Firefox
        /// loses one now and then. Reads have to give the same bytes all the same.
        /// </summary>
        public static void LoseMessages(int messages, int answers = 0) => GetWorkers(WorkerCount).PostMessage(new object[] { "lose", messages, answers });
        /// <summary>
        /// Whether <c>shared</c> reads get shared memory here: the browser offers <see cref="SharedArrayBuffer"/> (it does on a cross-origin isolated page) and
        /// this reader is on sync handles.
        /// </summary>
        public bool CanShare => UsesSyncAccess && _sharedMemory && OwnWorkers;
        private readonly bool _sharedMemory = SharedArrayBuffer.Supported;
        private readonly bool _alone = !ReadOnlyHandlesEnabled;
        /// <summary>
        /// How many workers read for a reader opened from now on, 1 to 16. A file is opened in one of them, or in several when there are fewer files
        /// than workers. More than one matters for rows that are not in the system's cache: each worker gives the disk one read to do at a time.
        /// </summary>
        public static int WorkerCount
        {
            get => s_workerCount;
            set => s_workerCount = value is >= 1 and <= 16 ? value : throw new ArgumentOutOfRangeException(nameof(value), "1 to 16 workers");
        }
        private static int s_workerCount = 8;

        private OPFSRangeReader(List<FileSystemFileHandle> handles, Blob blob, long[] starts, long[] modified)
        {
            _handles = handles; _blob = blob; _starts = starts; _modified = modified;
            _sync = SyncAccessEnabled;
        }

        /// <summary>Opens a reader over one file.</summary>
        /// <param name="file">The file. The reader keeps its own reference.</param>
        public static Task<OPFSRangeReader> Open(FileSystemFileHandle file) => Open(new[] { file });

        /// <summary>Opens a reader over files that follow one another. Their sizes are taken now; a file that changes later makes reads fail.</summary>
        /// <param name="files">The files in order. The reader keeps its own references.</param>
        /// <remarks>
        /// The reader tells a file that was replaced by its size and its time of change. Safari (27 and iOS, measured) gives that time in whole seconds, so a change in the same second as the one before it could not be seen. A file that was
        /// written within the last second is therefore looked at again when that second is over: the call takes up to a second longer then, and never for files that have been there for a while.
        /// </remarks>
        public static async Task<OPFSRangeReader> Open(IReadOnlyList<FileSystemFileHandle> files)
        {
            if (files == null || files.Count == 0) throw new ArgumentException("At least one file is needed", nameof(files));
            var handles = new List<FileSystemFileHandle>(files.Count);
            var parts = new List<Blob>(files.Count);
            var starts = new long[files.Count + 1];
            var modified = new long[files.Count];
            try
            {
                for (int i = 0; i < files.Count; i++) handles.Add(files[i].JSRefCopy<FileSystemFileHandle>());
                for (int tries = 0; ; tries++)
                {
                    long newest = 0;
                    for (int i = 0; i < handles.Count; i++)
                    {
                        var part = await handles[i].GetFile();
                        parts.Add(part);
                        starts[i + 1] = starts[i] + part.Size;
                        modified[i] = part.LastModified;
                        newest = Math.Max(newest, modified[i]);
                    }
                    long left = newest + 1000 - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    if (newest % 1000 != 0 || left <= 0 || tries == 3) break;
                    foreach (var p in parts) p.Dispose();
                    parts.Clear();
                    await Task.Delay((int)Math.Min(left, 1000) + 5);
                }
                return new OPFSRangeReader(handles, new Blob((IEnumerable<Blob>)parts), starts, modified);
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
        public Task<Uint8Array> ReadRangesAsync(long[] offsets, int count) => ReadAsync(offsets, null, count, false);

        /// <summary>
        /// <see cref="ReadRangesAsync(long[], int)"/>, on request into shared memory: every worker reads straight into its places in the result, nothing is
        /// collected and copied. For large ranges that is more than twice as fast (40 ranges of 0.45 MB in the system's cache, Chrome: about 5 ms instead of 12).
        /// </summary>
        /// <param name="offsets">Byte offsets into the files as one address space, in any order.</param>
        /// <param name="count">The bytes to read at each offset.</param>
        /// <param name="shared">
        /// True: the result is a <see cref="Uint8Array"/> over a <see cref="SharedArrayBuffer"/> of its own, where the browser allows it (<see cref="CanShare"/>);
        /// elsewhere, and once this reader is on blob slices, an ordinary one. Nothing writes to it after the call.<br/>
        /// Shared memory is taken by <c>GPUQueue.writeBuffer</c>, WebGL's <c>bufferData</c>, <c>TypedArray.set</c> and <c>slice</c> (which gives an ordinary copy).
        /// It is REFUSED, with a TypeError, by <c>TextDecoder.decode</c>, <c>new Blob</c>, <c>FileSystemWritableFileStream.write</c>, <c>crypto.subtle.digest</c>
        /// and <c>new ImageData</c>, and it cannot be transferred (checked in Chrome).
        /// The browser gives this memory back late: for many or large reads use <see cref="ReadRangesAsync(long[], int[], SharedArrayBuffer)"/>.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">A range is not inside [0, <see cref="Length"/>).</exception>
        public Task<Uint8Array> ReadRangesAsync(long[] offsets, int count, bool shared) => ReadAsync(offsets, null, count, shared);

        /// <summary>Reads <paramref name="counts"/>[i] bytes at <paramref name="offsets"/>[i]; see <see cref="ReadRangesAsync(long[], int)"/>.</summary>
        /// <param name="offsets">Byte offsets into the files as one address space, in any order.</param>
        /// <param name="counts">The bytes to read at each offset.</param>
        /// <exception cref="ArgumentOutOfRangeException">A range is not inside [0, <see cref="Length"/>).</exception>
        public Task<Uint8Array> ReadRangesAsync(long[] offsets, int[] counts) => ReadRangesAsync(offsets, counts, false);

        /// <summary>Reads <paramref name="counts"/>[i] bytes at <paramref name="offsets"/>[i]; see <see cref="ReadRangesAsync(long[], int, bool)"/>.</summary>
        /// <param name="offsets">Byte offsets into the files as one address space, in any order.</param>
        /// <param name="counts">The bytes to read at each offset.</param>
        /// <param name="shared">Into shared memory where possible, see <see cref="ReadRangesAsync(long[], int, bool)"/>.</param>
        /// <exception cref="ArgumentOutOfRangeException">A range is not inside [0, <see cref="Length"/>).</exception>
        public Task<Uint8Array> ReadRangesAsync(long[] offsets, int[] counts, bool shared)
        {
            ArgumentNullException.ThrowIfNull(counts);
            ArgumentNullException.ThrowIfNull(offsets);
            if (counts.Length != offsets.Length) throw new ArgumentException($"{offsets.Length} offsets, {counts.Length} counts", nameof(counts));
            return ReadAsync(offsets, counts, 0, shared);
        }

        /// <summary>
        /// Reads <paramref name="counts"/>[i] bytes at <paramref name="offsets"/>[i] into the beginning of <paramref name="into"/>, one range after another, and returns
        /// them as a view of it. For who reads much: a browser gives shared memory back late or never, as each worker that wrote into it keeps it until its own next
        /// garbage collection, which hardly ever comes. With a new <see cref="SharedArrayBuffer"/> for every read (<see cref="ReadRangesAsync(long[], int[], bool)"/>) Chrome held
        /// 17 GB after 82 reads of 200 MB and then refused more ("Array buffer allocation failed"); with one for all of them 0.6 GB, and the reads took half the time.
        /// </summary>
        /// <param name="offsets">Byte offsets into the files as one address space, in any order.</param>
        /// <param name="counts">The bytes to read at each offset.</param>
        /// <param name="into">
        /// At least as large as all ranges together. Nothing is written into it after the call has ended, with one exception: when the reader is disposed meanwhile, workers may
        /// still be writing, so do not use it again then. Two calls at the same time need two of them.
        /// </param>
        /// <returns>A view of <paramref name="into"/>, valid until it is used again; where shared reads are not possible (<see cref="CanShare"/>), an ordinary array of its own.</returns>
        /// <exception cref="ArgumentException"><paramref name="into"/> is smaller than all ranges together.</exception>
        /// <exception cref="ArgumentOutOfRangeException">A range is not inside [0, <see cref="Length"/>).</exception>
        public Task<Uint8Array> ReadRangesAsync(long[] offsets, int[] counts, SharedArrayBuffer into)
        {
            ArgumentNullException.ThrowIfNull(counts);
            ArgumentNullException.ThrowIfNull(offsets);
            ArgumentNullException.ThrowIfNull(into);
            if (counts.Length != offsets.Length) throw new ArgumentException($"{offsets.Length} offsets, {counts.Length} counts", nameof(counts));
            long total = 0;
            foreach (int count in counts) total += count;
            if (total > into.ByteLength) throw new ArgumentException($"{total} bytes do not fit into {into.ByteLength}", nameof(into));
            return ReadAsync(offsets, counts, 0, true, into);
        }

        private async Task<Uint8Array> ReadAsync(long[] offsets, int[]? counts, int each, bool shared, SharedArrayBuffer? into = null)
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
            while (UsesSyncAccess)
            {
                try { return await ReadInWorkerAsync(offsets, counts, each, !shared || !CanShare ? false : into != null ? into : true); }
                catch (LenderGoneException) when (!_disposed) { }       // another page's workers, or slices until one comes
                catch (Exception) when (!_disposed)
                {
                    // from now on slices, which check every range's size again; the worker gives its handles (and locks) back
                    _sync = false;
                    CloseInWorker();
                }
            }
            return await ReadSlicesAsync(offsets, counts, each, (int)total);
        }

        private async Task<Uint8Array> ReadInWorkerAsync(long[] offsets, int[]? counts, int each, object shared)
        {
            var lender = OwnWorkers ? null : s_lenders.Count > 0 ? s_lenders[0] : throw new LenderGoneException();
            IMessagePort worker = lender != null ? lender.Port : GetWorkers(_workers);
            if (_openedIn != worker)
            {
                if (_openingIn != worker) { _openingIn = worker; _opening = OpenInWorkerAsync(worker); }
                await _opening!;     // done at once where handles can be sent
            }
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (lender is { Gone: true }) throw new LenderGoneException();
            int id = ++s_ids;
            var done = new TaskCompletionSource<Uint8Array>();
            s_pending[id] = done;
            _reads.Add(id);
            lender?.Reads.Add(id);
            try
            {
                using var at = new Float64Array(System.Array.ConvertAll(offsets, o => (double)o)); // exact below 2^53
                using var sizes = counts == null ? null : new Int32Array(counts);
                worker.PostMessage(new object[] { "read", _key, id, at, sizes == null ? each : sizes, shared });
                if (lender == null) return await done.Task;
                try { return await done.Task.WaitAsync(LenderPatience); }
                catch (TimeoutException) { Lost(lender); throw new LenderGoneException(); }
            }
            finally { s_pending.Remove(id); _reads.Remove(id); lender?.Reads.Remove(id); }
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
                await ThrowIfChanged(offsets, counts, each);
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        // Safari reads a File whose file was replaced since: other bytes, and no error (27.2, measured 2026-12-24; Chrome and Firefox refuse). Asked after the read, so that a change during it is seen too
        private async Task ThrowIfChanged(long[] offsets, int[]? counts, int each)
        {
            var touched = new SortedSet<int>();
            for (int i = 0; i < offsets.Length; i++)
            {
                long at = offsets[i], end = at + (counts == null ? each : counts[i]);
                if (end == at) continue;
                int f = System.Array.BinarySearch(_starts, at);
                if (f < 0) f = ~f - 1;                                              // the file this offset lies in
                while (f + 1 < _handles.Count && _starts[f + 1] <= at) f++;          // past files of no bytes
                for (; f < _handles.Count && _starts[f] < end; f++) if (_starts[f + 1] > _starts[f]) touched.Add(f);
            }
            // all at once: one after another, 40 files took 4.1 ms instead of 1.1 beside 24 ms for the slices (Chrome, 2026-12-28)
            await Task.WhenAll(touched.Select(ThrowIfFileChanged));

            async Task ThrowIfFileChanged(int f)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                using var now = await _handles[f].GetFile();
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (now.Size != _starts[f + 1] - _starts[f] || now.LastModified != _modified[f]) throw new IOException($"File {f} of this reader ({now.Name}) has changed since the reader was opened");
            }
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

        // The first worker, with at least count - 1 others connected to it
        private static Worker GetWorkers(int count)
        {
            if (s_workerFailed) throw new NotSupportedException("The range reader's worker could not start");
            if (s_workers.Count >= count) return s_workers[0];
            try
            {
                int first = s_workers.Count;
                s_workers.AddRange(QuickWorker.CreateWorkersFromJS(WorkerScript, count - first));
                for (int i = first; i < s_workers.Count; i++)
                {
                    var worker = s_workers[i];
                    worker.OnError += OnWorkerError;
                    if (i == 0) worker.OnMessage += OnWorkerMessage; else Connect(s_workers[0], worker);
                }
                return s_workers[0];
            }
            catch { StopWorkers(); throw; }
        }

        private static void Connect(Worker first, Worker other)
        {
            using var channel = new MessageChannel();
            using var hub = channel.Port1;
            using var kid = channel.Port2;
            other.PostMessage(new object[] { "hub", hub }, new object[] { hub });
            first.PostMessage(new object[] { "kid", kid }, new object[] { kid });
        }

        /// <summary>How long a read by lent workers may take. After that the page counts as gone, and the read is done another way.</summary>
        public static TimeSpan LenderPatience { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Starts <see cref="WorkerCount"/> workers that read for another scope of this origin which can have none, a shared worker. Send it <see cref="OPFSLentWorkers.Port"/> and <see cref="OPFSLentWorkers.Lock"/>, for <see cref="BorrowWorkers"/>.<br/>
        /// 40 ranges of 0.45 MB in the system's cache, Chrome: 6 ms, against 21 with blob slices. On a cross-origin isolated page 15 ms: there the bytes are copied on their way to a shared worker.
        /// </summary>
        /// <returns>They read until it is disposed or the page is closed. Null: this scope can have no workers, or the browser has no Web Locks, by which the other side notices that the page is gone.</returns>
        public static async Task<OPFSLentWorkers?> LendWorkersAsync()
        {
            var JS = SpawnJSRuntime.Instance!;
            if (!SyncAccessEnabled || s_workerFailed || !JS.Has("Worker") || !JS.Has("navigator.locks")) return null;
            var workers = QuickWorker.CreateWorkersFromJS(WorkerScript, WorkerCount);
            for (int i = 1; i < workers.Count; i++) Connect(workers[0], workers[i]);
            using var channel = new MessageChannel();
            using var theirs = channel.Port1;
            workers[0].PostMessage(new object[] { "lend", theirs }, new object[] { theirs });
            var lent = new OPFSLentWorkers(workers, channel.Port2);
            try { await lent.HoldAsync(); return lent; }
            catch { lent.Dispose(); throw; }
        }

        /// <summary>
        /// Readers of this scope use these workers when the scope has none of its own, those that are open already too. When the page is gone they go on with the workers of the next page that lent some, or with blob slices until one does; no read fails.
        /// </summary>
        /// <param name="port"><see cref="OPFSLentWorkers.Port"/>. It is kept.</param>
        /// <param name="lockName"><see cref="OPFSLentWorkers.Lock"/>.</param>
        public static void BorrowWorkers(MessagePort port, string lockName)
        {
            var lender = new Lender(port);
            port.OnMessage += OnWorkerMessage;
            port.Start();
            s_lenders.Add(lender);
            _ = WatchAsync();

            // the page holds this lock as long as it lives
            async Task WatchAsync()
            {
                try
                {
                    using var locks = SpawnJSRuntime.Instance!.Get<LockManager>("navigator.locks");
                    await locks.Request(lockName, () => { Lost(lender); return Task.CompletedTask; });
                }
                catch (Exception) { Lost(lender); }        // nobody would notice when the page is gone
            }
        }

        private static void Lost(Lender lender)
        {
            if (lender.Gone) return;
            lender.Gone = true;
            s_lenders.Remove(lender);
            foreach (int id in new List<int>(lender.Reads)) if (s_pending.TryGetValue(id, out var done)) done.TrySetException(new LenderGoneException());
            lender.Port.PostMessage(new object[] { "end" });       // it may only be slow, and would keep the files locked
            lender.Port.OnMessage -= OnWorkerMessage;
            lender.Port.Close();
            lender.Port.Dispose();
        }

        private static void StopWorkers()
        {
            s_workerFailed = true;
            foreach (var worker in s_workers) { worker.Terminate(); worker.Dispose(); }
            s_workers.Clear();
            foreach (var done in new List<TaskCompletionSource<Uint8Array>>(s_pending.Values)) done.TrySetException(new NotSupportedException("The range reader's worker failed"));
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
            StopWorkers();
        }

        // WORKAROUND: Safari (27 and 26, macOS and iOS) refuses to clone a file handle, and so to send it to a worker or through a port. structuredClone answers at once, without a worker
        private static bool CanSend(FileSystemFileHandle handle)
        {
            try { using var copy = SpawnJSRuntime.Instance!.Call<FileSystemFileHandle, FileSystemFileHandle>("structuredClone", handle); return true; }
            catch (JSException) { return false; }
        }

        private async Task OpenInWorkerAsync(IMessagePort worker)
        {
            using var starts = new Float64Array(System.Array.ConvertAll(_starts, o => (double)o));
            using var modified = new Float64Array(System.Array.ConvertAll(_modified, o => (double)o));
            if (SendHandles ??= CanSend(_handles[0]))
            {
                worker.PostMessage(new object[] { "open", _key, _handles.ToArray(), starts, _workers, _alone, modified });
                _openedIn = worker;
                return;
            }
            using var navigator = SpawnJSRuntime.Instance!.Get<Navigator>("navigator");
            using var storage = navigator.Storage;
            using var root = await storage.GetDirectory();
            var paths = new string[_handles.Count][];
            for (int i = 0; i < paths.Length; i++)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);     // the handles are gone then
                paths[i] = (await root.Resolve(_handles[i]))?.ToArray() ?? throw new NotSupportedException("A file outside the page's own file system has no path to open it by");
            }
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!Lives(worker)) throw new LenderGoneException();      // gone while the paths were looked up
            worker.PostMessage(new object[] { "open", _key, paths, starts, _workers, _alone, modified });
            _openedIn = worker;
        }

        private static bool Lives(IMessagePort worker) => (s_workers.Count > 0 && s_workers[0] == worker) || s_lenders.Exists(l => l.Port == worker);

        private void CloseInWorker()
        {
            _opening = null;
            _openingIn = null;
            if (_openedIn is not { } worker) return;
            _openedIn = null;
            if (Lives(worker)) worker.PostMessage(new object[] { "close", _key });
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
