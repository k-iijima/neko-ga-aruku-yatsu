# window

車の窓から外を見て、壁の上を忍者が走っていると想像した、あの遊びをゲームにする。実写と見分けのつかない車窓の景色の中を、ドット絵の忍者が走る。スマホ向け、個人開発。

規範は [AGENTS.md](AGENTS.md)、今の企画は [企画書](docs/企画書.md)、過去の判断は [決定ログ](docs/決定ログ.md)。

## 現在地（2026-12-20）

- 企画の骨子を決めた。車の左の窓から、日本の住宅街のブロック塀の上を走り続けるネコを見る。昼の晴れ。
- **ステージは生成した動画から作る。** 画像生成で最初の1コマ、動画生成で横へ流れる15秒、そこからカメラ位置を求めて 3DGS にする。
  1本目（`stage_wall`、塀まで約5m、長さ約40m、途中に路地の切れ目）は、学習に使わなかったコマとの差が PSNR 29.9dB。
  同じ視点で並べると、生成動画とほぼ見分けがつかない。
- **ネコは5段階。** ドット絵4段階（PixelLab）と実写1段階（Nano Banana 3）。実写の段階には、生成動画から抜いた動きがある:
  走る、跳ぶ、すり抜ける、落下中、着地、表情（顔のアップ）。
- 景色は向きが固定の 3DGS 表示。粒を奥行きの層に並べておき、実行時は並べ替えない。ネコは層の間に差し込む。
- 景色に干渉する仕組みを試作した: 壊して破片にする、升目で掘る、粒のかたまりを動かす、ネコのまわりをドット絵に変える（妄想の侵食）。

### できていない所

- **遊びになっていない。** 落ちる、障害物、成長はない。再生できる場面（`RoadStage`）は、景色が流れてタップで跳ぶだけ。
  実写のネコの動き、動きの切り替え、壊す・掘る・侵食は、撮影の道具（`Shot`）でしか動かない。
- **ネコの動きは、時刻を手で決めてつないでいる。** 塀の切れ目を見て跳ぶ、落ちたら落下の動きにする、といった判断はまだない。
- **落下中の動きは控えめ。** 宙で脚を動かす程度で、体をひねる所は出ていない。
- **ステージは40mで終わる。** つなげて走り続ける仕組みはない。
- **実機の速さは教室のデータでしか測っていない。** 約60万個で49fps。生成したステージ（約66万個）では未計測。
- **光は合わせていない。** ネコに塀の上の影はなく、色も景色の光に合わせていない。

### 次に決めること

1. ステージをどうつなげて「走り続ける」にするか（動画を延長する、最後のコマを最初のコマに合わせてくり返せるようにする、別の動画を並べる）。
2. ネコの大きさと距離。今は塀まで約5m、ネコの体高は約0.5m（画面の高さの約1割）。もっと近くするなら、狭い路地のステージを作り直す。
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
python tools/photoreal.py stage_wall_first --execute        # 最初の1コマ（Nano Banana 3）
python tools/video.py stage_wall --execute                  # 横へ流れる動画（Gemini Omni Flash）
python tools/video_scene.py data/video/stage_wall.mp4 stage_wall   # カメラ位置を求めて学習用の場面にする
D:/projects/real3d/.venv/Scripts/python.exe tools/train_splat.py --scene data/scenes/stage_wall --out data/out/stage_wall --steps 15000 --max-side 1280 --cap-max 1000000 --depth-lambda 0 --scene-scale 2
python tools/splat_export.py data/out/stage_wall/gaussians.ply data/scenes/stage_wall/scene.json stage_wall 5.2
python tools/unity.py shot stage_wall -views 2,9,15 && python tools/compare.py stage_wall 2,9,15

python tools/video.py cat_5_run --execute && python tools/video_frames.py cat_5_run        # ネコの動き
python tools/unity.py film stage_wall -game -9,0,0 -kmh 20 -film 4.6,30 -ninja -1.19,0.0,5.2,0.5 -art Assets/Generated/animation/cat_5_run -artfps 24 -acts "Assets/Generated/animation/cat_5_jump@1.75"
```

Unity のエディタを閉じてから流す。
