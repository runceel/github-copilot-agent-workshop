import { test } from 'node:test'
import assert from 'node:assert/strict'
import { LatestRequest } from '../src/latestRequest.ts'

// 中断に応じない要求も含め、完了順序をテストから制御する。
function deferred() {
  let resolve
  let reject
  const promise = new Promise((ok, fail) => { resolve = ok; reject = fail })
  return { promise, resolve, reject }
}

function handlers(events, label) {
  return {
    success: (value) => events.push(`${label}:success:${value}`),
    failure: (error) => events.push(`${label}:failure:${error.message}`),
    complete: () => events.push(`${label}:complete`),
  }
}

test('別部品の履歴が逆順に完了しても最新の結果だけを採用する', async () => {
  const requests = new LatestRequest()
  const old = deferred()
  const current = deferred()
  const events = []
  let oldSignal
  const first = requests.run((signal) => { oldSignal = signal; return old.promise }, handlers(events, 'P-1'))
  const second = requests.run(() => current.promise, handlers(events, 'P-2'))
  assert.equal(oldSignal.aborted, true)
  current.resolve('P-2履歴')
  await second
  old.resolve('P-1履歴')
  await first
  assert.deepEqual(events, ['P-2:success:P-2履歴', 'P-2:complete'])
})

test('古い失敗や終了処理は新しい取得中の表示を変更せず、最新の失敗だけ通知する', async () => {
  const requests = new LatestRequest()
  const old = deferred()
  const current = deferred()
  const events = []
  const first = requests.run(() => old.promise, handlers(events, 'old'))
  const second = requests.run(() => current.promise, handlers(events, 'current'))
  old.reject(new Error('古い失敗'))
  await first
  assert.deepEqual(events, [])
  current.reject(new Error('最新の失敗'))
  await second
  assert.deepEqual(events, ['current:failure:最新の失敗', 'current:complete'])
})

test('登録後の更新は古い履歴取得を無効化し、次の部品選択は古い更新を無効化する', async () => {
  const requests = new LatestRequest()
  const oldHistory = deferred()
  const refresh = deferred()
  const newHistory = deferred()
  const events = []
  const first = requests.run(() => oldHistory.promise, handlers(events, 'old'))
  const second = requests.run(() => refresh.promise, handlers(events, 'refresh'))
  oldHistory.resolve('古い履歴')
  await first
  const third = requests.run(() => newHistory.promise, handlers(events, 'new'))
  newHistory.resolve('新しい履歴')
  await third
  refresh.resolve('古い更新')
  await second
  assert.deepEqual(events, ['new:success:新しい履歴', 'new:complete'])
})

test('画面を離れた後の成功と失敗を無視する', async () => {
  for (const fail of [false, true]) {
    const requests = new LatestRequest()
    const pending = deferred()
    const events = []
    let signal
    const running = requests.run((value) => { signal = value; return pending.promise }, handlers(events, 'pending'))
    requests.cancel()
    assert.equal(signal.aborted, true)
    if (fail) pending.reject(new Error('中断'))
    else pending.resolve('遅い結果')
    await running
    assert.deepEqual(events, [])
  }
})
