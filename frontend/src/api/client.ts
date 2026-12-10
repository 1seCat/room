import type { CsrfTokenResponse, ProblemDetails } from './types';

/**
 * Базовый адрес API. Пустая строка — тот же источник, что и страница (запросы идут через прокси).
 * Для раздельного размещения задаётся при сборке: VITE_API_BASE=https://api.example.ru
 */
export const API_BASE = ((import.meta.env.VITE_API_BASE as string | undefined) ?? '').replace(/\/+$/, '');

const CSRF_PATH = '/api/auth/csrf-token';

/** Ошибка API: статус и разобранный ProblemDetails. */
export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails;

  constructor(status: number, problem: ProblemDetails, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
  }

  get code(): string | undefined {
    return this.problem.code;
  }

  /** Ошибки по полям формы. */
  get fieldErrors(): Record<string, string[]> {
    return this.problem.errors ?? {};
  }
}

let csrfToken: string | null = null;
let csrfHeaderName = 'X-CSRF-Token';
let unauthorizedHandler: (() => void) | null = null;

/** Токен привязан к текущему пользователю, поэтому обновляется при каждом изменении сессии. */
export function rememberCsrfToken(token: string | null, headerName?: string): void {
  csrfToken = token;
  if (headerName) csrfHeaderName = headerName;
}

export function forgetCsrfToken(): void {
  csrfToken = null;
}

/** Вызывается, когда сервер ответил 401 — например, сессия истекла. */
export function setUnauthorizedHandler(handler: (() => void) | null): void {
  unauthorizedHandler = handler;
}

/** Человекочитаемое сообщение об ошибке для интерфейса. */
export function describeError(error: unknown): string {
  if (error instanceof ApiError) {
    const firstField = Object.values(error.fieldErrors)[0]?.[0];
    return firstField ?? error.problem.detail ?? error.problem.title ?? error.message;
  }
  if (error instanceof TypeError) return 'Нет соединения с сервером. Проверьте сеть и повторите попытку.';
  return error instanceof Error && error.message ? error.message : 'Неизвестная ошибка';
}

/** Ошибки запроса, подготовленные для формы: по полям и общее сообщение. */
export function errorDetails(error: unknown): { fields: Record<string, string>; form: string | null } {
  if (!(error instanceof ApiError)) return { fields: {}, form: describeError(error) };
  const fields: Record<string, string> = {};
  for (const [name, messages] of Object.entries(error.fieldErrors)) fields[name] = messages.join(' ');
  return { fields, form: Object.keys(fields).length === 0 ? describeError(error) : null };
}

/** Сообщения об ошибках одного поля, объединённые в строку. */
export function fieldError(error: unknown, field: string): string | null {
  if (!(error instanceof ApiError)) return null;
  return error.fieldErrors[field]?.join(' ') ?? null;
}

/**
 * Убирает из ошибок полей перечисленные: они относятся к уже изменённым значениям.
 * Если удалять нечего, возвращает тот же объект — состояние не меняется зря.
 */
export function omitErrors(errors: Record<string, string>, keys: Iterable<string>): Record<string, string> {
  let next: Record<string, string> | null = null;
  for (const key of keys) {
    if (!(key in errors)) continue;
    next ??= { ...errors };
    delete next[key];
  }
  return next ?? errors;
}

function isSafe(method: string): boolean {
  return method === 'GET' || method === 'HEAD' || method === 'OPTIONS';
}

async function fetchCsrfToken(): Promise<string> {
  const response = await fetch(`${API_BASE}${CSRF_PATH}`, { credentials: 'include' });
  if (!response.ok) throw new Error('Не удалось получить CSRF-токен');
  const data = (await response.json()) as CsrfTokenResponse;
  rememberCsrfToken(data.requestToken, data.headerName);
  return data.requestToken;
}

async function parseProblem(response: Response): Promise<ProblemDetails> {
  try {
    return (await response.json()) as ProblemDetails;
  } catch {
    return { status: response.status, title: response.statusText };
  }
}

function problemMessage(problem: ProblemDetails): string {
  return problem.detail ? `${problem.title}: ${problem.detail}`.replace(/: $/, '') : (problem.title ?? 'Ошибка запроса');
}

/**
 * Выполняет запрос к API.
 * Cookie сессии отправляются всегда; изменяющие запросы подписываются CSRF-токеном.
 * Если токен устарел (например, сменился пользователь), запрос один раз повторяется с новым токеном.
 */
export async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  const isForm = body instanceof FormData;
  let payload: BodyInit | undefined;
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (isForm) payload = body;
  else if (body !== undefined) {
    headers['Content-Type'] = 'application/json';
    payload = JSON.stringify(body);
  }
  if (!isSafe(method)) {
    if (!csrfToken) await fetchCsrfToken();
    headers[csrfHeaderName] = csrfToken ?? '';
  }

  const response = await fetch(`${API_BASE}${path}`, { method, headers, body: payload, credentials: 'include' });

  // Токен мог устареть после смены пользователя. Форму повторно отправить нельзя — поток уже прочитан.
  if (response.status === 400 && !isSafe(method) && !isForm) {
    const problem = await parseProblem(response);
    if (problem.code === 'csrf_token_invalid') {
      forgetCsrfToken();
      return request<T>(method, path, body);
    }
    throw new ApiError(response.status, problem, problemMessage(problem));
  }

  if (response.status === 401) unauthorizedHandler?.();

  if (!response.ok) {
    const problem = await parseProblem(response);
    throw new ApiError(response.status, problem, problemMessage(problem));
  }
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}
