# Win_JapanMap_Evergine_Cesium

Windows 用の航空機地図です。起動時に Evergine の 保存した画面構成（初期は Wide）を開き、ライブ取得を開始します。CesiumJS、WebView2、新幹線のプロジェクトは使用しません。

[旧版との比較、地図・航空機の倍率設定と自動巡回の操作](RELEASE_6DAY_COMPARISON.md)

## 起動

.NET 10 SDK を導入した Windows で、リポジトリ直下から次を実行します。

~~~powershell
dotnet build Win_JapanMap_Evergine_Cesium.slnx -c Release
~~~

Desktop 以下の bin/Release/net10.0-windows10.0.17763/Win_JapanMap_Evergine_Cesium.exe をダブルクリックします。移動時は依存 DLL と JapanMap フォルダーを含め、出力フォルダー全体をコピーしてください。

## 航空機と設定

初回に D:\_codex\Win_JapanMap から AirMap の設定・視点・軌跡と航空機表示・空港ツアーの設定を D:\_codex\Win_JapanMap_Evergine_Cesium にコピーします。以後、設定ファイルは独立します。録画先、再生元など設定内のパスは引き継ぎます。初回に Airport の表示項目が全て無効なら航空機表示を有効にします。FR24 Relay が有効な場合は既存の取得方式に従い、接続済みのリレーを利用するか、同梱のリレーから Chrome を起動します。

- 画面上部で3画面と各単画面を選択できます。設定で地図・各視点の航空機表示・取得元・記録・再生速度を変更できます。上部の「地図」で地理院標準地図・写真地図・Esri・Bing を選択します。Esri と Bing は利用可能な認証情報が必要です。
- 「操作」から 1080p、1440p、2160p を選択できます。Wide の描画サイズを変更し、次回も保持します。
- 空港・湾岸モデルは JapanMap の GLB を読み込み、Wide の周辺市街地は対象地域で PLATEAU の近隣最大192タイルを取得します。展開後のバッファ容量に96 MiB の上限を設け、近い順に最大12タイルずつまとめて GPU に転送します。DoubleHeightEnableBit は街区内の各建物の基部を基準に適用します。
- Wide は display-resolution.json の HighResolution3DMapEnableBit が有効な場合、ズーム10以上で中心部に2段階細かい写真または地図を重ねます。移動中は基準解像度を使い、読み込みが完了すると差し替えます。ズーム11以上では中景と遠景に3段階、5段階低い地図・標高を使用します。
- 夜景は旧版の NL01、照明範囲の4画像、羽田の外壁灯995点を利用します。進入灯は1秒周期、滑走路端と進入角指示灯はカメラ方向に応じて GPU で制御します。航空機は左右の航法灯とストロボ、赤色ビーコンの5灯です。
- 「記録ファイル」または「記録フォルダー」を選び「再生」で過去データを開始します。「停止」で終了し「ライブ開始」で再接続します。
- 視点名をクリックし WASD で移動、矢印で回転と仰角、PageUp / PageDown でズームします。保存した視点は各画面のリストから呼び出せます。既存のカメラ位置は緯度経度、高度、俯角と方位から注視点に換算した近似です。
- 空港ツアーは Wide に加えて Detail と Airport にも反映されます。手動操作で追従が解除された場合は「ツアー追従」を有効にします。旋回は画面中央を中心とします。
- 各視点は独立した DX11 デバイスを使います。Wide は選択した解像度、Detail と Airport は 768×768 で描画します。スマートフォン遠隔操作、YouTube チャット操作、航空機を追う自動 Orbit は未接続です。

共通ライブラリは [開発・統合ガイド](CommonGeoRenderer.Benchmark/README.md) を参照してください。
