/**
 * Where the API lives. Empty in development: requests go to the app's own origin and Vite proxies /api to the .NET API
 * (vite.config.ts). A deployed build sets VITE_API_URL (e.g. the Azure Container Apps address) at build time.
 */
export const apiBaseUrl: string = (import.meta.env.VITE_API_URL ?? '').replace(/\/+$/, '');
