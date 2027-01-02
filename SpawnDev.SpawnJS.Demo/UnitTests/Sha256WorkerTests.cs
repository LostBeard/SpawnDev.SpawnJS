using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using SpawnDev.SpawnJS.JSObjects;
using SpawnDev.SpawnJS.Toolbox;

namespace SpawnDev.SpawnJS.Demo.UnitTests
{
    /// <summary><see cref="Sha256Worker"/> against .NET's own SHA-256 and node's.</summary>
    public static class Sha256WorkerTests
    {
        static SpawnJSRuntime JS => SpawnJSRuntime.Instance!;
        static string Net(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
        static void Same(string got, string want, string what) { if (got != want) throw new Exception($"{what}: {got}, not {want}"); }
        static void True(bool so, string what) { if (!so) throw new Exception(what); }
        static async Task Fails<T>(Func<Task> run, string what) where T : Exception
        {
            try { await run(); } catch (T) { return; } catch (Exception e) { throw new Exception($"{what}: {e.GetType().Name} ({e.Message}), not {typeof(T).Name}"); }
            throw new Exception($"{what}: no {typeof(T).Name}");
        }

        public static async Task Run(Func<string, Func<Task>, Task> testAsync)
        {
            var random = new Random(256);
            var all = new byte[1_200_000]; random.NextBytes(all);

            await testAsync("Sha256 on this thread: every length around the end of a block and of its room, in parts of any size, as .NET has them", async () =>
            {
                var large = new byte[2_200_000]; random.NextBytes(large);
                foreach (int length in new[] { 0, 1, 55, 56, 63, 64, 65, 119, 120, 128, 1_048_575, 1_048_576, 1_048_577, 2_200_000 })
                    foreach (int most in new[] { int.MaxValue, 70_000 })
                    {
                        using var sha = await SpawnDev.SpawnJS.Toolbox.Sha256.Create();
                        for (int at = 0, part; at < length; at += part) { part = Math.Min(length - at, most == int.MaxValue ? most : random.Next(1, most)); sha.Append(large.AsSpan(at, part)); }
                        True(sha.Length == length, $"Length is {sha.Length} after {length}");
                        Same(sha.Finish(), Net(large.AsSpan(0, length)), $"{length} bytes");
                        True(sha.Length == length, $"Length is {sha.Length} at the end, not {length}");
                        await Fails<InvalidOperationException>(() => { sha.Append(large.AsSpan(0, 1)); return Task.CompletedTask; }, "more after the end");
                    }
            });

            // 600 MB through one buffer: over 2^32 bits, and over what .NET's own can hold in a browser. The hash is the worker's for the same bytes.
            await testAsync("Sha256 on this thread: 600 MB, without keeping them", async () =>
            {
                using var part = new Uint8Array(all.AsSpan(0, 1_000_000).ToArray()); using var sha = await SpawnDev.SpawnJS.Toolbox.Sha256.Create(); using var other = await Sha256Worker.Create();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 600; i++) sha.Append(part);
                string hash = sha.Finish(); double here = 600 / clock.Elapsed.TotalSeconds;
                for (int i = 0; i < 600; i++) await other.Append(part);
                Same(hash, await other.Finish(), "600 MB"); Console.WriteLine($"Sha256 on this thread: {here:F0} MB/s");
            });

            await testAsync("Sha256Worker: every length around the end of a block, and none, as .NET has them", async () =>
            {
                foreach (int length in new[] { 0, 1, 54, 55, 56, 57, 62, 63, 64, 65, 119, 120, 127, 128, 1_048_575, 1_048_576, 1_048_577 })
                {
                    using var sha = await Sha256Worker.Create();
                    await sha.Append(all.AsMemory(0, length));
                    True(sha.Length == length, $"Length is {sha.Length} after {length}");
                    Same(await sha.Finish(), Net(all.AsSpan(0, length)), $"{length} bytes");
                }
            });

            await testAsync("Sha256Worker: parts of any size, and a state that goes on in another worker", async () =>
            {
                for (int round = 0; round < 6; round++)
                {
                    var sha = await Sha256Worker.Create();
                    int at = 0, end = random.Next(all.Length), moved = 0;
                    try
                    {
                        while (at < end)
                        {
                            int part = Math.Min(end - at, random.Next(round < 3 ? 200_000 : 60_000));
                            await sha.Append(all.AsMemory(at, part));
                            at += part;
                            if (random.Next(3) > 0) continue;
                            var state = await sha.ExportState();
                            True(Sha256Worker.LengthOf(state) == at, $"the state stands for {Sha256Worker.LengthOf(state)} bytes, not {at}");
                            sha.Dispose(); sha = await Sha256Worker.Create(state); moved++;
                            True(sha.Length == at, "Length after going on");
                        }
                        Same(await sha.Finish(), Net(all.AsSpan(0, end)), $"{end} bytes, moved {moved} times");
                    }
                    finally { sha.Dispose(); }
                }
            });

            // States of a file of 0x5a bytes, 100 bytes before each border, and the hash 100 bytes behind it, which node's own SHA-256 gave for the whole file (2026-12-27)
            await testAsync("Sha256Worker: over 512 MB (2^32 bits) and over 4 GB (2^32 bytes)", async () =>
            {
                foreach (var (state, from, hash) in new[]
                {
                    ("Aas4/wgc4eLajuW4K8lhCUIB6VRP1FG6RYQ4HzOXc6GgAAAAAB///5xaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpa", (1L << 29) - 100, "46962177cfc9e9f63437280661551b14c57869c3a6157c327940603c2c0d4fe6"),
                    ("AXHm9Q8tHZDCXnR+mgI+hqoYodL+xFwJ81/d67LOZDzYAAAAAP///5xaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpaWlpa", (1L << 32) - 100, "22874615adc5fe09463b44520789bfebc913ddb793df32d5697a5ce66f8f5bff"),
                })
                {
                    using var sha = await Sha256Worker.Create(Convert.FromBase64String(state));
                    True(sha.Length == from, $"Length is {sha.Length}, not {from}");
                    var more = new byte[200]; more.AsSpan().Fill(0x5a);
                    await sha.Append(more);
                    True(Sha256Worker.LengthOf(await sha.ExportState()) == from + 200, "the length in the state");
                    Same(await sha.Finish(), hash, $"{from + 200} bytes");
                }
            });

            await testAsync("Sha256Worker: a whole buffer is handed over, a view of a part is copied and stays", async () =>
            {
                using var sha = await Sha256Worker.Create();
                using var whole = new Uint8Array(all.AsSpan(0, 1000).ToArray());
                await sha.Append(whole, true);
                True(whole.Length == 0, $"the array still has {whole.Length} bytes: it was copied");
                using var large = new Uint8Array(all.AsSpan(0, 5000).ToArray());
                using var view = large.SubArray(1000, 3000);
                await sha.Append(view, true);
                True(view.Length == 2000 && large.Length == 5000, "the buffer under a view was handed over");
                using var kept = new Uint8Array(all.AsSpan(3000, 1000).ToArray());
                await sha.Append(kept);
                True(kept.Length == 1000, "an array was handed over without being asked for");
                True(sha.Length == 4000, $"Length is {sha.Length}");
                Same(await sha.Finish(), Net(all.AsSpan(0, 4000)), "the three parts");
            });

            await testAsync("Sha256Worker: what is asked first is done first, also when nobody waits", async () =>
            {
                using var sha = await Sha256Worker.Create();
                var parts = new List<Task>();
                for (int i = 0; i < 5; i++) parts.Add(sha.Append(all.AsMemory(i * 100_001, 100_001)));
                var middle = sha.ExportState();
                for (int i = 5; i < 9; i++) parts.Add(sha.Append(all.AsMemory(i * 100_001, 100_001)));
                Same(await sha.Finish(), Net(all.AsSpan(0, 900_009)), "nine parts at once");
                await Task.WhenAll(parts);
                using var other = await Sha256Worker.Create(await middle);
                True(other.Length == 500_005, $"the state in the middle stands for {other.Length} bytes");
                Same(await other.Finish(), Net(all.AsSpan(0, 500_005)), "the state in the middle");
            });

            await testAsync("Sha256Worker: what is no state is refused", async () =>
            {
                byte[] state;
                using (var sha = await Sha256Worker.Create()) { await sha.Append(all.AsMemory(0, 100)); state = await sha.ExportState(); }
                True(state.Length == 41 + 36, $"a state after 100 bytes has {state.Length}");
                var version = (byte[])state.Clone(); version[0] = 2;
                var length = (byte[])state.Clone(); length[40]++;
                var negative = (byte[])state.Clone(); negative[33] = 0x80;
                foreach (var (wrong, what) in new[] { (state[..^1], "one byte less"), ([.. state, 0], "one byte more"), (version, "another version"), (length, "another length"), (negative, "a negative length"), (new byte[0], "nothing") })
                    await Fails<ArgumentException>(() => Sha256Worker.Create(wrong), what);
            });

            await testAsync("Sha256Worker: given up, finished, and no worker to be had are errors, never a hash", async () =>
            {
                var sha = await Sha256Worker.Create();
                var waiting = sha.Append(all);
                sha.Dispose();
                await Fails<IOException>(() => waiting, "a part that was waited for");
                await Fails<ObjectDisposedException>(() => sha.Append(all), "a part after Dispose");
                await Fails<ObjectDisposedException>(() => sha.Finish(), "Finish after Dispose");
                using (var done = await Sha256Worker.Create())
                {
                    await done.Finish();
                    await Fails<InvalidOperationException>(() => done.Append(all), "a part after Finish");
                    await Fails<InvalidOperationException>(() => done.Finish(), "Finish after Finish");
                }
                using var worker = JS.Get<Function>("Worker");
                foreach (var (without, what) in new[] { ("delete globalThis.Worker", "no Worker"), ("globalThis.Worker = class { constructor() { throw new Error('forbidden'); } }", "a Worker that throws"),
                    ("globalThis.Worker = class extends EventTarget { constructor() { super(); setTimeout(() => this.dispatchEvent(new Event('error')), 20); } postMessage() { } terminate() { } }", "a Worker that does not start, as a security policy makes it") })
                    try { JS.CallVoid("eval", without); await Fails<NotSupportedException>(() => Sha256Worker.Create(), what); }
                    finally { JS.Set("Worker", worker); }
                using var again = await Sha256Worker.Create();
                Same(await again.Finish(), Net([]), "with the browser's Worker again");
            });
        }
    }
}
