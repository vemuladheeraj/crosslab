import { describe, expect, it } from 'vitest'
import type { NodeDto } from '../api/types'
import { isAndroidCapabilityTag, listAndroidAvds, parseAndroidCapabilities } from './android'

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
      appium: null,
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
      appium: null,
    })
    expect(isAndroidCapabilityTag('android:ready')).toBe(true)
    expect(isAndroidCapabilityTag('browser:chrome')).toBe(false)
  })

  it('parses optional Appium capability tags when present', () => {
    const summary = parseAndroidCapabilities([
      'android:emulator:available',
      'android:system-images:available',
      'android:virtualization:available',
      'android:runtime:available',
      'android:ready',
      'android:appium:enabled',
      'android:appium:server:available',
      'android:appium:server:running',
      'android:appium:driver:uiautomator2:available',
    ])

    expect(summary?.appium).toEqual({
      enabled: true,
      server: 'available',
      running: true,
      uiautomator2: 'available',
    })
  })
})

describe('listAndroidAvds', () => {
  const node = (status: NodeDto['status'], ...capabilities: string[]) => ({ status, capabilities }) as NodeDto

  it('offers each AVD of online, ready nodes once', () => {
    expect(
      listAndroidAvds([
        node('Online', 'android:ready', 'android:avd:crosslab_b', 'android:avd:crosslab_a'),
        node('Online', 'android:ready', 'android:avd:crosslab_a'),
        node('Online', 'android:avd:not_ready'),
        node('Draining', 'android:ready', 'android:avd:draining'),
        node('Offline', 'android:ready', 'android:avd:offline'),
      ]),
    ).toEqual(['crosslab_a', 'crosslab_b'])
  })
})
