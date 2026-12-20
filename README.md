# window

車の窓から外を見て、壁の上を忍者が走っていると想像した、あの遊びをゲームにする。実写と見分けのつかない車窓の景色の中を、ドット絵の忍者が走る。スマホ向け、個人開発。

規範は [AGENTS.md](AGENTS.md)、今の企画は [企画書](docs/企画書.md)、過去の判断は [決定ログ](docs/決定ログ.md)。

## 現在地（2026-12-20）

- 企画の骨子を決めた。車の左の窓から、日本の住宅街のブロック塀の上を歩くネコを見る。昼の晴れ。最初は歩く速さ。
- **ステージは生成した動画から作る。** 画像生成で最初の1コマ、動画生成で横へ流れる15秒、そこからカメラ位置を求めて 3DGS にする。
  3本ある。どれも、学習に使わなかったコマとの差は PSNR 28〜30dB で、同じ視点で並べると生成動画とほぼ見分けがつかない。
  - `stage_wall`: 塀まで約5.2m、長さ約40m、路地の切れ目。
  - `stage_lane`: 塀まで約4.1m、長さ約22m、一段低い塀と狭い通路。
  - `stage_tall`: 塀まで約3m、長さ約15m、縦長で撮った物。一段低い塀と狭い通路。**今の基準。**
- **景色の全体は写さない。** ネコのまわりだけを写し（横の画角 約40度）、写す範囲をネコの上下左右に付いていかせる。
  カメラの位置と向きは固定のままで、写す範囲だけをずらす。実物大のネコが画面の幅の4分の1ほどに映る。
- **ネコは実物大。** 実写の段階の動きは、生成動画から抜いた: 歩く、走る、跳び越す、降りる、跳び乗る、落下中、着地、くぐる、表情。
  - 歩きと走りは、進んだ距離で絵を進める。着いた足が地面の上で止まる。
  - 降りる・跳び乗るは、動画の中で体が通った道ごと使う。端で止まって前脚から降り、しゃがんで後脚で跳ぶ。
  - 動画ごと、コマごとの大きさの違いは、体の面積を合わせてそろえる。
  - ドット絵の4段階（PixelLab）もある。
- **物理がある。** 景色の粒から当たり判定の升目を作り（`tools/splat_terrain.py`）、その上で重力、着地、落下、段差、
  狭い所を計算する（`TerrainGrid`、`CatBody`、`CatMotion`、`CatPilot`）。路面には体の形の影を落とす。
- 景色に干渉する仕組みを試作した: 壊して破片にする、升目で掘る、粒のかたまりを動かす、まわりをドット絵に変える（妄想の侵食）。

### できていない所

- **遊びになっていない。** 実機用の場面（`CatStage`）はあり、画面を押すと跳ぶが、跳び乗る・降りるは確認用の自動操縦が
  決めている。障害物、失敗、成長もない。
- **実機では、新しい場面をまだ動かせていない。** Android 版（`Builds/window-dev.apk`）は作れたが、端末のワイヤレスデバッグの
  ポートが変わって入れられなかった。速さを測ったのは教室のデータだけ（約60万個で49fps）。
- **ステージは15〜40mで終わる。** つなげて歩き続ける仕組みはない。
- **降りる・跳び乗るに約2秒かかる。** 構える所から含めた、実物どおりの間。遊びとしては長いかもしれない。
- **歩きの絵が粗い。** 画面を横切らせた動画ではネコが小さく映るので、今の画角でほぼ等倍。
- **長く落ちるときの動き**（体をひねる）は控えめなまま。くぐる動きは、テストの地形でしか動かしていない。
- **光は目分量。** 太陽の向きは電柱の影から決めた値で、ネコの色も景色の光に合わせていない。
- **掘る・壊すと物理はつながっていない。** 升目を掘ると足場が消える所までは、テストで確かめてある。
- **当たり判定の調整は決め打ち。** 葉の色、幹の太さ、塀の高さで足場でない物を外している。ステージが変われば見直す。

### 次に決めること

1. 実機で遊べる形にするか、先にステージをつなげて歩き続けられるようにするか。
2. 降りる・跳び乗るの間（約2秒）を、実物どおりにするか、遊びのために詰めるか。
3. 遊びの芯を、跳ぶ、壊す、のどちらに置くか。

### 残っている物

- Web の公開データ（Argoverse 2）は使わないと決めた。取得用の道具（`tools/av2_*.py`）と、落としたデータ（`data/av2`、`data/scenes/miami_fence`、`data/out/miami_fence*`）は残っている。

## 動かし方

```sh
python tools/unity.py setup
python tools/unity.py test
```

ステージとネコを作って撮るまで（生成は有料。`--execute` を付けたときだけ送る）:

```sh
python tools/photoreal.py stage_tall_first --execute        # 最初の1コマ（Nano Banana 3）
python tools/video.py stage_tall --execute                  # 横へ流れる動画（Gemini Omni Flash）
python tools/video_scene.py data/video/stage_tall.mp4 stage_tall --fov 42   # カメラ位置を求める（縦長は横の画角 42度）
D:/projects/real3d/.venv/Scripts/python.exe tools/train_splat.py --scene data/scenes/stage_tall --out data/out/stage_tall --steps 15000 --max-side 1280 --cap-max 1000000 --depth-lambda 0 --scene-scale 2
python tools/splat_export.py data/out/stage_tall/gaussians.ply data/scenes/stage_tall/scene.json stage_tall 3.05
python tools/splat_terrain.py stage_tall 2.6 3.5 --ground -1.2          # 当たり判定と、塀の奥行き
python tools/unity.py shot stage_tall -views 3,9,14 && python tools/compare.py stage_tall 3,9,14

python tools/video.py cat_5_jumpup --execute                # ネコの動き。指示文と置き方は tools/video_catalog.json
python tools/video_frames.py cat_5_jumpup --range 36,79 --as cat_5p_jumpup --center --path --steady --match cat_5p_walk
python tools/unity.py film stage_tall -game -6.3,0,0 -kmh 2.2 -film 15,30 -ninja -0.35,0,0,0 -fov 40 -follow 0.36 -phys "Assets/Generated/animation/cat_5p,0,0.00065"

python tools/pack_cat.py Assets/Generated/animation/cat_5p    # 実機に入れるネコの絵（Assets/DevData/Resources/Cat）
python tools/unity.py stage stage_tall -cat -startX -6.3       # 実機用の場面（Assets/DevData/stage_tall.unity）
python tools/unity.py shot stage_tall -stage                   # その場面を Unity のカメラを通して1枚撮る
python tools/unity.py android stage_tall                       # Builds/window-dev.apk
```

動きの連番（`cat_5p_*`）の作り方は、`tools/video_frames.py` の先頭と、決定ログの「分かったこと」にある。

Unity のエディタを閉じてから流す。
