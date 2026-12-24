using SpawnDev.SpawnJS.JSObjects;

namespace SpawnDev.SpawnJS.Toolbox
{
    /// <summary>
    /// Writes one file of the origin private file system. The bytes count under the file's name only once <see cref="CloseAsync"/> has ended: until then a file that was there before stays as it is, and one that is
    /// new is not there, or is empty.<br/>
    /// Two ways, one class: <c>createWritable()</c>, and a <see cref="FileSystemSyncAccessHandle"/> in a small worker (<see cref="InWorker"/>).
    /// </summary>
    /// <remarks>
    /// WORKAROUND: in Safari <c>createWritable()</c> leaves its temporary file on the disk after every successful <c>close()</c>, also when the file is removed later: https://bugs.webkit.org/show_bug.cgi?id=337393. Everything
    /// that is stored that way takes its space twice, where neither the page nor the user finds it. A sync access handle writes in place and leaves nothing.<br/>
    /// Writing in place means that a page that ends in the middle leaves a part of the file. So the worker writes under a name of its own, <c>name.number.writing</c> (<see cref="Ending"/>), and the file is renamed at the end. What a page
    /// has left that way is removed or continued by the next writer of the same name (<see cref="Create"/>); who never writes that name again has to remove it.<br/>
    /// Several writers of one name, in one page or in several, do not touch each other: the one that closes last wins, in both ways. It has to be like that, because Safari does not protect a file that is being written: another page
    /// can rename it (27, measured), where Chrome refuses.
    /// </remarks>
    public sealed class OPFSFileWriter : IAsyncDisposable, IDisposable
    {
        /// <summary>How the name ends under which a file is written in the worker: <c>name.number.writing</c>.</summary>
        public const string Ending = ".writing";

        // The page's messages: [ 'open', writer, id, path of the directory, name, go on, number ], [ 'write', writer, id, position, bytes ], [ 'close', writer, id, bytes ], [ 'abort', writer, id ],
        // [ 'sweep', 0, id, path of the directory ].
        // Answers { id, size, name, error }; one for each message, in any order. name: under which it is written. { lost: true }: a message came that could not be read.
        // Files are opened by path, because Safari does not send handles to a worker.
        internal const string WorkerScript = """
            const files = new Map();
            // A sync handle locks its file, but there are moments when a writer has none: before it has opened its file, and between closing and renaming it. This lock covers them, in all pages of the site: while it is held, a file that
            // can be opened belongs to nobody any more. The browser gives it back when a page or its worker ends
            const alone = (path, name, run) => navigator.locks.request('OPFSFileWriter ' + JSON.stringify([path, name]), run);
            const folder = async path => { let dir = await navigator.storage.getDirectory(); for (const part of path) dir = await dir.getDirectoryHandle(part); return dir; };
            const unfinished = /^([^]*)\.[0-9a-f]{32}\.writing$/;       // name.number.writing, and nothing else: "a" must not take the files of "a.b"
            // opens what others have left of a name; a file that is being written is locked and is not among them
            const openLeft = async (dir, name) => {
                const left = [];
                for await (const [key, file] of dir.entries()) if (file.kind === 'file' && unfinished.exec(key)?.[1] === name) left.push({ key, file });
                const open = [];
                for (const { key, file } of left) try { const handle = await file.createSyncAccessHandle(); open.push({ key, handle, size: await handle.getSize() }); } catch { /* another writer's */ }
                return open;
            };
            const drop = async (dir, { key, handle }) => { await handle.close(); try { await dir.removeEntry(key); } catch { /* the next one tries again */ } };
            const openFile = (path, name, goOn, number) => alone(path, name, async () => {
                const dir = await folder(path), left = (await openLeft(dir, name)).sort((x, y) => y.size - x.size);
                const own = goOn ? left.shift() : null;                     // the largest
                for (const other of left) await drop(dir, other);
                if (own) return { path, dir, name, ...own };
                const key = `${name}.${number}.writing`;
                return { path, dir, name, key, handle: await (await dir.getFileHandle(key, { create: true })).createSyncAccessHandle(), size: 0 };
            });
            const finish = file => async bytes => {
                try { await file.handle.flush(); } finally { await file.handle.close(); }
                const written = await file.dir.getFileHandle(file.key), size = (await written.getFile()).size;
                // Safari 26 and iOS let another page remove or rename a file under its handle
                if (size !== bytes) throw new Error(`${file.name} has ${size} bytes after ${bytes} were written: something else has changed it`);
                for (let tries = 0; ; tries++) {
                    // both arguments: Safari has no other form. A file of that name is replaced. A lock can stay for a moment after its handle is closed
                    try { await written.move(file.dir, file.name); return; }
                    catch (e) { if (tries === 20 || e.name !== 'NoModificationAllowedError' && e.name !== 'InvalidStateError') throw e; }
                    await new Promise(r => setTimeout(r, 50));
                }
            };
            // unfinished files of any name in a directory that nobody writes any more; the bytes they had
            const sweep = async path => {
                const dir = await folder(path), names = new Set();
                for await (const key of dir.keys()) { const m = unfinished.exec(key); if (m) names.add(m[1]); }
                let bytes = 0;
                for (const name of names) await alone(path, name, async () => { for (const left of await openLeft(dir, name)) { bytes += left.size; await drop(dir, left); } });
                return bytes;
            };
            self.onmessage = async ({ data: [op, key, id, a, b, c, d] }) => {
                try {
                    if (op === 'open') {
                        const opening = openFile(a, b, c, d);
                        files.set(key, opening);
                        opening.catch(() => files.delete(key));
                        const file = await opening;
                        postMessage({ id, size: file.size, name: file.key });
                        return;
                    }
                    if (op === 'sweep') { postMessage({ id, size: await sweep(a) }); return; }
                    const opening = files.get(key);
                    if (!opening) throw new Error('the file is closed');
                    if (op !== 'write') files.delete(key);
                    const file = await opening;
                    if (op === 'write') {
                        const wrote = file.handle.write(b, { at: a });
                        if (wrote !== b.length) throw new Error(`${wrote} of ${b.length} bytes were written`);
                    } else if (op === 'close') {
                        await alone(file.path, file.name, async () => {
                            try { await finish(file)(a); } catch (e) { try { await file.dir.removeEntry(file.key); } catch { /* it is gone */ } throw e; }
                        });
                    } else await alone(file.path, file.name, () => drop(file.dir, file));
                    postMessage({ id });
                } catch (e) { postMessage({ id, error: `${e.name}: ${e.message}` }); }
            };
            self.onmessageerror = () => postMessage({ lost: true });
            """;

