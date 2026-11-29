import { useState } from 'react'
import type { FormEvent } from 'react'
import { api } from '../api'
import type { Goal, Task, TaskInput } from '../api'
import {
  CategoryOptions, Course, courseTone, dayName, dueText, errorText, Field, fmtMinutes, fromInput,
  Icon, Modal, Notice, PageHead, startOfDay, toInput, useCourses, useLoad,
} from '../shared'

const BLANK: TaskInput = { title: '', notes: null, dueAt: null, estimatedMinutes: 60, important: false, goalId: null, done: false, category: null, availableAt: null }
/** Filtro: todas, una materia o las tareas sin materia. */
const ALL = '', NONE = '\u0000'

const toInputModel = (t: Task): TaskInput => ({
  title: t.title, notes: t.notes, dueAt: t.dueAt, estimatedMinutes: t.estimatedMinutes, important: t.important, goalId: t.goalId, done: t.done,
  category: t.category, availableAt: t.availableAt,
})

/** Agrupa por cuándo hay que entregar, que es como piensa un estudiante. */
function bucketOf(t: Task, now: number) {
  if (!t.dueAt) return 'Sin fecha de entrega'
  const due = +new Date(t.dueAt)
  if (due < now) return 'Vencidas'
  const days = Math.round((startOfDay(new Date(due)).getTime() - startOfDay(new Date(now)).getTime()) / 864e5)
  if (days === 0) return 'Hoy'
  if (days === 1) return 'Mañana'
  if (days <= 7) return 'Esta semana'
  if (days <= 14) return 'La próxima semana'
  return 'Más adelante'
}
const BUCKETS = ['Vencidas', 'Hoy', 'Mañana', 'Esta semana', 'La próxima semana', 'Más adelante', 'Sin fecha de entrega']

export default function Tasks() {
  const tasks = useLoad<Task[]>(api.tasks)
  const goals = useLoad<Goal[]>(api.goals)
  const [editing, setEditing] = useState<Task | 'new' | null>(null)
  const [showDone, setShowDone] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [filter, setFilter] = useState(ALL)
  const [now] = useState(() => Date.now())

  const all = tasks.data ?? []
  const categories = useCourses(all)
  const uncategorized = all.some(t => !t.category)
  const active = filter === ALL || filter === NONE || categories.includes(filter) ? filter : ALL
  const visible = all.filter(t => active === ALL || (active === NONE ? !t.category : t.category === active))
  const open = visible.filter(t => !t.done).sort((a, b) => (a.dueAt ? +new Date(a.dueAt) : Infinity) - (b.dueAt ? +new Date(b.dueAt) : Infinity))
  const done = visible.filter(t => t.done)
  const pending = (c: string) => all.filter(t => !t.done && (c === ALL || (c === NONE ? !t.category : t.category === c))).length

  async function toggle(t: Task) {
    setError(null)
    try {
      await api.updateTask(t.id, { ...toInputModel(t), done: !t.done })
      await Promise.all([tasks.reload(), goals.reload()])
    } catch (e) { setError(errorText(e)) }
  }

  const lead = tasks.data
    ? pending(ALL) === 0 ? 'No tienes nada pendiente.' : `${pending(ALL)} por hacer, ordenados por fecha de entrega.`
    : undefined

  return (
    <>
      <PageHead title="Pendientes" lead={lead}
        action={<button className="primary" onClick={() => setEditing('new')}><Icon name="plus" />Nuevo pendiente</button>} />
      <Notice text={error ?? tasks.error} />

      {categories.length > 0 && (
        <nav className="filters" aria-label="Filtrar por materia o proyecto">
          <button aria-pressed={active === ALL} onClick={() => setFilter(ALL)}>Todo <small>{pending(ALL)}</small></button>
          {categories.map(c => (
            <button key={c} className={`tone-${courseTone(c)}`} aria-pressed={active === c} onClick={() => setFilter(c)}>
              <i className="swatch" aria-hidden="true" />{c} <small>{pending(c)}</small>
            </button>
          ))}
          {uncategorized && <button aria-pressed={active === NONE} onClick={() => setFilter(NONE)}>Sin materia <small>{pending(NONE)}</small></button>}
        </nav>
      )}

      {tasks.data && open.length === 0 && (
        <div className="empty">
          <p>{active === ALL ? 'Nada pendiente por aquí.' : 'Nada pendiente en esta materia.'}</p>
          <p className="muted">Puedes anotar varios a la vez desde Hoy, pegando la lista de tu plataforma.</p>
        </div>
      )}

      {BUCKETS.map(bucket => {
        const list = open.filter(t => bucketOf(t, now) === bucket)
        if (list.length === 0) return null
        return (
          <section key={bucket} className={`bucket ${bucket === 'Vencidas' ? 'is-late' : ''}`}>
            <h2>{bucket} <small>{list.length}</small></h2>
            <ul className="task-list">
              {list.map(t => <TaskRow key={t.id} task={t} showCourse={active === ALL} now={now} onToggle={toggle} onEdit={setEditing} />)}
            </ul>
          </section>
        )
      })}

      {done.length > 0 && (
        <section className="bucket is-done-list">
          <button className="quiet" onClick={() => setShowDone(!showDone)} aria-expanded={showDone}>
            {showDone ? 'Ocultar' : 'Ver'} terminados ({done.length})
          </button>
          {showDone && <ul className="task-list">{done.map(t => <TaskRow key={t.id} task={t} showCourse={active === ALL} now={now} onToggle={toggle} onEdit={setEditing} />)}</ul>}
        </section>
      )}

      {editing && (
        <TaskForm
          task={editing === 'new' ? null : editing}
          goals={goals.data ?? []}
          categories={categories}
          defaultCategory={active === ALL || active === NONE ? null : active}
          onClose={() => setEditing(null)}
          onSaved={() => { setEditing(null); void tasks.reload(); void goals.reload() }}
        />
      )}
    </>
  )
}

