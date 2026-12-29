# 羽田空港の詳細モデル・舗装と標識

Win_AirMap_Evergine（`4d2e8c8`）の羽田空港の詳細表示を移植した。次の2項目を個別に設定できる。どちらも初期値は OFF。

- `HanedaDetailEnableBit` で羽田の詳細モデルを表示する。建物・搭乗橋・管制塔・整備地区・照明・影は既存の個別選択を引き継ぐ。作業車両と照明柱は旅客ターミナルと整備地区を両方有効にしたときに表示する。
- `HanedaPavementEnableBit` で舗装、路面標示と案内標識を表示する。地理院・Esri 等の元の地図タイル、キャッシュ、運航データには手を加えない。受信した航空機は別途描画する。画像中の航空機を検出する処理はない。舗装、駐機場、対象の緑地の外に写った物体には元の画像が残る。画像提供時期による位置ずれ、改修中の地物、境界付近では差が出る。

## 収録内容

- 「中央地区」で[湾岸線、空港中央出入口、羽田スカイアーチ](../../../../docs/haneda-bayshore.md)と[P1〜P4・別館](../../../../docs/haneda-parking.md)を表示する。「旅客ターミナル」で[羽田エアポートガーデン・P5と第3ターミナルの連絡施設](../../../../docs/haneda-airport-garden.md)が加わる。両方を選択すると[第1・第2の車寄せと取付道路](../../../../docs/haneda-terminal-roads.md)、駐車場への歩道橋も表示する。
- `roads.json` と `forecourts.json` の道路形状は © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright) のデータを加工し、[ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) で配布する。建物の配置には国土交通省 [PLATEAU](https://www.mlit.go.jp/plateau/open-data/) の大田区3D都市モデルを使用。加工方法と各出典は上記の資料に記載。

- A〜D の滑走路、誘導路、駐機場、サービス道路、駐機位置225か所。停止線、導入線、機材制限線、路面番号、舗装の継ぎ目、車輪跡などを拡大率に合わせて描画する。
- 滑走路側75基と分岐側29基の案内標識。実際の標識を全数調査したものではなく、路面標示や交点、写真を基に位置・文字・矢印を近似した。可読性のために一部の数字・線幅・高さを拡大した。
- 旅客施設は既存の高さ倍率設定を継承。第1北側の24番は開業時の固定橋まで。駐機枠は25番から。地上支援機材と照明柱は駐機位置周辺の空きに配置した演出で、稼働状況を表すものではない。建物の根拠は [旅客施設・管制塔の追加モデル](../../../../docs/haneda-terminal-detail.md) に記載。
- 位置、寸法、機首方位、停止位置、舗装の幅、滑走路進入端、使用中の番号には推定を含む。景観表示専用。航行・地上走行・運航判断には使用できない。

## 路面標示の再現範囲

- 滑走路は国土交通省の[滑走路標識の図](https://www.mlit.go.jp/koku/content/001732234.pdf#page=71)と航空写真を照合した。A・C 滑走路の進入方向からは、縦じま、L または R、滑走路番号の順に見える。16R・16L・34R の移設進入端と、各滑走路の長さの半分を示す横断線3本は別々に配置した。誘導路に接する区間では滑走路の縁の白線を切り、黄色の誘導線は滑走路番号や縦じまに重ならないようにした。
- C1・C2・C3・C5・C12・C13・C14 は、[停止位置標識の配置図](https://www.mlit.go.jp/koku/content/001732234.pdf#page=82)と東京国際空港図を基に、滑走路に向かって手前にはしご状の線、奥に実線2本と破線2本を描く。[停止位置案内標識の例](https://www.mlit.go.jp/koku/content/001732234.pdf#page=87)に合わせ、手前には赤地に白の滑走路番号と CAT III の文字を入れた。赤い路面標示は全体で160面。中心線が分岐して場所が狭い箇所は片側のみとした。
- 第2ターミナルの58・59番周辺など、複数の駐機位置に分かれる共用の導入線を収録した。機首の停止線は導入線の終端に合わせた。地上支援機材の白枠、斜線、機材制限線、サービス道路の交差点の停止線・矢印は配置に合わせた推定である。

## 資料とデータの出典

- 地図データ © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright)。このフォルダーの OSM を加工した地理データは [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) で提供する。`airfield.json` は OpenStreetMap API の羽田周辺から aeroway と駐機場内の service 道路を抽出・切り出し、メートル座標に変換したもの。配布時はこのフォルダーの元データと出典を含める。
- 国土地理院の[全国最新写真（シームレス）](https://maps.gsi.go.jp/#16/35.55/139.78/&base=seamlessphoto)と [Esri World Imagery](https://www.arcgis.com/home/item.html?id=10df2279f9684e4a9f6a7f08febac2a9) を位置と被覆の比較に使用した。航空写真や配信タイルは同梱していない。
- 国土交通省の[東京国際空港平面図](https://www.mlit.go.jp/koku/content/002016652.pdf#page=2)、[C滑走路・誘導路](https://www.mlit.go.jp/report/press/content/001762827.pdf#page=2)、航空局の[東京国際空港図 RJTT](https://japan-aviation-portal.penguinone.jp/airports/RJTT) を参照。2025年11月発効の図から駐機範囲、方位、誘導路の名称を概算し、公開地図の線と照合した。[第1北側サテライトのスポット再編](https://www.aviationwire.jp/archives/346037)も反映した。
- 国土交通省の[空港土木施設設計要領](https://www.mlit.go.jp/koku/content/001732234.pdf#page=89)、東京空港整備事務所の[国際線エプロン事業資料](https://www.pa.ktr.mlit.go.jp/haneda/haneda/01-gaiyou/apron-pfi/pdf/apron-pfi_panph-h25.3.pdf#page=9)、[滑走路・誘導路の標識写真](https://jfas-sky.jp/cms_202210/wp-content/uploads/2021/04/2021airport.pdf#page=16)、国土技術政策総合研究所の[コンクリート舗装の目地間隔](https://www.nilim.go.jp/lab/bcg/siryou/2016report/ar2016hp112.pdf)、豊田自動織機の[羽田空港での貨物搬送](https://www.lf-solutionfair2025.jp/images/auto/auto-towingtractor-view01.pdf)を参照した。

## 再生成

移植元の Win_AirMap_Evergine リポジトリ直下で `python tools/haneda-detail/build.py` を実行する。作成環境は Windows、Python 3.11、NumPy 2.4、Shapely 2.2、Pillow 13、Bahnschrift。通常のアプリ実行とビルドには Python は不要。

- 入力は `airfield.json`（種類・番号・折れ線）、`stands.json`（地区・番号・東・北・機首方位・およその幅）、`holds.json`（誘導路・滑走路表記・東・北・進入方位）、`bridges.json`（搭乗橋）。原点は東経139.78度、北緯35.55度。東・北はメートル、方位は北から時計回りの度。搭乗橋だけは既存GLBの回転座標を使う。
- 出力は `pavement.bin.gz`、`equipment.json`、`signs.json`、`signs.png`。標識の行は東・北・表示面の方位・各面の文字・使用幅。先頭の ! は赤地、< と > は左右の矢印を示す。
- PAV1 はリトルエンディアンで左端・上端・列数・行数・ベクトル部バイト数を int32 で保持する。16 m 四方の各セルに10×10画素の被覆率・材質マスク、後続に float4 の開始位置・件数テーブル、線ごとに2個の float4（始点・単位方向、長さ・半幅・RGB・種類）を持つ。GPU は該当セルの線だけを評価する。
