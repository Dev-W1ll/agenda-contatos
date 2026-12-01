// Cliente HTTP fino. Toda a comunicação com a API passa por aqui.

export interface Contact {
  id: string
  nome: string | null
  email: string | null
  telefone: string | null // só dígitos, ex.: 11912345678
  createdAt: string
  deletedAt: string | null
  restorableUntil: string | null
  status: 'active' | 'trashed' | 'anonymized'
}

export interface ContactInput {
  nome: string
  email: string
  telefone: string
}

export interface RejectedRow {
  line: number
  phone: string | null
  code: string
  reason: string
}

export interface ImportReport {
  totalRows: number
  imported: number
  rejected: number
  rejections: RejectedRow[]
}

/** Erro da API no formato { code, message } (ver DomainExceptionFilter no backend). */
export class ApiError extends Error {
  constructor(
    public status: number,
    public code: string,
    message: string
  ) {
    super(message)
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`/api${path}`, init)

  if (!res.ok) {
    let body: { code?: string; message?: string; title?: string } | null = null
    try {
      body = await res.json()
    } catch {
      /* resposta sem JSON */
    }
    throw new ApiError(res.status, body?.code ?? 'UNKNOWN', body?.message ?? body?.title ?? `Erro ${res.status}`)
  }

  if (res.status === 204) return undefined as T
  return (await res.json()) as T
}

const json = (method: string, body: unknown): RequestInit => ({
  method,
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(body)
})

export const api = {
  list: (search: string, trash: boolean) =>
    request<Contact[]>(`/contacts?status=${trash ? 'trash' : 'active'}&search=${encodeURIComponent(search)}`),
  create: (input: ContactInput) => request<Contact>('/contacts', json('POST', input)),
  update: (id: string, input: ContactInput) => request<Contact>(`/contacts/${id}`, json('PUT', input)),
  remove: (id: string) => request<void>(`/contacts/${id}`, { method: 'DELETE' }),
  restore: (id: string) => request<Contact>(`/contacts/${id}/restore`, { method: 'POST' }),
  anonymize: (id: string) => request<void>(`/contacts/${id}/anonymize`, { method: 'POST' }),
  importCsv: (file: File) => {
    const form = new FormData()
    form.append('file', file)
    return request<ImportReport>('/contacts/import', { method: 'POST', body: form })
  }
}

export function formatPhone(digits: string | null): string {
  if (!digits) return ''
  if (digits.length === 11) return `(${digits.slice(0, 2)}) ${digits.slice(2, 7)}-${digits.slice(7)}`
  if (digits.length === 10) return `(${digits.slice(0, 2)}) ${digits.slice(2, 6)}-${digits.slice(6)}`
  return digits
}

export function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('pt-BR') : ''
}
