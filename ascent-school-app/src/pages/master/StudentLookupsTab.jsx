import { useEffect, useState } from 'react'
import { Table, Button, Modal, Form, Input, InputNumber, Select, Tag, Segmented, Alert, Space, App as AntApp } from 'antd'
import { PlusOutlined, EditOutlined } from '@ant-design/icons'
import api, { apiError } from '../../api/axiosInstance'
import { useAuthStore } from '../../store/authStore'
import { P } from '../../config/permissions'

// Category → label + max length (matches the students column width).
const CATEGORIES = [
  { value: 'Nationality', label: 'Nationality', max: 10 },
  { value: 'Religion',    label: 'Religion',    max: 20 },
  { value: 'CasteCode',   label: 'Caste Code',  max: 10 },
]

/**
 * Master Data → Student Lookups: the school's own dropdown values for the student form.
 * Values are deactivated, never deleted. Renaming a value doesn't change students already
 * saved with the old text — the student form keeps showing their saved value.
 */
export default function StudentLookupsTab() {
  const { message } = AntApp.useApp()
  const canManage   = useAuthStore((s) => s.hasPermission(P.MASTER_MANAGE))

  const [category,  setCategory]  = useState('Nationality')
  const [items,     setItems]     = useState([])
  const [available, setAvailable] = useState(true)
  const [loading,   setLoading]   = useState(false)
  const [open,      setOpen]      = useState(false)
  const [editing,   setEditing]   = useState(null)
  const [saving,    setSaving]    = useState(false)
  const [form] = Form.useForm()

  const cat = CATEGORIES.find((c) => c.value === category)

  const load = async (c = category) => {
    setLoading(true)
    try {
      const res = await api.get(`/school/student-lookups?category=${c}`)
      setItems(res.data?.data?.items || [])
      setAvailable(res.data?.data?.available !== false)
    } catch (e) {
      message.error(apiError(e, 'Failed to load values.'))
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => { load(category) }, [category]) // eslint-disable-line react-hooks/exhaustive-deps

  const openCreate = () => {
    setEditing(null)
    form.resetFields()
    form.setFieldsValue({ status: 'Active' })
    setOpen(true)
  }

  const openEdit = (r) => {
    setEditing(r)
    form.setFieldsValue({ value: r.value, displayOrder: r.displayOrder, status: r.status })
    setOpen(true)
  }

  const handleSave = async () => {
    const v = await form.validateFields()
    setSaving(true)
    try {
      const body = { Category: category, Value: v.value.trim(), DisplayOrder: v.displayOrder ?? null, Status: v.status }
      const res = editing
        ? await api.put(`/school/student-lookups/${editing.lookupId}`, body)
        : await api.post('/school/student-lookups', body)
      setItems(res.data?.data || [])
      setOpen(false)
      message.success(editing ? 'Value updated.' : 'Value added.')
    } catch (e) {
      message.error(apiError(e, 'Failed to save value.'))
    } finally {
      setSaving(false)
    }
  }

  const columns = [
    { title: 'Order', dataIndex: 'displayOrder', width: 80 },
    { title: 'Value', dataIndex: 'value' },
    { title: 'Status', dataIndex: 'status', width: 100,
      render: (v) => <Tag color={v === 'Active' ? 'green' : 'default'}>{v}</Tag> },
    ...(canManage && available ? [{
      title: '', key: 'actions', width: 90,
      render: (_, r) => <Button size="small" icon={<EditOutlined />} onClick={() => openEdit(r)}>Edit</Button>,
    }] : []),
  ]

  return (
    <>
      <Space direction="vertical" style={{ width: '100%', marginBottom: 16 }}>
        <Alert type="info" showIcon
          message="These are the choices in the student form's Nationality, Religion and Caste Code dropdowns."
          description="Renaming or deactivating a value doesn't change students already saved — their saved value still shows on their form." />
        {!available && (
          <Alert type="warning" showIcon
            message="The standard lists are shown, but they can't be edited yet."
            description="Run Database/student_lookup_values_migration.sql on this school's database." />
        )}
        <Space wrap>
          <Segmented value={category} onChange={setCategory} options={CATEGORIES.map(({ value, label }) => ({ value, label }))} />
          {canManage && available && (
            <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>Add {cat.label}</Button>
          )}
        </Space>
      </Space>

      <Table rowKey={(r) => r.lookupId || r.value} dataSource={items} columns={columns}
             loading={loading} size="small" pagination={false} />

      <Modal title={`${editing ? 'Edit' : 'Add'} ${cat.label}`} open={open} onOk={handleSave}
             onCancel={() => setOpen(false)} confirmLoading={saving} destroyOnHidden>
        <Form form={form} layout="vertical" style={{ marginTop: 16 }}>
          <Form.Item name="value" label="Value"
            rules={[{ required: true, whitespace: true, message: 'Enter a value' },
                    { max: cat.max, message: `At most ${cat.max} characters (the student field holds ${cat.max})` }]}
            extra={editing ? 'Students already saved with the old text keep it.' : null}>
            <Input maxLength={cat.max} showCount />
          </Form.Item>
          <Form.Item name="displayOrder" label="Order" extra="Lower numbers appear first. Leave blank to add at the end.">
            <InputNumber min={0} max={9999} style={{ width: 140 }} />
          </Form.Item>
          <Form.Item name="status" label="Status">
            <Select options={[{ value: 'Active', label: 'Active' }, { value: 'Inactive', label: 'Inactive (hidden from the form)' }]} />
          </Form.Item>
        </Form>
      </Modal>
    </>
  )
}