function TaskRow({ task, showCourse, now, onToggle, onEdit }: { task: Task; showCourse: boolean; now: number; onToggle: (t: Task) => void; onEdit: (t: Task) => void }) {
  const opensLater = !task.done && task.availableAt && +new Date(task.availableAt) > now
  const priority = !task.done && task.quadrant === 'UrgentImportant'
  return (
    <li className={`task ${task.done ? 'is-done' : ''} ${opensLater ? 'is-waiting' : ''}`}>
      <label className="tick">
        <input type="checkbox" checked={task.done} onChange={() => onToggle(task)} />
        <span className="box" aria-hidden="true"><Icon name="check" /></span>
        <span className="sr-only">{task.done ? 'Marcar como pendiente' : 'Marcar como terminado'}: {task.title}</span>
      </label>
      <button className="task-body" onClick={() => onEdit(task)}>
        <span className="task-title">
          {priority && <span className="priority" title="Urgente e importante"><Icon name="flag" /><span className="sr-only">Urgente e importante.</span></span>}
          {task.title}
        </span>
        <span className="task-meta">
          {showCourse && <Course name={task.category} />}
          {opensLater && <span>Abre {dayName(task.availableAt!).toLowerCase()}</span>}
          {task.dueAt && <span>{task.done ? 'Era para' : 'Entrega'} {dueText(task.dueAt).toLowerCase()}</span>}
          <span>{fmtMinutes(task.estimatedMinutes)}</span>
        </span>
      </button>
    </li>
  )
}

function TaskForm({ task, goals, categories, defaultCategory, onClose, onSaved }: {
  task: Task | null; goals: Goal[]; categories: string[]; defaultCategory: string | null; onClose: () => void; onSaved: () => void
}) {
  const [form, setForm] = useState<TaskInput>(task ? toInputModel(task) : { ...BLANK, category: defaultCategory })
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true); setError(null)
    try {
      if (task) await api.updateTask(task.id, form)
      else await api.createTask(form)
      onSaved()
    } catch (err) { setError(errorText(err)); setBusy(false) }
  }

  async function remove() {
    if (!task) return
    setBusy(true); setError(null)
    try { await api.deleteTask(task.id); onSaved() }
    catch (err) { setError(errorText(err)); setBusy(false) }
  }

  return (
    <Modal title={task ? 'Editar pendiente' : 'Nuevo pendiente'} onClose={onClose}>
      <form className="form" onSubmit={submit}>
        <Field label="¿Qué tienes que hacer?"><input required maxLength={200} autoFocus value={form.title} onChange={e => setForm({ ...form, title: e.target.value })} /></Field>
        <Field label="Materia o proyecto">
          <input list="task-categories" maxLength={80} placeholder="Por ejemplo: Fundamentos de ciberseguridad" value={form.category ?? ''}
            onChange={e => setForm({ ...form, category: e.target.value || null })} />
          <CategoryOptions id="task-categories" values={categories} />
        </Field>
        <div className="form-row">
          <Field label="Entrega">
            <input type="datetime-local" value={toInput(form.dueAt)} onChange={e => setForm({ ...form, dueAt: fromInput(e.target.value) })} />
          </Field>
          <Field label="Te toma (minutos)">
            <input type="number" required min={5} max={1440} step={5} value={form.estimatedMinutes} onChange={e => setForm({ ...form, estimatedMinutes: Number(e.target.value) })} />
          </Field>
        </div>
        <Field label="Abre" hint="Si la actividad todavía no está disponible, no la agendamos antes de esta fecha.">
          <input type="datetime-local" value={toInput(form.availableAt)} onChange={e => setForm({ ...form, availableAt: fromInput(e.target.value) })} />
        </Field>
        <label className="check">
          <input type="checkbox" checked={form.important} onChange={e => setForm({ ...form, important: e.target.checked })} />
          <span>Es importante (afecta mi nota, mi trabajo o mi salud)</span>
        </label>
        <details className="more">
          <summary>Notas y meta</summary>
          <Field label="Meta">
            <select value={form.goalId ?? ''} onChange={e => setForm({ ...form, goalId: e.target.value || null })}>
              <option value="">Sin meta</option>
              {goals.map(g => <option key={g.id} value={g.id}>{g.title}</option>)}
            </select>
          </Field>
          <Field label="Notas"><textarea rows={3} maxLength={2000} value={form.notes ?? ''} onChange={e => setForm({ ...form, notes: e.target.value || null })} /></Field>
        </details>
        <Notice text={error} />
        <div className="row between">
          {task ? <button type="button" className="quiet danger-text" disabled={busy} onClick={remove}>Eliminar</button> : <span />}
          <button className="primary" disabled={busy}>Guardar</button>
        </div>
      </form>
    </Modal>
  )
}
