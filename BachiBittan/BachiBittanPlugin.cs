using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using KKAPI;
using KKAPI.Chara;
using KKAPI.Maker;
using UnityEngine;

namespace HS2_BachiBittan
{
    /// <summary>
    /// 服の表示ポリゴンの面をアクセサリーの親にする。
    ///
    /// クリックで基準面を選び(3.2 単一ポリゴン / 3点指定)、着衣状態ごとに記録を持ち(4.1 / 4.3)、
    /// **設定のある全スロットを同時に追従させる**。面からの**相対座標も枠 × 着衣状態ごとに持つ**(5.3)。
    /// どちらもキャラの拡張データとしてカードに残る(7章。`BachiBittanController`)。
    /// 座標はパネルのゲージで動かす(3.3)。
    ///
    /// コメントの節番号(3.2 など)と V 番号は、作者の基本仕様書のもの。
    /// </summary>
    [BepInPlugin(PLUGIN_GUID, PLUGIN_NAME, PLUGIN_VERSION)]
    [BepInProcess("HoneySelect2")]          // 本編のみ。VR・スタジオは初版の対象外(CLAUDE.md §14 A8)
    [BepInDependency(KoikatuAPI.GUID)]
    public class BachiBittanPlugin : BaseUnityPlugin
    {
        // === VERSION / GUID DEFINITION ===
        // ここ1箇所のみ。ログ文字列等にハードコードしないこと。
        // Properties/AssemblyInfo.cs の AssemblyVersion / AssemblyFileVersion とは手動で同期させる。
        // 注意: 設定ファイル名は GUID から決まる(<GUID>.cfg)。置き場所は設定フォルダ(UseSettingFolderConfig)。
        public const string PLUGIN_GUID    = "com.isimodaman.hs2.bachibittan";
        public const string PLUGIN_NAME    = "HS2-BachiBittan";
        public const string PLUGIN_VERSION = "0.12.1.0";

        /// <summary>設定フォルダ(仕様書 8章 / CLAUDE.md §14 A3)。配布後は変えない。</summary>
        internal const string SettingFolderName = "setting_BachiBittan";

        /// <summary>ログの接頭辞。出すときは <see cref="BbLog"/> を通す。</summary>
        internal const string LogTag = "[BBT] ";

        internal static ManualLogSource Log;
        internal static BachiBittanPlugin Instance;
        internal static Proto1Follower Follower;
        internal static FacePicker Picker;

        private static int _lastSlot;

        /// <summary>
        /// パネルが表示・編集する枠。**アクセ画面で選んでいる枠に追従する**
        /// (`AccessoriesApi.SelectedMakerAccSlot`)。
        ///
        /// **-1 のときは最後に有効だった枠を返す。** アクセタブの外(体型・服など)では -1 になるので、
        /// そのまま使うとタブを移った瞬間にパネルの表示が消える。「取れない」と
        /// 「取れない状態が続いている」を区別する(CLAUDE.md §7)。
        ///
        /// **追従そのものは全枠ぶん動く。** この値が決めるのは、パネルの表示対象と、
        /// 面のハイライト・軸をどの枠について描くかだけ(全枠ぶん光ると見分けがつかない)。
        /// </summary>
        internal static int CurrentSlot
        {
            get
            {
                int sel = AccessoriesApi.SelectedMakerAccSlot;
                if (sel >= 0) _lastSlot = sel;
                return _lastSlot;
            }
        }

        // === 設定 ===
        // **cfg の見出しと項目名は英語で固定。** 画面に出る名前だけを訳す(ConfigText)。
        internal static ConfigEntry<UiLanguage> Language;
        internal static ConfigEntry<bool>   SelectMode;
        internal static ConfigEntry<bool>   ThreePointMode;
        internal static ConfigEntry<int>    VertexHitDiameter;
        internal static ConfigEntry<bool>   HighlightOnScreen;
        internal static ConfigEntry<bool>   ShowHeldFace;
        internal static ConfigEntry<bool>   ShowAxes;
        internal static ConfigEntry<bool>   UseVisibilityGate;
        internal static ConfigEntry<bool>   Enabled;
        internal static ConfigEntry<bool>   FlipNormal;
        internal static ConfigEntry<bool>   CompareWithBakeMesh;
        internal static ConfigEntry<bool>   DumpRenderers;
        internal static ConfigEntry<float>  LogInterval;

        // パネル(§8: 位置と拡縮は Config に持つ)
        internal static ConfigEntry<Vector2> PanelPos;
        internal static ConfigEntry<float>   PanelScale;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            UseSettingFolderConfig();

