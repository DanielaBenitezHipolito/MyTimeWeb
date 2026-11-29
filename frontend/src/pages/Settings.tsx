import { useState } from 'react'
import type { FormEvent } from 'react'
import { api } from '../api'
import { useAuth } from '../auth'
import { useFocus } from '../focus'
import { errorText, Field, Modal, Notice, PageHead, WEEK_DAYS } from '../shared'

const CONFIRM_WORD = 'ELIMINAR'

export default function Settings() {
  const { user, setUser, signOut } = useAuth()
  const focus = useFocus()
  const [form, setForm] = useState({
    name: user!.name, timeZone: user!.timeZone, workdayStart: user!.workdayStart, workdayEnd: user!.workdayEnd, workDays: user!.workDays,
    focusMinutes: user!.focusMinutes, breakMinutes: user!.breakMinutes,
  })
  const [error, setError] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)
  const [busy, setBusy] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [word, setWord] = useState('')

  const toggleDay = (v: number) => setForm(f => ({
    ...f, workDays: f.workDays.includes(v) ? f.workDays.filter(d => d !== v) : [...f.workDays, v],
  }))

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true); setError(null); setSaved(false)
    try { setUser(await api.saveSettings(form)); setSaved(true) }
    catch (err) { setError(errorText(err)) }
    finally { setBusy(false) }
  }

  async function removeAccount() {
    setBusy(true); setError(null)
    try { await api.deleteAccount(); focus.forget(); signOut() }
    catch (err) { setError(errorText(err)); setDeleting(false); setBusy(false) }
  }

  return (
    <>
      <PageHead title="Ajustes" lead={user!.email} />
      <form className="panel form narrow" onSubmit={submit}>
        <h2>Cuándo puedes avanzar en tus pendientes</h2>
        <p className="muted">El plan solo propone tiempo en estos días y entre estas horas. Lo que ya tienes ocupado se configura en Rutina.</p>
        <Field label="Tu nombre"><input required maxLength={100} value={form.name} onChange={e => setForm({ ...form, name: e.target.value })} /></Field>
        <fieldset className="days">
          <legend>Días</legend>
          <div className="day-toggles">
            {WEEK_DAYS.map(d => (
              <label key={d.v} className={form.workDays.includes(d.v) ? 'on' : ''}>
                <input type="checkbox" aria-label={d.name} checked={form.workDays.includes(d.v)} onChange={() => toggleDay(d.v)} />
                {d.l}
              </label>
            ))}
          </div>
        </fieldset>
        <div className="form-row">
          <Field label="Desde"><input type="time" required value={form.workdayStart} onChange={e => setForm({ ...form, workdayStart: e.target.value })} /></Field>
          <Field label="Hasta"><input type="time" required value={form.workdayEnd} onChange={e => setForm({ ...form, workdayEnd: e.target.value })} /></Field>
        </div>
        <Field label="Zona horaria"><input required value={form.timeZone} onChange={e => setForm({ ...form, timeZone: e.target.value })} /></Field>
        <div className="form-row">
          <Field label="Pomodoro (minutos de concentración)"><input type="number" required min={5} max={90} value={form.focusMinutes || ''} onChange={e => setForm({ ...form, focusMinutes: Number(e.target.value) })} /></Field>
          <Field label="Descanso entre pomodoros (minutos)"><input type="number" required min={1} max={30} value={form.breakMinutes || ''} onChange={e => setForm({ ...form, breakMinutes: Number(e.target.value) })} /></Field>
        </div>
        <Notice text={error} />
        {saved && <p className="ok" role="status">Cambios guardados.</p>}
        <div className="row end"><button className="primary" disabled={busy || form.workDays.length === 0}>Guardar</button></div>
      </form>

      <section className="panel narrow stack-gap">
        <h2>Tu cuenta</h2>
        <div className="row">
          <button className="ghost" onClick={signOut}>Cerrar sesión</button>
          <button className="quiet danger-text" onClick={() => setDeleting(true)}>Eliminar mi cuenta</button>
        </div>
      </section>

      {deleting && (
        <Modal title="Eliminar tu cuenta" onClose={() => { setDeleting(false); setWord('') }}>
          <div className="form">
            <p>Se borrarán de forma definitiva tu cuenta, tareas, eventos, hábitos, metas y planes.</p>
            <Field label={`Escribe ${CONFIRM_WORD} para confirmar`}>
              <input value={word} onChange={e => setWord(e.target.value)} />
            </Field>
            <div className="row end">
              <button className="danger" disabled={busy || word !== CONFIRM_WORD} onClick={removeAccount}>Eliminar definitivamente</button>
            </div>
          </div>
        </Modal>
      )}
    </>
  )
}
