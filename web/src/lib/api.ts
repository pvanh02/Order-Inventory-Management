export interface Problem {
  status: number
  title?: string
  detail?: string
  errorCode?: string
  traceId?: string
  orderId?: number
  errors?: Record<string, string[]>
}

export class ApiError extends Error {
  readonly problem: Problem
  constructor(problem: Problem) {
    super(problem.detail ?? problem.title ?? `HTTP ${problem.status}`)
    this.problem = problem
  }
}

const TOKEN_KEY = 'oi.session'
let token: string | null = null
let onUnauthorized: (() => void) | null = null

export function setToken(value: string | null) { token = value }
export function setUnauthorizedHandler(handler: (() => void) | null) { onUnauthorized = handler }
export const sessionKey = TOKEN_KEY

type Query = Record<string, string | number | boolean | null | undefined>

export function withQuery(path: string, query?: Query) {
  if (!query) return path
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(query)) if (value !== undefined && value !== null && value !== '') params.set(key, String(value))
  const text = params.toString()
  return text ? `${path}?${text}` : path
}

export async function api<T>(path: string, init: { method?: string; body?: unknown; query?: Query; headers?: Record<string, string> } = {}): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json', ...init.headers }
  if (token) headers.Authorization = `Bearer ${token}`
  if (init.body !== undefined) headers['Content-Type'] = 'application/json'
  let response: Response
  try {
    response = await fetch(withQuery(`/api/v1${path}`, init.query), {
      method: init.method ?? 'GET',
      headers,
      body: init.body === undefined ? undefined : JSON.stringify(init.body),
    })
  } catch {
    throw new ApiError({ status: 0, detail: 'Không kết nối được API. Kiểm tra API đã chạy chưa.' })
  }
  if (response.status === 401 && token) onUnauthorized?.()
  if (!response.ok) {
    let problem: Problem = { status: response.status }
    try { problem = { ...(await response.json()), status: response.status } } catch { /* non-JSON error body */ }
    throw new ApiError(problem)
  }
  if (response.status === 204) return undefined as T
  return (await response.json()) as T
}