        private static Worker? s_worker;
        private static bool s_workerFailed;
        private static int s_ids;
        private static readonly Dictionary<int, TaskCompletionSource<(long Size, string? Name)>> s_pending = new();

        private readonly FileSystemDirectoryHandle _directory;      // a reference of its own
        private readonly string _name;
        private readonly int _key = ++s_ids;
        private readonly Worker? _worker;                           // null: createWritable
        private FileSystemWritableFileStream? _stream;
        private bool _ended;
        private string? _writing;                                   // the name it is written under, in the worker
        private Exception? _failed;                                 // the first write that failed: the file has a hole then, and must not get its name

        /// <summary>
        /// Whether files are written through a worker. Null (the default) asks the browser once: true where it refuses to clone a file handle, which is WebKit today, else false. Chrome and Firefox lose nothing that way: their
        /// <c>createWritable()</c> cleans up after itself. Set it for tests or to compare.
        /// </summary>
        /// <remarks>
        /// Not cloning a handle and leaving temporary files are two faults that have nothing to do with each other; the first one is only how a browser with the second is recognized, as a page cannot see the second. When WebKit repairs
        /// the first one before https://bugs.webkit.org/show_bug.cgi?id=337393, the files stay again without a word: look at that bug before changing anything here.
        /// </remarks>
        public static bool? InWorker { get; set; }

        /// <summary>How many bytes the file has so far: up to the last one written, or found when going on.</summary>
        public long Length { get; private set; }
        /// <summary>Whether this writer goes through the worker.</summary>
        public bool UsesWorker => _worker != null;

        private OPFSFileWriter(FileSystemDirectoryHandle directory, string name, Worker? worker) { _directory = directory; _name = name; _worker = worker; }

        /// <summary>Begins to write <paramref name="name"/> in <paramref name="directory"/>.</summary>
        /// <param name="directory">The directory. The writer keeps a reference of its own.</param>
        /// <param name="name">The file's name in it.</param>
        /// <param name="goOn">
        /// False: from nothing. True: with the bytes there are, of which <see cref="Length"/> says how many; that is what an earlier writer in a worker left when its page ended, and with <c>createWritable()</c>, which keeps no
        /// unfinished bytes, the file itself (the browser copies it first).
        /// </param>
        /// <remarks>Several writers of the same name, in this page or in others, do not disturb each other. The one that closes last wins.</remarks>
        public static async Task<OPFSFileWriter> Create(FileSystemDirectoryHandle directory, string name, bool goOn = false)
        {
            ArgumentNullException.ThrowIfNull(directory);
            ArgumentException.ThrowIfNullOrEmpty(name);
            var own = directory.JSRefCopy<FileSystemDirectoryHandle>();
            try
            {
                if (InWorker ??= !CanClone(own))
                {
                    var path = await PathOf(own);
                    var worker = path == null ? null : GetWorker();
                    if (worker != null)
                    {
                        var writer = new OPFSFileWriter(own, name, worker);
                        try
                        {
                            (writer.Length, writer._writing) = await writer.Ask("open", path!.ToArray(), name, goOn, Guid.NewGuid().ToString("N"));
                            return writer;
                        }
                        catch (NotSupportedException) when (s_workerFailed) { }     // it did not start (a content security policy without blob: workers)
                    }
                }
                using var file = await own.GetFileHandle(name, true);
                var direct = new OPFSFileWriter(own, name, null) { _stream = await file.CreateWritable(new FileSystemCreateWritableOptions { KeepExistingData = goOn }) };
                if (goOn) { using var there = await file.GetFile(); direct.Length = there.Size; }
                return direct;
            }
            catch { own.Dispose(); throw; }
        }

