import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { API_BASE } from '../../store/brandingStore'
import './enquiry.css'

/**
 * Public admission enquiry form (Phase 159, redesigned Phase 160) — no login. Linked from each
 * school's website as https://{subdomain}.edu-care.in/enquiry[?branch={schoolId}].
 * Look follows the "Admission enquiry redesign" canvas; the school's logo, name, address and
 * brand/accent colours come from the control DB via GET /public/enquiry/form.
 * Anti-abuse: Cloudflare Turnstile + a signed form ticket + a honeypot field; the API also
 * rate-limits and de-duplicates. The paper form's office-use block is staff-only.
 */

const getSubdomain = () => {
  if (import.meta.env.VITE_SUBDOMAIN) return import.meta.env.VITE_SUBDOMAIN
  const parts = window.location.hostname.split('.')
  return parts.length >= 3 ? parts[0] : null
}
const absUrl = p => (p && p.startsWith('/') ? `${API_BASE}${p}` : p)
const prettyYear = l => (l || '').replace(/\s*-\s*/, '–')

const BOARDS  = ['CBSE', 'ICSE', 'State Board', 'IB', 'Cambridge', 'Other']
const SOURCES = [
  'Existing parent referral', 'Pre-school referral', 'Website', 'Google or social media', 'Newspaper',
  'Hoarding or banner', 'School bus', 'Exhibition or seminar', 'Corporate tie-up', 'Staff referral', 'Other',
]
const REFERRALS = ['Existing parent referral', 'Pre-school referral', 'Staff referral']
const RELATIONS = ['Father', 'Mother', 'Guardian']
const STATES = [
  'Andhra Pradesh', 'Arunachal Pradesh', 'Assam', 'Bihar', 'Chhattisgarh', 'Goa', 'Gujarat', 'Haryana',
  'Himachal Pradesh', 'Jharkhand', 'Karnataka', 'Kerala', 'Madhya Pradesh', 'Maharashtra', 'Manipur',
  'Meghalaya', 'Mizoram', 'Nagaland', 'Odisha', 'Punjab', 'Rajasthan', 'Sikkim', 'Tamil Nadu', 'Telangana',
  'Tripura', 'Uttar Pradesh', 'Uttarakhand', 'West Bengal', 'Andaman and Nicobar Islands', 'Chandigarh',
  'Dadra and Nagar Haveli and Daman and Diu', 'Delhi', 'Jammu and Kashmir', 'Ladakh', 'Lakshadweep', 'Puducherry',
]

const MOBILE_RX = /^[6-9]\d{9}$/
const EMAIL_RX  = /^[^@\s]{1,64}@[^@\s]+\.[A-Za-z]{2,}$/
const LINK_RX   = /https?:\/\/|www\.|<|>|\[url/i

// ── Colours: derive tints and readable text from the school's brand / accent ──
function hexToRgb(hex) {
  const h = (hex || '').replace('#', '')
  const f = h.length === 3 ? h.split('').map(c => c + c).join('') : h
  if (!/^[0-9a-fA-F]{6}$/.test(f)) return null
  return [0, 2, 4].map(i => parseInt(f.slice(i, i + 2), 16))
}
const toHex = rgb => '#' + rgb.map(v => Math.round(Math.max(0, Math.min(255, v))).toString(16).padStart(2, '0')).join('')
const mix = (hex, other, t) => {
  const a = hexToRgb(hex), b = hexToRgb(other)
  return a && b ? toHex(a.map((v, i) => v + (b[i] - v) * t)) : other
}
const luminance = hex => {
  const c = hexToRgb(hex); if (!c) return 0
  const [r, g, b] = c.map(v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4) })
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}
function themeVars(brand, accent) {
  const B = hexToRgb(brand) && luminance(brand) < 0.45 ? brand : '#1F3F7A'   // a light brand can't carry white text
  const A = hexToRgb(accent) ? accent : '#F2B544'
  return {
    '--brand': B,
    '--brand-dark': mix(B, '#000000', 0.2),
    '--brand-tint': mix(B, '#FFFFFF', 0.9),
    '--brand-tint2': mix(B, '#FFFFFF', 0.95),
    '--brand-ring': mix(B, '#FFFFFF', 0.82),
    '--on-brand': '#FFFFFF',
    '--on-brand-muted': mix(B, '#FFFFFF', 0.8),
    '--on-brand-line': mix(B, '#FFFFFF', 0.35),
    '--accent': A,
    '--on-accent': luminance(A) > 0.35 ? '#3D2600' : '#FFFFFF',
  }
}

// ── Grade suggestion from date of birth (age on 1 June of the year's start) ──
function expectedAge(label) {
  const s = (label || '').toLowerCase()
  if (/play\s*-?group|pre-?\s*nursery|toddler/.test(s)) return 2
  if (/nursery/.test(s)) return 3
  if (/\blkg\b|lower\s*k\.?g|\bpp\s*-?\s*1\b|junior\s*kg/.test(s)) return 4
  if (/\bukg\b|upper\s*k\.?g|\bpp\s*-?\s*2\b|senior\s*kg/.test(s)) return 5
  const m = s.match(/\b(\d{1,2})\s*(st|nd|rd|th)?\b/)
  if (m) { const n = Number(m[1]); if (n >= 1 && n <= 12) return n + 5 }
  return null
}
function ageOn(dobIso, yearLabel) {
  const m = (yearLabel || '').match(/^(\d{4})/)
  if (!dobIso || !m) return null
  const start = Number(m[1])
  const [y, mo, d] = dobIso.split('-').map(Number)
  let age = start - y
  if (mo > 6 || (mo === 6 && d > 1)) age -= 1   // birthday after 1 June → not yet that age
  return age
}

