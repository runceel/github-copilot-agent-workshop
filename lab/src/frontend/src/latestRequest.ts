type RequestHandlers<T> = {
  success: (value: T) => void
  failure: (error: unknown) => void
  complete?: () => void
}

/** 競合する非同期要求のうち、最後に開始した要求の結果だけを通知する。 */
export class LatestRequest {
  private current: AbortController | null = null

  /** 実行中の要求を中断し、後から完了しても通知しないようにする。 */
  cancel() {
    this.current?.abort()
    this.current = null
  }

  /** 以前の要求を無効化して新しい要求を開始する。 */
  async run<T>(task: (signal: AbortSignal) => Promise<T>, handlers: RequestHandlers<T>) {
    this.cancel()
    const controller = new AbortController()
    this.current = controller
    try {
      const value = await task(controller.signal)
      // 中断に対応しない処理でも古い結果を反映しない。
      if (this.current === controller) handlers.success(value)
    } catch (error: unknown) {
      if (this.current === controller) handlers.failure(error)
    } finally {
      if (this.current === controller) {
        this.current = null
        handlers.complete?.()
      }
    }
  }
}
