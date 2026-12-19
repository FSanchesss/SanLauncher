import { build } from 'esbuild'
await build({
  entryPoints: ['sanglass.tsx'], bundle: true, minify: true, format: 'iife', target: 'chrome120',
  jsx: 'automatic', define: { 'process.env.NODE_ENV': '"production"' }, legalComments: 'eof',
  banner: { js: '/* Liquid Glass UI (c) 2026 Bilal Abdullah Gürşen, MIT, github.com/bilalgursen/liquid-glass. React (c) Meta, MIT. Bundled for SanLauncher (tools/liquid-glass). */' },
  outfile: process.argv[2], logLevel: 'warning', nodePaths: [new URL('./node_modules', import.meta.url).pathname.replace(/^\/([A-Z]:)/, '$1')],
})
