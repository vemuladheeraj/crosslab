import type { ArtifactDto } from '../api/types'

const BROWSERS: Record<string, string> = {
  chrome: 'Chrome',
  chromium: 'Chromium',
  edge: 'Edge',
  firefox: 'Firefox',
  android: 'Android',
}

export const browserName = (browser: string) => BROWSERS[browser] ?? browser

/** "CollectingEvidence" -> "Collecting evidence". */
export function humanize(name: string): string {
  const words = name.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase()
  return words.charAt(0).toUpperCase() + words.slice(1)
}

const ARTIFACTS: Record<ArtifactDto['kind'], string> = {
  Screenshot: 'Screenshot',
  BrowserLog: 'Browser console',
  ContainerLog: 'Container log',
  Metadata: 'Session metadata',
  Video: 'Recording',
  PlaywrightTrace: 'Playwright trace',
  Logcat: 'Android logcat',
  NetworkLog: 'Network log',
  UiHierarchy: 'UI hierarchy',
  Download: 'Downloaded file',
}

export const artifactLabel = (kind: ArtifactDto['kind']) => ARTIFACTS[kind] ?? humanize(kind)

/** Node capability tags as readable groups. Android tags are summarised separately. */
export function groupCapabilities(capabilities: string[]): { label: string; values: string[] }[] {
  const pick = (prefix: string) =>
    capabilities.filter((c) => c.startsWith(prefix)).map((c) => browserName(c.slice(prefix.length)))
  const other = capabilities.filter((c) => !/^(browser|playwright|android|os):/.test(c))
  return [
    { label: 'Selenium', values: pick('browser:') },
    { label: 'Playwright', values: pick('playwright:') },
    { label: 'Also', values: other },
  ].filter((g) => g.values.length > 0)
}
