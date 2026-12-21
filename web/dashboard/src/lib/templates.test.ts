import { describe, expect, it } from 'vitest'
import { groupChecks } from './diagnostics'
import type { DiagnosticCheckDto } from '../api/types'
import { describeTemplate, parseSettings } from './templates'

describe('templates', () => {
  it('describes what differs from the defaults', () => {
    expect(describeTemplate({ environmentId: 'chrome' })).toBe('chrome')
    expect(
      describeTemplate({ environmentId: 'chrome', mode: 'Automated', recordVideo: true, settings: { screenWidth: 1600, screenHeight: 900, locale: 'de-DE' } }),
    ).toBe('chrome, Automated, 1600x900, de-DE, video')
  })

  it('reads settings from the form', () => {
    expect(parseSettings('', ' ', '')).toBeUndefined()
    expect(parseSettings('1600 x 900', '', 'Europe/Berlin')).toEqual({ screenWidth: 1600, screenHeight: 900, timeZone: 'Europe/Berlin' })
    expect(() => parseSettings('large', '', '')).toThrow('width x height')
  })

  it('puts problems first', () => {
    const check = (id: string, area: string, status: DiagnosticCheckDto['status']) => ({ id, area, status, subject: null, summary: '', action: null })
    const groups = groupChecks([check('a', 'Nodes', 'ok'), check('b', 'Database', 'ok'), check('c', 'Nodes', 'error')])
    expect(groups.map(([area, checks]) => [area, checks.map((c) => c.id).join('')])).toEqual([
      ['Nodes', 'ca'],
      ['Database', 'b'],
    ])
  })
})
