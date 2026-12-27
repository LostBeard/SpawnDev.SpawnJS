using SpawnDev.SpawnJS.JSObjects;

namespace SpawnDev.SpawnJS.Toolbox
{
    /// <summary>
    /// A SHA-256 that goes on part by part, in a worker of its own: for a file that is too large to be in memory at once, which is what <c>crypto.subtle.digest</c> wants. The bytes stay in Javascript, and the thread
    /// that calls does not hash. About 220 MB/s on a PC of 2013 (i7-4770, Chrome).
    /// <para>What fails here says nothing about the bytes: <see cref="NotSupportedException"/> (there can be no worker) and <see cref="IOException"/> (it has ended) mean "not checked", never "damaged". After either, every
    /// call fails.</para>
    /// </summary>
    /// <example>
    /// <code>
    /// using var sha = await Sha256Worker.Create();
    /// await sha.Append(part);                       // as often as needed, in order
    /// string hash = await sha.Finish();             // 64 small hexadecimal digits
    /// </code>
    /// </example>
    public sealed class Sha256Worker : IDisposable
    {
        // The page's messages: [ id, 'start', state or null ], [ id, 'append', bytes ], [ id, 'state' ], [ id, 'finish' ], answered in this order with { id, bytes } or { id, error }. { lost: true }: one could not be read.
        // A state: 1 (its version), eight words of the hash and the length in bytes (64 bits), all big-endian, then the bytes at the end that do not fill a block of 64.
        // Written from FIPS 180-4; the names are those of the standard. Its loop is WebAssembly, put together here at the start: about twice as fast as the same loop in Javascript.
        private const string Script = """
            const K = [
                0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
                0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
                0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
                0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
                0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
                0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
                0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
                0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2];
            const H = [
                0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19];
            // blocks(at, count): the hash goes on over count (1 or more) blocks of 64 bytes at at
            const compile = () => {
                const HASH = 0, W = 32;                                          // where they are in the memory, in bytes
                const leb = (v, more) => { const bytes = []; while (more(v)) { bytes.push(v & 127 | 128); v >>= 7; } return [...bytes, v & 127]; };
                const unsigned = v => leb(v, v => v > 127), signed = v => leb(v, v => v > 63 || v < -64);
                // the local variables
                const [at, count, a, b, c, d, e, f, g, h, t1, x] = Array(12).keys();
                const get = v => [0x20, v], set = (v, value) => [...value, 0x21, v];
                // each takes and gives instructions that leave one number
                const number = v => [0x41, ...signed(v | 0)];
                const op = code => (first, ...others) => [...first, ...others.flatMap(other => [...other, code])];
                const add = op(0x6A), and = op(0x71), or = op(0x72), xor = op(0x73), shr = op(0x76), rotr = op(0x78);
                const load = (address, offset) => [...address, 0x28, 2, ...unsigned(offset)];
                const store = (address, offset, value) => [...address, ...value, 0x36, 2, ...unsigned(offset)];
                const zero = number(0), turned = (v, n) => rotr(get(v), number(n)), shifted = (v, n) => shr(get(v), number(n));
                const code = [0x03, 0x40];                                       // loop
                const say = (...instructions) => { for (const one of instructions) code.push(...one); };
                // the message schedule; the bytes of a word stand the other way round in the memory
                for (let t = 0; t < 16; t++) say(
                    set(x, load(get(at), t * 4)),
                    store(zero, W + t * 4, or(and(turned(x, 8), number(0xff00ff00)), and(turned(x, 24), number(0x00ff00ff)))));
                for (let t = 16; t < 64; t++) say(
                    set(x, load(zero, W + (t - 15) * 4)),
                    set(t1, add(load(zero, W + (t - 16) * 4), load(zero, W + (t - 7) * 4), xor(turned(x, 7), turned(x, 18), shifted(x, 3)))),
                    set(x, load(zero, W + (t - 2) * 4)),
                    store(zero, W + t * 4, add(get(t1), xor(turned(x, 17), turned(x, 19), shifted(x, 10)))));
                let letters = [a, b, c, d, e, f, g, h];
                letters.forEach((letter, i) => say(set(letter, load(zero, HASH + i * 4))));
                for (let t = 0; t < 64; t++) {
                    const [a, b, c, d, e, f, g, h] = letters;
                    const ch = xor(and(xor(get(f), get(g)), get(e)), get(g)), maj = or(and(get(a), get(b)), and(or(get(a), get(b)), get(c)));
                    say(set(t1, add(get(h), xor(turned(e, 6), turned(e, 11), turned(e, 25)), ch, number(K[t]), load(zero, W + t * 4))),
                        set(d, add(get(d), get(t1))),
                        set(h, add(get(t1), xor(turned(a, 2), turned(a, 13), turned(a, 22)), maj)));
                    letters = [h, a, b, c, d, e, f, g];                          // the names move on, the values stay
                }
                letters.forEach((letter, i) => say(store(zero, HASH + i * 4, add(load(zero, HASH + i * 4), get(letter)))));
                say(set(at, add(get(at), number(64))), set(count, add(get(count), number(-1))), get(count), [0x0D, 0, 0x0B, 0x0B]);      // again while there are blocks; end, end
                const section = (id, ...bytes) => [id, ...unsigned(bytes.length), ...bytes], name = text => [text.length, ...new TextEncoder().encode(text)];
                const body = [1, 10, 0x7F, ...code];                             // ten variables beside the two parameters
                return new Uint8Array([0, 0x61, 0x73, 0x6D, 1, 0, 0, 0,
                    ...section(1, 1, 0x60, 2, 0x7F, 0x7F, 0),                    // a function of two numbers that gives nothing
                    ...section(2, 1, ...name('page'), ...name('memory'), 2, 0, 1),
                    ...section(3, 1, 0), ...section(7, 1, ...name('blocks'), 0, 0),
                    ...section(10, 1, ...unsigned(body.length), ...body)]);
            };
            const PAGE = 65536, ROOM = 16 * PAGE;                                // the first page has the hash and W, the others the bytes
            let memory, blocks, hash, room, length = 0, tail = 0;                // tail: so many bytes in room wait for the rest of their block
            const start = state => {
                memory = new WebAssembly.Memory({ initial: 1 + ROOM / PAGE });
                blocks = new WebAssembly.Instance(new WebAssembly.Module(compile()), { page: { memory } }).exports.blocks;
                hash = new Uint32Array(memory.buffer, 0, 8); room = new Uint8Array(memory.buffer, PAGE, ROOM);
                hash.set(H);
                if (!state) return;
                const view = new DataView(state.buffer, state.byteOffset, state.length);
                for (let i = 0; i < 8; i++) hash[i] = view.getUint32(1 + i * 4);
                length = Number(view.getBigUint64(33)); tail = length % 64;
                room.set(state.subarray(41));
            };
            const append = bytes => {
                for (let at = 0; at < bytes.length;) {
                    const part = bytes.subarray(at, at + ROOM - tail), there = tail + part.length, full = there >>> 6;
                    room.set(part, tail);
                    if (full) blocks(PAGE, full);
                    tail = there & 63;
                    if (full && tail) room.copyWithin(0, full * 64, there);
                    at += part.length;
                }
                length += bytes.length;
            };
            const state = () => {
                const bytes = new Uint8Array(41 + tail), view = new DataView(bytes.buffer);
                bytes[0] = 1;
                for (let i = 0; i < 8; i++) view.setUint32(1 + i * 4, hash[i]);
                view.setBigUint64(33, BigInt(length));
                bytes.set(room.subarray(0, tail), 41);
                return bytes;
            };
            const finish = () => {
                const bits = BigInt(length) * 8n, end = new Uint8Array(tail < 56 ? 64 - tail : 128 - tail);
                end[0] = 128;
                new DataView(end.buffer).setBigUint64(end.length - 8, bits);
                append(end);
                return state().slice(1, 33);
            };
            onmessage = ({ data: [id, op, bytes] }) => {
                try {
                    const answer = op === 'start' ? start(bytes) : op === 'append' ? append(bytes) : op === 'state' ? state() : finish();
                    postMessage({ id, bytes: answer });
                } catch (e) { postMessage({ id, error: `${e.name}: ${e.message}` }); }
            };
            onmessageerror = () => postMessage({ lost: true });
            """;

