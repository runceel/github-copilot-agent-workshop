import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import {
  createShelf, createWarehouse, listShelves, listWarehouses, renameShelf, renameWarehouse,
} from './inventoryApi'
import type { Shelf, Warehouse } from './inventoryApi'

type WarehouseWithShelves = Warehouse & { shelves: Shelf[] }

/** 倉庫と所属する棚の登録・名称変更を行う画面。 */
function WarehousePage() {
  const [warehouses, setWarehouses] = useState<WarehouseWithShelves[]>([])
  const [name, setName] = useState('')
  const [shelfNames, setShelfNames] = useState<Record<number, string>>({})
  const [editing, setEditing] = useState<string | null>(null)
  const [editName, setEditName] = useState('')
  const [loading, setLoading] = useState(true)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const mounted = useRef(false)

  async function load(signal?: AbortSignal) {
    const result = await listWarehouses(signal)
    return Promise.all(result.map(async (warehouse) => ({
      ...warehouse, shelves: await listShelves(warehouse.id, signal),
    })))
  }

  useEffect(() => {
    const controller = new AbortController()
    mounted.current = true
    load(controller.signal).then(setWarehouses).catch((cause: unknown) => {
      if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : '倉庫を取得できませんでした。')
    }).finally(() => {
      if (!controller.signal.aborted) setLoading(false)
    })
    return () => { mounted.current = false; controller.abort() }
  }, [])

  async function save(operation: () => Promise<unknown>) {
    setSaving(true)
    setError('')
    setMessage('')
    // 保存後の一覧再取得だけが失敗した場合を保存失敗と区別する。
    let saved = false
    try {
      await operation()
      saved = true
      if (!mounted.current) return
      setName('')
      setShelfNames({})
      setEditing(null)
      setMessage('保存しました。')
      setWarehouses(await load())
    } catch (cause) {
      if (mounted.current) setError(`${saved ? '保存しましたが、一覧を更新できませんでした。' : '保存できませんでした。'}${cause instanceof Error ? cause.message : ''}`)
    } finally {
      if (mounted.current) setSaving(false)
    }
  }

  function submitWarehouse(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void save(() => createWarehouse(name))
  }

  return (
    <>
      <h1>倉庫・棚管理</h1>
      <p>倉庫と、倉庫に所属する棚を登録・名称変更できます。</p>
      {error && <p role="alert" className="error">{error}</p>}
      {message && <p role="status" className="message">{message}</p>}
      <form onSubmit={submitWarehouse}>
        <fieldset disabled={saving || loading}>
          <label htmlFor="warehouse-name">倉庫名</label>
          <input id="warehouse-name" value={name} onChange={(event) => setName(event.target.value)} required />
          <button type="submit">倉庫を登録</button>
        </fieldset>
      </form>
      {loading ? <p role="status">読み込み中です。</p> : warehouses.map((warehouse) => (
        <section key={warehouse.id}>
          <h2>{warehouse.name}</h2>
          <button type="button" disabled={saving} onClick={() => {
            setEditing(`w${warehouse.id}`); setEditName(warehouse.name)
          }}>倉庫名を変更</button>
          {editing === `w${warehouse.id}` && (
            <form onSubmit={(event) => { event.preventDefault(); void save(() => renameWarehouse(warehouse.id, editName)) }}>
              <label>新しい倉庫名<input value={editName} onChange={(event) => setEditName(event.target.value)} required /></label>
              <button disabled={saving}>保存</button>
              <button type="button" disabled={saving} onClick={() => setEditing(null)}>キャンセル</button>
            </form>
          )}
          <ul>{warehouse.shelves.map((shelf) => (
            <li key={shelf.id}>
              {shelf.name}{' '}
              <button type="button" disabled={saving} onClick={() => {
                setEditing(`s${shelf.id}`); setEditName(shelf.name)
              }}>棚名を変更</button>
              {editing === `s${shelf.id}` && (
                <form onSubmit={(event) => { event.preventDefault(); void save(() => renameShelf(warehouse.id, shelf.id, editName)) }}>
                  <label>新しい棚名<input value={editName} onChange={(event) => setEditName(event.target.value)} required /></label>
                  <button disabled={saving}>保存</button>
                  <button type="button" disabled={saving} onClick={() => setEditing(null)}>キャンセル</button>
                </form>
              )}
            </li>
          ))}</ul>
          <form onSubmit={(event) => {
            event.preventDefault()
            void save(() => createShelf(warehouse.id, shelfNames[warehouse.id] ?? ''))
          }}>
            <label>{warehouse.name}の新しい棚
              <input value={shelfNames[warehouse.id] ?? ''}
                onChange={(event) => setShelfNames({ ...shelfNames, [warehouse.id]: event.target.value })} required />
            </label>
            <button disabled={saving}>棚を登録</button>
          </form>
        </section>
      ))}
    </>
  )
}

export default WarehousePage
