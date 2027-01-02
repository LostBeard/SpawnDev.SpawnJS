using System.IO.Compression;
using SpawnDev.SpawnJS.JSObjects;

namespace SpawnDev.SpawnJS.Toolbox
{
    /// <summary>
    /// A SHA-256 that goes on part by part on the thread that calls: for a place without workers, such as a shared worker, where <see cref="Sha256Worker"/> cannot start. Everywhere else take that one, which leaves the
    /// thread free. The same WebAssembly does the work, and the bytes stay in Javascript.
    /// <para>.NET's own <c>IncrementalHash</c> and <c>SHA256.HashDataAsync</c> are no way out in a browser: they collect everything they are given in memory and hash it at the end, so a file of 0.5 GB and more fails.</para>
    /// </summary>
    /// <example>
    /// <code>
    /// using var sha = await Sha256.Create();
    /// sha.Append(part);                             // as often as needed, in order; a megabyte takes about 5 ms, so let others have the thread between parts
    /// string hash = sha.Finish();                   // 64 small hexadecimal digits
    /// </code>
    /// </example>
    public sealed class Sha256 : IDisposable
    {
        // blocks(at, count) of Sha256Worker's script, printed by tools/sha256_wasm.mjs: deflated, base64
        private const string Code = """
            rdhPbBTXHQfweW/+7i6RSIsqKnH4WeLwDhw4oBUHDjyJAwdL8YEDhxxIS9RoCgq7g6JNS+pNsZFRNq0J69RUVmTDpnUiiqC4xQ0ksokDVuIIBxzVKU5iJQ4lihOWYpU/caH6vd945/ReVeldxhrNzx9p3nx/v7czzlPJXuY4DgvYLt7Z6fDVzNv31M+eDvY+vffZ8vPc
            YS5nTphnwU/2PPvTnyeOk68/wY48wfKd7lZwBHfaCtKBgowqsvrwYKUEBbm2Ih+9uByWykUOWOIZS9ZjSWQsEViyyliyAUtWG0s2YskaY8kmLFlrLNmMJeuMJVuwBIwlaunWG0u2YYkwlmzHkg3GknYs2Wgs6cCSTcaSHViy2ViyE0u2GEuelCs3LTjgYVsMBRlWoCB/
            UEmgIN3nkrgtj1d2KigPBfk4Xv6hupx/LomLfJdcWRfB1+Nhu1Z5Uq/slitLJ7jAQ7tW2aVXnpErqyv4Bjx0aJXdemWPXHkAgm/Eww6t8oxe2SdXnpHgm9QaapU9emW/XHmMgm9Wa6hV9umVCl7fSsoWtYZaZb9eOaAyQspWtYZapaJXqkyFhJhtahG1zAE906WYdmK2
            q1XUMlWmd3qU00FOu1pHrdNlcGrK2UFOh1pJrdNjcHpZq98E36HWUuvUDE6dtTpO8J1qMbVOr8HpZ62eEzQxqkwL1Q3QAGu1naCh0aWH+g3QIGt1nqC50aOHBgxQg7WaT9DoqOmhQQM0zFr9J2h69OqhhgE6yVotKGiA1PXQsAE6zVpdKGiG9OuhkwZohLX6UNAYGdBD
            pw3QKMs6UdAoGdRLIwbpAst6UaTjpKGnRg3UGMvaUaQjZVhPXTBQEyzrSJFOlZN6asxATbKsKUU6WE7rqQkDNcWythTpbBnRU5MGappljSnS8TKqp6YM1AzLWlOkE+aCnpo2ULMsa06RzpgxPTVjoOZY1p4inTITemrWQM2zrEFFOmcm9dScgVpgWYuKdNJM6al5A3WT
            ZU0q0lkzracWDNQiy7pUpNNmRk/dNFBNlnWpSOfNrJ5aNFBLLOtSkU6cOT3VNFD3WNalIh0583pqyUAts6xLRTpyFvTUPQNV5VmXinTk3NRTywaqi2ddKtKRs6inqtzwE4pnXSrSkdPUU10GqsazLhXpyFnSUz0GqpdnXSrSkXNPT9UMVJ1nXSrSkbOsp3oNVD/PulSk
            I6fK9T+oDNSAopw29cdrc6V6b/ekejf3pXr/DqR6xw6leo+OpHpXzkEOAhlUIJCFSgKB/HEliSGEKIGgBFESy/7Ph+terN4L47Y8+JCP23zIA5e8Alw+VkmAyx/hf3FwS3gog1cqx205iMBH2le0T3QAYQJ+CcIklkcOf3o4VPR6pD2kPchDDumconNE54CX8FAGF+kI
            QvCQ9hTtEe1DkIBXgiCJ5ZW7B0/9UtECaRdpF/IQIR0pOiI6glwJD2XgSIcQgIu0q2iXaA/8BO/OT2L5+rm/f/grRW9AmiPNIQ8h0qGiQ6JDiEp4KEMO6QB84EhzRXOiXfASvDsvieX1ruvvu4reiHQO6RzkIUA6UHRAdABhCQ9liJD2wYMc0jlF54jm4CZ4d24Sy9sn
            Jq74it6EdIR0BHnwkfYV7RPt45P3IShDiLQHLkRIR4qOiM4BT/DueBLLRvfDI88rejPSIdIh5MFD2lO0R7SHT94DvwwB0i5wCJEOFR0SHUEuwbvLJbH8+O3bs79Q9BakA6QDyIOLtKtol2gXn7wLXhl8pPn/zvXHr429oOittnP94l9frrOYvqJYzvU7L10a4jF9WrGc
            63e/PzNMCWm3neult+73UaN32M71wy8fHKrE9GXGcq7/+HLzM8r1Ttu5XvriVu1ATN9wLOd6/Nq3DRpPu2zn+tBv7/+H6N22c33p/KGHTkxfgCzneurdPw9Sy+yxnetbs41bRO+znes3D1+9Rtvuftu5nrt28Stq9IrtXP/jyI1z1OgHbOf66vH749SNVWY72N/WLo/T
            NtPFbCd78kqtSr9EepjtaF9+9NUDsmvMdrbv/K56jkZUL7Md7svHX/sT7b11ZjvdH116oxinX7ksp/ufVxtDtK8PMNvx7u6be5tGyaD1eI9eXGyS3bAe7+XrZ76mOTVsPd5Hfz9/jAbVSevxnrnxxnAQp5/TLMf7fN/wWZqCI9bjfeqVl35Dv3dGree7+5PJozRiL1jP
            99BHj/poxI5Zz/cHU1+PkT1hPd/NV0+9QmNw0nq+T5w4c57sKev5Pjb9QY1G7LT1fDdqCyNkz1jPd/c3o4Odcfrhz3K+m2NvHqT5PWc936/++uiHZM9bz3fP7Ke3yV6wnu+p74beor3hpvV8/+X+xdfpc8ai9XyfPdacJLtpPd/vz3zxb9rTlqzn+0r9zhztafes5/vO
            538bpz1t2Xq+v+t+p0F7WpXbzvetS33vkd3Fbee73hz6A+2XPdx2vnu6Bm6QXeO28/3g0ffdtBf3ctv5/uaT8eO0X9a57XzfvXzjLr2S9HPb+f7X7ffO0n45wP/PfEtHfSAHHhe5QyceuHGRe3QSgRcXeUQnq8CPi3wVnayGIC7y1XSyBsK4yNfQyVqI4iJfSyfrIBcX
            +Tpw5JgTtznAZGfcxoA95hQK/wU=
            """;
        private static ReadOnlySpan<uint> Start => [0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19];

