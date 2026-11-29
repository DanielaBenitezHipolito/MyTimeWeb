import { useState } from 'react'
import type { FormEvent } from 'react'
import { api } from '../api'
import { useAuth } from '../auth'
import { errorText, Field, Notice } from '../shared'

export default function Login() {
  const { signIn } = useAuth()
  const [mode, setMode] = useState<'login' | 'register'>('login')
  const [form, setForm] = useState({ name: '', email: '', password: '', accept: false })
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const registering = mode === 'register'

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      signIn(registering
        ? await api.register({
            name: form.name, email: form.email, password: form.password, acceptPrivacy: form.accept,
            timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
          })
        : await api.login({ email: form.email, password: form.password }))
    } catch (err) {
      setError(errorText(err))
      setBusy(false)
    }
  }

  return (
    <div className="login">
      <section className="login-intro">
        <span className="brand">MyTime</span>
        <h1>Organiza tus entregas y tu semana.</h1>
        <ul className="login-points">
          <li>Separa tus entregas por materia y fecha.</li>
          <li>Respeta tu trabajo, tus clases y tu rutina.</li>
          <li>Tú decides qué se queda en tu agenda.</li>
        </ul>
      </section>

      <form className="panel login-form" onSubmit={submit}>
        <h2>{registering ? 'Crea tu cuenta' : 'Entra a tu cuenta'}</h2>
        {registering && (
          <Field label="Nombre">
            <input required maxLength={100} autoComplete="name" value={form.name} onChange={e => setForm({ ...form, name: e.target.value })} />
          </Field>
        )}
        <Field label="Correo">
          <input required type="email" autoComplete="email" value={form.email} onChange={e => setForm({ ...form, email: e.target.value })} />
        </Field>
        <Field label="Contraseña">
          <input required type="password" minLength={registering ? 8 : undefined} maxLength={72}
            autoComplete={registering ? 'new-password' : 'current-password'}
            value={form.password} onChange={e => setForm({ ...form, password: e.target.value })} />
        </Field>

        {registering && (
          <>
            <details className="privacy">
              <summary>Cómo tratamos tus datos</summary>
              <p>
                Guardamos tu nombre, correo y lo que registres (tareas, eventos, hábitos y metas) solo para prestarte el servicio.
                Lo que escribes para organizar se procesa con un modelo de lenguaje en Azure AI Foundry.
                Medimos de forma anónima si aceptas o descartas las sugerencias. Puedes eliminar tu cuenta y tus datos
                cuando quieras desde Ajustes (Ley 1581 de 2012).
              </p>
            </details>
            <label className="check">
              <input type="checkbox" required checked={form.accept} onChange={e => setForm({ ...form, accept: e.target.checked })} />
              <span>Autorizo el tratamiento de mis datos personales.</span>
            </label>
          </>
        )}

        <Notice text={error} />
        <button className="primary" disabled={busy}>{busy ? 'Un momento…' : registering ? 'Crear cuenta' : 'Entrar'}</button>
        <button type="button" className="link" onClick={() => { setMode(registering ? 'login' : 'register'); setError(null) }}>
          {registering ? 'Ya tengo cuenta' : 'Quiero crear una cuenta'}
        </button>
      </form>
    </div>
  )
}
