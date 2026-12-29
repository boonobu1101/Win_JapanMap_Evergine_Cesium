# 羽田空港 P1〜P4 立体駐車場

羽田の詳細モデル（`HanedaDetailEnableBit`）で中央地区 `central` を選択すると、湾岸線の両側に P1〜P4 本館と P4 別館を描く。旅客ターミナル地区 `terminals` も選択したときだけ、T1 と P1・P2、T2 と P3・P4 の間に計4本の連絡通路を架ける。搭乗橋の表示設定 `bridges` はこれらの歩行者用通路に影響しない。羽田詳細を無効にした場合は従来の中央地区 GLB を使う。

## 配置と参考資料

[旅客施設モデル](haneda-terminal-detail.md) と同様に、東経 139.78 度、北緯 35.55 度を原点とし、東から反時計回りに 30.15 度回した平面で表す。表は表示倍率を掛ける前のモデル寸法で単位は m。X は T1 から T2 へ、Y は貨物地区へ向かう。

| 施設 | X 範囲 | Y 範囲 | 屋上の駐車階 | 連絡通路の中心 Y | 参考資料 |
| --- | --- | --- | --- | --- | --- |
| P1 | 347〜412 | −542〜−354 | 6階 | −424 | [空港の駐車場配置](https://tokyo-haneda.com/access/parking/index.html)と[送迎時の経路・階数](https://daishinto.co.jp/column/column-2799/) |
| P2 | 349〜414 | −239〜−50 | 6階 | −167 | 空港支援機構の[駐車場案内](https://www.aeif.or.jp/haneda/parking/p2/)と[6階の区画図](https://www.aeif.or.jp/haneda/pdf/parking/p2/floor_p2.pdf#page=6) |
| P3 | 576〜637 | −241〜−41 | 7階 | −154 | 空港支援機構の[駐車場案内](https://www.aeif.or.jp/haneda/parking/p3/)と[7階の区画図](https://www.aeif.or.jp/haneda/pdf/parking/p3/floor_p3_2022.pdf#page=7) |
| P4 本館 | 579〜639 | −500〜−350 | 8階 | −443 | 日本空港ビルデングの[増築時の施設概要](https://www.tokyo-airport-bldg.co.jp/files/news_release/1253_0319_0104.pdf)と[設計者の外観写真](https://www.mjd.co.jp/projects/26424/) |
| P4 別館 | 590〜638 | −606〜−519 | 6階 | 本館経由 | 日本空港ビルデングの[本館・別館の位置図と完成予想図](https://www.tokyo-airport-bldg.co.jp/files/news_release/100726_2.pdf#page=2) |

平面の輪郭、歩行者用通路と進入路は [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright) の地物を既存モデルに合わせて加工した。駐車場の way ID は順に 170836056、170836058、170836057、170836059、208359579。進入路では特に P3 の折れ曲がりと P4 別館の周回路を参照した。これらの加工座標は [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) で提供する。屋上の配置と車列の向きは[国土地理院の全国最新写真（シームレス）](https://maps.gsi.go.jp/#18/35.5496/139.7865/&base=seamlessphoto)と各階案内図を照合した。写真や案内図自体はモデルに含めていない。

## 表現と精度

- 外周の柱、床梁、手すり、階段室、ガラス張りのホール、駐車場番号の看板を立体化した。連絡通路は駐車場の4階とターミナルの3階を結び、桁下 11.70 m、出発車路の路面高 6.45 m で合わせた。P4 の橋脚は地上車路を挟む2本の柱に分けた。
- P4 本館と別館の間には複数階の車路と屋根付きの歩行者通路を設けた。地上の進入路には屋根、料金機、遮断棒、車線灯を置き、屋上にはスロープ、区画線、方向矢印、駐車車両と照明を描く。夜間の発光は既存の照明設定に従う。
- 階高、スロープ勾配、屋上の区画数、車路や連絡部の細部、設備や看板の配色・寸法は外観を優先した近似。地下と建物内部の通行経路は省略した。駐車車両とゲートの表示は固定で、空き状況や現地の交通規制とは連動しない。
- 実装は `HanedaTerminalDetail.Parking*.cs` にまとめた。テスト `HanedaParkingTests` では5棟の屋上高、別館の接続、照明の切り替え、4本の通路の表示条件と両端、P4 の橋脚位置を確認する。
