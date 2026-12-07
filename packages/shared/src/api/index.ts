/** Typed API client generated from the OpenAPI document, plus the fetcher the apps configure once. */
export * from './generated/endpoints';
export * from './generated/model';
export { ApiError, apiFetch, configureApi, type ApiConfig, type ProblemDetails } from './fetcher';