        // version, hash, length
        private const int StateHead = 1 + 32 + 8;
        private const long MostBytes = (1L << 53) - 1;                          // what a number in Javascript counts exactly

        private readonly Worker _worker;
        private readonly Dictionary<int, TaskCompletionSource<byte[]?>> _pending = new();
        private int _ids;
        private bool _started, _finished, _disposed;
        private Exception? _failed;

        /// <summary>How many bytes have been hashed. A part counts when its <see cref="Append(Uint8Array, bool)"/> has ended. Compare it with the file's size before the hash is compared with anything.</summary>
        public long Length { get; private set; }

        private Sha256Worker(Worker worker, long length)
        {
            _worker = worker;
            Length = length;
            worker.OnMessage += OnMessage;
            worker.OnMessageError += OnMessageError;
            worker.OnError += OnError;
        }

        /// <summary>Starts a worker.</summary>
        /// <param name="state">What <see cref="ExportState"/> gave, to go on from there: the next part begins at its <see cref="LengthOf"/>. Null: from the beginning.</param>
        /// <exception cref="NotSupportedException">There can be no worker here: a content security policy without <c>blob:</c> forbids it, or this is a shared worker in Safari, which has none.</exception>
        /// <exception cref="ArgumentException"><paramref name="state"/> is no state.</exception>
        public static async Task<Sha256Worker> Create(byte[]? state = null)
        {
            long length = state == null ? 0 : LengthOf(state);
            if (!SpawnJSRuntime.Instance!.Has("Worker")) throw new NotSupportedException("SHA-256: there are no workers here");
            Worker worker;
            try { worker = QuickWorker.CreateWorkerFromJS(Script); }
            catch (JSException e) { throw new NotSupportedException("SHA-256: the worker could not start", e); }
            var sha = new Sha256Worker(worker, length);
            try
            {
                using var bytes = state == null ? null : new Uint8Array(state);
                await sha.Ask("start", bytes, null);
                sha._started = true;
                return sha;
            }
            catch { sha.Dispose(); throw; }
        }

