import { useCallback, useEffect, useRef, useState, useSyncExternalStore } from 'react'
import type { ReactNode } from 'react'
import { ApiError } from './api'

const ES = 'es-CO'

export const fmtDateTime = (v: string) =>
  new Date(v).toLocaleString(ES, { weekday: 'short', day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit' })
export const fmtDate = (v: string) =>
  new Date(v).toLocaleDateString(ES, { weekday: 'short', day: 'numeric', month: 'short' })
export const fmtTime = (v: string) =>
  new Date(v).toLocaleTimeString(ES, { hour: 'numeric', minute: '2-digit' })
export const fmtMinutes = (m: number) =>
  m < 60 ? `${m} min` : `${Math.floor(m / 60)} h${m % 60 ? ` ${m % 60} min` : ''}`

const pad = (n: number) => String(n).padStart(2, '0')

/** Convierte una fecha ISO al valor que espera un input datetime-local. */
export function toInput(v?: string | null) {
  if (!v) return ''
  const d = new Date(v)
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

export const fromInput = (v: string) => (v ? new Date(v).toISOString() : null)

/** Fecha local en formato yyyy-MM-dd. */
export const toDateKey = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`

/** De lunes a domingo; el valor es el que usa la API (0 = domingo). */
export const WEEK_DAYS = [
  { v: 1, l: 'L', name: 'Lunes' }, { v: 2, l: 'M', name: 'Martes' }, { v: 3, l: 'X', name: 'Miércoles' }, { v: 4, l: 'J', name: 'Jueves' },
  { v: 5, l: 'V', name: 'Viernes' }, { v: 6, l: 'S', name: 'Sábado' }, { v: 0, l: 'D', name: 'Domingo' },
]

export const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate())
export const addDays = (d: Date, n: number) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n, d.getHours(), d.getMinutes())
export function startOfWeek(d: Date) {
  const day = startOfDay(d)
  return addDays(day, -((day.getDay() + 6) % 7))
}

/** "Hoy", "Mañana", "Ayer" o el día de la semana con la fecha. */
export function dayName(v: string | Date) {
  const days = Math.round((startOfDay(new Date(v)).getTime() - startOfDay(new Date()).getTime()) / 864e5)
  if (days === 0) return 'Hoy'
  if (days === 1) return 'Mañana'
  if (days === -1) return 'Ayer'
  const text = new Date(v).toLocaleDateString(ES, { weekday: 'long', day: 'numeric', month: 'short' })
  return text.charAt(0).toUpperCase() + text.slice(1)
}

/** Cuándo vence, dicho como lo diría una persona. */
export function dueText(v: string) {
  const d = new Date(v)
  const endOfDay = d.getHours() === 23 && d.getMinutes() === 59
  return `${dayName(v)}${endOfDay ? '' : `, ${fmtTime(v)}`}`
}

export const errorText = (e: unknown) => (e instanceof ApiError ? e.message : 'Algo salió mal. Inténtalo de nuevo.')

/** Materias o proyectos distintos, en orden alfabético. */
export const categoriesOf = (items: { category: string | null }[]) =>
  [...new Set(items.map(i => i.category).filter((c): c is string => !!c))].sort((a, b) => a.localeCompare(b, 'es'))

let knownCourses: string[] = []

/** Registra las materias de la persona para que cada una tenga un color distinto. */
export function useCourses(items: { category: string | null }[] | null | undefined) {
  const names = categoriesOf(items ?? [])
  if (names.some(n => !knownCourses.includes(n))) knownCourses = [...new Set([...knownCourses, ...names])].sort((a, b) => a.localeCompare(b, 'es'))
  return names
}

/** Color de resaltador de una materia: estable y sin repetir mientras haya menos de seis. */
export function courseTone(name: string) {
  const index = knownCourses.indexOf(name)
  if (index >= 0) return index % 6
  let hash = 0
  for (const ch of name.toLocaleLowerCase('es')) hash = (hash * 31 + ch.charCodeAt(0)) >>> 0
  return hash % 6
}

export function Course({ name }: { name: string | null }) {
  if (!name) return null
  return <span className={`course tone-${courseTone(name)}`}>{name}</span>
}

/** Lista de sugerencias para los campos de materia. */
export function CategoryOptions({ id, values }: { id: string; values: string[] }) {
  return <datalist id={id}>{values.map(c => <option key={c} value={c} />)}</datalist>
}

const narrowQuery = '(max-width: 760px)'
const subscribeNarrow = (cb: () => void) => {
  const m = window.matchMedia(narrowQuery)
  m.addEventListener('change', cb)
  return () => m.removeEventListener('change', cb)
}

/** true en pantallas de celular. */
export const useNarrow = () => useSyncExternalStore(subscribeNarrow, () => window.matchMedia(narrowQuery).matches)

export function useLoad<T>(load: () => Promise<T>, key?: unknown) {
  const [data, setData] = useState<T | null>(null)
  const [error, setError] = useState<string | null>(null)
  const latest = useRef(load)
  const sequence = useRef(0)

  useEffect(() => { latest.current = load })

  const reload = useCallback(async () => {
    // Si llegan respuestas en desorden, solo cuenta la de la última solicitud.
    const current = ++sequence.current
    try {
      const result = await latest.current()
      if (current !== sequence.current) return
      setData(result)
      setError(null)
    } catch (e) {
      if (current === sequence.current) setError(errorText(e))
    }
  }, [])

  useEffect(() => { void reload() }, [reload, key])
  return { data, error, reload, setData }
}

export function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  const ref = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    const dialog = ref.current
    if (dialog && !dialog.open) dialog.showModal()
  }, [])

  return (
    <dialog ref={ref} className="modal" onClose={onClose} onCancel={onClose}>
      <header className="modal-head">
        <h2>{title}</h2>
        <button type="button" className="icon-btn" aria-label="Cerrar" onClick={onClose}><Icon name="close" /></button>
      </header>
      {children}
    </dialog>
  )
}

export function Notice({ text }: { text: string | null }) {
  return text ? <p className="notice" role="alert">{text}</p> : null
}

export function Field({ label, hint, children }: { label: string; hint?: string; children: ReactNode }) {
  return (
    <label className="field">
      <span>{label}</span>
      {children}
      {hint && <small>{hint}</small>}
    </label>
  )
}

export function PageHead({ title, lead, action }: { title: string; lead?: ReactNode; action?: ReactNode }) {
  return (
    <header className="page-head">
      <div>
        <h1>{title}</h1>
        {lead && <p>{lead}</p>}
      </div>
      {action}
    </header>
  )
}

const PATHS: Record<string, string> = {
  today: 'M12 3v2M12 19v2M4.2 4.2l1.4 1.4M18.4 18.4l1.4 1.4M3 12h2M19 12h2M4.2 19.8l1.4-1.4M18.4 5.6l1.4-1.4M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8z',
  list: 'M9 6h11M9 12h11M9 18h11M4 6l1 1 2-2M4 12l1 1 2-2M4 18l1 1 2-2',
  week: 'M4 5h16v15H4zM4 10h16M9 3v4M15 3v4',
  routine: 'M4 12a8 8 0 0 1 13.7-5.6M20 12a8 8 0 0 1-13.7 5.6M17 3v4h-4M7 21v-4h4',
  goal: 'M12 21a9 9 0 1 1 0-18 9 9 0 0 1 0 18zM12 16a4 4 0 1 1 0-8 4 4 0 0 1 0 8zM12 12h.01',
  settings: 'M4 7h10M18 7h2M4 17h4M12 17h8M16 5v4M10 15v4',
  close: 'M6 6l12 12M18 6L6 18',
  plus: 'M12 5v14M5 12h14',
  back: 'M15 6l-6 6 6 6',
  next: 'M9 6l6 6-6 6',
  check: 'M5 12.5l4.5 4.5L19 7.5',
  flag: 'M5 21V4h11l-2 4 2 4H5',
}

export function Icon({ name }: { name: keyof typeof PATHS }) {
  return (
    <svg className="icon" viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
      <path d={PATHS[name]} />
    </svg>
  )
}
