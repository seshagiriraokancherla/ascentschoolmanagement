import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import {
  Card, Table, Button, Modal, Form, Input, Switch, Select, Radio, Alert, Tag, Space,
  Popconfirm, Typography, Tooltip, App as AntApp,
} from 'antd'
import {
  PlusOutlined, EditOutlined, DeleteOutlined, SaveOutlined, ReloadOutlined, BranchesOutlined,
} from '@ant-design/icons'
import api, { apiError } from '../../api/axiosInstance'

const { Text, Paragraph } = Typography

// Razorpay Route — split settlement to linked accounts (Phase 156).
// Shown under Payment Gateway settings when the active gateway is Razorpay.
// A school with no linked accounts is unaffected — payments settle to its main account as before.

const CATEGORY_OPTIONS = [
  { value: 'FeeType',   label: 'Fee type' },
  { value: 'Transport', label: 'Transport (bus)' },
  { value: 'Hostel',    label: 'Hostel' },
]

const STATUS_COLOR = { Sent: 'blue', Pending: 'gold', Processing: 'gold', Done: 'green', Failed: 'red' }

const rupees = (paise) => `₹${(Number(paise || 0) / 100).toLocaleString('en-IN', { minimumFractionDigits: 2 })}`

const isActiveStatus = (s) => !s || ['active', 'y', 'a'].includes(String(s).toLowerCase())

