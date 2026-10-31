/**
 * invoice-no-interval-split-api.ts — 配號區間「本組數分割」API
 *
 * 對應後端 InvoiceNoIntervalController.SplitBooklets（POST /api/InvoiceNoInterval/SplitBooklets）。
 * 另立檔案：invoice-no-interval-api.ts 目前無寫入權限。
 */
import { apiRequest } from '@/services/api-service'
import type { ApiResponse } from '@/interfaces/api-response'

/** 本組數分割方式：0 = 保留本數、1 = 分割本數 */
export type SplitBookletsMode = 0 | 1

/** 本組數分割（自尚未使用之區間切出另一新區間，接在原區間之後）。 */
export function splitBooklets(
  intervalId: number,
  splitMode: SplitBookletsMode,
  parts: number,
): Promise<ApiResponse<void>> {
  return apiRequest<void>('/InvoiceNoInterval/SplitBooklets', {
    method: 'POST',
    data: { intervalId, splitMode, parts },
  })
}
