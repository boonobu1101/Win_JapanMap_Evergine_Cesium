# Evergine Cesium 開発・統合ガイド

このリポジトリは再利用可能な地形と航空機の描画コンポーネントを含みます。共通API、Evergine.Cesiumの描画実装、WPFホストの役割は親READMEを参照してください。

## Build

リポジトリ直下で個別にビルドします。

```powershell
dotnet build CommonGeoRenderer.Abstractions/CommonGeoRenderer.Abstractions.csproj -c Release
dotnet build CommonGeoRenderer.Evergine/CommonGeoRenderer.Evergine.csproj -c Release
dotnet build CommonGeoRenderer.Wpf/CommonGeoRenderer.Wpf.csproj -c Release
```

.NET 10 SDKが必要です。EvergineのDirect3D 11描画とWPF hostはWindows向けです。

## 画面とGPUリソース

各ビューにつき1個の `CommonGeoRenderer.Native.TileRenderer` を作成します。初期化時にビューのHWNDを渡し、地形メッシュとRGBA画像をアップロードして、描画フレームごとにカメラと表示設定を更新します。閉じるときに破棄してください。

```csharp
var renderer = new TileRenderer();
renderer.Initialize(hwnd, 768);
renderer.Upload(mesh, rgba);
renderer.Style = style;
renderer.TransitionAircraft(poses, elapsedSeconds, interpolationSeconds);
renderer.Draw(yaw, tilt, distance, scale, verify: false, seconds: elapsedSeconds);
renderer.Dispose();
```

Wide・Detail・Airportなど複数ビューでは、同じ航空機スナップショットと時刻を各Rendererに渡します。Renderer・DX11 device・swap chain・描画先はビューごとに独立します。航空機の地理座標から各ビューに対するローカル座標変換とGPUバッチ化を行います。

## 責任の境界

このリポジトリは地形・航空機の描画部品を提供します。全国地図タイルのダウンロード、GSI/Esriの認証と利用条件、アプリ設定との接続、既存の航空機データ取得、運行データはホストアプリが担当します。地形APIの戻り値を `TerrainMesh` とRGBAに変換して `Upload` に渡してください。鉄道車両は対象外です。

## 表示機能

- ECEF座標とENUローカル座標による地形描画
- 機体位置・高度・方位のGPU補間とインスタンス描画
- 高度・時刻・機種を含む航空機ラベルと航跡
- 翼端灯、ストロボ、ビーコン
- 太陽高度による昼夜変化とホスト提供の夜景画像

表示スタイルは `CommonGeoRenderer.FlightStyle` で指定します。ラベルの文字画像はホスト側からラスター化関数を提供します。

## 依存パッケージ

- Evergine.Cesium 2026.11.12.4
- Evergine.Cesium 本体 2026.11.12.8
- Cesium Native 2026.9.1.40

Direct3D 12経路は現時点で未対応です。NuGet依存の配布時には各コンポーネントのライセンスと第三者表示を確認してください。
