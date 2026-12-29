using System;
using System.Collections;
using AIChara;
using HarmonyLib;
using KKAPI.Maker;
using KKAPI.Utilities;
using UnityEngine;
using static HS2_BachiBittan.Localize;

namespace HS2_BachiBittan
{
    /// <summary>
    /// 操作パネル(仕様書 3.1)。**並びと見た目は isimodaman のデザイン画のとおり**(2026-12-27):
    ///   編集対象 / 位置・回転・拡縮のゲージ(5.3) / 初期化と取り込み / 表示モード(4.3) /
    ///   面の指定(3.2) / スイッチ
    /// 履歴(3.5)・コピー(3.4)は次の段。
    ///
    /// **何をしても高さが変わらないように並べる。** 面を選んでいる間はボタンの文字と働きを
    /// 差し替え、使えないものは消さずに薄くする ―― 高さが動くと押す場所がずれる。
    ///
    /// 作法は CLAUDE.md §8 のとおり:
    ///   背景は透過させない / 文字の幅は CalcSize で実測(ゲージだけは素材の寸法) /
    ///   位置と拡縮は Config に持つ / 拡縮は GUI.matrix を finally で戻す /
    ///   初期位置の右下寄せは2段構え / パネルの上の入力は EatInputInRect で食う
    ///   (パネルの外で押し始めたものと、ゲームの UI への当たりは別に扱う。下の「マウス」の節)
    ///
    /// **拡縮はボタンを置かない。** 触ってみて不要だったので、ConfigurationManager から
    /// 変えられるだけにしてある(Config「パネル / 拡縮」)。
    ///
    /// **画面に出す文字は `LC()` に通す**(日本語の原文が見出し。Localize)。言語で長さが変わるので、
    /// 行に収まるかどうかは `Measure` が実測して幅を決める。文字を足したら、そちらにも足すこと。
    /// </summary>
    internal class BachiBittanPanel : MonoBehaviour
    {
        /// <summary>"BBT1"。CLAUDE.md §8 の一覧で予約済み(§14 A4)。</summary>
        private const int WindowId = 0x42425431;

        private static bool _visible;

        private Rect _rect;
        private bool _placed;
        private float _width;

        private GUIStyle _head;         // 位置・回転・拡縮の見出し
        private GUIStyle _oneLine;      // 長い名前でも折り返さない行
        private GUIStyle _notice;       // 表示モードの右に出す一言
        private GUIStyle _hot;          // 効いているボタン
        private GUIStyle _gaugeBox;
        private GUIStyle _lineBox;
        private readonly GUIStyle[] _axisLabel = new GUIStyle[3];
        private float _axisW;
        private float _fieldW;
        private float _inner;           // 中身の幅
        private int _measured = -1;     // どの言語で測ったか(Localize.Revision)

        private const float ZeroW = 28f;
        private const float GaugeGap = 8f;   // ゲージと数値欄の間

        private static readonly Color HotColor  = new Color(0.82f, 0.66f, 0.17f);
        private static readonly Color LineColor = new Color(0.40f, 0.40f, 0.40f);

        /// <summary>伸びたときに画面からはみ出さないよう直すための控え。</summary>
        private float _lastHeight;

        // --- 画面の文字(日本語の原文)。**描くところと幅を測るところの両方で使うもの** ---

        private const string TxtModeHead   = "表示モード";
        private const string TxtHidden     = "(非表示)";
        private const string TxtOver       = "21枠以降は対象外";
        private const string TxtNoFace     = "面が未設定";
        private const string TxtNotSaved   = "カードに保存されない";
        private const string TxtStopped    = "追従を止めている";
        private const string TxtNotHolding = "追従できていない";
        private const string TxtNoSurface  = "面が見つからない";
        private const string TxtNoDressed  = "着衣用の面が未設定";
        private const string TxtNoHalfOff  = "半脱用の面が未設定";
        private const string TxtFaceHidden = "面が隠れている";
        private const string TxtSingle     = "単一ポリゴン";
        private const string TxtThree      = "3点指定";
        private const string TxtPick       = "親にする面を設定";
        private const string TxtCancel     = "中止";
        private const string TxtCancel3    = "中止 (頂点 {0}/3)";
        private const string TxtUndoPoint  = "1点戻す";
        private const string TxtClear      = "解除";
        private const string TxtReset      = "全座標を初期化";
        private const string TxtImport     = "バニラの調整値を取り込む";

        private static readonly string[] ModeNames = { "全着", "全半脱", "下着", "全裸" };

        private static readonly string[] SwitchNames =
        {
            "掴んでいる面を光らせる", "面の軸を描く(X赤 Y緑 Z青)", "面が非表示ならアクセも隠す",
            "法線を裏返す", "追従を有効にする",
        };

        // --- 座標の欄(5.3) ---

