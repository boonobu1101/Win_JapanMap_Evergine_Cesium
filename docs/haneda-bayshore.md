# 羽田空港の湾岸線と中央地区

羽田の詳細モデル（`HanedaDetailEnableBit`）が ON の場合に、選択した地区を描画する。地図の種類やカメラの設定は変えない。

| 表示する地区 | 表示内容 |
| --- | --- |
| 中央地区 | 高速湾岸線、国道357号、出入口、羽田スカイアーチ、構内道路、待機場、[P1〜P4・P4別館](haneda-parking.md) |
| 旅客ターミナル | [羽田エアポートガーデン、T3の連絡歩廊、P5と川沿いの道路](haneda-airport-garden.md) |
| 中央地区と旅客ターミナル | [T1・T2の車寄せ、乗り場と取付道路](haneda-terminal-roads.md)、ターミナルから各立体駐車場までの歩行者用通路 |
| 中央地区と整備地区 | 道路と干渉する従来の整備棟4棟の位置や幅を調整 |

## 道路と橋の描き方

- 湾岸線は空港北側のトンネル出入口から空港中央、南側誘導路の地下区間を挟み、湾岸環八側まで上下各3車線を配置した。誘導路の下はトンネルの坑口で表現する。走行方向に沿って車線境界線、合流部の導流帯、分離帯、路肩、車両、門型標識、料金所の上屋を置いた。
- [道路の線形データ](../Desktop/Map/scenery/haneda-detail/roads.json)は本線上下、側道、分岐、跨道橋を別々に収録している。各行の `Path` は順に X、Y、路面高をメートルで表す。原点は東経139.78度、北緯35.55度。東を反時計回りに30.15度回した方向が X、直交する貨物地区方向が Y。`Width` は両端の余白を含む道幅、`Lanes` は車線数、`Rails` は地上部の側壁の向き。高架には桁と側壁を加える。高低差のない地図上でも交差部を見分けられるよう、掘割の深さを橋面の高さに振り替えた。鉛直倍率は建物と共通。
- 羽田スカイアーチは支間160 mの円弧と、これに直交する南北2本の道路橋で構成する。主塔は西寄りに置き、橋の両側にケーブルを張った。断面、ケーブルの位置と本数、橋脚と取付道路の勾配は近似。夜間は赤い主塔、ケーブル、街灯、照明を受ける路面と案内標識に発光色を加える。
- 既存の `haneda-central.glb` は駐車場と道路が一体になっているため、この表示中のみ読み込みを省略する。周囲の建物は読み込んだメッシュ内で補正し、元のファイルを保持する。表示地区、照明、高さを変えたときは新しいメッシュを使う。路面、建物と標識は共通のテクスチャにまとめた。
- 案内標識の原画は移植元の Win_AirMap_Evergine リポジトリ直下から Windows の PowerShell 7 で `./tools/haneda-detail/road-signs.ps1` を実行して再生成できる。通常は同梱の `road-signs.png` を使う。文字、行き先と路線番号は景観用に省略した。車両の種類、配置、灯火、バス待機列、緑地、植栽は固定表現であり、実際の交通や工事状況を示すものではない。運転や運航の判断には使えない。

## 資料と利用条件

- 国土交通省東京空港整備事務所の[沖合展開事業の概要](https://www.pa.ktr.mlit.go.jp/haneda/haneda/01-gaiyou/okiten/jigyou.html)、東京航空局の[横浜方面からP1・P2への案内図](https://www.cab.mlit.go.jp/tcab/haneda_accessmap/to_haneda/Y-wangan-P1_2.pdf)、[P2から高速湾岸線への案内図](https://www.cab.mlit.go.jp/tcab/files/2021_3_from_P2-wangan-Y.pdf)、首都高速道路の[空港中央出入口案内](https://www.shutoko.jp/driving/route/entrance-exit/kukouchuou/)を使って、道路の上下関係と分岐方向を確認した。
- 土木学会の[羽田スカイアーチの立面・断面図](https://www.jsce.or.jp/library/eq10/proc/00127/46A-3-1737.pdf#page=2)、関東地方整備局の[施工写真](https://www.pa.ktr.mlit.go.jp/kyoku/history/pdf/2-5.haneda.pdf#page=6)、日本橋梁建設協会の[全景写真](https://www.jasbc.or.jp/technique/nijihashiback/files/nijihashi49.pdf#page=5)を主塔と桁の参考にした。
- [東京航空局東京空港事務所のターミナル配置図](https://www.tokyo-tc.or.jp/news/uploads/58e8479cb48de2e1413e0cf8397003e40b63273d.pdf)を基に、バス・タクシーの待機場を近似した。
- `roads.json` は [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright) の道路形状を回転・簡略化し、既存の建物、車寄せと接続できるよう一部の線形を変更し、高さや幅を付けた加工データ。[ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) で提供する。配布時には加工データと出典を含める。
- 国土地理院[全国最新写真（シームレス）](https://maps.gsi.go.jp/#17/35.55/139.7863/&base=seamlessphoto)と[Esri World Imagery](https://www.arcgis.com/home/item.html?id=10df2279f9684e4a9f6a7f08febac2a9)を背景に重ね合わせを確認。写真や地図タイルはアプリに追加していない。
