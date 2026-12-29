using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using SpawnDev.SpawnJS.JSObjects;
using SpawnDev.SpawnJS.Toolbox;

namespace SpawnDev.SpawnJS.Demo.UnitTests
{
    /// <summary><see cref="OPFSRangeReader"/> against real OPFS files: both ways to read, the lock's life, and what must throw.</summary>
    public static class OPFSRangeReaderTests
    {
        static SpawnJSRuntime JS => SpawnJSRuntime.Instance!;

        // Files of these sizes with known bytes, removed afterwards (the reader's locks go a moment after its Dispose)
        static async Task WithFiles(int[] sizes, Func<FileSystemDirectoryHandle, List<FileSystemFileHandle>, byte[], Task> body)
        {
            using var navigator = JS.Get<Navigator>("navigator");
            using var storage = navigator.Storage;
            using var root = await storage.GetDirectory();
            string dir = $"rangereader-{Guid.NewGuid():N}";
            using var folder = await root.GetDirectoryHandle(dir, true);
            var files = new List<FileSystemFileHandle>();
            int total = 0; foreach (var n in sizes) total += n;
            // eight bytes at a time: a seeded Random fills byte by byte, seconds for 64 MB in the interpreter
            var all = new byte[(total + 7) / 8 * 8];
            var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(all.AsSpan());
            ulong x = 72;
            for (int i = 0; i < words.Length; i++) { x = x * 6364136223846793005 + 1442695040888963407; words[i] = x ^ (x >> 31); }
            System.Array.Resize(ref all, total);
            try
            {
                int at = 0;
                for (int i = 0; i < sizes.Length; i++)
                {
                    var file = await folder.GetFileHandle($"{i}.part", true);
                    files.Add(file);
                    using var writable = await file.CreateWritable();
                    await writable.Write(all.AsSpan(at, sizes[i]).ToArray());
                    await writable.Close();
                    at += sizes[i];
                }
                await body(folder, files, all);
            }
            finally
            {
                foreach (var f in files) f.Dispose();
                for (int tries = 0; ; tries++)
                {
                    try { await root.RemoveEntry(dir, true); break; }
                    catch when (tries < 20) { await Task.Delay(50); }
                }
            }
        }

        // A file changed under the reader: an error, or the bytes it had when the reader was made, never others. Chrome and Firefox refuse to read an old File; Safari reads other bytes, so the reader has to look itself
        static async Task NeverWrong(OPFSRangeReader reader, byte[] all, long[] offsets, int count, bool shared, string what)
        {
            Uint8Array got;
            try { got = await reader.ReadRangesAsync(offsets, count, shared); } catch (Exception) { return; }
            using (got)
            {
                var bytes = got.ReadBytes();
                if (bytes.Length != offsets.Length * count) throw new Exception($"{what}: {bytes.Length} bytes for {offsets.Length * count}, and no error");
                for (int r = 0; r < offsets.Length; r++)
                    if (!bytes.AsSpan(r * count, count).SequenceEqual(all.AsSpan((int)offsets[r], count))) throw new Exception($"{what}: WRONG BYTES in range {r}, and no error");
            }
            Console.WriteLine($"[report] {what}: gave the bytes from before the change");
        }

        static async Task Check(OPFSRangeReader reader, byte[] all, long[] offsets, int[]? counts, int each, string what, bool? shared = null)
        {
            using var got = shared is bool s ? (counts == null ? await reader.ReadRangesAsync(offsets, each, s) : await reader.ReadRangesAsync(offsets, counts, s))
                : counts == null ? await reader.ReadRangesAsync(offsets, each) : await reader.ReadRangesAsync(offsets, counts);
            Compare(got, all, offsets, counts, each, what);
            if (shared is bool wanted && got.Length > 0 && IsShared(got) != (wanted && reader.CanShare)) throw new Exception($"{what}: shared {wanted}, CanShare {reader.CanShare}, the result is {(IsShared(got) ? "" : "not ")}shared");
        }

        static bool IsShared(Uint8Array array) => array.JSRef!.Get<string>("buffer.constructor.name") == "SharedArrayBuffer";

        static void Compare(Uint8Array got, byte[] all, long[] offsets, int[]? counts, int each, string what)
        {
            var bytes = got.ReadBytes();
            int pos = 0;
            for (int i = 0; i < offsets.Length; i++)
            {
                int n = counts == null ? each : counts[i];
                if (!bytes.AsSpan(pos, n).SequenceEqual(all.AsSpan((int)offsets[i], n))) throw new Exception($"{what}: range {i} ({n} bytes at {offsets[i]}) is wrong");
                pos += n;
            }
            if (pos != bytes.Length) throw new Exception($"{what}: {bytes.Length} bytes, expected {pos}");
        }

        static async Task Throws<T>(Func<Task> action, string what) where T : Exception
        {
            try { await action(); } catch (T) { return; }
            throw new Exception($"{what} did not throw {typeof(T).Name}");
        }