        /// <summary>
        /// Writes <paramref name="data"/> at <paramref name="position"/>. Calls may overlap. The array stays the caller's and is not changed; a view is written as the bytes it covers.<br/>
        /// When a write fails, a full disk for example, the file cannot be closed any more.
        /// </summary>
        public Task Write(Uint8Array data, long position)
        {
            ArgumentNullException.ThrowIfNull(data);
            return Write(data, position, false);
        }

        /// <summary>Writes bytes of .NET's memory at <paramref name="position"/>.</summary>
        public async Task Write(ReadOnlyMemory<byte> data, long position)
        {
            using var bytes = new Uint8Array(data.ToArray());
            await Write(bytes, position, true);
        }

        // own: the array is this writer's, so it can be handed to the worker as it is
        private async Task Write(Uint8Array data, long position, bool own)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(position);
            ObjectDisposedException.ThrowIf(_ended, this);
            long length = data.Length;
            if (length == 0) return;
            try
            {
                if (_worker == null) await _stream!.Write(new FileSystemWriteOptions { Type = "write", Data = data, Position = position });
                else
                {
                    using var copy = own ? null : data.Slice();              // sending a view would copy the whole buffer under it
                    using var buffer = (copy ?? data).Buffer;
                    await AskAndTransfer("write", new object[] { buffer }, position, copy ?? data);
                }
            }
            catch (Exception e) { _failed ??= e; throw; }
            Length = Math.Max(Length, position + length);
        }

        /// <summary>Ends the file: from now on its name has these bytes. Writes that still run have to be awaited before.</summary>
        /// <exception cref="IOException">A write has failed, or the bytes could not be committed. The name has what it had before, and nothing of the new file stays.</exception>
        public async Task CloseAsync()
        {
            ObjectDisposedException.ThrowIf(_ended, this);
            if (_failed != null)
            {
                await AbortAsync();
                throw new IOException($"{_name} was given up, because a write had failed: {_failed.Message}", _failed);
            }
            _ended = true;
            try
            {
                if (_worker == null)
                {
                    try { await _stream!.Close(); }
                    catch (Exception e) { throw new IOException($"{_name} could not be committed: {e.Message}", e); }
                    return;
                }
                // the worker compares the size and gives the file its name
                try { await Ask("close", Length); }
                catch { await RemoveUnfinished(); throw; }
            }
            finally { _stream?.Dispose(); _directory.Dispose(); }
        }

        /// <summary>Gives the file up: nothing of what was written stays. Does nothing after <see cref="CloseAsync"/>.</summary>
        public async Task AbortAsync()
        {
            if (_ended) return;
            _ended = true;
            try
            {
                if (_worker == null) await _stream!.Abort();
                else try { await Ask("abort"); } catch { await RemoveUnfinished(); }
            }
            catch { /* it is given up */ }
            finally { _stream?.Dispose(); _directory.Dispose(); }
        }

        // A lock can stay for a moment after its handle is closed, or its worker has ended
        private static async Task Unlocked(Func<Task> run)
        {
            for (int tries = 0; ; tries++)
            {
                try { await run(); return; }
                catch (JSException e) when (e.Name is "NoModificationAllowedError" or "InvalidStateError" /* Safari */ && tries < 20) { await Task.Delay(50); }
            }
        }
        // the worker did not do it
        private async Task RemoveUnfinished()
        {
            if (_writing != null) try { await Unlocked(() => _directory.RemoveEntry(_writing)); } catch { /* not there any more */ }
        }

        /// <summary><see cref="AbortAsync"/>, not waited for, when <see cref="CloseAsync"/> was not called.</summary>
        public void Dispose() => _ = AbortAsync();
        /// <summary><see cref="AbortAsync"/> when <see cref="CloseAsync"/> was not called.</summary>
        public async ValueTask DisposeAsync() => await AbortAsync();

