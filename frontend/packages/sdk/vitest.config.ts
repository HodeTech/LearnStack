import { fileURLToPath } from 'node:url';

import { defineConfig } from 'vitest/config';

export default defineConfig({
  resolve: {
    alias: { '#server-only': fileURLToPath(new URL('./src/server-marker.ts', import.meta.url)) },
  },
  test: { environment: 'node', globals: false, include: ['src/**/*.test.ts'], restoreMocks: true },
});
