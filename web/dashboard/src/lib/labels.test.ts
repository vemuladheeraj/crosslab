import { describe, expect, it } from 'vitest'
import { artifactLabel, browserName, groupCapabilities, humanize } from './labels'

describe('labels', () => {
  it.each([
    ['CollectingEvidence', 'Collecting evidence'],
    ['TimedOut', 'Timed out'],
    ['Ready', 'Ready'],
  ])('humanizes %s', (name, expected) => {
    expect(humanize(name)).toBe(expected)
  })

  it('names known browsers and keeps unknown ones', () => {
    expect(browserName('edge')).toBe('Edge')
    expect(browserName('webkit')).toBe('webkit')
  })

  it('names artifacts', () => {
    expect(artifactLabel('BrowserLog')).toBe('Browser console')
    expect(artifactLabel('Logcat')).toBe('Android logcat')
  })

  it('groups node capabilities and leaves Android and OS tags out', () => {
    const tags = ['android:ready', 'browser:chrome', 'browser:edge', 'docker', 'os:linux', 'playwright:firefox', 'video']
    expect(groupCapabilities(tags)).toEqual([
      { label: 'Selenium', values: ['Chrome', 'Edge'] },
      { label: 'Playwright', values: ['Firefox'] },
      { label: 'Also', values: ['docker', 'video'] },
    ])
  })
})
