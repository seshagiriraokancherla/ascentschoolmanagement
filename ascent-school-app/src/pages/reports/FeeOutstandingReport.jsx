import { useEffect, useMemo, useState } from 'react'
import { Table, Select, Button, Space, Row, Col, Typography, Checkbox, Alert, App as AntApp } from 'antd'
import { FilePdfOutlined, FileExcelOutlined, SearchOutlined } from '@ant-design/icons'
import { useBrandingStore } from '../../store/brandingStore'
import { exportPdf, exportCsv } from './reportUtils'
import api, { apiError } from '../../api/axiosInstance'

const { Text } = Typography

const CATEGORIES = ['All', 'School', 'Transport', 'Hostel', 'Admission', 'Other']

// Indian digit grouping, no currency symbol (jsPDF's helvetica can't draw ₹).
const fmt = v => (v == null ? '' : Number(v).toLocaleString('en-IN', { maximumFractionDigits: 2 }))

const sumBy = (list, f) => list.reduce((t, r) => t + (Number(f(r)) || 0), 0)

/** Totals of a set of student rows (money columns + per-term dues). */
function totalsOf(list, colCount) {
  const termDue = Array.from({ length: colCount }, (_, i) => {
    const vals = list.map(r => r.termDue?.[i]).filter(v => v != null)
    return vals.length ? sumBy(vals, v => v) : null
  })
  return {
    count:       list.length,
    withDues:    list.filter(r => r.outstanding > 0).length,
    totalFee:    sumBy(list, r => r.totalFee),
    concession:  sumBy(list, r => r.concession),
    paid:        sumBy(list, r => r.paid),
    outstanding: sumBy(list, r => r.outstanding),
    termDue,
  }
}

