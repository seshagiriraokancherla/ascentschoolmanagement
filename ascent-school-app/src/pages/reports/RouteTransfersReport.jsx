import { useEffect, useMemo, useState } from 'react'
import { Table, Select, Button, Space, Row, Col, Typography, Checkbox, Alert, DatePicker, Tag, App as AntApp } from 'antd'
import { FilePdfOutlined, FileExcelOutlined, SearchOutlined } from '@ant-design/icons'
import dayjs from 'dayjs'
import { useBrandingStore } from '../../store/brandingStore'
import { exportPdf, exportCsv } from './reportUtils'
import api, { apiError } from '../../api/axiosInstance'

const { Text } = Typography
const { RangePicker } = DatePicker

// Indian digit grouping, no currency symbol (jsPDF's helvetica can't draw ₹).
const fmt = v => (v == null ? '' : Number(v).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 }))
const fmtDate = d => (d ? dayjs(d).format('DD-MM-YYYY') : '')
const sumBy = (list, f) => list.reduce((t, r) => t + (Number(f(r)) || 0), 0)

/**
 * Split Settlement Transfers (Phase 157) — how much of each online payment Razorpay Route sent to
 * each linked bank account, and how much stayed in the main account. Only splits that were
 * actually sent to Razorpay, on paid orders, by receipt date.
 */
