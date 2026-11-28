import { api } from '../../lib/apiClient'
import type { SecuritySimulationResult } from '../../lib/types'

export function runSecuritySimulation(): Promise<SecuritySimulationResult> {
  return api.post<SecuritySimulationResult>('/security/simulate', {})
}
