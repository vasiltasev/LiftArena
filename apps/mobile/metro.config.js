// Metro (the React Native bundler) for a pnpm monorepo, plus NativeWind.
const path = require('node:path');
const { getDefaultConfig } = require('expo/metro-config');
const { withNativeWind } = require('nativewind/metro');

const projectRoot = __dirname;

// getDefaultConfig already watches the whole workspace and follows pnpm's symlinks, so packages/shared is bundled
// from source.
const config = getDefaultConfig(projectRoot);

// packages/shared has its own node_modules (for its own tests). Code in it must still use *this app's* React, React
// Native and TanStack Query: a second copy would break hooks ("Invalid hook call") and providers ("No QueryClient
// set"). Same idea as `resolve.dedupe` in the web app's vite.config.ts.
const singletons = new Set(['react', 'react-native', '@tanstack/react-query']);
const appOrigin = path.join(projectRoot, 'package.json');

config.resolver.resolveRequest = (context, moduleName, platform) => {
  const root = moduleName.startsWith('@') ? moduleName.split('/').slice(0, 2).join('/') : moduleName.split('/')[0];
  if (singletons.has(root)) {
    return context.resolveRequest({ ...context, originModulePath: appOrigin }, moduleName, platform);
  }
  return context.resolveRequest(context, moduleName, platform);
};

module.exports = withNativeWind(config, { input: './src/global.css' });
