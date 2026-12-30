export type ClaimStatus = 'Approved' | 'Denied' | 'Pended'
export type CoverageStatus = 'Active' | 'Terminated' | 'Suspended'

export interface Reason { code: string; description: string }

export interface CostShare {
  allowed: number; deductible: number; copay: number; coinsurance: number; memberPays: number; planPays: number
}

export interface Member {
  memberNumber: string; firstName: string; lastName: string; dateOfBirth: string
  planCode: string; planName: string; coverageStart: string; coverageEnd: string | null; status: CoverageStatus
  annualDeductible: number; deductibleMet: number; outOfPocketMax: number; outOfPocketMet: number
}

export interface Procedure { cptCode: string; description: string; allowedAmount: number }

export interface Eligibility {
  member: Member; serviceDate: string; procedure: Procedure | null
  isEligible: boolean; coverageActive: boolean; isCovered: boolean | null; requiresPriorAuth: boolean | null
  visitsRemaining: number | null; deductibleRemaining: number; outOfPocketRemaining: number
  estimate: CostShare | null; issues: Reason[]
}

export interface Claim {
  claimNumber: string; memberNumber: string; providerNpi: string; cptCode: string; serviceDate: string
  billedAmount: number; priorAuthNumber: string | null; status: ClaimStatus; allowedAmount: number
  deductibleAmount: number; copayAmount: number; coinsuranceAmount: number; memberResponsibility: number
  planPaid: number; receivedAtUtc: string; reasons: Reason[]
}

export interface ClaimRequest {
  memberNumber: string; providerNpi: string; cptCode: string; serviceDate: string
  billedAmount: number; priorAuthNumber?: string
}

export class ApiError extends Error {
  constructor(message: string, public status: number) { super(message) }
}

const TOKEN_KEY = 'claims-demo-token'

export const auth = {
  get: () => sessionStorage.getItem(TOKEN_KEY),
  set: (t: string) => sessionStorage.setItem(TOKEN_KEY, t),
  clear: () => sessionStorage.removeItem(TOKEN_KEY),
}

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const token = auth.get()
  const res = await fetch(`/api${path}`, {
    ...init,
    headers: {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...init.headers,
    },
  })
  if (res.status === 401 && path !== '/auth/token') {
    auth.clear()
    window.dispatchEvent(new Event('auth-expired'))
  }
  if (!res.ok) {
    let message = `Request failed (${res.status})`
    try {
      const body = await res.json()
      if (body.errors) message = Object.values(body.errors as Record<string, string[]>).flat().join(' ')
      else if (body.title) message = body.title
    } catch { /* not JSON */ }
    throw new ApiError(message, res.status)
  }
  return res.status === 204 ? (undefined as T) : res.json()
}

export const api = {
  login: (username: string, password: string) =>
    request<{ accessToken: string }>('/auth/token', { method: 'POST', body: JSON.stringify({ username, password }) }),
  members: () => request<Member[]>('/members'),
  procedures: () => request<Procedure[]>('/reference/procedures'),
  eligibility: (memberNumber: string, serviceDate: string, cptCode?: string) => {
    const q = new URLSearchParams({ memberNumber, serviceDate })
    if (cptCode) q.set('cptCode', cptCode)
    return request<Eligibility>(`/eligibility?${q}`)
  },
  claims: (memberNumber?: string) =>
    request<Claim[]>(`/claims${memberNumber ? `?memberNumber=${encodeURIComponent(memberNumber)}` : ''}`),
  submitClaim: (body: ClaimRequest) => request<Claim>('/claims', { method: 'POST', body: JSON.stringify(body) }),
  resetDemo: () => request<void>('/admin/reset-demo', { method: 'POST' }),
}

export const money = (n: number) => n.toLocaleString('en-US', { style: 'currency', currency: 'USD' })

export const todayLocal = () => {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}
