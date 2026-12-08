/** Typed API client generated from the OpenAPI document, plus the fetcher the apps configure once. */
export * from './generated/endpoints';
export * from './generated/model';
export {
  ApiError,
  apiFetch,
  configureApi,
  exchangeRefreshToken,
  type ApiConfig,
  type ProblemDetails,
  type RefreshedTokens,
  type RefreshOutcome,
  type RefreshResult,
} from './fetcher';
