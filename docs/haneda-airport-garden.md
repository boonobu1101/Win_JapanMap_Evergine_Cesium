# 羽田エアポートガーデンと第3ターミナルの連絡施設

羽田の詳細モデル（`HanedaDetailEnableBit`）と旅客ターミナル地区（`terminals`）がともに有効なとき、`HanedaTerminalDetail.Garden*.cs` が建物と外構を既存の旅客施設メッシュに加える。夜間照明、影、高さの倍率は旅客施設と共通。客室の点灯は位置から決め、カメラを切り替えても同じ窓が点灯する。表示中の地図や航空写真の選択は変えない。

## 形状と接続

- ガーデンの低層部には商業施設、ホールの屋根、採光部を置いた。多摩川に沿う折れた客室棟と空港側の棟は軒高と屋上設備の段数が異なる。プレミアの横長窓と濃色帯、グランドの連続する角窓、屋上の設備目隠し、冷却ファンを描き分けた。縦書きのホテル名と英字の館名、乗り場番号は線を立体化した文字。
- ホテルの最上部に12階の「泉天空の湯 羽田空港」を置いた。川側のガラス張りの部分を二つに分け、奥に引いた木調格子、露天風呂の水面、縁、手すりを設けた。
- 第3ターミナル（T3）から延びる既存の2階歩廊は幅約15 m、床高7 m、屋根高13.75 m。二つの曲がり角に合わせてガーデンの入口まで側窓、屋根、梁、橋脚を追加した。ガーデンのバスターミナルは多摩川側のAに1～10番、空港側のBに11～15番を配置した。
- T3の1階には乗り場、進入路、車寄せを置き、上部のガラス歩廊を既存の建物につないだ。P5の進入ランプと環八通り中央の羽田連絡道路は勾配と橋脚を付けた。ホテル外周には駐車区画、バス待機場、車道、植栽、川沿いの歩道と護岸を配置した。多摩川スカイブリッジの川を渡る部分は含めない。
- P5は丸い両端を持つ斜めの外周に沿って9層分の開口と柱を割り付けた。既存の `haneda-terminals.glb` からは旧P5の矩形の壁、屋根、窓帯に一致する70三角形だけを詳細表示の間、描画対象から外す。接続歩廊を残し、元の頂点、材質、ファイルは変更しない。

## 資料と再現精度

- 国土交通省 [Project PLATEAU](https://www.mlit.go.jp/plateau/open-data/) の3D都市モデル「東京都大田区」2025年度、建築物LOD2を加工。 [建築物タイルのカタログ](https://api.plateauview.mlit.go.jp/datacatalog/3dtiles/13111-bldg-maxlod2-latest/tileset.json) の [参照した版](https://assets.cms.plateau.reearth.io/assets/a9/ea2016-3ecc-4dc4-84f8-488b13f2816b/13111_ota-ku_pref_2025_citygml_1_op_bldg_3dtiles_13111_ota-ku_lod2/tileset.json) から、ガーデン（`bldg_2b41e06e-a5df-4348-ba9f-26c23178d778`）とP5（`bldg_c8125973-3a67-4ce1-977e-a3a6f861df5b`）の外周と屋根を調べた。座標を東経139.78度、北緯35.55度での東・北方向に変換し、羽田のローカル軸（東から反時計回りに30.15度）に合わせて輪郭と高さを簡略化した。ガーデンの最高部48.3 m、P5の屋上床30.4 m・塔屋36.5 mは倍率をかける前の値。
- 住友不動産の[開業資料12ページの施設配置図](https://www.sumitomo-rd.co.jp/uploads/20230131_release_haneda-airport-garden-open.pdf#page=12)と[フロアガイド](https://www.shopping-sumitomo-rd.com/pdf/haneda/floor_guide_2601001.pdf)で階構成、バス乗り場と連絡通路を確認。[多摩川側からの空撮](https://www.sumitomo-rd.co.jp/uploads/IRPresentationMaterial202303.pdf#page=30)、[外観と館名表示](https://www.sumitomo-rd.co.jp/uploads/20221006_release_haneda-airportgarden_shidou.pdf#page=11)、[ホテルと温浴施設の写真](https://www.sumitomo-rd.co.jp/uploads/20221221_release_VF-haneda-premiere-grand-open.pdf)を外壁色、窓割り、木調格子の参考にした。
- 東京国際空港ターミナルの[施設概要](https://www.tiat.co.jp/company/terminal.html)でP5の階数、羽田空港の[T3・1階](https://tokyo-haneda.com/text/floor/terminal3/1st_floor.html)と[2階](https://tokyo-haneda.com/text/floor/terminal3/2nd_floor.html)の案内、[バス乗り場](https://www.tokyo-haneda.com/access/bus/index.html?tab=terminal3)と[タクシー乗り場](https://www.tokyo-haneda.com/text/access/taxi/index.html)で地上の乗り場と上部歩廊の関係を確認した。
- 道路、停留所などの配置には [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright) のデータを加工した。該当する座標データを [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) で提供する。[国土地理院の航空写真](https://maps.gsi.go.jp/#18/35.5438/139.7653/&base=seamlessphoto)と Esri World Imagery は周辺の見え方の比較に使用した。撮影時期によっては建設前の状態が写っているため、建物には上記の都市モデルと公式資料を優先した。
- 資料の写真、図面、外部の3Dタイルそのものは同梱しない。窓や設備の個数、文字の形と位置、浴槽の配置、道路の曲線・勾配や敷地外への接続、植栽、車両の配置と塗色は近景のための推定を含む。乗り場案内と車両は固定表示で、発着や混雑の状況を示さない。

## 確認方法

`HanedaGardenTests` が詳細と地区の切り替え、P5の置換範囲、歩廊の保持、屋根高、点灯と高さ倍率を検証する。下表は高さ2倍での内部描画用カメラ例。方位は北を0度、俯角は下向きを負とした。

| 視点 | 東経 | 北緯 | カメラ高 m | 方位 ° | 俯角 ° |
| --- | ---: | ---: | ---: | ---: | ---: |
| 多摩川側の全景 | 139.7667043 | 35.5410723 | 140 | 341.85 | -17.32 |
| 空港側の外壁と歩廊 | 139.7673009 | 35.5457957 | 154 | 219.87 | -25.57 |
| 温浴施設 | 139.7657619 | 35.5427930 | 116 | 23.47 | -22.96 |
| ガーデンのバス乗り場B | 139.7658717 | 35.5446483 | 19 | 209.95 | -13.41 |
| P5とT3 | 139.7659943 | 35.5437580 | 112 | 106.82 | -26.82 |
| T3の車寄せ | 139.7658821 | 35.5450285 | 100 | 91.23 | -28.05 |
