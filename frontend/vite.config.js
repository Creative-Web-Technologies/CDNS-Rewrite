import react from '@vitejs/plugin-react'
import svgr from 'vite-plugin-svgr'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [
    svgr({
      // Process files imported as "*.svg?react"
      include: '**/*.svg?react',
      svgrOptions: {
        svgo: true,
        svgoConfig: {
          plugins: [
            {
              name: 'preset-default',
              params: {
                overrides: {
                  // Keep viewBox so nested SVGs size correctly
                  removeViewBox: false,
                  // Preserve IDs (ship-smoke, crane-hoist, etc.) for CSS animation
                  cleanupIds: false,
                },
              },
            },
          ],
        },
      },
    }),
    react(),
  ],
  build: {
    rolldownOptions: {
      output: {
        // Vite 8 / Rolldown code splitting (replaces the legacy manualChunks).
        // Higher priority groups claim their modules first, so React is never
        // pulled into vendor-charts through recharts' dependencies.
        codeSplitting: {
          groups: [
            {
              name: 'vendor-react',
              test: /[\\/]node_modules[\\/](react|react-dom|react-router|react-router-dom|scheduler)[\\/]/,
              priority: 40,
            },
            {
              name: 'vendor-motion',
              test: /[\\/]node_modules[\\/](motion|motion-dom|motion-utils|framer-motion)[\\/]/,
              priority: 30,
            },
            {
              name: 'vendor-icons',
              test: /[\\/]node_modules[\\/]lucide-react[\\/]/,
              priority: 30,
            },
            {
              name: 'vendor-charts',
              test: /[\\/]node_modules[\\/](recharts|d3-[^\\/]+|victory-vendor|internmap|decimal\.js-light|@reduxjs[\\/]toolkit|redux|redux-thunk|react-redux|reselect|immer|es-toolkit|eventemitter3|tiny-invariant|use-sync-external-store|react-is|clsx)[\\/]/,
              priority: 20,
            },
          ],
        },
      },
    },
  },
  server: {
    proxy: {
      '/api': {
        target: 'http://localhost:5030',
        changeOrigin: false,
      },
    },
  },
})
