import { describe, expect, it } from 'vitest'
import { formatBytes, formatMemory, formatRelative } from './format'

describe('formatRelative', () => {
  const now = new Date('2026-12-13T10:00:00Z')
  it.each([
    ['2026-12-13T10:00:00Z', 'just now'],
    ['2026-12-13T09:59:18Z', '42s ago'],
    ['2026-12-13T09:55:00Z', '5m ago'],
    ['2026-12-13T07:00:00Z', '3h ago'],
    ['2026-12-11T10:00:00Z', '2d ago'],
    ['2026-12-13T10:00:30Z', 'just now'],
  ])('%s -> %s', (iso, expected) => {
    expect(formatRelative(iso, now)).toBe(expected)
  })
})

describe('formatMemory', () => {
  it('keeps small values in MB', () => expect(formatMemory(512)).toBe('512 MB'))
  it('converts to GB', () => expect(formatMemory(24000)).toBe('23.4 GB'))
})

describe('formatBytes', () => {
  it.each([
    [639, '639 B'],
    [14112, '13.8 KB'],
    [5242880, '5.0 MB'],
  ])('%s -> %s', (bytes, expected) => {
    expect(formatBytes(bytes)).toBe(expected)
  })
})