        /// <summary>Registers this group's cases with the harness's async test wrapper.</summary>
        /// <param name="testAsync">The suite's TestAsync(name, body) helper.</param>
        public static async Task Run(Func<string, Func<Task>, Task> testAsync)
        {
            foreach (bool sync in new[] { true, false })
            {
                await testAsync($"OPFSRangeReader reads ranges across files, {(sync ? "sync handles in a worker" : "blob slices")}", async () =>
                {
                    bool was = OPFSRangeReader.SyncAccessEnabled;
                    OPFSRangeReader.SyncAccessEnabled = sync;
                    try
                    {
                        await WithFiles(new[] { 1000, 0, 777, 1, 4096, 72 }, async (_, files, all) =>
                        {
                            using var reader = await OPFSRangeReader.Open(files);
                            if (reader.Length != all.Length) throw new Exception($"Length {reader.Length}, expected {all.Length}");
                            var rnd = new Random(1587);
                            for (int t = 0; t < 40; t++)
                            {
                                int n = 1 + rnd.Next(40), each = rnd.Next(1, 100);
                                var counts = t % 2 == 0 ? null : new int[n];
                                var offsets = new long[n];
                                for (int i = 0; i < n; i++)
                                {
                                    if (counts != null) counts[i] = rnd.Next(3) > 0 ? rnd.Next(90) : rnd.Next(3000);
                                    offsets[i] = rnd.Next(all.Length - (counts == null ? each : counts[i]) + 1);
                                }
                                await Check(reader, all, offsets, counts, each, $"round {t}");
                            }
                            var overlapping = new List<Task>();
                            for (int k = 0; k < 20; k++) overlapping.Add(Check(reader, all, new long[] { k * 200, 900, 1776, all.Length - 88 }, null, 88, $"overlapping call {k}"));
                            await Task.WhenAll(overlapping);
                            await Check(reader, all, new long[] { 0, all.Length }, new[] { all.Length, 0 }, 0, "everything, and nothing at the end");
                            await Check(reader, all, System.Array.Empty<long>(), null, 72, "no ranges");
                            await Throws<ArgumentOutOfRangeException>(() => reader.ReadRangesAsync(new long[] { 0, all.Length - 71 }, 72), "a range past the end");
                            await Throws<ArgumentOutOfRangeException>(() => reader.ReadRangesAsync(new long[] { -1 }, 72), "a negative offset");
                            if (reader.UsesSyncAccess != sync) throw new Exception($"UsesSyncAccess {reader.UsesSyncAccess}, expected {sync}: this case did not test what it names");
                            var running = reader.ReadRangesAsync(new long[] { 0 }, 72);
                            reader.Dispose();
                            await Throws<ObjectDisposedException>(() => running, "a read running at Dispose");
                            await Throws<ObjectDisposedException>(() => reader.ReadRangesAsync(new long[] { 0 }, 72), "a read after Dispose");
                        });
                    }
                    finally { OPFSRangeReader.SyncAccessEnabled = was; }
                });
            }

            await testAsync("OPFSRangeReader with 1, 3 and 16 workers, one file and many", async () =>
            {
                int was = OPFSRangeReader.WorkerCount;
                try
                {
                    foreach (var sizes in new[] { new[] { 20000 }, new[] { 900, 0, 1100, 70, 3000, 1, 2500, 800, 4000, 333, 72, 5000, 640, 10, 77, 1234, 4321, 9, 600, 700 } })
                    {
                        foreach (int workers in new[] { 1, 3, 16 })
                        {
                            OPFSRangeReader.WorkerCount = workers;
                            await WithFiles(sizes, async (_, files, all) =>
                            {
                                using var reader = await OPFSRangeReader.Open(files);
                                var rnd = new Random(workers);
                                var calls = new List<Task>();
                                for (int t = 0; t < 12; t++)
                                {
                                    var offsets = new long[1 + rnd.Next(200)];
                                    for (int i = 0; i < offsets.Length; i++) offsets[i] = rnd.Next(all.Length - 71);
                                    calls.Add(Check(reader, all, offsets, null, 72, $"{workers} workers, {sizes.Length} files, call {t}"));
                                    if (t % 3 == 0) await Task.WhenAll(calls);
                                }
                                await Task.WhenAll(calls);
                                if (!reader.UsesSyncAccess) throw new Exception($"{workers} workers, {sizes.Length} files: fell back to slices");
                            });
                        }
                    }
                    await Throws<ArgumentOutOfRangeException>(() => { OPFSRangeReader.WorkerCount = 0; return Task.CompletedTask; }, "no workers");
                }
                finally { OPFSRangeReader.WorkerCount = was; }
            });

            // the runner's default page has no SharedArrayBuffer: there every one of these reads has to give an ordinary array. With --persistent it has one, and they are shared: the [report] line says which way ran
            foreach (bool alone in new[] { false, true })
                await testAsync($"OPFSRangeReader into shared memory gives the bytes of the ordinary way{(alone ? ", a file open in one worker only" : "")}", async () =>
                {
                    int was = OPFSRangeReader.WorkerCount;
                    OPFSRangeReader.ReadOnlyHandlesEnabled = !alone;
                    try
                    {
                        foreach (var sizes in new[] { new[] { 30000 }, new[] { 1000, 0, 777, 1, 4096, 72 }, new[] { 900, 0, 1100, 70, 3000, 1, 2500, 800, 4000, 333, 72, 5000, 640, 10, 77, 1234, 4321, 9, 600, 700 } })
                            foreach (int workers in new[] { 1, 3, 16 })
                            {
                                OPFSRangeReader.WorkerCount = workers;
                                string what = $"{sizes.Length} file(s), {workers} worker(s)";
                                await WithFiles(sizes, async (_, files, all) =>
                                {
                                    using var reader = await OPFSRangeReader.Open(files);
                                    if (reader.CanShare != JS.Has("SharedArrayBuffer")) throw new Exception($"CanShare {reader.CanShare} where SharedArrayBuffer is {(JS.Has("SharedArrayBuffer") ? "" : "not ")}there");
                                    if (workers == 1 && sizes.Length == 1) Console.WriteLine($"[report] OPFSRangeReader into shared memory: the {(reader.CanShare ? "SHARED" : "ordinary")} way runs here");
                                    var rnd = new Random(workers + sizes.Length);
                                    // one call kept while others run: nothing may write to it later
                                    var keptAt = new long[] { 5, all.Length - 500, 300 };
                                    using var kept = await reader.ReadRangesAsync(keptAt, 500, true);
                                    var calls = new List<Task>();
                                    for (int t = 0; t < 16; t++)
                                    {
                                        int n = 1 + rnd.Next(t % 4 == 0 ? 120 : 12), each = rnd.Next(1, 400);
                                        var counts = t % 2 == 0 ? null : new int[n];
                                        var offsets = new long[n];
                                        for (int i = 0; i < n; i++)
                                        {
                                            if (counts != null) counts[i] = rnd.Next(4) == 0 ? 0 : rnd.Next(3000);
                                            offsets[i] = rnd.Next(all.Length - (counts == null ? each : counts[i]) + 1);
                                        }
                                        calls.Add(Check(reader, all, offsets, counts, each, $"{what}, call {t}", t % 5 != 4));      // now and then the ordinary way between them
                                        if (t % 6 == 5) await Task.WhenAll(calls);
                                    }
                                    await Task.WhenAll(calls);
                                    // to the end of a file, over the border into the next, a range of nothing first, last and alone
                                    long border = sizes[0];
                                    await Check(reader, all, new[] { border - 100, border - 1, all.Length, 0 }, new[] { 100, all.Length > border ? 2 : 1, 0, all.Length }, 0, $"{what}, borders", true);
                                    await Check(reader, all, new[] { border }, new[] { 0 }, 0, $"{what}, a range of nothing", true);
                                    await Check(reader, all, System.Array.Empty<long>(), null, 72, $"{what}, no ranges", true);
                                    await Throws<ArgumentOutOfRangeException>(() => reader.ReadRangesAsync(new long[] { 0, all.Length - 71 }, 72, true), "a range past the end");
                                    Compare(kept, all, keptAt, null, 500, $"{what}, an earlier result after all the others");
                                    if (!reader.UsesSyncAccess) throw new Exception($"{what}: fell back to slices");
                                });
                            }
                    }
                    finally { OPFSRangeReader.WorkerCount = was; OPFSRangeReader.ReadOnlyHandlesEnabled = true; }
                });

            // for who reads much: one piece of shared memory for all reads (needs --persistent, the runner's default page has no SharedArrayBuffer)
            foreach (bool alone in new[] { false, true })
                await testAsync($"OPFSRangeReader reads into the same shared memory again and again{(alone ? ", a file open in one worker only" : "")}", async () =>
                {
                    if (!JS.Has("SharedArrayBuffer")) { Console.WriteLine("[report] OPFSRangeReader into the caller's shared memory: no SharedArrayBuffer here, nothing tested"); return; }
                    int was = OPFSRangeReader.WorkerCount;
                    OPFSRangeReader.ReadOnlyHandlesEnabled = !alone;
                    try
                    {
                        foreach (int workers in new[] { 1, 3, 16 })
                        {
                            OPFSRangeReader.WorkerCount = workers;
                            await WithFiles(new[] { 900, 0, 1100, 70, 3000, 1, 2500, 800, 4000, 333, 72, 5000 }, async (_, files, all) =>
                            {
                                using var reader = await OPFSRangeReader.Open(files);
                                const int Size = 60000;
                                using var first = new SharedArrayBuffer(Size); using var second = new SharedArrayBuffer(Size);
                                using var firstAll = new Uint8Array(first); using var secondAll = new Uint8Array(second);
                                var rnd = new Random(workers);
                                async Task Read(SharedArrayBuffer into, Uint8Array whole, string what)
                                {
                                    int n = 1 + rnd.Next(12); var counts = new int[n]; var offsets = new long[n]; int total = 0;
                                    for (int i = 0; i < n; i++) { counts[i] = rnd.Next(4) == 0 ? 0 : rnd.Next(3000); offsets[i] = rnd.Next(all.Length - counts[i] + 1); total += counts[i]; }
                                    byte mark = (byte)rnd.Next(1, 255); whole.FillVoid(mark);
                                    using var got = await reader.ReadRangesAsync(offsets, counts, into);
                                    Compare(got, all, offsets, counts, 0, what);
                                    var there = whole.ReadBytes();
                                    if (total > 0 && !there.AsSpan(0, total).SequenceEqual(got.ReadBytes())) throw new Exception($"{what}: the result is not in the memory that was given");
                                    if (there.AsSpan(total).IndexOfAnyExcept(mark) is >= 0 and var at) throw new Exception($"{what}: byte {total + at} behind the {total} that were read was written");
                                }
                                for (int t = 0; t < 12; t++) await Read(first, firstAll, $"{workers} worker(s), read {t}");
                                for (int t = 0; t < 6; t++) await Task.WhenAll(Read(first, firstAll, $"{workers} worker(s), pair {t}, first"), Read(second, secondAll, $"{workers} worker(s), pair {t}, second"));
                                // as large as the memory, and one byte more
                                var full = new long[] { 0, 0, 0, 0 }; int quarter = Size / 4;
                                using (var got = await reader.ReadRangesAsync(full, new[] { quarter, quarter, quarter, quarter }, first)) Compare(got, all, full, null, quarter, $"{workers} worker(s), full");
                                await Throws<ArgumentException>(() => reader.ReadRangesAsync(full, new[] { quarter, quarter, quarter, quarter + 1 }, first), "one byte too much");
                                await Throws<ArgumentOutOfRangeException>(() => reader.ReadRangesAsync(new long[] { all.Length - 71 }, new[] { 72 }, first), "a range past the end");
                                if (!reader.UsesSyncAccess) throw new Exception($"{workers} worker(s): fell back to slices");
                            });
                        }
                    }
                    finally { OPFSRangeReader.WorkerCount = was; OPFSRangeReader.ReadOnlyHandlesEnabled = true; }
                });

            await testAsync("OPFSRangeReader starts in any file where a handle locks its file for everyone", async () =>
            {
                // as in Safari and Firefox, which know no read-only handles: a file is open in the one worker it belongs to, also when the first range a reader ever gets lies in another worker's file (Data, 2026-12-23)
                OPFSRangeReader.ReadOnlyHandlesEnabled = false;
                try
                {
                    var sizes = new int[24]; for (int i = 0; i < sizes.Length; i++) sizes[i] = 700 + 13 * i;
                    await WithFiles(sizes, async (_, files, all) =>
                    {
                        foreach (int first in new[] { 1, 3, 7, 8, 11, 23, 0 })
                            foreach (bool shared in new[] { true, false })
                            {
                                long at = 0; for (int i = 0; i < first; i++) at += sizes[i];
                                using (var reader = await OPFSRangeReader.Open(files))
                                {
                                    string what = $"first range in file {first}, shared {shared}";
                                    await Check(reader, all, new[] { at + 5, 0, all.Length - 300, at + 100, 9000 }, null, 300, what, shared);
                                    await Check(reader, all, new[] { 4000L, at, 12000 }, new[] { 2500, 600, 1800 }, 0, what + ", then others", shared);
                                    if (!reader.UsesSyncAccess) throw new Exception($"{what}: fell back to slices");
                                }
                                // its locks go a moment after Dispose, and the next reader wants the same files
                                foreach (int f in new[] { 0, first, 23 })
                                    for (int tries = 0; ; tries++)
                                    {
                                        try { using var w = await files[f].CreateWritable(); await w.Abort(); break; }
                                        catch when (tries < 40) { await Task.Delay(25); }
                                    }
                            }
                    });
                }
                finally { OPFSRangeReader.ReadOnlyHandlesEnabled = true; }
            });

            await testAsync("OPFSRangeReader into shared memory fails as a whole when one worker cannot read its part", async () =>
            {
                foreach (int bad in new[] { 0, 1, 5 })      // also a file of the first worker, which reads for itself
                    await WithFiles(new[] { 9000, 9000, 9000, 9000, 9000, 9000 }, async (_, files, all) =>
                    {
                        using var reader = await OPFSRangeReader.Open(files);
                        using (var w = await files[bad].CreateWritable()) { await w.Write(new byte[10]); await w.Close(); }      // shorter than when the reader looked
                        var offsets = new long[24]; for (int i = 0; i < offsets.Length; i++) offsets[i] = i * 9000L / 4 + 50;
                        var read = NeverWrong(reader, all, offsets, 2000, true, $"file {bad} changed, a read over all files");
                        if (await Task.WhenAny(read, Task.Delay(10000)) != read) throw new Exception($"file {bad} changed: the read does not end");
                        await read;
                    });
            });

            await testAsync("OPFSRangeReader into shared memory falls back to slices when a writer holds a file", async () =>
            {
                await WithFiles(new[] { 5000, 5000 }, async (_, files, all) =>
                {
                    using var reader = await OPFSRangeReader.Open(files);
                    using var writable = await files[1].CreateWritable();
                    await Check(reader, all, new long[] { 10, 4000, 200 }, null, 72, "the file that is not locked", true);
                    await Check(reader, all, new long[] { 10, 4990, 6000, 7000, 300 }, null, 72, "into the locked file", true);
                    if (JS.Has("SharedArrayBuffer"))
                    {
                        using var mine = new SharedArrayBuffer(1000); using var got = await reader.ReadRangesAsync(new long[] { 4990, 20 }, new[] { 300, 72 }, mine);
                        Compare(got, all, new long[] { 4990, 20 }, new[] { 300, 72 }, 0, "slices, with memory given"); if (IsShared(got)) throw new Exception("slices came in shared memory");
                    }
                    if (reader.UsesSyncAccess || reader.CanShare) throw new Exception("still on sync handles with a locked file: this case did not test the fallback");
                    await writable.Abort();
                });
            });

            await testAsync("OPFSRangeReader reads with the workers that a page lends, and goes on when the page is gone", async () =>
            {
                OPFSRangeReader.OwnWorkersEnabled = false;      // as in a shared worker
                try
                {
                    await WithFiles(new[] { 5000, 0, 6000, 7000 }, async (_, files, all) =>
                    {
                        using var reader = await OPFSRangeReader.Open(files);
                        long[] offsets = { 17000, 4990, 0, 11500, 9 };
                        await Check(reader, all, offsets, null, 900, "nobody lends any");
                        if (reader.UsesSyncAccess) throw new Exception("sync handles without a worker");

                        async Task<OPFSLentWorkers> Lend()
                        {
                            var lent = await OPFSRangeReader.LendWorkersAsync() ?? throw new Exception("this browser lends no workers");
                            OPFSRangeReader.BorrowWorkers(lent.Port.JSRefCopy<MessagePort>(), lent.Lock);
                            return lent;
                        }
                        async Task Until(Func<bool> done, string what) { for (int i = 0; !done(); i++) { if (i == 200) throw new Exception($"not after 2 s: {what}"); await Task.Delay(10); } }
                        async Task IsLocked(bool expected, string what)
                        {
                            for (int i = 0; ; i++)
                            {
                                bool locked = false;
                                try { using var w = await files[0].CreateWritable(); await w.Abort(); } catch { locked = true; }
                                if (locked == expected) return;
                                if (i == 40) throw new Exception($"{what}: the file is {(locked ? "locked" : "not locked")}");
                                await Task.Delay(50);
                            }
                        }

                        var first = await Lend();
                        var second = await Lend();
                        if (!reader.UsesSyncAccess) throw new Exception("the reader that was open does not see the lent workers");
                        if (reader.CanShare) throw new Exception("shared memory through a port");
                        await Check(reader, all, offsets, null, 900, "lent workers");
                        await IsLocked(true, "read by lent workers");       // so it was a sync handle that read it
                        // the page goes while reads are running
                        var running = new List<Task>();
                        for (int k = 0; k < 20; k++) running.Add(Check(reader, all, offsets, null, 800 + k, $"read {k} while the first page goes"));
                        first.Dispose();
                        await Task.WhenAll(running);
                        await Until(() => { return reader.UsesSyncAccess; }, "the second page's workers");
                        await Check(reader, all, offsets, null, 900, "the second page's workers");
                        await IsLocked(true, "read by the second page's workers");
                        second.Dispose();
                        await Until(() => !reader.UsesSyncAccess, "no page is left");
                        await Check(reader, all, offsets, null, 900, "slices again");
                        await IsLocked(false, "no page is left");
                        using var third = await Lend();
                        await Check(reader, all, offsets, null, 900, "a page that came later");
                        await IsLocked(true, "read by the third page's workers");
                        // a page that only seems to be gone gives the files back
                        var patience = OPFSRangeReader.LenderPatience;
                        OPFSRangeReader.LenderPatience = TimeSpan.Zero;
                        try { await Check(reader, all, offsets, null, 900, "no patience with the page"); }
                        finally { OPFSRangeReader.LenderPatience = patience; }
                        if (reader.UsesSyncAccess) throw new Exception("a page that did not answer in time is still used");
                        await IsLocked(false, "given up");
                        using var fourth = await Lend();
                        await Check(reader, all, offsets, null, 900, "a fourth page");
                        reader.Dispose();
                        await IsLocked(false, "disposed");
                    });
                }
                finally { OPFSRangeReader.OwnWorkersEnabled = true; }
            });

            await testAsync("OPFSRangeReader falls back to slices when a writer holds a file, and Dispose releases its locks", async () =>
            {
                await WithFiles(new[] { 5000, 5000 }, async (_, files, all) =>
                {
                    using (var reader = await OPFSRangeReader.Open(files))
                    {
                        using var writable = await files[1].CreateWritable(); // locks the second file only
                        await Check(reader, all, new long[] { 10 }, null, 72, "the file that is not locked");
                        if (!reader.UsesSyncAccess) throw new Exception("fell back although the file it reads is free");
                        await Check(reader, all, new long[] { 4990, 6000 }, null, 72, "into the locked file");
                        if (reader.UsesSyncAccess) throw new Exception("still on sync handles with a locked file: this case did not test the fallback");
                        await writable.Abort();
                    }
                    using (var reader = await OPFSRangeReader.Open(files))
                    {
                        await Check(reader, all, new long[] { 0, 9000 }, null, 72, "after the writer is gone");
                        if (!reader.UsesSyncAccess) throw new Exception("no sync handles after the writer is gone");
                        await Throws<Exception>(async () => { using var w = await files[0].CreateWritable(); }, "a writer while the reader is open");
                    }
                    for (int tries = 0; ; tries++)
                    {
                        try { using var w = await files[0].CreateWritable(); await w.Abort(); break; }
                        catch when (tries < 20) { await Task.Delay(50); }
                    }
                });
            });

            // A worker opens a file at the first read in it, not when the reader is made. What was put in its place meanwhile must not be read, whatever its size (Data, 2026-12-24)
            await testAsync("OPFSRangeReader never gives the bytes of a file that was put in the place of its own", async () =>
            {
                foreach (bool readOnly in new[] { true, false })
                {
                    OPFSRangeReader.ReadOnlyHandlesEnabled = readOnly;
                    try
                    {
                        // side by side: in Safari each reader waits for the end of the second its files were written in
                        await Task.WhenAll(from shared in new[] { false, true } from more in new[] { 0, 500, -500 } select Replaced(shared, more));      // as long, longer, shorter
                    }
                    finally { OPFSRangeReader.ReadOnlyHandlesEnabled = true; }

                    Task Replaced(bool shared, int more) => WithFiles(new[] { 6000, 7000, 8000 }, async (_, files, all) =>
                    {
                        using var reader = await OPFSRangeReader.Open(files);
                        await Task.Delay(30);           // the time of change has to be another one. In Safari it has whole seconds: that this is enough there is what Open waits for
                        using (var w = await files[1].CreateWritable()) { await w.Write(new byte[7000 + more]); await w.Close(); }
                        await NeverWrong(reader, all, new long[] { 6100, 100, 9000, 20_000 }, 900, shared, $"a file replaced by one {more} bytes longer (read-only handles {readOnly}, shared {shared})");
                        // the files that are still the same can be read, by this reader or a new one
                        using var fresh = await OPFSRangeReader.Open(new[] { files[0], files[2] });
                        var rest = new byte[14_000]; all.AsSpan(0, 6000).CopyTo(rest); all.AsSpan(13_000, 8000).CopyTo(rest.AsSpan(6000));
                        await Check(fresh, rest, new long[] { 0, 5950, 13_000 }, null, 72, "the others");
                    });
                }
            });

            // Safari cannot send a file handle to a worker (DataCloneError in 27 and 26, measured 2026-12-24): every reader fell back to slices there. This browser is made to refuse handles for the test
            await testAsync("OPFSRangeReader opens files by their path where the browser does not send handles to a worker", async () =>
            {
                const string likeSafari = "(() => { const has = x => x instanceof FileSystemHandle || Array.isArray(x) && x.some(has); const p = Worker.prototype, send = p.postMessage;"
                    + " p.postMessage = function (m, ...t) { if (has(m)) throw new DOMException('The object can not be cloned.', 'DataCloneError'); return send.call(this, m, ...t); };"
                    + " const clone = self.structuredClone; self.structuredClone = (x, ...t) => { if (has(x)) throw new DOMException('The object can not be cloned.', 'DataCloneError'); return clone(x, ...t); };"
                    + " self.__sendAsBefore = () => { p.postMessage = send; self.structuredClone = clone; delete self.__sendAsBefore; }; })()";
                JS.CallVoid("eval", likeSafari);
                try
                {
                    var sizes = new int[11]; for (int i = 0; i < sizes.Length; i++) sizes[i] = 20_000 + 777 * i;
                    await WithFiles(sizes, async (_, files, all) =>
                    {
                        var rnd = new Random(43);
                        long[] At(int n, int count) { var o = new long[n]; for (int i = 0; i < n; i++) o[i] = rnd.Next(all.Length - count); return o; }
                        foreach (bool readOnly in new[] { true, false })
                        {
                            OPFSRangeReader.SendHandles = null; OPFSRangeReader.ReadOnlyHandlesEnabled = readOnly;
                            using (var reader = await OPFSRangeReader.Open(files))
                            {
                                // several reads before the first one has opened anything
                                await Task.WhenAll(Check(reader, all, At(60, 72), null, 72, "the first read"), Check(reader, all, At(20, 9000), null, 9000, "a second one beside it", true), Check(reader, all, At(5, 100), null, 100, "a third"));
                                if (OPFSRangeReader.SendHandles != false) throw new Exception("the browser refuses handles, and the reader did not notice");
                                for (int i = 0; i < 5; i++) await Check(reader, all, At(40, 3000), null, 3000, $"read {i}", i % 2 == 0);
                                OPFSRangeReader.LoseMessages(3, 1);
                                await Check(reader, all, At(40, 3000), null, 3000, "with lost messages", true);
                                if (!reader.UsesSyncAccess) throw new Exception($"fell back to slices (read-only handles {readOnly})");
                            }
                            for (int tries = 0; ; tries++)      // the locks go after Dispose, also of files that were opened by path
                            {
                                try { foreach (var f in files) { using var w = await f.CreateWritable(new FileSystemCreateWritableOptions { KeepExistingData = true }); await w.Abort(); } break; }
                                catch when (tries < 20) { await Task.Delay(50); }
                            }
                        }
                        // closed before it has opened anything
                        var early = await OPFSRangeReader.Open(files);
                        var read = early.ReadRangesAsync(At(4, 72), 72); early.Dispose();
                        await Throws<ObjectDisposedException>(async () => { using var got = await read; }, "a read of a reader that was disposed while it opened");
                        // a file of another size has taken a place: no bytes rather than wrong ones
                        using (var reader = await OPFSRangeReader.Open(files))
                        {
                            using (var w = await files[2].CreateWritable()) { await w.Write(new byte[123]); await w.Close(); }
                            long at = 0; for (int i = 0; i < 2; i++) at += sizes[i];
                            await NeverWrong(reader, all, new[] { at + 10 }, 72, false, "a read of a file that was replaced");
                        }
                        // the same size: nothing but the time tells it
                        await Task.Delay(30);
                        using (var reader = await OPFSRangeReader.Open(files.GetRange(3, 2)))
                        {
                            long before = 0; for (int i = 0; i < 3; i++) before += sizes[i];
                            await Task.Delay(30);
                            using (var w = await files[4].CreateWritable()) { await w.Write(new byte[sizes[4]]); await w.Close(); }
                            var old = all.AsSpan((int)before, sizes[3] + sizes[4]).ToArray();
                            await NeverWrong(reader, old, new[] { sizes[3] + 10L }, 72, false, "a read of a file that was replaced by one of the same size");
                        }
                    });
                    // no path: slices
                    await WithFiles(new[] { 5000, 7000 }, async (_, files, all) =>
                    {
                        JS.CallVoid("eval", "(() => { const p = FileSystemDirectoryHandle.prototype, r = p.resolve; p.resolve = async () => null; self.__resolveAsBefore = () => { p.resolve = r; delete self.__resolveAsBefore; }; })()");
                        try
                        {
                            using var reader = await OPFSRangeReader.Open(files);
                            await Check(reader, all, new long[] { 0, 4990, 11_000 }, null, 72, "files without a path");
                            if (reader.UsesSyncAccess) throw new Exception("on sync handles without a path");
                        }
                        finally { JS.CallVoid("__resolveAsBefore"); }
                    });
                }
                finally { JS.CallVoid("__sendAsBefore"); OPFSRangeReader.SendHandles = null; OPFSRangeReader.ReadOnlyHandlesEnabled = true; }
            });

            // Firefox loses a message between two workers now and then ("messageerror"); the read waited forever (found with Qwen4's tests in ILGPU.ML, 2026-12-24)
            await testAsync("OPFSRangeReader gives the right bytes when messages between its workers are lost", async () =>
            {
                var sizes = new int[8]; System.Array.Fill(sizes, 50_000);
                await WithFiles(sizes, async (_, files, all) =>
                {
                    var rnd = new Random(41);
                    long[] At(int n, int count) { var o = new long[n]; for (int i = 0; i < n; i++) o[i] = rnd.Next(all.Length - count); return o; }
                    // the first message of a reader opens it in the others: 0 loses nothing, 1 to 5 some of those, 20 also the reads and what is sent again
                    foreach (var (lost, answers) in new[] { (0, 0), (1, 0), (3, 0), (5, 0), (20, 0), (0, 1), (0, 3), (3, 2) })
                        foreach (bool shared in new[] { false, true })
                        {
                            using var reader = await OPFSRangeReader.Open(files);
                            if (lost > 5) await Check(reader, all, At(4, 72), null, 72, "before");      // opened everywhere: only reads are lost
                            OPFSRangeReader.LoseMessages(lost, answers);
                            for (int i = 0; i < 6; i++)
                            {
                                var at = At(40, 3000);
                                var read = reader.ReadRangesAsync(at, 3000, shared);
                                if (await Task.WhenAny(read, Task.Delay(10_000)) != read) throw new Exception($"{lost} messages and {answers} answers lost, shared {shared}, read {i}: no answer after 10 s");
                                using var got = await read;
                                var bytes = got.ReadBytes();
                                for (int r = 0; r < at.Length; r++)
                                    if (!bytes.AsSpan(r * 3000, 3000).SequenceEqual(all.AsSpan((int)at[r], 3000))) throw new Exception($"{lost} messages and {answers} answers lost, shared {shared}, read {i}: range {r} is wrong");
                            }
                            // one message is sent six times, then the read comes another way: 20 losses can hit the same one so often, fewer than six cannot
                            if (lost < 6 && !reader.UsesSyncAccess) throw new Exception($"{lost} messages and {answers} answers lost, shared {shared}: not sent again, the reader fell back to slices");
                        }
                    // more than it asks for again: the read comes another way
                    using (var reader = await OPFSRangeReader.Open(files))
                    {
                        await Check(reader, all, At(4, 72), null, 72, "before");
                        OPFSRangeReader.LoseMessages(1000);
                        try { await Check(reader, all, At(40, 3000), null, 3000, "every message lost"); if (reader.UsesSyncAccess) throw new Exception("still on sync handles without any message"); }
                        finally { OPFSRangeReader.LoseMessages(0); }
                    }
                    using (var reader = await OPFSRangeReader.Open(files))
                    {
                        await Check(reader, all, At(40, 3000), null, 3000, "a new reader afterwards");
                        if (!reader.UsesSyncAccess) throw new Exception("a new reader afterwards is not on sync handles");
                    }
                });
            });

            await testAsync("OPFSRangeReader report: 0.45 MB ranges of 12 x 8 MB, collected and into shared memory", async () =>
            {
                var sizes = new int[12]; System.Array.Fill(sizes, 1 << 23);
                await WithFiles(sizes, async (_, files, all) =>
                {
                    const int count = 471040;
                    using var reader = await OPFSRangeReader.Open(files);
                    var rnd = new Random(31);
                    var line = "";
                    foreach (int n in new[] { 1, 5, 40 })
                        foreach (int over in new[] { 1, 8 })
                        {
                            line += $" {n} in {over} file(s)";
                            foreach (bool shared in new[] { false, true })
                            {
                                var ms = new List<double>();
                                for (int t = 0; t < 14; t++)
                                {
                                    var at = new long[n]; for (int i = 0; i < n; i++) at[i] = (long)(i % over) * sizes[0] + rnd.Next(sizes[0] - count);
                                    var sw = Stopwatch.StartNew();
                                    using (await reader.ReadRangesAsync(at, count, shared)) { }
                                    if (t > 2) ms.Add(sw.Elapsed.TotalMilliseconds);
                                }
                                ms.Sort();
                                line += $" {ms[ms.Count / 2]:F2}{(shared ? "" : " /")}";
                            }
                            line += ";";
                        }
                    Console.WriteLine($"[report] OPFSRangeReader, ranges of 0.45 MB, ms a call, median of 11, collected / {(reader.CanShare ? "shared" : "asked for shared, the page has none")}:{line}");
                });
            });

            await testAsync("OPFSRangeReader report: 72-byte rows of 4 x 16 MB", async () =>
            {
                var setup = Stopwatch.StartNew();
                await WithFiles(new[] { 1 << 24, 1 << 24, 1 << 24, 1 << 24 }, async (_, files, all) =>
                {
                    Console.WriteLine($"[report] OPFSRangeReader: 64 MB of files written in {setup.ElapsedMilliseconds} ms");
                    var rnd = new Random(23);
                    long[] Rows(int n) { var o = new long[n]; for (int i = 0; i < n; i++) o[i] = rnd.Next(all.Length / 72) * 72L; return o; }
                    // off the record (the runner's default page) Chrome needs ~100 us a row, in a normal profile (--persistent) ~3 us
                    foreach (int workers in new[] { 1, 4, 8, 0 })
                    {
                        bool sync = workers > 0;
                        OPFSRangeReader.SyncAccessEnabled = sync;
                        if (sync) OPFSRangeReader.WorkerCount = workers;
                        try
                        {
                            using var reader = await OPFSRangeReader.Open(files);
                            var line = "";
                            foreach (int n in sync ? new[] { 16, 4096, 4096 } : new[] { 16, 16, 2048 })
                            {
                                var rows = Rows(n);
                                var sw = Stopwatch.StartNew();
                                using (await reader.ReadRangesAsync(rows, 72)) { }
                                line += $" {n} rows {sw.Elapsed.TotalMilliseconds:F1} ms;";
                                await Check(reader, all, rows, null, 72, $"{n} rows");
                            }
                            // a language model's token: a few rows, over and over
                            var token = new List<double>();
                            for (int i = 0; i < 60; i++)
                            {
                                var rows = Rows(16);
                                var sw = Stopwatch.StartNew();
                                using (await reader.ReadRangesAsync(rows, 72)) { }
                                token.Add(sw.Elapsed.TotalMilliseconds);
                            }
                            token.Sort();
                            Console.WriteLine($"[report] OPFSRangeReader, {(reader.UsesSyncAccess ? $"sync handles in {workers} worker(s)" : "blob slices")}:{line} 16 rows, median of 60: {token[30]:F2} ms (worst {token[^1]:F1})");
                        }
                        finally { OPFSRangeReader.SyncAccessEnabled = true; OPFSRangeReader.WorkerCount = 8; }
                    }
                });
            });
        }
    }
}
