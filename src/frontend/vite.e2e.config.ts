import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Browser-test server (SM-07, D97): its own loopback port, proxying to the isolated E2E API on 5181. Never 5173/5080.
const e2e = {
  host: '127.0.0.1',
  port: 5175,
  strictPort: true,
  proxy: {
    '/api': { target: 'http://127.0.0.1:5181', changeOrigin: false },
  },
} as const;

export default defineConfig({
  plugins: [react()],
  cacheDir: 'node_modules/.vite-e2e',
  server: e2e,
  preview: e2e,
});
