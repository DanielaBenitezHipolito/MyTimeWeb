import axios from 'axios'
import type { AxiosError } from 'axios'

export type Quadrant = 'UrgentImportant' | 'Important' | 'Urgent' | 'Neither'
export type AiSource = 'Ai' | 'Rules'

export interface User { id: string; name: string; email: string; timeZone: string; workdayStart: string; workdayEnd: string; workDays: number[]; focusMinutes: number; breakMinutes: number }
export interface AuthResponse { token: string; user: User }
export interface Task { id: string; title: string; notes: string | null; dueAt: string | null; estimatedMinutes: number; important: boolean; goalId: string | null; done: boolean; quadrant: Quadrant; category: string | null; availableAt: string | null }
export interface TaskInput { title: string; notes: string | null; dueAt: string | null; estimatedMinutes: number; important: boolean; goalId: string | null; done: boolean; category: string | null; availableAt: string | null }
export interface CalendarItem { id: string; title: string; start: string; end: string; kind: 'event' | 'block' | 'habit'; taskId: string | null }
export interface Habit { id: string; title: string; daysOfWeek: number[]; startTime: string; durationMinutes: number; active: boolean; streak: number; scheduledToday: boolean; doneToday: boolean; today: string; recentCheckins: string[]; tracked: boolean }
export interface HabitInput { title: string; daysOfWeek: number[]; startTime: string; durationMinutes: number; active: boolean; tracked: boolean }
export interface Goal { id: string; title: string; description: string | null; targetDate: string | null; totalTasks: number; doneTasks: number; progress: number }
export interface GoalInput { title: string; description: string | null; targetDate: string | null }
export interface Draft { kind: 'task' | 'event'; title: string; dueAt: string | null; startAt: string | null; minutes: number; important: boolean; category: string | null; availableAt: string | null }
export interface Suggestion { id: string; taskId: string; taskTitle: string; start: string; end: string; quadrant: Quadrant; atRisk: boolean }
export interface Plan { id: string | null; createdAt: string | null; summary: string; summarySource: AiSource | null; suggestions: Suggestion[]; unscheduled: { taskId: string; title: string; remainingMinutes: number }[] }

const TOKEN_KEY = 'mytime.token'

export const tokenStore = {
  get(): string | null {
    try { return localStorage.getItem(TOKEN_KEY) } catch { return null }
  },
  set(token: string | null) {
    try {
      if (token) localStorage.setItem(TOKEN_KEY, token)
      else localStorage.removeItem(TOKEN_KEY)
    } catch { /* sin almacenamiento la sesión dura lo que dure la pestaña */ }
  },
}

export class ApiError extends Error {
  status: number
  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

export const LOGOUT_EVENT = 'mytime:logout'

/** Cliente HTTP de la app: todas las peticiones a la API pasan por aquí. */
const http = axios.create({ baseURL: '/api', timeout: 90_000 })

// Antes de cada petición se adjunta el token de la sesión, si existe.
http.interceptors.request.use(config => {
  const token = tokenStore.get()
  if (token) config.headers.Authorization = `Bearer ${token}`
  return config
})

// Toda respuesta con error se convierte en un mensaje que la persona entiende.
http.interceptors.response.use(
  response => response,
  (error: AxiosError<{ detail?: string }>) => {
    const status = error.response?.status ?? 0
    if (status === 0) throw new ApiError(0, 'No pudimos conectarnos. Revisa tu internet e inténtalo de nuevo.')
    if (status === 401 && error.config?.headers.Authorization) window.dispatchEvent(new Event(LOGOUT_EVENT))
    if (status === 429) throw new ApiError(429, 'Demasiadas solicitudes seguidas. Espera un minuto.')
    throw new ApiError(status, error.response?.data?.detail ?? 'Algo salió mal. Inténtalo de nuevo.')
  },
)

async function request<T>(method: 'GET' | 'POST' | 'PUT' | 'DELETE', path: string, body?: unknown): Promise<T> {
  const response = await http.request<T>({ method, url: path, data: body })
  return response.data
}

const iso = (d: Date) => encodeURIComponent(d.toISOString())

export const api = {
  register: (b: { name: string; email: string; password: string; timeZone: string; acceptPrivacy: boolean }) => request<AuthResponse>('POST', '/auth/register', b),
  login: (b: { email: string; password: string }) => request<AuthResponse>('POST', '/auth/login', b),
  me: () => request<User>('GET', '/me'),
  saveSettings: (b: { name: string; timeZone: string; workdayStart: string; workdayEnd: string; workDays: number[]; focusMinutes: number; breakMinutes: number }) => request<User>('PUT', '/me/settings', b),
  deleteAccount: () => request<void>('DELETE', '/me'),

  tasks: () => request<Task[]>('GET', '/tasks'),
  createTask: (b: TaskInput) => request<Task>('POST', '/tasks', b),
  updateTask: (id: string, b: TaskInput) => request<Task>('PUT', `/tasks/${id}`, b),
  deleteTask: (id: string) => request<void>('DELETE', `/tasks/${id}`),

  calendar: (from: Date, to: Date) => request<CalendarItem[]>('GET', `/calendar?from=${iso(from)}&to=${iso(to)}`),
  createEvent: (b: { title: string; start: string; end: string }) => request<CalendarItem>('POST', '/calendar/events', b),
  updateEvent: (id: string, b: { title: string; start: string; end: string }) => request<CalendarItem>('PUT', `/calendar/events/${id}`, b),
  deleteEvent: (id: string) => request<void>('DELETE', `/calendar/events/${id}`),

  habits: () => request<Habit[]>('GET', '/habits'),
  createHabit: (b: HabitInput) => request<void>('POST', '/habits', b),
  updateHabit: (id: string, b: HabitInput) => request<void>('PUT', `/habits/${id}`, b),
  deleteHabit: (id: string) => request<void>('DELETE', `/habits/${id}`),
  checkIn: (id: string, date: string) => request<void>('PUT', `/habits/${id}/checkins/${date}`),
  uncheck: (id: string, date: string) => request<void>('DELETE', `/habits/${id}/checkins/${date}`),

  goals: () => request<Goal[]>('GET', '/goals'),
  createGoal: (b: GoalInput) => request<Goal>('POST', '/goals', b),
  updateGoal: (id: string, b: GoalInput) => request<void>('PUT', `/goals/${id}`, b),
  deleteGoal: (id: string) => request<void>('DELETE', `/goals/${id}`),

  capture: (text: string) => request<{ source: AiSource; drafts: Draft[] }>('POST', '/capture', { text }),
  confirmDrafts: (drafts: Draft[]) => request<{ tasks: number; events: number }>('POST', '/capture/confirm', { drafts }),

  currentPlan: () => request<Plan>('GET', '/plans/current'),
  generatePlan: (days: number, startDate?: string) => request<Plan>('POST', '/plans/generate', { days, startDate }),
  acceptSuggestion: (id: string, times?: { start: string; end: string }) => request<CalendarItem>('POST', `/suggestions/${id}/accept`, times ?? {}),
  discardSuggestion: (id: string) => request<void>('POST', `/suggestions/${id}/discard`),
}
