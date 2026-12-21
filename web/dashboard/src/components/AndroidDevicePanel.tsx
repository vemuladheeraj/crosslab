import { useCallback, useState, type FormEvent } from 'react'
import { api } from '../api/client'
import type { AndroidDeviceInfoDto, AndroidDeviceSettingsRequest } from '../api/types'
import { usePolling } from '../lib/usePolling'
import { ErrorBox, Facts, fieldClass, Polled, secondaryButtonClass } from './ui'

export const networkProfiles = ['none', 'slow-3g', 'fast-3g', 'slow-4g', 'offline'] as const

/** State of a running emulator and the conditions a tester can simulate on it. */
export function AndroidDevicePanel({ sessionId, canControl }: { sessionId: string; canControl: boolean }) {
  const device = usePolling(useCallback((signal: AbortSignal) => api.androidDevice(sessionId, signal), [sessionId]), 10_000)
  return (
    <div className="space-y-6">
      <Polled state={device}>{(info) => <Facts items={deviceFacts(info)} />}</Polled>
      {canControl && <Conditions sessionId={sessionId} apps={device.data?.installedApps ?? []} />}
    </div>
  )
}

function deviceFacts(info: AndroidDeviceInfoDto): [string, string][] {
  return [
    ['Model', info.model ?? 'Unknown'],
    ['Android', [info.androidVersion, info.apiLevel && `API ${info.apiLevel}`].filter(Boolean).join(', ') || 'Unknown'],
    ['Screen', `${info.width} × ${info.height}, ${info.density} dpi${info.rotation ? `, turned ${info.rotation * 90}°` : ''}`],
    ['Type', info.isTelevision ? 'Television' : 'Phone or tablet'],
    ['Network', info.airplaneMode ? 'Airplane mode' : 'Connected'],
    ['Time zone', info.timeZone ?? 'Unknown'],
    ['Language', info.locale ?? 'Unknown'],
    ['Battery', info.batteryPercent === null ? 'Unknown' : `${info.batteryPercent} %`],
    ['In front', info.focusedApp ?? 'Nothing'],
    ['Apps', info.installedApps.length ? info.installedApps.join(', ') : 'No apps installed'],
  ]
}

function Conditions({ sessionId, apps }: { sessionId: string; apps: string[] }) {
  const [network, setNetwork] = useState('')
  const [latitude, setLatitude] = useState('')
  const [longitude, setLongitude] = useState('')
  const [zone, setZone] = useState('')
  const [locale, setLocale] = useState('')
  const [app, setApp] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const [message, setMessage] = useState<string>()

  const apply = (request: AndroidDeviceSettingsRequest, done: string) => {
    setBusy(true)
    setError(undefined)
    setMessage(undefined)
    api
      .changeAndroidDevice(sessionId, request)
      .then(() => setMessage(done))
      .catch((e: Error) => setError(e.message))
      .finally(() => setBusy(false))
  }

  const submit = (handler: () => void) => (event: FormEvent) => {
    event.preventDefault()
    handler()
  }

  return (
    <div className="space-y-4">
      <form className="flex flex-wrap items-end gap-2" onSubmit={submit(() => apply({ networkProfile: network }, `Network set to ${network}.`))}>
        <label className="min-w-40 flex-1 space-y-1">
          <span className="block font-medium">Network</span>
          <select className={`${fieldClass} w-full`} value={network} onChange={(e) => setNetwork(e.target.value)} required>
            <option value="">Choose a connection</option>
            {networkProfiles.map((p) => (
              <option key={p} value={p}>
                {p === 'none' ? 'Full speed' : p}
              </option>
            ))}
          </select>
        </label>
        <button type="submit" className={secondaryButtonClass} disabled={busy || !network}>
          Apply
        </button>
      </form>

      <form
        className="flex flex-wrap items-end gap-2"
        onSubmit={submit(() =>
          apply({ latitude: Number(latitude), longitude: Number(longitude) }, `Location set to ${latitude}, ${longitude}.`),
        )}
      >
        <label className="min-w-28 flex-1 space-y-1">
          <span className="block font-medium">Latitude</span>
          <input className={`${fieldClass} w-full`} inputMode="decimal" type="number" step="any" min={-90} max={90} required value={latitude} onChange={(e) => setLatitude(e.target.value)} />
        </label>
        <label className="min-w-28 flex-1 space-y-1">
          <span className="block font-medium">Longitude</span>
          <input className={`${fieldClass} w-full`} inputMode="decimal" type="number" step="any" min={-180} max={180} required value={longitude} onChange={(e) => setLongitude(e.target.value)} />
        </label>
        <button type="submit" className={secondaryButtonClass} disabled={busy}>
          Set location
        </button>
      </form>

      <form className="flex flex-wrap items-end gap-2" onSubmit={submit(() => apply({ timeZone: zone.trim() }, `Time zone set to ${zone.trim()}.`))}>
        <label className="min-w-40 flex-1 space-y-1">
          <span className="block font-medium">Time zone</span>
          <input className={`${fieldClass} w-full`} placeholder="Europe/Berlin" required value={zone} onChange={(e) => setZone(e.target.value)} />
        </label>
        <button type="submit" className={secondaryButtonClass} disabled={busy}>
          Set time zone
        </button>
      </form>

      <form
        className="flex flex-wrap items-end gap-2"
        onSubmit={submit(() => apply({ locale: locale.trim(), packageName: app }, `${app} now uses ${locale.trim()}.`))}
      >
        <label className="min-w-40 flex-1 space-y-1">
          <span className="block font-medium">App</span>
          <select className={`${fieldClass} w-full`} required value={app} onChange={(e) => setApp(e.target.value)}>
            <option value="">Choose an installed app</option>
            {apps.map((a) => (
              <option key={a} value={a}>
                {a}
              </option>
            ))}
          </select>
        </label>
        <label className="min-w-28 flex-1 space-y-1">
          <span className="block font-medium">Language</span>
          <input className={`${fieldClass} w-full`} placeholder="de-DE" required value={locale} onChange={(e) => setLocale(e.target.value)} />
        </label>
        <button type="submit" className={secondaryButtonClass} disabled={busy || !app}>
          Set language
        </button>
      </form>

      <div className="flex flex-wrap items-center gap-2">
        <button
          type="button"
          className={secondaryButtonClass}
          disabled={busy}
          onClick={() => {
            setBusy(true)
            setError(undefined)
            api
              .saveAndroidUi(sessionId)
              .then(() => setMessage('The screen’s element tree was saved to Files.'))
              .catch((e: Error) => setError(e.message))
              .finally(() => setBusy(false))
          }}
        >
          Save UI tree
        </button>
        <span className="text-ink-soft">Element IDs, text and bounds of the current screen, for writing locators.</span>
      </div>

      {error && <ErrorBox>{error}</ErrorBox>}
      <p role="status" className="text-ink-soft empty:hidden">
        {message}
      </p>
    </div>
  )
}
