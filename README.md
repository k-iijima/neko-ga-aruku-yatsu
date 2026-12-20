# window

車の窓から外を見て、壁の上を忍者が走っていると想像した、あの遊びをゲームにする。実写と見分けのつかない車窓の景色の中を、ドット絵の忍者が走る。スマホ向け、個人開発。

規範は [AGENTS.md](AGENTS.md)、今の企画は [企画書](docs/企画書.md)、過去の判断は [決定ログ](docs/決定ログ.md)。

## 現在地（2026-12-20）

- 企画の骨子を決めた。一般道の左の窓から、20〜30m先の塀の上を走るネコを見る。昼の晴れ。
- 景色は 3DGS。向きが固定なので、粒を奥行きの層に並べておき、実行時は並べ替えない。キャラクターは層の間に差し込む。
- 景色に干渉する仕組みを試作した: 壊して破片にする、升目で掘る、粒のかたまりを動かす、キャラクターのまわりをドット絵に変える（妄想の侵食）。
- ネコの絵が5段階ある（ドット絵4段階と実写1段階。2、3段階目には走るアニメーション）。
- 公開データ（Argoverse 2、マイアミの一般道）で道路の景色を学習し、Unity と実機（Xperia 1 V）で動かした。

### できていない所

- **道路の景色はまだ実写に遠い。** 設定を直した短い学習で、学習に使わなかった写真との差は PSNR 21dB。細部がぼけている。
- **実機の速さは教室のデータでしか測っていない。** 約60万個で49fps。画面の外を省く仕組みを入れた後は未計測。
- **遊びになっていない。** 落ちる、障害物、成長はない。再生できる場面（`RoadStage`）は、景色が流れてタップで跳ぶだけで、壊す・掘る・侵食は撮影の道具（`Shot`）でしか動かない。
- 実写のネコは止め絵。走るアニメーションはない。

### 次に決めること

1. 実写のネコを走らせるために、動画を生成するか（有料。料金は未確認）。
2. 侵食で景色に出るドットの粗さを、ネコのドットとそろえるか。そろえると、段階が進むほど境目が見えなくなる。
3. 遊びの芯を、跳ぶ、壊す、のどちらに置くか。

## 動かし方

```sh
python tools/unity.py setup
python tools/unity.py test
```

道路の景色を作って撮るまで:

```sh
python tools/av2_scan.py val                                   # まっすぐ走っている記録を探す
python tools/av2_fetch.py val <記録> ring_side_left ring_front_left ring_rear_left
python tools/av2_prepare.py <記録> <名前> ring_side_left ring_front_left ring_rear_left
D:/projects/real3d/.venv/Scripts/python.exe tools/train_splat.py --scene data/scenes/<名前> --out data/out/<名前>
python tools/splat_export.py data/out/<名前>/gaussians.ply data/scenes/<名前>/scene.json <名前> <線の奥行き>
python tools/unity.py shot <名前> -views 4,16,26 && python tools/compare.py <名前> 4,16,26
```

Unity のエディタを閉じてから流す。
