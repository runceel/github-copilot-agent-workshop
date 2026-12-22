import type { InventoryItem, StockTransaction } from './inventoryApi'

/** 在庫一覧の状態絞り込み条件。 */
export type StockStatusFilter = 'all' | 'shortage' | 'normal' | 'pending' | 'unset'
type StockStatus = Exclude<StockStatusFilter, 'all'>

/** 在庫記録と最低在庫数の有無を含めて表示用の状態を決める。 */
export function stockStatus(item: InventoryItem): StockStatus {
  if (item.quantity === null) return item.minimumStock === null ? 'unset' : 'pending'
  if (item.minimumStock === null) return 'unset'
  return item.isBelowMinimum === true ? 'shortage' : 'normal'
}

/** 在庫状態を画面表示用の文字列に変換する。 */
export function stockStatusLabel(status: StockStatus) {
  switch (status) {
    case 'shortage': return '不足'
    case 'normal': return '正常'
    case 'pending': return '判定保留'
    case 'unset': return '—'
  }
}

/** 指定された一覧に含まれる不足部品の件数を返す。 */
export function shortageCount(items: InventoryItem[]) {
  return items.filter((item) => stockStatus(item) === 'shortage').length
}

/** 在庫取引種別を画面表示用の文字列に変換する。 */
export function transactionTypeLabel(type: StockTransaction['type']) {
  switch (type) {
    case 'OpeningBalance': return '開始残高'
    case 'Inbound': return '入庫'
    case 'Outbound': return '出庫'
    case 'Adjustment': return '在庫調整'
    case 'Transfer': return '場所間移動'
  }
}

/** 取引日時をブラウザーの現地時刻で表示する。 */
export function formatTransactionDate(value: string) {
  return new Date(value).toLocaleString('ja-JP')
}

/** コード・名称・分類と在庫状態で一覧を絞り込む。 */
export function filterInventory(items: InventoryItem[], searchText: string, statusFilter: StockStatusFilter) {
  const search = searchText.trim().toLocaleLowerCase('ja-JP')
  return items.filter((item) =>
    [item.partCode, item.partName, item.partCategory]
      .some((value) => value.toLocaleLowerCase('ja-JP').includes(search))
    && (statusFilter === 'all' || stockStatus(item) === statusFilter))
}

/** 取引履歴をブラウザーの現地日付の範囲で絞り込む。境界日は含む。 */
export function filterTransactions(transactions: StockTransaction[], start: string, end: string) {
  if (start && end && start > end) return []
  return transactions.filter((transaction) => {
    if (!start && !end) return true
    const date = new Date(transaction.createdAtUtc)
    if (Number.isNaN(date.getTime())) return false
    const key = `${String(date.getFullYear()).padStart(4, '0')}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
    return (!start || key >= start) && (!end || key <= end)
  })
}

type CsvValue = string | number

function isSpreadsheetFormula(text: string) {
  for (const character of text) {
    if ('\t\r\n'.includes(character)) return true
    const code = character.codePointAt(0)!
    if (code < 32 || code === 127 || /\s/u.test(character)) continue
    return '=+-@＝＋－＠'.includes(character)
  }
  return false
}

function csvCell(value: CsvValue) {
  let text = String(value)
  // 表計算ソフトは先頭の空白を無視して文字列を数式として扱うことがある。
  if (typeof value === 'string' && isSpreadsheetFormula(text)) {
    text = `'${text}`
  }
  return `"${text.replaceAll('"', '""')}"`
}

function csv(rows: CsvValue[][]) {
  return '\uFEFF' + rows.map((row) => row.map(csvCell).join(',')).join('\r\n') + '\r\n'
}

/** 指定された在庫一覧をUTF-8 BOM付きCSV文字列にする。 */
export function inventoryCsv(items: InventoryItem[]) {
  return csv([
    ['部品コード', '部品名', '分類', '在庫数', '最低在庫数', '状態'],
    ...items.map((item) => [
      item.partCode, item.partName, item.partCategory || '未設定',
      item.quantity ?? '在庫記録なし', item.minimumStock ?? '—', stockStatusLabel(stockStatus(item)),
    ]),
  ])
}

/** 棚IDを表示名に変換し、nullは未割当として扱う。 */
export function locationLabel(id: number | null, shelves: { id: number, label: string }[]) {
  if (id === null) return '未割当'
  return shelves.find((shelf) => shelf.id === id)?.label ?? `棚 #${id}`
}

/** 指定された履歴を、場所と現地時刻を含むUTF-8 BOM付きCSV文字列にする。 */
export function transactionsCsv(transactions: StockTransaction[], shelves: { id: number, label: string }[] = []) {
  return csv([
    ['取引種別', '増減数', '取引日時（ブラウザーの現地時刻）', '理由', '場所', '移動先', '移動数'],
    ...transactions.map((transaction) => [
      transactionTypeLabel(transaction.type), transaction.quantityDelta,
      formatTransactionDate(transaction.createdAtUtc), transaction.reason || '—',
      transaction.locationKnown ? locationLabel(transaction.shelfId, shelves) : '不明',
      transaction.type === 'Transfer' ? locationLabel(transaction.destinationShelfId, shelves) : '—',
      transaction.type === 'Transfer' ? transaction.transferQuantity ?? '—' : '—',
    ]),
  ])
}

/** CSV文字列を指定したファイル名でダウンロードする。 */
export function downloadCsv(filename: string, content: string) {
  const url = URL.createObjectURL(new Blob([content], { type: 'text/csv;charset=utf-8' }))
  const link = document.createElement('a')
  link.href = url
  link.download = filename
  document.body.appendChild(link)
  link.click()
  link.remove()
  setTimeout(() => URL.revokeObjectURL(url), 0)
}
