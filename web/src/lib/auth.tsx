import { useQueryClient } from '@tanstack/react-query'
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { api, sessionKey, setToken, setUnauthorizedHandler } from './api'
import type { LoginResult, User } from './types'

interface Session { accessToken: string; expiresAt: string; user: User }
interface AuthValue {
  user: User | null
  isAdmin: boolean
  expiresAt: string | null
  login: (userName: string, password: string) => Promise<void>
  logout: () => void
}

const AuthContext = createContext<AuthValue | null>(null)

// sessionStorage keeps the 30-minute access token per tab only; there is no refresh token.
function readSession(): Session | null {
  try {
    const value = JSON.parse(sessionStorage.getItem(sessionKey) ?? 'null') as Session | null
    return value && new Date(value.expiresAt).getTime() > Date.now() ? value : null
  } catch {
    return null
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient()
  const [session, setSession] = useState<Session | null>(() => {
    const restored = readSession()
    setToken(restored?.accessToken ?? null)
    return restored
  })

  const logout = useCallback(() => {
    try { sessionStorage.removeItem(sessionKey) } catch { /* storage unavailable */ }
    setToken(null)
    setSession(null)
    queryClient.clear()
  }, [queryClient])

  useEffect(() => {
    setUnauthorizedHandler(logout)
    return () => setUnauthorizedHandler(null)
  }, [logout])

  useEffect(() => {
    if (!session) return
    const timer = setTimeout(logout, new Date(session.expiresAt).getTime() - Date.now())
    return () => clearTimeout(timer)
  }, [session, logout])

  const login = useCallback(async (userName: string, password: string) => {
    const result = await api<LoginResult>('/auth/login', { method: 'POST', body: { userName, password } })
    const next = { accessToken: result.accessToken, expiresAt: result.expiresAt, user: result.user }
    setToken(next.accessToken)
    try { sessionStorage.setItem(sessionKey, JSON.stringify(next)) } catch { /* storage unavailable */ }
    setSession(next)
  }, [])

  const value = useMemo<AuthValue>(() => ({
    user: session?.user ?? null,
    isAdmin: session?.user.role === 'Admin',
    expiresAt: session?.expiresAt ?? null,
    login,
    logout,
  }), [session, login, logout])

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth() {
  const value = useContext(AuthContext)
  if (!value) throw new Error('useAuth must be used inside AuthProvider')
  return value
}
