import { useReducer, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../api'
import type { CalendarItem, Draft, Habit, Plan, Suggestion, Task } from '../api'
import { useAuth } from '../auth'
import { useFocus } from '../focus'
import {
  addDays, categoriesOf, CategoryOptions, Course, dayName, dueText, errorText, Field, fmtMinutes, fmtTime, fromInput,
  Icon, Notice, startOfDay, toDateKey, toInput, useCourses, useLoad,
} from '../shared'

const SOURCE_NOTE = 'La IA no respondió, así que lo leímos en modo básico. Revisa las fechas antes de guardar.'

export default function Today() {
  const { user } = useAuth()
  const agenda = useLoad<CalendarItem[]>(() => {
    const today = startOfDay(new Date())
    return api.calendar(today, addDays(today, 1))
  })
  const tasks = useLoad<Task[]>(api.tasks)
  const habits = useLoad<Habit[]>(api.habits)
  const [now] = useState(() => new Date())
  const firstName = user?.name.split(' ')[0]

  useCourses(tasks.data)
  const courseOf = (taskId: string | null) => tasks.data?.find(t => t.id === taskId)?.category ?? null
  const refresh = () => { void agenda.reload(); void tasks.reload() }

  return (
    <div className="today">
      <header className="page-head today-head">
        <div>
          <h1>Hoy</h1>
          <p>{now.toLocaleDateString('es-CO', { weekday: 'long', day: 'numeric', month: 'long' })}. Hola, {firstName}.</p>
        </div>
      </header>

      <div className="today-grid">
        <div className="today-main">
          <NowCard items={agenda.data} courseOf={courseOf} />
          <Capture onSaved={refresh} />
          <Upcoming tasks={tasks.data} />
          <PlanPanel courseOf={courseOf} onChanged={refresh} />
        </div>

        <aside className="today-side">
          <DayTimeline items={agenda.data} error={agenda.error} courseOf={courseOf} />
          <HabitsToday habits={habits.data?.filter(h => h.active && h.tracked && h.scheduledToday) ?? []} reload={habits.reload} />
        </aside>
      </div>
    </div>
  )
}

/** Lo que toca ahora o lo siguiente del día: la respuesta a "¿qué hago?". */
function NowCard({ items, courseOf }: { items: CalendarItem[] | null; courseOf: (id: string | null) => string | null }) {
  const focus = useFocus()
  const [now] = useState(() => Date.now())
  if (!items || focus.session) return null

  // Si hay varias cosas a la vez (una reunión durante el trabajo), manda la más específica.
  const rank = (i: CalendarItem) => (i.kind === 'habit' ? 1 : 0)
  const current = items
    .filter(i => +new Date(i.start) <= now && +new Date(i.end) > now)
    .sort((a, b) => rank(a) - rank(b) || +new Date(b.start) - +new Date(a.start))[0]
  const next = items.find(i => +new Date(i.start) > now && i !== current)
  const item = current ?? next
  const after = current ? next : items.find(i => +new Date(i.start) > +new Date(item?.start ?? 0) && i !== item)

  if (!item) {
    return (
      <section className="now is-free">
        <p className="now-label">Lo que queda del día</p>
        <h2>No tienes nada agendado.</h2>
        <p className="muted">Anota tus pendientes o pide un plan y te decimos cuándo hacer cada cosa.</p>
      </section>
    )
  }

  return (
    <section className={`now kind-${item.kind}`}>
      <p className="now-label">{current ? 'Ahora' : `Sigue a las ${fmtTime(item.start)}`}</p>
      <h2>{item.title}</h2>
      <p className="now-meta">
        <Course name={courseOf(item.taskId)} />
        <span>{current ? `Hasta las ${fmtTime(item.end)}` : `${fmtTime(item.start)} a ${fmtTime(item.end)}`}</span>
      </p>
      {item.kind === 'block' && (
        <button className="primary" onClick={() => focus.start(item)}>Empezar pomodoro</button>
      )}
      {after && <p className="now-after">Después, a las {fmtTime(after.start)}: {after.title}</p>}
    </section>
  )
}

/**
 * Los borradores que devuelve la IA se revisan antes de guardarse. Como cambian de varias
 * formas (cargar, corregir, quitar, descartar todo), su estado se maneja con un reductor.
 */
type DraftAction =
  | { type: 'load'; drafts: Draft[] }
  | { type: 'update'; index: number; patch: Partial<Draft> }
  | { type: 'remove'; index: number }
  | { type: 'clear' }

function draftsReducer(state: Draft[] | null, action: DraftAction): Draft[] | null {
  switch (action.type) {
    case 'load': return action.drafts
    case 'update': return state && state.map((d, i) => (i === action.index ? { ...d, ...action.patch } : d))
    case 'remove': return state && state.filter((_, i) => i !== action.index)
    case 'clear': return null
  }
}

function Capture({ onSaved }: { onSaved: () => void }) {
  const [text, setText] = useState('')
  const [drafts, dispatch] = useReducer(draftsReducer, null)
  const [open, setOpen] = useState<number | null>(null)
  const [fallback, setFallback] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [saved, setSaved] = useState<string | null>(null)
  const known = useLoad<Task[]>(api.tasks)
  useCourses([...(known.data ?? []), ...(drafts ?? [])])
  const categories = categoriesOf([...(known.data ?? []), ...(drafts ?? [])])

  async function interpret() {
    setBusy(true); setError(null); setSaved(null)
    try {
      const result = await api.capture(text)
      dispatch({ type: 'load', drafts: result.drafts }); setOpen(null)
      setFallback(result.source === 'Rules')
      if (result.drafts.length === 0) setError('No encontramos pendientes en ese texto. Prueba con uno por línea.')
    } catch (e) { setError(errorText(e)) } finally { setBusy(false) }
  }

  async function save() {
    if (!drafts) return
    if (drafts.some(d => d.kind === 'event' && !d.startAt)) { setError('Los eventos necesitan fecha y hora.'); return }
    if (drafts.some(d => !d.title.trim())) { setError('Todos los pendientes necesitan un nombre.'); return }
    setBusy(true); setError(null)
    try {
      const result = await api.confirmDrafts(drafts)
      dispatch({ type: 'clear' }); setText('')
      const parts = [result.tasks && `${result.tasks} ${result.tasks === 1 ? 'pendiente' : 'pendientes'}`, result.events && `${result.events} ${result.events === 1 ? 'evento' : 'eventos'}`].filter(Boolean)
      setSaved(`Guardamos ${parts.join(' y ')}.`)
      onSaved(); void known.reload()
    } catch (e) { setError(errorText(e)) } finally { setBusy(false) }
  }

  const update = (index: number, patch: Partial<Draft>) => dispatch({ type: 'update', index, patch })

  // La revisión se agrupa por materia, igual que la ve la persona en su plataforma.
  const groups = drafts ? [...new Set(drafts.map(d => d.category ?? ''))] : []

  return (
    <section className="capture">
      <h2>Anota lo que tienes pendiente</h2>
      {!drafts && (
        <>
          <p className="muted">Escríbelo como te salga o pega la lista de actividades de tu plataforma. Nosotros separamos fechas y materias.</p>
          <textarea
            rows={4} maxLength={12000} value={text} onChange={e => setText(e.target.value)}
            aria-label="Tus pendientes"
            placeholder={'Entregar el taller de cálculo el viernes, me toma unas 3 horas\nReunión del proyecto mañana a las 4 pm'}
          />
          <div className="row end">
            <button className="primary" disabled={busy || !text.trim()} onClick={interpret}>{busy ? 'Leyendo…' : 'Organizar'}</button>
          </div>
        </>
      )}

      {drafts && (
        <>
          <p className="muted">Esto fue lo que entendimos. Toca un pendiente para corregirlo. Nada se guarda hasta que confirmes.</p>
          {fallback && <p className="hint">{SOURCE_NOTE}</p>}
          <CategoryOptions id="capture-categories" values={categories} />
          {groups.map(group => (
            <div key={group} className="draft-group">
              <h3>{group ? <Course name={group} /> : 'Sin materia'}</h3>
              <ul className="drafts">
                {drafts.map((d, i) => (d.category ?? '') !== group ? null : (
                  <li key={i} className={`draft ${open === i ? 'is-open' : ''}`}>
                    <button className="draft-summary" aria-expanded={open === i} onClick={() => setOpen(open === i ? null : i)}>
                      <strong>{d.title || 'Sin nombre'}</strong>
                      <span>{draftWhen(d)}</span>
                    </button>
                    {open === i && (
                      <div className="draft-fields">
                        <Field label="Nombre"><input value={d.title} onChange={e => update(i, { title: e.target.value })} /></Field>
                        <Field label="Materia o proyecto">
                          <input list="capture-categories" maxLength={80} value={d.category ?? ''} onChange={e => update(i, { category: e.target.value || null })} />
                        </Field>
                        <Field label="Es">
                          <select value={d.kind} onChange={e => update(i, e.target.value === 'event'
                            ? { kind: 'event', startAt: d.startAt ?? d.dueAt, dueAt: null, availableAt: null }
                            : { kind: 'task', dueAt: d.dueAt ?? d.startAt, startAt: null })}>
                            <option value="task">Algo por hacer</option>
                            <option value="event">Algo con hora fija</option>
                          </select>
                        </Field>
                        {d.kind === 'task' && (
                          <Field label="Abre">
                            <input type="datetime-local" value={toInput(d.availableAt)} onChange={e => update(i, { availableAt: fromInput(e.target.value) })} />
                          </Field>
                        )}
                        <Field label={d.kind === 'event' ? 'Empieza' : 'Entrega'}>
                          <input type="datetime-local" value={toInput(d.kind === 'event' ? d.startAt : d.dueAt)}
                            onChange={e => update(i, d.kind === 'event' ? { startAt: fromInput(e.target.value) } : { dueAt: fromInput(e.target.value) })} />
                        </Field>
                        <Field label={d.kind === 'event' ? 'Dura (minutos)' : 'Te toma (minutos)'}>
                          <input type="number" min={5} max={1440} step={5} value={d.minutes} onChange={e => update(i, { minutes: Number(e.target.value) })} />
                        </Field>
                        <label className="check">
                          <input type="checkbox" checked={d.important} onChange={e => update(i, { important: e.target.checked })} />
                          <span>Es importante</span>
                        </label>
                        <button className="quiet danger-text" onClick={() => { dispatch({ type: 'remove', index: i }); setOpen(null) }}>Quitar de la lista</button>
                      </div>
                    )}
                  </li>
                ))}
              </ul>
            </div>
          ))}
          <div className="row end">
            <button className="ghost" disabled={busy} onClick={() => dispatch({ type: 'clear' })}>Volver al texto</button>
            <button className="primary" disabled={busy || drafts.length === 0} onClick={save}>
              {busy ? 'Guardando…' : `Guardar ${drafts.length} ${drafts.length === 1 ? 'pendiente' : 'pendientes'}`}
            </button>
          </div>
        </>
      )}
      <Notice text={error} />
      {saved && <p className="ok" role="status">{saved} <Link to="/pendientes">Ver mis pendientes</Link></p>}
    </section>
  )
}

function draftWhen(d: Draft) {
  if (d.kind === 'event') return d.startAt ? `${dayName(d.startAt)}, ${fmtTime(d.startAt)}` : 'Falta la hora'
  const parts = []
  if (d.availableAt && new Date(d.availableAt) > new Date()) parts.push(`abre ${dayName(d.availableAt).toLowerCase()}`)
  parts.push(d.dueAt ? `entrega ${dueText(d.dueAt).toLowerCase()}` : 'sin fecha de entrega')
  const text = parts.join(', ')
  return text.charAt(0).toUpperCase() + text.slice(1)
}

/** Entregas de los próximos días, que es lo que más preocupa. */
function Upcoming({ tasks }: { tasks: Task[] | null }) {
  const [now] = useState(() => Date.now())
  if (!tasks) return null
  const limit = now + 7 * 864e5
  const soon = tasks
    .filter(t => !t.done && t.dueAt && +new Date(t.dueAt) <= limit)
    .sort((a, b) => +new Date(a.dueAt!) - +new Date(b.dueAt!))
  if (soon.length === 0) return null

  return (
    <section className="upcoming">
      <div className="section-head">
        <h2>Entregas de esta semana</h2>
        <Link to="/pendientes">Ver todos</Link>
      </div>
      <ul>
        {soon.slice(0, 6).map(t => {
          const late = +new Date(t.dueAt!) < now
          return (
            <li key={t.id} className={late ? 'is-late' : ''}>
              <span className="when">{late ? 'Vencida' : dueText(t.dueAt!)}</span>
              <span className="what">{t.title}</span>
              <Course name={t.category} />
            </li>
          )
        })}
      </ul>
      {soon.length > 6 && <p className="muted">Y {soon.length - 6} más.</p>}
    </section>
  )
}

function PlanPanel({ courseOf, onChanged }: { courseOf: (id: string | null) => string | null; onChanged: () => void }) {
  const plan = useLoad<Plan>(api.currentPlan)
  const [days, setDays] = useState(7)
  const [startDate, setStartDate] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [result, setResult] = useState<string | null>(null)
  const [today] = useState(() => toDateKey(new Date()))
  const current = plan.data
  const pending = current?.suggestions ?? []

  async function generate() {
    setBusy(true); setError(null); setResult(null)
    try { plan.setData(await api.generatePlan(days, startDate || undefined)) }
    catch (e) { setError(errorText(e)) } finally { setBusy(false) }
  }

  const drop = (id: string) => plan.setData(p => p && ({ ...p, suggestions: p.suggestions.filter(s => s.id !== id) }))

  async function acceptAll() {
    setBusy(true); setError(null); setResult(null)
    let ok = 0, failed = 0
    for (const s of pending) {
      try { await api.acceptSuggestion(s.id); ok++; drop(s.id) } catch { failed++ }
    }
    setBusy(false)
    setResult(failed
      ? `Agendamos ${ok}. ${failed} no se pudieron agendar porque ese horario ya está ocupado; revísalos abajo.`
      : `Listo, agendamos ${ok} ${ok === 1 ? 'bloque' : 'bloques'} en tu semana.`)
    onChanged()
  }

  const byDay = pending.reduce<Record<string, Suggestion[]>>((acc, s) => {
    const key = toDateKey(new Date(s.start))
    ;(acc[key] ??= []).push(s)
    return acc
  }, {})

  return (
    <section className="plan">
      <div className="section-head">
        <h2>Tu plan</h2>
      </div>
      <p className="muted">Te proponemos cuándo hacer cada pendiente, sin cruzarse con tu rutina ni tus eventos. Tú decides qué se queda.</p>

      <div className="plan-controls">
        <div className="segmented" role="group" aria-label="Para cuántos días">
          {[[1, 'Hoy'], [3, '3 días'], [7, 'La semana']].map(([v, l]) => (
            <button key={v} aria-pressed={days === v} onClick={() => setDays(v as number)}>{l}</button>
          ))}
        </div>
        <label className="inline-field">
          <span>Desde</span>
          <input type="date" min={today} value={startDate} onChange={e => setStartDate(e.target.value)} aria-label="Empezar desde (vacío es hoy)" />
        </label>
        <button className="primary" disabled={busy} onClick={generate}>{busy && !pending.length ? 'Pensando…' : pending.length ? 'Volver a proponer' : 'Proponer plan'}</button>
      </div>
      <Notice text={error ?? plan.error} />
      {result && <p className="ok" role="status">{result}</p>}

      {current?.summary && (pending.length > 0 || current.unscheduled.length > 0) && <p className="summary">{current.summary}</p>}

      {pending.length > 0 && (
        <>
          <div className="row between accept-all">
            <span>{pending.length} {pending.length === 1 ? 'bloque propuesto' : 'bloques propuestos'}</span>
            <button className="primary" disabled={busy} onClick={acceptAll}>{busy ? 'Agendando…' : 'Agendar todo'}</button>
          </div>
          {Object.entries(byDay).map(([key, list]) => (
            <div key={key} className="plan-day">
              <h3>{dayName(`${key}T12:00:00`)}</h3>
              <ul>
                {list.map(s => <SuggestionRow key={s.id} s={s} course={courseOf(s.taskId)} onDone={() => { drop(s.id); onChanged() }} />)}
              </ul>
            </div>
          ))}
        </>
      )}

      {current && current.unscheduled.length > 0 && (
        <div className="hint">
          <strong>No alcanzó el tiempo para:</strong>
          <ul>{current.unscheduled.map(u => <li key={u.taskId}>{u.title} (faltan {fmtMinutes(u.remainingMinutes)})</li>)}</ul>
          <p>Prueba con más días o amplía tu horario en Ajustes.</p>
        </div>
      )}
    </section>
  )
}

function SuggestionRow({ s, course, onDone }: { s: Suggestion; course: string | null; onDone: () => void }) {
  const [editing, setEditing] = useState(false)
  const [start, setStart] = useState(toInput(s.start))
  const [end, setEnd] = useState(toInput(s.end))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function run(action: () => Promise<unknown>) {
    setBusy(true); setError(null)
    try { await action(); onDone() }
    catch (e) { setError(errorText(e)); setBusy(false) }
  }

  return (
    <li className={`suggestion ${s.atRisk ? 'at-risk' : ''}`}>
      <time>{fmtTime(s.start)}<small>{fmtTime(s.end)}</small></time>
      <div className="suggestion-main">
        <strong>{s.taskTitle}</strong>
        <Course name={course} />
        {s.atRisk && <span className="risk">No alcanzas antes de la entrega</span>}
        {editing && (
          <div className="row wrap">
            <Field label="Empieza"><input type="datetime-local" value={start} onChange={e => setStart(e.target.value)} /></Field>
            <Field label="Termina"><input type="datetime-local" value={end} onChange={e => setEnd(e.target.value)} /></Field>
          </div>
        )}
        <Notice text={error} />
      </div>
      <div className="suggestion-actions">
        {editing ? (
          <>
            <button className="primary small" disabled={busy || !start || !end}
              onClick={() => run(() => api.acceptSuggestion(s.id, { start: fromInput(start)!, end: fromInput(end)! }))}>Agendar así</button>
            <button className="quiet" disabled={busy} onClick={() => setEditing(false)}>Cancelar</button>
          </>
        ) : (
          <>
            <button className="icon-btn ok-btn" disabled={busy} aria-label={`Agendar ${s.taskTitle}`} title="Agendar" onClick={() => run(() => api.acceptSuggestion(s.id))}><Icon name="check" /></button>
            <button className="quiet" disabled={busy} onClick={() => setEditing(true)}>Cambiar hora</button>
            <button className="icon-btn" disabled={busy} aria-label={`Descartar ${s.taskTitle}`} title="Descartar" onClick={() => run(() => api.discardSuggestion(s.id))}><Icon name="close" /></button>
          </>
        )}
      </div>
    </li>
  )
}

function DayTimeline({ items, error, courseOf }: { items: CalendarItem[] | null; error: string | null; courseOf: (id: string | null) => string | null }) {
  const focus = useFocus()
  const [now] = useState(() => Date.now())
  return (
    <section className="timeline">
      <div className="section-head">
        <h2>Tu día</h2>
        <Link to="/semana">Ver semana</Link>
      </div>
      <Notice text={error} />
      {items?.length === 0 && <p className="muted">Nada agendado hoy.</p>}
      <ol>
        {items?.map(item => {
          const past = +new Date(item.end) <= now
          const course = courseOf(item.taskId)
          return (
            <li key={`${item.kind}-${item.id}-${item.start}`} className={`slot kind-${item.kind} ${past ? 'is-past' : ''}`}>
              <time>{fmtTime(item.start)}</time>
              <div>
                <span>{item.title}</span>
                {course && <Course name={course} />}
                {item.kind === 'habit' && <small>Rutina</small>}
              </div>
              {item.kind === 'block' && !past && (
                <button className="quiet small" disabled={focus.active} aria-label={`Enfocarme en ${item.title}`} onClick={() => focus.start(item)}>Enfocarme</button>
              )}
            </li>
          )
        })}
      </ol>
      {focus.count > 0 && <p className="muted">Hoy llevas {focus.count} {focus.count === 1 ? 'pomodoro' : 'pomodoros'}.</p>}
    </section>
  )
}

function HabitsToday({ habits, reload }: { habits: Habit[]; reload: () => void }) {
  if (habits.length === 0) return null

  async function toggle(h: Habit) {
    await (h.doneToday ? api.uncheck(h.id, h.today) : api.checkIn(h.id, h.today))
    reload()
  }

  return (
    <section className="habits-today">
      <h2>Hábitos de hoy</h2>
      <ul>
        {habits.map(h => (
          <li key={h.id}>
            <button className={`habit-check ${h.doneToday ? 'is-done' : ''}`} aria-pressed={h.doneToday} onClick={() => toggle(h)}>
              <span className="box"><Icon name="check" /></span>
              <span>{h.title}</span>
              {h.streak > 0 && <small>{h.streak} {h.streak === 1 ? 'día' : 'días'} seguidos</small>}
            </button>
          </li>
        ))}
      </ul>
    </section>
  )
}
