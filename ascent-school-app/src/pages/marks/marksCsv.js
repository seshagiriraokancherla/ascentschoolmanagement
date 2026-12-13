import Papa from 'papaparse'

// Marks CSV template + import (CSV only).
//
// Template layout:
//   row 1  context  — "Ascent Marks Template", Year=…, Exam=…, Class=…, Section=…, plus the ids
//   row 2  headers  — StudentId, AdmissionNo, StudentName, then per subject
//                     "<Subject> Activity (/20)" (only when the exam has activity) and "<Subject> Marks (/80)"
//   row 3+ one row per student, pre-filled with what is on screen
//
// Cell values: a number = marks, AB = absent, blank or "-" = leave unchanged.
// Absent = absent for the WRITTEN test only: AB goes in the Marks column and the Activity
// column keeps the internal marks. (AB in the Activity column is still read as absent, with
// no internal marks — older templates wrote AB in both columns.)
// A subject name that occurs twice in the grid gets " [#<subjectId>]" in its headers so the
// columns stay unambiguous.

export const TEMPLATE_MARKER = 'Ascent Marks Template'

// UTF-8 byte-order mark: lets Excel read non-ASCII names; stripped again on import.
const BOM = String.fromCharCode(0xFEFF)
const BOM_RE = new RegExp('^' + BOM)

const num = v => String(Math.round(Number(v) * 100) / 100)
const norm = s => String(s ?? '').trim().replace(/\s+/g, ' ').toUpperCase()

function duplicateNames(subjects) {
  const seen = {}
  subjects.forEach(s => { const k = norm(s.subjectName); seen[k] = (seen[k] || 0) + 1 })
  return new Set(Object.keys(seen).filter(k => seen[k] > 1))
}

function subjectLabel(sub, dups) {
  return dups.has(norm(sub.subjectName)) ? `${sub.subjectName} [#${sub.subjectId}]` : sub.subjectName
}

/**
 * ctx: { academicYearId, examTypeId, classId, sectionId, yearLabel, examLabel, classLabel, sectionLabel }
 * marks: the page's on-screen state, `${studentId}_${subjectId}` → { marks, activity, absent }
 * Returns the CSV text (with a BOM so Excel reads non-ASCII names correctly).
 */
export function buildMarksTemplate(grid, marks, ctx) {
  const dups = duplicateNames(grid.subjects)
  const context = [
    TEMPLATE_MARKER,
    `Year=${ctx.yearLabel}`, `Exam=${ctx.examLabel}`,
    `Class=${ctx.classLabel}`, `Section=${ctx.sectionLabel}`,
    `AcademicYearId=${ctx.academicYearId}`, `ExamTypeId=${ctx.examTypeId}`,
    `ClassId=${ctx.classId}`, `SectionId=${ctx.sectionId}`,
  ]
  const header = ['StudentId', 'AdmissionNo', 'StudentName']
  grid.subjects.forEach(sub => {
    const label = subjectLabel(sub, dups)
    if (sub.hasActivity) header.push(`${label} Activity (/${num(sub.activityMaxMarks)})`)
    header.push(`${label} Marks (/${num(sub.maxMarks)})`)
  })

  const rows = grid.rows.map(row => {
    const out = [row.studentId, row.admissionNo || '', row.studentName || '']
    grid.subjects.forEach(sub => {
      const c = marks[`${row.studentId}_${sub.subjectId}`] || {}
      const val = v => (v === '' || v == null ? '' : num(v))
      if (sub.hasActivity) out.push(val(c.activity))
      out.push(c.absent ? 'AB' : val(c.marks))
    })
    return out
  })

  // Pad the context row so every line has the same column count (Excel/Papa are happier).
  while (context.length < header.length) context.push('')
  return BOM + Papa.unparse([context, header, ...rows])
}

function parseContext(row) {
  const ctx = {}
  ;(row || []).forEach(cell => {
    const m = /^\s*([A-Za-z]+)\s*=\s*(.*)$/.exec(String(cell ?? ''))
    if (m) ctx[m[1]] = m[2].trim()
  })
  return ctx
}

