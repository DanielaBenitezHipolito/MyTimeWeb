import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import type { CalendarItem } from './api'
import { useAuth } from './auth'
import { toDateKey } from './shared'

type Phase = 'focus' | 'break'
/** ready: la fase anterior terminó y esta espera a que la persona la inicie. */
type Status = 'running' | 'paused' | 'ready' | 'done'

interface Session {
  blockId: string
  title: string
  focusMin: number
  breakMin: number
  round: number
  rounds: number
  phase: Phase
  status: Status
  /** Momento exacto en que termina la fase; así el tiempo no depende de que la pestaña esté activa. */
  endsAt: number | null
  leftMs: number
}

interface Stored { session: Session | null; day: string; count: number }

const MINUTE = 60_000
const BASE_TITLE = document.title
const empty = (): Stored => ({ session: null, day: toDateKey(new Date()), count: 0 })

function read(key: string): Stored | null {
  try {
    const raw = localStorage.getItem(key)
    if (!raw) return null
    const stored = JSON.parse(raw) as Stored
    return stored.day === toDateKey(new Date()) ? stored : null
  } catch { return null }
}

function write(key: string, value: Stored) {
  try { localStorage.setItem(key, JSON.stringify(value)) } catch { /* sin almacenamiento, el temporizador dura lo que dure la pestaña */ }
}

/** Pomodoros completos que caben en un bloque; el descanso final no hace falta. */
export const roundsIn = (blockMin: number, focusMin: number, breakMin: number) =>
  Math.max(1, Math.floor((blockMin + breakMin) / (focusMin + breakMin)))

function nextPhase(s: Session): Session {
  if (s.phase === 'break')
    return { ...s, phase: 'focus', round: s.round + 1, status: 'ready', endsAt: null, leftMs: s.focusMin * MINUTE }
  if (s.round >= s.rounds) return { ...s, status: 'done', endsAt: null, leftMs: 0 }
  return { ...s, phase: 'break', status: 'ready', endsAt: null, leftMs: s.breakMin * MINUTE }
}

let audio: AudioContext | null = null

/** El navegador solo permite iniciar el audio después de un clic de la persona. */
function primeAlerts() {
  try {
    audio ??= new AudioContext()
    void audio.resume()
    if ('Notification' in window && Notification.permission === 'default') void Notification.requestPermission()
  } catch { /* el aviso en pantalla sigue funcionando */ }
}

function beep(ctx: AudioContext, at: number) {
  const tone = ctx.createOscillator()
  const volume = ctx.createGain()
  tone.frequency.value = 660
  volume.gain.setValueAtTime(0.15, at)
  volume.gain.exponentialRampToValueAtTime(0.001, at + 0.3)
  tone.connect(volume).connect(ctx.destination)
  tone.start(at)
  tone.stop(at + 0.3)
}

function alertPhaseEnd(title: string, body: string) {
  try {
    audio ??= new AudioContext()
    beep(audio, audio.currentTime)
    beep(audio, audio.currentTime + 0.4)
  } catch { /* sin sonido */ }
  try {
    if ('Notification' in window && Notification.permission === 'granted') new Notification(title, { body, tag: 'mytime-focus' })
  } catch { /* algunos móviles no permiten crear notificaciones desde la página */ }
}

interface Focus {
  session: Session | null
  count: number
  leftMs: number
  active: boolean
  start: (item: CalendarItem) => void
  pause: () => void
  resume: () => void
  skipBreak: () => void
  stop: () => void
  forget: () => void
}

const FocusContext = createContext<Focus | null>(null)

export function useFocus() {
  const focus = useContext(FocusContext)
  if (!focus) throw new Error('useFocus requiere FocusProvider')
  return focus
}