        // as in the worker: the first page has the hash and the message schedule, the others the bytes
        private const int Page = 65536, Room = 16 * Page;

        private readonly SpawnJSObjectReference _instance;
        private readonly Uint8Array _hash, _room;
        private int _tail;                                                      // so many bytes in the room wait for the rest of their block
        private bool _finished, _disposed;

        /// <summary>How many bytes have been hashed. Compare it with the file's size before the hash is compared with anything.</summary>
        public long Length { get; private set; }

        private Sha256(SpawnJSObjectReference instance, Uint8Array hash, Uint8Array room) { _instance = instance; _hash = hash; _room = room; }

        /// <summary>Makes one ready. It holds about a megabyte until it is disposed.</summary>
        public static async Task<Sha256> Create()
        {
            var js = SpawnJSRuntime.Instance!;
            using var code = new MemoryStream();
            using (var packed = new DeflateStream(new MemoryStream(Convert.FromBase64String(Code)), CompressionMode.Decompress)) packed.CopyTo(code);
            using var bytes = new Uint8Array(code.ToArray());
            using var module = await js.CallAsync<Uint8Array, SpawnJSObjectReference>("WebAssembly.compile", bytes);
            using var size = js.New<SpawnJSObjectReference>("Object"); size.Set("initial", 1 + Room / Page);
            using var memory = js.New<SpawnJSObjectReference, SpawnJSObjectReference>("WebAssembly.Memory", size);
            using var page = js.New<SpawnJSObjectReference>("Object"); page.Set("memory", memory);
            using var imports = js.New<SpawnJSObjectReference>("Object"); imports.Set("page", page);
            var instance = js.New<SpawnJSObjectReference, SpawnJSObjectReference, SpawnJSObjectReference>("WebAssembly.Instance", module, imports);
            using var buffer = memory.Get<ArrayBuffer>("buffer");
            var sha = new Sha256(instance, new Uint8Array(buffer, 0, 32), new Uint8Array(buffer, Page, Room));
            var start = new byte[32];
            for (int i = 0; i < 8; i++) System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(start.AsSpan(i * 4), Start[i]);
            using var first = new Uint8Array(start); sha._hash.Set(first);
            return sha;
        }

