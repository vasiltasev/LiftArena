import { defineConfig } from 'orval';

/**
 * Generates the typed API client from the backend's OpenAPI document (written by every API build).
 * Function names come from the endpoints' operationIds (WithName in C#): GetPublicGym → getPublicGym / useGetPublicGym.
 * Output is gitignored and regenerated on `pnpm install` / `pnpm generate`.
 */
export default defineConfig({
  liftarena: {
    input: { target: './openapi/liftarena.json' },
    output: {
      target: './src/api/generated/endpoints.ts',
      schemas: './src/api/generated/model',
      client: 'react-query',
      httpClient: 'fetch',
      clean: true,
      override: {
        // All requests go through our fetcher: base URL, language, login token, ProblemDetails → ApiError.
        mutator: { path: './src/api/fetcher.ts', name: 'apiFetch' },
        // Return the body directly; failures are thrown as ApiError instead of returned as a status union.
        fetch: { includeHttpResponseReturnType: false },
      },
    },
  },
});
