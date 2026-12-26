# 素材の出どころ

採用した素材だけを書く。参考動画や参考写真はここに書かず、リポジトリにも入れない。

| ファイル | 出どころ | 利用条件 | 取得日 |
|---|---|---|---|
| `Sky/kloofendal_43d_clear_puresky_4k.hdr` | Poly Haven「Kloofendal 43d Clear (Pure Sky)」 | CC0 | 2026-12-20 |
| `Textures/asphalt_pit_lane_*.jpg` | Poly Haven「Asphalt Pit Lane」2K | CC0 | 2026-12-20 |
| `Textures/concrete_*.jpg` | Poly Haven「Concrete」2K | CC0 | 2026-12-20 |
| `../Generated/icon/ninja_1.png` 〜 `ninja_4.png` | PixelLab（create-image-pixen）で生成。指示文は `tools/asset_catalog.json` | PixelLab の利用規約。生成物でモデルを学習しない | 2026-12-20 |
| `../Generated/icon/ninja_5.png`、`cat_5.png` | Nano Banana 3（gemini-nano-banana-3）で、4段階目のドット絵から描き直し。指示文は `tools/photoreal_catalog.json` | Gemini API の利用規約 | 2026-12-20 |
| `../Generated/icon/cat_1.png` 〜 `cat_4.png`、`../Generated/animation/cat_2_run/`、`cat_3_run/` | PixelLab（create-image-pixen、animate-with-text-v3）で生成。指示文は `tools/asset_catalog.json` | PixelLab の利用規約。生成物でモデルを学習しない | 2026-12-20 |
| `../Generated/icon/cat_5_fall_pose.png`、`cat_5_face.png` | Nano Banana 3 で、`cat_5.png` から同じネコの別の姿勢と顔のアップを作った。指示文は `tools/photoreal_catalog.json` | Gemini API の利用規約 | 2026-12-20 |
| `data/video/*.mp4`（追跡しない）と、そこから抜いた `../Generated/animation/cat_5*/` | Gemini Omni Flash（gemini-omni-1.2-flash）で生成。指示文は `tools/video_catalog.json` | Gemini API の利用規約 | 2026-12-20 |
| `Audio/cat_hiss.ogg` | ElevenLabs（eleven_text_to_sound_v3）で生成。指示文は `tools/asset_catalog.json` の `cat_hiss`。頭の無音を切り、音量を 14dB 上げた | ElevenLabs の利用規約 | 2026-12-21 |
| `Audio/cat_meow.ogg` | ElevenLabs（eleven_text_to_sound_v3）で生成。指示文は `tools/asset_catalog.json` の `cat_meow_g`。8種類を聞き比べてユーザーが選んだ（2026-12-21）。頭の無音を切り、音量をそろえた | ElevenLabs の利用規約 | 2026-12-21 |
| `Audio/cat_breath_*.ogg`、`amb_*.ogg` | ElevenLabs（eleven_text_to_sound_v3）で生成。指示文は `tools/asset_catalog.json` の `cat_breath_a`、`amb_town`、`amb_sparrow`、`amb_bulbul`、`amb_crow`、`amb_car`。切り出しと音量は `tools/sounds.py` | ElevenLabs の利用規約 | 2026-12-23 |
| `Audio/music_*.ogg` | ElevenLabs（Eleven Music、music_v2_5）で生成。指示文は `tools/asset_catalog.json` の同じ名前。くり返しの切り出し、倍音、音量は `tools/sounds.py` | ElevenLabs の利用規約 | 2026-12-24 |
| `Fonts/Resources/Fonts/NotoSansJP-*.ttf` | Google Fonts「Noto Sans JP」（Adobe）。`tools/font.py` で、太さ2つと第1水準までの字を切り出した | SIL Open Font License 1.1（`Fonts/OFL.txt`） | 2026-12-26 |