        /// <summary>Hashes the next part, of any length. The bytes are read in Javascript and stay as they are.</summary>
        public void Append(Uint8Array data)
        {
            CheckOpen();
            long length = data.Length;
            for (long at = 0; at < length;)
            {
                int take = (int)Math.Min(length - at, Room - _tail);
                if (at == 0 && take == length) _room.Set(data, _tail);
                else { using var part = data.SubArray(at, at + take); _room.Set(part, _tail); }
                int there = _tail + take, full = there / 64 * 64;
                if (full > 0) _instance.CallVoid("exports.blocks", Page, full / 64);
                _tail = there - full;
                if (full > 0 && _tail > 0) { using var rest = _room.SubArray(full, there); _room.Set(rest); }
                at += take;
            }
            Length += length;
        }

        /// <summary>Hashes bytes of .NET's memory.</summary>
        public void Append(ReadOnlySpan<byte> data)
        {
            CheckOpen();
            if (data.Length == 0) return;
            using var bytes = new Uint8Array(data.ToArray());
            Append(bytes);
        }

        /// <summary>The hash of all parts, as 64 small hexadecimal digits. It is the last thing that can be asked.</summary>
        public string Finish()
        {
            CheckOpen();
            var end = new byte[_tail < 56 ? 64 - _tail : 128 - _tail];
            end[0] = 128;
            System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(end.AsSpan(end.Length - 8), Length * 8);
            long length = Length; Append(end); Length = length;
            _finished = true;
            var words = _hash.ReadBytes()!;                                     // eight numbers as the processor has them: the bytes of each stand the other way round
            for (int i = 0; i < 32; i += 4) System.Array.Reverse(words, i, 4);
            return Convert.ToHexStringLower(words);
        }

        private void CheckOpen()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_finished) throw new InvalidOperationException("SHA-256: it is finished");
        }

        /// <summary>Gives the memory back.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _hash.Dispose(); _room.Dispose(); _instance.Dispose();
        }
    }
}
