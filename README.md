# LiveAnnouncer(配信告知ツール)

OBS で配信を始めたら、YouTube / Twitch の配信 URL・タイトル入りの **X(Twitter)投稿画面を自動で開く** Windows ツールです。
内容を確認して「ポスト」を押すだけで告知できます。

- X の API は使いません(開発者登録・料金不要)
- YouTube は API キー不要(チャンネルの `/live` ページと公式 oEmbed から取得)
- Twitch は公式 API(Helix)。デバイスコード方式でログイン(Public クライアント、シークレット不要、スコープなし)
- 告知する配信先は「自動(OBS の配信先で判断)/ YouTube / Twitch / 両方」
- 告知文はテンプレートで自由に(`{title}` `{url}` `{channel}` `{game}` `{youtube}` `{twitch}` `{date}` `{time}`)
- タスクトレイに常駐。Windows 起動時の自動開始にも対応
- OBS の WebSocket(v5)で配信開始を検知。同じ PC の OBS ならパスワード入力不要
- 自動アップデート(署名検証済みのファイルだけ適用)

## ダウンロード

[Releases](../../releases/latest) から `LiveAnnouncer-vX.Y.Z.zip` をダウンロードして展開し、
`LiveAnnouncer.exe` を起動してください。

- 動作環境: Windows 10 / 11(.NET Framework 4.8。追加インストール不要)
- 初回に「WindowsによってPCが保護されました」と出た場合は「詳細情報」→「実行」
- OBS の「ツール → WebSocket サーバー設定」で WebSocket サーバーを有効にしてください

使い方の詳細は [README.txt](README.txt) を見てください。

## ビルド

```
dotnet build src/LiveAnnouncer.csproj -c Release
```

`dist/` に `LiveAnnouncer.exe` が出力されます。
`v*` のタグを push すると GitHub Actions がビルド・署名して Releases に公開します。

- 自動アップデート: Release の `latest.json`(バージョン・SHA-256・RSA 署名)を確認し、
  `src/Updater.cs` に埋め込んだ公開鍵で検証できた exe だけを適用します。
  署名用の秘密鍵は GitHub Actions の Secret `UPDATE_SIGNING_KEY`(XML を base64 にしたもの)に置きます。
- アイコンは `tools/make-icon.ps1` で生成しています。

## ライセンス

[GNU General Public License v3.0](LICENSE)(GPL-3.0)

v1.1.0 までは MIT License で公開していました。次のバージョンから GPL-3.0 になります。
