# window

実写と見分けのつかない住宅街の塀の上を、ネコを操作して進むゲーム。スマホ向け、個人開発。車の窓から外を見て、壁の上を忍者が走っていると想像した遊びが元になっている。

規範は [AGENTS.md](AGENTS.md)、今の企画は [企画書](docs/企画書.md)、過去の判断は [決定ログ](docs/決定ログ.md)。

## 現在地（2026-12-21）

- 企画は、ネコをコントロールしながら進む形に変えた（ユーザー、2026-12-20）。日本の住宅街のブロック塀の上を、道の向かいから真横に見る。昼の晴れ。
  何を目指して進むかは後で作る。今はネコとリアリティに集中する。
- **ステージは生成した動画から作る。** 画像生成で最初の1コマ、動画生成で横へ流れる15秒、そこからカメラ位置を求めて 3DGS にする。
  3本ある。どれも、学習に使わなかったコマとの差は PSNR 28〜30dB で、同じ視点で並べると生成動画とほぼ見分けがつかない。
  - `stage_wall`: 塀まで約5.2m、長さ約40m、路地の切れ目。
  - `stage_lane`: 塀まで約4.1m、長さ約22m、一段低い塀と狭い通路。
  - `stage_tall`: 塀まで約3m、長さ約15m、縦長で撮った物。一段低い塀と狭い通路。**今の基準。**
- **進むのはプレイヤー。** 左右の入力でネコが歩き、カメラはネコの少し先を写すように横へ付いていく（ユーザー、2026-12-20）。
- **景色の全体は写さない。** ネコのまわりだけを写し（横の画角 約40度）、写す範囲をネコの上下左右に付いていかせる。
  カメラの位置と向きは固定のままで、写す範囲だけをずらす。実物大のネコが画面の幅の4分の1ほどに映る。
- **ネコは実物大。** 実写の段階の動きは、生成動画から抜いた: 歩く、走る、跳び越す、降りる、跳び乗る、落下中、着地、くぐる、表情。
  - 歩きと走りは、進んだ距離で絵を進める。着いた足が地面の上で止まる。
  - 歩きは、動画全体になめらかな線を当てはめて位置と大きさをそろえ、コマの間を埋めて 1秒96コマにした
    （`tools/walk_loop.py`）。1周 0.31m。歩く速さは時速1.8km（毎秒0.5m）で、1周 0.6秒。
  - 降りる・跳び乗るは、動画の中で体が通った道ごと使う。歩いてきて止まり、構え、跳び、着地して立つ所まで。
    通り道は着いている足を基準に求め（`tools/foot_path.py`）、足が着いている間は足を面に固定する。
    時間は、空中の加速度が重力に合うように縮める（25cm の段で、降りる 1.2秒、跳び乗る 0.9秒。うち約0.25秒は歩み寄り）。
    跳び乗るは、着地した所で終えて歩きにつなぐ（動画はそのあと前足を上げたまま足踏みをする）。
  - 止まっている間は、立ったまましっぽ、耳、呼吸が動く（4秒のくり返し）。絵は、歩きの「足をそろえた姿勢」に
    合わせて変形してある（`tools/pose_fit.py`）。歩きとの入れ替えは、重ねずに行う。
  - ネコの絵には、舞台の光を焼き込む（`tools/cat_light.py`）。白い毛を景色の日なたの白に合わせ、上からの陰影を付け、
    輪郭を景色の鋭さにそろえる。実行時の計算は足していない。
  - 威嚇できる（背中を丸めて口を開ける。1.8秒）。実機は画面右下のボタン、キーボードは H。口が開く頃に声が出る。
  - 向きを変えるときは、その場で振り向く（0.7秒。カメラのほうへ顔を向けて回る）。左向きは絵の左右反転。
  - 動きの切り替えは、歩きの足並みが動きの最初の姿勢に合う瞬間を待って始め、終わったら合う姿勢から歩きを続ける
    （`tools/clip_links.py`）。切り替えの 0.08秒は前の絵と重ねる。
  - 動画ごと、コマごとの大きさの違いは、体の面積を合わせてそろえる。
  - ドット絵の4段階（PixelLab）もある。
- **物理がある。** 景色の粒から当たり判定の升目を作り（`tools/splat_terrain.py`）、その上で重力、着地、落下、段差、
  狭い所を計算する（`TerrainGrid`、`CatBody`、`CatMotion`、`CatPilot`）。路面には体の形の影を落とす。
- 景色に干渉する仕組みを試作した: 壊して破片にする、升目で掘る、粒のかたまりを動かす、まわりをドット絵に変える（妄想の侵食）。

### できていない所

