// src/lib/api.js
import { trackEvent } from "./telemetry";
import { LEAGUE_HEADER_NAME, LEAGUE_STORAGE_KEY, ErrorCodes, ERROR_MESSAGES } from "./constants";

export function apiBase() {
  if (import.meta.env.DEV) {
    const b = import.meta.env.VITE_API_BASE_URL;
    return b && b.trim() ? b.trim().replace(/\/+$/, "") : "";
  }
  return "";
}

function isLeagueScoped(path) {
  const endpoint = path.split("?")[0];
  if (["/api/global/leagues", "/api/globaladmins", "/api/users"].some((prefix) => endpoint.startsWith(`${prefix}/`))) return false;
  return ![
    "/api/me", "/api/leagues", "/api/global/leagues", "/api/globaladmins",
    "/api/users", "/api/accessrequests/mine", "/api/ping", "/api/storage/health",
  ].includes(endpoint);
}

function isNonJsonBody(body) {
  return (
    (typeof FormData !== "undefined" && body instanceof FormData) ||
    (typeof Blob !== "undefined" && body instanceof Blob) ||
    (typeof ArrayBuffer !== "undefined" && body instanceof ArrayBuffer) ||
    (typeof URLSearchParams !== "undefined" && body instanceof URLSearchParams)
  );
}

function getResponseHeader(res, name) {
  try {
    return res?.headers?.get?.(name) || null;
  } catch {
    return null;
  }
}

export async function apiFetch(path, options = {}) {
  const { leagueId: requestedLeague, ...fetchOptions } = options;
  const selectedLeague = (localStorage.getItem(LEAGUE_STORAGE_KEY) || "").trim();
  const leagueScoped = isLeagueScoped(path);
  if (leagueScoped && requestedLeague && selectedLeague && requestedLeague !== selectedLeague) {
    throw new DOMException("The selected league changed. Reload this view.", "AbortError");
  }
  const base = apiBase();
  const url = base ? `${base}${path}` : path;

  const headers = new Headers(options.headers || {});

  // Always attach the selected league id
  const leagueId = requestedLeague ?? (leagueScoped ? selectedLeague : "");
  if (leagueId && !headers.has(LEAGUE_HEADER_NAME)) {
    headers.set(LEAGUE_HEADER_NAME, leagueId);
  }

  // Only default Content-Type for JSON-ish requests.
  // DO NOT set Content-Type for FormData; browser must set boundary.
  const body = options.body;
  if (body != null && !headers.has("Content-Type") && !isNonJsonBody(body)) {
    headers.set("Content-Type", "application/json");
  }

  const started = performance.now();
  const correlationId = globalThis.crypto?.randomUUID?.();
  if (correlationId) headers.set("x-correlation-id", correlationId);
  let res;
  try {
    res = await fetch(url, {
    ...fetchOptions,
    headers,
      credentials: "include",
    });
  } catch (error) {
    trackEvent("api_request", { endpoint: path.split("?")[0].split("/").slice(0, 3).join("/"),
      method: fetchOptions.method || "GET", outcome: error.name === "AbortError" ? "aborted" : "network_error", correlationId },
      { durationMs: performance.now() - started });
    throw error;
  }

  const text = await res.text();
  if (leagueScoped && selectedLeague !== (localStorage.getItem(LEAGUE_STORAGE_KEY) || "").trim()) {
    throw new DOMException("Discarded a response from the previous league.", "AbortError");
  }
  trackEvent("api_request", { endpoint: path.split("?")[0].split("/").slice(0, 3).join("/"),
    method: fetchOptions.method || "GET", status: res.status, correlationId }, { durationMs: performance.now() - started });
  let data = null;
  try {
    data = text ? JSON.parse(text) : null;
  } catch {
    data = text;
  }

  if (!res.ok) {
    const err = data?.error;
    const responseText = typeof data === "string" ? data : text || "";
    const requestId = err?.details?.requestId || getResponseHeader(res, "x-correlation-id") || getResponseHeader(res, "x-ms-request-id") || null;
    const middlewareRequestId = getResponseHeader(res, "x-ms-middleware-request-id") || null;

    // Extract error code and message
    const errorCode = typeof err === "object" && err?.code ? err.code : null;
    const rawMessage = typeof data === "string" ? data : "";
    const isHtml = /^\s*(?:<!doctype\s+html|<html\b|<head\b|<body\b)/i.test(rawMessage) ||
      (typeof rawMessage === "string" && /^\s*</.test(rawMessage) && /<\/(?:html|body|title|h1)>/i.test(rawMessage));
    const fallback = res.status === 401 ? "Please sign in to continue." : "Request failed";
    const errorMessage = (typeof err === "string" ? err : err?.message) ||
      (rawMessage && !isHtml && res.status !== 401 ? rawMessage : fallback);

    // Use user-friendly message if available for this error code
    const friendlyMessage = errorCode && ERROR_MESSAGES[errorCode]
      ? ERROR_MESSAGES[errorCode]
      : errorMessage;

    // Create error object with structured information
    const error = new Error(friendlyMessage);
    error.status = res.status;
    error.code = errorCode;
    error.originalMessage = errorMessage;
    error.details = err?.details || null;
    error.requestId = requestId;
    error.middlewareRequestId = middlewareRequestId;
    error.responseText = responseText;
    error.response = data;

    // Any authenticated request can discover that the EasyAuth session has
    // expired. Notify the session boundary so the shell can clear stale
    // tenant state instead of leaving the user on a broken dashboard.
    if (res.status === 401 && typeof window !== "undefined") {
      window.dispatchEvent(new CustomEvent("gameswap:session-expired", {
        detail: { message: friendlyMessage, requestId },
      }));
    }

    throw error;
  }

  if (data && typeof data === "object" && "data" in data) return data.data;
  return data;
}
