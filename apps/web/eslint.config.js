// The workspace rules plus React's: hooks must be called unconditionally and list their dependencies.
import reactHooks from 'eslint-plugin-react-hooks';
import tseslint from 'typescript-eslint';
import workspace from '../../eslint.config.js';

export default tseslint.config({ ignores: ['dist/**'] }, ...workspace, reactHooks.configs.flat['recommended-latest']);
