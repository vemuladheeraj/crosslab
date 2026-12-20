import { describe, expect, it } from 'vitest'
import { isAndroidCapabilityTag, parseAndroidCapabilities } from './android'

describe('parseAndroidCapabilities', () => {
  it('returns null when a node has no android tags', () => {
    expect(parseAndroidCapabilities(['os:linux', 'docker', 'browser:chrome'])).toBeNull()
  })

  it('parses a fully ready Android node', () => {
    const summary = parseAndroidCapabilities([
      'os:windows',
      'android:sdk:available',
      'android:adb:available',
      'android:emulator:available',
      'android:system-images:available',
      'android:virtualization:available',
      'android:runtime:available',
      'android:ready',
    ])

    expect(summary).toEqual({
      hasAndroidInfo: true,
      runtimeAvailable: true,
      emulator: 'available',
      systemImages: 'available',
      virtualization: 'available',
      ready: true,
    })
  })

  it('distinguishes partial or unknown virtualization', () => {
    const summary = parseAndroidCapabilities([
      'android:emulator:available',
      'android:system-images:unavailable',
      'android:virtualization:unknown',
      'android:runtime:available',
    ])

    expect(summary).toEqual({
      hasAndroidInfo: true,
      runtimeAvailable: true,
      emulator: 'available',
      systemImages: 'unavailable',
      virtualization: 'unknown',
      ready: false,
    })
    expect(isAndroidCapabilityTag('android:ready')).toBe(true)
    expect(isAndroidCapabilityTag('browser:chrome')).toBe(false)
  })
})