        private enum Kind { Pos = 0, Rot = 1, Scl = 2 }

        private static readonly string[] KindNames = { "位置", "回転", "拡縮" };

        /// <summary>面の軸の呼び方(5.2)。色は補助3軸と同じ(X赤 Y緑 Z青)。</summary>
        private static readonly string[] AxisNames = { "X 横", "Y 上", "Z 法線" };

        private static readonly Color[] AxisColors =
        {
            new Color(1f, 0.42f, 0.40f), new Color(0.38f, 0.91f, 0.38f), new Color(0.50f, 0.65f, 1f),
        };

        /// <summary>
        /// ゲージの段ごとの速さ(マウス 1px あたり)。**左が細かく、右が大きい。**
        /// 位置と大きさは数値欄の単位、回転は度。位置の 0.1 がバニラの最小刻み。
        /// </summary>
        private static readonly float[][] Speeds =
        {
            new[] { 0.002f,  0.005f, 0.01f,  0.02f,  0.05f, 0.1f,  0.2f  },
            new[] { 0.02f,   0.05f,  0.1f,   0.2f,   0.5f,  1f,    2f    },
            new[] { 0.0005f, 0.001f, 0.002f, 0.005f, 0.01f, 0.02f, 0.05f },
        };

        private readonly GaugeDrag _drag = new GaugeDrag();
        private Kind _dragKind;
        private int _dragAxis;

        // 打ちかけの文字を持つ欄。**値から作り直すと "0." や "-" が打てない**
        private string _focusedField;
        private string _focusedText = "";

        /// <summary>いま触っている枠と状態。**変わったら、打ちかけもドラッグも捨てる。**</summary>
        private int _editSlot = -1;
        private WearState _editState;

        /// <summary>
        /// 画面のキャラと、その割り当ての持ち主(7章)。**キャラが変わったら引き直す** ――
        /// `GetComponent` を毎フレーム回さないための控え。
        ///
        /// **取りまとめ(`Proto1Follower`)から借りない。** あちらは追従を切っている間
        /// 持ち主を更新しないので、キャラを替えたあとも前のキャラのものを持っている。
        /// パネルは追従が切れていても**今のキャラの**記録を見せたい。
        /// </summary>
        private ChaControl _cachedCha;
        private BachiBittanController _cachedData;

        /// <summary>
        /// パネルが開いているか。**面のハイライトと軸は、閉じている間は描かない。**
        /// Config の値そのものは書き換えない ―― 開き直したら元の設定で出てほしいので。
        /// </summary>
        internal static bool Visible { get { return _visible; } }

        internal static void Toggle()
        {
            if (_visible) Hide();
            else _visible = true;
        }

        internal static void Hide()
        {
            _visible = false;
            // **表示モードは設定のための一時的な見え方**(4.3)。閉じたら必ずゲームの状態に戻す ――
            // 残すと、ゲーム側で着衣を変えても見た目が変わらなくなる
            ClothesStateHook.Off();
            // **閉じるときは面の指定も中止する。** 閉じていると「中止」ボタンを押せないので、
            // 選択モードのまま置き去りになるとクリックがカメラに戻らない
            if (BachiBittanPlugin.SelectMode != null) BachiBittanPlugin.SelectMode.Value = false;
            if (BachiBittanPlugin.Picker != null) BachiBittanPlugin.Picker.ClearPicked();
        }

        private void OnDestroy()
        {
            _drag.End();
            GaugeArt.Release();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) _drag.End();   // 他の窓へ移ったままカーソルを隠し続けない
        }

        // ------------------------------------------------------------------
        // マウス ―― 後ろのゲーム画面との取り合い
        // ------------------------------------------------------------------

        /// <summary>パネルの画面上の実寸(拡縮ぶん掛かったもの)。OnGUI のたびに控える。</summary>
        private static Rect _screenRect;

        /// <summary>いまのマウスは、パネルの外で押し始めたものか。**離すまで食わない。**</summary>
        private bool _outsidePress;
        private int _outsideReleased = -1;   // 離したフレーム。まだなら -1

        /// <summary>カーソルがパネルの上に在るか。</summary>
        private static bool CursorOver
        {
            get
            {
                if (!_visible || !MakerAPI.InsideMaker) return false;
                Vector3 m = Input.mousePosition;
                return _screenRect.Contains(new Vector2(m.x, Screen.height - m.y));
            }
        }

