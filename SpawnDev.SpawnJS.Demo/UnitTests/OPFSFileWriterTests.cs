using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SpawnDev.SpawnJS.JSObjects;
using SpawnDev.SpawnJS.Toolbox;

namespace SpawnDev.SpawnJS.Demo.UnitTests
{
    /// <summary><see cref="OPFSFileWriter"/> in both its ways: the bytes, when the name has them, and what stays when a writer ends in the middle.</summary>
    public static class OPFSFileWriterTests
    {
        static SpawnJSRuntime JS => SpawnJSRuntime.Instance!;

        static async Task InFolder(Func<FileSystemDirectoryHandle, Task> body)
        {
            using var navigator = JS.Get<Navigator>("navigator");
            using var storage = navigator.Storage;
            using var root = await storage.GetDirectory();
            string outer = $"filewriter-{Guid.NewGuid():N}";
            using var above = await root.GetDirectoryHandle(outer, true);
            using var folder = await above.GetDirectoryHandle("in it", true);
            try { await body(folder); }
            finally
            {
                for (int tries = 0; ; tries++)
                {
                    try { await root.RemoveEntry(outer, true); break; }
                    catch when (tries < 40) { await Task.Delay(50); }
                }
            }
        }

        static async Task<byte[]?> Read(FileSystemDirectoryHandle folder, string name)
        {
            try
            {
                using var handle = await folder.GetFileHandle(name);
                using var file = await handle.GetFile();
                using var buffer = await file.ArrayBuffer();
                return buffer.ReadBytes();
            }
            catch (JSException e) when (e.Name == "NotFoundError") { return null; }
        }
        static async Task<string> Names(FileSystemDirectoryHandle folder)
        {
            var names = new List<string>();
            foreach (var e in await folder.ValuesList()) { names.Add(e.Name); e.Dispose(); }
            names.Sort(StringComparer.Ordinal);
            return string.Join(",", names);
        }
        static async Task<Exception> Throws<T>(Func<Task> body, string what) where T : Exception
        {
            var run = body();
            if (await Task.WhenAny(run, Task.Delay(8000)) != run) throw new Exception($"{what}: no end after 8 s");
            try { await run; } catch (T e) { return e; }
            throw new Exception($"{what} did not throw");
        }
        static void Same(byte[]? got, byte[] want, string what)
        {
            if (got == null) throw new Exception($"{what}: there is no such file");
            if (!got.AsSpan().SequenceEqual(want)) throw new Exception($"{what}: {got.Length} bytes, {want.Length} expected{(got.Length == want.Length ? ", others" : "")}");
        }
        static byte[] Bytes(int n, int seed) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; }

