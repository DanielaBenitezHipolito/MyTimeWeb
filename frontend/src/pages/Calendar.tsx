import { useMemo, useState } from 'react'
import type { FormEvent } from 'react'
import { api } from '../api'
import type { CalendarItem } from '../api'
import { addDays, Course, errorText, Field, fmtTime, fromInput, Icon, Modal, Notice, PageHead, startOfDay, startOfWeek, toInput, useCourses, useLoad, useNarrow } from '../shared'
import type { Task } from '../api'

const FIRST_HOUR = 5
const LAST_HOUR = 24
const HOUR_PX = 48

interface Draft { id: string | null; title: string; start: string; end: string; kind: CalendarItem['kind'] }
type Placed = CalendarItem & { lane: number; lanes: number }

const minutesOf = (d: Date) => d.getHours() * 60 + d.getMinutes()

/** Reparte los elementos que se cruzan en carriles paralelos. */
function placeDay(items: CalendarItem[]): Placed[] {
  const sorted = [...items].sort((a, b) => +new Date(a.start) - +new Date(b.start))
  const result: Placed[] = []
  let group: Placed[] = []
  let groupEnd = 0

  const flush = () => {
    const lanes = group.reduce((max, i) => Math.max(max, i.lane + 1), 1)
    group.forEach(i => { i.lanes = lanes })
    result.push(...group)
    group = []
  }

  for (const item of sorted) {
    const start = +new Date(item.start)
    if (group.length && start >= groupEnd) flush()
    const taken = group.filter(g => +new Date(g.end) > start).map(g => g.lane)
    let lane = 0
    while (taken.includes(lane)) lane++
    group.push({ ...item, lane, lanes: 1 })
    groupEnd = Math.max(groupEnd, +new Date(item.end))
  }
  flush()
  return result
}

