import { useState } from 'react'
import { Modal, Upload, Button, Alert, Table, Space, Typography, Statistic, Row, Col } from 'antd'
import { InboxOutlined, DownloadOutlined } from '@ant-design/icons'
import { parseMarksImport } from './marksCsv'
import { exportCsv } from '../reports/reportUtils'

const { Text } = Typography

/**
 * Pick a filled-in marks template, preview what it will change, then hand the
 * updates back to the page (onApply). Nothing is saved here — the user reviews the
 * grid and clicks Save All.
 */
export default function MarksImportModal({ open, onClose, onApply, grid, marks, ctx }) {
  const [fileName, setFileName] = useState(null)
  const [result,   setResult]   = useState(null)
  const [reading,  setReading]  = useState(false)

  const reset = () => { setFileName(null); setResult(null) }
  const close = () => { reset(); onClose() }

  const handleFile = async (file) => {
    setReading(true)
    try {
      const text = await file.text()
      setFileName(file.name)
      setResult(parseMarksImport(text, grid, marks, ctx))
    } catch {
      setResult({ fatal: 'Could not read the file.' })
    } finally {
      setReading(false)
    }
    return false   // stop AntD uploading it anywhere
  }

  const downloadErrors = () => exportCsv({
    columns: ['Row', 'Student', 'Column', 'Problem'],
    rows: result.errors.map(e => [e.row, e.student, e.column, e.problem]),
    fileName: 'marks_import_errors.csv',
  })

  const canApply = result && !result.fatal && result.changedCells > 0

  return (
    <Modal
      title="Import Marks from CSV"
      open={open}
      onCancel={close}
      width={820}
      destroyOnHidden
      footer={[
        <Button key="cancel" onClick={close}>Cancel</Button>,
        <Button key="apply" type="primary" disabled={!canApply}
                onClick={() => { onApply(result.updates, result.changedCells); reset() }}>
          Apply to grid{canApply ? ` (${result.changedCells} cells)` : ''}
        </Button>,
      ]}
    >
      <Space direction="vertical" style={{ width: '100%' }} size="middle">
        <Alert type="info" showIcon message={
          <span>
            Use the file from <b>Download Template</b> for this exact Year, Exam, Class and Section.
            Enter a number, <b>AB</b> in the Marks column for absent (internal marks in the Activity column still count), or leave the cell blank to keep the current value.
            Keep the file as <b>CSV</b> when saving in Excel.
          </span>
        } />

        <Upload.Dragger accept=".csv,text/csv" multiple={false} showUploadList={false}
                        beforeUpload={handleFile} disabled={reading}>
          <p className="ant-upload-drag-icon"><InboxOutlined /></p>
          <p className="ant-upload-text">{fileName || 'Click or drag the filled-in CSV here'}</p>
        </Upload.Dragger>

        {result?.fatal && <Alert type="error" showIcon message={result.fatal} />}

        {result && !result.fatal && (
          <>
            <Row gutter={16}>
              <Col span={6}><Statistic title="Students matched" value={result.matchedStudents} /></Col>
              <Col span={6}><Statistic title="Cells to change" value={result.changedCells} /></Col>
              <Col span={6}><Statistic title="Not in file" value={result.missingStudents} /></Col>
              <Col span={6}><Statistic title="Problems" value={result.errors.length}
                                       valueStyle={result.errors.length ? { color: '#cf1322' } : undefined} /></Col>
            </Row>

            {result.warnings.map(w => <Alert key={w} type="warning" showIcon message={w} />)}

            {result.changedCells === 0 && result.errors.length === 0 && (
              <Alert type="success" showIcon message="The file matches what is already on screen — nothing to change." />
            )}

            {result.errors.length > 0 && (
              <>
                <Space style={{ justifyContent: 'space-between', width: '100%' }}>
                  <Text type="secondary">
                    These cells/rows are skipped; everything else can still be applied.
                  </Text>
                  <Button size="small" icon={<DownloadOutlined />} onClick={downloadErrors}>
                    Download problems
                  </Button>
                </Space>
                <Table
                  size="small"
                  rowKey={(_, i) => i}
                  dataSource={result.errors}
                  pagination={{ pageSize: 8, hideOnSinglePage: true }}
                  columns={[
                    { title: 'Row',     dataIndex: 'row',     width: 60 },
                    { title: 'Student', dataIndex: 'student', width: 170 },
                    { title: 'Column',  dataIndex: 'column',  width: 170 },
                    { title: 'Problem', dataIndex: 'problem' },
                  ]}
                />
              </>
            )}
          </>
        )}
      </Space>
    </Modal>
  )
}