export default function RouteSplitCard() {
  const { message } = AntApp.useApp()
  const [acctForm]  = Form.useForm()
  const keySeq      = useRef(0)

  const [loading,   setLoading]   = useState(true)
  const [settings,  setSettings]  = useState(null)
  const [classes,   setClasses]   = useState([])
  const [rules,     setRules]     = useState([])     // editable copy (each has a local `key`)
  const [rulesDirty, setRulesDirty] = useState(false)
  const [savingRules, setSavingRules] = useState(false)

  const [acctModal, setAcctModal] = useState(null)   // null | { id } (id 0 = new)
  const [savingAcct, setSavingAcct] = useState(false)

  const [bearer,   setBearer]   = useState('Parent')
  const [deductId, setDeductId] = useState(null)
  const [savingCharges, setSavingCharges] = useState(false)

  const [transfers, setTransfers] = useState([])
  const [retrying,  setRetrying]  = useState(null)

  const withKeys = (list) => (list || []).map((r) => ({ ...r, classIds: r.classIds || [], key: ++keySeq.current }))

  // Unsaved rule edits must survive the reload that follows saving an account / the charges setting.
  const rulesDirtyRef = useRef(false)
  useEffect(() => { rulesDirtyRef.current = rulesDirty }, [rulesDirty])

  const load = useCallback(async (keepUnsavedRules = false) => {
    setLoading(true)
    try {
      const [s, c, t] = await Promise.all([
        api.get('/school/fees/route-settings'),
        api.get('/school/master/classes').catch(() => ({ data: { data: [] } })),
        api.get('/school/fees/route-transfers').catch(() => ({ data: { data: [] } })),
      ])
      const data = s.data?.data
      setSettings(data)
      if (!(keepUnsavedRules && rulesDirtyRef.current)) {
        setRules(withKeys(data?.rules))
        setRulesDirty(false)
      }
      setBearer(data?.chargesBorneBy || 'Parent')
      setDeductId(data?.deductAccountId ?? null)
      setClasses(c.data?.data || [])
      setTransfers(t.data?.data || [])
    } catch (e) {
      message.error(apiError(e, 'Failed to load split settlement settings.'))
    } finally {
      setLoading(false)
    }
  }, [message])

  useEffect(() => { load() }, [load])

  const accounts       = settings?.accounts || []
  const activeAccounts = accounts.filter((a) => a.isActive)
  const accountOptions = accounts.map((a) => ({
    value: a.routeAccountId,
    label: `${a.accountName}${a.bankAccountNo ? ` (…${a.bankAccountNo.slice(-4)})` : ''}${a.isActive ? '' : ' — inactive'}`,
  }))

  const classOptions = useMemo(() => {
    const used = new Set(rules.flatMap((r) => r.classIds))
    return classes
      .filter((c) => isActiveStatus(c.status) || used.has(c.classId))
      .map((c) => ({ value: c.classId, label: c.className }))
  }, [classes, rules])

  const feeTypeOptions = (settings?.feeTypeNames || []).map((n) => ({ value: n, label: n }))

  // ── Linked accounts ────────────────────────────────────────────────

  const openAccount = (a) => {
    setAcctModal({ id: a?.routeAccountId || 0 })
    acctForm.setFieldsValue({
      accountName:       a?.accountName || '',
      razorpayAccountId: a?.razorpayAccountId || '',
      bankAccountNo:     a?.bankAccountNo || '',
      isActive:          a ? a.isActive : true,
    })
  }

  const saveAccount = async () => {
    const v = await acctForm.validateFields()
    setSavingAcct(true)
    try {
      const body = {
        AccountName:       v.accountName,
        RazorpayAccountId: v.razorpayAccountId,
        BankAccountNo:     v.bankAccountNo || null,
        IsActive:          v.isActive,
      }
      if (acctModal.id) await api.put(`/school/fees/route-accounts/${acctModal.id}`, body)
      else              await api.post('/school/fees/route-accounts', body)
      message.success(acctModal.id ? 'Linked account updated.' : 'Linked account added.')
      setAcctModal(null)
      await load(true)
    } catch (e) {
      message.error(apiError(e, 'Failed to save linked account.'))
    } finally {
      setSavingAcct(false)
    }
  }

  const deleteAccount = async (id) => {
    try {
      await api.delete(`/school/fees/route-accounts/${id}`)
      message.success('Linked account deleted.')
      await load(true)
    } catch (e) {
      message.error(apiError(e, 'Failed to delete linked account.'))
    }
  }

  const accountColumns = [
    { title: 'Name', dataIndex: 'accountName' },
    { title: 'Razorpay Account Id', dataIndex: 'razorpayAccountId', render: (v) => <Text code copyable>{v}</Text> },
    { title: 'Bank Account No', dataIndex: 'bankAccountNo', render: (v) => v || '—' },
    { title: 'Status', dataIndex: 'isActive', width: 90,
      render: (v) => <Tag color={v ? 'green' : 'default'}>{v ? 'Active' : 'Inactive'}</Tag> },
    { title: 'Rules', dataIndex: 'ruleCount', width: 70 },
    {
      title: '', width: 90,
      render: (_, a) => (
        <Space>
          <Button size="small" icon={<EditOutlined />} onClick={() => openAccount(a)} />
          <Popconfirm title="Delete this linked account?" onConfirm={() => deleteAccount(a.routeAccountId)}>
            <Button size="small" danger icon={<DeleteOutlined />} />
          </Popconfirm>
        </Space>
      ),
    },
  ]

  // ── Rules ──────────────────────────────────────────────────────────

  const updateRule = (key, patch) => {
    setRules((prev) => prev.map((r) => (r.key === key ? { ...r, ...patch } : r)))
    setRulesDirty(true)
  }

  const addRule = () => {
    setRules((prev) => [...prev, {
      key: ++keySeq.current, routeRuleId: 0, category: 'FeeType', feeTypeName: null,
      classIds: [], routeAccountId: activeAccounts[0]?.routeAccountId ?? null,
    }])
    setRulesDirty(true)
  }

  const removeRule = (key) => {
    setRules((prev) => prev.filter((r) => r.key !== key))
    setRulesDirty(true)
  }

  const saveRules = async () => {
    if (rules.some((r) => !r.routeAccountId)) {
      message.warning('Choose a linked account for every rule.')
      return
    }
    setSavingRules(true)
    try {
      const res = await api.put('/school/fees/route-rules', {
        Rules: rules.map((r) => ({
          Category:       r.category,
          FeeTypeName:    r.category === 'FeeType' ? (r.feeTypeName || null) : null,
          RouteAccountId: r.routeAccountId,
          ClassIds:       r.classIds,
        })),
      })
      const data = res.data?.data
      setSettings(data)
      setRules(withKeys(data?.rules))
      setRulesDirty(false)
      message.success('Split rules saved.')
    } catch (e) {
      message.error(apiError(e, 'Failed to save split rules.'))
    } finally {
      setSavingRules(false)
    }
  }

  const ruleColumns = [
    {
      title: 'For', width: 150,
      render: (_, r) => (
        <Select style={{ width: '100%' }} value={r.category} options={CATEGORY_OPTIONS}
          onChange={(v) => updateRule(r.key, { category: v, feeTypeName: v === 'FeeType' ? r.feeTypeName : null })} />
      ),
    },
    {
      title: 'Fee type', width: 200,
      render: (_, r) => (
        <Select style={{ width: '100%' }} value={r.feeTypeName || undefined} allowClear showSearch
          disabled={r.category !== 'FeeType'}
          placeholder={r.category === 'FeeType' ? 'Any fee type' : '—'}
          options={feeTypeOptions}
          onChange={(v) => updateRule(r.key, { feeTypeName: v || null })} />
      ),
    },
    {
      title: 'Classes',
      render: (_, r) => (
        <Select mode="multiple" style={{ width: '100%' }} value={r.classIds} allowClear
          placeholder="All classes" options={classOptions} optionFilterProp="label" maxTagCount="responsive"
          onChange={(v) => updateRule(r.key, { classIds: v })} />
      ),
    },
    {
      title: 'Goes to account', width: 230,
      render: (_, r) => (
        <Select style={{ width: '100%' }} value={r.routeAccountId ?? undefined} placeholder="Choose account"
          options={accountOptions} onChange={(v) => updateRule(r.key, { routeAccountId: v })} />
      ),
    },
    {
      title: '', width: 50,
      render: (_, r) => <Button size="small" danger icon={<DeleteOutlined />} onClick={() => removeRule(r.key)} />,
    },
  ]

  // ── Charges ────────────────────────────────────────────────────────

  const saveCharges = async () => {
    if (bearer === 'School' && !deductId) {
      message.warning('Choose the account that absorbs Razorpay charges.')
      return
    }
    setSavingCharges(true)
    try {
      await api.put('/school/fees/route-charges', {
        ChargesBorneBy:  bearer,
        DeductAccountId: bearer === 'School' ? deductId : null,
      })
      message.success('Charges setting saved.')
      await load(true)
    } catch (e) {
      message.error(apiError(e, 'Failed to save charges setting.'))
    } finally {
      setSavingCharges(false)
    }
  }

  // ── Recent splits ──────────────────────────────────────────────────

  const retry = async (gatewayOrderId) => {
    setRetrying(gatewayOrderId)
    try {
      await api.post(`/school/fees/route-transfers/${gatewayOrderId}/retry`)
      message.success('Split transferred.')
    } catch (e) {
      message.error(apiError(e, 'Split failed again.'))
    } finally {
      setRetrying(null)
      load(true)
    }
  }

  const splitText = (planJson) => {
    try {
      const plan = JSON.parse(planJson)
      return (plan.Accounts || plan.accounts || [])
        .map((a) => `${a.Name ?? a.name}: ${rupees(a.AmountPaise ?? a.amountPaise)}`)
        .join(' · ')
    } catch {
      return '—'
    }
  }

  const transferColumns = [
    { title: 'Date', dataIndex: 'createdAt', width: 140, render: (v) => (v ? String(v).replace('T', ' ').slice(0, 16) : '') },
    { title: 'Student', render: (_, t) => `${t.studentName || ''}${t.admissionNo ? ` (${t.admissionNo})` : ''}` },
    { title: 'Amount', dataIndex: 'amount', width: 100, render: (v) => `₹${Number(v || 0).toLocaleString('en-IN')}` },
    {
      title: 'Split', render: (_, t) => (
        <span style={{ fontSize: 12 }}>
          {splitText(t.planJson)}
          {t.unassignedPaise > 0 && <Text type="secondary"> · Main account: {rupees(t.unassignedPaise)}</Text>}
          {t.feePaise != null && <Text type="secondary"> · Charges: {rupees(t.feePaise)}</Text>}
        </span>
      ),
    },
    {
      title: 'Status', width: 110,
      render: (_, t) => (
        <Tooltip title={t.error || (t.mode === 'Order' ? 'Sent inside the Razorpay order; settles automatically.' : '')}>
          <Tag color={STATUS_COLOR[t.status] || 'default'}>{t.status}</Tag>
        </Tooltip>
      ),
    },
    {
      title: '', width: 80,
      render: (_, t) => (t.mode === 'AfterCapture' && (t.status === 'Failed' || t.status === 'Pending') && t.paymentId ? (
        <Button size="small" icon={<ReloadOutlined />} loading={retrying === t.gatewayOrderId}
          onClick={() => retry(t.gatewayOrderId)}>Retry</Button>
      ) : null),
    },
  ]

  // ── Render ─────────────────────────────────────────────────────────

  const title = <span><BranchesOutlined /> Split Settlement (Razorpay Route)</span>

  if (!loading && settings && !settings.available) {
    return (
      <Card title={title} style={{ marginTop: 16 }}>
        <Alert type="warning" showIcon
          message="Not set up on this school's database yet"
          description="Ask the administrator to run Database/gateway_route_migration.sql for this school. Payments keep working normally without it." />
      </Card>
    )
  }

  return (
    <Card title={title} loading={loading} style={{ marginTop: 16 }}>
      <Paragraph type="secondary">
        Use this only if the school&apos;s Razorpay account has <Text strong>linked accounts</Text> (Razorpay
        → Payments → Route → Accounts) and wants fees to settle to different bank accounts. With no linked
        accounts added here, every payment settles to the school&apos;s main Razorpay account as before.
        Parents see and pay one total; the split happens inside Razorpay.
      </Paragraph>

      <Card size="small" type="inner" title="1. Linked accounts"
        extra={<Button size="small" type="primary" icon={<PlusOutlined />} onClick={() => openAccount(null)}>Add Account</Button>}>
        <Table size="small" rowKey="routeAccountId" columns={accountColumns} dataSource={accounts}
          pagination={false} locale={{ emptyText: 'No linked accounts — payments are not split.' }} />
      </Card>

      <Card size="small" type="inner" title="2. Which fee goes to which account" style={{ marginTop: 16 }}>
        <Paragraph type="secondary" style={{ fontSize: 12 }}>
          A fee line goes to the most specific matching rule (fee type + class beats fee type alone).
          Leave <Text strong>Classes</Text> empty for all classes. Anything no rule matches stays in the
          school&apos;s main Razorpay account.
        </Paragraph>
        {settings?.unmappedFeeTypes?.length > 0 && rules.length > 0 && (
          <Alert type="warning" showIcon style={{ marginBottom: 12 }}
            message="Fee types with no rule (paid online, they stay in the main account)"
            description={settings.unmappedFeeTypes.join(', ')} />
        )}
        {rulesDirty && <Alert type="info" showIcon style={{ marginBottom: 12 }} message="Unsaved changes — click Save Rules." />}
        <Table size="small" rowKey="key" columns={ruleColumns} dataSource={rules} pagination={false}
          locale={{ emptyText: accounts.length ? 'No rules yet — click Add Rule.' : 'Add a linked account first.' }} />
        <Space style={{ marginTop: 12 }}>
          <Button icon={<PlusOutlined />} onClick={addRule} disabled={accounts.length === 0}>Add Rule</Button>
          <Button type="primary" icon={<SaveOutlined />} loading={savingRules}
            disabled={!rulesDirty} onClick={saveRules}>Save Rules</Button>
        </Space>
      </Card>

      <Card size="small" type="inner" title="3. Razorpay charges paid by" style={{ marginTop: 16 }}>
        <Space direction="vertical" style={{ width: '100%' }}>
          <Radio.Group value={bearer} onChange={(e) => setBearer(e.target.value)}
            options={[
              { value: 'Parent', label: "Student's parent (charges added at checkout)" },
              { value: 'School', label: 'School' },
            ]} />
          <Text type="secondary" style={{ fontSize: 12 }}>
            {bearer === 'Parent'
              ? 'Each account receives its full fee amount, settled automatically when the payment is captured. Use this when the Razorpay account has the customer (parent) paying the fee.'
              : "Razorpay's actual charges for each payment are deducted from the account below before the split. The split is made right after the receipt is created — make sure the Razorpay webhook is set up, so payments where the parent closes the app are split too."}
          </Text>
          {bearer === 'School' && (
            <Select style={{ width: 320 }} value={deductId ?? undefined} placeholder="Deduct charges from account"
              options={accountOptions} onChange={setDeductId} />
          )}
          <Button type="primary" icon={<SaveOutlined />} loading={savingCharges} onClick={saveCharges}
            disabled={accounts.length === 0}>
            Save Charges Setting
          </Button>
        </Space>
      </Card>

      <Card size="small" type="inner" title="Recent splits" style={{ marginTop: 16 }}
        extra={<Button size="small" icon={<ReloadOutlined />} onClick={load}>Refresh</Button>}>
        <Table size="small" rowKey="routeTransferId" columns={transferColumns} dataSource={transfers}
          pagination={{ pageSize: 10 }} locale={{ emptyText: 'No split payments yet.' }} scroll={{ x: 'max-content' }} />
      </Card>

      <Modal
        open={!!acctModal}
        title={acctModal?.id ? 'Edit Linked Account' : 'Add Linked Account'}
        onCancel={() => setAcctModal(null)}
        onOk={saveAccount}
        confirmLoading={savingAcct}
        okText="Save"
        destroyOnHidden
      >
        <Form form={acctForm} layout="vertical">
          <Form.Item name="accountName" label="Name" rules={[{ required: true, message: 'Enter a name.' }]}
            extra="For your reference, e.g. Tuition 6th–10th">
            <Input maxLength={100} />
          </Form.Item>
          <Form.Item name="razorpayAccountId" label="Razorpay Account Id"
            rules={[
              { required: true, message: 'Enter the Razorpay account id.' },
              { pattern: /^acc_[A-Za-z0-9]{6,30}$/, message: 'Must look like acc_XXXXXXXXXXXXXX' },
            ]}
            extra="Razorpay → Payments → Route → Accounts. Test mode and live mode have different ids.">
            <Input placeholder="acc_XXXXXXXXXXXXXX" />
          </Form.Item>
          <Form.Item name="bankAccountNo" label="Bank Account No (reference only)">
            <Input maxLength={30} />
          </Form.Item>
          <Form.Item name="isActive" label="Active" valuePropName="checked">
            <Switch />
          </Form.Item>
        </Form>
      </Modal>
    </Card>
  )
}
