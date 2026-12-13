import { useEffect, useMemo, useState } from 'react'
import {
  Card, Select, DatePicker, Button, Table, Space, Typography, App as AntApp,
  Row, Col, Dropdown, Popconfirm, Alert, Empty,
} from 'antd'
import { SearchOutlined, SaveOutlined } from '@ant-design/icons'
import dayjs from 'dayjs'
import api, { apiError } from '../../api/axiosInstance'

const { Text } = Typography

// Stored status → cell code + colour. Only P / A are set from this screen;
// L / HD / H come from other screens and are shown as they are.
const CODE  = { Present: 'P', Absent: 'A', Late: 'L', HalfDay: 'HD', Holiday: 'H' }
const COLOR = { Present: '#389e0d', Absent: '#cf1322', Late: '#d46b08', HalfDay: '#1677ff', Holiday: '#8c8c8c' }

// Attendance → Monthly Entry: a month grid for one section. Unmarked working days
// start as P; clicking a cell switches P ↔ A. Sundays and Calendar holidays start
// blank and locked (unlock from the day header); days after today are blank.
// Save writes every open day that differs from what is stored — so unmarked days
// are saved as Present.
export default function MonthlyAttendanceEntry() {
  const { message, modal } = AntApp.useApp()

  const [classes,   setClasses]   = useState([])
  const [sections,  setSections]  = useState([])
  const [classId,   setClassId]   = useState(null)
  const [sectionId, setSectionId] = useState(null)
  const [month,     setMonth]     = useState(dayjs())

  const [data,     setData]     = useState(null)
  const [edits,    setEdits]    = useState({})        // `${studentId}_${day}` → status
  const [unlocked, setUnlocked] = useState(new Set()) // locked days the user opened
  const [loading,  setLoading]  = useState(false)
  const [saving,   setSaving]   = useState(false)

  useEffect(() => {
    api.get('/school/master/classes').then(r => setClasses(r.data?.data || [])).catch(() => {})
  }, [])

  const dirty = Object.keys(edits).length > 0

  const clearGrid = () => { setData(null); setEdits({}); setUnlocked(new Set()) }

  // Changing a filter drops the grid — confirm first when there are unsaved clicks.
  const guard = (fn) => {
    if (!dirty) { fn(); return }
    modal.confirm({
      title: 'Discard unsaved changes?',
      content: 'The changes on this grid have not been saved.',
      okText: 'Discard', okButtonProps: { danger: true },
      onOk: fn,
    })
  }

  const onClassChange = (val) => guard(async () => {
    setClassId(val); setSectionId(null); setSections([]); clearGrid()
    if (!val) return
    try {
      const r = await api.get(`/school/master/sections?classId=${val}`)
      setSections(r.data?.data || [])
    } catch { setSections([]) }
  })

  const fetchMonth = async () => {
    setLoading(true)
    try {
      const q = new URLSearchParams({ classId, sectionId, month: month.month() + 1, year: month.year() })
      const r = await api.get(`/school/attendance/month?${q}`)
      setData(r.data?.data || null)
      setEdits({}); setUnlocked(new Set())
    } catch (e) {
      message.error(apiError(e, 'Failed to load attendance.'))
    } finally { setLoading(false) }
  }

  const handleLoad = () => {
    if (!classId || !sectionId || !month) { message.warning('Select Month, Class and Section.'); return }
    guard(fetchMonth)
  }

  // ── Day classification ─────────────────────────────────────────────────────
  const days = useMemo(() => {
    if (!data) return []
    const holidays = new Set(data.holidayDays || [])
    const today = dayjs(data.today)
    return Array.from({ length: data.daysInMonth }, (_, i) => {
      const d = i + 1
      const date = dayjs(new Date(data.year, data.month - 1, d))
      const future = date.isAfter(today, 'day')
      const saved = (data.students || []).some(s => s.days?.[d])
      const sunday = date.day() === 0
      const holiday = holidays.has(d)
      const locked = !future && !saved && (sunday || holiday) && !unlocked.has(d)
      return { d, date, future, saved, sunday, holiday, locked, open: !future && !locked }
    })
  }, [data, unlocked])

  const storedOf = (s, d) => s.days?.[d] || null
  const valueOf = (s, info) => {
    if (!info.open) return storedOf(s, info.d)   // future / locked: whatever is stored (normally nothing)
    return edits[`${s.studentId}_${info.d}`] ?? storedOf(s, info.d) ?? 'Present'
  }

  const setCell = (next, studentId, d, status, stored) => {
    const key = `${studentId}_${d}`
    if (status === stored) delete next[key]
    else next[key] = status
  }

  const toggleCell = (s, info) => {
    if (!info.open) return
    const current = valueOf(s, info)
    const status = current === 'Absent' ? 'Present' : 'Absent'
    setEdits(prev => {
      const next = { ...prev }
      setCell(next, s.studentId, info.d, status, storedOf(s, info.d))
      return next
    })
  }

  const markDay = (info, status) => {
    setEdits(prev => {
      const next = { ...prev }
      for (const s of data.students) setCell(next, s.studentId, info.d, status, storedOf(s, info.d))
      return next
    })
  }

  const markStudentMonth = (s, status) => {
    setEdits(prev => {
      const next = { ...prev }
      for (const info of days) if (info.open) setCell(next, s.studentId, info.d, status, storedOf(s, info.d))
      return next
    })
  }

  const unlockDay = (d) => setUnlocked(prev => new Set(prev).add(d))
  const relockDay = (d) => {
    setUnlocked(prev => { const n = new Set(prev); n.delete(d); return n })
    setEdits(prev => {
      const next = {}
      for (const [k, v] of Object.entries(prev)) if (!k.endsWith(`_${d}`)) next[k] = v
      return next
    })
  }

  // Everything that differs from what is stored on open days — unmarked days count (saved as P).
  const pending = useMemo(() => {
    if (!data) return []
    const out = []
    for (const s of data.students || []) {
      for (const info of days) {
        if (!info.open) continue
        const v = valueOf(s, info)
        if (v !== storedOf(s, info.d)) out.push({ studentId: s.studentId, day: info.d, status: v })
      }
    }
    return out
    // valueOf reads edits; listed explicitly.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [data, days, edits])

  const handleSave = async () => {
    if (pending.length === 0) { message.info('Nothing to save.'); return }
    setSaving(true)
    try {
      const r = await api.post('/school/attendance/month', {
        classId, sectionId, month: data.month, year: data.year, entries: pending,
      })
      message.success(r.data?.message || 'Attendance saved.')
      await fetchMonth()
    } catch (e) {
      message.error(apiError(e, 'Failed to save attendance.'))
    } finally { setSaving(false) }
  }

  // ── Columns ────────────────────────────────────────────────────────────────
  const dayHeader = (info) => {
    const hint = info.future ? 'Future date' : info.holiday ? 'Holiday (Calendar)' : info.sunday ? 'Sunday' : undefined
    const label = (
      <div title={hint} style={{ lineHeight: 1.1, cursor: info.future ? 'default' : 'pointer' }}>
        <div>{info.d}</div>
        <div style={{ fontSize: 10, fontWeight: 400, color: info.sunday || info.holiday ? '#cf1322' : '#8c8c8c' }}>
          {info.date.format('dd').charAt(0)}
        </div>
      </div>
    )
    if (info.future) return label
    const items = info.locked
      ? [{ key: 'unlock', label: `Mark attendance on ${info.date.format('DD MMM')}` }]
      : [
          { key: 'P', label: 'Whole day Present' },
          { key: 'A', label: 'Whole day Absent' },
          ...(!info.saved && (info.sunday || info.holiday) ? [{ key: 'lock', label: 'Skip this day (no attendance)' }] : []),
        ]
    const onClick = ({ key }) => {
      if (key === 'unlock') unlockDay(info.d)
      else if (key === 'lock') relockDay(info.d)
      else markDay(info, key === 'P' ? 'Present' : 'Absent')
    }
    return (
      <Dropdown menu={{ items, onClick }} trigger={['click']}>
        {label}
      </Dropdown>
    )
  }

  const columns = data ? [
    { title: 'S.No', key: 'sno', fixed: 'left', width: 48, align: 'center', render: (_, __, i) => i + 1 },
    { title: 'Adm No', dataIndex: 'admissionNo', fixed: 'left', width: 80 },
    {
      title: 'Name', key: 'name', fixed: 'left', width: 170,
      render: (_, s) => (
        <Dropdown
          trigger={['click']}
          menu={{
            items: [{ key: 'P', label: 'Whole month Present' }],
            onClick: () => markStudentMonth(s, 'Present'),
          }}
        >
          <span style={{ cursor: 'pointer' }}>{s.studentName}</span>
        </Dropdown>
      ),
    },
    ...days.map(info => ({
      title: dayHeader(info),
      key: `d${info.d}`,
      width: 34,
      align: 'center',
      onCell: (s) => {
        const edited = edits[`${s.studentId}_${info.d}`] !== undefined
        return {
          onClick: () => toggleCell(s, info),
          style: {
            cursor: info.open ? 'pointer' : 'default',
            padding: '4px 0',
            background: edited ? '#fff7cc'
              : info.future || info.locked ? '#fafafa'
              : undefined,
            userSelect: 'none',
          },
        }
      },
      render: (_, s) => {
        const v = valueOf(s, info)
        if (!v) return null
        const unsavedDefault = info.open && !storedOf(s, info.d) && edits[`${s.studentId}_${info.d}`] === undefined
        return (
          <span style={{
            color: COLOR[v] || '#595959',
            fontWeight: unsavedDefault ? 400 : 700,
            opacity: unsavedDefault ? 0.55 : 1,
            fontSize: 12,
          }}>
            {CODE[v] || v.charAt(0)}
          </span>
        )
      },
    })),
    ...['P', 'A'].map(code => ({
      title: code, key: `t${code}`, width: 40, align: 'center', fixed: 'right',
      render: (_, s) => {
        const status = code === 'P' ? 'Present' : 'Absent'
        const n = days.filter(info => valueOf(s, info) === status).length
        return <Text style={{ color: COLOR[status] }}>{n}</Text>
      },
    })),
    {
      title: '%', key: 'pct', width: 52, align: 'center', fixed: 'right',
      render: (_, s) => {
        let worked = 0, present = 0
        for (const info of days) {
          const v = valueOf(s, info)
          if (!v || v === 'Holiday') continue
          worked++
          if (v === 'Present' || v === 'Late') present++
          else if (v === 'HalfDay') present += 0.5
        }
        return worked ? `${Math.round((present / worked) * 100)}%` : '-'
      },
    },
  ] : []

  return (
    <>
      <Card style={{ marginBottom: 16 }}>
        <Row gutter={16} align="bottom" wrap>
          <Col>
            <Text strong>Month</Text>
            <DatePicker
              picker="month" format="MMM YYYY" allowClear={false}
              style={{ display: 'block', width: 140, marginTop: 4 }}
              value={month}
              disabledDate={d => d.isAfter(dayjs(), 'month')}
              onChange={v => guard(() => { setMonth(v); clearGrid() })}
            />
          </Col>
          <Col>
            <Text strong>Class</Text>
            <Select
              style={{ display: 'block', width: 160, marginTop: 4 }}
              placeholder="Select class"
              value={classId}
              onChange={onClassChange}
              options={classes.map(c => ({ label: c.className, value: c.classId }))}
              showSearch optionFilterProp="label"
            />
          </Col>
          <Col>
            <Text strong>Section</Text>
            <Select
              style={{ display: 'block', width: 130, marginTop: 4 }}
              placeholder="Select section"
              value={sectionId}
              onChange={v => guard(() => { setSectionId(v); clearGrid() })}
              options={sections.map(s => ({ label: s.sectionName, value: s.sectionId }))}
              disabled={!classId}
            />
          </Col>
          <Col>
            <Button type="primary" icon={<SearchOutlined />} onClick={handleLoad} loading={loading}>
              Load
            </Button>
          </Col>
        </Row>
      </Card>

      {data && (
        <Card
          title={`${data.className || ''} ${data.sectionName || ''} — ${dayjs(new Date(data.year, data.month - 1, 1)).format('MMMM YYYY')}`}
          extra={
            <Space>
              {pending.length > 0 && <Text type="secondary">{pending.length} entries to save</Text>}
              <Popconfirm
                title="Save attendance for this month?"
                description={
                  <div style={{ maxWidth: 300 }}>
                    {pending.length} entries will be saved. Working days that were not marked yet are saved as Present.
                  </div>
                }
                okText="Save"
                onConfirm={handleSave}
                disabled={pending.length === 0}
              >
                <Button type="primary" icon={<SaveOutlined />} loading={saving} disabled={pending.length === 0}>
                  Save
                </Button>
              </Popconfirm>
            </Space>
          }
        >
          <Alert
            type="info" showIcon style={{ marginBottom: 12 }}
            message={
              <span>
                Click a cell to switch <b style={{ color: COLOR.Present }}>P</b> ↔ <b style={{ color: COLOR.Absent }}>A</b>.
                Faded P = not saved yet (saved as Present). Click a day number for whole-day options,
                a student name for whole-month Present. Sundays and Calendar holidays are left blank —
                open one from its day number. <b>HD</b> = Half Day, <b>L</b> = Late, <b>H</b> = Holiday.
              </span>
            }
          />
          {(data.students || []).length === 0 ? (
            <Empty description="No active students in this section for the current academic year." />
          ) : (
            <Table
              rowKey="studentId"
              dataSource={data.students}
              columns={columns}
              size="small"
              bordered
              pagination={false}
              scroll={{ x: 'max-content', y: 560 }}
            />
          )}
        </Card>
      )}
    </>
  )
}