export function FocusProvider({ children }: { children: ReactNode }) {
  const { user } = useAuth()
  const key = `mytime.focus.${user!.id}`
  const [state, setState] = useState<Stored>(() => read(key) ?? empty())
  const [now, setNow] = useState(() => Date.now())
  const latest = useRef(state)

  const apply = useCallback((next: Stored) => {
    latest.current = next
    setState(next)
    setNow(Date.now())
  }, [])

  const commit = useCallback((next: Stored) => {
    write(key, next)
    apply(next)
  }, [key, apply])

  const change = useCallback((update: (s: Session) => Session) => {
    const { session } = latest.current
    if (session) commit({ ...latest.current, session: update(session) })
  }, [commit])

  const complete = useCallback((endsAt: number) => {
    // Con varias pestañas abiertas, solo la primera que llega registra el final.
    const base = read(key) ?? latest.current
    if (base.session?.endsAt !== endsAt) { apply(base); return }

    const ended = base.session
    const next = nextPhase(ended)
    commit({ ...base, session: next, count: base.count + (ended.phase === 'focus' ? 1 : 0) })

    if (next.status === 'done') alertPhaseEnd('Bloque completo', ended.title)
    else if (ended.phase === 'focus') alertPhaseEnd(`Pomodoro ${ended.round} de ${ended.rounds} listo`, 'Es hora de descansar.')
    else alertPhaseEnd('Terminó el descanso', ended.title)
  }, [key, apply, commit])

  const endsAt = state.session?.status === 'running' ? state.session.endsAt : null

  useEffect(() => {
    if (endsAt === null) return
    const id = setInterval(() => {
      setNow(Date.now())
      if (Date.now() >= endsAt) complete(endsAt)
    }, 1000)
    return () => clearInterval(id)
  }, [endsAt, complete])

  useEffect(() => {
    const onStorage = (e: StorageEvent) => { if (e.key === key) apply(read(key) ?? empty()) }
    window.addEventListener('storage', onStorage)
    return () => window.removeEventListener('storage', onStorage)
  }, [key, apply])

  const session = state.session
  const leftMs = endsAt !== null ? Math.max(0, endsAt - now) : session?.leftMs ?? 0
  const clock = endsAt !== null ? `${formatClock(leftMs)} · ${session!.phase === 'focus' ? 'Enfoque' : 'Descanso'}` : null

  useEffect(() => { document.title = clock ?? BASE_TITLE }, [clock])
  useEffect(() => () => { document.title = BASE_TITLE }, [])

  const value = useMemo<Focus>(() => ({
    session,
    count: state.count,
    leftMs,
    active: !!session && session.status !== 'done',
    start(item) {
      primeAlerts()
      const focusMin = user!.focusMinutes, breakMin = user!.breakMinutes
      const blockMin = (new Date(item.end).getTime() - new Date(item.start).getTime()) / MINUTE
      const today = read(key) ?? (latest.current.day === toDateKey(new Date()) ? latest.current : empty())
      commit({
        ...today,
        session: {
          blockId: item.id, title: item.title, focusMin, breakMin, round: 1, rounds: roundsIn(blockMin, focusMin, breakMin),
          phase: 'focus', status: 'running', endsAt: Date.now() + focusMin * MINUTE, leftMs: focusMin * MINUTE,
        },
      })
    },
    pause: () => change(s => ({ ...s, status: 'paused', endsAt: null, leftMs: Math.max(0, (s.endsAt ?? 0) - Date.now()) })),
    resume() {
      primeAlerts()
      change(s => ({ ...s, status: 'running', endsAt: Date.now() + s.leftMs }))
    },
    skipBreak: () => change(s => {
      const next = nextPhase(s)
      return { ...next, status: 'running', endsAt: Date.now() + next.leftMs }
    }),
    stop: () => commit({ ...latest.current, session: null }),
    forget() {
      try { localStorage.removeItem(key) } catch { /* no había nada guardado */ }
      latest.current = empty()
    },
  }), [session, state.count, leftMs, user, key, commit, change])

  return <FocusContext.Provider value={value}>{children}</FocusContext.Provider>
}

function formatClock(ms: number) {
  const seconds = Math.ceil(ms / 1000)
  return `${String(Math.floor(seconds / 60)).padStart(2, '0')}:${String(seconds % 60).padStart(2, '0')}`
}

export function FocusBar() {
  const { session: s, leftMs, pause, resume, skipBreak, stop } = useFocus()
  if (!s) return null

  const heading = s.status === 'done'
    ? 'Bloque completo'
    : s.status !== 'ready'
      ? s.phase === 'focus' ? `Pomodoro ${s.round} de ${s.rounds}` : 'Descanso'
      : s.phase === 'break' ? `Pomodoro ${s.round} de ${s.rounds} listo. Toca descansar` : 'Terminó el descanso'
  const total = (s.phase === 'focus' ? s.focusMin : s.breakMin) * MINUTE
  const elapsed = s.status === 'done' ? 100 : Math.min(100, 100 - (leftMs / total) * 100)

  return (
    <section className={`card focus focus-${s.phase}`} aria-label="Temporizador de pomodoro">
      <div className="focus-info">
        <span className="focus-phase" role="status">{heading}</span>
        <strong>{s.title}</strong>
      </div>
      {s.status !== 'done' && <time className="focus-clock" role="timer">{formatClock(leftMs)}</time>}
      <div className="row wrap focus-actions">
        {s.status === 'running' && <button className="primary" onClick={pause}>Pausar</button>}
        {s.status === 'paused' && <button className="primary" onClick={resume}>Continuar</button>}
        {s.status === 'ready' && <button className="primary" onClick={resume}>{s.phase === 'break' ? 'Empezar descanso' : `Empezar pomodoro ${s.round} de ${s.rounds}`}</button>}
        {s.phase === 'break' && s.status !== 'done' && <button className="ghost" onClick={skipBreak}>Saltar descanso</button>}
        <button className="ghost" onClick={stop}>{s.status === 'done' ? 'Cerrar' : 'Terminar'}</button>
      </div>
      <div className="progress focus-progress" aria-hidden="true"><i style={{ width: `${elapsed}%` }} /></div>
    </section>
  )
}
