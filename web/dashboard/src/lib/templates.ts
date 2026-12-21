import type { SaveTemplateRequest, SessionSettings } from '../api/types'

/** "chrome, Automated, 1600x900, de-DE, video" */
export function describeTemplate(t: SaveTemplateRequest): string {
  const s = t.settings
  return [
    t.avdName ?? t.environmentId,
    t.mode,
    s?.screenWidth && `${s.screenWidth}x${s.screenHeight}`,
    s?.locale,
    s?.timeZone,
    t.networkProfile,
    t.recordVideo && 'video',
    t.captureNetwork && 'network log',
    t.timeoutMinutes && `${t.timeoutMinutes} min`,
  ]
    .filter(Boolean)
    .join(', ')
}

/** Settings from form fields; undefined if all are empty. Throws a message for the reader if the size is wrong. */
export function parseSettings(screen: string, locale: string, timeZone: string): SessionSettings | undefined {
  const size = screen.trim()
  const match = /^(\d+)\s*[x×]\s*(\d+)$/i.exec(size)
  if (size && !match) throw new Error('Write the screen size as width x height, for example 1600x900.')
  const settings: SessionSettings = {
    ...(match ? { screenWidth: Number(match[1]), screenHeight: Number(match[2]) } : {}),
    ...(locale.trim() ? { locale: locale.trim() } : {}),
    ...(timeZone.trim() ? { timeZone: timeZone.trim() } : {}),
  }
  return Object.keys(settings).length > 0 ? settings : undefined
}