        /// <summary>
        /// Removes what pages that ended have left unfinished in <paramref name="directory"/>, of whatever name, and never what is being written, in this page or another one. Returns the bytes that were freed. Only writers in a worker leave
        /// such files; <c>createWritable()</c> does not.
        /// </summary>
        public static async Task<long> RemoveUnfinished(FileSystemDirectoryHandle directory)
        {
            ArgumentNullException.ThrowIfNull(directory);
            var path = await PathOf(directory);
            var worker = path == null ? null : GetWorker();
            if (worker == null) return 0;
            using var sweeper = new OPFSFileWriter(directory.JSRefCopy<FileSystemDirectoryHandle>(), "unfinished files", worker) { _ended = true };
            // an array alone would be taken for the arguments
            try { return (await sweeper.Ask("sweep", new object[] { path!.ToArray() })).Size; }
            finally { sweeper._directory.Dispose(); }
        }

        /// <summary>For tests: ends the worker in the middle of whatever it does, as a page that is closed does. Writers that use it fail; the next one starts another.</summary>
        public static void EndWorker() => StopWorker("The writer's worker was ended", false);

        private Task<(long Size, string? Name)> Ask(string op, params object[] rest) => AskAndTransfer(op, null, rest);
        private async Task<(long Size, string? Name)> AskAndTransfer(string op, object[]? transfer, params object[] rest)
        {
            if (!ReferenceEquals(_worker, s_worker)) throw new IOException($"{_name}: the worker that wrote it has ended");
            int id = ++s_ids;
            var done = new TaskCompletionSource<(long Size, string? Name)>();
            s_pending[id] = done;
            try
            {
                var message = new object[3 + rest.Length];
                message[0] = op; message[1] = _key; message[2] = id;
                rest.CopyTo(message, 3);
                if (transfer == null) _worker!.PostMessage(message); else _worker!.PostMessage(message, transfer);
                return await done.Task;
            }
            finally { s_pending.Remove(id); }
        }

        private static bool CanClone(FileSystemHandle handle)
        {
            try { using var copy = SpawnJSRuntime.Instance!.Call<FileSystemHandle, FileSystemHandle>("structuredClone", handle); return true; }
            catch (JSException) { return false; }
        }

        private static async Task<List<string>?> PathOf(FileSystemDirectoryHandle directory)
        {
            using var navigator = SpawnJSRuntime.Instance!.Get<Navigator>("navigator");
            using var storage = navigator.Storage;
            using var root = await storage.GetDirectory();
            return await root.Resolve(directory);           // null: outside the page's own file system
        }

        private static Worker? GetWorker()
        {
            if (s_worker != null || s_workerFailed || !SpawnJSRuntime.Instance!.Has("Worker")) return s_worker;
            try
            {
                s_worker = QuickWorker.CreateWorkersFromJS(WorkerScript, 1)[0];
                s_worker.OnMessage += OnMessage;
                s_worker.OnMessageError += OnMessageError;
                s_worker.OnError += OnError;
            }
            catch { StopWorker("The writer's worker could not start", true); }
            return s_worker;
        }

        private static void StopWorker(string why, bool failed)
        {
            s_workerFailed |= failed;
            var worker = s_worker;
            s_worker = null;
            if (worker != null) { worker.OnMessage -= OnMessage; worker.OnMessageError -= OnMessageError; worker.OnError -= OnError; worker.Terminate(); worker.Dispose(); }
            foreach (var done in new List<TaskCompletionSource<(long Size, string? Name)>>(s_pending.Values)) done.TrySetException(failed ? new NotSupportedException(why) : new IOException(why));
        }

        private static void OnMessage(MessageEvent message)
        {
            using var _ = message;
            if (message.JSRef!.Get<bool?>("data.lost") == true) { StopWorker("A message to the writer's worker was lost", false); return; }
            if (!s_pending.TryGetValue(message.JSRef!.Get<int>("data.id"), out var done)) return;
            var error = message.JSRef!.Get<string?>("data.error");
            if (error == null) done.TrySetResult((message.JSRef!.Get<long?>("data.size") ?? 0, message.JSRef!.Get<string?>("data.name")));
            else done.TrySetException(new IOException(error));
        }
        // Nobody knows whose message it was, and after a lost "close" the worker would hold its file until the page ends. So it ends, its locks go with it, and the next writer starts another
        private static void OnMessageError(MessageEvent message) { using var _ = message; StopWorker("An answer of the writer's worker was lost", false); }
        // the script catches what an operation throws, so this is a worker that did not start
        private static void OnError(Event error) { using var _ = error; StopWorker("The writer's worker could not start", true); }
    }
}
