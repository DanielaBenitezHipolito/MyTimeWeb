import { useState } from 'react'
import type { FormEvent } from 'react'
import { api } from '../api'
import type { Habit, HabitInput } from '../api'
import { errorText, Field, Icon, Modal, Notice, PageHead, useLoad, WEEK_DAYS } from '../shared'

const WEEKDAYS = [1, 2, 3, 4, 5]
const EVERY_DAY = [0, 1, 2, 3, 4, 5, 6]

/** Atajos para armar la rutina rápido; todo se puede ajustar antes de guardar. */
const PRESETS: { label: string; input: HabitInput }[] = [
  { label: 'Trabajo', input: { title: 'Trabajo', daysOfWeek: WEEKDAYS, startTime: '08:00', durationMinutes: 540, active: true, tracked: false } },
  { label: 'Clases', input: { title: 'Clases', daysOfWeek: [6], startTime: '08:00', durationMinutes: 240, active: true, tracked: false } },
  { label: 'Almuerzo', input: { title: 'Almuerzo', daysOfWeek: EVERY_DAY, startTime: '12:30', durationMinutes: 60, active: true, tracked: false } },
  { label: 'Transporte', input: { title: 'Transporte', daysOfWeek: WEEKDAYS, startTime: '17:00', durationMinutes: 60, active: true, tracked: false } },
  { label: 'Ejercicio', input: { title: 'Ejercicio', daysOfWeek: [1, 3, 5], startTime: '06:00', durationMinutes: 45, active: true, tracked: true } },
  { label: 'Leer', input: { title: 'Leer', daysOfWeek: EVERY_DAY, startTime: '21:00', durationMinutes: 30, active: true, tracked: true } },
]

const BLANK: HabitInput = { title: '', daysOfWeek: WEEKDAYS, startTime: '07:00', durationMinutes: 60, active: true, tracked: false }

const toMinutes = (hhmm: string) => { const [h, m] = hhmm.split(':').map(Number); return h * 60 + m }
const toClock = (minutes: number) => {
  const m = ((minutes % 1440) + 1440) % 1440
  return `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`
}
const endOf = (h: { startTime: string; durationMinutes: number }) => toClock(toMinutes(h.startTime) + h.durationMinutes)
const fmtClock = (hhmm: string) => new Date(`2000-01-01T${hhmm}:00`).toLocaleTimeString('es-CO', { hour: 'numeric', minute: '2-digit' })
const range = (h: { startTime: string; durationMinutes: number }) => `${fmtClock(h.startTime)} a ${fmtClock(endOf(h))}`

function daysText(days: number[]) {
  const set = [...days].sort().join()
  if (set === '0,1,2,3,4,5,6') return 'Todos los días'
  if (set === '1,2,3,4,5') return 'Lunes a viernes'
  if (set === '0,6') return 'Fines de semana'
  return WEEK_DAYS.filter(d => days.includes(d.v)).map(d => d.name.toLowerCase()).join(', ').replace(/^./, c => c.toUpperCase())
}