        /// <summary>How many bytes a state stands for. It belongs to a file of which so many bytes are there, and to no other.</summary>
        /// <exception cref="ArgumentException">It is no state, or not all of one.</exception>
        public static long LengthOf(byte[] state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.Length >= StateHead && state[0] == 1)
            {
                long length = System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(state.AsSpan(33));
                if (length is >= 0 and <= MostBytes && state.Length - StateHead == length % 64) return length;
            }
            throw new ArgumentException("This is no state of a SHA-256, or not all of it", nameof(state));
        }

        /// <summary>
        /// Hashes the next part, and ends when that is done: who waits for it has one part in memory at most. Parts are hashed in the order of the calls.
        /// </summary>
        /// <param name="data">The part, of any length.</param>
        /// <param name="transfer">Hand the bytes over and do not copy them: <paramref name="data"/> is empty afterwards. So write them to the file first, and wait for that. A view of a part of a larger buffer is
        /// copied all the same, because only whole buffers can be handed over, and so is shared memory; then <paramref name="data"/> stays as it is.</param>
        /// <exception cref="IOException">The worker has ended. The hash is lost, which says nothing about the bytes.</exception>
        public async Task Append(Uint8Array data, bool transfer = false)
        {
            CheckOpen();
            long count = data.Length;
            if (count == 0) return;
            if (transfer)
            {
                using var whole = data.Buffer;
                transfer = data.ByteOffset == 0 && whole.ByteLength == count && data.JSRef!.Get<string?>("buffer.constructor.name") == "ArrayBuffer";
            }
            using var copy = transfer ? null : data.Slice();                    // sending a view would copy the whole buffer under it
            using var buffer = (copy ?? data).Buffer;
            await Ask("append", copy ?? data, new object[] { buffer });
            Length += count;
        }

