// Jest with Expo's preset (runs React Native code in Node with the native modules mocked).
const path = require('node:path');

// Same reason as metro.config.js: code from packages/shared must use this app's copy of these libraries.
const fromApp = (name) => path.dirname(require.resolve(`${name}/package.json`, { paths: [__dirname] }));

/** @type {import('jest').Config} */
module.exports = {
  preset: 'jest-expo',
  setupFiles: ['<rootDir>/src/test/setup.ts'],
  moduleNameMapper: {
    '^@/(.*)$': '<rootDir>/src/$1',
    '^react$': fromApp('react'),
    '^@tanstack/react-query$': fromApp('@tanstack/react-query'),
    // Its "react-native" export is an .mjs file, which the Expo transform doesn't cover; tests use the CommonJS build.
    '^lucide-react-native$': '<rootDir>/node_modules/lucide-react-native/dist/cjs/lucide-react-native.js',
  },
  // React Native libraries (and culori and @noble/hashes, ES modules only) ship untranspiled code; let Babel transform them (pnpm keeps
  // packages under .pnpm/).
  transformIgnorePatterns: [
    'node_modules/(?!(?:\\.pnpm/[^/]+/node_modules/)?((jest-)?react-native|@react-native(-community)?|expo(nent)?|@expo(nent)?/.*|@expo-google-fonts/.*|react-navigation|@react-navigation/.*|react-native-svg|lucide-react-native|nativewind|react-native-css-interop|culori|@noble/hashes))',
  ],
  testPathIgnorePatterns: ['/node_modules/', '/.expo/'],
  // The first test of a file also loads its screens; on a busy CI runner that took over Jest's default 5 s (#121).
  testTimeout: 15000,
};
