import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Loopback only (ARCHITECTURE/SECURITY): never 0.0.0.0, fail instead of picking another port.
const loopback = {
  host: '127.0.0.1',
  port: 5173,
  strictPort: true,
  proxy: {
    '/api': { target: 'http://127.0.0.1:5080', changeOrigin: false },
  },
} as const;

export default defineConfig({
  plugins: [react()],
  server: loopback,
  preview: loopback,
});
