import dayjs from 'dayjs'

/**
 * Prints one admission enquiry as the paper "Admission Enquiry Form" (A4), filled in — sections
 * A–E plus the "Enquiry Progress (For office use only)" block (Phase 161).
 *
 * Opens a separate window with self-contained HTML (no app styles), so call it straight from a
 * click handler: a window opened after an `await` gets popup-blocked. Returns false when the
 * popup was blocked.
 *
 * @param {object} e       EnquiryDto from GET /school/enquiries/{id}
 * @param {object} office  office-use values to print (the drawer form's current values)
 * @param {object} school  { name, address, phone, email, logo, color }
 */
export function printEnquiry(e, office, school) {
  const w = window.open('', '_blank')
  if (!w) return false
  w.document.open()
  w.document.write(buildHtml(e, office || {}, school || {}))
  w.document.close()
  return true
}

const BOARDS  = ['CBSE', 'ICSE', 'State Board', 'IB', 'Cambridge', 'Other']
const SOURCES = [
  'Existing parent referral', 'Pre-school referral', 'Website', 'Google or social media', 'Newspaper',
  'Hoarding or banner', 'School bus', 'Exhibition or seminar', 'Corporate tie-up', 'Staff referral', 'Other',
]

const esc = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]))
const d = v => (v ? dayjs(v).format('DD-MM-YYYY') : '')
const box = on => `<span class="cb">${on ? '&#10003;' : ''}</span>`
const line = (label, value, grow = 1) =>
  `<div class="ln" style="flex:${grow}"><span class="lb">${esc(label)}</span><span class="val">${esc(value) || '&nbsp;'}</span></div>`

