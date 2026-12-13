import { useEffect, useState } from 'react'
import { Table, Button, Modal, Form, Input, Select, Space, Tag, Popconfirm, Alert, DatePicker, App as AntApp } from 'antd'
import { PlusOutlined, EditOutlined, ReadOutlined, CheckCircleOutlined } from '@ant-design/icons'
import api, { apiError } from '../../api/axiosInstance'
import dayjs from 'dayjs'

// Default "age as on": 2 June of the first 4-digit year in the label (2027-2028 → 02-Jun-2027).
const defaultAgeAsOn = (label) => {
  const m = String(label || '').match(/(19|20)\d{2}/)
  return m ? dayjs(`${m[0]}-06-02`) : null
}

const STATUS_OPTIONS = [
  { value: 'Active',   label: 'Active' },
  { value: 'Inactive', label: 'Inactive' },
]

const FREQ_OPTIONS = [
  { value: 'Monthly',   label: 'Monthly' },
  { value: 'Quarterly', label: 'Quarterly' },
  { value: 'Yearly',    label: 'Yearly' },
]

const MONTHS = [
  'January','February','March','April','May','June',
  'July','August','September','October','November','December',
].map((m) => ({ value: m, label: m }))

export default function AcademicYearsTab() {
  const [rows,    setRows]    = useState([])
  const [loading, setLoading] = useState(false)
  const [open,    setOpen]    = useState(false)
  const [editing, setEditing] = useState(null)
  const [saving,  setSaving]  = useState(false)
  const [settingId, setSettingId] = useState(null)
  const [form] = Form.useForm()
  const { message } = AntApp.useApp()

  const currentYear = rows.find((r) => r.isCurrent)

  // Make a year the school's operating year (Option A). Status Active = open for fees/admissions.
  const setCurrent = async (record) => {
    setSettingId(record.academicYearId)
    try {
      const res = await api.put(`/school/master/academic-years/${record.academicYearId}/set-current`)
      setRows(res.data?.data || [])
      message.success(`${record.academicYear} is now the current academic year. Ask staff to refresh the page (F5).`)
    } catch (e) {
      message.error(apiError(e, 'Failed to set the current academic year.'))
    } finally {
      setSettingId(null)
    }
  }

  const load = async () => {
    setLoading(true)
    try {
      const res = await api.get('/school/master/academic-years')
      setRows(res.data?.data || [])
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => { load() }, [])

  const openCreate = () => {
    setEditing(null)
    form.resetFields()
    form.setFieldsValue({ status: 'Active', newAdmissionsEnabled: 'Y' })
    setOpen(true)
  }

  const openEdit = (record) => {
    setEditing(record)
    form.setFieldsValue({
      academicYear:             record.academicYear,
      startMonth:               record.startMonth,
      endMonth:                 record.endMonth,
      status:                   record.status,
      registrationFeeFrequency: record.registrationFeeFrequency,
      transportFeeFrequency:    record.transportFeeFrequency,
      hostelFeeFrequency:       record.hostelFeeFrequency,
      boardingType:             record.boardingType,
      // Normalise legacy / blank values onto the two dropdown options.
      newAdmissionsEnabled:     record.admissionsOpen ? 'Y' : 'N',
      ageAsOn:                  record.ageAsOn ? dayjs(record.ageAsOn) : null,
    })
    setOpen(true)
  }

  const handleSave = async () => {
    const values = await form.validateFields()
    setSaving(true)
    try {
      const body = {
        AcademicYear:             values.academicYear,
        StartMonth:               values.startMonth,
        EndMonth:                 values.endMonth,
        Status:                   values.status,
        RegistrationFeeFrequency: values.registrationFeeFrequency,
        TransportFeeFrequency:    values.transportFeeFrequency,
        HostelFeeFrequency:       values.hostelFeeFrequency,
        BoardingType:             values.boardingType,
        NewAdmissionsEnabled:     values.newAdmissionsEnabled,
        AgeAsOn:                  values.ageAsOn ? values.ageAsOn.format('YYYY-MM-DD') : null,
      }
      let res
      if (editing) {
        res = await api.put(`/school/master/academic-years/${editing.academicYearId}`, body)
      } else {
        res = await api.post('/school/master/academic-years', body)
      }
      setRows(res.data?.data || [])
      setOpen(false)
    } catch (e) {
      message.error(apiError(e, 'Failed to save academic year.'))
    } finally {
      setSaving(false)
    }
  }

  const columns = [
    {
      title: 'Academic Year', dataIndex: 'academicYear', key: 'academicYear',
      render: (v, r) => (
        <Space size={6}>
          {v}
          {r.isCurrent && <Tag color="green" icon={<CheckCircleOutlined />}>Current</Tag>}
        </Space>
      ),
    },
    { title: 'Start Month',   dataIndex: 'startMonth',   key: 'startMonth' },
    { title: 'End Month',     dataIndex: 'endMonth',     key: 'endMonth' },
    {
      title: 'Age As On', dataIndex: 'ageAsOn', key: 'ageAsOn',
      render: (v) => (v ? dayjs(v).format('DD-MMM-YYYY') : '—'),
    },
    {
      title: 'New Admissions',
      dataIndex: 'newAdmissionsEnabled',
      key: 'newAdmissionsEnabled',
      // admissionsOpen comes from the API (blank / legacy values count as enabled).
      render: (_, r) => r.admissionsOpen ? <Tag color="green">Enabled</Tag> : <Tag>Disabled</Tag>,
    },
    {
      title: 'Status',
      dataIndex: 'status',
      key: 'status',
      render: (v) => <Tag color={v === 'Active' ? 'green' : 'default'}>{v}</Tag>,
    },
    {
      title: 'Actions',
      key: 'actions',
      render: (_, record) => (
        <Space>
          <Button size="small" icon={<EditOutlined />} onClick={() => openEdit(record)}>Edit</Button>
          {!record.isCurrent && record.status === 'Active' && (
            <Popconfirm
              title={`Make ${record.academicYear} the current year?`}
              description={
                <div style={{ maxWidth: 340 }}>
                  Attendance, homework, marks, the dashboard and the parent app will switch to{' '}
                  {record.academicYear}. Do this only when the new year actually starts.
                  {currentYear && <> {currentYear.academicYear} stays Active so its dues can still be collected.</>}
                </div>
              }
              okText="Set as Current"
              onConfirm={() => setCurrent(record)}
            >
              <Button size="small" loading={settingId === record.academicYearId}>Set as Current</Button>
            </Popconfirm>
          )}
        </Space>
      ),
    },
  ]

  return (
    <>
      <div style={{ marginBottom: 16 }}>
        <Space>
          <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>Add Academic Year</Button>
          <Button icon={<ReadOutlined />} href="/help/academic-year.html" target="_blank" rel="noopener">
            Help: next year admissions &amp; fees
          </Button>
        </Space>
      </div>

      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        message={
          <>
            <b>Current</b> is the year the school is running today (attendance, homework, marks, parent app).{' '}
            <b>Active</b> means a year is open for admissions and fee collection — the running year and the
            next year can both be Active. Use <b>Set as Current</b> only when the new year starts.
          </>
        }
      />

      <Table
        rowKey="academicYearId"
        dataSource={rows}
        columns={columns}
        loading={loading}
        size="small"
        pagination={{ pageSize: 10 }}
      />

      <Modal
        title={editing ? 'Edit Academic Year' : 'Add Academic Year'}
        open={open}
        onOk={handleSave}
        onCancel={() => setOpen(false)}
        confirmLoading={saving}
        width={600}
        destroyOnClose
      >
        <Form form={form} layout="vertical" style={{ marginTop: 16 }}
              onValuesChange={(changed) => {
                // Typing the year label fills Age As On with 2 June of its start year,
                // unless the user has already picked a date themselves.
                if ('academicYear' in changed && !form.isFieldTouched('ageAsOn')) {
                  form.setFieldValue('ageAsOn', defaultAgeAsOn(changed.academicYear))
                }
              }}>
          <Form.Item name="academicYear" label="Academic Year" rules={[{ required: true }]}>
            <Input placeholder="e.g. 2024-2025" />
          </Form.Item>

          <Space style={{ width: '100%' }} size="large">
            <Form.Item name="startMonth" label="Start Month" style={{ flex: 1 }}>
              <Select options={MONTHS} placeholder="Select month" style={{ width: 180 }} />
            </Form.Item>
            <Form.Item name="endMonth" label="End Month" style={{ flex: 1 }}>
              <Select options={MONTHS} placeholder="Select month" style={{ width: 180 }} />
            </Form.Item>
          </Space>

          <Space style={{ width: '100%' }} size="large">
            <Form.Item name="registrationFeeFrequency" label="Registration Fee Frequency" style={{ flex: 1 }}>
              <Select options={FREQ_OPTIONS} placeholder="Select" style={{ width: 180 }} allowClear />
            </Form.Item>
            <Form.Item name="transportFeeFrequency" label="Transport Fee Frequency" style={{ flex: 1 }}>
              <Select options={FREQ_OPTIONS} placeholder="Select" style={{ width: 180 }} allowClear />
            </Form.Item>
          </Space>

          <Space style={{ width: '100%' }} size="large">
            <Form.Item name="hostelFeeFrequency" label="Hostel Fee Frequency" style={{ flex: 1 }}>
              <Select options={FREQ_OPTIONS} placeholder="Select" style={{ width: 180 }} allowClear />
            </Form.Item>
            <Form.Item name="boardingType" label="Boarding Type" style={{ flex: 1 }}>
              <Input style={{ width: 180 }} placeholder="Day / Residential" />
            </Form.Item>
          </Space>

          <Space style={{ width: '100%' }} size="large">
            <Form.Item
              name="newAdmissionsEnabled" label="New Admissions" style={{ flex: 1 }}
              extra="Enabled = new students can be registered into this year."
            >
              <Select style={{ width: 150 }} options={[{ value: 'Y', label: 'Enabled' }, { value: 'N', label: 'Disabled' }]} />
            </Form.Item>
            <Form.Item
              name="status" label="Status" style={{ flex: 1 }}
              extra={editing?.isCurrent ? 'The current year must stay Active.' : undefined}
            >
              <Select style={{ width: 150 }} options={STATUS_OPTIONS} disabled={!!editing?.isCurrent} />
            </Form.Item>
          </Space>

          <Form.Item
            name="ageAsOn" label="Age As On"
            extra="Children's age is counted on this date (Admission Enquiries). Usually 2 June of the start year."
          >
            <DatePicker format="DD-MM-YYYY" style={{ width: 180 }} />
          </Form.Item>
        </Form>
      </Modal>
    </>
  )
}