export default function Habits() {
  const habits = useLoad<Habit[]>(api.habits)
  const [editing, setEditing] = useState<{ habit: Habit | null; input: HabitInput } | null>(null)
  const [error, setError] = useState<string | null>(null)

  const list = habits.data ?? []
  const fixed = list.filter(h => !h.tracked)
  const tracked = list.filter(h => h.tracked)

  async function toggle(h: Habit) {
    setError(null)
    try {
      await (h.doneToday ? api.uncheck(h.id, h.today) : api.checkIn(h.id, h.today))
      await habits.reload()
    } catch (e) { setError(errorText(e)) }
  }

  const edit = (h: Habit) => setEditing({
    habit: h, input: { title: h.title, daysOfWeek: h.daysOfWeek, startTime: h.startTime, durationMinutes: h.durationMinutes, active: h.active, tracked: h.tracked },
  })

  return (
    <>
      <PageHead title="Tu rutina" lead="Lo que haces cada semana. Tu plan nunca pone tareas encima de estas horas."
        action={<button className="primary" onClick={() => setEditing({ habit: null, input: BLANK })}><Icon name="plus" />Agregar a mi rutina</button>} />
      <Notice text={error ?? habits.error} />

      <section className="presets">
        <h2>{list.length === 0 ? 'Empieza por lo que ya haces cada semana' : 'Agregar rápido'}</h2>
        <div className="preset-list">
          {PRESETS.map(p => (
            <button key={p.label} className="ghost" onClick={() => setEditing({ habit: null, input: p.input })}><Icon name="plus" />{p.label}</button>
          ))}
        </div>
      </section>

      {list.some(h => h.active) && <WeekStrip habits={list.filter(h => h.active)} onOpen={edit} />}

      {fixed.length > 0 && (
        <section className="routine-group">
          <h2>Horarios fijos</h2>
          <p className="muted">Tiempo reservado: trabajo, clases, transporte, comidas.</p>
          <ul className="routine-list">
            {fixed.map(h => (
              <li key={h.id} className={h.active ? '' : 'is-off'}>
                <button className="routine-body" onClick={() => edit(h)}>
                  <strong>{h.title}</strong>
                  <span>{daysText(h.daysOfWeek)}, {range(h)}{h.active ? '' : ' (en pausa)'}</span>
                </button>
              </li>
            ))}
          </ul>
        </section>
      )}

      {tracked.length > 0 && (
        <section className="routine-group">
          <h2>Hábitos que quieres mantener</h2>
          <p className="muted">Márcalos cada día para llevar tu racha.</p>
          <ul className="routine-list">
            {tracked.map(h => (
              <li key={h.id} className={h.active ? '' : 'is-off'}>
                <button className="routine-body" onClick={() => edit(h)}>
                  <strong>{h.title}</strong>
                  <span>{daysText(h.daysOfWeek)}, {range(h)}{h.active ? '' : ' (en pausa)'}</span>
                  <span className="streak">{h.streak > 0 ? `${h.streak} ${h.streak === 1 ? 'vez seguida' : 'veces seguidas'}` : 'Sin racha todavía'}</span>
                  <span className="dots" aria-label={`${h.recentCheckins.length} veces en las últimas 4 semanas`}>
                    {Array.from({ length: 28 }, (_, i) => {
                      const d = new Date(`${h.today}T12:00:00`)
                      d.setDate(d.getDate() - (27 - i))
                      const key = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
                      return <i key={key} className={h.recentCheckins.includes(key) ? 'on' : ''} />
                    })}
                  </span>
                </button>
                {h.active && h.scheduledToday && (
                  <button className={`habit-check ${h.doneToday ? 'is-done' : ''}`} aria-pressed={h.doneToday} onClick={() => toggle(h)}>
                    <span className="box"><Icon name="check" /></span>
                    <span>{h.doneToday ? 'Hecho hoy' : 'Marcar hoy'}</span>
                  </button>
                )}
              </li>
            ))}
          </ul>
        </section>
      )}

      {editing && (
        <RoutineForm habit={editing.habit} initial={editing.input} onClose={() => setEditing(null)}
          onSaved={() => { setEditing(null); void habits.reload() }} />
      )}
    </>
  )
}

/** La semana tipo de un vistazo: qué horas ya están ocupadas cada día. */
function WeekStrip({ habits, onOpen }: { habits: Habit[]; onOpen: (h: Habit) => void }) {
  return (
    <section className="week-strip" aria-label="Tu semana tipo">
      {WEEK_DAYS.map(d => {
        const items = habits.filter(h => h.daysOfWeek.includes(d.v)).sort((a, b) => a.startTime.localeCompare(b.startTime))
        return (
          <div key={d.v} className="strip-day">
            <h3>{d.name.slice(0, 3)}</h3>
            {items.length === 0 && <p className="muted">Libre</p>}
            {items.map(h => (
              <button key={h.id} className={`strip-item ${h.tracked ? 'is-habit' : ''}`} onClick={() => onOpen(h)}>
                <time>{fmtClock(h.startTime)}</time>
                <span>{h.title}</span>
              </button>
            ))}
          </div>
        )
      })}
    </section>
  )
}