function buildHtml(e, o, s) {
  const color = /^#[0-9a-f]{6}$/i.test(s.color || '') ? s.color : '#1565c0'
  const sources = (e.sources || '').split(',').map(x => x.trim()).filter(Boolean)
  const knownSources = [...SOURCES, ...sources.filter(x => !SOURCES.includes(x))]   // legacy names still print
  const board = e.presentBoard === 'CIE' ? 'Cambridge' : e.presentBoard
  const siblings = e.siblings || []
  const status = o.status ?? e.status
  const registered = o.registered ?? e.registered

  const contactRow = (rel, name, mobile, email) => `
    <tr${e.primaryContact === rel ? ' class="main"' : ''}>
      <td class="rel">${rel}${e.primaryContact === rel ? '<br><small>(main contact)</small>' : ''}</td>
      <td>${esc(name)}</td><td>${esc(mobile)}</td><td>${esc(email)}</td>
    </tr>`

  const sibRows = siblings.length
    ? siblings.map((x, i) => `<tr><td>${i + 1}</td><td>${esc(x.fullName)}</td><td>${esc(x.gender || '')}</td>
        <td>${d(x.dateOfBirth)}</td><td>${esc(x.currentSchool || 'This school')}</td><td>${esc(x.grade)}</td></tr>`).join('')
    : `<tr><td colspan="6" class="nil">Nil</td></tr>`

  return `<!doctype html>
<html lang="en"><head><meta charset="utf-8">
<title>Enquiry ${esc(e.enquiryNo)} – ${esc(e.studentName)}</title>
<style>
  @page { size: A4; margin: 12mm; }
  * { box-sizing: border-box; }
  body { margin: 0; font-family: 'Segoe UI', Arial, sans-serif; font-size: 11.5px; color: #1b2433; }
  .page { max-width: 186mm; margin: 0 auto; }
  .bar { height: 8px; background: ${color}; }
  header { display: flex; align-items: center; gap: 14px; padding: 12px 0 8px; }
  header img { max-height: 64px; max-width: 120px; object-fit: contain; }
  .school { flex: 1; text-align: center; }
  .school h1 { margin: 0; font-size: 20px; color: ${color}; letter-spacing: .3px; }
  .school div { font-size: 11px; color: #4a5568; }
  .title { background: ${color}; color: #fff; text-align: center; font-weight: 700; font-size: 14px;
           padding: 6px; letter-spacing: .5px; margin: 6px 0 10px; }
  .meta { display: flex; gap: 24px; margin-bottom: 10px; }
  section { border: 1px solid #9aa4b2; margin-bottom: 10px; break-inside: avoid; }
  h2 { margin: 0; background: ${color}; color: #fff; font-size: 12.5px; padding: 5px 10px; }
  h2.dark { background: #333; font-style: italic; }
  .body { padding: 8px 10px; display: flex; flex-direction: column; gap: 7px; }
  .row { display: flex; gap: 16px; align-items: flex-end; flex-wrap: wrap; }
  .ln { display: flex; gap: 6px; align-items: flex-end; min-width: 0; }
  .lb { white-space: nowrap; color: #334; }
  .val { flex: 1; border-bottom: 1px solid #6b7280; min-height: 16px; padding: 0 4px; font-weight: 600; min-width: 40px; }
  .opts { display: flex; gap: 14px; flex-wrap: wrap; align-items: center; }
  .cb { display: inline-flex; width: 13px; height: 13px; border: 1px solid #333; align-items: center;
        justify-content: center; font-size: 11px; font-weight: 700; margin-right: 4px; vertical-align: -2px; }
  table { width: 100%; border-collapse: collapse; }
  th, td { border: 1px solid #9aa4b2; padding: 4px 6px; text-align: left; vertical-align: top; }
  th { background: #e5e8ee; font-weight: 600; }
  td.rel { width: 90px; font-weight: 600; }
  tr.main td { background: #f3f6fb; }
  td.nil { text-align: center; color: #666; }
  .grid3 { display: grid; grid-template-columns: repeat(3, 1fr); gap: 5px 12px; }
  .office { display: grid; grid-template-columns: 1fr 1fr; }
  .office > div { padding: 8px 10px; border-right: 1px solid #9aa4b2; border-bottom: 1px solid #9aa4b2;
                  display: flex; flex-direction: column; gap: 8px; }
  .office > div:nth-child(2n) { border-right: 0; }
  .remarks { min-height: 64px; white-space: pre-wrap; font-weight: 600; }
  .sign { margin-top: 18px; text-align: right; font-size: 10.5px; color: #555; }
  .sign span { display: inline-block; border-top: 1px solid #333; padding-top: 2px; min-width: 140px; text-align: center; }
  .foot { font-size: 10px; color: #777; text-align: center; margin-top: 6px; }
  @media screen { body { background: #eef0f4; padding: 16px; } .page { background: #fff; padding: 12mm; box-shadow: 0 2px 10px rgba(0,0,0,.12); } }
</style></head>
<body onload="setTimeout(function(){window.print()},300)">
<div class="page">
  <div class="bar"></div>
  <header>
    ${s.logo ? `<img src="${esc(s.logo)}" alt="" onerror="this.style.display='none'">` : ''}
    <div class="school">
      <h1>${esc(s.name)}</h1>
      ${s.address ? `<div>${esc(s.address)}</div>` : ''}
      ${s.phone || s.email ? `<div>${esc([s.phone, s.email].filter(Boolean).join('  ·  '))}</div>` : ''}
    </div>
    ${s.logo ? '<div style="width:64px"></div>' : ''}
  </header>
  <div class="title">ADMISSION ENQUIRY FORM</div>
  <div class="meta">${line('Enquiry No.:', e.enquiryNo, 2)}${line('Date:', d(e.createdAt), 1)}</div>

  <section>
    <h2>A) Student Details</h2>
    <div class="body">
      <div class="row">${line("Student's Full Name:", e.studentName)}</div>
      <div class="row">
        <div class="opts"><span class="lb">Gender</span>
          <span>${box(e.gender === 'Male')}Male</span><span>${box(e.gender === 'Female')}Female</span></div>
        ${line('Date of Birth:', d(e.dateOfBirth))}
      </div>
      <table>
        <tr><th>Contact Details</th><th>Name</th><th>Mobile</th><th>Email</th></tr>
        ${contactRow('Father', e.fatherName, e.fatherMobile, e.fatherEmail)}
        ${contactRow('Mother', e.motherName, e.motherMobile, e.motherEmail)}
        ${e.guardianName || e.guardianMobile || e.primaryContact === 'Guardian'
          ? contactRow('Guardian', e.guardianName, e.guardianMobile, e.guardianEmail) : ''}
      </table>
      <div class="row">
        <div class="opts"><span class="lb">Enquiry for:</span>
          <span>${box(e.enquiryFor !== 'Other')}New Admission</span>
          <span>${box(e.enquiryFor === 'Other')}Any Other Purpose</span></div>
        ${e.enquiryFor === 'Other' ? line('', e.enquiryForOther, 2) : ''}
      </div>
      <div class="row">${line('Enquiry for Academic Year:', e.academicYear)}${line('Enquiry for Grade:', e.className)}</div>
    </div>
  </section>

  <section>
    <h2>B) Complete Address of the Student</h2>
    <div class="body">
      <div class="row">${line('Residential Address:', e.address)}</div>
      <div class="row">${line('Area:', e.area)}${line('City:', e.city)}</div>
      <div class="row">${line('State:', e.state)}${line('Pin Code:', e.pinCode)}${line('Country:', e.country)}</div>
    </div>
  </section>

  <section>
    <h2>C) Present School (where the child is currently studying)</h2>
    <div class="body">
      <div class="row">${line('School Name:', e.presentSchool, 2)}${line('Grade:', e.presentGrade)}</div>
      <div class="opts"><span class="lb">Board:</span>
        ${BOARDS.map(b => `<span>${box(board === b)}${b}${b === 'Other' && board === 'Other' && e.presentBoardOther ? ` – ${esc(e.presentBoardOther)}` : ''}</span>`).join('')}
      </div>
      ${e.presentSchoolCity ? `<div class="row">${line('City:', e.presentSchoolCity)}</div>` : ''}
    </div>
  </section>

  <section>
    <h2>D) How did you come to know about us?</h2>
    <div class="body">
      <div class="grid3">${knownSources.map(x => `<span>${box(sources.includes(x))}${esc(x)}</span>`).join('')}</div>
      ${e.employeeReference ? `<div class="row">${line('Referred by:', e.employeeReference)}</div>` : ''}
      ${e.sourceOther ? `<div class="row">${line('Other source:', e.sourceOther)}</div>` : ''}
    </div>
  </section>

  <section>
    <h2>E) Sibling Information</h2>
    <div class="body">
      <div class="opts"><span class="lb">Siblings</span>
        ${['Nil', '1', '2', '3'].map((x, i) => `<span>${box(siblings.length === i)}${x}</span>`).join('')}</div>
      <table>
        <tr><th style="width:28px">#</th><th>Full Name</th><th style="width:60px">Gender</th><th style="width:80px">DOB</th>
            <th>Current School</th><th>Grade in which he/she is studying</th></tr>
        ${sibRows}
      </table>
    </div>
  </section>

  <section>
    <h2 class="dark">Enquiry Progress (For office use only)</h2>
    <div class="office">
      <div>
        <div class="opts"><span>${box(e.enquiryFor !== 'Other')}Enquiry</span><span>${box(e.enquiryFor === 'Other')}Any other Purpose</span>
          <span style="margin-left:auto">Status: <b>${esc(status)}</b></span></div>
      </div>
      <div>
        <div class="opts"><span class="lb">Registration</span><span>${box(registered === true)}Yes</span><span>${box(registered === false)}No</span></div>
        ${line('Registration No.:', o.registrationNo ?? e.registrationNo)}
      </div>
      <div>${line('Date of Enquiry:', d(o.enquiryDate ?? e.enquiryDate))}${line('Attended by:', o.attendedBy ?? e.attendedBy)}</div>
      <div>${line('Date of Assessment:', d(o.assessmentDate ?? e.assessmentDate))}${line('Attended by:', o.assessmentAttendedBy ?? e.assessmentAttendedBy)}</div>
      <div><span class="lb">Counselor Remarks:</span>
        <div class="remarks">${esc(o.counselorRemarks ?? e.counselorRemarks)}</div>
        <div class="sign"><span>(Signature)</span></div></div>
      <div><span class="lb">Principal Remarks:</span>
        <div class="remarks">${esc(o.principalRemarks ?? e.principalRemarks)}</div>
        <div class="sign"><span>(Signature)</span></div></div>
    </div>
  </section>
  <div class="foot">Submitted online on ${esc(dayjs(e.createdAt).format('DD-MM-YYYY HH:mm'))}${e.updatedBy ? ` · last updated by ${esc(e.updatedBy)} on ${esc(dayjs(e.updatedAt).format('DD-MM-YYYY HH:mm'))}` : ''}</div>
  <div class="bar" style="margin-top:8px"></div>
</div>
</body></html>`
}
