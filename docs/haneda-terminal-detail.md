# 羽田空港の旅客施設・管制塔の追加モデル

羽田の詳細モデル（`HanedaDetailEnableBit`）を有効にしたとき、既存の旅客ターミナル・整備地区の GLB に近景用の建築部材を追加する。搭乗橋と管制塔は専用モデルに切り替える。第2ターミナル北側の旧建物を整備地区の描画から外す処理は、旅客ターミナルと整備地区を同時に表示する場合に限る。各地区の表示、夜間の発光、影と高さの倍率は既存の設定に従う。

## 配置と精度

- 原点は東経 139.78 度、北緯 35.55 度。既存の羽田 GLB と同じく、東から反時計回りに 30.15 度回した平面のメートル座標を用いる。高さを 2 倍にする設定は既存の羽田モデルと共通。
- `Desktop/Map/scenery/haneda-detail/bridges.json` の搭乗口と搭乗橋の座標は [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright) の羽田周辺の gate・jet_bridge・terminal を参照し、既存建物との接続、重複、向きを調整した加工データ。[ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) で提供する。
- `Spot` は表示番号、`Root` は建物側、`Hub` は回転部、`Cab` は接機部、`Pair` は2本目の接機部、`Bend` は固定橋の折れ点。番号は第1の1〜29、第2の47〜73、第3の105〜114と140〜149の計76件。第1の24番は開業時点に合わせて固定橋のみ。第2の50・51番は複数の搭乗橋を描き、番号は親番号にまとめた。
- 幅・高さ・色、ガラス・設備・屋根の割り付け、搭乗橋の長さや分岐、照明の位置と強度は外観再現のための推定を含む。駐機位置指示灯や搭乗橋は固定表示とし、実際の機体を誘導する機能や運用中のスポットを示す機能は持たない。

## 近景

中央地区の道路と駐車場、ターミナル側の乗降場、川沿いのホテルの表示条件は[湾岸線と中央地区](haneda-bayshore.md)にまとめた。[羽田エアポートガーデン](haneda-airport-garden.md)は第3ターミナルと同じ表示項目で切り替える。

- 搭乗橋は上記データのうち接機部のある計91本に、伸縮通路のガラスと斜材、床下の配線、昇降支柱と走行台車、接機用の蛇腹、シャッター、外階段、空調機を配置。各ゲートの合流位置、通路の勾配と分岐方向に合わせる。実際のメーカーや型式の違いは省略した。
- 第1の北側サテライトは屋上の太陽電池、第2は連絡部の発電ガラス、第3は外壁のガラス、展望デッキと発光する英字看板を描く。各ターミナルの地上階には搬入口と設備室を設けた。看板の位置・文字の寸法、扉や窓の配列は参考写真を基にした近似。
- 旅客ターミナルと整備地区を同時に表示すると、`equipment.json` の88地点にトラクターと手荷物台車、機内食用リフト車、ランプバスまたはコーンを描く。車種や色はスポット番号から決めた固定表現。航空機は追加しない。高さ2倍時は車輪の縦横比を保ち、車体もタイヤに合わせて高さを調整する。
- 窓、屋根、太陽電池、タイヤ、ファン、貨物の固定網など16種類の模様をコードで生成し、道路標識と合わせて512×768ピクセルの画像1枚にまとめる。照明を点灯したときも窓枠が残るように発光色にガラスの色を掛ける。形状は表示対象地区、照明、高さの設定ごとに直近の組み合わせを再利用し、追加モデル全体を1描画グループに収める。資料の写真やロゴは組み込んでいない。

## 参照資料

| 施設 | 使用した資料と観察点 |
| --- | --- |
| 平面・屋根 | 国土地理院の[全国最新写真（シームレス）](https://maps.gsi.go.jp/#18/35.5452/139.7689/&base=seamlessphoto)と[最適化ベクトルタイル](https://github.com/gsi-cyberjapan/optimal_bvmap)を参照して、第3の細長い採光帯と管理庁舎の平面などを近似。既存モデルの出典は [haneda.LICENSE.txt](../Desktop/Map/haneda.LICENSE.txt) に記載 |
| 第1ターミナル | 日本空港ビルデングの[北側サテライト供用資料](https://www.tokyo-haneda.com/site_resource/whats_new/pdf/000017638.pdf)の木質外装、連絡通路と太陽光発電。Aviation Wire の[スポット再編記事](https://www.aviationwire.jp/archives/346037)と[29番搭乗橋解説](https://www.aviationwire.jp/archives/349496)の折り返し形状。[展望デッキ案内](https://tokyo-haneda.com/service/facilities/observation_deck.html)も参照 |
| 第2ターミナル | 日本空港ビルデングの[北側サテライト接続資料](https://tokyo-haneda.com/site_resource/whats_new/pdf/000015899.pdf)の47〜52番の並び、接続部の屋上と発電ガラス。[新建築の南側国際線施設](https://data.shinkenchiku.online/projects/articles/SK_2020_12_098-0)のV字柱 |
| 第3ターミナル | 設計者による[国際線旅客ターミナルの建築解説](https://www.biz-lixil.com/resource/pic/column/inaxreport/IR188/IR188_p56-59.pdf)のエプロン側にせり上がる曲面屋根と分岐柱。既存モデルの屋根を包む形状に調整 |
| 第3の看板 | 東京国際空港ターミナルの[国土交通省掲載資料](https://www.mlit.go.jp/koku/content/002046987.pdf)表紙の「Terminal 3」と「Tokyo International Airport」の写真。書体と支持金具を簡略化 |
| 旅客搭乗橋 | 三菱重工技報の[羽田国際線向け旅客搭乗橋](https://www.mhi.com/jp/technology/review/sites/g/files/jwhtju2326/files/tr/pdf/472/472015.pdf)の伸縮構造や走行装置と、国土交通省の[移動経路に関する計画資料](https://www.mlit.go.jp/common/001255419.pdf#page=48)のガラス張りの通路と外階段 |
| ランプバス | [羽田空港のランプバス写真](https://commons.wikimedia.org/wiki/File:IMG_%E3%83%A9%E3%83%B3%E3%83%97%E3%83%90%E3%82%B9.jpg)とバスマガジンの[ランプバス解説](https://busmagazine.bestcarweb.jp/feature/bus-information/153716)を参照。窓、乗降扉、車体の配色を簡略化 |
| スポット番号表示灯 | 国土交通省東京空港整備事務所の[国際線エプロン事業資料](https://www.pa.ktr.mlit.go.jp/haneda/haneda/01-gaiyou/apron-pfi/pdf/apron-pfi_panph-h25.3.pdf) 15〜16頁の写真と配置図。番号は視認性に合わせ拡大 |
| 新旧管制塔 | 国土交通省の[新管制塔の概要・外観写真](https://www.mlit.go.jp/common/000056472.pdf)の新塔115.7 m、旧塔77.6 mと各部の外観。東京空港整備事務所の[沖合展開事業](https://www.pa.ktr.mlit.go.jp/haneda/haneda/01-gaiyou/okiten/jigyou.html)にある旧塔の2本の支持塔と南北の庁舎 |
