import { defineConfig } from 'vitest/config'
import vue from '@vitejs/plugin-vue'
import ui from '@nuxt/ui/vite'

// Built into the server's wwwroot, which serves it; `npm run dev` serves it here and sends /api to a running server
export default defineConfig({
  plugins: [
    vue(),
    ui({
      // Light or dark is ours (composables/useAppearance.ts), as index.html applies it before anything draws
      colorMode: false,
      ui: {
        colors: { primary: 'green', neutral: 'slate' },
      },
      // Every icon is bundled from the installed Lucide collection, so the page never fetches one: Naqel sends
      // nothing anywhere the user didn't ask for. The scan reads TypeScript too, where icons are chosen by name, such as
      // an engine's (lib/facts.ts)
      icon: {
        clientBundle: {
          scan: {
            globInclude: ['**/*.{vue,ts}'],
            globExclude: ['node_modules', 'dist', 'build', 'coverage', 'test', 'tests', 'e2e', '.*', '**/*.test.ts', '**/*.d.ts'],
          },
        },
      },
      dts: true,
    }),
  ],
  // vue-i18n without its own message compiler, as messages are ICU, compiled by FormatJS (src/i18n), and without its
  // legacy API
  resolve: {
    alias: { 'vue-i18n': 'vue-i18n/dist/vue-i18n.runtime.esm-bundler.js' },
  },
  define: {
    __VUE_I18N_FULL_INSTALL__: true,
    __VUE_I18N_LEGACY_API__: false,
    __INTLIFY_PROD_DEVTOOLS__: false,
  },
  build: {
    outDir: '../Naqel.Server/wwwroot',
    emptyOutDir: true,
    // The libraries in files of their own, which browsers keep across versions of Naqel's own code: the languages'
    // (vue-i18n and FormatJS) apart from the rest, as each is close to the limit below
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            { name: 'languages', test: /node_modules[\\/](vue-i18n|@intlify|intl-messageformat|@formatjs)[\\/]/, priority: 1 },
            { name: 'libraries', test: /node_modules[\\/]/ },
          ],
        },
      },
    },
    chunkSizeWarningLimit: 900,
  },
  server: {
    proxy: {
      '/api': { target: process.env.NAQEL_SERVER ?? 'http://localhost:5080', ws: true },
    },
  },
  test: {
    environment: 'jsdom',
    include: ['src/**/*.test.ts'],
  },
})