        public static async Task Run(Func<string, Func<Task>, Task> testAsync)
        {
            foreach (bool worker in new[] { true, false })
            {
                string way = worker ? "in the worker" : "with createWritable";
                async Task InThisWay(Func<Task> body) { OPFSFileWriter.InWorker = worker; try { await body(); } finally { OPFSFileWriter.InWorker = null; } }

                await testAsync($"OPFSFileWriter {way}: pieces, parts of arrays, .NET bytes and any order give the file", () => InThisWay(() => InFolder(async folder =>
                {
                    var all = Bytes(300_000, 5);
                    using var whole = new Uint8Array(all);
                    await using var writer = await OPFSFileWriter.Create(folder, "a.part");
                    if (writer.UsesWorker != worker) throw new Exception($"uses the worker: {writer.UsesWorker}");
                    if (writer.Length != 0) throw new Exception($"{writer.Length} bytes at the start");
                    using (var part = whole.SubArray(100_000, 180_000)) await writer.Write(part, 100_000);                    // a hole before it, for now
                    await writer.Write(all.AsMemory(0, 100_000), 0);
                    using (var none = whole.SubArray(50, 50)) await writer.Write(none, 5);
                    var beside = Enumerable.Range(0, 12).Select(async i => { using var p = whole.SubArray(180_000 + i * 10_000, 190_000 + i * 10_000); await writer.Write(p, 180_000 + i * 10_000); }).ToArray();
                    await Task.WhenAll(beside);
                    if (writer.Length != all.Length) throw new Exception($"length {writer.Length}");
                    var early = await Read(folder, "a.part");
                    if (early is { Length: > 0 }) throw new Exception($"the name has {early.Length} bytes before the file is closed");
                    await writer.CloseAsync();
                    Same(await Read(folder, "a.part"), all, "the file");
                    if (await Names(folder) != "a.part") throw new Exception("left behind: " + await Names(folder));
                    if (whole.Length != all.Length || !whole.ReadBytes().AsSpan().SequenceEqual(all)) throw new Exception("the caller's array is not what it was");
                    await Throws<ObjectDisposedException>(() => writer.Write(all, 0), "a write after the end");
                })));

                await testAsync($"OPFSFileWriter {way}: a file keeps its bytes until the new ones are whole, and when they are given up", () => InThisWay(() => InFolder(async folder =>
                {
                    byte[] first = Bytes(5000, 6), second = Bytes(3000, 7);
                    await using (var w = await OPFSFileWriter.Create(folder, "b")) { await w.Write(first, 0); await w.CloseAsync(); }
                    await using (var w = await OPFSFileWriter.Create(folder, "b"))
                    {
                        await w.Write(second, 0);
                        Same(await Read(folder, "b"), first, "while the new one is written");
                    }       // given up
                    Same(await Read(folder, "b"), first, "after giving up");
                    if (await Names(folder) != "b") throw new Exception("left behind: " + await Names(folder));
                    await using (var w = await OPFSFileWriter.Create(folder, "b")) { await w.Write(second, 0); await w.CloseAsync(); }
                    Same(await Read(folder, "b"), second, "after the second");
                    await using (var w = await OPFSFileWriter.Create(folder, "b", goOn: !worker))      // going on: with createWritable from the file itself
                    {
                        if (!worker) { if (w.Length != second.Length) throw new Exception($"goes on at {w.Length}"); await w.Write(first, w.Length); }
                        else await w.Write(first, 0);
                        await w.CloseAsync();
                    }
                    Same(await Read(folder, "b"), worker ? first : second.Concat(first).ToArray(), "after the third");
                })));
            }

            await testAsync("OPFSFileWriter: a page that ends in the middle leaves no short file under the name; the next writer goes on or starts over", async () =>
            {
                OPFSFileWriter.InWorker = true;
                try
                {
                    await InFolder(async folder =>
                    {
                        var all = Bytes(90_000, 8);
                        foreach (bool goOn in new[] { true, false })
                        {
                            var w = await OPFSFileWriter.Create(folder, "c");
                            await w.Write(all.AsMemory(0, 40_000), 0);
                            OPFSFileWriter.EndWorker();
                            // the page is gone: nobody gives the writer up
                            if (await Names(folder) != "c" + OPFSFileWriter.Ending) throw new Exception("there is: " + await Names(folder));
                            OPFSFileWriter? next = null;
                            for (int tries = 0; next == null; tries++)      // the lock of the ended worker goes a moment later
                            {
                                try { next = await OPFSFileWriter.Create(folder, "c", goOn); }
                                catch (IOException) when (tries < 40) { await Task.Delay(50); }
                            }
                            if (next.Length != (goOn ? 40_000 : 0)) throw new Exception($"going on {goOn}: {next.Length} bytes");
                            await next.Write(all.AsMemory((int)next.Length), next.Length);
                            await next.CloseAsync();
                            Same(await Read(folder, "c"), all, $"going on {goOn}");
                            if (await Names(folder) != "c") throw new Exception("left behind: " + await Names(folder));
                            await folder.RemoveEntry("c");
                        }
                    });
                }
                finally { OPFSFileWriter.InWorker = null; }
            });

            await testAsync("OPFSFileWriter: one writer for a file at a time, and nothing waits forever for a worker", async () =>
            {
                OPFSFileWriter.InWorker = true;
                try
                {
                    await InFolder(async folder =>
                    {
                        var all = Bytes(20_000, 9);
                        await using (var w = await OPFSFileWriter.Create(folder, "d"))
                        {
                            await w.Write(all, 0);
                            await Throws<IOException>(() => OPFSFileWriter.Create(folder, "d"), "a second writer for the same file");
                            await using (var other = await OPFSFileWriter.Create(folder, "e")) { await other.Write(all, 0); await other.CloseAsync(); }       // another file is free
                            await w.CloseAsync();
                        }
                        Same(await Read(folder, "d"), all, "the first writer's file");
                        // the worker ends while a write is on its way
                        var late = await OPFSFileWriter.Create(folder, "f");
                        var write = late.Write(all, 0);
                        OPFSFileWriter.EndWorker();
                        await Throws<IOException>(() => write, "a write whose worker ended");
                        await Throws<IOException>(() => late.CloseAsync(), "closing after that");
                        // a message that cannot be read ends the worker, and its locks with it: the next writer of the same name is free. Each kind of message once
                        foreach (var lost in new[] { "write", "close", "abort" })
                        {
                            var w = await OPFSFileWriter.Create(folder, "g");
                            if (lost != "write") await w.Write(all, 0);
                            JS.CallVoid("eval", "(() => { const p = Worker.prototype, send = p.postMessage; p.postMessage = function (m, ...t) { if (m[0] !== '" + lost + "') return send.call(this, m, ...t); p.postMessage = send; this.dispatchEvent(new MessageEvent('messageerror')); }; })()");
                            if (lost == "write") { await Throws<IOException>(() => w.Write(all, 0), "a write whose message was lost"); await Throws<IOException>(() => w.CloseAsync(), "closing after it"); }
                            else if (lost == "close") await Throws<IOException>(() => w.CloseAsync(), "a close whose message was lost");
                            else await w.AbortAsync();
                            if (await Names(folder) != "d,e") throw new Exception($"after a lost {lost}: {await Names(folder)}");
                            await using var next = await OPFSFileWriter.Create(folder, "g");
                            await next.Write(all, 0);
                            await next.CloseAsync();
                            Same(await Read(folder, "g"), all, $"the next writer after a lost {lost}");
                            await folder.RemoveEntry("g");
                        }
                    });
                }
                finally { OPFSFileWriter.InWorker = null; }
            });

            // A full disk: a write that fails, or writes less than it was given. The file must not get its name, whatever is written afterwards
            foreach (var (way, worker, fault) in new[] { ("in the worker, too few bytes", true, "return write.call(this, d.subarray(0, 100), o)"), ("in the worker, an error", true, "throw new DOMException('no room', 'QuotaExceededError')"), ("with createWritable", false, "") })
                await testAsync($"OPFSFileWriter {way}: after a failed write the file is given up, not closed", async () =>
                {
                    OPFSFileWriter.InWorker = worker;
                    OPFSFileWriter.EndWorker();        // the next one starts with the fault in it
                    JS.CallVoid("eval", worker
                        ? "(() => { const B = self.Blob; self.Blob = new Proxy(B, { construct(t, [parts, o]) { if (typeof parts?.[0] === 'string' && parts[0].includes('createSyncAccessHandle')) parts = [`{ const p = FileSystemSyncAccessHandle.prototype, write = p.write; let n = 0; p.write = function (d, o) { if (++n === 2) { " + fault + "; } return write.call(this, d, o); }; }\n`, ...parts]; return new t(parts, o); } }); self.__wholeAgain = () => { self.Blob = B; delete self.__wholeAgain; }; })()"
                        : "(() => { const p = FileSystemWritableFileStream.prototype, write = p.write; let n = 0; p.write = function (d) { return ++n === 2 ? Promise.reject(new DOMException('no room', 'QuotaExceededError')) : write.call(this, d); }; self.__wholeAgain = () => { p.write = write; delete self.__wholeAgain; }; })()");
                    try
                    {
                        await InFolder(async folder =>
                        {
                            var all = Bytes(30_000, 11);
                            var w = await OPFSFileWriter.Create(folder, "full");
                            await w.Write(all.AsMemory(0, 10_000), 0);
                            var first = await Throws<Exception>(() => w.Write(all.AsMemory(10_000, 10_000), 10_000), "the write that fails");
                            await w.Write(all.AsMemory(20_000, 10_000), 20_000);       // there was room again
                            var closing = await Throws<IOException>(() => w.CloseAsync(), "closing a file with a hole");
                            if (!closing.Message.Contains(first.Message)) throw new Exception($"it does not say why: {closing.Message}");
                            if (await Read(folder, "full") is { Length: > 0 } got) throw new Exception($"the name has {got.Length} bytes");
                            if ((await Names(folder)).Contains(OPFSFileWriter.Ending)) throw new Exception("left behind: " + await Names(folder));
                        });
                    }
                    finally { JS.CallVoid("__wholeAgain"); OPFSFileWriter.EndWorker(); OPFSFileWriter.InWorker = null; }
                });

            await testAsync("OPFSFileWriter asks the browser: createWritable where a handle can be cloned, else the worker", async () =>
            {
                await InFolder(async folder =>
                {
                    OPFSFileWriter.InWorker = null;
                    try
                    {
                        bool clones = true; try { JS.CallVoid("structuredClone", folder); } catch { clones = false; }      // not in Safari
                        await using (var w = await OPFSFileWriter.Create(folder, "h")) if (w.UsesWorker == clones) throw new Exception($"this browser clones handles: {clones}, the writer uses the worker: {w.UsesWorker}");
                        OPFSFileWriter.InWorker = null;
                        JS.CallVoid("eval", "(() => { const clone = self.structuredClone; self.structuredClone = (x, ...t) => { if (x instanceof FileSystemHandle) throw new DOMException('The object can not be cloned.', 'DataCloneError'); return clone(x, ...t); }; self.__cloneAsBefore = () => { self.structuredClone = clone; delete self.__cloneAsBefore; }; })()");
                        try { await using var w = await OPFSFileWriter.Create(folder, "i"); if (!w.UsesWorker) throw new Exception("the browser refuses to clone a handle, and the writer did not notice"); }
                        finally { JS.CallVoid("__cloneAsBefore"); }
                    }
                    finally { OPFSFileWriter.InWorker = null; }
                });
            });

            await testAsync("OPFSFileWriter report: 128 MB in pieces of 1 MB, both ways", async () =>
            {
                var line = "";
                foreach (bool worker in new[] { true, false, true, false })
                {
                    OPFSFileWriter.InWorker = worker;
                    try
                    {
                        await InFolder(async folder =>
                        {
                            using var piece = new Uint8Array(Bytes(1 << 20, 10));
                            var sw = Stopwatch.StartNew();
                            await using var w = await OPFSFileWriter.Create(folder, "big");
                            for (int i = 0; i < 128; i++) await w.Write(piece, (long)i << 20);
                            double written = sw.Elapsed.TotalMilliseconds;
                            await w.CloseAsync();
                            line += $" {(worker ? "worker" : "createWritable")} {written:F0} + {sw.Elapsed.TotalMilliseconds - written:F0} ms;";
                        });
                    }
                    finally { OPFSFileWriter.InWorker = null; }
                }
                Console.WriteLine($"[report] OPFSFileWriter, 128 MB in pieces of 1 MB, writing + closing:{line}");
            });
        }
    }
}