export default function RouteTransfersReport() {
  const { message } = AntApp.useApp()
  const schoolName  = useBrandingStore(s => s.branding.displayName)

  const [range,    setRange]    = useState([dayjs().startOf('month'), dayjs()])
  const [accounts, setAccounts] = useState([])
  const [account,  setAccount]  = useState(-1)       // -1 all, 0 main, else route_account_id
  const [detail,   setDetail]   = useState(false)

  const [report,  setReport]  = useState(null)
  const [loaded,  setLoaded]  = useState(null)
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    api.get('/school/fees/route-settings')
      .then(r => setAccounts(r.data?.data?.accounts || []))
      .catch(() => { /* account filter just stays at All */ })
  }, [])

  const load = async () => {
    if (!range?.[0] || !range?.[1]) { message.warning('Select a date range.'); return }
    setLoading(true)
    try {
      const params = new URLSearchParams({
        dateFrom: range[0].format('YYYY-MM-DD'),
        dateTo:   range[1].format('YYYY-MM-DD'),
      })
      if (account >= 0) params.append('routeAccountId', account)
      const r = await api.get(`/school/reports/route-transfers?${params}`)
      setReport(r.data?.data || null)
      setLoaded({
        from: range[0].format('DD-MM-YYYY'),
        to:   range[1].format('DD-MM-YYYY'),
        account: account === -1 ? '' : account === 0 ? 'Main account'
          : accounts.find(a => a.routeAccountId === account)?.accountName || '',
      })
    } catch (e) {
      message.error(apiError(e, 'Failed to load split settlement transfers.'))
    } finally {
      setLoading(false)
    }
  }

  const summary = useMemo(() => report?.accounts || [], [report])
  const rows    = useMemo(() => report?.rows || [], [report])
  const totalTransferred = sumBy(summary, s => s.amount)

  // Detail rows grouped by account, with a subtotal row after each.
  const detailRows = useMemo(() => {
    const out = []
    let cur = null, items = [], sno = 0
    const flush = () => {
      if (!cur) return
      out.push({ _key: `sub${cur.id}`, _sub: true, accountName: cur.name, count: items.length, amount: sumBy(items, r => r.amount) })
    }
    rows.forEach((r, i) => {
      if (!cur || cur.id !== r.routeAccountId) {
        flush()
        cur = { id: r.routeAccountId, name: r.accountName }
        items = []
        sno = 0
      }
      items.push(r)
      out.push({ ...r, _key: `r${i}`, _sno: ++sno })
    })
    flush()
    return out
  }, [rows])

  // ── Table columns ──────────────────────────────────────────────────────────
  const summaryColumns = [
    { title: 'S.No', key: 'sno', width: 55, render: (_, __, i) => i + 1 },
    { title: 'Account', dataIndex: 'accountName' },
    { title: 'Bank A/c', dataIndex: 'bankAccountNo', width: 170, render: v => v || '—' },
    { title: 'Razorpay Account', dataIndex: 'razorpayAccountId', width: 180, render: v => v || '—' },
    { title: 'Payments', dataIndex: 'payments', width: 90, align: 'right' },
    { title: 'Amount', dataIndex: 'amount', width: 130, align: 'right', render: v => <Text strong>{fmt(v)}</Text> },
  ]

  const sub = (r, content, span) => (r._sub ? { children: content, props: { colSpan: span } } : content)
  const hide = r => (r._sub ? { props: { colSpan: 0 } } : undefined)
  const detailColumns = [
    { title: 'S.No', key: 'sno', width: 55,
      render: (_, r) => (r._sub
        ? sub(r, <Text strong>{`${r.accountName} – total (${r.count} payment${r.count !== 1 ? 's' : ''})`}</Text>, 9)
        : r._sno) },
    { title: 'Date', dataIndex: 'paymentDate', width: 95, render: (v, r) => hide(r) || fmtDate(v) },
    { title: 'Receipt No', dataIndex: 'receiptNo', width: 130,
      render: (v, r) => hide(r) || <>{v}{r.receiptStatus === 'Cancelled' && <Tag color="red" style={{ marginLeft: 4 }}>Cancelled</Tag>}</> },
    { title: 'Student', dataIndex: 'studentName', ellipsis: true, render: (v, r) => hide(r) || v },
    { title: 'Adm No', dataIndex: 'admissionNo', width: 90, render: (v, r) => hide(r) || v },
    { title: 'Class', key: 'cls', width: 90,
      render: (_, r) => hide(r) || [r.className, r.sectionName].filter(Boolean).join(' - ') },
    { title: 'Account', dataIndex: 'accountName', width: 180, ellipsis: true, render: (v, r) => hide(r) || v },
    { title: 'Fee Lines', dataIndex: 'feeLines', ellipsis: true, render: (v, r) => hide(r) || v },
    { title: 'Payment Id', dataIndex: 'paymentId', width: 170, render: (v, r) => hide(r) || v },
    { title: 'Amount', dataIndex: 'amount', width: 120, align: 'right',
      render: (v, r) => (r._sub ? <Text strong>{fmt(v)}</Text> : fmt(v)) },
  ]

  // ── Exports ────────────────────────────────────────────────────────────────
  const titleText = () =>
    ['Split Settlement Transfers', `${loaded?.from} to ${loaded?.to}`, loaded?.account].filter(Boolean).join(' · ')
  const fileBase = () => `split_transfers_${(loaded?.from || '').replace(/-/g, '')}_${(loaded?.to || '').replace(/-/g, '')}`
  const money = csv => v => (v == null ? '' : csv ? Number(Number(v).toFixed(2)) : fmt(v))

  const summaryHeader = ['S.No', 'Account', 'Bank A/c', 'Razorpay Account', 'Payments', 'Amount']
  const summaryBody = csv => [
    ...summary.map((s, i) => [i + 1, s.accountName, s.bankAccountNo || '', s.razorpayAccountId || '', s.payments, money(csv)(s.amount)]),
    ['', 'Total', '', '', '', money(csv)(totalTransferred)],
  ]

  const detailHeader = ['S.No', 'Date', 'Receipt No', 'Student', 'Adm No', 'Class', 'Account', 'Fee Lines', 'Payment Id', 'Amount']
  const detailBody = csv => [
    ...detailRows.map(r => r._sub
      ? ['', `${r.accountName} - total (${r.count} payments)`, '', '', '', '', '', '', '', money(csv)(r.amount)]
      : [r._sno, fmtDate(r.paymentDate), r.receiptNo + (r.receiptStatus === 'Cancelled' ? ' (Cancelled)' : ''),
         r.studentName || '', r.admissionNo || '', [r.className, r.sectionName].filter(Boolean).join(' - '),
         r.accountName, r.feeLines || '', r.paymentId || '', money(csv)(r.amount)]),
    ['', 'Grand total', '', '', '', '', '', '', '', money(csv)(totalTransferred)],
  ]

  const handlePdf = () => {
    if (!summary.length) { message.warning('No data to export.'); return }
    const header = detail ? detailHeader : summaryHeader
    const body   = detail ? detailBody(false) : summaryBody(false)
    const boldRow = i => i === body.length - 1 || (detail && detailRows[i]?._sub)
    exportPdf({
      schoolName: schoolName || 'School',
      title: titleText(),
      columns: header,
      rows: body,
      fileName: `${fileBase()}.pdf`,
      tableOptions: {
        styles: { fontSize: detail ? 7 : 9, cellPadding: detail ? 1.5 : 2.2 },
        columnStyles: { [header.length - 1]: { halign: 'right' }, ...(detail ? {} : { 4: { halign: 'right' } }) },
        didParseCell: d => {
          if (d.section !== 'body' || !boldRow(d.row.index)) return
          d.cell.styles.fontStyle = 'bold'
          d.cell.styles.fillColor = d.row.index === body.length - 1 ? [220, 230, 245] : [240, 240, 240]
        },
      },
    })
  }

  const handleCsv = () => {
    if (!summary.length) { message.warning('No data to export.'); return }
    exportCsv({
      columns: detail ? detailHeader : summaryHeader,
      rows:    detail ? detailBody(true) : summaryBody(true),
      fileName: `${fileBase()}${detail ? '_detail' : ''}.csv`,
    })
  }

  // ── Render ─────────────────────────────────────────────────────────────────
  return (
    <div>
      <Row gutter={[12, 12]} align="middle" style={{ marginBottom: 16 }} wrap>
        <Col>
          <RangePicker value={range} onChange={setRange} format="DD-MM-YYYY" allowClear={false}
                       disabledDate={d => d && d.isAfter(dayjs(), 'day')} />
        </Col>
        <Col>
          <Select style={{ width: 240 }} value={account} onChange={setAccount}
                  options={[
                    { label: 'All accounts', value: -1 },
                    ...accounts.map(a => ({ label: `${a.accountName}${a.bankAccountNo ? ` (${a.bankAccountNo})` : ''}`, value: a.routeAccountId })),
                    { label: 'Main account (fees with no rule)', value: 0 },
                  ]} />
        </Col>
        <Col>
          <Checkbox checked={detail} onChange={e => setDetail(e.target.checked)}>Show payment-wise</Checkbox>
        </Col>
        <Col>
          <Button type="primary" icon={<SearchOutlined />} onClick={load} loading={loading}>Load</Button>
        </Col>
        {summary.length > 0 && (
          <Col style={{ marginLeft: 'auto' }}>
            <Space>
              <Button icon={<FilePdfOutlined />} onClick={handlePdf}>PDF</Button>
              <Button icon={<FileExcelOutlined />} onClick={handleCsv}>CSV</Button>
            </Space>
          </Col>
        )}
      </Row>

      {report && !report.available && (
        <Alert type="info" showIcon style={{ marginBottom: 12 }}
               message="Split settlement is not set up for this school." />
      )}

      {report?.available && (
        <Alert type="info" showIcon style={{ marginBottom: 12 }}
               message={
                 <span>
                   <b>{report.payments}</b> split payment{report.payments !== 1 ? 's' : ''} ·
                   Collected <b>{fmt(report.totalCollected)}</b>
                   {account === -1 && <> · Transferred / kept <b>{fmt(totalTransferred)}</b></>}
                   {report.razorpayCharges > 0 && <> · Razorpay charges deducted <b>{fmt(report.razorpayCharges)}</b></>}
                 </span>
               }
               description="Only splits sent to Razorpay for paid orders, by receipt date. Amounts are what we asked Razorpay to settle to each account — check Razorpay → Route → Transfers for bank settlement." />
      )}

      {detail ? (
        <Table
          rowKey="_key" size="small" loading={loading}
          dataSource={detailRows} columns={detailColumns} pagination={false}
          scroll={{ x: 'max-content', y: 560 }}
          locale={{ emptyText: report ? 'No split transfers in this period.' : 'Select filters and click Load.' }}
          onRow={r => (r._sub ? { style: { background: '#fafafa' } } : {})}
          summary={() => (rows.length > 0 && (
            <Table.Summary fixed>
              <Table.Summary.Row style={{ background: '#e6f0ff' }}>
                <Table.Summary.Cell index={0} colSpan={9}><Text strong>Grand total</Text></Table.Summary.Cell>
                <Table.Summary.Cell index={9} align="right"><Text strong>{fmt(totalTransferred)}</Text></Table.Summary.Cell>
              </Table.Summary.Row>
            </Table.Summary>
          ))}
        />
      ) : (
        <Table
          rowKey="routeAccountId" size="small" loading={loading}
          dataSource={summary} columns={summaryColumns} pagination={false}
          locale={{ emptyText: report ? 'No split transfers in this period.' : 'Select filters and click Load.' }}
          summary={() => (summary.length > 0 && (
            <Table.Summary>
              <Table.Summary.Row style={{ background: '#e6f0ff' }}>
                <Table.Summary.Cell index={0} colSpan={4}><Text strong>Total</Text></Table.Summary.Cell>
                <Table.Summary.Cell index={4} />
                <Table.Summary.Cell index={5} align="right"><Text strong>{fmt(totalTransferred)}</Text></Table.Summary.Cell>
              </Table.Summary.Row>
            </Table.Summary>
          ))}
        />
      )}
    </div>
  )
}
