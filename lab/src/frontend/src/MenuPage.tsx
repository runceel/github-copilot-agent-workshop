/** 利用できる画面へのメニューを表示する。 */
function MenuPage() {
  return (
    <>
      <h1>部品管理</h1>
      <p>使用する画面を選んでください。</p>
      <ul className="menu">
        <li>
          <a href="#/parts">部品マスター</a>
          <span>部品を登録し、部品名と分類を変更します。</span>
        </li>
        <li>
          <a href="#/inventory">在庫照会</a>
          <span>部品ごとの在庫数を確認します。</span>
        </li>
        <li>
          <a href="#/warehouses">倉庫・棚管理</a>
          <span>倉庫と棚を登録・名称変更します。</span>
        </li>
      </ul>
    </>
  )
}

export default MenuPage