type ApiProblem = {
  title?: string
  errors?: Record<string, string[]>
}

/** APIのJSON応答を読み取り、エラー応答は画面に表示できる例外に変換する。 */
export async function readResponse<T>(response: Response): Promise<T> {
  if (!response.ok) {
    const contentType = response.headers.get('content-type') ?? ''
    if (contentType.includes('json')) {
      const problem: ApiProblem = await response.json()
      const details = Object.values(problem.errors ?? {}).flat().join(' ')
      throw new Error(details || problem.title || `APIエラー（${response.status}）`)
    }
    throw new Error(`APIエラー（${response.status}）。バックエンドの起動状態を確認してください。`)
  }
  return response.json()
}