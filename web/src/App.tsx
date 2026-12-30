import { useCallback, useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { api, auth, money, todayLocal, type Claim, type CostShare, type Eligibility, type Member, type Procedure, type Reason } from './api'

type Tab = 'eligibility' | 'claim' | 'history'

const SCENARIOS = [
  { member: 'MBR-100101', cpt: '99213', text: 'Office visit: approved with a $30 copay' },
  { member: 'MBR-100101', cpt: '70551', text: 'MRI with no prior auth: denied 197' },
  { member: 'MBR-100102', cpt: '70551', text: 'MRI, deductible already met: 20% coinsurance' },
  { member: 'MBR-100103', cpt: '97110', text: 'Physical therapy, 12 of 12 visits used: denied 119' },
  { member: 'MBR-100104', cpt: '99213', text: 'Coverage ended 30 days ago: denied 27' },
  { member: 'MBR-100105', cpt: '99213', text: 'Coverage starts next month: denied 26' },
  { member: 'MBR-100106', cpt: '99213', text: 'Suspended coverage: pended for review' },
  { member: 'MBR-100101', cpt: '11950', text: 'Cosmetic filler: not covered, denied 204' },
]

export default function App() {
  const [signedIn, setSignedIn] = useState(() => !!auth.get())

  useEffect(() => {
    const onExpired = () => setSignedIn(false)
    window.addEventListener('auth-expired', onExpired)
    return () => window.removeEventListener('auth-expired', onExpired)
  }, [])

  return signedIn ? <Console onSignOut={() => { auth.clear(); setSignedIn(false) }} /> : <Login onSignIn={() => setSignedIn(true)} />
}

function Login({ onSignIn }: { onSignIn: () => void }) {
  const [username, setUsername] = useState('demo')
  const [password, setPassword] = useState('demo123')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError('')
    try {
      const { accessToken } = await api.login(username, password)
      auth.set(accessToken)
      onSignIn()
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Sign in failed')
    } finally { setBusy(false) }
  }

  return (
    <main className="login">
      <form onSubmit={submit} className="card">
        <h1>Claims eligibility console</h1>
        <p className="muted">Demo sign-in. Credentials are pre-filled: <code>demo</code> / <code>demo123</code></p>
        <label>Username<input id="username" value={username} onChange={e => setUsername(e.target.value)} autoComplete="username" /></label>
        <label>Password<input id="password" type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete="current-password" /></label>
        {error && <p className="error" role="alert">{error}</p>}
        <button className="primary" disabled={busy}>{busy ? 'Signing in…' : 'Sign in'}</button>
      </form>
    </main>
  )
}

function Console({ onSignOut }: { onSignOut: () => void }) {
  const [members, setMembers] = useState<Member[]>([])
  const [procedures, setProcedures] = useState<Procedure[]>([])
  const [selected, setSelected] = useState('MBR-100101')
  const [cpt, setCpt] = useState('99213')
  const [tab, setTab] = useState<Tab>('eligibility')
  const [error, setError] = useState('')

  const loadMembers = useCallback(() => api.members().then(setMembers).catch(e => setError(e.message)), [])

  useEffect(() => {
    loadMembers()
    api.procedures().then(setProcedures).catch(e => setError(e.message))
  }, [loadMembers])

  const reset = async () => {
    await api.resetDemo()
    await loadMembers()
    setTab('eligibility')
  }

  const member = members.find(m => m.memberNumber === selected)

  return (
    <div className="shell">
      <header>
        <strong>Claims eligibility console</strong>
        <span className="muted small">Synthetic demo data, no real patients</span>
        <div className="spacer" />
        <button onClick={reset}>Reset demo data</button>
        <button onClick={onSignOut}>Sign out</button>
      </header>
      {error && <p className="error banner" role="alert">{error}. Is the API running on port 5076?</p>}

      <div className="layout">
        <aside>
          <h2>Members</h2>
          <ul className="members">
            {members.map(m => (
              <li key={m.memberNumber}>
                <button className={m.memberNumber === selected ? 'member active' : 'member'} onClick={() => setSelected(m.memberNumber)}>
                  <span className="name">{m.firstName} {m.lastName}</span>
                  <span className="small muted">{m.memberNumber} · {m.planName}</span>
                  <StatusPill status={m.status} />
                </button>
              </li>
            ))}
          </ul>
          <h2>Try these</h2>
          <ul className="scenarios">
            {SCENARIOS.map(s => (
              <li key={s.text}>
                <button className="link" onClick={() => { setSelected(s.member); setCpt(s.cpt); setTab('eligibility') }}>{s.text}</button>
              </li>
            ))}
          </ul>
        </aside>

        <main>
          {member && <MemberSummary m={member} />}
          <nav className="tabs" role="tablist">
            {(['eligibility', 'claim', 'history'] as Tab[]).map(t => (
              <button key={t} role="tab" aria-selected={tab === t} className={tab === t ? 'tab on' : 'tab'} onClick={() => setTab(t)}>
                {{ eligibility: 'Check eligibility', claim: 'Submit claim', history: 'Claims history' }[t]}
              </button>
            ))}
          </nav>
          {tab === 'eligibility' && <EligibilityPanel memberNumber={selected} cpt={cpt} setCpt={setCpt} procedures={procedures} />}
          {tab === 'claim' && <ClaimPanel memberNumber={selected} cpt={cpt} setCpt={setCpt} procedures={procedures} onSubmitted={loadMembers} />}
          {tab === 'history' && <HistoryPanel memberNumber={selected} />}
        </main>
      </div>
    </div>
  )
}