- **遊びになっていない。** 実機用の場面（`CatStage`）では、画面の左半分を押すとそこにスティックが出て、左右に倒すと歩き、
  上へ倒すと跳ぶ（斜め上なら、その向きへ）。右下に声のボタン（ふだんは鳴き、別のネコが近いと威嚇）と跳ぶボタンがある。
  キーボードは左右の矢印、スペース、M。段と切れ目の前では、跳び乗る・降りる・跳び越すを自動で始める。ネコは自分から
  足場を踏み外さず、1.3m より高い所からは降りない。障害物、失敗、成長はない。
  - 跳ぶのは、押している向き（押していなければ、向いている向き）。振り向いている最中、声を出している最中、
    向きと逆を押している間は跳べない。降りる動きなどの歩み寄りの途中で跳ぶと、それをやめて跳ぶ（段の手前から
    跳べば、そのまま下の面まで跳び降りる）。決まりは `CatPilot.Jump`。
  - 平らな所で跳ぶと、切れ目を跳び越すのと同じ動きで 0.8m 先へ跳ぶ（押してすぐしゃがみ、約0.25秒後に踏み切り、
    前足から着地する。約1.1秒）。着く所が低い、途中に物がある、というときは、放物線で跳ぶ（絵は跳躍のくり返しで、
    しゃがみも着地の受けもない）。
  - 決まった動きの終わりで、体がもう動かない所まで来たら、進む向きを押していれば、そこで歩きに戻る。
  - 押しても進めないとき（登れない壁、降りられない高さの端、景色の左の端）は、鼻先に通行止めの形の印が出る。
  - 右の端まで歩くと、頭に戻る（仮。画面は切り替わる。景色はつながっていない）。
  - 屋根で待つ別のネコ、塀の肌、描き足した電線は、実機用の場面にも入っている。
  - 登る高さで動きが変わる（`CatPilot.Act`）。1.2m まではきれいに跳び乗る。1.7m までは前足を掛けてよじ登る（約3.5秒）。
    2.0m までは跳びつくが届かず、元の所に落ちる（約2.7秒。同じ向きを押し続けても、くり返さない）。それより高い面には跳ばない。
    高さは、手前の低い出っ張り（塀の土台）でなく、着地する所までのいちばん高い面で決める。高い面には、前足の先が
    8cm まで近づいてから跳びつく。
  - よじ登る絵は、青い床と青い塀を写し込んで生成した動画から作る（`tools/climb_stage.py`、`tools/climb_clip.py`）。
    見上げる、しゃがむ、面に前足を突いて伸び上がる、跳ぶ、前足が上端に掛かる、腹を面に付けてぶら下がる、後ろ足で面を押す、
    胸、腹、後ろ足の順に上がる、立つ。絵は、踏み切る前は床の立っていた所に、前足を掛けた後は面の角に固定して置く。
    ネコは面の手前の角にしがみつく形なので、面に重なる間は面より手前に描く。
  - 届かずに落ちる絵も、同じ作り方（面に前足を突いて伸び上がる、跳ぶ、前足が上端の下に当たって爪が滑る、体をひねって
    落ちる、四つ足で着地する、見上げる。約3.4秒）。面の角を、場面の面の上端より 12cm 下に当てる。
    今のステージでは、塀の切れ目の底（約1.5m）から塀へ戻る所が「よじ登る」。「届かずに落ちる」高さの段はない。
- **実機で動く。** Xperia 1 V で 60fps（GPU は1コマ 13〜14ms）。景色を半分の解像度で描き、ネコは画面の解像度で描いている。
  余裕は約3msしかなく、ほかの端末では未確認。この計測は、別のネコ、塀の肌、電線を入れる前の物。入れた後は測っていない
  （奥行きの離れた板があると、画面全体の重ね合わせが 1〜3回増える）。
- **ステージは15〜40mで終わる。** つなげて歩き続ける仕組みはない（右の端で頭に戻るだけ）。
- **歩きの脚が交差するコマは間を埋められず、** その脚だけ粗い刻みで動く。
- **景色がぼけて見える。** 動画生成が細部を作らないため（4K で作り直しても変わらなかった。決定ログ 2026-12-21）。
  塀には、4K の画像から取ったコンクリートの肌を重ねた（`tools/wall_detail.py`）。葉、家、屋根、路面はぼけたまま。
- **空の電線は描き足した物。** 粒の電線はにじむので全部消し（`tools/splat_clean.py`）、電柱から軒先への引き込み線を
  締まった線で描いている（`tools/splat_wires.py`）。電柱の位置は手で渡している。
- **鳴く・威嚇の絵は、歩きと姿勢が合っていない。** 脚の並びが違いすぎて、変形で合わせると脚が溶けた。始めと終わりに、
  0.08秒の重ね合わせが二重に見える。声のあと、足をそろえるために約10cm 歩く。
- **光は一様。** ネコの明るさは舞台全体で同じ。木陰に入っても暗くならない。太陽の向きは、軒の影から「手前の上」と読んだ目分量。
- **跳び越す動き（切れ目、画面を押したとき）は、歩きとつながっていない。** 最初と最後の姿勢が歩きと大きく違い、
  0.08秒の重ね合わせで二重に見える。降りる・跳び乗るの終わりも、歩きとの差が残る（跳び乗るの終わりは差が大きい）。
