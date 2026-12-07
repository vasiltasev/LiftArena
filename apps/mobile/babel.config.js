// Expo's Babel preset with NativeWind's JSX transform, which turns `className="..."` into React Native styles.
module.exports = function (api) {
  api.cache(true);
  return {
    presets: [['babel-preset-expo', { jsxImportSource: 'nativewind' }], 'nativewind/babel'],
  };
};
