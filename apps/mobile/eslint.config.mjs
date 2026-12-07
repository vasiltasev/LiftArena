// The workspace rules plus React's hooks rules; config files are CommonJS (Metro / Babel / Tailwind require it).
import reactHooks from 'eslint-plugin-react-hooks';
import tseslint from 'typescript-eslint';
import workspace from '../../eslint.config.js';

export default tseslint.config(
  { ignores: ['.expo/**', 'android/**', 'ios/**', 'dist/**', 'expo-env.d.ts'] },
  ...workspace,
  reactHooks.configs.flat['recommended-latest'],
  {
    files: ['*.config.js'],
    languageOptions: { sourceType: 'commonjs', globals: { module: 'writable', require: 'readonly', __dirname: 'readonly' } },
    rules: { '@typescript-eslint/no-require-imports': 'off' },
  },
  // jest.mock factories run before imports (Jest hoists them), so they must use require().
  { files: ['src/test/**', '**/*.test.{ts,tsx}'], rules: { '@typescript-eslint/no-require-imports': 'off' } },
);
