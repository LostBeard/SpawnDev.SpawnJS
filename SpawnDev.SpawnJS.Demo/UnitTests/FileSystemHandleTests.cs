using System;
using System.Linq;
using System.Threading.Tasks;
using SpawnDev.SpawnJS.JSObjects;

namespace SpawnDev.SpawnJS.Demo.UnitTests
{
    /// <summary>
    /// <see cref="FileSystemHandle.IsSameEntry(FileSystemHandle)"/> against the live OPFS implementation.
    /// <para>
    /// 🔴 <c>isSameEntry()</c> RETURNS A PROMISE. It was wrapped as a synchronous <c>bool</c> through
    /// <c>JSRef.Call&lt;...&gt;</c>, so it asked for the comparison result and got the pending Promise.
    /// SpawnDev.BlazorJS carried the identical defect and fixed it in 3.5.29 (<c>d898efe</c>), so this was
    /// a shared-lineage bug in both parallel wrappers, not a drift in one of them.
    /// </para>
    /// <para>
    /// ⭐ MEASURED, and it corrects what this file and commit <c>1bf1b2c</c> first claimed: under SpawnJS
    /// the broken wrapper does NOT quietly answer truthy. Its boolean marshaller refuses the value and
    /// throws - <c>Assert failed: Value is not a Boolean: [object Promise] (object)</c> - so ALL THREE
    /// cases below fail against it, not only the negative one. Red-checked 2026-09-14 by restoring the
    /// synchronous <c>Call</c> behind this same signature: 3 failed, 0 passed.
    /// </para>
    /// <para>
    /// ⚠️ Keep the negative case anyway. It is the one that stays load-bearing if the marshaller ever
    /// coerces instead of asserting (a truthy Promise satisfies "two handles to the same file match"
    /// perfectly), and it is the case that pins the ANSWER rather than merely the type.
    /// </para>
    /// <para>
    /// Multiple handles may represent one entry, so <c>isSameEntry</c> - not reference equality, not
    /// <see cref="FileSystemHandle.Name"/> - is the way to ask whether two handles are the same file.
    /// </para>
    /// </summary>
    public static class FileSystemHandleTests
    {
        static SpawnJSRuntime JS => SpawnJSRuntime.Instance!;

        static async Task<FileSystemDirectoryHandle> RootAsync()
        {
            // Fails loudly rather than skipping: this suite runs in a real browser, where OPFS exists.
            if (!JS.Has("navigator.storage.getDirectory"))
                throw new Exception("navigator.storage.getDirectory is unavailable - OPFS is required");
            using var navigator = JS.Get<Navigator>("navigator");
            using var storage = navigator.Storage;
            return await storage.GetDirectory();
        }

        static string NewName(string tag) => $"issameentry-{tag}-{Guid.NewGuid():N}.bin";

