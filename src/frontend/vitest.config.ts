import { fileURLToPath } from 'node:url';
import { defineConfig, mergeConfig } from 'vitest/config';
import viteConfig from './vite.config.ts';

// Test-only file access: the frontend itself, plus the committed evaluation artifacts read (never written) by
// src/pages/evaluation/evaluationView.artifact.test.ts. The dev server and production build are unaffected.
const frontendRoot = fileURLToPath(new URL('.', import.meta.url));
const evaluationArtifacts = fileURLToPath(new URL('../../artifacts/evaluation', import.meta.url));

export default mergeConfig(
  viteConfig,
  defineConfig({
    server: { fs: { allow: [frontendRoot, evaluationArtifacts] } },
    test: {
      environment: 'jsdom',
      setupFiles: ['./src/test/setup.ts'],
      include: ['src/**/*.test.{ts,tsx}'],
    },
  }),
);
