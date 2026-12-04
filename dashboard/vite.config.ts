import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

const target = `http://127.0.0.1:${process.env.API_PORT ?? 8081}`;

export default defineConfig({
  plugins: [react()],
  server: {
    proxy: {
      '/api': target,
      '/hubs': { target, ws: true },
    },
  },
  test: { environment: 'jsdom', setupFiles: ['./src/setupTests.ts'] },
});
