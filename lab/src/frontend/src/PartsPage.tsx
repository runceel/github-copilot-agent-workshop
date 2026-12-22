import { useEffect, useState } from 'react'
import type { FormEvent } from 'react'
import { listParts, savePart } from './partsApi'
import type { Part } from './partsApi'

/** 部品マスターの検索、登録、編集を行う画面。 */
function PartsPage() {
  const [parts, setParts] = useState<Part[]>([])
  const [searchText, setSearchText] = useState('')
  const [editingCode, setEditingCode] = useState<string | null>(null)
  const [code, setCode] = useState('')
  const [name, setName] = useState('')
  const [category, setCategory] = useState('')
  const [minimumStock, setMinimumStock] = useState('')
  const [loading, setLoading] = useState(true)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const normalizedSearch = searchText.trim().toLocaleLowerCase('ja-JP')
  const filteredParts = parts.filter((part) =>
    [part.code, part.name, part.category]
      .some((value) => value.toLocaleLowerCase('ja-JP').includes(normalizedSearch)))

  useEffect(() => {
    const controller = new AbortController()
    listParts(controller.signal)
      .then(setParts)
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) {
          setError(cause instanceof Error ? cause.message : '一覧を取得できませんでした。')
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false)
      })
    return () => controller.abort()
  }, [])

  function resetForm() {
    setEditingCode(null)
    setCode('')
    setName('')
    setCategory('')
    setMinimumStock('')
  }

  function edit(part: Part) {
    setEditingCode(part.code)
    setCode(part.code)
    setName(part.name)
    setCategory(part.category)
    setMinimumStock(part.minimumStock === null ? '' : String(part.minimumStock))
    setError('')
    setMessage('')
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSaving(true)
    setError('')
    setMessage('')
    try {
      const saved = await savePart({
        code,
        name,
        category,
        minimumStock: minimumStock === '' ? null : Number(minimumStock),
      }, editingCode)
      setParts((current) => [...current.filter((part) => part.code !== saved.code), saved]
        .sort((left, right) => left.code < right.code ? -1 : left.code > right.code ? 1 : 0))
      resetForm()
      setMessage(`部品 ${saved.code} を保存しました。`)
    } catch (cause: unknown) {
      setError(cause instanceof Error ? cause.message : '保存できませんでした。')
    } finally {
      setSaving(false)
    }
  }

  return (
    <>
      <h1>部品マスター</h1>
      <p>部品の登録情報を確認し、部品名と分類を変更できます。</p>

      {error && <p role="alert" className="error">{error}</p>}
      {message && <p role="status" className="message">{message}</p>}

      <section aria-labelledby="list-heading">
        <h2 id="list-heading">登録済みの部品</h2>
        {loading ? <p role="status">読み込み中です。</p> : (
          <>
            <div className="list-filters">
              <label htmlFor="parts-search">部品を検索（コード・部品名・分類）</label>
              <input id="parts-search" type="search" value={searchText}
                onChange={(event) => setSearchText(event.target.value)} />
              <button type="button" onClick={() => setSearchText('')} disabled={searchText === ''}>
                検索をクリア
              </button>
            </div>
            <p role="status">{filteredParts.length}件 / {parts.length}件を表示</p>
            <div className="table-scroll">
              <table>
                <thead><tr><th>部品コード</th><th>部品名</th><th>分類</th><th className="number">最低在庫数</th><th>操作</th></tr></thead>
                <tbody>
                  {filteredParts.map((part) => (
                    <tr key={part.code}>
                      <td>{part.code}</td><td>{part.name}</td><td>{part.category || '未設定'}</td>
                      <td className="number">{part.minimumStock ?? '—'}</td>
                      <td><button type="button" disabled={saving} onClick={() => edit(part)}
                        aria-label={`${part.code} を編集`}>編集</button></td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {parts.length === 0 && !error && <p>登録された部品はありません。</p>}
              {parts.length > 0 && filteredParts.length === 0 && <p>条件に一致する部品はありません。</p>}
            </div>
          </>
        )}
      </section>

      <section aria-labelledby="form-heading">
        <h2 id="form-heading">{editingCode === null ? '部品の新規登録' : '部品の編集'}</h2>
        <form onSubmit={submit}>
          <fieldset disabled={saving || loading}>
            <label htmlFor="code">部品コード（必須）</label>
            <input id="code" value={code} onChange={(event) => setCode(event.target.value)}
              required readOnly={editingCode !== null} />
            {editingCode !== null && <p className="hint">登録した部品コードは変更できません。</p>}
            <label htmlFor="name">部品名（必須）</label>
            <input id="name" value={name} onChange={(event) => setName(event.target.value)} required />
            <label htmlFor="category">分類</label>
            <input id="category" value={category} onChange={(event) => setCategory(event.target.value)} />
            <label htmlFor="minimum-stock">最低在庫数（任意）</label>
            <input id="minimum-stock" type="number" min="0" step="1" value={minimumStock}
              onChange={(event) => setMinimumStock(event.target.value)} />
            <p className="hint">未設定の場合は不足状態を表示しません。</p>
            <div className="actions">
              <button type="submit">{saving ? '保存中…' : editingCode === null ? '登録' : '保存'}</button>
              {editingCode !== null && <button type="button" onClick={resetForm}>キャンセル</button>}
            </div>
          </fieldset>
        </form>
      </section>
    </>
  )
}

export default PartsPage
