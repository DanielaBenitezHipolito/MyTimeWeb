import { useState } from 'react'
import type { FormEvent } from 'react'
import { api } from '../api'
import type { Goal, GoalInput } from '../api'
import { errorText, Field, Icon, Modal, Notice, PageHead, useLoad } from '../shared'

export default function Goals() {
  const goals = useLoad<Goal[]>(api.goals)
  const [editing, setEditing] = useState<Goal | 'new' | null>(null)

  return (
    <>
      <PageHead title="Metas" lead="Lo que quieres lograr. El avance sube cuando terminas los pendientes que le asignas."
        action={<button className="primary" onClick={() => setEditing('new')}><Icon name="plus" />Nueva meta</button>} />
      <Notice text={goals.error} />
      {goals.data?.length === 0 && (
        <div className="empty">
          <p>¿Qué quieres lograr este semestre?</p>
          <p className="muted">Por ejemplo: aprobar todas las materias o terminar las prácticas. Luego asígnale pendientes desde cada pendiente.</p>
        </div>
      )}

      <div className="goals">
        {goals.data?.map(g => (
          <article key={g.id} className="goal">
            <button className="task-body" onClick={() => setEditing(g)}>
              <span className="goal-title">{g.title}</span>
              {g.description && <small className="muted">{g.description}</small>}
            </button>
            <div className="progress" role="progressbar" aria-valuenow={g.progress} aria-valuemin={0} aria-valuemax={100} aria-label={`Avance de ${g.title}`}>
              <i style={{ width: `${g.progress}%` }} />
            </div>
            <small className="muted">
              {g.totalTasks === 0 ? 'Todavía no tiene pendientes asignados.' : `${g.doneTasks} de ${g.totalTasks} pendientes terminados (${g.progress} %).`}
              {g.targetDate && ` Para el ${new Date(`${g.targetDate}T12:00:00`).toLocaleDateString('es-CO', { day: 'numeric', month: 'long', year: 'numeric' })}.`}
            </small>
          </article>
        ))}
      </div>

      {editing && (
        <GoalForm goal={editing === 'new' ? null : editing} onClose={() => setEditing(null)}
          onSaved={() => { setEditing(null); void goals.reload() }} />
      )}
    </>
  )
}

function GoalForm({ goal, onClose, onSaved }: { goal: Goal | null; onClose: () => void; onSaved: () => void }) {
  const [form, setForm] = useState<GoalInput>({ title: goal?.title ?? '', description: goal?.description ?? null, targetDate: goal?.targetDate ?? null })
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true); setError(null)
    try {
      if (goal) await api.updateGoal(goal.id, form)
      else await api.createGoal(form)
      onSaved()
    } catch (err) { setError(errorText(err)); setBusy(false) }
  }

  async function remove() {
    if (!goal) return
    setBusy(true); setError(null)
    try { await api.deleteGoal(goal.id); onSaved() }
    catch (err) { setError(errorText(err)); setBusy(false) }
  }

  return (
    <Modal title={goal ? 'Editar meta' : 'Nueva meta'} onClose={onClose}>
      <form className="form" onSubmit={submit}>
        <Field label="¿Qué quieres lograr?"><input required maxLength={200} autoFocus value={form.title} onChange={e => setForm({ ...form, title: e.target.value })} /></Field>
        <Field label="Detalles (opcional)"><textarea rows={3} maxLength={2000} value={form.description ?? ''} onChange={e => setForm({ ...form, description: e.target.value || null })} /></Field>
        <Field label="¿Para cuándo?"><input type="date" value={form.targetDate ?? ''} onChange={e => setForm({ ...form, targetDate: e.target.value || null })} /></Field>
        <Notice text={error} />
        <div className="row between">
          {goal ? <button type="button" className="quiet danger-text" disabled={busy} onClick={remove}>Eliminar</button> : <span />}
          <button className="primary" disabled={busy}>Guardar</button>
        </div>
      </form>
    </Modal>
  )
}
