import { useEffect, useRef, useState } from 'react'
import {
  Card, Switch, Button, Checkbox, TimePicker, Space, Typography, Alert, Popconfirm,
  Upload, Spin, App as AntApp,
} from 'antd'
import { SaveOutlined, UploadOutlined, DeleteOutlined, SoundOutlined } from '@ant-design/icons'
import dayjs from 'dayjs'
import api, { apiError } from '../../api/axiosInstance'
import { API_BASE } from '../../store/brandingStore'

const { Text, Paragraph } = Typography

// ISO weekday numbers, same as the API / mobile app (1 = Monday ... 7 = Sunday).
const DAY_OPTIONS = [
  { label: 'Mon', value: 1 }, { label: 'Tue', value: 2 }, { label: 'Wed', value: 3 },
  { label: 'Thu', value: 4 }, { label: 'Fri', value: 5 }, { label: 'Sat', value: 6 },
  { label: 'Sun', value: 7 },
]
const MAX_BYTES = 1024 * 1024

/**
 * Settings → Wake-up Call (Phase 163). The school's morning alarm for the parent app:
 * one IST time for the whole school, chosen weekdays, skips Calendar holidays,
 * plays the uploaded sound once on parents' phones.
 */
export default function WakeupCallPage() {
  const { message } = AntApp.useApp()
  const [loading, setLoading]     = useState(true)
  const [available, setAvailable] = useState(true)
  const [saving, setSaving]       = useState(false)
  const [uploading, setUploading] = useState(false)
  const [settings, setSettings]   = useState(null)

  const [enabled, setEnabled] = useState(false)
  const [time, setTime]       = useState(dayjs('06:00', 'HH:mm'))
  const [days, setDays]       = useState([1, 2, 3, 4, 5, 6])
  const audioRef = useRef(null)

  const apply = (s) => {
    setSettings(s)
    setEnabled(!!s?.isEnabled)
    setTime(dayjs(s?.wakeTime || '06:00', 'HH:mm'))
    setDays(s?.days?.length ? s.days : [1, 2, 3, 4, 5, 6])
  }

  useEffect(() => {
    api.get('/school/wakeup-call')
      .then((res) => {
        const d = res.data?.data
        setAvailable(d?.available !== false)
        apply(d?.settings)
      })
      .catch((e) => message.error(apiError(e, 'Failed to load wake-up call settings.')))
      .finally(() => setLoading(false))
  }, [message])

  const hasSound = !!settings?.soundPath

  const save = async () => {
    if (enabled && !hasSound) { message.error('Upload a sound before turning the wake-up call on.'); return }
    if (enabled && days.length === 0) { message.error('Pick at least one day.'); return }
    setSaving(true)
    try {
      const res = await api.put('/school/wakeup-call', {
        isEnabled: enabled, wakeTime: (time || dayjs('06:00', 'HH:mm')).format('HH:mm'), days,
      })
      apply(res.data?.data)
      message.success('Wake-up call saved.')
    } catch (e) {
      message.error(apiError(e, 'Failed to save.'))
    } finally {
      setSaving(false)
    }
  }

  const upload = async (file) => {
    const ext = (file.name.split('.').pop() || '').toLowerCase()
    if (!['mp3', 'wav'].includes(ext)) { message.error('Only .mp3 or .wav files are allowed.'); return false }
    if (file.size > MAX_BYTES) { message.error('The sound must be 1 MB or smaller.'); return false }
    setUploading(true)
    try {
      const fd = new FormData()
      fd.append('file', file, file.name)
      const res = await api.post('/school/wakeup-call/sound', fd)
      // Keep unsaved on/off/time/day edits on screen; only the sound part changed on the server.
      const s = res.data?.data
      setSettings((prev) => ({ ...(prev || {}), ...s, isEnabled: prev?.isEnabled ?? s?.isEnabled }))
      message.success('Sound uploaded. Parents\' phones pick it up the next time they open the app.')
    } catch (e) {
      message.error(apiError(e, 'Upload failed.'))
    } finally {
      setUploading(false)
    }
    return false   // stop AntD's own upload
  }

  const removeSound = async () => {
    try {
      const res = await api.delete('/school/wakeup-call/sound')
      apply(res.data?.data)
      message.success('Sound removed. The wake-up call is now off.')
    } catch (e) {
      message.error(apiError(e, 'Failed to remove the sound.'))
    }
  }

  if (loading) return <Card title="Wake-up Call"><Spin /></Card>

  if (!available) {
    return (
      <Card title="Wake-up Call">
        <Alert type="warning" showIcon
          message="Not available yet"
          description="The database update for the wake-up call hasn't been applied for this school. Please contact Ascent support." />
      </Card>
    )
  }

  const soundSrc = hasSound ? `${API_BASE}${settings.soundPath}?v=${settings.soundVersion}` : null

  return (
    <Card title={<Space><SoundOutlined />Wake-up Call</Space>} style={{ maxWidth: 760 }}>
      <Paragraph type="secondary">
        A morning alarm on parents' phones (parent mobile app) to wake students up. It rings once at the
        time below (<b>India time, IST</b>) on the chosen days, and is skipped on days marked
        <b> Holiday</b> in the school Calendar. Parents can switch it off for their own phone in the app.
      </Paragraph>

      <Card size="small" title="1. Sound" style={{ marginBottom: 16 }}>
        {hasSound ? (
          <Space direction="vertical" style={{ width: '100%' }}>
            <Text>Current sound: <b>{settings.soundFileName || 'uploaded file'}</b></Text>
            <audio ref={audioRef} controls src={soundSrc} style={{ width: '100%' }} />
            <Space wrap>
              <Upload accept=".mp3,.wav" showUploadList={false} beforeUpload={upload}>
                <Button icon={<UploadOutlined />} loading={uploading}>Replace sound</Button>
              </Upload>
              <Popconfirm title="Remove the sound?" description="The wake-up call will be turned off."
                onConfirm={removeSound} okText="Remove">
                <Button danger icon={<DeleteOutlined />}>Remove</Button>
              </Popconfirm>
            </Space>
          </Space>
        ) : (
          <Space direction="vertical">
            <Text type="secondary">No sound uploaded yet. Use an .mp3 or .wav file, up to 1 MB (about 15–30 seconds works well).</Text>
            <Upload accept=".mp3,.wav" showUploadList={false} beforeUpload={upload}>
              <Button type="primary" icon={<UploadOutlined />} loading={uploading}>Upload sound</Button>
            </Upload>
          </Space>
        )}
      </Card>

      <Card size="small" title="2. Time and days" style={{ marginBottom: 16 }}>
        <Space direction="vertical" size="middle" style={{ width: '100%' }}>
          <Space wrap>
            <Text>Wake-up time (IST):</Text>
            <TimePicker value={time} onChange={setTime} format="hh:mm A" use12Hours minuteStep={5}
              allowClear={false} needConfirm={false} />
          </Space>
          <Space wrap>
            <Text>Days:</Text>
            <Checkbox.Group options={DAY_OPTIONS} value={days} onChange={setDays} />
          </Space>
        </Space>
      </Card>

      <Space align="center" style={{ marginBottom: 16 }}>
        <Switch checked={enabled} onChange={setEnabled} disabled={!hasSound && !enabled} />
        <Text strong>{enabled ? 'Wake-up call is ON' : 'Wake-up call is OFF'}</Text>
        {!hasSound && <Text type="secondary">(upload a sound first)</Text>}
      </Space>

      <div>
        <Button type="primary" icon={<SaveOutlined />} loading={saving} onClick={save}>Save</Button>
      </div>

      {settings?.updatedAt && (
        <Paragraph type="secondary" style={{ marginTop: 12, marginBottom: 0, fontSize: 12 }}>
          Last changed by {settings.updatedBy || '—'} on {dayjs(settings.updatedAt).format('DD-MM-YYYY hh:mm A')}
        </Paragraph>
      )}
      <Alert style={{ marginTop: 16 }} type="info" showIcon
        message="Changes reach parents' phones the next time each parent opens the app." />
    </Card>
  )
}
