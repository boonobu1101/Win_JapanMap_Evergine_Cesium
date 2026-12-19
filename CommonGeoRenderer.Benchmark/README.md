# JapanMap ネイティブ描画検証

## 再現手順

リポジトリ直下で dotnet build Win_JapanMap.slnx -p:GeoPreview=true を実行。構成変更時は復元を省略しない。成功後 Win_JapanMap/bin/Debug/net10.0-windows10.0.17763/Win_JapanMap.exe に --geo-preview を付けて起動する。--photo で航空写真、--geo-smoke で全国8視点と低仰角4方向のGPU描画を読み戻した後に終了して一時フォルダの GeoSmoke-プロセスID.log に結果を残す。通常ビルドでは引数を解釈せず通常起動する。

初期位置は富士山。緯度,経度を入力し「移動」または Enter で移動する。「全国」は北緯34度・東経137度を中心に真上に近い視点にする。W/A/S/D で北西南東に各24画素、ホイールまたは PageUp / PageDown で0.5段階ずつズーム、矢印で回転と仰角、＋/−で高さ倍率を変更する。取得失敗時は R で再試行。中心は北緯19～47度・東経120～155度、ズーム4～14。通常の Wide と Airport には影響しない。

## Phase 4・5 航空機

検証ビルド後、通常の JapanMap と羽田中心の航空機用ウィンドウを同時起動する。

~~~powershell
dotnet build Win_JapanMap.slnx -p:GeoPreview=true
if ($LASTEXITCODE -eq 0) {
    .\Win_JapanMap\bin\Debug\net10.0-windows10.0.17763\Win_JapanMap.exe --geo-aircraft
}
~~~

地図のみの --geo-preview は併用しない。航空写真は --photo を追加。--esri は既存契約を使用する。通常画面のライブ・再生で共通の RenderedAircraftUpdated → JapanFlightVisibility → QueueAircraft を使用。通常画面の既存設定はそのままで、Evergine側には新幹線を送らない。既存データ源からの取得を追加で開始しない。入力処理中の待ちフレームは最新1件に限定する。

GeoAircraftAdapter は既存の AircraftType3DModelResolver と AircraftMeshFactory の Detailed メッシュ、配色を使用。GPUはモデル別に頂点を共有して最大128機ずつ描く。位置は地形と同じ局所座標、進行方位は真北基準の TrackDeg（欠損は北）、高度は ft × 0.3048。地上機は滑走路面高度を優先しDEMより下にならないようにする。空中高度不明・非表示は除外する。機体は地図記号として長さ40m以上、地上10画素・空中19画素以上を目安に拡大。実寸表示、ジオイド補正、ロール・ピッチは未対応。

### 再現と判定

- --geo-aircraft --geo-live-check は診断用に羽田中心のズーム8で起動する。通常の --geo-aircraft はズーム11。動く機体を含む3フレームで機体画素を検出し、バッファ再転送なしの補間フレームを10回確認すると一時フォルダーに GeoLive-プロセスID.log を書き、アプリは通常動作を続ける。動体が少ない場合は記録まで時間がかかる。
- --geo-preview --geo-smoke --aircraft-frame に保存済み Wide の recorded-frame.json または短い polling.jsonl を指定する。JSONLは先頭100行まで各行を独立した全件状態とし、検証用に125ms間隔で入力する。原記録の受信間隔や予測処理の再現は対象外。

### GPU補間とバッファ管理

既存の取得、補間、予測には変更を加えず、Evergine向けの変換開始だけを最大毎秒12回に制限する。WPFの描画タイミングで最新状態を採用し、通常は約83～200msかけて到達する。この分の表示遅延を伴う。補間が終わったら次の更新まで停止し、外挿しない。途中で更新が届く場合は直前の補間位置を次の始点にする。1秒を超える中断、2kmを超える位置の飛び、500mを超える高度差、モデル変更、消去後の再登場では新しい状態に直行する。