        /// <summary>Registers this group's cases with the harness's async test wrapper.</summary>
        /// <param name="testAsync">The suite's TestAsync(name, body) helper.</param>
        public static async Task Run(Func<string, Func<Task>, Task> testAsync)
        {
            // Safari 27 writes the whole buffer under a view (found on BrowserStack, 2026-12-24: every model of more than one part was broken in ILGPU.ML's store). This browser is made to do the same for the test
            await testAsync("Writing a view of a part of a buffer writes that part only, also where the browser writes the whole buffer", async () =>
            {
                const string likeSafari = "(() => { const all = d => ArrayBuffer.isView(d) ? d.buffer : d && d.type === 'write' && ArrayBuffer.isView(d.data) ? { ...d, data: d.data.buffer } : d;"
                    + " const undo = [FileSystemWritableFileStream, WritableStreamDefaultWriter].map(t => { const p = t.prototype, w = p.write; p.write = function (d) { return w.call(this, all(d)); }; return () => { p.write = w; }; });"
                    + " self.__asBefore = () => { undo.forEach(u => u()); delete self.__asBefore; }; })()";
                var all = new byte[1000]; for (int i = 0; i < all.Length; i++) all[i] = (byte)(i % 251);
                using var root = await RootAsync();
                foreach (bool safari in new[] { false, true })
                {
                    if (safari) JS.CallVoid("eval", likeSafari);
                    try
                    {
                        using var whole = new Uint8Array(all);
                        using var part = whole.SubArray(100, 300);
                        using var none = whole.SubArray(100, 100);
                        using var buffer = whole.Buffer;
                        using var view = new DataView(buffer, 100, 200);
                        async Task Check(string what, byte[] want, Func<FileSystemFileHandle, Task> write)
                        {
                            var name = NewName("part");
                            using var file = await root.GetFileHandle(name, true);
                            try
                            {
                                await write(file);
                                using var stored = await file.GetFile();
                                using var bytes = await stored.ArrayBuffer();
                                var got = bytes.ReadBytes();
                                if (!got.AsSpan().SequenceEqual(want)) throw new Exception($"{what}{(safari ? ", as in Safari" : "")}: {got.Length} bytes in the file, {want.Length} expected");
                            }
                            finally { await root.RemoveEntry(name); }
                        }
                        Func<FileSystemFileHandle, Task> Stream(Func<FileSystemWritableFileStream, Task> write) => async file => { using var w = await file.CreateWritable(); await write(w); await w.Close(); };
                        var want = all[100..300];
                        await Check("a whole array", all, Stream(w => w.Write(whole)));
                        await Check("a part", want, Stream(w => w.Write(part)));
                        await Check("a DataView of a part", want, Stream(w => w.Write(view)));
                        await Check("a part of no bytes", System.Array.Empty<byte>(), Stream(w => w.Write(none)));
                        await Check("options with a part", want, Stream(w => w.Write(new FileSystemWriteOptions { Type = "write", Data = part, Position = 0 })));
                        await Check("two parts one after another", all[100..600], Stream(async w => { await w.Write(part); using var next = whole.SubArray(300, 600); await w.Write(next); }));
                        await Check("FileSystemHandleWritableStream", all[100..600], async file =>
                        {
                            using var w = await SpawnDev.SpawnJS.Toolbox.FileSystemHandleWritableStream.Create(file, false, true);
                            await w.WriteAsync(part);
                            using var next = whole.SubArray(300, 600);
                            await w.WriteAsync(next);
                            await w.CloseAsync();
                        });
                        await Check("FileSystemHandleWritableStream, .NET bytes", all[100..600], async file =>
                        {
                            using var w = await SpawnDev.SpawnJS.Toolbox.FileSystemHandleWritableStream.Create(file, false, true);
                            await w.WriteAsync(all, 100, 200);
                            await w.WriteAsync(all.AsMemory(300, 300));
                            await w.CloseAsync();
                        });
                        await Check("a byte[]", want, Stream(w => w.Write(want)));
                    }
                    finally { if (safari) JS.CallVoid("__asBefore"); }
                }
            });

            await testAsync("Move renames a file and moves it to another directory, in every form the browser has", async () =>
            {
                var folderName = NewName("move");
                using var root = await RootAsync();
                using var folder = await root.GetDirectoryHandle(folderName, true);
                try
                {
                    using var file = await folder.GetFileHandle("a", true);
                    using (var w = await file.CreateWritable()) { await w.Write("moved"); await w.Close(); }
                    using var other = await folder.GetDirectoryHandle("other", true);
                    async Task Check(string what, FileSystemDirectoryHandle where, string name)
                    {
                        if (file.Name != name) throw new Exception($"{what}: the handle is called {file.Name}, not {name}");
                        using var found = await where.GetFileHandle(name);
                        using var content = await found.GetFile();
                        if (await content.Text() != "moved") throw new Exception($"{what}: another content");
                        int files = (await folder.KeysList()).Count(o => o != "other") + (await other.KeysList()).Count;
                        if (files != 1) throw new Exception($"{what}: {files} files instead of 1");
                    }
                    await file.Move(folder, "b");
                    await Check("its own directory, new name", folder, "b");
                    await file.Move(other, "c");
                    await Check("another directory, new name", other, "c");
                    if (file.JSRef!.Get<int>("move.length") > 1) return;        // Safari: both arguments or none of it
                    await file.Move(folder);
                    await Check("another directory", folder, "c");
                    await file.Move("d");
                    await Check("new name", folder, "d");
                }
                finally { await root.RemoveEntry(folderName, true); }
            });

            await testAsync("IsSameEntry matches two handles to one file", async () =>
            {
                var name = NewName("same");
                using var root = await RootAsync();
                try
                {
                    using var a = await root.GetFileHandle(name, true);
                    using var b = await root.GetFileHandle(name, false);
                    if (!await a.IsSameEntry(b))
                        throw new Exception("IsSameEntry returned false for two handles to the same file");
                }
                finally { try { await root.RemoveEntry(name); } catch { } }
            });

            await testAsync("IsSameEntry rejects handles to different files", async () =>
            {
                var nameA = NewName("a");
                var nameB = NewName("b");
                using var root = await RootAsync();
                try
                {
                    using var a = await root.GetFileHandle(nameA, true);
                    using var b = await root.GetFileHandle(nameB, true);
                    if (await a.IsSameEntry(b))
                        throw new Exception(
                            "IsSameEntry returned true for handles to two DIFFERENT files - the result is " +
                            "not the comparison, it is a truthy Promise (isSameEntry must be awaited)");
                }
                finally
                {
                    try { await root.RemoveEntry(nameA); } catch { }
                    try { await root.RemoveEntry(nameB); } catch { }
                }
            });

            await testAsync("IsSameEntry compares the OPFS root to a file and to itself", async () =>
            {
                var name = NewName("root");
                using var root = await RootAsync();
                try
                {
                    using var file = await root.GetFileHandle(name, true);
                    if (await root.IsSameEntry(file))
                        throw new Exception("IsSameEntry returned true comparing the OPFS root to a file in it");

                    using var root2 = await RootAsync();
                    if (!await root.IsSameEntry(root2))
                        throw new Exception("IsSameEntry returned false comparing the OPFS root to itself");
                }
                finally { try { await root.RemoveEntry(name); } catch { } }
            });
        }
    }
}
