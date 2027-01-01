// Both APIs behind one origin, as Frontend/forms/proxy.conf.json does. The app asks for nothing else,
// and ng serve takes over 1 GB, which the Mac in CI does not have to spare.
//   node Mobile/scripts/proxy.mjs [port]   default 4200
// The simulator has no airplane mode. POST /offline drops every request of the app until
// POST /online; one with the header x-test still passes, so a test can look at the server meanwhile.
import { createServer, request } from 'node:http'
import { pipeline } from 'node:stream'

let offline = false
const streams = new Set()

createServer((incoming, answer) => {
  const { pathname } = new URL(incoming.url, 'http://localhost')
  if (incoming.method === 'POST' && (pathname === '/offline' || pathname === '/online')) {
    offline = pathname === '/offline'
    if (offline) for (const open of streams) open.destroy()
    return answer.writeHead(204).end()
  }
  if (!incoming.headers['x-test']) {
    if (offline) return incoming.socket.destroy()
    streams.add(incoming.socket)
    answer.on('close', () => streams.delete(incoming.socket))
  }
  const under = (path) => pathname === path || pathname.startsWith(path + '/')
  if (!under('/api')) return answer.writeHead(404).end()
  const port = under('/api/auth') ? 8100 : 8000
  const { method, url: path } = incoming
  const headers = { ...incoming.headers, host: `localhost:${port}` }
  const upstream = request({ host: '127.0.0.1', port, method, path, headers }, (response) => {
    answer.writeHead(response.statusCode, response.headers)
    // A live stream sends its headers long before its first event.
    answer.flushHeaders()
    pipeline(response, answer, () => {})
  })
  upstream.on('error', () => (answer.headersSent ? answer.destroy() : answer.writeHead(502).end()))
  // The app closed its live stream: the API must see that too.
  answer.on('close', () => upstream.destroy())
  incoming.pipe(upstream)
}).listen(Number(process.argv[2] ?? 4200))
