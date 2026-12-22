using System;
using System.Linq;
using System.Threading.Tasks;
using SpawnDev.SpawnJS.JSObjects;
using SpawnDev.SpawnJS.Toolbox;

namespace SpawnDev.SpawnJS.Demo.UnitTests
{
    /// <summary>Array offsets that are not 0: <see cref="ArrayBufferStream"/> Read / Write, Create(data, offset), and ranges that must throw.</summary>
    public static class ArrayOffsetTests
    {
        static void Same(byte[] got, byte[] want, string what)
        {
            if (!got.AsSpan().SequenceEqual(want)) throw new Exception($"{what}: got {string.Join(",", got)}, expected {string.Join(",", want)}");
        }

        static void Throws<T>(Action body, string what) where T : Exception
        {
            try { body(); }
            catch (T) { return; }
            throw new Exception($"{what} did not throw {typeof(T).Name}");
        }

        /// <param name="testAsync">The suite's TestAsync(name, body) helper.</param>
        public static async Task Run(Func<string, Func<Task>, Task> testAsync)
        {
            await testAsync("ArrayBufferStream.Read and Write honor offset and count", () =>
            {
                var data = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
                using var source = new Uint8Array(data);
                using var stream = new ArrayBufferStream(source);
                var buffer = new byte[12];
                // the offset fits twice into the array, so applying it twice would not throw
                if (stream.Read(buffer, 3, 5) != 5) throw new Exception("5 bytes expected");
                Same(buffer, new byte[] { 0, 0, 0, 1, 2, 3, 4, 5, 0, 0, 0, 0 }, "read at offset 3");
                // up to the end of the array
                if (stream.Read(buffer, 8, 4) != 4) throw new Exception("4 bytes expected");
                Same(buffer, new byte[] { 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, "read at offset 8");
                stream.Position = 2;
                stream.Write(new byte[] { 100, 101, 102, 103, 104 }, 1, 3);
                stream.Position = 0;
                var all = new byte[16];
                stream.ReadExactly(all, 0, 16);
                Same(all, new byte[] { 1, 2, 101, 102, 103, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 }, "after a write from offset 1");
                return Task.CompletedTask;
            });
            await testAsync("Create(data, offset) and Create(data, offset, length) return a live copy of that range", () =>
            {
                var data = new ushort[] { 1, 2, 3, 4, 5 };
                var want = new byte[] { 3, 0, 4, 0, 5, 0 };
                bool shared = SpawnJSRuntime.Instance!.Has("SharedArrayBuffer"); // not on the runner's default page; --persistent has it
                using (var a = Uint8Array.Create(data, 2)) Same(a.ReadBytes(), want, "Uint8Array");
                using (var a = ArrayBuffer.Create(data, 2)) using (var v = new Uint8Array(a)) Same(v.ReadBytes(), want, "ArrayBuffer");
                if (shared) using (var a = SharedArrayBuffer.Create(data, 2)) using (var v = new Uint8Array(a)) Same(v.ReadBytes(), want, "SharedArrayBuffer");
                using (var a = DataView.Create(data, 2)) using (var b = a.Buffer) using (var v = new Uint8Array(b, a.ByteOffset, a.ByteLength)) Same(v.ReadBytes(), want, "DataView");
                want = new byte[] { 2, 0, 3, 0 };
                using (var a = Uint8Array.Create(data, 1, 2)) Same(a.ReadBytes(), want, "Uint8Array, length");
                using (var a = ArrayBuffer.Create(data, 1, 2)) using (var v = new Uint8Array(a)) Same(v.ReadBytes(), want, "ArrayBuffer, length");
                if (shared) using (var a = SharedArrayBuffer.Create(data, 1, 2)) using (var v = new Uint8Array(a)) Same(v.ReadBytes(), want, "SharedArrayBuffer, length");
                using (var a = DataView.Create(data, 1, 2)) Same(a.ReadBytes(), want, "DataView, length");
                // no offset
                using (var a = ArrayBuffer.Create(new byte[] { 7, 8, 9 })) Same(a.ReadBytes(), new byte[] { 7, 8, 9 }, "ArrayBuffer, everything");
                return Task.CompletedTask;
            });
            await testAsync("TypedArray Read and Write refuse ranges outside the array", () =>
            {
                using var a = new Uint8Array(16);
                Throws<IndexOutOfRangeException>(() => a.Write(new byte[4], -1, 0, 4), "write to byte -1");
                Throws<IndexOutOfRangeException>(() => a.Write(new byte[4], 0, 2, 4), "write of 4 elements from element 2 of 4");
                Throws<IndexOutOfRangeException>(() => a.Write(new byte[4], 0, -1, 2), "write from element -1");
                Throws<IndexOutOfRangeException>(() => a.Read(-1, new byte[4], 0, 4), "read from byte -1");
                return Task.CompletedTask;
            });
        }
    }
}
