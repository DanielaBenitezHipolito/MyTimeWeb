import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { api, LOGOUT_EVENT, tokenStore } from './api'
import type { AuthResponse, User } from './api'

interface AuthValue {
  user: User | null
  loading: boolean
  signIn: (r: AuthResponse) => void
  signOut: () => void
  setUser: (u: User) => void
}

const AuthContext = createContext<AuthValue | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<User | null>(null)
  const [loading, setLoading] = useState(() => tokenStore.get() !== null)

  const signOut = useCallback(() => {
    tokenStore.set(null)
    setUser(null)
  }, [])

  const signIn = useCallback((r: AuthResponse) => {
    tokenStore.set(r.token)
    setUser(r.user)
  }, [])

  useEffect(() => {
    if (!tokenStore.get()) return
    api.me().then(setUser).catch(() => undefined).finally(() => setLoading(false))
  }, [])

  useEffect(() => {
    window.addEventListener(LOGOUT_EVENT, signOut)
    return () => window.removeEventListener(LOGOUT_EVENT, signOut)
  }, [signOut])

  const value = useMemo(() => ({ user, loading, signIn, signOut, setUser }), [user, loading, signIn, signOut])
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth() {
  const value = useContext(AuthContext)
  if (!value) throw new Error('useAuth debe usarse dentro de AuthProvider')
  return value
}