            Localize.Load();
            ConfigText cfg = BindSettings();

            // 切り替えはその場で効く。パネルは次の描画で測り直し、設定画面は次に開いたときに変わる。
            // 「Mods」タブのボタンだけは、次にキャラメイクへ入ったとき(文字を後から変えられない)
            Language.SettingChanged += (sender, e) =>
            {
                Localize.Apply(Language.Value);
                cfg.Refresh();
            };

            // **入れ子クラスのパッチは PatchAll(typeof(本体)) の走査対象外**(CLAUDE.md §7)。
            // パッチ用の型を名指しする
            Harmony.CreateAndPatchAll(typeof(ClothesStateHook.UpdateVisiblePatch), PLUGIN_GUID);

            // バニラの「スロットのコピー」に合わせて、座標だけをコピー先へ写す(3.4)。
            // **差し込めなくても、ほかの機能は動かす** ―― ここで例外を外へ出すと Awake ごと止まる
            try { Harmony.CreateAndPatchAll(typeof(CopyHook.CopyAccessoryPatch), PLUGIN_GUID); }
            catch (Exception ex)
            {
                BbLog.Warn(Localize.LC("コピーへの対応を組み込めなかった。アクセをコピーしても座標は写らない: ") + ex);
            }

            // 操作パネルの後ろに在るゲームのボタンを反応させない。**これも、だめでも先へ進む**
            try { BachiBittanPanel.InstallShield(new Harmony(PLUGIN_GUID)); }
            catch (Exception ex)
            {
                BbLog.Warn(Localize.LC("操作パネルの後ろのボタンが反応することがある(当たり判定を止められなかった): ") + ex);
            }

            // **割り当ての持ち主をキャラごとに登録する**(7章)。
            // 第1引数が ESF の目印になるので GUID をそのまま渡す(CLAUDE.md §3)
            CharacterApi.RegisterExtraBehaviour<BachiBittanController>(PLUGIN_GUID);

            MakerEntry.Register();                             // Mods タブのボタン(3.0)
            gameObject.AddComponent<BachiBittanPanel>();        // 操作パネル(3.1)
            Picker = gameObject.AddComponent<FacePicker>();      // 基準面の選択(3.2)
            Follower = gameObject.AddComponent<Proto1Follower>();   // 面への追従(13.3)

            BbLog.Always("=== " + PLUGIN_NAME + " v" + PLUGIN_VERSION + " loaded ===");
        }

