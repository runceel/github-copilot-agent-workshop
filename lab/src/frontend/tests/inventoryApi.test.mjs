import { test } from 'node:test'
import assert from 'node:assert/strict'
import { createStockTransaction, transferStock } from '../src/inventoryApi.ts'

test('入庫と移動に選択した棚と未割当の場所を送る', async () => {
  // 実通信せず送信内容を確認し、テスト後に共有のfetchを復元する。
  const originalFetch = globalThis.fetch
  const calls = []
  globalThis.fetch = async (url, options) => {
    calls.push({ url, body: JSON.parse(options.body) })
    return new Response('{}', { status: 201, headers: { 'Content-Type': 'application/json' } })
  }
  try {
    await createStockTransaction('部品 1', { type: 'Inbound', quantity: 3, reason: '', shelfId: 7 })
    await transferStock('部品 1', { sourceShelfId: 7, destinationShelfId: null, quantity: 2, reason: '移動' })
    assert.equal(calls[0].url, '/api/inventory/%E9%83%A8%E5%93%81%201/transactions')
    assert.deepEqual(calls[0].body, { type: 'Inbound', quantity: 3, reason: '', shelfId: 7 })
    assert.deepEqual(calls[1].body, { sourceShelfId: 7, destinationShelfId: null, quantity: 2, reason: '移動' })
  } finally {
    globalThis.fetch = originalFetch
  }
})
