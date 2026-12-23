import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

const api = process.env.SUDOSYS_API ?? 'http://localhost:5140';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    // changeOrigin fica desligado: a API vê Host = origem do navegador, então a checagem de Origin
    // passa sem configurar origens extras, e o cookie (Path=/auth) continua no mesmo caminho.
    proxy: Object.fromEntries(
      ['^/auth/', '^/setup', '^/me$', '^/companies', '^/employees', '^/health$'].map((path) => [
        path,
        { target: api, changeOrigin: false },
      ]),
    ),
  },
});