        /// <summary>
        /// 設定の項目を作る。第1・第2引数が cfg の名前(固定)、その次の行が画面の名前(訳す)。
        /// **公開したら、cfg の名前は変えない。** 変えると利用者の設定が既定値へ戻る。
        /// </summary>
        private ConfigText BindSettings()
        {
            ConfigText cfg = new ConfigText(Config);

            // **言語だけは先に作る。** 残りの説明文(cfg のコメントになる)を、選ばれた言語で書くため。
            // どの言語の人にも読めないと切り替えられないので、これだけは両方の言葉で書く
            Language = cfg.Bind("General", "Language", UiLanguage.Auto,
                "全般", "Language / 言語",
                "Auto = Japanese on a Japanese OS, otherwise English / "
                + "Auto は OS が日本語なら日本語、それ以外は英語");
            Localize.Apply(Language.Value);
            cfg.Refresh();

            Enabled = cfg.Bind("General", "Follow surfaces", true,
                "全般", "有効",
                "アクセを面に追従させる。切ると追従をやめ、アクセをバニラの位置へ戻す。");

            UseVisibilityGate = cfg.Bind("General", "Hide with surface", true,
                "全般", "面が非表示ならアクセも隠す",
                "基準面が表示されていない間、アクセも隠す(脱いだときなど)。"
                + "服や髪型を替えて、基準面そのものが無くなったときも隠す。"
                + "切ると、基準面が無いアクセはバニラの位置に出る。");

            FlipNormal = cfg.Bind("General", "Flip normal", false,
                "全般", "法線を裏返す",
                "アクセが面の裏側を向いてしまうときに入れる。");

            SelectMode = cfg.Bind("Picking", "Pick surface", false,
                "面の選択", "面を選ぶ",
                "入れると、キャラメイクでカーソルの下の面が光り、クリックした面が基準面になる。"
                + "決まると自動で切れる。選んでいる間は、クリックしてもカメラは動かない。");

            ThreePointMode = cfg.Bind("Picking", "Three points", false,
                "面の選択", "3点指定にする",
                "基準面の選び方。切ると単一ポリゴン(1クリック)、入れると3点指定(3クリックで、離れた3つの頂点を選ぶ)。"
                + "面が細かい・曲がりが強い・アクセが面に比べて大きいときは、3点指定が向く。いつでも選び直せる。");

            VertexHitDiameter = cfg.Bind("Picking", "Vertex target diameter (px)", 16,
                "面の選択", "頂点のヒット判定の直径(px)",
                "3点指定で、カーソルが頂点を掴んだとみなす範囲の直径(画面上)。"
                + "これは下限で、実際の範囲は画面に見えている三角形の大きさに応じて広がる(いちばん短い辺の35%)。"
                + "候補はカーソルの下の三角形の3頂点だけなので、広げても隣の頂点は拾わない。",
                new AcceptableValueRange<int>(8, 32));

            ShowHeldFace = cfg.Bind("Display", "Highlight held surface", true,
                "表示", "掴んでいる面を光らせる",
                "使っている基準面を緑で光らせておく(選んでいる間の色は黄)。");

            ShowAxes = cfg.Bind("Display", "Draw surface axes", true,
                "表示", "面の軸を描く",
                "使っている面の軸を描く(X=赤、Y=緑、Z=青)。"
                + "パネルの Z は法線(浮き・沈み)、Y は面の上、X は面の横に効く。");

            HighlightOnScreen = cfg.Bind("Display", "Draw highlight on screen", false,
                "表示", "ハイライトを画面に描く",
                "面のハイライトが出ないときに入れる。3D で重ねる代わりに、画面の上に三角形を塗る。");

            PanelPos = cfg.Bind("Panel", "Position", new Vector2(-1f, -1f),
                "パネル", "位置",
                "操作パネルの左上の位置。-1,-1 なら、次に開いたときに画面の右下へ置く。");

            PanelScale = cfg.Bind("Panel", "Scale", 1.0f,
                "パネル", "拡縮",
                "操作パネルの拡大率。",
                new AcceptableValueRange<float>(0.5f, 2.0f));

            // **既定は切。** 毎フレーム焼くので重く、計算が合うことは確かめ終えている
            CompareWithBakeMesh = cfg.Bind("Diagnostics", "Compare with BakeMesh", false,
                "診断", "BakeMeshと突き合わせる",
                "調査用。頂点の計算結果を SkinnedMeshRenderer.BakeMesh と比べ、差を詳しいログに出す。毎フレーム焼くので重い。");

            DumpRenderers = cfg.Bind("Diagnostics", "Dump renderers", false,
                "診断", "レンダラ一覧をログに出す",
                "調査用。その部位の描画部品の名前・種類・頂点数・読み取りの可否・ブレンドシェイプの数を、"
                + "1回だけログに出す。出すと自動で切れる。");

            // **既定は切。** 不具合を調べるときだけ上げてもらう
            LogInterval = cfg.Bind("Diagnostics", "Log interval (s)", 0f,
                "診断", "詳しいログの間隔(秒)",
                "調査用。0 より大きくすると、追従の様子をこの間隔でログに書く。0 なら、書くのは警告だけ。",
                new AcceptableValueRange<float>(0f, 10f));

            return cfg;
        }

        /// <summary>
        /// cfg を UserData\setting_BachiBittan\ へ移す(CLAUDE.md §5)。
        /// Config.Bind より前に呼ぶこと。失敗したら BepInEx\config のまま動かす。
        /// </summary>
        private void UseSettingFolderConfig()
        {
            try
            {
                string folder  = Path.Combine(Path.Combine(Paths.GameRootPath, "UserData"), SettingFolderName);
                string newPath = Path.Combine(folder, PLUGIN_GUID + ".cfg");

                Directory.CreateDirectory(folder);

                FieldInfo field = AccessTools.Field(typeof(BaseUnityPlugin), "<Config>k__BackingField");
                if (field == null)
                {
                    foreach (FieldInfo f in typeof(BaseUnityPlugin).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                    {
                        if (f.FieldType == typeof(ConfigFile)) { field = f; break; }
                    }
                }
                if (field == null)
                {
                    BbLog.Warn("Could not redirect settings; using BepInEx\\config");
                    return;
                }
                field.SetValue(this, new ConfigFile(newPath, true, MetadataHelper.GetMetadata(this)));
            }
            catch (Exception ex)
            {
                BbLog.Warn("Could not use UserData\\" + SettingFolderName + " for settings ("
                               + ex.Message + "); using BepInEx\\config");
            }
        }
    }
}
