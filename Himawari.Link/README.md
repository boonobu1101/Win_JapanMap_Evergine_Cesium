# Himawari.Link

Win Hima Air の観測を地図アプリで使う .NET 10 ライブラリ。JapanMap が参照するソースと同じものです。通信クライアント、Direct3D 11 用の HLSL、定数バッファを作る C# を含みます。外部パッケージは不要です。

## 組み込み

`dotnet build Himawari.Link.csproj -c Release` でビルドできます。地図アプリからプロジェクト参照を追加するか、出力された DLL を参照します。HLSL は DLL 内に埋め込まれ、利用時に文字列として取り出せます。実行中に送受信するのは観測情報だけです。

- Win Hima Air が観測時刻の選択、気象データの展開、雨雪判定、風の補間を行います。同じ PC、同じ Windows ユーザーで「地図アプリへ雲を配信」を有効にしてください。記録元で「雨と雪を地図に重ねる（推定）」をオンにして保存した時刻を使います。
- 地図側で用意するのはカメラ座標、地形・建物の深度、GPU デバイス、描画先、時刻です。デバイス作成や地図の取得機能は含みません。シェーダーは初回にコンパイルして再利用します。

## 受信の例

~~~csharp
using Himawari.Link;

var client = new HimawariCloudClient();
var area = new CloudRegion(138, 34, 141, 37, 300, 300);
var frame = await client.RequestAsync(area, null, CancellationToken.None, includeWeather: true);
if (frame.Status == "ok")
{
    var centre = frame.SampleWeather(150, 150);
    Console.WriteLine($"{frame.ObservedAt:O} {centre}");
}
~~~

- 範囲は西経度、南緯度、東経度、北緯度の順で、日本付近の経度・緯度は正です。幅と高さはそれぞれ1～1024。1地点では `CloudRegion.Point(経度, 緯度)` を使います。
- 既定は雲のみ。雨雪・風だけ欲しい場合は `weatherOnly: true` を指定します。この場合、雲用の `Sample()` は呼び出せません。両方を要求する場合は `includeWeather: true` を指定します。
- 同じ領域・寸法・対象なら約1分ごとに直前の `frame.Frame` を第2引数に渡します。`unchanged` なら既存の GPU テクスチャを維持します。範囲や対象が変わったら識別子を破棄し、前の要求をキャンセルします。切断時の再試行は JapanMap では約10秒です。`outside` や `unavailable`、通信失敗時は古い表示を消します。
- `Rgba` と `Weather` は左上が北西、画素中心でサンプリングする RGBA8 です。GPU では `R8G8B8A8_UNorm`、1行は幅×4バイト。sRGB 変換は行いません。
- 雲は順に雲頂高、厚さ、明るさ、密度。正規化後の R に20,000、G に12,000を掛けるとメートルになります。A が0なら雲なしです。
- `enhanceVisible: true` で、対応する配信元が昼間の同時刻の可視画像（B03）を明るさと密度に合成します。高度・厚さは共通です。夜間や従来の配信元でも同じ形式で受信できます。
- 気象の R と G は雨と雪の強さで、0～1の表示用です。B と A は東・北への風速で、バイト値から128を引いて4で割ると m/s になります。風がない場合は両方128です。地点の観測欠測と静穏は数値では区別できません。
- `WeatherAvailable` が false の場合は同時刻の降水がありません。`Weather` が null の場合は気象の描画を省きます。降水のない矩形はテクスチャ全体を省略します。風だけを確認したい地点は1地点要求で取得します。`WindAvailable` は格子全体の風情報の有無です。

## 描画手順

座標は地図原点を基準に X が東、Y が北、Z が上のメートル単位です。緯度・経度は度です。行ベクトルでビュー行列と透視投影行列を掛けたものを `matrix` に渡します。Unity など別の軸や行列規約を使う場合は変換が必要です。

|描画|リソースと呼び出し|
|---|---|
|地表着色|地形の PS で `Texture2D<float4> precipitation : register(t35);` と `SamplerState linearClamp : register(s0);` の宣言後に `HimawariGpu.SurfaceShader` を連結。関数 `HimawariSurface` に地表色、経度緯度、倍率適用前の標高、明るさ、境界、強さを渡します。境界は (西, 北, 1/(東−西), 1/(南−北))。標高0 m 付近は海面・欠測として着色を抑えます。|
|雲|地形と建物の後に `CloudShader` の VS と PS を使います。`WriteCloudConstants` で float4×7（`HimawariGpu.CloudConstantCount`）を作り両ステージの b10 に設定。PS の t33 に雲、t34 に深度、s0 に LinearClamp を設定。深度を出力先から外して三角形を3頂点で描き、深度の読み取りを解除します。|
|雨雪|雲の後に `FallShader` の VS と PS を使います。`WriteFallConstants` で float4×7 を作り VS の b11 に設定。VS の t35 に気象、s0 に LinearClamp。PS の t36 に `CreateStreakNoise()` の128×64 R8_UNorm、s4 に LinearWrap。深度テストは地形に合わせて通常または逆Z、深度書き込みなし。頂点バッファなしで `Draw(HimawariGpu.FallVertexCount, 0)` を1回実行します。|

VS と PS はそれぞれエントリーポイント `VS` と `PS`、プロファイル `vs_5_0` と `ps_5_0` です。三角形リストを使い、雲と雨雪は乗算済みアルファ合成（One, InverseSourceAlpha）で RGB のみ更新します。

`WeatherUv` は地図原点の経度・緯度と要求範囲から気象用の UV 変換を作ります。`WriteFallConstants` の眼点は地図原点と同じ局所座標、時間は単調増加する秒、幅・高さは出力ピクセル、強さは0～2、夜間係数は0～1です。時刻を固定すると同じ位置を再現できます。定数配列は再利用してください。

JapanMap ではカメラが固定されたときに雲と地形の色・深度を再利用し、降水だけをその上に合成します。俯瞰、降水のない付近、視野外、非表示の画面ではアニメーション用の描画を止めます。地図側の実装例は JapanMap の `CommonGeoRenderer.Evergine/PrecipitationPass.cs`、`HimawariPass.cs`、`TerrainPass.cs`、`Desktop/HimawariLayer.cs` を参照してください。
