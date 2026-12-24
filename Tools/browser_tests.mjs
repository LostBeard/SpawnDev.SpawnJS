// The Demo's test suite in the real Safari, on a Mac, or in Firefox or Chrome: [BROWSER=firefox|chrome] node Tools/browser_tests.mjs <published wwwroot> [filter]
// Serves the page itself, cross-origin isolated (require-corp: Safari does not know credentialless), and drives the browser over WebDriver ("sudo safaridriver --enable" once; geckodriver, chromedriver). WebDriver has no access to the console,
// so the served page keeps its lines.
import http from 'node:http'; import fs from 'node:fs'; import path from 'node:path'; import { spawn } from 'node:child_process'
const root = path.resolve(process.argv[2]), filter = process.argv[3] ?? '', port = 8123, driverPort = 4456, sleep = s => new Promise(r => setTimeout(r, s * 1000))
const types = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.wasm': 'application/wasm', '.json': 'application/json', '.css': 'text/css', '.dat': 'application/octet-stream' }
const keep = `<script>self.__lines = []; for (const k of ['log', 'warn', 'error', 'info']) { const f = console[k]; console[k] = (...a) => { self.__lines.push(a.map(String).join(' ')); f.apply(console, a) } } addEventListener('error', e => self.__lines.push('PAGE ERROR ' + e.message)); addEventListener('unhandledrejection', e => self.__lines.push('UNHANDLED ' + e.reason))</script>`
http.createServer((q, r) => {
  let file = path.join(root, decodeURIComponent(new URL(q.url, 'http://x').pathname)); if (!file.startsWith(root)) { r.writeHead(403).end(); return }
  if (!fs.existsSync(file) || fs.statSync(file).isDirectory()) { if (path.extname(file)) { r.writeHead(404).end(); return } file = path.join(root, 'index.html') }
  let body = fs.readFileSync(file); if (file.endsWith('index.html')) body = Buffer.from(body.toString().replace(/<head[^>]*>/i, m => m + keep))
  r.writeHead(200, { 'Content-Type': types[path.extname(file)] ?? 'application/octet-stream', 'Cross-Origin-Opener-Policy': 'same-origin', 'Cross-Origin-Embedder-Policy': 'require-corp', 'Cross-Origin-Resource-Policy': 'same-origin', 'Cache-Control': 'no-store' }).end(body)
}).listen(port, '127.0.0.1')
const which = process.env.BROWSER ?? 'safari', at = (folder, name) => folder ? path.join(folder, name) : name
const driver = { safari: () => spawn('safaridriver', ['-p', `${driverPort}`], { stdio: 'ignore' }), firefox: () => spawn(at(process.env.GECKOWEBDRIVER, 'geckodriver'), ['--port', `${driverPort}`], { stdio: 'ignore' }), chrome: () => spawn(at(process.env.CHROMEWEBDRIVER, 'chromedriver'), [`--port=${driverPort}`], { stdio: 'ignore' }) }[which](); await sleep(2)
const call = async (method, at, body) => { const r = await fetch(`http://localhost:${driverPort}${at}`, { method, headers: { 'content-type': 'application/json' }, body: body && JSON.stringify(body) }), j = await r.json(); if (j.value?.error) throw new Error(`${j.value.error}: ${j.value.message}`); return j.value }
let failed = 1, session = ''
try {
  const s = await call('POST', '/session', { capabilities: { alwaysMatch: { safari: { browserName: 'safari' }, firefox: { browserName: 'firefox', 'moz:firefoxOptions': { args: ['-headless'] } }, chrome: { browserName: 'chrome', 'goog:chromeOptions': { args: ['--headless=new'] } } }[which] } }); session = `/session/${s.sessionId}`; console.log(`${which} ${s.capabilities.browserVersion} on ${s.capabilities['safari:platformVersion'] ?? s.capabilities.platformName}`)
  await call('POST', session + '/url', { url: `http://localhost:${port}/?tests=${encodeURIComponent(filter)}` }); let seen = 0, last = Date.now(), end = false
  while (!end && Date.now() - last < 120000) {
    await sleep(1); const lines = await call('POST', session + '/execute/sync', { script: `return [self.crossOriginIsolated, ...self.__lines.slice(${seen})]`, args: [] }); if (!seen) console.log(`cross-origin isolated: ${lines[0]}`)
    for (const l of lines.slice(1)) { seen++; last = Date.now(); const t = /TEST: ?(.*)/.exec(l); if (t) { const [name, result, ms, ...why] = t[1].split('|'); console.log(`  ${result.toUpperCase().padEnd(5)} ${name} (${ms} ms)${why.length ? '\n        ' + why.join('|').slice(0, 400) : ''}`) } else if (/\[report\]|PAGE ERROR|UNHANDLED/.test(l)) console.log('  ' + l.slice(0, 400)); if (/RESULTS:/.test(l)) { console.log(l); end = true; failed = +(/(\d+) *failed|failed[:=] *(\d+)/i.exec(l)?.slice(1).find(Boolean) ?? 0) } }
  }
  if (!end) console.log('NO END: nothing was said for 120 s')
} catch (e) { console.log('FAILED ' + e.message) } finally { if (session) await call('DELETE', session).catch(() => {}); driver.kill() }
process.exit(failed ? 1 : 0)
