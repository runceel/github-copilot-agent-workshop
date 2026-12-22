import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  filterInventory, filterTransactions, formatTransactionDate, inventoryCsv, shortageCount,
  transactionsCsv,
} from '../src/inventoryExport.ts'

// 在庫なし、ゼロ、最低在庫数未設定を同じ一覧で比較する。
const items = [
  { partCode: 'P-1', partName: 'ケーブル', partCategory: '電気', quantity: 0, minimumStock: 0, isBelowMinimum: true },
  { partCode: 'P-2', partName: 'ボルト', partCategory: '金具', quantity: null, minimumStock: 5, isBelowMinimum: null },
  { partCode: 'P-3', partName: 'ネジ', partCategory: '', quantity: 2, minimumStock: null, isBelowMinimum: null },
  { partCode: 'P-4', partName: 'ケーブル2', partCategory: '電気', quantity: 4, minimumStock: 5, isBelowMinimum: true },
]

test('不足件数と在庫CSVは同じ画面条件に従い、記録なしと0を区別', () => {
  const shown = filterInventory(items, ' ケーブル ', 'shortage')
  assert.equal(shortageCount(shown), 2)
  assert.equal(shortageCount(filterInventory(items, 'P-2', 'all')), 0)
  assert.equal(shortageCount(filterInventory(items, 'none', 'all')), 0)
  assert.equal(shown.length, 2)
  const output = inventoryCsv(filterInventory(items, 'P-', 'all'))
  assert.ok(output.startsWith('\uFEFF"部品コード"'))
  assert.match(output, /"P-1","ケーブル","電気","0","0","不足"\r\n/)
  assert.match(output, /"P-2","ボルト","金具","在庫記録なし","5","判定保留"\r\n/)
  assert.match(output, /"P-3","ネジ","未設定","2","—","—"\r\n/)
  assert.doesNotMatch(inventoryCsv(shown), /P-2|P-3/)
  assert.equal(inventoryCsv([]).split('\r\n').length, 2)
})

test('CSVは引用符・改行・カンマを保持し文字列の数式を無効化する', () => {
  const dangerous = ['=1+1', ' +2', '-3', '@SUM(A1)', '\ttext', '\rtext', '\ntext', '＝1']
  const records = dangerous.map((partName, i) => ({
    ...items[0], partCode: `P-${i}`, partName, partCategory: 'a,"b"\r\nc',
  }))
  const output = inventoryCsv(records)
  for (const value of dangerous) assert.ok(output.includes(`"'${value}"`), value)
  assert.ok(output.includes('"a,""b""\r\nc"'))
  assert.ok(!output.includes('"\'0"'))
  assert.ok(!output.includes('"\'ケーブル"'))
})

test('履歴CSVは画面と同じ現地日付の条件、順序、日時と符号付き数値を使う', () => {
  const transactions = [
    { id: 2, partCode: 'P-1', type: 'Adjustment', quantityDelta: -3, createdAtUtc: '2026-12-17T12:00:00', reason: '=2+2' },
    { id: 1, partCode: 'P-1', type: 'Inbound', quantityDelta: 5, createdAtUtc: '2026-12-16T12:00:00', reason: null },
  ]
  assert.deepEqual(filterTransactions(transactions, '2026-12-17', ''), [transactions[0]])
  assert.deepEqual(filterTransactions(transactions, '', '2026-12-16'), [transactions[1]])
  assert.deepEqual(filterTransactions(transactions, '2026-12-17', '2026-12-17'), [transactions[0]])
  assert.deepEqual(filterTransactions(transactions, '2026-12-18', '2026-12-17'), [])
  assert.deepEqual(filterTransactions(transactions, '', ''), transactions)
  const output = transactionsCsv(filterTransactions(transactions, '2026-12-17', ''))
  assert.ok(output.includes(`"在庫調整","-3","${formatTransactionDate(transactions[0].createdAtUtc)}","'=2+2"`))
  assert.doesNotMatch(output, /"入庫"/)
  assert.match(transactionsCsv(transactions), /"入庫","5",.*,"—","不明","—","—"/)
})

test('移動履歴CSVは場所、移動先、移動数と旧履歴の場所不明を出力し数式を無効化する', () => {
  const rows = [
    { type: 'Transfer', quantityDelta: 0, createdAtUtc: '2026-12-17T12:00:00', reason: null,
      locationKnown: true, shelfId: null, destinationShelfId: 7, transferQuantity: 3 },
    { type: 'Inbound', quantityDelta: 1, createdAtUtc: '2026-12-17T12:00:00', reason: null,
      locationKnown: false, shelfId: null, destinationShelfId: null, transferQuantity: null },
  ]
  const output = transactionsCsv(rows, [{ id: 7, label: '=倉庫 / 棚' }])
  assert.match(output, /"場所間移動","0",.*,"未割当","'=倉庫 \/ 棚","3"/)
  assert.match(output, /"入庫","1",.*,"不明","—","—"/)
})