同一形状を128機単位でまとめ、動きと配色を別バッファに保持する。描画対象の変化したページの使用部分のみ書き込む。各機の始終点は倍精度の位置から地形と同じ局所座標に変換し、HLSLが経過時間を用いて位置、高度、機首方位を補間する。方位は最短回転で処理。画角と地形が固定された中間フレームでは描画対象の再分類や機体バッファの書き換えを行わない。カメラ定数と地形描画は残る。

### Phase 5 検証記録

D:\_codex\GeoLab に保存。数値はGPUに送るためアプリ側で書いたデータ量で、ドライバ内部の転送量やFPSを表さない。

|ログ|確認事項|
|---|---|
|motion-live.log|765機受信、122機描画要求、81機補間中、12回のインスタンス描画。10中間フレームで航空機データ再転送なし|
|motion-wide.log|607機中23機描画要求。初回の動き1104バイト、配色2576バイト。257機の同一形状試験は3回の描画。再度同じ状態なら0バイト、最後の1機のみ変更時48バイト|
|motion-jl3009.log|65入力、動きのある32区間全部で中間の画素ハッシュが両端と異なる。配色112バイト、動き3072バイト。消去・地形遮蔽・カメラ移動後の表示を確認|
|motion-tests.log|自動テスト970件合格、5件スキップ|

保存データの機体を使った追加試験では経度・緯度・高度を各8段階で動かし、GPU画素重心の単調な変化と静止基準位置との一致を確認。350度から10度への中間の機体輪郭は北向きと一致した。目視による滑らかさの評価と同条件のCPU・GPU・FPS比較は未実施。
## Phase 6 航空機の表示と夜景

上記の検証ビルドを --geo-aircraft で起動する。通常画面の Wide 設定を航空機データの更新時に反映する。新幹線は対象外。

- ラベルは既存の機種名変換を利用する。読みやすい表示では便名・機種と経路・高度・速度を分け、高度と速度は約1秒ごとに更新する。安定表示では直前の配置を優先し、周囲8候補に空きがないラベルは省略する。ラベル専用ヘリは機体を描かない。
- 通常航跡とパターン航跡は高度付きの履歴を使う。色、太さ、明るさを設定から取得し、機体側の端点は補間位置に追従する。
- 機種別の翼端位置に赤・緑の航法灯と白色の二連ストロボ、胴体に赤色ビーコンを配置する。点滅は機体キーで位相をずらす。
- 現在時刻とカメラ中心の太陽高度から空と地図の自動明度、夜景の強さを計算する。夜景有効時は強制夜間も使える。同梱の night-lights.bin を地形に重ね、市街地・空港の強度と広がりを個別に反映する。

CesiumJSとの相違点はラベルの衝突回避やロゴ表示、地上灯の表現。夜景は地形上の発光分布で、進入灯の個別点滅、視線方向別のPAPI、建物の窓は再現しない。

保存済み Wide の単一フレームを上記 --geo-smoke --aircraft-frame で指定すると、通常の機体試験に続き、各表示のオン・オフ、点滅、昼夜、市街地・空港別のGPU画素差と、補間中のラベル・航法灯・航跡の追従を検証する。ログの Wide 行は配置したラベル数、航跡の区間数、点滅消灯分を含む航空灯の描画要求数を示す。

## Phase 7  航空機の3画面表示

~~~powershell
dotnet build Win_JapanMap.slnx -p:GeoPreview=true
if ($LASTEXITCODE -eq 0) {
    .\Win_JapanMap\bin\Debug\net10.0-windows10.0.17763\Win_JapanMap.exe --geo-multi
}
~~~

通常の JapanMap に加えて、Evergine 検証ウィンドウに3つの視点を横並びで表示する。新幹線のデータは送らない。従来の単画面は --geo-aircraft。--geo-preview は通常の航空機データ配信を起動しないため、ライブ時には付けない。