export default function Calendar() {
  const [week, setWeek] = useState(() => startOfWeek(new Date()))
  const [draft, setDraft] = useState<Draft | null>(null)
  const [habitNote, setHabitNote] = useState<string | null>(null)
  const narrow = useNarrow()
  // En el celular se ve un día a la vez; por defecto, hoy si cae en la semana mostrada.
  const [picked, setPicked] = useState(() => (new Date().getDay() + 6) % 7)
  const weekKey = week.getTime()

  const calendar = useLoad<CalendarItem[]>(() => api.calendar(week, addDays(week, 7)), weekKey)
  const tasks = useLoad<Task[]>(api.tasks)
  useCourses(tasks.data)
  const courseOf = (id: string | null) => tasks.data?.find(t => t.id === id)?.category ?? null
  const weekDays = useMemo(() => Array.from({ length: 7 }, (_, i) => addDays(new Date(weekKey), i)), [weekKey])
  const days = narrow ? [weekDays[picked]] : weekDays
  const hours = Array.from({ length: LAST_HOUR - FIRST_HOUR }, (_, i) => FIRST_HOUR + i)
  const todayKey = startOfDay(new Date()).getTime()

  function newAt(day: Date, hour: number) {
    const start = new Date(day.getFullYear(), day.getMonth(), day.getDate(), hour)
    const end = new Date(start.getTime() + 3600000)
    setDraft({ id: null, title: '', start: toInput(start.toISOString()), end: toInput(end.toISOString()), kind: 'event' })
  }

  function openItem(item: CalendarItem) {
    if (item.kind === 'habit') {
      setHabitNote(`«${item.title}» es parte de tu rutina: cámbialo desde la sección Rutina.`)
      return
    }
    setHabitNote(null)
    setDraft({ id: item.id, title: item.title, start: toInput(item.start), end: toInput(item.end), kind: item.kind })
  }

  const label = `Del ${weekDays[0].toLocaleDateString('es-CO', { day: 'numeric', month: 'short' })} al ${weekDays[6].toLocaleDateString('es-CO', { day: 'numeric', month: 'short', year: 'numeric' })}`

  return (
    <>
      <PageHead title="Semana" lead={label} action={
        <div className="row week-nav">
          <button className="icon-btn" aria-label="Semana anterior" onClick={() => setWeek(addDays(week, -7))}><Icon name="back" /></button>
          <button className="ghost" onClick={() => { setWeek(startOfWeek(new Date())); setPicked((new Date().getDay() + 6) % 7) }}>Esta semana</button>
          <button className="icon-btn" aria-label="Semana siguiente" onClick={() => setWeek(addDays(week, 7))}><Icon name="next" /></button>
        </div>
      } />
      <Notice text={calendar.error} />
      {habitNote && <p className="hint">{habitNote}</p>}

      {narrow && (
        <div className="day-picker" role="group" aria-label="Día">
          {weekDays.map((d, i) => (
            <button key={d.getTime()} aria-pressed={picked === i} className={d.getTime() === todayKey ? 'is-today' : ''} onClick={() => setPicked(i)}>
              <span>{d.toLocaleDateString('es-CO', { weekday: 'narrow' })}</span>
              <strong>{d.getDate()}</strong>
            </button>
          ))}
        </div>
      )}

      <div className="legend" aria-label="Colores">
        <span className="event">Eventos</span><span className="block">Tareas agendadas</span><span className="habit">Rutina</span>
      </div>
      <p className="muted cal-hint">Toca una hora libre para agregar un evento.</p>

      <div className="cal-scroll">
        <div className={`cal ${narrow ? 'is-day' : ''}`}>
          <div className="cal-corner" />
          {days.map(d => (
            <div key={d.getTime()} className={`cal-day-head ${d.getTime() === todayKey ? 'is-today' : ''}`}>
              <span>{d.toLocaleDateString('es-CO', { weekday: 'short' })}</span>
              <strong>{d.getDate()}</strong>
            </div>
          ))}

          <div className="cal-hours">
            {hours.map(h => <div key={h} style={{ height: HOUR_PX }}><span>{h}:00</span></div>)}
          </div>

          {days.map(d => {
            const items = (calendar.data ?? []).filter(i => startOfDay(new Date(i.start)).getTime() === d.getTime())
            return (
              <div key={d.getTime()} className="cal-col" style={{ height: hours.length * HOUR_PX }}>
                {hours.map(h => (
                  <button key={h} className="cal-slot" style={{ height: HOUR_PX }}
                    aria-label={`Nuevo evento ${d.toLocaleDateString('es-CO')} a las ${h}:00`} onClick={() => newAt(d, h)} />
                ))}
                {placeDay(items).map(item => {
                  const start = new Date(item.start)
                  const end = new Date(item.end)
                  const top = Math.max(0, (minutesOf(start) - FIRST_HOUR * 60) / 60 * HOUR_PX)
                  const endMinutes = end.getDate() !== start.getDate() ? LAST_HOUR * 60 : minutesOf(end)
                  const height = Math.max(22, (endMinutes - Math.max(minutesOf(start), FIRST_HOUR * 60)) / 60 * HOUR_PX)
                  return (
                    <button key={`${item.kind}-${item.id}-${item.start}`} className={`cal-item ${item.kind}`}
                      style={{ top, height, left: `${(item.lane / item.lanes) * 100}%`, width: `${100 / item.lanes}%` }}
                      onClick={() => openItem(item)}>
                      <strong>{item.title}</strong>
                      {height >= 40 && <small>{fmtTime(item.start)}</small>}
                      {height >= 60 && item.kind === 'block' && <Course name={courseOf(item.taskId)} />}
                    </button>
                  )
                })}
              </div>
            )
          })}
        </div>
      </div>

      {draft && (
        <EventForm draft={draft} onClose={() => setDraft(null)} onSaved={() => { setDraft(null); void calendar.reload() }} />
      )}
    </>
  )
}

function EventForm({ draft, onClose, onSaved }: { draft: Draft; onClose: () => void; onSaved: () => void }) {
  const [form, setForm] = useState(draft)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault()
    const body = { title: form.title, start: fromInput(form.start)!, end: fromInput(form.end)! }
    setBusy(true); setError(null)
    try {
      if (draft.id) await api.updateEvent(draft.id, body)
      else await api.createEvent(body)
      onSaved()
    } catch (err) { setError(errorText(err)); setBusy(false) }
  }

  async function remove() {
    setBusy(true); setError(null)
    try { await api.deleteEvent(draft.id!); onSaved() }
    catch (err) { setError(errorText(err)); setBusy(false) }
  }

  return (
    <Modal title={draft.id ? (draft.kind === 'block' ? 'Tiempo para una tarea' : 'Editar evento') : 'Nuevo evento'} onClose={onClose}>
      <form className="form" onSubmit={submit}>
        <Field label="Título"><input required maxLength={200} autoFocus value={form.title} onChange={e => setForm({ ...form, title: e.target.value })} /></Field>
        <div className="form-row">
          <Field label="Empieza"><input type="datetime-local" required value={form.start} onChange={e => setForm({ ...form, start: e.target.value })} /></Field>
          <Field label="Termina"><input type="datetime-local" required value={form.end} onChange={e => setForm({ ...form, end: e.target.value })} /></Field>
        </div>
        <Notice text={error} />
        <div className="row between">
          {draft.id ? <button type="button" className="quiet danger-text" disabled={busy} onClick={remove}>{draft.kind === 'block' ? 'Quitar de la agenda' : 'Eliminar'}</button> : <span />}
          <button className="primary" disabled={busy}>Guardar</button>
        </div>
      </form>
    </Modal>
  )
}
