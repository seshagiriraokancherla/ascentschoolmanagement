import { useEffect, useMemo, useState } from 'react'
import {
  Card, Table, Select, Input, Button, Space, Row, Col, DatePicker, Tag, Drawer, Descriptions,
  Form, Radio, Typography, Alert, App as AntApp,
} from 'antd'
import { SearchOutlined, FilePdfOutlined, FileExcelOutlined, LinkOutlined, CopyOutlined, PrinterOutlined } from '@ant-design/icons'
import dayjs from 'dayjs'
import api, { apiError } from '../../api/axiosInstance'
import { useAuthStore } from '../../store/authStore'
import { useBrandingStore } from '../../store/brandingStore'
import { exportPdf, exportCsv } from '../reports/reportUtils'
import { printEnquiry } from './enquiryPrint'

const { RangePicker } = DatePicker
const { Text } = Typography

// Follow-up stages, in order. A new web enquiry starts as Application.
const STATUSES = ['Application', 'Exam Test', 'Interview', 'Admission', 'Drop']
const STATUS_COLOR = { Application: 'blue', 'Exam Test': 'gold', Interview: 'purple', Admission: 'green', Drop: 'red' }
const fmtDate = d => (d ? dayjs(d).format('DD-MM-YYYY') : '')
const fmtShort = d => (d ? dayjs(d).format('DD-MMM-YY') : '')          // list / PDF / CSV: 07-Dec-26
// List / PDF / CSV show only the running number: ENQ2026-00015 → 00015
const shortNo = no => (no ? String(no).slice(-5) : '')
const fmtDateTime = d => (d ? dayjs(d).format('DD-MM-YYYY HH:mm') : '')

/**
 * Students → Admission Enquiries (Phase 159). Enquiries come from the public form at
 * {school-app}/enquiry?branch={schoolId}; staff follow them up here ("office use only").
 */
