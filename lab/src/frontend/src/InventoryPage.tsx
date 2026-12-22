import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { createStockTransaction, listInventory, listLocations, listShelves, listStockTransactions, listWarehouses, transferStock } from './inventoryApi'
import type { InventoryItem, NewStockTransaction, Shelf, StockLocation, StockTransaction, Warehouse } from './inventoryApi'
import {
  downloadCsv, filterInventory, filterTransactions, formatTransactionDate, inventoryCsv,
  locationLabel, shortageCount, stockStatus, stockStatusLabel, transactionsCsv, transactionTypeLabel,
} from './inventoryExport'
import type { StockStatusFilter } from './inventoryExport'
import { LatestRequest } from './latestRequest'

/** 在庫の照会、取引登録、場所間移動と履歴表示を行う画面。 */
function InventoryPage() {
  const [items, setItems] = useState<InventoryItem[]>([])
  const [searchText, setSearchText] = useState('')
  const [statusFilter, setStatusFilter] = useState<StockStatusFilter>('all')
  const [selectedCode, setSelectedCode] = useState<string | null>(null)
  const [transactions, setTransactions] = useState<StockTransaction[]>([])
  const [warehouses, setWarehouses] = useState<Warehouse[]>([])
  const [shelves, setShelves] = useState<Shelf[]>([])
  const [locations, setLocations] = useState<StockLocation[]>([])
  const [shelfId, setShelfId] = useState('')
  const [destinationShelfId, setDestinationShelfId] = useState('')
  const [transferQuantity, setTransferQuantity] = useState('')
  const [transferReason, setTransferReason] = useState('')
  const [locationsReady, setLocationsReady] = useState(false)
  const [historyStartDate, setHistoryStartDate] = useState('')
  const [historyEndDate, setHistoryEndDate] = useState('')
  const [type, setType] = useState<NewStockTransaction['type']>('Inbound')
  const [quantity, setQuantity] = useState('')
  const [reason, setReason] = useState('')
  const [loading, setLoading] = useState(true)
  const [loadingHistory, setLoadingHistory] = useState(false)
  const [inventoryReady, setInventoryReady] = useState(false)
  const [historyReady, setHistoryReady] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const historyRequests = useRef(new LatestRequest())
  const mounted = useRef(false)

  useEffect(() => {
    const controller = new AbortController()
    Promise.all([listInventory(controller.signal), listWarehouses(controller.signal).then(async (result) => ({
      warehouses: result,
      shelves: (await Promise.all(result.map((warehouse) => listShelves(warehouse.id, controller.signal)))).flat(),
    }))])
      .then(([result, places]) => {
        setItems(result)
        setWarehouses(places.warehouses)
        setShelves(places.shelves)
        setInventoryReady(true)
      })
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) {
          setError(cause instanceof Error ? cause.message : '在庫を取得できませんでした。')
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false)
      })
    return () => controller.abort()
  }, [])

  useEffect(() => {
    const requests = historyRequests.current
    mounted.current = true
    return () => {
      mounted.current = false
      requests.cancel()
    }
  }, [])

  async function selectPart(partCode: string) {
    setSelectedCode(partCode)
    setHistoryStartDate('')
    setHistoryEndDate('')
    setTransactions([])
    setLocations([])
    setLocationsReady(false)
    setShelfId('')
    setDestinationShelfId('')
    setHistoryReady(false)
    setLoadingHistory(true)
    setError('')
    setMessage('')
    await historyRequests.current.run(
      (signal) => Promise.all([listStockTransactions(partCode, signal), listLocations(partCode, signal)]),
      {
        success: ([result, updatedLocations]) => {
          setTransactions(result)
          setLocations(updatedLocations)
          setLocationsReady(true)
          setHistoryReady(true)
        },
        failure: (cause) => setError(cause instanceof Error ? cause.message : '取引履歴を取得できませんでした。'),
        complete: () => setLoadingHistory(false),
      },
    )
  }

  async function submitTransaction(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (selectedCode === null) return

    setSaving(true)
    setLoadingHistory(false)
    setError('')
    setMessage('')
    // 登録済みの場合、再取得の失敗を登録失敗と区別して二重登録を防ぐ。
    let registered = false
    await historyRequests.current.run(
      async (signal) => {
        await createStockTransaction(selectedCode, { type, quantity: Number(quantity), reason, shelfId: shelfId ? Number(shelfId) : null })
        registered = true
        if (signal.aborted) return null
        setQuantity('')
        setReason('')
        setMessage('在庫取引を登録しました。')
        setInventoryReady(false)
        setHistoryReady(false)
        setLocationsReady(false)
        return Promise.all([listInventory(signal), listStockTransactions(selectedCode, signal), listLocations(selectedCode, signal)])
      },
      {
        success: (result) => {
          if (result === null) return
          const [updatedItems, updatedTransactions, updatedLocations] = result
          setItems(updatedItems)
          setTransactions(updatedTransactions)
          setLocations(updatedLocations)
          setInventoryReady(true)
          setHistoryReady(true)
          setLocationsReady(true)
        },
        failure: (cause) => {
          if (registered) {
            setError(cause instanceof Error
              ? `取引は登録されましたが、最新の在庫と履歴を取得できませんでした。${cause.message}`
              : '取引は登録されましたが、最新の在庫と履歴を取得できませんでした。')
          } else {
            setError(cause instanceof Error ? cause.message : '在庫取引を登録できませんでした。')
          }
        },
      },
    )
    if (mounted.current) setSaving(false)
  }

  async function submitTransfer(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (selectedCode === null) return
    if (shelfId === destinationShelfId) {
      setError('移動元と移動先は異なる場所を指定してください。')
      return
    }
    setSaving(true)
    setError('')
    setMessage('')
    let registered = false
    await historyRequests.current.run(async (signal) => {
      await transferStock(selectedCode, {
        sourceShelfId: shelfId ? Number(shelfId) : null,
        destinationShelfId: destinationShelfId ? Number(destinationShelfId) : null,
        quantity: Number(transferQuantity), reason: transferReason,
      })
      registered = true
      if (signal.aborted) return null
      setTransferQuantity('')
      setTransferReason('')
      setMessage('在庫を移動しました。')
      setInventoryReady(false)
      setHistoryReady(false)
      setLocationsReady(false)
      return Promise.all([listInventory(signal), listStockTransactions(selectedCode, signal), listLocations(selectedCode, signal)])
    }, {
      success: (result) => {
        if (result === null) return
        setItems(result[0]); setTransactions(result[1]); setLocations(result[2])
        setInventoryReady(true); setHistoryReady(true); setLocationsReady(true)
      },
      failure: (cause) => setError(`${registered ? '移動は登録されましたが、最新の在庫と履歴を取得できませんでした。' : '在庫を移動できませんでした。'}${cause instanceof Error ? cause.message : ''}`),
    })
    if (mounted.current) setSaving(false)
  }

  const shelfOptions = shelves.map((shelf) => ({
    id: shelf.id,
    label: `${warehouses.find((warehouse) => warehouse.id === shelf.warehouseId)?.name ?? `倉庫 #${shelf.warehouseId}`} / ${shelf.name}`,
  }))
  const labelLocation = (id: number | null) => locationLabel(id, shelfOptions)
  const selectedItem = items.find((item) => item.partCode === selectedCode)
  const filteredItems = filterInventory(items, searchText, statusFilter)
  const invalidHistoryDateRange = historyStartDate !== '' && historyEndDate !== ''
    && historyStartDate > historyEndDate
  const filteredTransactions = filterTransactions(transactions, historyStartDate, historyEndDate)

  return (
    <>
      <h1>在庫照会</h1>
      <p>部品ごとの在庫数を確認し、入庫・出庫・在庫調整を登録できます。</p>

      {error && <p role="alert" className="error">{error}</p>}
      {message && <p role="status" className="message">{message}</p>}

      {loading ? <p role="status">読み込み中です。</p> : (
        <>
          <div className="list-filters">
            <label htmlFor="inventory-search">部品を検索（コード・部品名・分類）</label>
            <input id="inventory-search" type="search" value={searchText}
              onChange={(event) => setSearchText(event.target.value)} />
            <label htmlFor="inventory-status">在庫状態で絞り込み</label>
            <select id="inventory-status" value={statusFilter}
              onChange={(event) => {
                const value = event.target.value
                if (value === 'all' || value === 'shortage' || value === 'normal'
                  || value === 'pending' || value === 'unset') {
                  setStatusFilter(value)
                }
              }}>
              <option value="all">すべての状態</option>
              <option value="shortage">不足</option>
              <option value="normal">正常</option>
              <option value="pending">判定保留</option>
              <option value="unset">—（最低在庫数未設定）</option>
            </select>
            <button type="button" onClick={() => {
              setSearchText('')
              setStatusFilter('all')
            }} disabled={searchText === '' && statusFilter === 'all'}>
              条件をクリア
            </button>
          </div>
          <p role="status">{filteredItems.length}件 / {items.length}件を表示</p>
          <p>表示中の不足部品数: {inventoryReady ? `${shortageCount(filteredItems)}件` : '取得できません'}</p>
          <button type="button" disabled={!inventoryReady || saving}
            onClick={() => downloadCsv('inventory.csv', inventoryCsv(filteredItems))}>
            表示中の在庫一覧をCSV出力
          </button>
          <p className="hint">CSVは画面の検索・状態条件を適用した表示中の行です（UTF-8 BOM付き）。表計算ソフトの数式対策として一部の文字列にアポストロフィを付けます。</p>
          <div className="table-scroll">
            <table>
              <thead><tr><th>部品コード</th><th>部品名</th><th>分類</th><th className="number">在庫数</th><th className="number">最低在庫数</th><th>状態</th><th>操作</th></tr></thead>
              <tbody>
                {filteredItems.map((item) => (
                  <tr key={item.partCode}>
                    <td>{item.partCode}</td><td>{item.partName}</td><td>{item.partCategory || '未設定'}</td>
                    <td className="number">{item.quantity ?? '在庫記録なし'}</td>
                    <td className="number">{item.minimumStock ?? '—'}</td>
                    <td>{stockStatusLabel(stockStatus(item))}</td>
                    <td><button type="button" disabled={saving || loadingHistory}
                      onClick={() => void selectPart(item.partCode)}
                      aria-label={`${item.partCode} の取引を表示`}>取引</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
            {items.length === 0 && !error && <p>登録された部品はありません。</p>}
            {items.length > 0 && filteredItems.length === 0 && <p>条件に一致する部品はありません。</p>}
          </div>
        </>
      )}

      {selectedItem && (
        <section aria-labelledby="transaction-heading">
          <h2 id="transaction-heading">{selectedItem.partCode} の在庫取引</h2>
          <p>現在庫: {selectedItem.quantity ?? '在庫記録なし'}</p>
          <h3>場所別在庫</h3>
          {!locationsReady ? <p>場所別在庫を取得できません。</p> : (
            <ul>{locations.map((location) => (
              <li key={location.shelfId ?? 'unassigned'}>{location.shelfId === null ? '未割当' : `${location.warehouseName} / ${location.shelfName}`}: {location.quantity} 個</li>
            ))}</ul>
          )}
          <form onSubmit={submitTransaction}>
            <fieldset disabled={saving || loadingHistory || !locationsReady}>
              <label htmlFor="transaction-type">取引種別</label>
              <select id="transaction-type" value={type}
                onChange={(event) => {
                  const value = event.target.value
                  if (value === 'Inbound' || value === 'Outbound' || value === 'Adjustment') {
                    setType(value)
                  }
                }}>
                <option value="Inbound">入庫</option>
                <option value="Outbound">出庫</option>
                <option value="Adjustment">在庫調整</option>
              </select>

              <label htmlFor="transaction-location">場所</label>
              <select id="transaction-location" value={shelfId} onChange={(event) => setShelfId(event.target.value)}>
                <option value="">未割当</option>
                {shelfOptions.map((shelf) => <option key={shelf.id} value={shelf.id}>{shelf.label}</option>)}
              </select>
              <label htmlFor="transaction-quantity">
                {type === 'Adjustment' ? '増減数（正または負）' : '数量（正の整数）'}
              </label>
              <input id="transaction-quantity" type="number" step="1"
                min={type === 'Adjustment' ? undefined : 1}
                value={quantity} onChange={(event) => setQuantity(event.target.value)} required />

              <label htmlFor="transaction-reason">理由{type === 'Adjustment' ? '（必須）' : '（任意）'}</label>
              <input id="transaction-reason" value={reason}
                onChange={(event) => setReason(event.target.value)}
                required={type === 'Adjustment'} />
              <div className="actions">
                <button type="submit">{saving ? '登録中…' : '取引を登録'}</button>
              </div>
            </fieldset>
          </form>

          <h3>場所間移動</h3>
          <form onSubmit={submitTransfer}>
            <fieldset disabled={saving || loadingHistory || !locationsReady}>
              <p>移動元: {labelLocation(shelfId ? Number(shelfId) : null)}（上の場所で選択）</p>
              <label htmlFor="transfer-destination">移動先</label>
              <select id="transfer-destination" value={destinationShelfId} onChange={(event) => setDestinationShelfId(event.target.value)}>
                <option value="">未割当</option>
                {shelfOptions.map((shelf) => <option key={shelf.id} value={shelf.id}>{shelf.label}</option>)}
              </select>
              <label htmlFor="transfer-quantity">移動数（正の整数）</label>
              <input id="transfer-quantity" type="number" step="1" min="1" value={transferQuantity}
                onChange={(event) => setTransferQuantity(event.target.value)} required />
              <label htmlFor="transfer-reason">理由（任意）</label>
              <input id="transfer-reason" value={transferReason} onChange={(event) => setTransferReason(event.target.value)} />
              <button type="submit">移動を登録</button>
            </fieldset>
          </form>

          <h2>取引履歴（新しい順）</h2>
          <div className="history-filters">
            <label htmlFor="history-start-date">
              開始日
              <input id="history-start-date" type="date" value={historyStartDate}
                max={historyEndDate || undefined}
                onChange={(event) => setHistoryStartDate(event.target.value)} />
            </label>
            <label htmlFor="history-end-date">
              終了日
              <input id="history-end-date" type="date" value={historyEndDate}
                min={historyStartDate || undefined}
                onChange={(event) => setHistoryEndDate(event.target.value)} />
            </label>
            <button type="button" onClick={() => {
              setHistoryStartDate('')
              setHistoryEndDate('')
            }} disabled={historyStartDate === '' && historyEndDate === ''}>
              期間をクリア
            </button>
          </div>
          {invalidHistoryDateRange && (
            <p role="alert" className="error">開始日は終了日以前の日付を指定してください。</p>
          )}
          <button type="button" disabled={!historyReady || loadingHistory || saving || invalidHistoryDateRange}
            onClick={() => downloadCsv('transactions.csv', transactionsCsv(filteredTransactions, shelfOptions))}>
            表示中の取引履歴をCSV出力
          </button>
          <p className="hint">選択した部品の表示中の履歴を出力します（日付条件を適用、日時はブラウザーの現地時刻、UTF-8 BOM付き）。数式対策として一部の文字列にアポストロフィを付けます。</p>
          {loadingHistory ? <p role="status">履歴を読み込み中です。</p> : (
            <div className="table-scroll">
              <p role="status">{filteredTransactions.length}件 / {transactions.length}件を表示</p>
              <table>
                <thead><tr><th>取引種別</th><th className="number">増減数</th><th>場所</th><th>移動先</th><th>移動数</th><th>取引日時</th><th>理由</th></tr></thead>
                <tbody>
                  {filteredTransactions.map((transaction) => (
                    <tr key={transaction.id}>
                      <td>{transactionTypeLabel(transaction.type)}</td>
                      <td className="number">{formatDelta(transaction.quantityDelta)} 個</td>
                      <td>{transaction.locationKnown ? labelLocation(transaction.shelfId) : '不明'}</td>
                      <td>{transaction.type === 'Transfer' ? labelLocation(transaction.destinationShelfId) : '—'}</td>
                      <td>{transaction.type === 'Transfer' ? transaction.transferQuantity : '—'}</td>
                      <td>{formatTransactionDate(transaction.createdAtUtc)}</td>
                      <td>{transaction.reason || '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {transactions.length === 0 && <p>取引履歴はありません。</p>}
              {transactions.length > 0 && filteredTransactions.length === 0
                && !invalidHistoryDateRange && <p>指定した期間に取引履歴はありません。</p>}
            </div>
          )}
        </section>
      )}
    </>
  )
}

function formatDelta(value: number) {
  return value > 0 ? `+${value}` : value
}

export default InventoryPage