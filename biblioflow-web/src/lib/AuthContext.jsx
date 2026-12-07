import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react'
import { supabase } from './supabaseClient'

const AuthContext = createContext(null)

export function AuthProvider({ children }) {
  const [session, setSession] = useState(null)
  const [sessionReady, setSessionReady] = useState(false)
  const [profile, setProfile] = useState(null)
  const [profileLoading, setProfileLoading] = useState(true)

  // 1) Restore the session and listen to login / logout events.
  useEffect(() => {
    supabase.auth.getSession().then(({ data }) => {
      setSession(data.session)
      setSessionReady(true)
    })
    const { data: sub } = supabase.auth.onAuthStateChange((_event, newSession) => {
      setSession(newSession)
    })
    return () => sub.subscription.unsubscribe()
  }, [])

  const userId = session?.user?.id ?? null

  const loadProfile = useCallback(async (id) => {
    const { data } = await supabase
      .from('profiles')
      .select('id, full_name, email, role, status')
      .eq('id', id)
      .maybeSingle()
    return data
  }, [])

  // 2) Whenever the user changes, load their profile (role + status).
  //    This runs outside onAuthStateChange on purpose: awaiting Supabase calls
  //    inside that callback can deadlock the client.
  useEffect(() => {
    if (!sessionReady) return
    if (!userId) {
      setProfile(null)
      setProfileLoading(false)
      return
    }
    let cancelled = false
    setProfileLoading(true)
    loadProfile(userId).then((p) => {
      if (!cancelled) {
        setProfile(p)
        setProfileLoading(false)
      }
    })
    return () => {
      cancelled = true
    }
  }, [sessionReady, userId, loadProfile])

  const value = useMemo(
    () => ({
      session,
      profile,
      role: profile?.role ?? null,
      loading: !sessionReady || profileLoading,
      signIn: (email, password) => supabase.auth.signInWithPassword({ email, password }),
      signUp: (email, password, fullName) =>
        supabase.auth.signUp({
          email,
          password,
          options: { data: { full_name: fullName } },
        }),
      signOut: () => supabase.auth.signOut(),
      refreshProfile: async () => {
        if (userId) setProfile(await loadProfile(userId))
      },
    }),
    [session, profile, sessionReady, profileLoading, userId, loadProfile]
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth() {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used inside <AuthProvider>')
  return ctx
}