        /// <summary>Hashes bytes of .NET's memory.</summary>
        /// <inheritdoc cref="Append(Uint8Array, bool)"/>
        public async Task Append(ReadOnlyMemory<byte> data)
        {
            CheckOpen();
            using var bytes = new Uint8Array(data.ToArray());
            await Append(bytes, true);
        }

        /// <summary>
        /// The hash as it is after the parts so far, to go on later with <see cref="Create"/>, also in another page: at most 104 bytes. It waits for the parts that were given before.
        /// </summary>
        /// <exception cref="IOException">The worker has ended.</exception>
        public async Task<byte[]> ExportState()
        {
            CheckOpen();
            return (await Ask("state", null, null))!;
        }

        /// <summary>The hash of all parts, as 64 small hexadecimal digits. It is the last thing that can be asked.</summary>
        /// <exception cref="IOException">The worker has ended.</exception>
        public async Task<string> Finish()
        {
            CheckOpen();
            _finished = true;
            return Convert.ToHexStringLower((await Ask("finish", null, null))!);
        }

        private void CheckOpen()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_finished) throw new InvalidOperationException("SHA-256: it is finished");
        }

        // The message is on its way when this returns, before anything is awaited: what is asked first is done first
        private async Task<byte[]?> Ask(string op, Uint8Array? bytes, object[]? transfer)
        {
            if (_failed != null) throw new IOException(_failed.Message, _failed);
            int id = ++_ids;
            var done = new TaskCompletionSource<byte[]?>();
            _pending[id] = done;
            try
            {
                var message = new object?[] { id, op, bytes };
                try { if (transfer == null) _worker.PostMessage(message); else _worker.PostMessage(message, transfer); }
                catch (JSException e) { Fail(e.Message); }                      // a part that did not get there is missing in the hash
                return await done.Task;
            }
            finally { _pending.Remove(id); }
        }

        private void OnMessage(MessageEvent message)
        {
            using var _ = message;
            var answer = message.JSRef!;
            if (answer.Get<bool?>("data.lost") == true) { Fail("a message to its worker was lost"); return; }
            if (!_pending.TryGetValue(answer.Get<int>("data.id"), out var done)) return;
            // after an error in the middle nobody knows what has been hashed
            if (answer.Get<string?>("data.error") is { } error) { Fail(error); return; }
            using var bytes = answer.Get<Uint8Array?>("data.bytes");
            done.TrySetResult(bytes?.ReadBytes());
        }
        private void OnMessageError(MessageEvent message) { using var _ = message; Fail("an answer of its worker was lost"); }
        private void OnError(Event error) { using var _ = error; Fail(_started ? "its worker has failed" : "its worker could not start"); }

        private void Fail(string why)
        {
            why = "SHA-256: " + why;
            _failed ??= _started ? new IOException(why) : new NotSupportedException(why);
            End(_failed);
        }

        private void End(Exception why)
        {
            _worker.OnMessage -= OnMessage; _worker.OnMessageError -= OnMessageError; _worker.OnError -= OnError;
            _worker.Terminate();
            foreach (var done in new List<TaskCompletionSource<byte[]?>>(_pending.Values)) done.TrySetException(why);
        }

        /// <summary>Ends the worker, whatever it is doing. Parts that are still waited for fail with an <see cref="IOException"/>.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_failed == null) End(_failed = new IOException("SHA-256: it was given up"));
            _worker.Dispose();
        }
    }
}
