import { HttpContextToken } from '@angular/common/http';

/** Marks requests that require the in-memory access token. Public API calls stay anonymous. */
export const AUTHENTICATED_API_REQUEST = new HttpContextToken<boolean>(() => false);

/** Prevents session restoration's /me validation request from starting another refresh. */
export const SKIP_AUTH_REFRESH = new HttpContextToken<boolean>(() => false);

/** Ensures a request is retried no more than once after a successful refresh. */
export const RETRIED_AFTER_REFRESH = new HttpContextToken<boolean>(() => false);