/** Map each CSV column to { subjectId, kind: 'marks'|'activity' } (or an ignored/unknown entry). */
function mapColumns(header, subjects) {
  const dups = duplicateNames(subjects)
  const byName = {}
  subjects.forEach(s => { (byName[norm(s.subjectName)] ||= []).push(s) })
  const byId = Object.fromEntries(subjects.map(s => [String(s.subjectId), s]))

  const cols = []
  const unknown = []
  header.forEach((raw, i) => {
    if (i < 3) return
    const h = String(raw ?? '').trim()
    if (!h) return
    // "<name> [#12] Activity (/20)" → name, id, kind
    const m = /^(.*?)\s*(?:\[#(\d+)\])?\s+(Marks|Activity|Act)\s*(?:\(\s*\/\s*[\d.]+\s*\))?\s*$/i.exec(h)
    if (!m) { unknown.push(h); return }
    const kind = /^marks$/i.test(m[3]) ? 'marks' : 'activity'
    let sub = m[2] ? byId[m[2]] : null
    if (!sub) {
      const cands = byName[norm(m[1])] || []
      if (cands.length === 1) sub = cands[0]
      else if (cands.length > 1 || dups.has(norm(m[1]))) { unknown.push(`${h} (ambiguous — subject name repeats)`); return }
    }
    if (!sub) { unknown.push(h); return }
    if (kind === 'activity' && !sub.hasActivity) { unknown.push(`${h} (this exam has no activity for ${sub.subjectName})`); return }
    cols.push({ index: i, subject: sub, kind, header: h })
  })
  return { cols, unknown }
}

/** "", "-" → null (unchanged); "AB" → 'AB'; a valid number → Number; else → undefined (invalid). */
function readValue(raw) {
  const v = String(raw ?? '').trim()
  if (v === '' || v === '-') return null
  if (/^ab$/i.test(v)) return 'AB'
  if (/^\d+(\.\d{1,2})?$/.test(v)) return Number(v)
  return undefined
}

/**
 * Parse an imported CSV against the loaded grid.
 * Returns { fatal } when the file can't be used at all, otherwise
 * { updates, changedCells, matchedStudents, missingStudents, errors, warnings }
 *   updates: `${studentId}_${subjectId}` → { marks?, activity?, absent }
 *   errors:  [{ row, student, column, problem }]  (row = line number in the file)
 */
export function parseMarksImport(text, grid, marks, ctx) {
  const parsed = Papa.parse(String(text).replace(BOM_RE, ''), { skipEmptyLines: 'greedy' })
  const lines = parsed.data
  if (!lines.length) return { fatal: 'The file is empty.' }

  if (String(lines[0][0] ?? '').trim() !== TEMPLATE_MARKER)
    return { fatal: 'This is not a marks template. Download the template from this page, fill it in, and import that file.' }

  const fc = parseContext(lines[0])
  const mismatch = []
  if (String(fc.AcademicYearId) !== String(ctx.academicYearId)) mismatch.push(`Year (file: ${fc.Year || '?'})`)
  if (String(fc.ExamTypeId)     !== String(ctx.examTypeId))     mismatch.push(`Exam (file: ${fc.Exam || '?'})`)
  if (String(fc.ClassId)        !== String(ctx.classId))        mismatch.push(`Class (file: ${fc.Class || '?'})`)
  if (String(fc.SectionId)      !== String(ctx.sectionId))      mismatch.push(`Section (file: ${fc.Section || '?'})`)
  if (mismatch.length)
    return { fatal: `This file was made for a different selection — ${mismatch.join(', ')}. ` +
                    `Select the same Year, Exam, Class and Section, or download a new template.` }

  const header = lines[1]
  if (!header) return { fatal: 'The header row is missing.' }
  const { cols, unknown } = mapColumns(header, grid.subjects)
  if (!cols.length) return { fatal: 'No subject columns in the file match this class\'s subjects.' }

  const warnings = []
  if (unknown.length) warnings.push(`Ignored column(s): ${unknown.join(', ')}`)
  const covered = new Set(cols.map(c => `${c.subject.subjectId}_${c.kind}`))
  const missingCols = []
  grid.subjects.forEach(s => {
    if (s.hasActivity && !covered.has(`${s.subjectId}_activity`)) missingCols.push(`${s.subjectName} Activity`)
    if (!covered.has(`${s.subjectId}_marks`)) missingCols.push(`${s.subjectName} Marks`)
  })
  if (missingCols.length) warnings.push(`Not in the file (left unchanged): ${missingCols.join(', ')}`)

  const byId  = new Map(grid.rows.map(r => [String(r.studentId), r]))
  // Excel turns all-digit admission numbers into numbers ("001" → "1"), so all-digit
  // keys are also indexed without leading zeros.
  const admKey = v => { const k = norm(v); return /^\d+$/.test(k) ? k.replace(/^0+(?=\d)/, '') : k }
  const byAdm = new Map()
  grid.rows.forEach(r => {
    const k = admKey(r.admissionNo)
    if (k) byAdm.set(k, byAdm.has(k) ? null : r)   // null = duplicate admission no in this section
  })

  const errors = []
  const updates = {}
  const seen = new Set()
  let changedCells = 0

  for (let li = 2; li < lines.length; li++) {
    const line = lines[li]
    const fileRow = li + 1
    const idRaw  = String(line[0] ?? '').trim()
    const admRaw = String(line[1] ?? '').trim()
    const name   = String(line[2] ?? '').trim()
    const who    = name || admRaw || idRaw

    if (!idRaw && !admRaw && line.slice(3).every(v => String(v ?? '').trim() === '')) continue

    let student = null
    if (/^\d+$/.test(idRaw)) {
      student = byId.get(idRaw) || null
      if (!student) { errors.push({ row: fileRow, student: who, column: 'StudentId', problem: 'Student is not in this class/section for the selected year.' }); continue }
      if (admRaw && admKey(admRaw) !== admKey(student.admissionNo) &&
          byAdm.get(admKey(admRaw)) && byAdm.get(admKey(admRaw)) !== student) {
        errors.push({ row: fileRow, student: who, column: 'AdmissionNo', problem: `StudentId and AdmissionNo point to different students.` }); continue
      }
    } else if (admRaw) {
      const hit = byAdm.get(admKey(admRaw))
      if (hit === null) { errors.push({ row: fileRow, student: who, column: 'AdmissionNo', problem: 'Admission number is shared by more than one student — fill in StudentId.' }); continue }
      if (!hit) { errors.push({ row: fileRow, student: who, column: 'AdmissionNo', problem: 'No student with this admission number in this class/section.' }); continue }
      student = hit
    } else {
      errors.push({ row: fileRow, student: who, column: 'StudentId', problem: 'StudentId and AdmissionNo are both empty.' }); continue
    }

    const sid = String(student.studentId)
    if (seen.has(sid)) { errors.push({ row: fileRow, student: student.studentName, column: 'StudentId', problem: 'Student appears more than once in the file — only the first row was used.' }); continue }
    seen.add(sid)

    // Collect this student's values per subject first, so AB in either column wins.
    const perSubject = {}
    for (const c of cols) {
      const v = readValue(line[c.index])
      const max = c.kind === 'marks' ? Number(c.subject.maxMarks) : Number(c.subject.activityMaxMarks)
      if (v === undefined) {
        errors.push({ row: fileRow, student: student.studentName, column: c.header, problem: `"${String(line[c.index]).trim()}" is not a number (use a number, AB, or leave blank).` }); continue
      }
      if (typeof v === 'number' && v > max) {
        errors.push({ row: fileRow, student: student.studentName, column: c.header, problem: `${v} is more than the maximum ${num(max)}.` }); continue
      }
      if (v === null) continue
      ;(perSubject[c.subject.subjectId] ||= {})[c.kind] = v
    }

    for (const [subjectId, vals] of Object.entries(perSubject)) {
      const key = `${sid}_${subjectId}`
      const cur = marks[key] || { marks: '', activity: '', absent: false }
      let next
      if (vals.marks === 'AB' || vals.activity === 'AB') {
        // Written absent; internal marks: the file's number, else (AB / blank) as appropriate.
        const activity = typeof vals.activity === 'number' ? vals.activity
                       : vals.activity === 'AB' ? '' : cur.activity
        next = { marks: '', activity, absent: true }
      } else {
        next = { ...cur, absent: false }
        if (cur.absent) next.marks = ''
        if (vals.marks    !== undefined) next.marks    = vals.marks
        if (vals.activity !== undefined) next.activity = vals.activity
      }
      const same = !!next.absent === !!cur.absent &&
                   String(next.marks ?? '') === String(cur.marks ?? '') &&
                   String(next.activity ?? '') === String(cur.activity ?? '')
      if (same) continue
      updates[key] = next
      changedCells++
    }
  }

  const missingStudents = grid.rows.filter(r => !seen.has(String(r.studentId))).length
  return { updates, changedCells, matchedStudents: seen.size, missingStudents, errors, warnings }
}