export default function EnquiriesPage() {
  const { message } = AntApp.useApp()
  const hasPermission = useAuthStore(s => s.hasPermission)
  const schoolId      = useAuthStore(s => s.user?.schoolId)
  const schoolName    = useBrandingStore(s => s.branding.displayName)
  const logoPath      = useBrandingStore(s => s.branding.logoPath)
  const brandColor    = useBrandingStore(s => s.branding.primaryColor)
  const [profile, setProfile] = useState(null)   // branch name / address for the printed form
  const canEdit       = hasPermission('STUDENT_PROFILE.EDIT')

  const [range,   setRange]   = useState([dayjs().subtract(30, 'day'), dayjs()])
  const [status,  setStatus]  = useState(null)
  const [classId, setClassId] = useState(null)
  const [search,  setSearch]  = useState('')
  const [classes, setClasses] = useState([])
  const [rows,    setRows]    = useState([])
  const [loading, setLoading] = useState(false)
  const [loadError, setLoadError] = useState(null)

  const [detail,  setDetail]  = useState(null)
  const [saving,  setSaving]  = useState(false)
  const [form] = Form.useForm()

  const publicLink = `${window.location.origin}/enquiry${schoolId ? `?branch=${schoolId}` : ''}`

  useEffect(() => {
    api.get('/school/master/classes').then(r => setClasses(r.data?.data || [])).catch(() => {})
    api.get('/school/settings/profile').then(r => setProfile(r.data?.data || null)).catch(() => {})
  }, [])

  // Prints the whole paper-style form incl. the office-use block. Uses the drawer's current
  // office values, so unsaved edits print too. Must run straight from the click (popup rule).
  const print = () => {
    const p = profile || {}
    const parts = []
    for (const x of [p.address, p.city, p.state, p.pinCode]) {
      const t = (x || '').trim()
      if (t && !parts.some(k => k.toLowerCase().includes(t.toLowerCase()))) parts.push(t)
    }
    const ok = printEnquiry(detail, form.getFieldsValue(), {
      name: p.schoolName || schoolName,
      address: parts.join(', '),
      phone: p.mobile || p.landline,
      email: p.email,
      logo: logoPath,
      color: brandColor,
    })
    if (!ok) message.warning('Allow pop-ups for this site to print the enquiry form.')
  }

  const load = async () => {
    setLoading(true); setLoadError(null)
    try {
      const p = new URLSearchParams()
      if (range?.[0]) p.append('dateFrom', range[0].format('YYYY-MM-DD'))
      if (range?.[1]) p.append('dateTo',   range[1].format('YYYY-MM-DD'))
      if (status)  p.append('status', status)
      if (classId) p.append('classId', classId)
      if (search.trim()) p.append('search', search.trim())
      const r = await api.get(`/school/enquiries?${p}`)
      setRows(r.data?.data || [])
    } catch (e) {
      setLoadError(apiError(e, 'Failed to load enquiries.'))
      setRows([])
    } finally {
      setLoading(false)
    }
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { load() }, [])

  const open = async (id) => {
    try {
      const r = await api.get(`/school/enquiries/${id}`)
      const e = r.data?.data
      setDetail(e)
      form.setFieldsValue({
        status: e.status,
        enquiryDate: e.enquiryDate ? dayjs(e.enquiryDate) : null,
        attendedBy: e.attendedBy,
        counselorRemarks: e.counselorRemarks,
        registered: e.registered,
        registrationNo: e.registrationNo,
        assessmentDate: e.assessmentDate ? dayjs(e.assessmentDate) : null,
        assessmentAttendedBy: e.assessmentAttendedBy,
        principalRemarks: e.principalRemarks,
      })
    } catch (e) {
      message.error(apiError(e, 'Failed to open the enquiry.'))
    }
  }

  const save = async () => {
    const v = await form.validateFields()
    setSaving(true)
    try {
      const r = await api.put(`/school/enquiries/${detail.enquiryId}/office`, {
        ...v,
        enquiryDate:    v.enquiryDate ? v.enquiryDate.format('YYYY-MM-DD') : null,
        assessmentDate: v.assessmentDate ? v.assessmentDate.format('YYYY-MM-DD') : null,
      })
      setDetail(r.data?.data || detail)
      message.success('Saved.')
      load()
    } catch (e) {
      message.error(apiError(e, 'Failed to save.'))
    } finally {
      setSaving(false)
    }
  }

  const counts = useMemo(() => STATUSES.map(s => [s, rows.filter(r => r.status === s).length]), [rows])

  const columns = [
    { title: 'S.No', key: 'sno', width: 55, render: (_, __, i) => i + 1 },
    { title: 'Enquiry No', dataIndex: 'enquiryNo', width: 95,
      render: (v, r) => <a onClick={() => open(r.enquiryId)} title={v}>{shortNo(v)}</a> },
    { title: 'Date', dataIndex: 'createdAt', width: 95, render: fmtShort },
    { title: 'Student', dataIndex: 'studentName' },
    { title: 'Contact', dataIndex: 'contactName',
      render: (v, r) => <>{v}{r.primaryContact && <Text type="secondary"> ({r.primaryContact})</Text>}</> },
    { title: 'Mobile', dataIndex: 'contactMobile', width: 110 },
    { title: 'Grade', dataIndex: 'className', width: 100 },
    { title: 'DOB', dataIndex: 'dateOfBirth', width: 95, render: fmtShort },
    { title: 'Age', dataIndex: 'age', width: 80,
      render: (v, r) => v ? <span title={r.ageAsOn ? `as on ${fmtShort(r.ageAsOn)}` : ''}>{v}</span> : '' },
    { title: 'Status', dataIndex: 'status', width: 105, render: v => <Tag color={STATUS_COLOR[v]}>{v}</Tag> },
  ]

  const exportHeader = ['S.No', 'Enquiry No', 'Date', 'Student', 'Contact', 'Relation', 'Mobile', 'Grade', 'DOB', 'Age', 'Status', 'Attended By']
  const exportRows = () => rows.map((r, i) => [
    i + 1, shortNo(r.enquiryNo), fmtShort(r.createdAt), r.studentName, r.contactName || '', r.primaryContact || '', r.contactMobile || '',
    r.className || '', fmtShort(r.dateOfBirth), r.age || '', r.status, r.attendedBy || '',
  ])
  const titleText = () => `Admission Enquiries · ${range?.[0]?.format('DD-MM-YYYY') || ''} to ${range?.[1]?.format('DD-MM-YYYY') || ''}`

  const copyLink = async () => {
    try { await navigator.clipboard.writeText(publicLink); message.success('Link copied.') }
    catch { message.info(publicLink) }
  }

  const e = detail
  return (
    <Card title="Admission Enquiries"
          extra={<Space>
            <Text type="secondary"><LinkOutlined /> Public form:</Text>
            <a href={publicLink} target="_blank" rel="noreferrer">{publicLink}</a>
            <Button size="small" icon={<CopyOutlined />} onClick={copyLink}>Copy</Button>
          </Space>}>
      <Row gutter={[12, 12]} align="middle" style={{ marginBottom: 12 }} wrap>
        <Col><RangePicker value={range} onChange={setRange} format="DD-MM-YYYY" /></Col>
        <Col>
          <Select style={{ width: 140 }} placeholder="All statuses" allowClear value={status} onChange={v => setStatus(v ?? null)}
                  options={STATUSES.map(s => ({ label: s, value: s }))} />
        </Col>
        <Col>
          <Select style={{ width: 150 }} placeholder="All grades" allowClear value={classId} onChange={v => setClassId(v ?? null)}
                  showSearch optionFilterProp="label"
                  options={classes.map(c => ({ label: c.className, value: c.classId }))} />
        </Col>
        <Col>
          <Input style={{ width: 220 }} placeholder="Name, mobile or enquiry no" allowClear value={search}
                 onChange={ev => setSearch(ev.target.value)} onPressEnter={load} />
        </Col>
        <Col><Button type="primary" icon={<SearchOutlined />} onClick={load} loading={loading}>Load</Button></Col>
        {rows.length > 0 && (
          <Col style={{ marginLeft: 'auto' }}>
            <Space>
              <Button icon={<FilePdfOutlined />} onClick={() => exportPdf({
                schoolName: schoolName || 'School', title: titleText(), columns: exportHeader, rows: exportRows(),
                fileName: `admission_enquiries_${dayjs().format('YYYYMMDD')}.pdf`,
                tableOptions: { styles: { fontSize: 7, cellPadding: 1.5 } },
              })}>PDF</Button>
              <Button icon={<FileExcelOutlined />} onClick={() => exportCsv({
                columns: exportHeader, rows: exportRows(), fileName: `admission_enquiries_${dayjs().format('YYYYMMDD')}.csv`,
              })}>CSV</Button>
            </Space>
          </Col>
        )}
      </Row>

      {loadError && <Alert type="warning" showIcon message={loadError} style={{ marginBottom: 12 }} />}
      {rows.length > 0 && (
        <div style={{ marginBottom: 8 }}>
          {counts.filter(([, n]) => n > 0).map(([s, n]) => <Tag key={s} color={STATUS_COLOR[s]}>{s}: {n}</Tag>)}
        </div>
      )}

      <Table rowKey="enquiryId" size="small" loading={loading} dataSource={rows} columns={columns}
             pagination={{ pageSize: 50, showSizeChanger: false }} scroll={{ x: 'max-content' }}
             onRow={r => ({ onDoubleClick: () => open(r.enquiryId) })}
             locale={{ emptyText: 'No enquiries for these filters.' }} />

      <Drawer open={!!e} onClose={() => setDetail(null)} width={760}
              title={e ? `Enquiry ${e.enquiryNo}` : ''}
              extra={e && <Space>
                <Button icon={<PrinterOutlined />} onClick={print}>Print form</Button>
                {canEdit && <Button type="primary" onClick={save} loading={saving}>Save</Button>}
              </Space>}>
        {e && <>
          <Descriptions size="small" column={2} bordered title="A) Student Details">
            <Descriptions.Item label="Student">{e.studentName}</Descriptions.Item>
            <Descriptions.Item label="Submitted">{fmtDateTime(e.createdAt)}</Descriptions.Item>
            <Descriptions.Item label="Gender">{e.gender}</Descriptions.Item>
            <Descriptions.Item label="Date of Birth">{fmtDate(e.dateOfBirth)}</Descriptions.Item>
            <Descriptions.Item label="Enquiry for">{e.enquiryFor}{e.enquiryForOther ? ` – ${e.enquiryForOther}` : ''}</Descriptions.Item>
            <Descriptions.Item label="Year / Grade">{[e.academicYear, e.className].filter(Boolean).join(' · ')}</Descriptions.Item>
          </Descriptions>
          <Descriptions size="small" column={1} bordered style={{ marginTop: 16 }}
                        title={`Parent / Guardian${e.primaryContact ? ` — main contact: ${e.primaryContact}` : ''}`}>
            {[['Father', e.fatherName, e.fatherMobile, e.fatherEmail],
              ['Mother', e.motherName, e.motherMobile, e.motherEmail],
              ['Guardian', e.guardianName, e.guardianMobile, e.guardianEmail]]
              .filter(([, n, m, em]) => n || m || em)
              .map(([rel, n, m, em]) => (
                <Descriptions.Item key={rel} label={rel === e.primaryContact ? <b>{rel} (main)</b> : rel}>
                  {[n, m, em].filter(Boolean).join(' · ')}
                </Descriptions.Item>
              ))}
          </Descriptions>
          <Descriptions size="small" column={2} bordered title="B) Address" style={{ marginTop: 16 }}>
            <Descriptions.Item label="Address" span={2}>{e.address}</Descriptions.Item>
            <Descriptions.Item label="Area">{e.area}</Descriptions.Item>
            <Descriptions.Item label="City">{e.city}</Descriptions.Item>
            <Descriptions.Item label="State">{e.state}</Descriptions.Item>
            <Descriptions.Item label="Pin / Country">{[e.pinCode, e.country].filter(Boolean).join(' · ')}</Descriptions.Item>
          </Descriptions>
          <Descriptions size="small" column={2} bordered title="C) Present School" style={{ marginTop: 16 }}>
            <Descriptions.Item label="School">{e.presentSchool}</Descriptions.Item>
            <Descriptions.Item label="Grade">{e.presentGrade}</Descriptions.Item>
            <Descriptions.Item label="Board">{e.presentBoard}{e.presentBoardOther ? ` – ${e.presentBoardOther}` : ''}</Descriptions.Item>
            <Descriptions.Item label="City">{e.presentSchoolCity}</Descriptions.Item>
          </Descriptions>
          <Descriptions size="small" column={1} bordered title="D) How did they hear about us" style={{ marginTop: 16 }}>
            <Descriptions.Item label="Sources">
              {e.sources}
              {e.employeeReference ? ` · Employee: ${e.employeeReference}` : ''}
              {e.sourceOther ? ` · Other: ${e.sourceOther}` : ''}
            </Descriptions.Item>
          </Descriptions>
          <div style={{ marginTop: 16 }}>
            <Text strong>E) Siblings ({e.siblingCount || 'Nil'})</Text>
            {e.siblings?.length > 0 && (
              <Table size="small" rowKey="siblingId" pagination={false} style={{ marginTop: 8 }} dataSource={e.siblings}
                     columns={[
                       { title: 'Name', dataIndex: 'fullName' },
                       { title: 'Grade', dataIndex: 'grade', width: 120 },
                       { title: 'Gender', dataIndex: 'gender', width: 80 },
                       { title: 'DOB', dataIndex: 'dateOfBirth', width: 100, render: fmtDate },
                       { title: 'Current School', dataIndex: 'currentSchool', render: v => v || 'This school' },
                     ]} />
            )}
          </div>

          <div style={{ background: '#333', color: '#fff', padding: '6px 12px', borderRadius: 4, margin: '24px 0 12px', fontStyle: 'italic' }}>
            Enquiry Progress (For office use only)
          </div>
          <Form form={form} layout="vertical" disabled={!canEdit}>
            <Row gutter={16}>
              <Col span={12}>
                <Form.Item name="status" label="Status" rules={[{ required: true }]}>
                  <Select options={STATUSES.map(s => ({ label: s, value: s }))} />
                </Form.Item>
              </Col>
              <Col span={12}>
                <Form.Item name="registered" label="Registration">
                  <Radio.Group options={[{ label: 'Yes', value: true }, { label: 'No', value: false }]} />
                </Form.Item>
              </Col>
              <Col span={12}>
                <Form.Item name="enquiryDate" label="Date of Enquiry"><DatePicker format="DD-MM-YYYY" style={{ width: '100%' }} /></Form.Item>
              </Col>
              <Col span={12}>
                <Form.Item noStyle shouldUpdate={(a, b) => a.registered !== b.registered}>
                  {({ getFieldValue }) => (
                    <Form.Item name="registrationNo" label="Registration No." rules={[{ max: 50 }]}>
                      <Input maxLength={50} disabled={!canEdit || getFieldValue('registered') !== true} />
                    </Form.Item>
                  )}
                </Form.Item>
              </Col>
              <Col span={12}>
                <Form.Item name="attendedBy" label="Attended by" rules={[{ max: 100 }]}><Input maxLength={100} /></Form.Item>
              </Col>
              <Col span={12}>
                <Form.Item name="assessmentDate" label="Date of Assessment"><DatePicker format="DD-MM-YYYY" style={{ width: '100%' }} /></Form.Item>
              </Col>
              <Col span={12}>
                <Form.Item name="counselorRemarks" label="Counselor Remarks" rules={[{ max: 1000 }]}><Input.TextArea rows={3} maxLength={1000} /></Form.Item>
              </Col>
              <Col span={12}>
                <Form.Item name="assessmentAttendedBy" label="Assessment attended by" rules={[{ max: 100 }]}><Input maxLength={100} /></Form.Item>
                <Form.Item name="principalRemarks" label="Principal Remarks" rules={[{ max: 1000 }]}><Input.TextArea rows={3} maxLength={1000} /></Form.Item>
              </Col>
            </Row>
          </Form>
          <Text type="secondary" style={{ fontSize: 12 }}>
            {e.updatedBy && <>Last updated by {e.updatedBy} on {fmtDateTime(e.updatedAt)}</>}
          </Text>
        </>}
      </Drawer>
    </Card>
  )
}
