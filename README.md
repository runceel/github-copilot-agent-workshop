# GitHub Copilot による既存アプリ改修ハンズオン

このハンズオンでは、架空の部品管理アプリを改修します。GitHub Copilot に調査から実装・テストまでを任せ、どこで人が判断するかを学びます。

今のアプリでは、部品の在庫を調べたり、倉庫に部品を入れたとき（入庫）や取り出したとき（出庫）にその数量を記録したりできます。今回は、倉庫担当の「この棚から必要な数を出せるか、出したら全部で何個残るかを、出庫前に知りたい」という相談に応えます。

5つの演習を、休憩と質疑を含めて180分で進める予定です。配布するのは改修前のアプリです。計画や変更記録、完成コードは演習中に Copilot が作成します。

初めての方は、このページで作業環境を準備します。準備済みの方は[受講者用ガイド](manual/README.md)から始めてください。

## 当日までに用意するもの

- Git と VS Code、GitHub Copilot を利用できる GitHub アカウント
- VS Code の GitHub Copilot で GPT-6 Luna（`gpt-6-luna`）を選び、ファイルの編集とターミナルの実行を許可できる環境
- .NET SDK 10.0.405 または同じ 10.0.4xx 系の新しいパッチ版、Node.js 26.13.1 以降の 26.x、npm 11.x
- NuGet と npm から依存パッケージを取得できるネットワーク接続

アプリは React、.NET 10、SQLite を使い、手元の PC で動きます。DB サーバーや Azure リソース、Custom Endpoint は不要です。

## 自分の作業用にクローンする

PowerShell で次のコマンドを実行します。ガイドはブラウザーで読み、VS Code ではアプリと業務資料が入った `lab` だけを開きます。

```powershell
git clone https://github.com/runceel/github-copilot-agent-workshop.git
Set-Location github-copilot-agent-workshop
code .\lab
```

`code` が使えない場合は、VS Code の「フォルダーを開く」で `lab` を選びます。ワークスペースの信頼を求められたら、取得元と内容を確認し、信頼できる場合にだけ続行します。

Git の管理情報は `lab` の一つ上にあります。`lab` を信頼した後、そのフォルダーも信頼するかどうかを聞かれることがあります。表示されたパスが今回クローンした `github-copilot-agent-workshop` を指し、内容を信頼できる場合にだけ続行します（英語表示では **Trust Folder & Continue**）。

VS Code で開くのは引き続き `lab` だけです。GitHub Copilot にサインインします。

`lab` 内の `README.md` は開発用の資料です。アプリの起動は演習1で Copilot に頼むので、ここではツールのバージョンを確認し、必要なパッケージを用意します。

VS Code のターミナルで、現在のフォルダーが `lab` であることを確認して実行します。

```powershell
dotnet --version
node --version
npm --version
dotnet restore .\Parts.slnx --locked-mode
npm --prefix .\src\frontend ci
```

各ツールのバージョンが上の条件を満たし、最後の2つのコマンドがエラーなく完了したら、[受講者用ガイド](manual/README.md)をブラウザーで開き、チャットを準備します。

講師は MarkdStage で[講師用スライド](slides/instructor.md)を開くと投影できます。進行メモは同じファイルの HTML コメントに記載しています。

## ライセンス

このリポジトリの教材とコードは [MIT License](LICENSE) で提供します。npm や NuGet から取得する依存パッケージには、それぞれのライセンスが適用されます。