export default function FeeOutstandingReport() {
  const { message } = AntApp.useApp()
  const schoolName  = useBrandingStore(s => s.branding.displayName)

  const [years,    setYears]    = useState([])
  const [classes,  setClasses]  = useState([])
  const [sections, setSections] = useState([])

  const [academicYearId, setAcademicYearId] = useState(null)
  const [classId,   setClassId]   = useState(null)
  const [sectionId, setSectionId] = useState(null)
  const [category,  setCategory]  = useState('All')
  const [onlyDues,  setOnlyDues]  = useState(true)
  const [termWise,  setTermWise]  = useState(false)

  const [report,  setReport]  = useState(null)   // { columns, rows } as loaded
  const [loaded,  setLoaded]  = useState(null)   // filters the report was loaded with (for titles)
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    api.get('/school/master/academic-years?activeOnly=true').then(r => {
      const list = r.data?.data || []
      setYears(list)
      const current = list.find(y => y.isCurrent)
      if (current) setAcademicYearId(current.academicYearId)
    })
    api.get('/school/master/classes').then(r => setClasses(r.data?.data || []))
  }, [])

  const loadSections = async (cid) => {
    setSectionId(null); setSections([])
    if (!cid) return
    try {
      const r = await api.get(`/school/master/sections?classId=${cid}`)
      setSections((r.data?.data || []).filter(s => !s.status || s.status === 'Active' || s.status === 'Y'))
    } catch { /* ignore */ }
  }

  const load = async () => {
    if (!academicYearId) { message.warning('Select an academic year.'); return }
    setLoading(true)
    try {
      const params = new URLSearchParams({ academicYearId, category, onlyDues })
      if (classId)   params.append('classId',   classId)
      if (sectionId) params.append('sectionId', sectionId)
      const r = await api.get(`/school/reports/fee-outstanding?${params}`)
      setReport(r.data?.data || { columns: [], rows: [] })
      setLoaded({
        year:    years.find(y => y.academicYearId === academicYearId)?.academicYear || '',
        cls:     classes.find(c => c.classId === classId)?.className || '',
        sec:     sections.find(s => s.sectionId === sectionId)?.sectionName || '',
        category,
      })
    } catch (e) {
      message.error(apiError(e, 'Failed to load fee outstanding report.'))
    } finally {
      setLoading(false)
    }
  }

  const termCols = report?.columns || []
  const rows     = useMemo(() => report?.rows || [], [report])

  // Rows grouped by class; a subtotal row follows each class when the report spans several.
  const { displayRows, grand } = useMemo(() => {
    const groups = []
    for (const r of rows) {
      const last = groups[groups.length - 1]
      if (last && last.classId === r.classId) last.items.push(r)
      else groups.push({ classId: r.classId, className: r.className, items: [r] })
    }
    const multi = groups.length > 1
    const out = []
    let sno = 0
    for (const g of groups) {
      for (const r of g.items) out.push({ ...r, _key: `s${r.studentId}`, _sno: ++sno })
      if (multi) out.push({ _key: `c${g.classId}`, _sub: true, className: g.className, ...totalsOf(g.items, termCols.length) })
    }
    return { displayRows: out, grand: totalsOf(rows, termCols.length) }
  }, [rows, termCols.length])

  // ── Table columns ──────────────────────────────────────────────────────────
  const money = (title, key, extra = {}) => ({
    title, dataIndex: key, align: 'right', width: 105,
    render: v => fmt(v), ...extra,
  })

  const leading = [
    { title: 'S.No', key: 'sno', width: 55, render: (_, r) => (r._sub ? '' : r._sno) },
    { title: 'Adm No', dataIndex: 'admissionNo', width: 95,
      render: (v, r) => (r._sub ? { children: <Text strong>{`${r.className} – total (${r.count} students, ${r.withDues} with dues)`}</Text>, props: { colSpan: termWise ? 4 : 5 } } : v) },
    { title: 'Student Name', dataIndex: 'studentName', ellipsis: true,
      render: (v, r) => (r._sub ? { props: { colSpan: 0 } } : v) },
    { title: 'Class',   dataIndex: 'className',   width: 80, render: (v, r) => (r._sub ? { props: { colSpan: 0 } } : v) },
    { title: 'Section', dataIndex: 'sectionName', width: 70, render: (v, r) => (r._sub ? { props: { colSpan: 0 } } : v) },
  ]

  const tableColumns = termWise
    ? [
        ...leading,
        ...termCols.map((c, i) => ({
          title: c.label, key: c.key, align: 'right', width: 95,
          render: (_, r) => fmt(r.termDue?.[i]),
        })),
        money('Total Due', 'outstanding', { render: v => <Text strong type={v > 0 ? 'danger' : undefined}>{fmt(v)}</Text> }),
      ]
    : [
        ...leading,
        { title: 'Father Mobile', dataIndex: 'fatherMobile', width: 115,
          render: (v, r) => (r._sub ? { props: { colSpan: 0 } } : v) },
        money('Total Fee', 'totalFee'),
        money('Concession', 'concession'),
        money('Paid', 'paid'),
        money('Outstanding', 'outstanding', { render: v => <Text strong type={v > 0 ? 'danger' : undefined}>{fmt(v)}</Text> }),
      ]

  // ── Exports ────────────────────────────────────────────────────────────────
  const titleText = () => {
    const parts = ['Fee Outstanding', loaded?.year]
    if (loaded?.cls) parts.push(`Class ${loaded.cls}${loaded.sec ? ' - ' + loaded.sec : ''}`)
    if (loaded?.category && loaded.category !== 'All') parts.push(loaded.category)
    return parts.filter(Boolean).join(' · ')
  }

  const exportHeader = () => termWise
    ? ['S.No', 'Adm No', 'Student Name', 'Class', 'Section', ...termCols.map(c => c.label), 'Total Due']
    : ['S.No', 'Adm No', 'Student Name', 'Class', 'Section', 'Father Mobile', 'Total Fee', 'Concession', 'Paid', 'Outstanding']

  // CSV keeps plain numbers (spreadsheet-friendly); PDF uses grouped figures.
  const fmtOut = csv => v => (v == null ? '' : csv ? Number(v) : fmt(v))

  const exportRow = (r, csv) => {
    if (r._sub || r._grand) {
      const label = r._grand
        ? `Grand total (${r.count} students, ${r.withDues} with dues)`
        : `${r.className} - total (${r.count} students, ${r.withDues} with dues)`
      const lead = ['', label, '', '', '']
      return termWise
        ? [...lead, ...r.termDue.map(fmtOut(csv)), fmtOut(csv)(r.outstanding)]
        : [...lead, '', ...[r.totalFee, r.concession, r.paid, r.outstanding].map(fmtOut(csv))]
    }
    const lead = [r._sno, r.admissionNo, r.studentName, r.className, r.sectionName]
    return termWise
      ? [...lead, ...r.termDue.map(fmtOut(csv)), fmtOut(csv)(r.outstanding)]
      : [...lead, r.fatherMobile || '', ...[r.totalFee, r.concession, r.paid, r.outstanding].map(fmtOut(csv))]
  }
  const allExportRows = () => [...displayRows, { _grand: true, ...grand }]

  const handlePdf = () => {
    if (!rows.length) { message.warning('No data to export.'); return }
    const header = exportHeader()
    const body = allExportRows().map(r => exportRow(r, false))
    const firstMoney = termWise ? 5 : 6
    const columnStyles = {}
    for (let i = firstMoney; i < header.length; i++) columnStyles[i] = { halign: 'right' }
    const many = header.length > 14
    exportPdf({
      schoolName: schoolName || 'School',
      title: titleText(),
      columns: header,
      rows: body,
      fileName: `fee_outstanding_${(loaded?.year || '').replace(/[^0-9]/g, '')}.pdf`,
      tableOptions: {
        styles: { fontSize: many ? 6 : 7.5, cellPadding: many ? 1.2 : 1.8 },
        columnStyles,
        didParseCell: (d) => {
          if (d.section !== 'body') return
          const src = allExportRows()[d.row.index]
          if (src?._sub || src?._grand) {
            d.cell.styles.fontStyle = 'bold'
            d.cell.styles.fillColor = src._grand ? [220, 230, 245] : [240, 240, 240]
          }
        },
      },
    })
  }

  const handleCsv = () => {
    if (!rows.length) { message.warning('No data to export.'); return }
    exportCsv({
      columns: exportHeader(),
      rows: allExportRows().map(r => exportRow(r, true)),
      fileName: `fee_outstanding_${(loaded?.year || '').replace(/[^0-9]/g, '')}.csv`,
    })
  }

  // ── Render ─────────────────────────────────────────────────────────────────
  return (
    <div>
      <Row gutter={[12, 12]} align="middle" style={{ marginBottom: 16 }} wrap>
        <Col>
          <Select style={{ width: 130 }} placeholder="Academic Year *" value={academicYearId}
                  onChange={setAcademicYearId}
                  options={years.map(y => ({ label: y.academicYear, value: y.academicYearId }))} />
        </Col>
        <Col>
          <Select style={{ width: 140 }} placeholder="All Classes" allowClear value={classId}
                  onChange={v => { setClassId(v ?? null); loadSections(v) }}
                  options={classes.map(c => ({ label: c.className, value: c.classId }))} />
        </Col>
        <Col>
          <Select style={{ width: 120 }} placeholder="All Sections" allowClear value={sectionId}
                  disabled={!classId} onChange={v => setSectionId(v ?? null)}
                  options={sections.map(s => ({ label: s.sectionName, value: s.sectionId }))} />
        </Col>
        <Col>
          <Select style={{ width: 120 }} value={category} onChange={setCategory}
                  options={CATEGORIES.map(c => ({ label: c === 'All' ? 'All Fees' : c, value: c }))} />
        </Col>
        <Col>
          <Checkbox checked={onlyDues} onChange={e => setOnlyDues(e.target.checked)}>Only students with dues</Checkbox>
        </Col>
        <Col>
          <Checkbox checked={termWise} onChange={e => setTermWise(e.target.checked)}>Show term-wise</Checkbox>
        </Col>
        <Col>
          <Button type="primary" icon={<SearchOutlined />} onClick={load} loading={loading}>Load</Button>
        </Col>
        {rows.length > 0 && (
          <Col style={{ marginLeft: 'auto' }}>
            <Space>
              <Button icon={<FilePdfOutlined />} onClick={handlePdf}>PDF</Button>
              <Button icon={<FileExcelOutlined />} onClick={handleCsv}>CSV</Button>
            </Space>
          </Col>
        )}
      </Row>

      {report && (
        <Alert
          type={grand.outstanding > 0 ? 'warning' : 'success'}
          showIcon
          style={{ marginBottom: 12 }}
          message={
            <span>
              <b>{grand.withDues}</b> of <b>{grand.count}</b> student{grand.count !== 1 ? 's' : ''} listed have dues ·
              Outstanding <b>{fmt(grand.outstanding)}</b>
              {!termWise && <> · Fee {fmt(grand.totalFee)} · Concession {fmt(grand.concession)} · Paid {fmt(grand.paid)}</>}
            </span>
          }
        />
      )}

      <Table
        rowKey="_key"
        size="small"
        loading={loading}
        dataSource={displayRows}
        columns={tableColumns}
        pagination={false}
        scroll={{ x: 'max-content', y: 560 }}
        locale={{ emptyText: report ? 'No students found for these filters.' : 'Select filters and click Load.' }}
        onRow={r => (r._sub ? { style: { background: '#fafafa' } } : {})}
        summary={() => (rows.length > 0 && (
          <Table.Summary fixed>
            <Table.Summary.Row style={{ background: '#e6f0ff' }}>
              <Table.Summary.Cell index={0} colSpan={termWise ? 5 : 6}>
                <Text strong>Grand total ({grand.count} students, {grand.withDues} with dues)</Text>
              </Table.Summary.Cell>
              {termWise
                ? <>
                    {grand.termDue.map((v, i) => (
                      <Table.Summary.Cell key={i} index={5 + i} align="right"><Text strong>{fmt(v)}</Text></Table.Summary.Cell>
                    ))}
                    <Table.Summary.Cell index={5 + termCols.length} align="right"><Text strong type="danger">{fmt(grand.outstanding)}</Text></Table.Summary.Cell>
                  </>
                : <>
                    <Table.Summary.Cell index={6} align="right"><Text strong>{fmt(grand.totalFee)}</Text></Table.Summary.Cell>
                    <Table.Summary.Cell index={7} align="right"><Text strong>{fmt(grand.concession)}</Text></Table.Summary.Cell>
                    <Table.Summary.Cell index={8} align="right"><Text strong>{fmt(grand.paid)}</Text></Table.Summary.Cell>
                    <Table.Summary.Cell index={9} align="right"><Text strong type="danger">{fmt(grand.outstanding)}</Text></Table.Summary.Cell>
                  </>}
            </Table.Summary.Row>
          </Table.Summary>
        ))}
      />

      {report && termWise && termCols.length === 0 && (
        <Text type="secondary">No term or month fee lines were found for these filters.</Text>
      )}
    </div>
  )
}