const ICON = {
  phone:  <path d="M5 4h4l2 5-2.5 1.5a11 11 0 0 0 5 5L15 13l5 2v4a2 2 0 0 1-2 2A16 16 0 0 1 3 6a2 2 0 0 1 2-2" />,
  mail:   <><rect x="3" y="5" width="18" height="14" rx="2" /><path d="m3 7 9 6 9-6" /></>,
  clock:  <><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 3" /></>,
  shield: <path d="M12 3a12 12 0 0 0 8.5 3A12 12 0 0 1 12 21 12 12 0 0 1 3.5 6 12 12 0 0 0 12 3" />,
  user:   <><circle cx="12" cy="7" r="4" /><path d="M6 21v-2a4 4 0 0 1 4-4h4a4 4 0 0 1 4 4v2" /></>,
  users:  <><circle cx="9" cy="7" r="4" /><path d="M3 21v-2a4 4 0 0 1 4-4h4a4 4 0 0 1 4 4v2" /><path d="M16 3.13a4 4 0 0 1 0 7.75" /><path d="M21 21v-2a4 4 0 0 0-3-3.85" /></>,
  pin:    <><circle cx="12" cy="11" r="3" /><path d="M17.66 16.66 13.41 20.9a2 2 0 0 1-2.83 0l-4.24-4.24a8 8 0 1 1 11.31 0z" /></>,
  cap:    <><path d="M22 9 12 5 2 9l10 4 10-4v6" /><path d="M6 10.6V16a6 3 0 0 0 12 0v-5.4" /></>,
  speaker:<><path d="M18 8a3 3 0 0 1 0 6" /><path d="M10 8v11a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1v-5" /><path d="M12 8l4.5-3.8a.9.9 0 0 1 1.5.7v12.2a.9.9 0 0 1-1.5.7L12 14H4a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1h8" /></>,
  info:   <><circle cx="12" cy="12" r="9" /><path d="M12 8h.01M11 12h1v4h1" /></>,
  arrow:  <path d="M5 12h14M13 18l6-6-6-6" />,
  check:  <path d="m5 12 5 5L20 7" />,
  chev:   <path d="m6 9 6 6 6-6" />,
  print:  <><path d="M6 9V3h12v6" /><rect x="6" y="14" width="12" height="7" /><path d="M6 18H4a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2" /></>,
}
const Icon = ({ name, size = 18, stroke = 'currentColor', width = 1.8 }) => (
  <svg aria-hidden="true" width={size} height={size} viewBox="0 0 24 24" fill="none" stroke={stroke}
       strokeWidth={width} strokeLinecap="round" strokeLinejoin="round">{ICON[name]}</svg>
)

// Defined outside the page component: a component created inside render would remount on every
// keystroke and the input would lose focus.
const Req = () => <span className="enq-req" aria-hidden="true"> *</span>

const Select = ({ id, value, onChange, children, ...rest }) => (
  <div className="enq-selectwrap">
    <select id={id} className="enq-select" value={value} onChange={e => onChange(e.target.value)} {...rest}>{children}</select>
    <Icon name="chev" stroke="#5B6577" width={2} />
  </div>
)

const Pill = ({ name, value, current, onPick, children, type = 'radio', square }) => {
  const on = type === 'radio' ? current === value : current
  return (
    <label className={`enq-choice${square ? ' square' : ''}${on ? ' on' : ''}`}>
      <input type={type} name={name} checked={!!on} onChange={() => onPick(value)} />
      {children}
    </label>
  )
}

const Card = ({ id, icon, title, sub, children }) => (
  <section className="enq-card" id={id} aria-labelledby={`${id}-h`}>
    <div className="enq-card-head">
      <div className="enq-card-icon"><Icon name={icon} size={22} /></div>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
        <h2 id={`${id}-h`}>{title}</h2>
        {sub && <span>{sub}</span>}
      </div>
    </div>
    {children}
  </section>
)

let turnstileLoading = null
function loadTurnstile() {
  if (window.turnstile) return Promise.resolve()
  if (!turnstileLoading) {
    turnstileLoading = new Promise((resolve, reject) => {
      const s = document.createElement('script')
      s.src = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit'
      s.async = true
      s.onload = resolve
      s.onerror = () => { turnstileLoading = null; reject(new Error('captcha load failed')) }
      document.head.appendChild(s)
    })
  }
  return turnstileLoading
}

const EMPTY = {
  website: '',
  studentName: '', dob: '', gender: '', enquiryFor: 'New Admission', enquiryForOther: '',
  yearLabel: '', classId: '',
  contactRel: '', contactName: '', contactMobile: '', contactEmail: '',
  secondRel: '', secondName: '', secondMobile: '', secondEmail: '',
  address: '', area: '', pin: '', city: '', state: '',
  presentSchool: '', presentGrade: '', presentBoard: '', presentBoardOther: '',
  sources: [], referredBy: '', sourceOther: '',
  siblingsMode: 'No', siblings: [{ name: '', grade: '' }],
  consent: false,
}

const STEPS = [
  { id: 'sec-student', label: 'Student', hint: 'About your child' },
  { id: 'sec-parent',  label: 'Parent',  hint: 'How to reach you' },
  { id: 'sec-address', label: 'Address', hint: 'Where you live' },
  { id: 'sec-finish',  label: 'Finish',  hint: 'A few extras' },
]