function RoutineForm({ habit, initial, onClose, onSaved }: { habit: Habit | null; initial: HabitInput; onClose: () => void; onSaved: () => void }) {
  const [form, setForm] = useState<HabitInput>(initial)
  const [end, setEnd] = useState(endOf(initial))
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const span = (toMinutes(end) - toMinutes(form.startTime) + 1440) % 1440
  const crossesMidnight = toMinutes(end) < toMinutes(form.startTime)

  const toggleDay = (v: number) => setForm(f => ({
    ...f, daysOfWeek: f.daysOfWeek.includes(v) ? f.daysOfWeek.filter(d => d !== v) : [...f.daysOfWeek, v],
  }))

  async function submit(e: FormEvent) {
    e.preventDefault()
    if (span < 5) { setError('La hora final debe ser después de la inicial.'); return }
    const body = { ...form, durationMinutes: span }
    setBusy(true); setError(null)
    try {
      if (habit) await api.updateHabit(habit.id, body)
      else await api.createHabit(body)
      onSaved()
    } catch (err) { setError(errorText(err)); setBusy(false) }
  }

  async function remove() {
    if (!habit) return
    setBusy(true); setError(null)
    try { await api.deleteHabit(habit.id); onSaved() }
    catch (err) { setError(errorText(err)); setBusy(false) }
  }

  return (
    <Modal title={habit ? 'Editar' : 'Agregar a tu rutina'} onClose={onClose}>
      <form className="form" onSubmit={submit}>
        <Field label="¿Qué es?"><input required maxLength={200} autoFocus placeholder="Trabajo, clases, gimnasio…" value={form.title} onChange={e => setForm({ ...form, title: e.target.value })} /></Field>
        <fieldset className="days">
          <legend>¿Qué días?</legend>
          <div className="day-toggles">
            {WEEK_DAYS.map(d => (
              <label key={d.v} className={form.daysOfWeek.includes(d.v) ? 'on' : ''}>
                <input type="checkbox" aria-label={d.name} checked={form.daysOfWeek.includes(d.v)} onChange={() => toggleDay(d.v)} />
                {d.l}
              </label>
            ))}
          </div>
          <div className="row wrap">
            <button type="button" className="quiet small" onClick={() => setForm({ ...form, daysOfWeek: WEEKDAYS })}>Lunes a viernes</button>
            <button type="button" className="quiet small" onClick={() => setForm({ ...form, daysOfWeek: EVERY_DAY })}>Todos los días</button>
          </div>
        </fieldset>
        <div className="form-row">
          <Field label="Desde"><input type="time" required value={form.startTime} onChange={e => setForm({ ...form, startTime: e.target.value })} /></Field>
          <Field label="Hasta" hint={crossesMidnight ? 'Termina al día siguiente.' : undefined}><input type="time" required value={end} onChange={e => setEnd(e.target.value)} /></Field>
        </div>
        <label className="check">
          <input type="checkbox" checked={form.tracked} onChange={e => setForm({ ...form, tracked: e.target.checked })} />
          <span>Es un hábito: quiero marcarlo cada día y ver mi racha</span>
        </label>
        {habit && (
          <label className="check">
            <input type="checkbox" checked={!form.active} onChange={e => setForm({ ...form, active: !e.target.checked })} />
            <span>Pausar por ahora (deja libre ese tiempo)</span>
          </label>
        )}
        <Notice text={error} />
        <div className="row between">
          {habit ? <button type="button" className="quiet danger-text" disabled={busy} onClick={remove}>Eliminar</button> : <span />}
          <button className="primary" disabled={busy || form.daysOfWeek.length === 0}>Guardar</button>
        </div>
      </form>
    </Modal>
  )
}