- **跳び乗る動画の段は低い。** 動画の中の段は約7cm（高さ25cmまで跳んでから下りる）。高い塀に使うと、空中の時間が延びる。
- **ネコの絵が大きい。** 実機に入れる絵は ASTC で約215MB（よじ登る・落ちるで約85MB。別のネコの絵は別に約60MB）。跳ぶ動きのコマを2倍にしたため。
- **歩きの絵が粗い。** 画面を横切らせた動画ではネコが小さく映るので、今の画角でほぼ等倍。
- **長く落ちるときの動き**（体をひねる）は控えめなまま。くぐる動きは、テストの地形でしか動かしていない。
- **光は目分量。** 太陽の向きは電柱の影から決めた値で、ネコの色も景色の光に合わせていない。
- **掘る・壊すと物理はつながっていない。** 升目を掘ると足場が消える所までは、テストで確かめてある。
- **当たり判定の調整は決め打ち。** 葉の色、幹の太さ、塀の高さで足場でない物を外している。ステージが変われば見直す。

### 次に決めること

今はネコとリアリティに集中する。楽しさは後で作る（ユーザー、2026-12-20）。「window」という題名と車窓の設定は捨てた。

1. ネコとリアリティの残りのうち、どれから直すか（下の「できていない所」）。
2. 歩きの動画を作り直すか（有料の生成）。
3. 新しい題名。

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
python tools/splat_clean.py stage_tall --erase -6.3,-4.7,13.0,16.5,2.3   # 空の電線と筋を消す（遠くの細い電柱は場所を指定）
python tools/splat_light.py stage_tall                                  # 塀の上の明るさ（木陰でネコを暗くする）
python tools/splat_roofs.py stage_tall                                  # 屋根の軒先
python tools/splat_wires.py stage_tall --pole -7.35,8.25,5.6 --pole 8.25,8.85,5.8   # 描き足す電線
python tools/wall_detail.py data/video/stage_tall4k_src.png stage_tall  # 塀の肌の模様
python tools/unity.py shot stage_tall -views 3,9,14 && python tools/compare.py stage_tall 3,9,14

python tools/video.py cat_5_jumpup --execute                # ネコの動き。指示文と置き方は tools/video_catalog.json
python tools/walk_loop.py cat_5_walk5 --as cat_5p_walk --match cat_5p_run    # 歩き（なめらかにそろえ、コマの間を埋める）
python tools/video_frames.py cat_5_jumpup --range 3,85 --until 69 --pace 3-36:2 --as cat_5p_jumpup --center --path --feet --forward --steady --ends --match cat_5p_walk --smooth 2
python tools/video_frames.py cat_5_jumpdown --range 5,84 --pace 5-40:2 --as cat_5p_jumpdown --center --path --feet --forward --steady --ends --match cat_5p_walk --smooth 2
python tools/video_frames.py cat_5_turn --range 8,70 --as cat_5p_turn --centerx --plant --steady --ends --height --match cat_5p_walk
python tools/video_frames.py cat_5_idle --range 20,116 --loopseam 8 --still --as cat_5p_idle --match cat_5p_walk
python tools/climb_stage.py                                                  # よじ登る動画の最初の1コマ（青い床と塀）
python tools/climb_clip.py scramble; python tools/climb_clip.py slip           # よじ登る、届かずに落ちる（床と面の角に固定して置く）
python tools/clip_links.py Assets/Generated/animation/cat_5p                 # 動きと歩きを、姿勢の合う所でつなぐ
python tools/pose_fit.py cat_5p_idle cat_5p_walk                              # 止まっている絵を、歩きの足をそろえた姿勢に合わせる
python tools/unity.py film stage_tall -game -6.3,0,0 -kmh 1.8 -film 18,60 -ninja -0.35,0,0,0 -fov 40 -follow 0.36 -wires 1 -grain 0.5 -phys "Assets/DevData/Resources/Cat/,0,0.00065"   # 先に pack_cat.py（光を焼き込んだ絵で撮る）

python tools/pack_cat.py Assets/Generated/animation/cat_5p    # 実機に入れるネコの絵（Assets/DevData/Resources/Cat）
python tools/unity.py stage stage_tall -cat -startX -6.3       # 実機用の場面（Assets/DevData/stage_tall.unity）
python tools/unity.py shot stage_tall -stage                   # その場面を Unity のカメラを通して1枚撮る
python tools/unity.py android stage_tall                       # Builds/window-dev.apk
python tools/deploy.py "変更点の一言"                         # Firebase App Distribution に上げる（鍵の場所は環境変数で渡す。毎回ユーザーに確かめる）
```

動きの連番（`cat_5p_*`）の作り方は、`tools/video_frames.py` の先頭と、決定ログの「分かったこと」にある。

Unity のエディタを閉じてから流す。
