# Evergine Cesium

Evergine.Cesium と Direct3D 11 を使った再利用可能な C# 地形・航空機描画コンポーネントです。Win_JapanMapで開発し、実データによる描画を検証しています。

## Projects

- `CommonGeoRenderer.Abstractions` — 地形・カメラ・航空機姿勢・表示設定の共通API
- `CommonGeoRenderer.Evergine` — Evergine.Cesiumを使った地形、GPUインスタンス描画、位置・高度・方位補間、ラベル、航跡、航空灯、昼夜表現
- `CommonGeoRenderer.Wpf` — WPFネイティブウィンドウへのDX11描画ホスト
- `CommonGeoRenderer.Benchmark` — 統合手順、既知の制約、計測ツール

## Build

```powershell
dotnet build CommonGeoRenderer.Evergine/CommonGeoRenderer.Evergine.csproj -c Release
dotnet build CommonGeoRenderer.Wpf/CommonGeoRenderer.Wpf.csproj -c Release
```

.NET 10 SDK、Windows、Evergine.Cesium NuGet 依存関係が必要です。Evergine描画とWPF hostはWindows/DX11向けです。

## Use

`CommonGeoRenderer.Native.TileRenderer` はひとつのネイティブウィンドウの描画先を所有します。`Initialize(hwnd, size)`、`Upload(mesh, rgba)`、`Draw(...)` の順で呼び、ウィンドウ破棄時に `Dispose()` します。複数視点にはRendererを視点ごとに作り、`AircraftPose` の同じ時刻のスナップショットを渡します。必要な地図タイルの取得と `TerrainMesh` の構築はホスト側で行います。

```csharp
var renderer = new TileRenderer();
renderer.Initialize(hwnd, 768);
renderer.Upload(mesh, rgba);
renderer.Style = style;
renderer.TransitionAircraft(poses, elapsedSeconds, interpolationSeconds);
renderer.Draw(yaw, tilt, distance, scale, verify: false, seconds: elapsedSeconds);
```

型・プロジェクトの使い方、統合例、現在の制限は [開発・統合ガイド](CommonGeoRenderer.Benchmark/README.md) を参照してください。

## Current scope

地形と描画エンジン、航空機描画部品を含みます。全国タイル取得、GSI・Esri認証、データフィード、空港ツアー、JapanMap独自設定はホストアプリ側の機能です。利用先アプリにそれぞれ接続処理を実装してください。鉄道車両の描画は含みません。
