using System;
using System.Collections.Generic;
using System.Diagnostics;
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

        static async Task Check(OPFSRangeReader reader, byte[] all, long[] offsets, int[]? counts, int each, string what)
        {
            using var got = counts == null ? await reader.ReadRangesAsync(offsets, each) : await reader.ReadRangesAsync(offsets, counts);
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
