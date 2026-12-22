import { readResponse } from './apiClient'

/** 部品マスターの登録情報。最低在庫数が未設定の場合はnull。 */
export type Part = {
  code: string
  name: string
  category: string
  minimumStock: number | null
}

/** 部品マスターの一覧を取得する。 */
export async function listParts(signal: AbortSignal): Promise<Part[]> {
  return readResponse<Part[]>(await fetch('/api/parts', { signal }))
}

/** 編集対象コードがnullなら新規登録し、それ以外は既存部品を更新する。 */
export async function savePart(part: Part, editingCode: string | null): Promise<Part> {
  const url = editingCode === null ? '/api/parts' : `/api/parts/by-code?code=${encodeURIComponent(editingCode)}`
  const body = editingCode === null
    ? part
    : { name: part.name, category: part.category, minimumStock: part.minimumStock }
  return readResponse<Part>(await fetch(url, {
    method: editingCode === null ? 'POST' : 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  }))
}