function MemberSummary({ m }: { m: Member }) {
  return (
    <section className="summary">
      <div>
        <h1>{m.firstName} {m.lastName}</h1>
        <p className="muted">{m.memberNumber} · {m.planName} · Coverage {m.coverageStart} to {m.coverageEnd ?? 'ongoing'}</p>
      </div>
      <Meter label="Deductible met" value={m.deductibleMet} max={m.annualDeductible} />
      <Meter label="Out-of-pocket met" value={m.outOfPocketMet} max={m.outOfPocketMax} />
    </section>
  )
}

function Meter({ label, value, max }: { label: string; value: number; max: number }) {
  const pct = max ? Math.min(100, (value / max) * 100) : 0
  return (
    <div className="meter">
      <div className="small">{label}: <b>{money(value)}</b> of {money(max)}</div>
      <div className="track"><div className="fill" style={{ width: `${pct}%` }} /></div>
    </div>
  )
}

function ProcedureSelect({ value, onChange, procedures }: { value: string; onChange: (v: string) => void; procedures: Procedure[] }) {
  return (
    <label>Procedure (CPT)
      <select id="cpt" value={value} onChange={e => onChange(e.target.value)}>
        {procedures.map(p => <option key={p.cptCode} value={p.cptCode}>{p.cptCode} · {p.description}</option>)}
      </select>
    </label>
  )
}

function EligibilityPanel({ memberNumber, cpt, setCpt, procedures }:
  { memberNumber: string; cpt: string; setCpt: (v: string) => void; procedures: Procedure[] }) {
  const [date, setDate] = useState(todayLocal())
  const [result, setResult] = useState<Eligibility | null>(null)
  const [error, setError] = useState('')

  const check = useCallback(async () => {
    setError('')
    try { setResult(await api.eligibility(memberNumber, date, cpt)) }
    catch (e) { setResult(null); setError(e instanceof Error ? e.message : 'Check failed') }
  }, [memberNumber, date, cpt])

  useEffect(() => { check() }, [check])

  return (
    <section className="panel">
      <form className="row" onSubmit={e => { e.preventDefault(); check() }}>
        <label>Service date<input id="elig-date" type="date" value={date} onChange={e => setDate(e.target.value)} /></label>
        <ProcedureSelect value={cpt} onChange={setCpt} procedures={procedures} />
        <button className="primary">Check</button>
      </form>
      {error && <p className="error">{error}</p>}
      {result && (
        <div className="result">
          <div className={`verdict ${result.isEligible ? 'ok' : 'bad'}`}>
            {result.isEligible ? 'Eligible' : 'Not eligible'}
            <span>{result.procedure?.description}</span>
          </div>
          <dl className="facts">
            <Fact k="Coverage active" v={yesNo(result.coverageActive)} />
            <Fact k="Service covered" v={yesNo(result.isCovered)} />
            <Fact k="Prior auth needed" v={yesNo(result.requiresPriorAuth)} />
            <Fact k="Visits left this year" v={result.visitsRemaining ?? 'No limit'} />
            <Fact k="Deductible left" v={money(result.deductibleRemaining)} />
            <Fact k="Out-of-pocket left" v={money(result.outOfPocketRemaining)} />
          </dl>
          <Reasons reasons={result.issues} />
          {result.estimate && <><h3>Estimated cost at the allowed amount</h3><Breakdown c={result.estimate} /></>}
        </div>
      )}
    </section>
  )
}

