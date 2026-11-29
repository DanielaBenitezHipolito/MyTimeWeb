import { Navigate, NavLink, Outlet, Route, Routes } from 'react-router-dom'
import { useAuth } from './auth'
import { FocusBar, FocusProvider } from './focus'
import { Icon } from './shared'
import Login from './pages/Login'
import Today from './pages/Today'
import Tasks from './pages/Tasks'
import Calendar from './pages/Calendar'
import Habits from './pages/Habits'
import Goals from './pages/Goals'
import Settings from './pages/Settings'

const NAV = [
  { to: '/', label: 'Hoy', icon: 'today' },
  { to: '/pendientes', label: 'Pendientes', icon: 'list' },
  { to: '/semana', label: 'Semana', icon: 'week' },
  { to: '/rutina', label: 'Rutina', icon: 'routine' },
  { to: '/metas', label: 'Metas', icon: 'goal' },
  { to: '/ajustes', label: 'Ajustes', icon: 'settings' },
]

function Shell() {
  return (
    <div className="shell">
      <nav className="nav" aria-label="Principal">
        <span className="brand">MyTime</span>
        <ul>
          {NAV.map(item => (
            <li key={item.to}>
              <NavLink to={item.to} end={item.to === '/'}>
                <Icon name={item.icon} />
                <span>{item.label}</span>
              </NavLink>
            </li>
          ))}
        </ul>
      </nav>
      <main className="main">
        <FocusBar />
        <Outlet />
      </main>
    </div>
  )
}

export default function App() {
  const { user, loading } = useAuth()

  if (loading) return <p className="splash">Abriendo tu agenda…</p>
  if (!user) return <Login />

  return (
    <FocusProvider key={user.id}>
      <Routes>
        <Route element={<Shell />}>
          <Route index element={<Today />} />
          <Route path="pendientes" element={<Tasks />} />
          <Route path="semana" element={<Calendar />} />
          <Route path="rutina" element={<Habits />} />
          <Route path="metas" element={<Goals />} />
          <Route path="ajustes" element={<Settings />} />
          {/* Direcciones anteriores, por si alguien las guardó. */}
          <Route path="tareas" element={<Navigate to="/pendientes" replace />} />
          <Route path="calendario" element={<Navigate to="/semana" replace />} />
          <Route path="habitos" element={<Navigate to="/rutina" replace />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>
    </FocusProvider>
  )
}
