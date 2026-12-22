import { useEffect, useState } from 'react'
import InventoryPage from './InventoryPage'
import MenuPage from './MenuPage'
import PartsPage from './PartsPage'
import WarehousePage from './WarehousePage'
import './App.css'

// URLの # 以降で画面を切り替える。ブラウザーの「戻る」と再読み込みでも同じ画面を表示できる。
const pages = {
  '#/parts': { title: '部品マスター', Page: PartsPage },
  '#/inventory': { title: '在庫照会', Page: InventoryPage },
  '#/warehouses': { title: '倉庫・棚管理', Page: WarehousePage },
}

type PagePath = keyof typeof pages

function isPagePath(hash: string): hash is PagePath {
  return Object.hasOwn(pages, hash)
}

function useHash() {
  const [hash, setHash] = useState(window.location.hash)
  useEffect(() => {
    const update = () => setHash(window.location.hash)
    window.addEventListener('hashchange', update)
    return () => window.removeEventListener('hashchange', update)
  }, [])
  return hash
}

/** URLに応じた画面とメニューへのナビゲーションを表示する。 */
function App() {
  const hash = useHash()
  const page = isPagePath(hash) ? pages[hash] : null

  useEffect(() => {
    document.title = page ? `${page.title} | 部品管理` : '部品管理'
  }, [page])

  return (
    <main>
      {page && <nav><a href="#/">← メニューへ戻る</a></nav>}
      {page ? <page.Page /> : <MenuPage />}
    </main>
  )
}

export default App