|視点|初期表示|動作|
|---|---|---|
|Wide|日本広域 z5|Wide の設定で広域を俯瞰|
|Detail|羽田周辺 z9|航空機用に追加した拡大視点。Wide の設定を使い、空港ツアーのショット変更時に空港中心・方位・俯角・距離から視点を計算|
|Airport|羽田 z12|Airport の設定を使用。空港リストから別の空港にも切替可能|

Airport 画面が無効で、機体・ラベル・航跡・航空灯もすべて無効の場合は、3画面モード内で航空機の表示項目を Wide から引き継ぎ「航空機設定：Wide」と表示する。保存設定は書き換えない。地図の明るさ、文字サイズ、航跡幅は Airport 用の値を使う。

視点名をクリックするとキーボード操作の対象になる。WASD で移動、矢印で回転・仰角、PageUp / PageDown でズーム。各画面の緯度経度入力、空港選択、ズームや回転ボタンも使用可能。Detail を手動移動すると追従が解除される。「ツアー追従」で最新ショットに復帰する。CesiumJS のカメラの連続アニメーションや航空機 Orbit の完全な同期は行わない。

航空機の取得・フィルターは共通で、最新1件だけを待機させる。Wide と Detail は変換済みの機体配列を共用する。Airport の表示設定が異なる場合は同じ受信データを別に変換する。3視点で補間の開始時刻と描画フレーム時刻を合わせる。GPU デバイス、描画先、地形タイルキャッシュは視点別。各描画先は内部 768×768 で、ウィンドウに合わせて表示寸法を調整する。

### 再現試験

- --geo-multi --geo-live-check は通常の受信開始から8秒以降に、同じ時刻の3画面のGPU画素情報を一時フォルダーの GeoMultiLive-プロセスID.log に出力。各視点で動体と補間を確認すると GeoLive-プロセスID-視点名.log も作成する。
- --geo-preview --geo-multi --geo-smoke --aircraft-frame に羽田を含む recorded-frame.json を指定すると3画面を描画。1画面ずつ回転させ、他の2画面の画素ハッシュが一致することと空配信で全機が消えることを確認し、GeoMulti-プロセスID.log に出力して終了する。

## 全国表示と動的取得

