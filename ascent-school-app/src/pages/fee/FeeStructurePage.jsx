import { useEffect, useState } from 'react'
import {
  Card, Form, Select, Button, Table, InputNumber, Typography,
  Alert, Row, Col, App as AntApp, Radio, Tag,
} from 'antd'
import { SaveOutlined, SearchOutlined } from '@ant-design/icons'
import api, { apiError } from '../../api/axiosInstance'

const { Text } = Typography

// Fee structures are entered per admission type (New / Old). "All / Not Set" rows (no admission
// type — charged to EVERY student on top of their New/Old rows) can no longer be created here; the
// option only appears for a class that still has such rows, so that old data stays editable.
const ADMISSION_TYPE_OPTIONS = [
  { value: 'New', label: 'New Students' },
  { value: 'Old', label: 'Old Students' },
]
const ALL_NOT_SET_OPTION = { value: '', label: 'All / Not Set (existing data)' }
const sliceLabel = (s) => (s ? s : 'All / Not Set')

export default function FeeStructurePage() {
  const { message } = AntApp.useApp()

  // Lookups
  const [academicYears,  setAcademicYears]  = useState([])
  const [classes,        setClasses]        = useState([])
  const [feeCategories,  setFeeCategories]  = useState([])
  const [feeTypes,       setFeeTypes]       = useState([])
  const [terms,          setTerms]          = useState([])
  const [feePeriods,     setFeePeriods]     = useState([])

  // Filter state
  const [filters, setFilters] = useState({
    academicYearId: null,
    classId:        null,
    feeCategoryId:  null,
    admissionType:  'New',
  })

  // Payment type — detected from loaded data or set by user
  const [paymentType, setPaymentType] = useState('Term')

  // Grid state: "feeTypeId_T_termId" or "feeTypeId_P_periodId" → amount
  const [amountMap, setAmountMap] = useState({})
  const [loaded,    setLoaded]    = useState(false)
  const [loading,   setLoading]   = useState(false)
  const [saving,    setSaving]    = useState(false)
  // Admission-type slices that exist for this class but aren't the selected one (shown as a warning)
  const [otherSlices, setOtherSlices] = useState([])
  // Admission-type values found in data that aren't New/Old (e.g. migrated legacy codes)
  const [extraTypes,  setExtraTypes]  = useState([])
  // True when the loaded class/category/year still has "All / Not Set" rows
  const [hasUnscoped, setHasUnscoped] = useState(false)

  // Class / category / year changed: the slices found for the previous selection no longer apply.
  function resetSelection(patch) {
    setFilters((f) => ({
      ...f, ...patch,
      admissionType: f.admissionType === '' ? 'New' : f.admissionType,
    }))
    setLoaded(false)
    setAmountMap({})
    setOtherSlices([])
    setHasUnscoped(false)
  }

  useEffect(() => {
    Promise.all([
      api.get('/school/master/academic-years?activeOnly=true'),
      api.get('/school/master/classes'),
      api.get('/school/master/fee-categories'),
      api.get('/school/master/fee-types'),
    ]).then(([yr, cl, fc, ft]) => {
      const years = yr.data?.data || []
      setAcademicYears(years)
      setClasses(cl.data?.data || [])
      setFeeCategories(fc.data?.data || [])
      setFeeTypes(ft.data?.data || [])
      const current = years.find(y => y.isCurrent)
      if (current) {
        setFilters(f => ({ ...f, academicYearId: current.academicYearId }))
        loadTerms(current.academicYearId)
        loadFeePeriods(current.academicYearId)
      }
    }).catch(() => {})
  }, [])

  // Load terms and fee periods when academic year changes
  async function loadTerms(yearId) {
    if (!yearId) { setTerms([]); return }
    try {
      const res = await api.get(`/school/master/terms?academicYearId=${yearId}`)
      setTerms(res.data?.data || [])
    } catch {
      setTerms([])
    }
  }

  async function loadFeePeriods(yearId) {
    if (!yearId) { setFeePeriods([]); return }
    try {
      const res = await api.get(`/school/master/fee-periods?academicYearId=${yearId}`)
      setFeePeriods(res.data?.data || [])
    } catch {
      setFeePeriods([])
    }
  }

  function onYearChange(val) {
    resetSelection({ academicYearId: val })
    loadTerms(val)
    loadFeePeriods(val)
  }

  // `override` lets "switch to admission type X" load immediately, before the state update lands.
  const loadStructure = async (override = {}) => {
    const { academicYearId, classId, feeCategoryId, admissionType } = { ...filters, ...override }
    if (!academicYearId || !classId || !feeCategoryId) {
      message.warning('Select academic year, class and fee category first.')
      return
    }
    setLoading(true)
    setLoaded(false)
    try {
      // Always fetch every admission-type slice (no admissionType = all), then show only the selected
      // one — Save replaces exactly that slice. Knowing the other slices lets us warn about them and
      // offer "All / Not Set" only when such rows actually exist.
      const params = new URLSearchParams({ classId, feeCategoryId, academicYearId })
      const res  = await api.get(`/school/fees/structure?${params}`)
      const all  = res.data?.data || []

      const sliceOf = (i) => (i.admissionType || '').trim()
      const slices  = [...new Set(all.map(sliceOf))]
      const items   = all.filter((i) => sliceOf(i) === (admissionType || ''))
      setHasUnscoped(slices.includes(''))
      setOtherSlices(slices.filter((s) => s !== (admissionType || '')))
      setExtraTypes((prev) => [...new Set([...prev, ...slices.filter(Boolean)])]
        .filter((v) => !ADMISSION_TYPE_OPTIONS.some((o) => o.value === v)))

      // Detect payment type from loaded data
      const detectedType = items.find((i) => i.paymentType === 'Monthly')
        ? 'Monthly' : 'Term'
      setPaymentType(detectedType)

      // Build amount map
      const map = {}
      items.forEach((item) => {
        const key = item.feePeriodId
          ? `${item.feeTypeId}_P_${item.feePeriodId}`
          : `${item.feeTypeId}_T_${item.termId ?? 0}`
        map[key] = item.amount
      })
      setAmountMap(map)
      setLoaded(true)
    } catch (e) {
      message.error(apiError(e, 'Failed to load fee structure.'))
    } finally {
      setLoading(false)
    }
  }

  function handleAmountChange(feeTypeId, colKey, value) {
    const key = `${feeTypeId}_${colKey}`
    setAmountMap((prev) => ({ ...prev, [key]: value || 0 }))
  }

  function onPaymentTypeChange(val) {
    setPaymentType(val)
    // Reset amounts when switching type to avoid stale data confusion
    setAmountMap({})
  }

  const handleSave = async () => {
    const { academicYearId, classId, feeCategoryId, admissionType } = filters

    const items = []
    for (const [key, amount] of Object.entries(amountMap)) {
      if ((amount || 0) <= 0) continue
      // key format: "feeTypeId_T_termId" or "feeTypeId_P_periodId"
      const parts     = key.split('_')
      const feeTypeId = Number(parts[0])
      const kind      = parts[1]      // 'T' or 'P'
      const colId     = Number(parts[2])

      items.push({
        FeeTypeId:     feeTypeId,
        TermId:        kind === 'T' && colId !== 0 ? colId : null,
        FeePeriodId:   kind === 'P' ? colId : null,
        PaymentType:   paymentType,
        AdmissionType: admissionType || null,
        Amount:        amount,
      })
    }

    setSaving(true)
    try {
      await api.post('/school/fees/structure', {
        ClassId:        classId,
        FeeCategoryId:  feeCategoryId,
        AcademicYearId: academicYearId,
        AdmissionType:  admissionType || null,
        PaymentType:    paymentType,
        Items:          items,
      })
      message.success('Fee structure saved.')
      // Re-read from the server so the grid shows exactly what is stored now.
      await loadStructure()
    } catch (e) {
      message.error(apiError(e, 'Failed to save fee structure.'))
    } finally {
      setSaving(false)
    }
  }

  // Columns based on payment type
  const activeFeeTypes = feeTypes
    .filter((f) => f.status !== 'Inactive')
    .sort((a, b) => (a.sequenceNo ?? 999) - (b.sequenceNo ?? 999))

  const periodColumns = paymentType === 'Monthly'
    ? feePeriods
        .filter((p) => p.status !== 'Inactive')
        .sort((a, b) => {
          if (a.yearNo !== b.yearNo) return a.yearNo - b.yearNo
          return a.monthNo - b.monthNo
        })
    : null

  const termColumns = paymentType === 'Term'
    ? terms
        .filter((t) => t.status !== 'Inactive')
        .sort((a, b) => (a.orderNo ?? 999) - (b.orderNo ?? 999))
    : null

  const buildColumns = () => {
    const base = [{
      title:     'Fee Type',
      dataIndex: 'feeTypeName',
      key:       'feeTypeName',
      width:     180,
      fixed:     'left',
      render:    (v) => <Text strong>{v}</Text>,
    }]

    if (paymentType === 'Term') {
      const tCols = (termColumns || []).map((term) => ({
        title: term.termName,
        key:   `term_${term.termId}`,
        width: 130,
        render: (_, row) => (
          <InputNumber
            style={{ width: '100%' }}
            min={0}
            precision={2}
            value={amountMap[`${row.feeTypeId}_T_${term.termId}`] ?? 0}
            onChange={(v) => handleAmountChange(row.feeTypeId, `T_${term.termId}`, v)}
            disabled={!loaded}
          />
        ),
      }))
      // Legacy no-term column
      tCols.push({
        title: '(No Term)',
        key:   'term_none',
        width: 130,
        render: (_, row) => (
          <InputNumber
            style={{ width: '100%' }}
            min={0}
            precision={2}
            value={amountMap[`${row.feeTypeId}_T_0`] ?? 0}
            onChange={(v) => handleAmountChange(row.feeTypeId, 'T_0', v)}
            disabled={!loaded}
          />
        ),
      })
      return [...base, ...tCols]
    }

    // Monthly
    const pCols = (periodColumns || []).map((period) => ({
      title: period.periodLabel,
      key:   `period_${period.feePeriodId}`,
      width: 130,
      render: (_, row) => (
        <InputNumber
          style={{ width: '100%' }}
          min={0}
          precision={2}
          value={amountMap[`${row.feeTypeId}_P_${period.feePeriodId}`] ?? 0}
          onChange={(v) => handleAmountChange(row.feeTypeId, `P_${period.feePeriodId}`, v)}
          disabled={!loaded}
        />
      ),
    }))

    if (pCols.length === 0) {
      pCols.push({
        title: 'No periods defined',
        key:   'no_periods',
        render: () => <Text type="secondary">Add Fee Periods in Master Data first</Text>,
      })
    }
    return [...base, ...pCols]
  }

  return (
    <Card title="Fee Structure Setup">
      {/* Filters */}
      <Row gutter={[12, 12]} style={{ marginBottom: 16 }} align="middle">
        <Col flex="200px">
          <Select
            style={{ width: '100%' }}
            placeholder="Academic Year"
            options={academicYears.map((y) => ({ value: y.academicYearId, label: y.academicYear }))}
            value={filters.academicYearId}
            onChange={onYearChange}
          />
        </Col>
        <Col flex="200px">
          <Select
            style={{ width: '100%' }}
            placeholder="Class"
            options={classes.map((c) => ({ value: c.classId, label: c.className }))}
            value={filters.classId}
            onChange={(v) => resetSelection({ classId: v })}
          />
        </Col>
        <Col flex="200px">
          <Select
            style={{ width: '100%' }}
            placeholder="Fee Category"
            options={feeCategories.map((c) => ({ value: c.feeCategoryId, label: c.categoryName }))}
            value={filters.feeCategoryId}
            onChange={(v) => resetSelection({ feeCategoryId: v })}
          />
        </Col>
        <Col flex="160px">
          <Select
            style={{ width: '100%' }}
            placeholder="Admission Type"
            options={[
              ...ADMISSION_TYPE_OPTIONS,
              ...extraTypes.map((v) => ({ value: v, label: `${v} (from old data)` })),
              ...(hasUnscoped || filters.admissionType === '' ? [ALL_NOT_SET_OPTION] : []),
            ]}
            value={filters.admissionType}
            onChange={(v) => { setFilters((f) => ({ ...f, admissionType: v })); setLoaded(false); setAmountMap({}); setOtherSlices([]) }}
          />
        </Col>
        <Col>
          <Button icon={<SearchOutlined />} onClick={() => loadStructure()} loading={loading}>
            Load
          </Button>
        </Col>
      </Row>

      {loaded && (
        <Row style={{ marginBottom: 12 }} align="middle" gutter={16}>
          <Col>
            <Text strong>Payment Type:</Text>
          </Col>
          <Col>
            <Radio.Group
              value={paymentType}
              onChange={(e) => onPaymentTypeChange(e.target.value)}
              optionType="button"
              buttonStyle="solid"
              size="small"
            >
              <Radio.Button value="Term">Term</Radio.Button>
              <Radio.Button value="Monthly">Monthly</Radio.Button>
            </Radio.Group>
          </Col>
          {paymentType === 'Monthly' && feePeriods.length === 0 && (
            <Col>
              <Tag color="warning">No fee periods defined for this year — add them in Master Data → Fee Periods</Tag>
            </Col>
          )}
        </Row>
      )}

      {!loaded && (
        <Alert
          message="Select academic year, class, fee category and admission type, then click Load."
          type="info"
          showIcon
          style={{ marginBottom: 16 }}
        />
      )}

      {loaded && hasUnscoped && otherSlices.length > 0 && (
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 12 }}
          message={filters.admissionType === ''
            ? `This class also has fee amounts saved for admission type: ${otherSlices.map(sliceLabel).join(', ')}`
            : 'This class also has fee amounts saved under “All / Not Set”'}
          description={
            <>
              <div>
                Those amounts are not shown in this grid and are not changed by saving it. To edit them, switch
                to that admission type:{' '}
                {otherSlices.map((s) => (
                  <Button key={s} size="small" style={{ marginRight: 6 }}
                          onClick={() => { setFilters((f) => ({ ...f, admissionType: s })); loadStructure({ admissionType: s }) }}>
                    {sliceLabel(s)}
                  </Button>
                ))}
              </div>
              <div style={{ marginTop: 6 }}>
                Amounts saved here under “All / Not Set” are charged to <b>every</b> student in addition to their
                admission-type amounts — a fee entered in both places is charged twice.
              </div>
            </>
          }
        />
      )}

      {loaded && (
        <>
          <Table
            rowKey="feeTypeId"
            dataSource={activeFeeTypes}
            columns={buildColumns()}
            pagination={false}
            size="small"
            bordered
            scroll={{ x: 'max-content', y: 'calc(100vh - 320px)' }}
          />
          <div style={{ marginTop: 16, textAlign: 'right' }}>
            <Button type="primary" icon={<SaveOutlined />} onClick={handleSave} loading={saving}>
              Save Fee Structure
            </Button>
          </div>
        </>
      )}
    </Card>
  )
}
