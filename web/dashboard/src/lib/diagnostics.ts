import type { DiagnosticCheckDto, DiagnosticStatus } from '../api/types'

const ORDER: DiagnosticStatus[] = ['error', 'warning', 'ok', 'off']

/** Checks by area in the server's order, the worst first within each. */
export function groupChecks(checks: DiagnosticCheckDto[]): [area: string, checks: DiagnosticCheckDto[]][] {
  const areas = [...new Set(checks.map((c) => c.area))]
  return areas.map((area) => [
    area,
    checks.filter((c) => c.area === area).toSorted((a, b) => ORDER.indexOf(a.status) - ORDER.indexOf(b.status)),
  ])
}
