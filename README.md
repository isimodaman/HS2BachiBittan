# BachiBittan

Stick accessories anywhere on the surface of skin or clothing, without depending on bones.

ボーンに依存せず、肌や衣装の表面の任意の位置にアクセサリーを貼り付けられるプラグインです（読み: バチビッタン）。

> **Version 0.12.1.0 (beta)** — usable, but see [Known limitations](#known-limitations--既知の制限).
> **v0.12.1.0（β版）** — 実用可能ですが [既知の制限](#known-limitations--既知の制限) を確認してください。

**Author / 作者**: isimodaman（いしもだマン）

---

## Concept / コンセプト

- **Attach accessories to any point on the surface of skin or clothing, regardless of bones.**
- **What sets it apart: accessories can follow parts of a mesh that are far from any bone.**

Vanilla accessories hang from a bone. The further the cloth or hair is from that bone, the more the
accessory floats or sinks when the body shape, breast physics or position changes. BachiBittan reads
the polygon that is actually drawn on screen and puts the accessory on it, so it moves with the surface.

- **ボーンに依存せず、肌や衣装の表面の任意の位置にアクセを貼り付けられます。**
- **特徴は、ボーンから離れた位置のメッシュにも追従させられることです。**

バニラのアクセは骨に付きます。そのため、骨から離れた布や髪に付けたつもりのアクセほど、体型・胸の揺れ・
体位が変わったときに浮いたり沈んだりします。BachiBittan は画面に描かれているポリゴンの面を読み、
そこへアクセを置くので、面と一緒に動きます。

---

## Supported scenes / 対応している場面

| Scene / 場面 | Status / 対応 |
|---|---|
| Character maker / キャラメイク | **Yes** — all setup is done here / **対応**。設定はすべてここで行う |
| H scene, one female / Hシーン（女性1人） | **Yes / 対応** |
| **H scene, 3P and 4P / Hシーンの3P・4P** | **Not yet** — only one female is followed / **まだ非対応**。追従するのは女性1人だけ |
| **Lobby / ロビー** | **Not yet** — accessories may stay at their vanilla position / **まだ非対応**。アクセがバニラの位置に出ることがある |
| **Studio / スタジオ** | **Not yet** — the plugin is not loaded there / **まだ非対応**。プラグイン自体が読み込まれない |
| VR | Not supported / 対象外 |

| Character / キャラ | Status / 対応 |
|---|---|
| Female / 女性 | **Yes / 対応** |
| **Male / 男性** | **Not fully supported yet** — setup works in the maker, but accessories are misplaced in H scenes because males are not followed there / **まだ完全には対応していない**。キャラメイクでは貼り付けられるが、Hシーンでは面に追従しないので位置がずれる |

Where an accessory is not followed, it appears at its vanilla parent and vanilla position.

追従しない場面では、アクセはバニラの親の、バニラの位置に出ます。

---

## What it does / 何ができるか

| | |
|---|---|
| **Pick a surface by clicking** / クリックで面を選ぶ | Clothes, body, head and hair / 服・素体・頭部・髪が対象 |
| **Two ways to pick** / 選び方は2つ | Single polygon or any three points. See [below](#single-polygon-or-three-points--単一ポリゴンと3点指定の使い分け) / 単一ポリゴンか、任意の3点。[使い分け](#single-polygon-or-three-points--単一ポリゴンと3点指定の使い分け)を参照 |
| **Separate setup for half-off clothes** / 着衣と半脱で別々に設定 | Each state has its own surface and its own coordinates / 状態ごとに面と座標を持つ |
| **Hides with the surface** / 面と一緒に消える | The accessory is hidden while its surface is hidden, or when the surface is gone because you changed clothes / 面が非表示のときや、着替えて面が無くなったときは、アクセも隠れる |
| **Fine adjustment** / 微調整 | Position, rotation and scale along the surface, by gauge or by typing / 面を基準に、位置・回転・拡縮をゲージか数値で動かす |
| **Saved in the character card** / カードに保存 | Slots 1–20 / 1〜20枠 |
| **English and Japanese** / 英語と日本語 | Follows the OS language, or choose one in the settings / OS の言語に合わせる。設定で選ぶこともできる |

---

## Requirements / 動作環境

| | |
|---|---|
| Game / ゲーム | Honey Select 2 Libido DX (main game only / 本編のみ) |
| Platform | Unity 2018.4.11f1 base |
| BepInEx | **5.4.23 (Mono x64)** — tested / 動作確認 |
| Required / 必須 | HS2API (tested with 1.46.1 / 1.46.1 で確認), ExtensibleSaveFormat (tested with 21.1.4.1 / 21.1.4.1 で確認) |
| Recommended / 推奨 | [ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager) — to change the settings in game / ゲーム内で設定を変えるため |

---

## Installation / インストール

1. Extract the zip into the game folder. These two files must end up next to each other:
   zip をゲームのフォルダに展開します。次の2つが同じ場所に入ります。

   ```
   BepInEx\plugins\HS2_BachiBittan\HS2_BachiBittan.dll
   BepInEx\plugins\HS2_BachiBittan\HS2_BachiBittan.xml
   ```

   The `.xml` holds the English text. Without it the interface stays in Japanese.
   `.xml` は英語表示の訳です。無いと、表示は日本語になります。
2. Launch the game. The settings file is created in `UserData\setting_BachiBittan\` (not in `BepInEx\config`).
   ゲームを起動すると、設定ファイルが `UserData\setting_BachiBittan\` に作られます（`BepInEx\config` ではありません）。
3. To change the language, open ConfigurationManager and set **HS2-BachiBittan** > `General` > `Language / 言語`.
   The button in the **Mods** tab changes the next time you enter the character maker.
   言語を変えるときは、ConfigurationManager で **HS2-BachiBittan** >「全般」> `Language / 言語` を選びます。
   「Mods」タブのボタンの文字は、次にキャラメイクへ入ったときに変わります。

---

## Usage / 使い方

### Attach an accessory / アクセを貼り付ける

1. In the character maker, open the accessory screen and select a slot (1–20).
   キャラメイクのアクセサリー画面で、付けたいアクセの枠（1〜20）を選びます。
2. In the **Mods** tab, press **BachiBittan** to open the panel.
   「Mods」タブの **バチビッタン** を押してパネルを開きます。
3. Choose **Single polygon** or **Three points**, then press **Pick parent surface**.
   **単一ポリゴン** か **3点指定** を選び、**親にする面を設定** を押します。
4. The polygon or vertex under the cursor lights up. Click it: once for a single polygon, three times for three
   points. Press the same button again to cancel.
   カーソルの下の面か頂点が光るのでクリックします。単一ポリゴンは1回、3点指定は3回です。中止は同じボタンをもう一度押します。
5. Adjust position, rotation and scale with the gauges.
   ゲージで位置・回転・拡縮を調整します。
6. **Save the character card.** Leaving the maker without saving discards the setup.
   **キャラカードを保存します。** 保存せずにキャラメイクを出ると、設定は残りません。

### Single polygon or three points / 単一ポリゴンと3点指定の使い分け

Either way the plugin remembers three vertices and follows them in the same way. **What changes is the size of the
triangle, and with it the trade-off between following fine local movement and keeping the direction steady.**

どちらを使っても、記録するのは3つの頂点で、追従の仕組みも同じです。**違うのは三角形の大きさで、
「その場所の細かい動きに付いていく」ことと「向きが安定する」ことの、どちらを取るかを選びます。**

| | Single polygon / 単一ポリゴン | Three points / 3点指定 |
|---|---|---|
| **Picks / 選ぶもの** | The one polygon you click / クリックしたポリゴン1枚 | Any three vertices, even on different meshes / 離れた3頂点。別々のメッシュでもよい |
| **Strength / 長所** | Follows the exact spot closely / その場所の動きに細かく付く | The direction stays steady / 向きが安定する |
| **Weakness / 短所** | On a tiny polygon, a slight deformation swings the direction / 面が小さいと、わずかな変形で向きが振れる | Fine movement inside the triangle is averaged out / 三角形の内側の細かい動きは均される |
| **Good for / 向くもの** | Small accessories: piercings, buttons / ピアスやボタンなど小さいアクセ | Large or long accessories such as ribbons; hair and curved areas with tiny polygons / リボンなど大きい・長いアクセ。面が細かい髪や、曲面 |

**Start with a single polygon. If the accessory wobbles, switch to three points.** The longer the accessory, the
more a small swing shows at its tip.

**まず単一ポリゴンで試し、アクセの向きがばたつくなら3点指定に替えてください。** 長いアクセほど、向きのわずかな振れが先端で大きく見えます。

Tips for three points / 3点指定のコツ:

- **Stay close to where the accessory goes.** It is placed at the center of the three points. If the triangle is too
  wide, that center drifts away from the surface.
  **付けたい場所のすぐ近くで取ります。** アクセは3点の中心に付くので、広げすぎると中心が表面から離れます。
- **Keep the triangle close to equilateral.** A thin one has an unstable direction. Triangles with an angle under
  8 degrees are rejected.
  **正三角形に近い形にします。** 細長い三角形は向きが安定しません。最小の角が8度未満のものは受け付けません。
- **Do not span parts that move separately,** such as the left and right breasts. The triangle itself changes shape
  and the accessory slips.
  **左右の胸のように、別々に動く場所をまたがないでください。** 三角形の形そのものが変わり、アクセがずれます。

### Adjust / 微調整する

- The axes belong to the surface: **X** = sideways, **Y** = up along the surface, **Z** = away from the surface.
  軸は面が基準です。**X**＝横、**Y**＝面の上、**Z**＝法線（浮き・沈み）。
- Press a gauge and drag left or right. The step you press sets the speed: fine on the left, coarse on the right.
  ゲージを押したまま左右に動かします。押した段で速さが決まり、左ほど細かく、右ほど大きく動きます。
- **Import vanilla values** copies the vanilla adjustment. **Reset all values** resets everything.
  **バニラの調整値を取り込む** でバニラの調整値を写し、**全座標を初期化** で初期値に戻します。

### Half-off clothes / 半脱の設定

Press **Half-off** in the panel to preview the half-off state, then pick a surface in the same way. That surface
is used only while the clothes are half off. If you set only the dressed state, the accessory disappears when the
clothes are half off. The preview ends when the panel is closed.

パネルの **全半脱** で半脱の見え方に切り替え、同じ手順で面を選びます。その面は半脱の間だけ使われます。
着衣用だけを設定した場合、半脱にするとアクセは消えます。見え方の切り替えは、パネルを閉じると元に戻ります。

### Change clothes / 着替えたとき

The surface belongs to the clothes or hair you picked it on. When you change them and the surface is gone, **the
accessory is hidden** and the panel says **Surface not found**. Pick a new surface, or put the original clothes back
on. To show the accessory at its vanilla position instead, turn off **Hide accessory with its surface**.

面は、選んだときの服や髪のものです。着替えて面が無くなると、**アクセは非表示になり**、パネルに **面が見つからない** と出ます。
面を選び直すか、元の服に戻してください。非表示にせずバニラの位置に出したいときは、**面が非表示ならアクセも隠す** を切ります。

### Remove and copy / 解除とコピー

- **Clear** removes the surfaces and coordinates of the slot, for both states, and returns the accessory to its
  vanilla position.
  **解除** で、その枠の面と座標を着衣・半脱ともに消し、アクセをバニラの位置へ戻します。
- When you copy a slot with the vanilla copy screen, **only the coordinates are carried over** (mirrored if the
  vanilla left/right flip is on). The source slot is never changed. Pick a surface on the destination to use them.
  バニラの画面で枠をコピーすると、**座標だけがコピー先へ写ります**（左右反転を選んでいれば反転します）。
  コピー元は変わりません。コピー先で面を選ぶと、写した座標が効きます。

---

## Configuration / 設定項目

`UserData\setting_BachiBittan\com.isimodaman.hs2.bachibittan.cfg`

| Section | Key | Default | Description / 説明 |
|---|---|---|---|
| General | Language | `Auto` | `Auto` / `Japanese` / `English`. Auto = Japanese on a Japanese OS, otherwise English / Auto は OS が日本語なら日本語、それ以外は英語 |
| General | Follow surfaces | `true` | Attach accessories to their surfaces / アクセを面に追従させる |
| General | Hide with surface | `true` | Hide the accessory while its surface is hidden or gone / 面が非表示のときや無いとき、アクセも隠す |
| General | Flip normal | `false` | Turn on if the accessory faces the wrong side / アクセが面の裏側を向くときに入れる |
| Picking | Pick surface | `false` | On while you are picking; same as the panel button / 面を選んでいる間だけ入る。パネルのボタンと同じ |
| Picking | Three points | `false` | Pick three points instead of a single polygon / 単一ポリゴンの代わりに3点指定を使う |
| Picking | Vertex target diameter (px) | `16` | Minimum size of the vertex target, 8–32 / 頂点を掴む範囲の下限（8〜32） |
| Display | Highlight held surface | `true` | Light up the surface in use while the panel is open / パネルを開いている間、使っている面を緑で示す |
| Display | Draw surface axes | `true` | Draw the X / Y / Z axes / 軸を赤・緑・青で示す |
| Display | Draw highlight on screen | `false` | Try this if the highlight does not show / 面のハイライトが出ないときに入れる |
| Panel | Position | `-1, -1` | Panel position; `-1, -1` = bottom right / パネルの位置。`-1, -1` で右下 |
| Panel | Scale | `1` | Panel size, 0.5–2 / パネルの拡大率 |
| Diagnostics | Compare with BakeMesh | `false` | For troubleshooting; heavy / 調査用。重い |
| Diagnostics | Dump renderers | `false` | For troubleshooting / 調査用 |
| Diagnostics | Log interval (s) | `0` | Above 0, writes a detailed log / 0 より大きくすると、詳しいログを書く |

ConfigurationManager shows these names in the selected language. In the file they are always in English.
ConfigurationManager では、選んだ言語の名前で出ます。ファイルの中では常に英語です。

---

## Reporting a problem / 不具合の報告

1. Set `Diagnostics` > `Detailed log interval (s)` to `1`, then reproduce the problem.
   「診断」>「詳しいログの間隔(秒)」を `1` にして、不具合を再現します。
2. Quit the game and attach `BepInEx\LogOutput.log` to an [issue](https://github.com/isimodaman/HS2BachiBittan/issues).
   The log contains folder paths of your PC; edit them out if you mind.
   ゲームを終了し、`BepInEx\LogOutput.log` を [Issue](https://github.com/isimodaman/HS2BachiBittan/issues) に添付してください。
   ログには PC のフォルダのパスが入ります。気になる場合は消してください。
3. Set it back to `0`. / 終わったら `0` に戻します。

---

## Known limitations / 既知の制限

- **3P and 4P are not supported yet.** Only one female is followed, and you cannot choose which.
  **3P・4Pにはまだ対応していません。** 追従するのは女性1人だけで、誰に追従するかは選べません。
- **The lobby is not supported yet.** The plugin may latch onto another character that is loaded there.
  **ロビーにはまだ対応していません。** そこに読み込まれている別のキャラを追従の対象にすることがあります。
- **Studio is not supported yet.** The plugin runs only in the main game.
  **スタジオにはまだ対応していません。** 動くのは本編だけです。
- **Male characters are not fully supported yet.** You can attach accessories in the male maker and save them, but in
  H scenes the plugin looks for a female only, so a male's accessories are not followed and end up misplaced. Planned
  for a later version.
  **男性キャラにはまだ完全には対応していません。** 男性のキャラメイクで貼り付けて保存することはできますが、Hシーンでは女性だけを
  探す作りなので、男性のアクセは面に追従せず、位置がずれます。今後の版で対応する予定です。
- **Slots 21 and later (MoreAccessories) are not supported.** Only the vanilla 20 slots can be set up.
  **21枠以降（MoreAccessories）は対象外です。** 設定できるのはバニラの20枠だけです。
- **Coordinate cards do not carry the setup.** It is stored in the character card.
  **コーデカードには保存されません。** 設定はキャラカードに入ります。
- **Changing clothes or hairstyle requires picking again.** Surfaces are recorded by mesh name and vertex number, so
  the accessory stays hidden until you pick a new one. The same happens when the body or head mesh is replaced with one
  that has a different vertex count.
  **服や髪型を替えたら、面を選び直してください。** 面はメッシュの名前と頂点番号で記録しているので、選び直すまでアクセは隠れたままです。
  素体や頭のメッシュを、頂点数の違うものに替えたときも同じです。
- **Some clothes cannot be picked.** Meshes that forbid reading are skipped.
  **選べない服があります。** 読み取りが禁止されたメッシュは対象から外れます。
- **Blend shape deformation, such as facial expressions, is not followed.** Only bone movement is calculated.
  **表情など、ブレンドシェイプによる変形には追従しません。** 計算しているのは骨による変形だけです。
- **Accessories cannot be attached to other accessories.** Two of them could end up following each other.
  **ほかのアクセの面には付けられません。** 互いに追従し合う形になりうるためです。
- **The first vanilla adjustment has no effect while a surface is set.** Use the panel instead.
  **面を設定した枠では、バニラの1つ目の調整が効きません。** パネルのゲージを使ってください。
- **There is no undo yet.** / **「戻す」「やり直す」はまだありません。**
- **The detailed log is in Japanese only.** Warnings follow the language setting.
  **詳しいログは日本語だけです。** 警告は、設定した言語で出ます。

---

## For developers / 開発者向け仕様解説

This chapter describes the current design and the reasons behind it. Source comments are in Japanese. Numbers such as
3.2 or V6 in them, and mentions of `CLAUDE.md`, refer to the author's design notes, which are not part of the repository.

いまの仕様とその理由を示します。ソースのコメントにある 3.2 や V6 などの番号と `CLAUDE.md` は、作者の設計資料のものです（リポジトリには含みません）。

### Architecture / 構成

```
FacePicker ──(3 vertices)──> BachiBittanController ──(card save / load)──> ExtensibleSaveFormat
                                     │
                                     ▼
          Proto1Follower ──(just before rendering)──> SlotFollower × slots ──> accessory
```

### Source map / ソースの地図

| File | Role / 役割 |
|---|---|
| `BachiBittanPlugin.cs` | Entry point, settings, patches / 入口・設定・パッチの登録 |
| `MakerEntry.cs` | Button in the Mods tab / Mods タブのボタン |
| `BachiBittanPanel.cs`, `Gauge.cs` | Panel and gauges (IMGUI) / 操作パネルとゲージ |
| `FacePicker.cs` | Picking and highlighting / 面の選択とハイライト |
| `FaceRecord.cs` | Three vertices and the "up" vector / 3頂点と「上」のベクトルの記録 |
| `SlotOffset.cs` | Position, rotation and scale / 位置・回転・拡縮 |
| `BachiBittanController.cs`, `ExtData.cs` | Per-character data and card storage / キャラごとのデータとカードへの保存 |
| `Proto1Follower.cs`, `SlotFollower.cs` | Following: all slots, and one slot / 追従（全体と、枠1つ分） |
| `ClothesStateHook.cs` | Temporary clothing preview in the maker / 着衣状態の一時的な切り替え |
| `CopyHook.cs` | Vanilla slot copy / バニラの枠コピーへの対応 |
| `Localize.cs`, `HS2_BachiBittan.xml` | Language switching and the translations / 言語の切り替えと訳 |
| `ConfigText.cs` | Settings with fixed names in the file and translated names on screen / 設定項目。ファイルの中の名前は固定し、画面の名前だけ訳す |
| `BbLog.cs` | Log output / ログの出し口 |

Sources are UTF-8 without BOM, LF. / ソースは UTF-8（BOM なし）・LF です。

### Data formats / 保存形式

Extended data of the character card, under the plugin GUID, version `2`. Slot numbers are zero-based.

キャラカードの拡張データに、プラグインの GUID を目印として入れます。版数は `2`、枠番号は 0 始まりです。

| Key | Value (tab-separated / タブ区切り) |
|---|---|
| `d<slot>`, `h<slot>` | Surface for dressed / half off: (kind, index, mesh name, vertex, vertex count) × 3, then the "up" vector as 2 numbers / 着衣用・半脱用の面。末尾の2つが「上」のベクトル |
| `pd<slot>`, `ph<slot>` | Position 3, rotation 3, scale 3. Omitted when unchanged; scale omitted when 1 / 座標。初期値なら書かず、等倍なら拡縮を省く |

The version number goes up only when an older plugin could misread the data. Data written by a newer version is neither
read nor overwritten.
版数を上げるのは、古い版が読み違えるおそれがあるときだけです。新しい版で書かれたデータは、読まず、上書きもしません。

### Interfaces / 外部との接点

- Harmony patches: `ChaControl.UpdateVisible`, `CvsA_Copy.CopyAccessory`, `EventSystem.RaycastAll`
- **Do not change after release / 公開後に変えてはいけないもの:** GUID `com.isimodaman.hs2.bachibittan`, the data keys above / 上の保存キー, the section and key names of the settings file / 設定ファイルの見出しと項目名, `UserData\setting_BachiBittan\`

### Design decisions / 設計上の判断

- **An accessory is placed from three vertices and one recorded vector, and nothing else.** Bones, body direction and
  scene never enter the calculation, in any mode. Each time something else was mixed in, it caused a misalignment.
  **アクセの位置は、3頂点と、記録したベクトル1つだけで決めます。** 骨・体の向き・場面は、どのモードでも計算に入れません。
  ほかの要素が混ざると、そのぶんずれるためです。
- **Vertices are read just before rendering** (`Application.onBeforeRender`), in every scene. BetterHScenes can move the
  breast physics there, after every `LateUpdate`; reading earlier would use a shape that is never drawn.
  **3頂点は、どの場面でも描画の直前に読みます。** BetterHScenes は胸の揺れをすべての `LateUpdate` より後へ回すことがあり、
  それより早く読むと、画面に出ない形を使ってしまいます。
- **The accessory sits on its own stand, outside the bones.** Bones can be scaled unevenly, which would distort it.
  **アクセは骨の外に置いた専用の土台に載せます。** 骨の倍率は縦・横・奥行きで違うことがあり、骨の下ではアクセが歪むためです。
- **A missing surface hides the accessory but never deletes the record.** Putting the original clothes back on restores it.
  **面が無いときは隠すだけで、記録は消しません。** 元の服に戻せば、そのまま元どおりになります。
- **The "up" vector is stored as a mix of two edges of the triangle,** so it turns together with the surface.
  **「上」は三角形の2辺の混ぜ方で記録します。** 面と一緒に回るので、体位が変わってもねじれません。

### Adding a language / 言語を足す

1. Add one line to `UiLanguage` in `Localize.cs`. / `Localize.cs` の `UiLanguage` に1行足します。
2. Add a `<localize language="...">` block with the same name to `HS2_BachiBittan.xml`. `target` is the Japanese text in
   the source, `value` is the translation.
   `HS2_BachiBittan.xml` に、同じ名前の `<localize language="...">` を足します。`target` はソースの日本語、`value` が訳です。

To correct a translation, edit the `.xml` and restart the game. No rebuild is needed.
訳を直すだけなら、`.xml` を書き換えてゲームを起動し直します。ビルドは要りません。

---

## Building from source / ソースからのビルド

References come from the IllusionMods NuGet feed set in `nuget.config`, so no game files need to be copied.
参照は `nuget.config` に書いてある IllusionMods の NuGet フィードから取るので、ゲームのファイルをコピーする必要はありません。

```bash
dotnet build BachiBittan/BachiBittan.csproj -c Release
```

The output is `HS2_BachiBittan.dll` and `HS2_BachiBittan.xml` in `BachiBittan\bin\Release\` (.NET Framework 4.6, C# 7.3).
`python tools/make_release.py` then builds the distribution zip in `release\`.
出力は `BachiBittan\bin\Release\` の `HS2_BachiBittan.dll` と `HS2_BachiBittan.xml` です（.NET Framework 4.6 / C# 7.3）。
続けて `python tools/make_release.py` を実行すると、配布用の zip が `release\` にできます。

---

## Credits / クレジット

- Concept, specification, UI design, gauge artwork — **isimodaman**
  企画・仕様策定・UIデザイン・ゲージの絵 — **いしもだマン**
- Implementation — **Claude (Anthropic)**
  実装 — **Claude (Anthropic)**
- Testing — **isimodaman**
  動作確認・テスト — **いしもだマン**

---

## License / ライセンス

MIT License — see [LICENSE](LICENSE). Copyright (c) 2026 isimodaman（いしもだマン）

The licence covers **this plugin's source code only**. Game assemblies referenced at build time belong to their
respective owners.

このライセンスが及ぶのは**本プラグインのソースコードのみ**です。ビルド時に参照するゲーム側のアセンブリは各権利者に帰属します。