export default function PublicEnquiryPage() {
  const subdomain   = getSubdomain()
  const branchParam = Number(new URLSearchParams(window.location.search).get('branch')) || null

  const [info,    setInfo]    = useState(null)
  const [loadErr, setLoadErr] = useState(null)
  const [loading, setLoading] = useState(true)
  const [v, setV]             = useState(EMPTY)
  const [classAuto, setClassAuto] = useState(false)   // grade was filled from the date of birth
  const [errors, setErrors]   = useState({})
  const [tried, setTried]     = useState(false)
  const [submitting, setSubmitting] = useState(false)
  const [submitErr, setSubmitErr]   = useState(null)
  const [result, setResult]   = useState(null)
  const [token,  setToken]    = useState(null)
  const [active, setActive]   = useState(STEPS[0].id)
  const [showPrivacy, setShowPrivacy] = useState(false)
  const [logoFailed,  setLogoFailed]  = useState(false)

  const captchaRef = useRef(null)
  const widgetId   = useRef(null)
  const headers = useMemo(() => ({ 'Content-Type': 'application/json', ...(subdomain ? { 'X-Subdomain': subdomain } : {}) }), [subdomain])

  // Font for this page only
  useEffect(() => {
    if (document.getElementById('enq-font')) return
    const l = document.createElement('link')
    l.id = 'enq-font'; l.rel = 'stylesheet'
    l.href = 'https://fonts.googleapis.com/css2?family=Plus+Jakarta+Sans:wght@400;500;600;700&display=swap'
    document.head.appendChild(l)
  }, [])

  const loadForm = useCallback(async (branch) => {
    setLoading(true); setLoadErr(null)
    try {
      const q = branch ? `?schoolId=${branch}` : ''
      const res  = await fetch(`${API_BASE}/public/enquiry/form${q}`, { headers })
      const body = await res.json().catch(() => null)
      if (!res.ok || !body?.success) throw new Error(body?.message || 'This form is not available right now.')
      const d = body.data
      setInfo(d)
      if (d.branding?.displayName || d.schoolName) document.title = `Admission enquiry – ${d.schoolName || d.branding.displayName}`
      const next = (d.academicYears || []).find(y => y.isNext) || (d.academicYears || [])[0]
      setV(s => ({ ...s, yearLabel: next?.label || '', city: d.city || '', state: STATES.includes(d.state) ? d.state : '' }))
    } catch (e) {
      setLoadErr(e.message)
    } finally {
      setLoading(false)
    }
  }, [headers])

  useEffect(() => { loadForm(branchParam) }, [loadForm, branchParam])

  // Turnstile widget
  useEffect(() => {
    if (!info?.turnstileSiteKey || !info?.schoolId || result) return
    let cancelled = false
    loadTurnstile().then(() => {
      if (cancelled || !captchaRef.current || widgetId.current != null) return
      widgetId.current = window.turnstile.render(captchaRef.current, {
        sitekey: info.turnstileSiteKey,
        callback: t => setToken(t),
        'expired-callback': () => setToken(null),
        'error-callback':   () => setToken(null),
      })
    }).catch(() => setSubmitErr('The security check could not load. Please check your connection and reload the page.'))
    return () => {
      cancelled = true
      if (widgetId.current != null && window.turnstile) { window.turnstile.remove(widgetId.current); widgetId.current = null }
    }
  }, [info, result])

  // Progress: highlight the section in view
  useEffect(() => {
    if (!info?.schoolId || result) return
    const els = STEPS.map(s => document.getElementById(s.id)).filter(Boolean)
    const io = new IntersectionObserver(entries => {
      const vis = entries.filter(e => e.isIntersecting).sort((a, b) => a.boundingClientRect.top - b.boundingClientRect.top)
      if (vis[0]) setActive(vis[0].target.id)
    }, { rootMargin: '-120px 0px -55% 0px' })
    els.forEach(el => io.observe(el))
    return () => io.disconnect()
  }, [info, result])

  // Grade suggestion from the date of birth
  const classes = useMemo(() => info?.classes || [], [info])
  const suggestedId = useMemo(() => {
    const age = ageOn(v.dob, v.yearLabel)
    if (age == null) return null
    const c = classes.find(k => expectedAge(k.label) === age)
    return c ? c.id : null
  }, [v.dob, v.yearLabel, classes])

  useEffect(() => {
    if (!suggestedId) return
    if (!v.classId || classAuto) { setV(s => ({ ...s, classId: String(suggestedId) })); setClassAuto(true) }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [suggestedId])

  const set = (k, val) => setV(s => ({ ...s, [k]: val }))
  const toggleSource = src => setV(s => ({ ...s, sources: s.sources.includes(src) ? s.sources.filter(x => x !== src) : [...s.sources, src] }))
  const setSibling = (i, k, val) => setV(s => ({ ...s, siblings: s.siblings.map((x, j) => (j === i ? { ...x, [k]: val } : x)) }))

  const onContactRel = rel => setV(s => {
    let second = s.secondRel
    if (!second || second === rel) second = rel === 'Father' ? 'Mother' : 'Father'
    return { ...s, contactRel: rel, secondRel: second }
  })
  const onSiblingsMode = mode => setV(s => ({
    ...s, siblingsMode: mode,
    siblings: mode === 'More' ? (s.siblings.length >= 2 ? s.siblings : [...s.siblings, { name: '', grade: '' }]) : s.siblings.slice(0, 1),
  }))

  // ── Validation (mirrors the API) ──
  const validate = useCallback((s) => {
    const e = {}
    const tooLong = (val, max) => (val || '').trim().length > max
    const links = val => LINK_RX.test(val || '')
    if (!s.studentName.trim()) e.studentName = 'Enter the student’s full name'
    else if (tooLong(s.studentName, 100)) e.studentName = 'Too long'
    if (!s.dob) e.dob = 'Enter the date of birth'
    else if (s.dob > new Date().toISOString().slice(0, 10) || s.dob < '1990-01-01') e.dob = 'Enter a valid date of birth'
    if (s.enquiryFor === 'Other' && !s.enquiryForOther.trim()) e.enquiryForOther = 'Tell us what the enquiry is about'
    if (!s.yearLabel) e.yearLabel = 'Choose the academic year'
    if (!s.classId) e.classId = 'Choose the grade'
    if (!s.contactRel) e.contactRel = 'Choose who we should call'
    if (!s.contactName.trim()) e.contactName = 'Enter the full name'
    if (!MOBILE_RX.test(s.contactMobile)) e.contactMobile = 'Enter a valid 10-digit mobile number'
    if (s.contactEmail && !EMAIL_RX.test(s.contactEmail.trim())) e.contactEmail = 'Enter a valid email'
    const hasSecond = s.secondName.trim() || s.secondMobile || s.secondEmail.trim()
    if (hasSecond) {
      if (!s.secondName.trim()) e.secondName = 'Enter the name, or clear these details'
      if (s.secondMobile && !MOBILE_RX.test(s.secondMobile)) e.secondMobile = 'Enter a valid 10-digit mobile number'
      if (s.secondEmail && !EMAIL_RX.test(s.secondEmail.trim())) e.secondEmail = 'Enter a valid email'
    }
    if (s.pin && !/^\d{6}$/.test(s.pin)) e.pin = 'Enter a 6-digit PIN code'
    if (s.siblingsMode !== 'No') s.siblings.forEach((x, i) => { if (!x.name.trim()) e[`sib${i}`] = 'Enter the name' })
    if (!s.consent) e.consent = 'Please agree so the school can contact you'
    const texts = [s.studentName, s.enquiryForOther, s.contactName, s.secondName, s.address, s.area, s.city,
      s.presentSchool, s.presentBoardOther, s.referredBy, s.sourceOther, ...s.siblings.map(x => x.name)]
    if (texts.some(links)) e.form = 'Please don’t include links or HTML in the form.'
    return e
  }, [])

  useEffect(() => { if (tried) setErrors(validate(v)) }, [v, tried, validate])

  const stepDone = {
    'sec-student': !!(v.studentName.trim() && v.dob && v.yearLabel && v.classId),
    'sec-parent':  !!(v.contactRel && v.contactName.trim() && MOBILE_RX.test(v.contactMobile)),
    'sec-address': !!(v.address.trim() || v.area.trim() || v.pin),
    'sec-finish':  !!v.consent,
  }
  const goto = id => document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' })

  const resetCaptcha = () => {
    setToken(null)
    if (widgetId.current != null && window.turnstile) window.turnstile.reset(widgetId.current)
  }

  const onSubmit = async (ev) => {
    ev.preventDefault()
    setTried(true); setSubmitErr(null)
    const e = validate(v)
    setErrors(e)
    const first = Object.keys(e)[0]
    if (first) {
      const el = document.getElementById(`f-${first}`)
      if (el) { el.scrollIntoView({ behavior: 'smooth', block: 'center' }); el.focus?.({ preventScroll: true }) }
      if (e.form) setSubmitErr(e.form)
      return
    }
    if (!token) { setSubmitErr('Please complete the security check above the button.'); return }

    setSubmitting(true)
    const hasSecond = v.secondName.trim() || v.secondMobile || v.secondEmail.trim()
    const payload = {
      ticket: info.ticket, turnstileToken: token, website: v.website,
      schoolId: info.schoolId, academicYearLabel: v.yearLabel, classId: Number(v.classId),
      enquiryFor: v.enquiryFor, enquiryForOther: v.enquiryFor === 'Other' ? v.enquiryForOther : null,
      studentName: v.studentName, gender: v.gender === 'Male' || v.gender === 'Female' ? v.gender : null, dateOfBirth: v.dob,
      primaryContact: v.contactRel, contactName: v.contactName, contactMobile: v.contactMobile, contactEmail: v.contactEmail,
      secondRelation: hasSecond ? v.secondRel : null,
      secondName: hasSecond ? v.secondName : null, secondMobile: hasSecond ? v.secondMobile : null, secondEmail: hasSecond ? v.secondEmail : null,
      address: v.address, area: v.area, pinCode: v.pin, city: v.city, state: v.state,
      presentSchool: v.presentSchool, presentGrade: v.presentGrade, presentBoard: v.presentBoard || null,
      presentBoardOther: v.presentBoard === 'Other' ? v.presentBoardOther : null,
      sources: v.sources, employeeReference: v.sources.some(s => REFERRALS.includes(s)) ? v.referredBy : null,
      sourceOther: v.sources.includes('Other') ? v.sourceOther : null,
      siblings: v.siblingsMode === 'No' ? [] : v.siblings.map(x => ({ fullName: x.name, grade: x.grade })),
      consent: v.consent,
    }
    try {
      const res  = await fetch(`${API_BASE}/public/enquiry`, { method: 'POST', headers, body: JSON.stringify(payload) })
      const body = await res.json().catch(() => null)
      if (!res.ok || !body?.success) throw new Error(body?.message || 'Could not send the enquiry. Please try again.')
      setResult(body.data)
      window.scrollTo(0, 0)
    } catch (err) {
      setSubmitErr(err.message)
      resetCaptcha()     // Turnstile tokens are single-use
    } finally {
      setSubmitting(false)
    }
  }

  // ── Building blocks ──
  const b       = info?.branding || {}
  const style   = themeVars(b.primaryColor, b.secondaryColor)
  const name    = info?.schoolName || b.displayName || 'School'
  const initials = name.split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0]).join('').toUpperCase()
  const nextYear = (info?.academicYears || []).find(y => y.isNext)
  const err = k => (errors[k] ? <span className="enq-err" id={`e-${k}`}>{errors[k]}</span> : null)
  const aria = k => (errors[k] ? { 'aria-invalid': true, 'aria-describedby': `e-${k}` } : {})

  const hero = (compact) => (
    <header className="enq-hero" style={compact ? { paddingBottom: 96 } : undefined}>
      <div className="enq-hero-in">
        <div className="enq-brandrow">
          <div className="enq-logo">
            {b.logoPath && !logoFailed
              ? <img src={absUrl(b.logoPath)} alt="" onError={() => setLogoFailed(true)} />
              : initials}
          </div>
          <div className="enq-school">
            <div className="enq-school-name">{name}</div>
            {info?.address && <div className="enq-school-addr">{info.address}</div>}
          </div>
          <div className="enq-pills">
            {info?.phone && <a className="enq-pill" href={`tel:${info.phone.replace(/[^\d+]/g, '')}`}><Icon name="phone" size={16} />{info.phone}</a>}
            {info?.email && <a className="enq-pill" href={`mailto:${info.email}`}><Icon name="mail" size={16} />{info.email}</a>}
          </div>
        </div>
        {!compact && (
          <>
            <div className="enq-intro">
              {nextYear && <div className="enq-badge">Admissions open for {prettyYear(nextYear.label)}</div>}
              <h1>Begin your child’s journey with us</h1>
              <p>Tell us a little about your child and the school office will contact you to arrange a visit.</p>
            </div>
            <div className="enq-trust">
              <span><Icon name="clock" />Takes about 2 minutes</span>
              <span><Icon name="shield" />Your details stay private</span>
            </div>
          </>
        )}
      </div>
    </header>
  )

  const shell = (children, compact) => (
    <div className="enq" style={style}>
      {hero(compact)}
      <main className="enq-main">
        {children}
        <footer className="enq-footer">Powered by Ascent Info Solutions</footer>
      </main>
    </div>
  )

  if (loading) return shell(<section className="enq-card enq-done"><p>Loading…</p></section>, true)
  if (loadErr) return shell(<section className="enq-card enq-done"><h2>Admission enquiry</h2><p>{loadErr}</p></section>, true)

  if (!info.schoolId) {
    return shell(
      <section className="enq-card">
        <div className="enq-card-head"><div className="enq-card-icon"><Icon name="cap" size={22} /></div>
          <div><h2>Choose the school</h2><span>Select the branch you are enquiring about</span></div></div>
        {info.branches.map(br => (
          <button key={br.schoolId} type="button" className="enq-branch"
                  onClick={() => { window.history.replaceState(null, '', `?branch=${br.schoolId}`); loadForm(br.schoolId) }}>
            {br.schoolName}
          </button>
        ))}
      </section>, true)
  }

  // ── Submitted ──
  if (result) {
    const cls = classes.find(c => String(c.id) === String(v.classId))?.label
    return shell(
      <section className="enq-card enq-done">
        <div className="enq-done-icon"><Icon name="check" size={32} width={2.2} /></div>
        {result.enquiryNo ? <>
          <h2>{result.duplicate ? 'We already have your enquiry' : 'Thank you! Your enquiry has been received'}</h2>
          <div>
            <div className="enq-help">Your enquiry number</div>
            <div className="enq-enqno">{result.enquiryNo}</div>
          </div>
          <p className="enq-help" style={{ margin: 0 }}>
            The school office will contact you on <b>+91 {v.contactMobile}</b>. Please keep this number for reference.
          </p>
          <dl className="enq-summary">
            {[['Student', v.studentName], ['Grade', cls], ['Academic year', prettyYear(v.yearLabel)],
              ['Contact', `${v.contactName} (${v.contactRel})`], ['Mobile', `+91 ${v.contactMobile}`],
              ['Submitted', new Date(result.submittedAt).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' })]]
              .filter(([, x]) => x).map(([k, x]) => <div key={k}><dt>{k}</dt><dd>{x}</dd></div>)}
          </dl>
          <button type="button" className="enq-secondary no-print" onClick={() => window.print()}><Icon name="print" />Print</button>
        </> : <h2>Thank you! Your enquiry has been received</h2>}
      </section>, true)
  }

  const secondRels = RELATIONS.filter(r => r !== v.contactRel)
  const showReferral = v.sources.some(s => REFERRALS.includes(s))
  const gradeLabel = id => classes.find(c => String(c.id) === String(id))?.label

  return (
    <div className="enq" style={style}>
      {hero(false)}
      <main className="enq-main">
        <nav aria-label="Form progress" className="enq-steps no-print">
          {STEPS.map((s, i) => (
            <button key={s.id} type="button" onClick={() => goto(s.id)}
                    className={`enq-step${active === s.id ? ' active' : ''}${stepDone[s.id] && active !== s.id ? ' done' : ''}`}
                    aria-current={active === s.id ? 'step' : undefined}>
              <span className="enq-dot">{stepDone[s.id] && active !== s.id ? <Icon name="check" size={16} width={2.4} /> : i + 1}</span>
              <span className="enq-step-text"><span className="enq-step-label">{s.label}</span><span className="enq-step-hint">{s.hint}</span></span>
            </button>
          ))}
        </nav>

        <p className="enq-note">Fields marked <span className="enq-req">*</span> are required.</p>

        <form onSubmit={onSubmit} noValidate style={{ display: 'flex', flexDirection: 'column', gap: 24 }}>
          <div className="enq-honey" aria-hidden="true">
            <label htmlFor="f-website">Website</label>
            <input id="f-website" tabIndex={-1} autoComplete="off" value={v.website} onChange={e => set('website', e.target.value)} />
          </div>

          {/* ── Student ── */}
          <Card id="sec-student" icon="user" title="Student details" sub="As written on the birth certificate">
            <div className="enq-field">
              <label htmlFor="f-studentName">Student’s full name<Req /></label>
              <input id="f-studentName" className="enq-input" maxLength={100} autoComplete="off" placeholder="Aarav Kumar Reddy"
                     value={v.studentName} onChange={e => set('studentName', e.target.value)} {...aria('studentName')} />
              {err('studentName')}
            </div>
            <div className="enq-grid">
              <div className="enq-field">
                <label htmlFor="f-dob">Date of birth<Req /></label>
                <input id="f-dob" type="date" className="enq-input" min="1990-01-01" max={new Date().toISOString().slice(0, 10)}
                       value={v.dob} onChange={e => set('dob', e.target.value)} {...aria('dob')} />
                {err('dob') || <span className="enq-help">Used to suggest the right grade</span>}
              </div>
              <fieldset className="enq-fieldset">
                <legend className="enq-legend">Gender</legend>
                <div className="enq-pillrow">
                  <Pill name="gender" value="Male"   current={v.gender} onPick={x => set('gender', x)}>Boy</Pill>
                  <Pill name="gender" value="Female" current={v.gender} onPick={x => set('gender', x)}>Girl</Pill>
                  <Pill name="gender" value="NA"     current={v.gender} onPick={x => set('gender', x)}>Prefer not to say</Pill>
                </div>
              </fieldset>
            </div>
            <fieldset className="enq-fieldset">
              <legend className="enq-legend">What are you enquiring about?</legend>
              <div className="enq-optcards">
                <label className={`enq-optcard${v.enquiryFor === 'New Admission' ? ' on' : ''}`}>
                  <input type="radio" name="purpose" checked={v.enquiryFor === 'New Admission'} onChange={() => set('enquiryFor', 'New Admission')} />
                  <span><b>New admission</b><small>Join the school{nextYear ? ` for ${prettyYear(nextYear.label)}` : ''}</small></span>
                </label>
                <label className={`enq-optcard${v.enquiryFor === 'Other' ? ' on' : ''}`}>
                  <input type="radio" name="purpose" checked={v.enquiryFor === 'Other'} onChange={() => set('enquiryFor', 'Other')} />
                  <span><b>Something else</b><small>Transport, fees, a mid-year transfer</small></span>
                </label>
              </div>
            </fieldset>
            {v.enquiryFor === 'Other' && (
              <div className="enq-field">
                <label htmlFor="f-enquiryForOther">Tell us briefly<Req /></label>
                <input id="f-enquiryForOther" className="enq-input" maxLength={200} value={v.enquiryForOther}
                       onChange={e => set('enquiryForOther', e.target.value)} {...aria('enquiryForOther')} />
                {err('enquiryForOther')}
              </div>
            )}
            <div className="enq-grid">
              <div className="enq-field">
                <label htmlFor="f-yearLabel">Academic year<Req /></label>
                <Select id="f-yearLabel" value={v.yearLabel} onChange={x => set('yearLabel', x)} {...aria('yearLabel')}>
                  <option value="">Select year</option>
                  {(info.academicYears || []).map(y => <option key={y.label} value={y.label}>{prettyYear(y.label)}{y.isNext ? '' : ' (current year)'}</option>)}
                </Select>
                {err('yearLabel')}
              </div>
              <div className="enq-field">
                <label htmlFor="f-classId">Grade applying for<Req /></label>
                <Select id="f-classId" value={v.classId} onChange={x => { set('classId', x); setClassAuto(false) }} {...aria('classId')}>
                  <option value="">Select grade</option>
                  {classes.map(c => <option key={c.id} value={c.id}>{c.label}</option>)}
                </Select>
                {err('classId')
                  || (suggestedId && String(v.classId) === String(suggestedId) && classAuto && (
                    <span className="enq-hint"><Icon name="info" size={16} />Suggested from date of birth</span>))
                  || (suggestedId && v.classId && String(v.classId) !== String(suggestedId) && (
                    <span className="enq-hint"><Icon name="info" size={16} />
                      By date of birth, {gradeLabel(suggestedId)} is the usual grade for {prettyYear(v.yearLabel)}.</span>))}
              </div>
            </div>
          </Card>

          {/* ── Parent ── */}
          <Card id="sec-parent" icon="users" title="Parent or guardian" sub="Who should we call about this enquiry?">
            <fieldset className="enq-fieldset" id="f-contactRel" tabIndex={-1}>
              <legend className="enq-legend">Primary contact is the child’s<Req /></legend>
              <div className="enq-pillrow">
                {RELATIONS.map(r => <Pill key={r} name="rel" value={r} current={v.contactRel} onPick={onContactRel}>{r}</Pill>)}
              </div>
              {err('contactRel')}
            </fieldset>
            <div className="enq-field">
              <label htmlFor="f-contactName">Full name<Req /></label>
              <input id="f-contactName" className="enq-input" maxLength={100} autoComplete="name" placeholder="Lakshmi Reddy"
                     value={v.contactName} onChange={e => set('contactName', e.target.value)} {...aria('contactName')} />
              {err('contactName')}
            </div>
            <div className="enq-grid">
              <div className="enq-field">
                <label htmlFor="f-contactMobile">Mobile number<Req /></label>
                <div className={`enq-phone${errors.contactMobile ? ' invalid' : ''}`}>
                  <span>+91</span>
                  <input id="f-contactMobile" type="tel" inputMode="numeric" autoComplete="tel-national" maxLength={10} placeholder="98765 43210"
                         value={v.contactMobile} onChange={e => set('contactMobile', e.target.value.replace(/\D/g, '').slice(0, 10))} {...aria('contactMobile')} />
                </div>
                {err('contactMobile') || <span className="enq-help">The school office will call you on this number</span>}
              </div>
              <div className="enq-field">
                <label htmlFor="f-contactEmail">Email</label>
                <input id="f-contactEmail" type="email" className="enq-input" maxLength={100} autoComplete="email" placeholder="name@example.com"
                       value={v.contactEmail} onChange={e => set('contactEmail', e.target.value)} {...aria('contactEmail')} />
                {err('contactEmail')}
              </div>
            </div>
            <div className="enq-sub">
              <div className="enq-sub-title">Second parent or guardian <span className="soft">(optional)</span></div>
              {v.contactRel && (
                <fieldset className="enq-fieldset">
                  <legend className="enq-legend">Relation to the child</legend>
                  <div className="enq-pillrow">
                    {secondRels.map(r => <Pill key={r} name="rel2" value={r} current={v.secondRel} onPick={x => set('secondRel', x)}>{r}</Pill>)}
                  </div>
                </fieldset>
              )}
              <div className="enq-grid tight">
                <div className="enq-field">
                  <label htmlFor="f-secondName">Full name</label>
                  <input id="f-secondName" className="enq-input" maxLength={100} placeholder="Ravi Kumar Reddy"
                         value={v.secondName} onChange={e => set('secondName', e.target.value)} {...aria('secondName')} />
                  {err('secondName')}
                </div>
                <div className="enq-field">
                  <label htmlFor="f-secondMobile">Mobile</label>
                  <input id="f-secondMobile" type="tel" inputMode="numeric" maxLength={10} className="enq-input" placeholder="98765 43210"
                         value={v.secondMobile} onChange={e => set('secondMobile', e.target.value.replace(/\D/g, '').slice(0, 10))} {...aria('secondMobile')} />
                  {err('secondMobile')}
                </div>
                <div className="enq-field">
                  <label htmlFor="f-secondEmail">Email</label>
                  <input id="f-secondEmail" type="email" className="enq-input" maxLength={100} placeholder="name@example.com"
                         value={v.secondEmail} onChange={e => set('secondEmail', e.target.value)} {...aria('secondEmail')} />
                  {err('secondEmail')}
                </div>
              </div>
            </div>
          </Card>

          {/* ── Address ── */}
          <Card id="sec-address" icon="pin" title="Home address" sub="Helps us check school bus routes near you">
            <div className="enq-field">
              <label htmlFor="f-address">House, street and landmark</label>
              <textarea id="f-address" rows={2} className="enq-textarea" maxLength={300} autoComplete="street-address"
                        placeholder="Flat 302, Green Meadows, near the main road" value={v.address} onChange={e => set('address', e.target.value)} />
            </div>
            <div className="enq-grid tight">
              <div className="enq-field">
                <label htmlFor="f-area">Area</label>
                <input id="f-area" className="enq-input" maxLength={100} value={v.area} onChange={e => set('area', e.target.value)} />
              </div>
              <div className="enq-field">
                <label htmlFor="f-pin">PIN code</label>
                <input id="f-pin" className="enq-input" inputMode="numeric" autoComplete="postal-code" maxLength={6} placeholder="500084"
                       value={v.pin} onChange={e => set('pin', e.target.value.replace(/\D/g, '').slice(0, 6))} {...aria('pin')} />
                {err('pin')}
              </div>
              <div className="enq-field">
                <label htmlFor="f-city">City</label>
                <input id="f-city" className="enq-input" maxLength={60} autoComplete="address-level2" value={v.city} onChange={e => set('city', e.target.value)} />
              </div>
              <div className="enq-field">
                <label htmlFor="f-state">State</label>
                <Select id="f-state" value={v.state} onChange={x => set('state', x)}>
                  <option value="">Select state</option>
                  {STATES.map(s => <option key={s} value={s}>{s}</option>)}
                </Select>
              </div>
            </div>
          </Card>

          {/* ── Current school ── */}
          <Card id="sec-finish" icon="cap" title="Current school" sub="Skip this if your child isn’t in school yet">
            <div className="enq-grid">
              <div className="enq-field">
                <label htmlFor="f-presentSchool">School name</label>
                <input id="f-presentSchool" className="enq-input" maxLength={150} placeholder="Little Stars School"
                       value={v.presentSchool} onChange={e => set('presentSchool', e.target.value)} />
              </div>
              <div className="enq-field">
                <label htmlFor="f-presentGrade">Current grade</label>
                <Select id="f-presentGrade" value={v.presentGrade} onChange={x => set('presentGrade', x)}>
                  <option value="">Select grade</option>
                  <option value="Playgroup">Playgroup</option>
                  {classes.map(c => <option key={c.id} value={c.label}>{c.label}</option>)}
                </Select>
              </div>
            </div>
            <fieldset className="enq-fieldset">
              <legend className="enq-legend">Board</legend>
              <div className="enq-pillrow">
                {BOARDS.map(x => <Pill key={x} name="board" value={x} current={v.presentBoard} onPick={y => set('presentBoard', y)}>{x}</Pill>)}
              </div>
            </fieldset>
            {v.presentBoard === 'Other' && (
              <div className="enq-field">
                <label htmlFor="f-presentBoardOther">Which board?</label>
                <input id="f-presentBoardOther" className="enq-input" maxLength={50} value={v.presentBoardOther} onChange={e => set('presentBoardOther', e.target.value)} />
              </div>
            )}
          </Card>

          {/* ── A little more ── */}
          <Card id="sec-more" icon="speaker" title="A little more" sub="Optional, but it helps us help you">
            <fieldset className="enq-fieldset">
              <legend className="enq-legend">How did you hear about us? <span className="soft">Pick any</span></legend>
              <div className="enq-pillrow">
                {SOURCES.map(s => (
                  <Pill key={s} type="checkbox" square name="src" value={s} current={v.sources.includes(s)} onPick={toggleSource}>{s}</Pill>
                ))}
              </div>
            </fieldset>
            {showReferral && (
              <div className="enq-panel">
                <label htmlFor="f-referredBy" style={{ fontSize: 14, fontWeight: 600 }}>Who referred you?</label>
                <input id="f-referredBy" className="enq-input" maxLength={100} placeholder="Name of the parent, school or staff member"
                       value={v.referredBy} onChange={e => set('referredBy', e.target.value)} />
                <span className="enq-help">Shown because you picked a referral</span>
              </div>
            )}
            {v.sources.includes('Other') && (
              <div className="enq-field">
                <label htmlFor="f-sourceOther">Where did you hear about us?</label>
                <input id="f-sourceOther" className="enq-input" maxLength={200} value={v.sourceOther} onChange={e => set('sourceOther', e.target.value)} />
              </div>
            )}
            <fieldset className="enq-fieldset">
              <legend className="enq-legend">Does a brother or sister already study here?</legend>
              <div className="enq-pillrow">
                <Pill name="sib" value="No"   current={v.siblingsMode} onPick={onSiblingsMode}>No</Pill>
                <Pill name="sib" value="One"  current={v.siblingsMode} onPick={onSiblingsMode}>Yes, one</Pill>
                <Pill name="sib" value="More" current={v.siblingsMode} onPick={onSiblingsMode}>Yes, more than one</Pill>
              </div>
            </fieldset>
            {v.siblingsMode !== 'No' && v.siblings.map((x, i) => (
              <div className="enq-sibling" key={i}>
                <div className="enq-field">
                  <label htmlFor={`f-sib${i}`}>{v.siblingsMode === 'More' ? `Sibling ${i + 1} – name` : 'Sibling’s name'}<Req /></label>
                  <input id={`f-sib${i}`} className="enq-input" maxLength={100} value={x.name}
                         onChange={e => setSibling(i, 'name', e.target.value)} {...aria(`sib${i}`)} />
                  {err(`sib${i}`)}
                </div>
                <div className="enq-field">
                  <label htmlFor={`f-sibg${i}`}>Grade</label>
                  <Select id={`f-sibg${i}`} value={x.grade} onChange={g => setSibling(i, 'grade', g)}>
                    <option value="">Select grade</option>
                    {classes.map(c => <option key={c.id} value={c.label}>{c.label}</option>)}
                  </Select>
                </div>
              </div>
            ))}
            {v.siblingsMode === 'More' && (
              <div style={{ display: 'flex', gap: 16 }}>
                {v.siblings.length < 3 && (
                  <button type="button" className="enq-linkbtn" onClick={() => set('siblings', [...v.siblings, { name: '', grade: '' }])}>Add another sibling</button>
                )}
                {v.siblings.length > 2 && (
                  <button type="button" className="enq-linkbtn" onClick={() => set('siblings', v.siblings.slice(0, -1))}>Remove the last one</button>
                )}
              </div>
            )}
          </Card>

          {/* ── Consent + send ── */}
          <section className="enq-card" style={{ gap: 20 }}>
            <label className="enq-consent">
              <input id="f-consent" type="checkbox" checked={v.consent} onChange={e => set('consent', e.target.checked)} {...aria('consent')} />
              <span>
                I agree that {name} may contact me about this enquiry by phone or email.<Req />{' '}
                <a href="#privacy" onClick={e => { e.preventDefault(); setShowPrivacy(true) }}>How we use your data</a>
              </span>
            </label>
            {err('consent')}
            <div ref={captchaRef} />
            {submitErr && <div className="enq-alert" role="alert">{submitErr}</div>}
            <button type="submit" className="enq-submit" disabled={submitting}>
              {submitting ? 'Sending…' : 'Send enquiry'}{!submitting && <Icon name="arrow" size={20} width={2} />}
            </button>
            <div className="enq-private"><Icon name="shield" size={16} />We never share your details with anyone outside the school.</div>
          </section>
        </form>

        <footer className="enq-footer">Powered by Ascent Info Solutions</footer>
      </main>

      {showPrivacy && (
        <div className="enq-overlay" role="presentation" onClick={() => setShowPrivacy(false)}>
          <div className="enq-dialog" role="dialog" aria-modal="true" aria-labelledby="privacy-h" onClick={e => e.stopPropagation()}>
            <h3 id="privacy-h">How we use your data</h3>
            <ul>
              <li>Your details go only to {name}, to respond to this admission enquiry.</li>
              <li>The school office uses your phone number or email to contact you about it.</li>
              <li>Your details are not sold or shared with anyone outside the school, and are not used for advertising.</li>
              <li>To correct or remove your enquiry, contact the school office{info.phone ? ` on ${info.phone}` : ''}{info.email ? ` or ${info.email}` : ''}.</li>
            </ul>
            <button type="button" className="enq-secondary" style={{ alignSelf: 'flex-end' }} onClick={() => setShowPrivacy(false)}>Close</button>
          </div>
        </div>
      )}
    </div>
  )
}
