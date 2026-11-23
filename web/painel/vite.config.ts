import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// No desenvolvimento (npm run dev), o Vite repassa /api e /hubs para o servidor .NET.
// O build vai direto para Server.Api/wwwroot: um único `dotnet run` serve a API e o painel.
const server = 'http://localhost:5180';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': server,
      '/openapi': server,
      '/hubs': { target: server, ws: true },
    },
  },
  build: {
    outDir: '../../Server.Api/wwwroot',
    emptyOutDir: true,
    // Painel interno, carregado uma vez por técnico: ~1,2 MB (340 kB comprimido, quase tudo Mantine e gráficos) é aceitável.
    chunkSizeWarningLimit: 1500,
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/test/setup.ts'],
    css: false,
  },
});
