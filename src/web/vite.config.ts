import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': {
        target: process.env.VITE_API_URL || 'http://localhost:5088',
        changeOrigin: true
      },
      '/mcp': {
        target: process.env.VITE_API_URL || 'http://localhost:5088',
        changeOrigin: true
      },
      '/health': {
        target: process.env.VITE_API_URL || 'http://localhost:5088',
        changeOrigin: true
      }
    }
  }
});
