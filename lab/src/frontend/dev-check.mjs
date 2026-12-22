import { createServer } from 'vite'

const ports = process.argv.slice(2)
if (ports.length !== 2 || ports.some(value =>
  !/^[1-9]\d{0,4}$/.test(value) || Number(value) > 65535 || ['5080', '5173'].includes(value)
) || ports[0] === ports[1]) {
  throw new Error('Expected two distinct ports (API, frontend) from 1 to 65535, excluding 5080 and 5173.')
}

const [apiPort, frontendPort] = ports
const target = `http://localhost:${apiPort}`
const server = await createServer({
  server: {
    port: Number(frontendPort),
    strictPort: true,
    proxy: { '/api': target },
  },
})
await server.listen()
console.log(`/api -> ${target}`)
server.printUrls()