function ClaimPanel({ memberNumber, cpt, setCpt, procedures, onSubmitted }:
  { memberNumber: string; cpt: string; setCpt: (v: string) => void; procedures: Procedure[]; onSubmitted: () => void }) {
  const [npi, setNpi] = useState('1234567893')
  const [date, setDate] = useState(todayLocal())
  const [billed, setBilled] = useState('150')
  const [priorAuth, setPriorAuth] = useState('')
  const [claim, setClaim] = useState<Claim | null>(null)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError(''); setClaim(null)
    try {
      setClaim(await api.submitClaim({
        memberNumber, providerNpi: npi.trim(), cptCode: cpt, serviceDate: date,
        billedAmount: Number(billed), priorAuthNumber: priorAuth.trim() || undefined,
      }))
      onSubmitted()
    } catch (err) { setError(err instanceof Error ? err.message : 'Submit failed') }
    finally { setBusy(false) }
  }

  return (
    <section className="panel">
      <form className="grid" onSubmit={submit}>
        <label>Provider NPI<input id="npi" value={npi} onChange={e => setNpi(e.target.value)} inputMode="numeric" maxLength={10} /></label>
        <label>Service date<input id="claim-date" type="date" value={date} max={todayLocal()} onChange={e => setDate(e.target.value)} /></label>
        <ProcedureSelect value={cpt} onChange={setCpt} procedures={procedures} />
        <label>Billed amount (USD)<input id="billed" type="number" min="0.01" step="0.01" value={billed} onChange={e => setBilled(e.target.value)} /></label>
        <label>Prior auth number (optional)<input id="prior-auth" value={priorAuth} onChange={e => setPriorAuth(e.target.value)} placeholder="e.g. PA-778812" /></label>
        <div className="actions"><button className="primary" disabled={busy}>{busy ? 'Adjudicating…' : 'Submit and adjudicate'}</button></div>
      </form>
      <p className="small muted">Submit the same claim twice to see the duplicate check (CARC 18). Bill over $10,000 to see a high-dollar pend.</p>
      {error && <p className="error" role="alert">{error}</p>}
      {claim && (
        <div className="result">
          <div className={`verdict ${claim.status === 'Approved' ? 'ok' : claim.status === 'Pended' ? 'warn' : 'bad'}`}>
            {claim.status}<span>{claim.claimNumber} · billed {money(claim.billedAmount)}</span>
          </div>
          <Reasons reasons={claim.reasons} />
          {claim.status === 'Approved' && <Breakdown c={{
            allowed: claim.allowedAmount, deductible: claim.deductibleAmount, copay: claim.copayAmount,
            coinsurance: claim.coinsuranceAmount, memberPays: claim.memberResponsibility, planPays: claim.planPaid,
          }} />}
        </div>
      )}
    </section>
  )
}

function HistoryPanel({ memberNumber }: { memberNumber: string }) {
  const [claims, setClaims] = useState<Claim[] | null>(null)
  const [all, setAll] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    setClaims(null)
    api.claims(all ? undefined : memberNumber).then(setClaims).catch(e => setError(e.message))
  }, [memberNumber, all])

  return (
    <section className="panel">
      <label className="check"><input id="all-members" type="checkbox" checked={all} onChange={e => setAll(e.target.checked)} /> Show all members</label>
      {error && <p className="error">{error}</p>}
      {claims && claims.length === 0 && <p className="muted">No claims yet. Submit one from the Submit claim tab.</p>}
      {claims && claims.length > 0 && (
        <div className="scroll">
          <table>
            <thead><tr><th>Claim</th><th>Member</th><th>Date</th><th>CPT</th><th>Status</th><th>Reasons</th><th className="num">Billed</th><th className="num">Member</th><th className="num">Plan paid</th></tr></thead>
            <tbody>
              {claims.map(c => (
                <tr key={c.claimNumber}>
                  <td>{c.claimNumber}</td><td>{c.memberNumber}</td><td>{c.serviceDate}</td><td>{c.cptCode}</td>
                  <td><StatusPill status={c.status} /></td>
                  <td>{c.reasons.map(r => r.code).join(', ')}</td>
                  <td className="num">{money(c.billedAmount)}</td><td className="num">{money(c.memberResponsibility)}</td><td className="num">{money(c.planPaid)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

function Breakdown({ c }: { c: CostShare }) {
  const plan = c.allowed ? (c.planPays / c.allowed) * 100 : 0
  return (
    <div className="breakdown">
      <div className="bar" aria-hidden="true">
        <div className="plan" style={{ width: `${plan}%` }} />
        <div className="mem" style={{ width: `${100 - plan}%` }} />
      </div>
      <dl className="facts">
        <Fact k="Allowed amount" v={money(c.allowed)} />
        <Fact k="Plan pays" v={money(c.planPays)} strong />
        <Fact k="Member pays" v={money(c.memberPays)} strong />
        <Fact k="Deductible" v={money(c.deductible)} />
        <Fact k="Copay" v={money(c.copay)} />
        <Fact k="Coinsurance" v={money(c.coinsurance)} />
      </dl>
    </div>
  )
}

function Reasons({ reasons }: { reasons: Reason[] }) {
  if (!reasons.length) return null
  return (
    <ul className="reasons">
      {reasons.map(r => <li key={r.code}><code>{r.code}</code> {r.description}</li>)}
    </ul>
  )
}

function Fact({ k, v, strong }: { k: string; v: ReactNode; strong?: boolean }) {
  return <div className={strong ? 'fact strong' : 'fact'}><dt>{k}</dt><dd>{v}</dd></div>
}

function StatusPill({ status }: { status: string }) {
  return <span className={`pill ${status.toLowerCase()}`}>{status}</span>
}

const yesNo = (v: boolean | null) => (v === null ? '—' : v ? 'Yes' : 'No')
