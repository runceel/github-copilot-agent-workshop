import { readResponse } from './apiClient.ts'

/** 部品単位の在庫と最低在庫数の判定結果。 */
export type InventoryItem = {
  partCode: string
  partName: string
  partCategory: string
  /** 在庫記録がない部品はnull。数量0とは区別する。 */
  quantity: number | null
  minimumStock: number | null
  isBelowMinimum: boolean | null
}

/** 在庫取引履歴。旧履歴などの場所不明はlocationKnownで区別する。 */
export type StockTransaction = {
  id: number
  partCode: string
  type: 'OpeningBalance' | 'Inbound' | 'Outbound' | 'Adjustment' | 'Transfer'
  quantityDelta: number
  createdAtUtc: string
  reason: string | null
  shelfId: number | null
  destinationShelfId: number | null
  locationKnown: boolean
  transferQuantity: number | null
}

/** 入庫・出庫・調整の登録内容。棚IDがnullなら未割当。 */
export type NewStockTransaction = {
  type: 'Inbound' | 'Outbound' | 'Adjustment'
  quantity: number
  reason: string
  shelfId: number | null
}

/** 倉庫の登録情報。 */
export type Warehouse = { id: number, name: string }
/** 倉庫に所属する棚の登録情報。 */
export type Shelf = { id: number, warehouseId: number, name: string }
/** 部品の場所別在庫。棚IDがnullなら未割当。 */
export type StockLocation = {
  shelfId: number | null
  warehouseId: number | null
  warehouseName: string | null
  shelfName: string | null
  quantity: number
}

async function write<T>(url: string, method: 'POST' | 'PUT', body: object): Promise<T> {
  return readResponse<T>(await fetch(url, {
    method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body),
  }))
}

/** 倉庫一覧を取得する。 */
export async function listWarehouses(signal?: AbortSignal): Promise<Warehouse[]> {
  return readResponse<Warehouse[]>(await fetch('/api/warehouses', { signal }))
}
/** 指定した倉庫に所属する棚を取得する。 */
export async function listShelves(warehouseId: number, signal?: AbortSignal): Promise<Shelf[]> {
  return readResponse<Shelf[]>(await fetch(`/api/warehouses/${warehouseId}/shelves`, { signal }))
}
/** 倉庫を登録する。 */
export const createWarehouse = (name: string) => write<Warehouse>('/api/warehouses', 'POST', { name })
/** 倉庫名を変更する。 */
export const renameWarehouse = (id: number, name: string) => write<Warehouse>(`/api/warehouses/${id}`, 'PUT', { name })
/** 指定した倉庫に棚を登録する。 */
export const createShelf = (warehouseId: number, name: string) =>
  write<Shelf>(`/api/warehouses/${warehouseId}/shelves`, 'POST', { name })
/** 指定した倉庫に所属する棚の名称を変更する。 */
export const renameShelf = (warehouseId: number, shelfId: number, name: string) =>
  write<Shelf>(`/api/warehouses/${warehouseId}/shelves/${shelfId}`, 'PUT', { name })
/** 部品の場所別在庫を取得する。 */
export async function listLocations(partCode: string, signal?: AbortSignal): Promise<StockLocation[]> {
  return readResponse<StockLocation[]>(await fetch(`/api/inventory/${encodeURIComponent(partCode)}/locations`, { signal }))
}
/** 棚または未割当の場所の間で在庫を移動する。 */
export function transferStock(partCode: string, transfer: {
  sourceShelfId: number | null, destinationShelfId: number | null, quantity: number, reason: string
}): Promise<StockTransaction> {
  return write<StockTransaction>(`/api/inventory/${encodeURIComponent(partCode)}/transfers`, 'POST', transfer)
}

/** 部品ごとの合計在庫を取得する。 */
export async function listInventory(signal: AbortSignal): Promise<InventoryItem[]> {
  return readResponse<InventoryItem[]>(await fetch('/api/inventory', { signal }))
}

/** 指定した部品の在庫取引履歴を取得する。 */
export async function listStockTransactions(partCode: string, signal?: AbortSignal): Promise<StockTransaction[]> {
  return readResponse<StockTransaction[]>(
    await fetch(`/api/inventory/${encodeURIComponent(partCode)}/transactions`, { signal }),
  )
}

/** 指定した部品の入庫・出庫・在庫調整を登録する。 */
export async function createStockTransaction(
  partCode: string,
  transaction: NewStockTransaction,
): Promise<StockTransaction> {
  return readResponse<StockTransaction>(await fetch(
    `/api/inventory/${encodeURIComponent(partCode)}/transactions`,
    {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(transaction),
    },
  ))
}