        /// <summary>
        /// パネルの外で押し始めたマウスを、離すまで見張る。
        ///
        /// **食ってよいのは、パネルの中で押したものだけ。** バニラの調整画面は「見出しを押したまま
        /// 左右に動かす」と数値が動き、離した合図(`OnPointerUp`)で止まる(`CustomAcsDragValue`)。
        /// 押したままこのパネルの上へ来たところで `Input.ResetInputAxes()` を呼ぶと、その合図が
        /// 消えて**押されたままになり、マウスを動かすたびに数値が変わり続けた**(2026-12-27)。
        ///
        /// 押したことは Unity から聞く(ゲームの UI と同じ見え方になる)。離したことは Windows から
        /// 聞く ―― Unity 側の合図を誰かに消されても、こちらまで道連れにならないように。
        /// </summary>
        private void WatchOutsidePress()
        {
            if (!_outsidePress)
            {
                if (CursorOver) return;
                if (!Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1) && !Input.GetMouseButtonDown(2)) return;
                _outsidePress = true;
                _outsideReleased = -1;
                return;
            }

            if (GaugeDrag.AnyButtonDown) { _outsideReleased = -1; return; }

            // **離してもすぐには食わない。** Windows では離れていても、Unity に合図が出るのは
            // 次のフレームになることがある。そこで食うと、結局その合図を消してしまう
            if (_outsideReleased < 0) _outsideReleased = Time.frameCount;
            else if (Time.frameCount - _outsideReleased >= 2) _outsidePress = false;
        }

        /// <summary>
        /// カーソルがパネルの上に在る間、**ゲームの UI には「カーソルの下に何も無い」と答える。**
        ///
        /// このパネルは IMGUI で、ゲームの UI(uGUI)からは見えない。`ResetInputAxes()` が消すのは
        /// ボタンの合図だけで**カーソルの位置は消えない**ので、後ろのボタンが光り、誤って押せていた。
        /// 当たり判定の元締め(`EventSystem.RaycastAll`)の答えを空にすれば、光るのも押すのも
        /// ホイールで一覧が動くのも、まとめて止まる。
        ///
        /// 外で押し始めたドラッグは止めない ―― 離した合図は、押した相手へ直接届く。
        /// </summary>
        private static void HideFromGameUI(object raycastResults)
        {
            if (!CursorOver) return;
            IList hits = raycastResults as IList;
            if (hits != null) hits.Clear();
        }

        /// <summary>
        /// 上の差し込み。**型を名前で引くのは、UnityEngine.UI.dll への参照を増やさないため**
        /// (`MakerEntry.AddClickListener` と同じ)。見つからなければ例外で知らせる。
        /// </summary>
        internal static void InstallShield(Harmony harmony)
        {
            Type system = Type.GetType("UnityEngine.EventSystems.EventSystem, UnityEngine.UI", true);
            harmony.Patch(AccessTools.Method(system, "RaycastAll"),
                          postfix: new HarmonyMethod(typeof(BachiBittanPanel), "HideFromGameUI"));
        }

        /// <summary>ゲージのドラッグ。**追従(描画の直前)より先に値を入れる**ので、同じフレームで動く。</summary>
        private void Update()
        {
            if (MakerAPI.InsideMaker) WatchOutsidePress();
            if (!_drag.Active) return;

            Proto1Follower fol = BachiBittanPlugin.Follower;
            SlotFollower sf = fol != null ? fol.GetFollower(_editSlot) : null;

            // **ドラッグ中に枠や着衣状態が変わったら、そこで打ち切る**(4.3)。
            // 続けると、押したときとは別の座標を書き換えてしまう
            if (!_visible || !MakerAPI.InsideMaker
                || BachiBittanPlugin.CurrentSlot != _editSlot
                || !Editable(sf, _cachedData, _editSlot) || sf.UsingState != _editState)
            {
                _drag.End();
                return;
            }

            float value;
            if (!_drag.Tick(out value)) return;

            SlotOffset ofs = _cachedData.GetOffset(_editSlot, _editState);
            Vector3 v = Part(ofs, _dragKind);
            v[_dragAxis] = value;
            _cachedData.SetOffset(_editSlot, _editState, WithPart(ofs, _dragKind, v));
        }

        private void OnGUI()
        {
            if (!_visible || !MakerAPI.InsideMaker) { _focusedField = null; return; }

            EnsureStyles();

            float scale = Mathf.Clamp(BachiBittanPlugin.PanelScale.Value, 0.5f, 2.0f);

            if (_rect.width <= 0f)
            {
                Vector2 pos = BachiBittanPlugin.PanelPos.Value;
                _rect = new Rect(pos.x, pos.y, _width, 10f);
                // 位置が未設定(-1)なら、まず画面の外に置いて大きさを確定させ、Repaint で右下へ
                _placed = pos.x >= 0f && pos.y >= 0f;
                if (!_placed) { _rect.x = Screen.width; _rect.y = Screen.height; }
            }

            Matrix4x4 saved = GUI.matrix;
            try
            {
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

                // **背景を不透明にする。** 自前テクスチャを作らずに済む書き方(§8)
                GUI.DrawTexture(_rect, Texture2D.whiteTexture, ScaleMode.StretchToFill,
                                true, 0f, Color.black, 0f, 9f);

                _rect = GUILayout.Window(WindowId, _rect, DrawWindow, "HS2-BachiBittan",
                                         GUILayout.Width(_width));

                if (!_placed && Event.current.type == EventType.Repaint && _rect.height > 1f)
                {
                    _placed = true;
                    _rect.x = Screen.width / scale - _rect.width - 20f;
                    _rect.y = Screen.height / scale - _rect.height - 20f;
                }
                // **伸びたときだけ、画面からはみ出さないように寄せる。** 毎フレーム直すと
                // わざと端へ寄せたパネルが戻ってしまう
                if (_placed && Event.current.type == EventType.Repaint && _rect.height > _lastHeight + 1f)
                {
                    _lastHeight = _rect.height;
                    // 言語を変えた直後は、窓の幅がまだ前の言語のままのことがある
                    float w = Mathf.Max(_rect.width, _width);
                    _rect.x = Mathf.Max(0f, Mathf.Min(_rect.x, Screen.width / scale - w));
                    _rect.y = Mathf.Max(0f, Mathf.Min(_rect.y, Screen.height / scale - _rect.height));
                }
                // **動かし終えてから書く。** 書くたびに cfg がディスクへ保存される
                if (_placed && GUIUtility.hotControl == 0)
                    BachiBittanPlugin.PanelPos.Value = new Vector2(_rect.x, _rect.y);
            }
            finally
            {
                GUI.matrix = saved;   // **戻さないと他プラグインの GUI まで歪む**(§8)
            }

            // 画面上の実寸は拡縮ぶん掛かる(§8)
            _screenRect = new Rect(_rect.x * scale, _rect.y * scale, _rect.width * scale, _rect.height * scale);
            if (!_outsidePress) IMGUIUtils.EatInputInRect(_screenRect);
        }

        private void DrawWindow(int id)
        {
            // **閉じるボタンはタイトルバーの右端。** GUILayout に混ぜるとレイアウトが動くので
            // 先に GUI.Button で置く
            if (GUI.Button(new Rect(_width - 24f, 2f, 20f, 16f), "x")) { DropFocus(); Hide(); return; }

            Proto1Follower fol = BachiBittanPlugin.Follower;
            ChaControl cha = MakerAPI.GetCharacterControl();

            // **記録はキャラが持つ**(7章)
            if (!ReferenceEquals(cha, _cachedCha))
            {
                _cachedCha = cha;
                _cachedData = BachiBittanController.For(cha);
            }
            BachiBittanController data = _cachedData;

            // --- 対象。**アクセ画面で選んでいる枠に追従する** ---
            int slot = BachiBittanPlugin.CurrentSlot;
            SlotFollower sf = fol != null ? fol.GetFollower(slot) : null;
            bool picking = BachiBittanPlugin.SelectMode.Value;

            GUILayout.BeginVertical();

            GUILayout.Label("<b>" + LC("編集対象:") + "</b>  " + LC("枠") + " " + SlotText(cha, slot),
                            _oneLine, GUILayout.Width(_inner));

            DrawOffset(cha, slot, sf, data, picking);
            GUILayout.Space(6f);
            DrawModes(StatusText(cha, slot, sf, data));
            GUILayout.Space(6f);
            DrawPicking(slot, fol, data, picking);
            GUILayout.Space(4f);

            // --- スイッチ ---
            Toggle(BachiBittanPlugin.ShowHeldFace,      SwitchNames[0]);
            Toggle(BachiBittanPlugin.ShowAxes,          SwitchNames[1]);
            Toggle(BachiBittanPlugin.UseVisibilityGate, SwitchNames[2]);
            Toggle(BachiBittanPlugin.FlipNormal,        SwitchNames[3]);
            Toggle(BachiBittanPlugin.Enabled,           SwitchNames[4]);

            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        // ------------------------------------------------------------------
        // 表示モード(4.3)
        // ------------------------------------------------------------------

        /// <summary>
        /// 着衣の見え方。**切るボタンは置かない** ―― 設定のための一時的なものなので、
        /// パネルを閉じれば必ず戻る。部位ごとの個別切替も置かない(この4つで設定は足りる)。
        /// </summary>
        private void DrawModes(string status)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(LC(TxtModeHead), GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.Label(status, _notice, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            ModeButton(LC(ModeNames[0]), ClothesStateHook.AllDressed);
            ModeButton(LC(ModeNames[1]), ClothesStateHook.AllHalfOff);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            ModeButton(LC(ModeNames[2]), ClothesStateHook.Underwear);
            ModeButton(LC(ModeNames[3]), ClothesStateHook.Naked);
            GUILayout.EndHorizontal();
        }

        private void ModeButton(string text, byte[] mode)
        {
            if (HotButton(text, ReferenceEquals(ClothesStateHook.Mode, mode), (_inner - 4f) * 0.5f))
                ClothesStateHook.SetMode(mode);
        }

        /// <summary>
        /// 触れない理由・見えない理由の一言。**何も問題が無ければ空** ―― ふだんは何も出さない。
        /// 黙っていると、半脱にしたらアクセが消えたのが不具合なのか設定なのか分からない(4.1)。
        /// </summary>
        private static string StatusText(ChaControl cha, int slot, SlotFollower sf, BachiBittanController data)
        {
            if (slot >= BachiBittanController.MaxSlots) return LC(TxtOver);
            if (data == null || !data.Has(slot)) return LC(TxtNoFace);
            if (!BachiBittanController.Saveable) return LC(TxtNotSaved);
            if (!BachiBittanPlugin.Enabled.Value) return LC(TxtStopped);

            string hidden = BachiBittanPlugin.UseVisibilityGate.Value ? LC(TxtHidden) : "";
            if (sf != null && sf.SurfaceMissing) return LC(TxtNoSurface) + hidden;   // 服や髪を替えた(4.2)
            if (sf == null || !sf.Holding) return LC(TxtNotHolding);
            if (sf.ClothVisible) return "";

            FaceRecord rec = data.Get(slot, sf.UsingState);
            for (int k = 0; rec != null && k < 3; k++)
            {
                if (rec.Points[k].Target != TargetKind.Clothes) continue;

                byte now = ClothesStateHook.EffectiveState(cha, rec.Points[k].Index);
                if (now > 1) break;   // 脱いでいる
                WearState want = now == 1 ? WearState.HalfOff : WearState.Dressed;
                // 在るなら、もうすぐ追従側がそちらへ移る。**移る間の一瞬に言葉を出さない**
                return data.Get(slot, want) != null
                    ? "" : LC(want == WearState.Dressed ? TxtNoDressed : TxtNoHalfOff) + hidden;
            }
            return LC(TxtFaceHidden) + hidden;
        }

        // ------------------------------------------------------------------
        // 面の指定(3.2)
        // ------------------------------------------------------------------

        private void DrawPicking(int slot, Proto1Follower fol, BachiBittanController data, bool picking)
        {
            // 指定モードのラジオ。**いつでも選び直せる**(記録の形はどちらも同じ)
            FacePicker pk = BachiBittanPlugin.Picker;
            bool three = BachiBittanPlugin.ThreePointMode.Value;
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(!three, " " + LC(TxtSingle), GUILayout.Width((_inner - 4f) * 0.5f)) && three)
            {
                BachiBittanPlugin.ThreePointMode.Value = false;
                if (pk != null) pk.ClearPicked();
            }
            if (GUILayout.Toggle(three, " " + LC(TxtThree)) && !three)
            {
                BachiBittanPlugin.ThreePointMode.Value = true;
                if (pk != null) pk.ClearPicked();
            }
            GUILayout.EndHorizontal();

            // **選んでいる間は、同じ場所のボタンの文字と働きを差し替える。** 行を足すと高さが動く
            int picked = pk != null ? pk.PickedCount : 0;
            string main = !picking ? LC(TxtPick) : three ? string.Format(LC(TxtCancel3), picked) : LC(TxtCancel);
            GUI.enabled = picking || slot < BachiBittanController.MaxSlots;
            if (HotButton(main, picking, _inner))
            {
                BachiBittanPlugin.SelectMode.Value = !picking;
                if (pk != null) pk.ClearPicked();
            }

            if (picking && three)
            {
                GUI.enabled = picked > 0;
                if (GUILayout.Button(LC(TxtUndoPoint)) && pk != null) pk.UndoPickedPoint();
            }
            else
            {
                GUI.enabled = !picking && data != null && data.Has(slot);
                if (GUILayout.Button(LC(TxtClear)) && fol != null) fol.ClearAssignment();
            }
            GUI.enabled = true;
        }

        // ------------------------------------------------------------------
        // 相対座標(5.3)
        // ------------------------------------------------------------------

        /// <summary>
        /// 座標を触ってよいか。**見えていないアクセの座標は触らせない** ―― 半脱用の面が無いまま
        /// 全半脱にすると、追従側は隠れた着衣用を掴んでいる。そこで動かすと、
        /// 見えないところで着衣用が書き換わる。
        /// </summary>
        private static bool Editable(SlotFollower sf, BachiBittanController data, int slot)
        {
            return sf != null && sf.Holding && data != null
                   && BachiBittanPlugin.Enabled.Value
                   && data.Get(slot, sf.UsingState) != null
                   && (sf.ClothVisible || !BachiBittanPlugin.UseVisibilityGate.Value);
        }

        /// <summary>
        /// 相対座標の欄。**触るのは「いま使っている状態」の座標**(4.3 と同じ考え方) ――
        /// 人に状態を選ばせると、半脱に切り替えたのに気づかず着衣用を書き換える事故が起きる。
        /// 見えているアクセが動くほうが、必ず書き換わるほう。
        /// </summary>
        private void DrawOffset(ChaControl cha, int slot, SlotFollower sf, BachiBittanController data, bool picking)
        {
            WearState state = sf != null ? sf.UsingState : WearState.Dressed;
            bool usable = !picking && Editable(sf, data, slot);

            // **対象が変わったら打ちかけを捨てる。** 残すと前の枠の数字が別の枠の欄に見える
            if (slot != _editSlot || state != _editState)
            {
                _drag.End();
                _editSlot = slot;
                _editState = state;
                DropFocus();
            }

            SlotOffset ofs = usable ? data.GetOffset(slot, state) : default(SlotOffset);
            bool changed = false;

            for (int k = 0; k < 3; k++)
            {
                GUI.enabled = true;
                Line();
                GUI.enabled = usable;
                changed |= DrawGroup((Kind)k, ref ofs);
            }

            GUILayout.Space(4f);
            if (GUILayout.Button(LC(TxtReset)))
            {
                ofs = default(SlotOffset);
                changed = true;
                DropFocus();
            }

            if (GUILayout.Button(LC(TxtImport)))
            {
                SlotOffset vanilla;
                if (SlotOffset.TryFromVanilla(cha, slot, out vanilla))
                {
                    ofs = vanilla;
                    changed = true;
                    DropFocus();
                    BbLog.Info(string.Format(
                        "枠{0} の{1}へバニラの調整値を取り込んだ: {2}",
                        (slot + 1).ToString("00"), Proto1Follower.StateName(state), vanilla));
                }
            }

            if (changed && usable) data.SetOffset(slot, state, ofs);
            GUI.enabled = true;
        }

        /// <summary>見出しと3軸ぶんの行。どれかが変わったら true。</summary>
        private bool DrawGroup(Kind kind, ref SlotOffset ofs)
        {
            GUILayout.Label("<b>" + LC(KindNames[(int)kind]) + "</b>", _head);

            Vector3 v = Part(ofs, kind);
            float initial = kind == Kind.Scl ? 1f : 0f;   // **大きさの初期値は 1。** 0 だと消える
            bool changed = false;

            for (int i = 0; i < 3; i++)
            {
                string id = "BBT_" + (int)kind + i;
                GUILayout.BeginHorizontal();
                GUILayout.Label(LC(AxisNames[i]), _axisLabel[i], GUILayout.Width(_axisW));
                DrawGauge(id, kind, i, v[i]);
                GUILayout.Space(GaugeGap);

                float next = v[i];
                float typed;
                if (FloatField(id, v[i], out typed)) next = typed;
                if (GUILayout.Button(SlotOffset.Num(initial), GUILayout.Width(ZeroW))) { next = initial; DropFocus(); }
                GUILayout.EndHorizontal();

                // 打ちかけの "0" や "0." を大きさへ入れない。潰れて見えなくなる
                if (kind == Kind.Scl && next < SlotOffset.SclMin) next = v[i];
                if (next != v[i]) { v[i] = next; changed = true; }
            }

            if (changed) ofs = WithPart(ofs, kind, v);
            return changed;
        }

        /// <summary>
        /// ゲージ1本。押すとドラッグが始まる(動かすのは <see cref="Update"/>)。
        /// **押す前から、カーソルのある段まで光らせる** ―― どの速さになるかを先に見せるため。
        /// </summary>
        private void DrawGauge(string id, Kind kind, int axis, float value)
        {
            Rect r = GUILayoutUtility.GetRect(GaugeArt.Width, GaugeArt.Height, _gaugeBox,
                                              GUILayout.Width(GaugeArt.Width), GUILayout.Height(GaugeArt.Height));
            Event e = Event.current;
            bool over = GUI.enabled && !_drag.Active && r.Contains(e.mousePosition);

            int lit = 0;
            Color color = AxisColors[axis];
            if (_drag.Active && _drag.Id == id) lit = _drag.Step + 1;
            else if (over)
            {
                lit = GaugeArt.StepAt(e.mousePosition.x - r.x) + 1;
                color = Color.Lerp(color, Color.white, 0.45f);
            }
            GaugeArt.Draw(r, lit, color);

            if (!over || e.type != EventType.MouseDown || e.button != 0) return;

            int step = GaugeArt.StepAt(e.mousePosition.x - r.x);
            float min = float.MinValue, max = float.MaxValue;   // 回転は一周するので止めない
            if (kind == Kind.Pos) { min = -SlotOffset.PosLimit; max = SlotOffset.PosLimit; }
            if (kind == Kind.Scl) { min = SlotOffset.SclMin; max = SlotOffset.SclMax; }

            DropFocus();
            _dragKind = kind;
            _dragAxis = axis;
            _drag.Begin(id, step, Speeds[(int)kind][step], value, min, max);
            e.Use();
        }

        private static Vector3 Part(SlotOffset ofs, Kind kind)
        {
            return kind == Kind.Pos ? ofs.Pos : kind == Kind.Rot ? ofs.Rot : ofs.Scl;
        }

        private static SlotOffset WithPart(SlotOffset ofs, Kind kind, Vector3 v)
        {
            if (kind == Kind.Pos) ofs.Pos = v;
            else if (kind == Kind.Rot) ofs.Rot = v;
            else ofs.Scl = v;
            return ofs;
        }

        /// <summary>
        /// 数値欄。**打ちかけの文字を保ち、読めた時点で値に反映する**(Studio Map Editor の
        /// `TransformPad.FloatField` と同じ作法)。値から毎回作り直すと "0." や "-" が打てない。
        /// </summary>
        private bool FloatField(string id, float value, out float result)
        {
            result = value;
            string shown = _focusedField == id ? _focusedText : SlotOffset.Num(value);

            GUI.SetNextControlName(id);
            string s = GUILayout.TextField(shown, GUILayout.Width(_fieldW));

            if (GUI.GetNameOfFocusedControl() == id)
            {
                _focusedField = id;
                _focusedText = s;
            }
            else if (_focusedField == id) _focusedField = null;

            if (s == shown) return false;
            float parsed;
            if (!SlotOffset.TryNum(s, out parsed) || parsed == value) return false;
            result = parsed;
            return true;
        }

        /// <summary>
        /// 数値欄から抜ける。**ゲージなどで値を変えるときは必ず呼ぶ** ――
        /// 欄に入ったままだと打ちかけの文字が残り、変えた値が表示されない。
        /// </summary>
        private void DropFocus()
        {
            if (_focusedField == null) return;
            _focusedField = null;
            GUIUtility.keyboardControl = 0;
        }

        // ------------------------------------------------------------------
        // 部品
        // ------------------------------------------------------------------

        /// <summary>区切り線。</summary>
        private void Line()
        {
            Rect r = GUILayoutUtility.GetRect(_inner, 4f, _lineBox, GUILayout.Width(_inner), GUILayout.Height(4f));
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, LineColor, 0f, 2f);
        }

        /// <summary>**効いている間だけ黄色くなるボタン。** 一時的な状態に入っていることを色で言う。</summary>
        private bool HotButton(string text, bool on, float width)
        {
            if (!on) return GUILayout.Button(text, GUILayout.Width(width));

            Rect r = GUILayoutUtility.GetRect(new GUIContent(text), _hot, GUILayout.Width(width));
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, HotColor, 0f, 4f);
            return GUI.Button(r, "<b>" + text + "</b>", _hot);
        }

        private static void Toggle(BepInEx.Configuration.ConfigEntry<bool> entry, string text)
        {
            if (entry == null) return;
            bool now = GUILayout.Toggle(entry.Value, " " + LC(text));
            if (now != entry.Value) entry.Value = now;
        }

        /// <summary>「04 リボン」のように、画面の枠番号とアクセ名で言う。</summary>
        private static string SlotText(ChaControl cha, int slot)
        {
            if (slot < 0) return "―";
            return (slot + 1).ToString("00") + " " + AccessoryName(cha, slot);
        }

        /// <summary>
        /// アクセの名前。**ゲームのリストから引く** ――
        /// `ChaListControl.GetListInfo(CategoryNo, id)` が返す `ListInfoBase.Name` は
        /// 言語に応じた表示名で、MOD なら Sideloader が解決した名前になる。
        /// 引けなければオブジェクト名(`ca_slot03` など)で代える。
        /// </summary>
        private static string AccessoryName(ChaControl cha, int slot)
        {
            if (cha == null || cha.objAccessory == null
                || slot >= cha.objAccessory.Length || cha.objAccessory[slot] == null) return LC("(空)");

            try
            {
                ChaFileAccessory.PartsInfo p = cha.nowCoordinate.accessory.parts[slot];
                ChaListControl lst = Manager.Character.Instance != null
                    ? Manager.Character.Instance.chaListCtrl : null;
                if (lst != null)
                {
                    ListInfoBase info = lst.GetListInfo((ChaListDefine.CategoryNo)p.type, p.id);
                    if (info != null && !string.IsNullOrEmpty(info.Name)) return info.Name;
                }
            }
            catch
            {
                // 名前が引けないだけで困ることはない。オブジェクト名へ落とす
            }
            return cha.objAccessory[slot].name;
        }

        /// <summary>
        /// 見た目の部品。毎フレーム作らず一度だけ(§8)。寸法は <see cref="Measure"/>。
        /// </summary>
        private void EnsureStyles()
        {
            if (_head != null) { Measure(); return; }

            _head = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 18 };
            _oneLine = new GUIStyle(GUI.skin.label)
            {
                richText = true, wordWrap = false, clipping = TextClipping.Clip,
            };
            _notice = new GUIStyle(GUI.skin.label) { wordWrap = false };
            _notice.normal.textColor = new Color(1f, 0.79f, 0.30f);

            // **土台を外して、下に敷いた黄色を見せる。** 文字の寄せ方と余白は普通のボタンのまま
            _hot = new GUIStyle(GUI.skin.button) { richText = true };
            foreach (GUIStyleState st in new[] { _hot.normal, _hot.hover, _hot.active, _hot.focused })
            {
                st.background = null;
                st.textColor = new Color(0.08f, 0.08f, 0.08f);
            }

            // **上下の余白をボタンや欄(4px)より狭くする。** ゲージのほうが背が高いので、
            // 同じにすると行の中で欄が上へ寄る
            _gaugeBox = new GUIStyle { margin = new RectOffset(4, 4, 2, 2) };
            _lineBox = new GUIStyle { margin = new RectOffset(4, 4, 5, 3) };

            for (int i = 0; i < 3; i++)
            {
                _axisLabel[i] = new GUIStyle(GUI.skin.label) { wordWrap = false };
                _axisLabel[i].normal.textColor = AxisColors[i];
            }

            Measure();
        }

        /// <summary>
        /// 寸法は **`CalcSize` で実測する**(§8)。毎フレーム測らず、**言語が変わったときだけ**測り直す。
        ///
        /// 基準は座標の行(軸の名前・ゲージ・数値欄・初期値ボタン)。日本語ではほかの行は全部これに
        /// 収まるが、**訳すと長くなりうるので、ほかの行も測って足りなければ広げる。**
        /// </summary>
        private void Measure()
        {
            if (_measured == Revision) return;
            _measured = Revision;

            _axisW = 0f;
            for (int i = 0; i < 3; i++) _axisW = Mathf.Max(_axisW, TextWidth(_axisLabel[i], AxisNames[i]));
            _axisW += 4f;
            _fieldW = GUI.skin.textField.CalcSize(new GUIContent("-100.000")).x + 4f;

            _inner = _axisW + GaugeArt.Width + GaugeGap + _fieldW + ZeroW + 4f * 3f;

            // 1行まるごと使うもの
            GUIStyle button = GUI.skin.button, toggle = GUI.skin.toggle;
            foreach (string s in new[] { TxtPick, TxtCancel, TxtCancel3 }) Need(HotWidth(s));
            foreach (string s in new[] { TxtUndoPoint, TxtClear, TxtReset, TxtImport }) Need(TextWidth(button, s));
            foreach (string s in SwitchNames) Need(TextWidth(toggle, s, " "));

            // 半分ずつ使うもの
            foreach (string s in ModeNames) Need(HotWidth(s) * 2f + 4f);
            foreach (string s in new[] { TxtSingle, TxtThree }) Need(TextWidth(toggle, s, " ") * 2f + 4f);

            // 表示モードの見出しと、その右の一言。**(非表示) が付くのは、アクセを隠す理由になるものだけ**
            float notice = 0f;
            foreach (string s in new[] { TxtOver, TxtNoFace, TxtNotSaved, TxtStopped, TxtNotHolding })
                notice = Mathf.Max(notice, TextWidth(_notice, s));
            foreach (string s in new[] { TxtNoSurface, TxtNoDressed, TxtNoHalfOff, TxtFaceHidden })
                notice = Mathf.Max(notice, _notice.CalcSize(new GUIContent(LC(s) + LC(TxtHidden))).x);
            Need(TextWidth(GUI.skin.label, TxtModeHead) + 8f + notice);

            _width = _inner + 8f + GUI.skin.window.padding.horizontal;

            // 広がったぶん画面の右へはみ出しうるので、次の描画で寄せ直させる
            _lastHeight = 0f;
        }

        private void Need(float width) { _inner = Mathf.Max(_inner, Mathf.Ceil(width)); }

        private static float TextWidth(GUIStyle style, string japanese, string lead = "")
        {
            return style.CalcSize(new GUIContent(lead + LC(japanese))).x;
        }

        /// <summary>効いている間は太字になるボタンの幅。普通のときと広いほうを取る。</summary>
        private float HotWidth(string japanese)
        {
            return Mathf.Max(TextWidth(GUI.skin.button, japanese),
                             _hot.CalcSize(new GUIContent("<b>" + LC(japanese) + "</b>")).x);
        }
    }
}
