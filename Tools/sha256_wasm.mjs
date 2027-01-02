// The text Sha256.Code: the WebAssembly that Sha256Worker's script puts together, deflated, as base64. node tools/sha256_wasm.mjs   (checks it against node's own SHA-256, then prints it)
import fs from 'node:fs'; import crypto from 'node:crypto'; import zlib from 'node:zlib'
const cs = fs.readFileSync(new URL('../SpawnDev.SpawnJS/Toolbox/Sha256Worker.cs', import.meta.url), 'utf8')
const { code, H } = new Function(cs.slice(cs.indexOf('const K = ['), cs.indexOf('const PAGE = 65536')) + '; return { code: compile(), H }')()
const memory = new WebAssembly.Memory({ initial: 17 }), { blocks } = new WebAssembly.Instance(new WebAssembly.Module(code), { page: { memory } }).exports
const hash = new Uint32Array(memory.buffer, 0, 8), room = Buffer.from(memory.buffer, 65536, 1 << 20), part = crypto.randomBytes(1 << 20); hash.set(H)
part.copy(room); blocks(65536, 16384); room.fill(0, 0, 64); room[0] = 128; room.writeBigUInt64BE(8n << 20n, 56); blocks(65536, 1)
const got = [...hash].map(v => v.toString(16).padStart(8, '0')).join(''), want = crypto.createHash('sha256').update(part).digest('hex')
if (got !== want) { console.error(`${got}, not ${want}`); process.exit(1) }
console.log(zlib.deflateRawSync(code, { level: 9 }).toString('base64'))
