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
    /// Writing in place means that a page that ends in the middle leaves a part of the file. So the worker writes under the name with <see cref="Ending"/> added, and the file is renamed at the end. What a page has left there is
    /// overwritten or continued by the next writer of the same name (<see cref="Create"/>); who never writes that name again has to remove it.
    /// </remarks>
    public sealed class OPFSFileWriter : IAsyncDisposable, IDisposable
    {
        /// <summary>What is added to a file's name while it is written in the worker.</summary>
        public const string Ending = ".writing";

        // The page's messages: [ 'open', writer, id, path of the directory, name, go on ], [ 'write', writer, id, position, bytes ], [ 'close', writer, id ], [ 'abort', writer, id ].
        // Answers { id, size, error }; one for each message, in any order. { lost: true }: a message came that could not be read.
        // Files are opened by path, because Safari does not send handles to a worker.
        internal const string WorkerScript = """
            const files = new Map();
            const openFile = async (path, name, goOn) => {
                let dir = await navigator.storage.getDirectory();
                for (const part of path) dir = await dir.getDirectoryHandle(part);
                const handle = await (await dir.getFileHandle(name, { create: true })).createSyncAccessHandle();
                try { if (!goOn) await handle.truncate(0); return { dir, name, handle, size: await handle.getSize() }; }
                catch (e) { handle.close(); throw e; }
            };
            self.onmessage = async ({ data: [op, key, id, a, b, c] }) => {
                try {
                    if (op === 'open') {
                        const opening = openFile(a, b, c);
                        files.set(key, opening);
                        opening.catch(() => files.delete(key));
                        postMessage({ id, size: (await opening).size });
                        return;
                    }
                    const opening = files.get(key);
                    if (!opening) throw new Error('the file is closed');
                    if (op !== 'write') files.delete(key);
                    const file = await opening;
                    if (op === 'write') {
                        const wrote = file.handle.write(b, { at: a });
                        if (wrote !== b.length) throw new Error(`${wrote} of ${b.length} bytes were written`);
                    } else if (op === 'close') {
                        try { await file.handle.flush(); } finally { await file.handle.close(); }
                    } else {
                        await file.handle.close();
                        await file.dir.removeEntry(file.name);
                    }
                    postMessage({ id });
                } catch (e) { postMessage({ id, error: `${e.name}: ${e.message}` }); }
            };
            self.onmessageerror = () => postMessage({ lost: true });
            """;

        private static Worker? s_worker;
        private static bool s_workerFailed;
        private static int s_ids;
        private static readonly Dictionary<int, TaskCompletionSource<long>> s_pending = new();

        private readonly FileSystemDirectoryHandle _directory;      // a reference of its own
        private readonly string _name;
        private readonly int _key = ++s_ids;
        private readonly Worker? _worker;                           // null: createWritable
        private FileSystemWritableFileStream? _stream;
        private bool _ended;

        /// <summary>
        /// Whether files are written through a worker. Null (the default) asks the browser once: true where it refuses to clone a file handle, which is WebKit today, else false. Chrome and Firefox lose nothing that way: their
        /// <c>createWritable()</c> cleans up after itself. Set it for tests or to compare.
        /// </summary>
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
        /// <exception cref="IOException">Another writer, in this page or another one, is writing the file.</exception>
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
                            writer.Length = await writer.Ask("open", path!.ToArray(), name + Ending, goOn);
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

        /// <summary>Writes <paramref name="data"/> at <paramref name="position"/>. Calls may overlap. The array stays the caller's and is not changed; a view is written as the bytes it covers.</summary>
        public async Task Write(Uint8Array data, long position)
        {
            ArgumentNullException.ThrowIfNull(data);
            ArgumentOutOfRangeException.ThrowIfNegative(position);
            ObjectDisposedException.ThrowIf(_ended, this);
            long length = data.Length;
            if (length == 0) return;
            if (_worker == null) await _stream!.Write(new FileSystemWriteOptions { Type = "write", Data = data, Position = position });
            else
            {
                using var copy = data.Slice();              // sending a view would copy the whole buffer under it
                using var buffer = copy.Buffer;
                await AskAndTransfer("write", new object[] { buffer }, position, copy);
            }
            Length = Math.Max(Length, position + length);
        }

        /// <summary>Writes bytes of .NET's memory at <paramref name="position"/>.</summary>
        public async Task Write(ReadOnlyMemory<byte> data, long position)
        {
            using var bytes = new Uint8Array(data.ToArray());
            await Write(bytes, position);
        }

        /// <summary>Ends the file: from now on its name has these bytes. Writes that still run have to be awaited before.</summary>
        /// <exception cref="IOException">The bytes could not be committed. The name has what it had before.</exception>
        public async Task CloseAsync()
        {
            ObjectDisposedException.ThrowIf(_ended, this);
            _ended = true;
            try
            {
                if (_worker == null) { await _stream!.Close(); return; }
                await Ask("close");
                using var written = await _directory.GetFileHandle(_name + Ending);
                for (int tries = 0; ; tries++)
                {
                    // both arguments: Safari has no other form. A file of that name is replaced. A lock can stay for a moment after its handle is closed
                    try { await written.Move(_directory, _name); break; }
                    catch (JSException e) when (e.Name == "NoModificationAllowedError" && tries < 20) { await Task.Delay(50); }
                    catch (JSException e) { throw new IOException($"{_name} was written, but could not get its name: {e.Message}", e); }
                }
            }
            finally { _stream?.Dispose(); _directory.Dispose(); }
        }

        /// <summary>Gives the file up: nothing of what was written stays. Does nothing after <see cref="CloseAsync"/>.</summary>
        public async Task AbortAsync()
        {
            if (_ended) return;
            _ended = true;
            try { if (_worker == null) await _stream!.Abort(); else await Ask("abort"); }
            catch { /* it is given up */ }
            finally { _stream?.Dispose(); _directory.Dispose(); }
        }

        /// <summary><see cref="AbortAsync"/>, not waited for, when <see cref="CloseAsync"/> was not called.</summary>
        public void Dispose() => _ = AbortAsync();
        /// <summary><see cref="AbortAsync"/> when <see cref="CloseAsync"/> was not called.</summary>
        public async ValueTask DisposeAsync() => await AbortAsync();

        /// <summary>For tests: ends the worker in the middle of whatever it does, as a page that is closed does. Writers that use it fail; the next one starts another.</summary>
        public static void EndWorker() => StopWorker("The writer's worker was ended", false);

        private Task<long> Ask(string op, params object[] rest) => AskAndTransfer(op, null, rest);
        private async Task<long> AskAndTransfer(string op, object[]? transfer, params object[] rest)
        {
            if (!ReferenceEquals(_worker, s_worker)) throw new IOException($"{_name}: the worker that wrote it has ended");
            int id = ++s_ids;
            var done = new TaskCompletionSource<long>();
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
            catch (Exception) { return false; }      // a call that is not awaited throws .NET's own JSException, not the one of SpawnJS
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
            FailAll(() => failed ? new NotSupportedException(why) : new IOException(why));
        }
        private static void FailAll(Func<Exception> error)
        {
            foreach (var done in new List<TaskCompletionSource<long>>(s_pending.Values)) done.TrySetException(error());
        }

        private static void OnMessage(MessageEvent message)
        {
            using var _ = message;
            if (message.JSRef!.Get<bool?>("data.lost") == true) { FailAll(() => new IOException("A message to the writer's worker was lost")); return; }
            if (!s_pending.TryGetValue(message.JSRef!.Get<int>("data.id"), out var done)) return;
            var error = message.JSRef!.Get<string?>("data.error");
            if (error == null) done.TrySetResult(message.JSRef!.Get<long?>("data.size") ?? 0);
            else done.TrySetException(new IOException(error));
        }
        // nobody knows whose answer it was: better all fail than one waits forever
        private static void OnMessageError(MessageEvent message) { using var _ = message; FailAll(() => new IOException("An answer of the writer's worker was lost")); }
        // the script catches what an operation throws, so this is a worker that did not start
        private static void OnError(Event error) { using var _ = error; StopWorker("The writer's worker could not start", true); }
    }
}