[地理院タイル一覧](https://maps.gsi.go.jp/development/ichiran.html) の標準地図または全国最新写真と DEM10B PNG を利用。写真の低ズームは今回の実測では取得できたが、公式記載は14～18。欠損時は地図を青、標高を0mとして枚数を表示する。別サービスへの切替はない。

近景と最大3段階粗い遠景を各768×768画素で取得。地図とDEMは各層最大16組、並列度3、メモリ保持は96組まで。近景の周囲に128列ずつ間隔を広げた頂点を置き、1024×1024の一続きの地形にした。境界の24画素を混合し、最外周は空の色へ徐々に移す。遠景の地理情報の密度は低下する。

移動ごとに現在のメッシュでカメラを先に動かす。取得中の次の要求は最新の1件のみ保持。通信が遅い場合は仮の移動量を制限し、取得が完了すると追いつく。遠距離ジャンプでは途中の古い読み込み結果を表示しない。

## Esri World Imagery

検証ビルドで --geo-preview --esri を指定した時だけ既存の AirMap/settings.json の EsriApiKey と EsriBasemapSessionService を使用する。契約のセッション利用回数を消費し得る。World Imagery のメタデータから出典を取得し、Powered by Esri と併記する。地図は [Esri公式タイルサービス](https://developers.arcgis.com/rest/basemap-styles/service-data/) にセッションの Bearer ヘッダーで要求。DEM は国土地理院。セッション変更時にはメモリキャッシュを破棄。認証エラーでは一度再接続し、別サービスへは切り替えない。
標高は符号付き24ビットのcm値で、欠損コードは0mに置換。WGS84 ECEFから倍精度で原点を引き、局所東北上座標に変換する。標高は局所的な高さとして加算し、ジオイド補正は行わない。Evergine.Cesium GPUSubAllocatorを使い、3段階の格子を単一のインデックスバッファに保持。視距離と画素間隔の比で切り替える。CesiumCoordinator は使わずDX11の独自パスで描画する。

## 内部検証

標準地図・写真で富士山、東へ24画素、札幌、那覇、東京 z14、東京 z13、全国 z4、富士山の順でGPU読戻し。40ms間隔24回の移動中、標準地図14回、写真15回の地形更新を観測。各試験で最終位置が一致。仰角0.15ラジアン、4方向で最外周合計4129画素のRGBが空の色と各成分1以内で一致。全国表示の写真は地図4枚、DEM27枚欠損。Esri は模擬応答のみ。目視検査は未実施。
## 構成

通常の MainWindow は Wide と Airport の WebView2 を CesiumMapController で更新する。HTML の Idle 画像と EsriBasemapSessionService の期限管理は維持。検証窓は別起動経路。Abstractions はタイル座標と RGBA 転送契約、Wpf は子 HWND の寿命、Evergine は単一デバイスとスワップチェーンを管理する。取得とメッシュ準備はバックグラウンド、GPU転送と描画はUI上。WPF の重ね合わせには HWND の制限がある。

[デモ](https://github.com/EvergineTeam/CesiumDemo) f8db25b の旧 nightly を避け、[安定版](https://www.nuget.org/packages/Evergine.Cesium/2026.11.12.4) の依存指定に合わせ本体 2026.11.12.8、[Native](https://github.com/EvergineTeam/Cesium.NET) 2026.9.1.40。アドオンとバインディングの MIT 表記、本体 LICENSE.txt を個別に確認。配布前に第三者表示と利用条件を再確認する。デモ資産は未使用。

DX12 は DX12UploadBuffer.RefreshBuffer で NullReferenceException が再現し除外。次は公式 GraphicsPresenter とシーン初期化を含む経路で検証する。GPU Driven、シェーダーと資産の整合、ジオイド補正、Esri実接続の検証、設定切替、背景深度は未実装。

## 他アプリへの導入案

1. AirMap は CesiumMapController.UpdateAircraft の RenderedAircraft を ID、時刻、高度基準、姿勢を保持して変換する。Wide、Airport、Child、PinP、Mobile ごとにカメラと可視集合を分離する。
2. JRc は ShinkansenCesiumMapController.UpdateTrains の RenderedTrain と路線形状を変換する。JapanMap の ShinkansenTrainPayload の DisplayRouteProgress、Lat、Lon、ElevationMeters と照合し、欠損標高をゼロと扱わない。
3. 共通の動体契約を追加し、最新全件状態と順序付き削除・航跡を分離する。倍精度 ECEF 差分を ENU に変換後に単精度化する。同一デバイス内でモデルを共有し、カメラ別 LOD を検証する。航空機の基本描画を実装済み。灯火、ラベル、夜景は Phase 6 を参照。3視点同時表示は Phase 7 を参照。

## 性能記録

変更前 Release の31秒間、24標本の単純平均。CPU は論理 CPU 数で正規化したプロセスツリーの差分。新規・終了プロセスの端数を含まず、Working Set 合算には共有ページの重複があり得る。

|方式|CPU|Working Set MiB|Private MiB|
|---|---:|---:|---:|
|CesiumJS|16.48%|4811.60|6412.88|
|Evergine 同条件|未測定|未測定|未測定|

D:\_codex\GeoLab\baseline.csv と baseline.md に保存。時刻、カメラ、台数、LOD、キャッシュ、FPS 上限は未固定。性能比は算出しない。

Measure.ps1 に -RootId で本体 PID、-Output で未使用の出力ベースパス、-Seconds で86400または604800を指定すると24時間または168時間採取する。プロセス終了で採取も終了。長時間試験、GPU、VRAM、FPS、GC、通信、初回描画、画質、OBS、DPI、復旧、複数 GPU は未検証。
