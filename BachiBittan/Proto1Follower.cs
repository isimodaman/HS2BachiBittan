using System;
using System.Collections.Generic;
using System.Text;
using AIChara;
using BepInEx.Configuration;
using KKAPI.Maker;
using UnityEngine;
using static HS2_BachiBittan.Localize;

namespace HS2_BachiBittan
{
    /// <summary>
    /// 追従の取りまとめ。**基準面は FacePicker がクリックで決め**(仕様書 3.2)、
    /// ここは **設定のある全スロットを同時に動かす**。枠1つぶんの処理は <see cref="SlotFollower"/>。
    ///
    /// 動かす時点:
    ///   **どの場面でも、描画の直前**(`Application.onBeforeRender`)。LateUpdate がすべて済んだ後に来る。
    ///   アクセは3頂点だけで置くので、**読む3頂点が画面に出るものと同じでなければ必ずずれる。**
    ///   v0.11.2.0 までは LateUpdate の最後(31000)で読んでいたが、BetterHScenes が H の間だけ
    ///   胸の揺れをこの時点へ回す(「Run breast physics after IK」)ため、揺れる前の胸に
    ///   アクセが付いていた(2026-12-28)。**場面ごとに時点を変えないこと** ―― ずれの元になる。
    /// </summary>
    internal class Proto1Follower : MonoBehaviour
    {
        /// <summary>キャラを見失ったときに探し直す間隔(秒)。`FindObjectsOfType` は重い。</summary>
        private const float TargetRetryInterval = 1.0f;

        /// <summary>枠番号 → その枠の追従。**設定のある枠ぶんだけ在る。**</summary>
        private readonly Dictionary<int, SlotFollower> _followers = new Dictionary<int, SlotFollower>();

        /// <summary>辞書を列挙しながら消せないので、消す枠を一旦ここへ控える。</summary>
        private readonly List<int> _removing = new List<int>();

        private ChaControl _cha;

        /// <summary>
        /// 対象キャラの割り当ての持ち主。**`_cha` と対で持ち替える** ――
        /// `GetComponent` は毎フレーム回すものではない(7章)。
        /// </summary>
        private BachiBittanController _data;

        private float _nextTargetTry;
        private readonly WarnGate _warnGate = new WarnGate();

        /// <summary>
        /// 描画直前の処理の並び。**数の大きいほうが後。** 指定の無いもの(BetterHScenes の
        /// 胸の揺れなど)は 0 なので、必ずその後になる。
        /// </summary>
        private const int RenderOrder = 31000;

        private int _doneFrame = -1;

        private void OnEnable() { Application.onBeforeRender += BeforeRender; }

        private void OnDisable() { Application.onBeforeRender -= BeforeRender; }

        [BeforeRenderOrder(RenderOrder)]
        private void BeforeRender()
        {
            if (Time.frameCount == _doneFrame) return;   // 1フレームに1回でよい
            _doneFrame = Time.frameCount;

            // Unity が吐く例外は LogOutput.log に残らない(CLAUDE.md §9)ので、自分で書く。
            // **外へ漏らさない** ―― 他のプラグインの描画直前の処理まで止まる
            try { Tick(); }
            catch (Exception ex)
            {
                Warn(LC("アクセの追従で例外: ") + ex);
            }
        }

        private void Tick()
        {
            if (BachiBittanPlugin.Enabled == null || !BachiBittanPlugin.Enabled.Value) { ReleaseAll(); return; }

            ChaControl cha = EnsureTarget();
            if (cha == null) { ReleaseAll(); return; }

            // **キャラが変わったら持ち主も引き直す。** 記録はキャラごとに在る(7章)
            if (!ReferenceEquals(cha, _cha)) { _cha = cha; _data = BachiBittanController.For(cha); }

            if (_data == null)
            {
                // 登録が効いていないか、キャラがまだ出来ていない。**数フレームで直ることがある**
                Warn(LC("キャラに BachiBittan のデータ置き場が無い"));
                ReleaseAll();
                return;
            }

            Sync();

            // **選択中の枠にだけ、重い診断と毎秒ログを許す。** 全枠ぶん出すとログが読めない
            int cur = BachiBittanPlugin.CurrentSlot;
            foreach (SlotFollower f in _followers.Values)
                f.Tick(_cha, _data, f.Slot == cur);
        }

        /// <summary>
        /// 設定のある枠と、動かしている枠を突き合わせる。
        /// 増えていれば作り、**設定が消えていれば元の位置へ戻してから捨てる。**
        /// </summary>
        private void Sync()
        {
            foreach (int slot in _data.Slots)
            {
                if (!_data.Has(slot)) continue;
                if (!_followers.ContainsKey(slot)) _followers[slot] = new SlotFollower(slot);
            }

            _removing.Clear();
            foreach (int slot in _followers.Keys)
                if (!_data.Has(slot)) _removing.Add(slot);

            foreach (int slot in _removing)
            {
                _followers[slot].Dispose();
                _followers.Remove(slot);
            }
        }

        /// <summary>掴んでいるアクセを全部元へ戻す。**設定は捨てない**(「解除」とは別物)。</summary>
        private void ReleaseAll()
        {
            foreach (SlotFollower f in _followers.Values) f.Release();
        }

        private void Awake()
        {
            if (BachiBittanPlugin.Instance != null)
                BachiBittanPlugin.Instance.Config.SettingChanged += OnSettingChanged;
        }

        private void OnDestroy()
        {
            if (BachiBittanPlugin.Instance != null)
                BachiBittanPlugin.Instance.Config.SettingChanged -= OnSettingChanged;
            foreach (SlotFollower f in _followers.Values) f.Dispose();
            _followers.Clear();
        }

        /// <summary>
        /// **解決し直すのは、レンダラ一覧を頼まれたときだけ。** ほかの設定は毎フレーム
        /// 読んでいるので、変えた次のフレームには効いている。
        ///
        /// v0.9.0.0 までは**どの設定でも**全枠を 0.6秒 止めていた。パネルの位置も設定なので、
        /// パネルを動かすだけで追従が止まっていた。
        /// </summary>
        private void OnSettingChanged(object sender, SettingChangedEventArgs e)
        {
            if (!ReferenceEquals(e.ChangedSetting, BachiBittanPlugin.DumpRenderers)) return;
            if (!BachiBittanPlugin.DumpRenderers.Value) return;   // 出し終えて自分で切ったとき
            foreach (SlotFollower f in _followers.Values) f.Invalidate();
        }

        // ------------------------------------------------------------------
        // 対象のキャラ
        // ------------------------------------------------------------------

        /// <summary>
        /// 対象のキャラ。**持っているものが使えるうちは探し直さない** ――
        /// `FindObjectsOfType` を毎フレーム回すわけにはいかない。
        /// キャラメイクでは編集対象が差し替わりうるので、そこだけ毎フレーム見る(KKAPI 経由で軽い)。
        /// </summary>
        private ChaControl EnsureTarget()
        {
            if (MakerAPI.InsideMaker)
            {
                ChaControl maker = MakerAPI.GetCharacterControl();
                if (maker != null && maker.objClothes != null && maker.objAccessory != null) return maker;
            }

            if (_cha != null && _cha.objClothes != null && _cha.objAccessory != null) return _cha;

            if (Time.unscaledTime < _nextTargetTry) return null;
            _nextTargetTry = Time.unscaledTime + TargetRetryInterval;
            return FindTarget();
        }

        /// <summary>
        /// 本編・H シーンでは女性を探す。**sex は 0=男性 / 1=女性**
        /// (`Manager/Character.cs:64` の `CreateChara(byte _sex, ...)` を
        ///  `HScene.cs:426` が `chaFemales[0] = CreateChara(1, ...)` と呼んでいる。
        ///  `ChaControl.cs:368` も `(_sex == 0) ? "ill_Default_Male" : "ill_Default_Female"`)。
        /// </summary>
        private ChaControl FindTarget()
        {
            ChaControl[] all = UnityEngine.Object.FindObjectsOfType<ChaControl>();
            if (all != null)
            {
                foreach (ChaControl c in all)
                {
                    if (c == null || c.sex != 1) continue;                      // 1 = 女性
                    if (c.objClothes == null || c.objAccessory == null) continue;
                    return c;
                }
            }

            // タイトル画面のように、居ないのが普通の場面もあるので警告にはしない
            if (!BbLog.Detail) return null;

            // 見つからないときは「何が居たか」まで出す。「居ない」だけでは切り分けられない
            StringBuilder sb = new StringBuilder();
            sb.Append("対象のキャラが見つからない (InsideMaker=").Append(MakerAPI.InsideMaker);
            sb.Append(" / ChaControl=").Append(all == null ? 0 : all.Length);
            if (all != null)
            {
                foreach (ChaControl c in all)
                {
                    if (c == null) { sb.Append(" [null]"); continue; }
                    sb.Append(string.Format(" [{0} sex={1} 服={2} アクセ={3}]",
                        c.name, c.sex,
                        c.objClothes == null ? "無" : "有",
                        c.objAccessory == null ? "無" : "有"));
                }
            }
            sb.Append(")");
            string msg = sb.ToString();
            if (_warnGate.Pass(msg)) BbLog.Info(msg);
            return null;
        }

        // ------------------------------------------------------------------
        // パネル・ピッカーへの口 ―― **選択中の枠のことを答える**
        // ------------------------------------------------------------------

        /// <summary>選択中の枠の追従。設定が無ければ null。</summary>
        internal SlotFollower Current
        {
            get
            {
                SlotFollower f;
                return _followers.TryGetValue(BachiBittanPlugin.CurrentSlot, out f) ? f : null;
            }
        }

        /// <summary>枠を名指しで引く(パネルの一覧用)。</summary>
        internal SlotFollower GetFollower(int slot)
        {
            SlotFollower f;
            return _followers.TryGetValue(slot, out f) ? f : null;
        }

        /// <summary>
        /// その枠の面が決め直されたので、掴み直す。**面を選び直したら必ず呼ぶ** ――
        /// 追従側は前の面の頂点を控えたまま動くので、言われないと移らない。
        /// </summary>
        internal void FaceChanged(int slot)
        {
            SlotFollower f;
            if (_followers.TryGetValue(slot, out f)) f.Invalidate();
        }

        /// <summary>選択中の枠が追従できているか。</summary>
        internal bool Ready { get { SlotFollower f = Current; return f != null && f.Ready; } }

        /// <summary>選択中の枠の基準面が描かれているか(4.1)。</summary>
        internal bool ClothVisible { get { SlotFollower f = Current; return f != null && f.ClothVisible; } }

        /// <summary>選択中の枠へ実際に適用した回転。補助3軸はこれを使う。</summary>
        internal Quaternion FaceRotation
        {
            get { SlotFollower f = Current; return f != null ? f.FaceRotation : Quaternion.identity; }
        }

        /// <summary>選択中の枠がどちらの記録で追従しているか(4.1)。</summary>
        internal WearState UsingState
        {
            get { SlotFollower f = Current; return f != null ? f.UsingState : WearState.Dressed; }
        }

        /// <summary>
        /// 選択中の枠の基準面の、いまのワールド座標。FacePicker が常時ハイライトに使う。
        /// **全枠ぶん光らせると見分けがつかない**ので、選択中の枠だけ。
        /// </summary>
        internal bool TryGetFace(out Vector3 a, out Vector3 b, out Vector3 c, out int layer)
        {
            SlotFollower f = Current;
            if (f != null) return f.TryGetFace(out a, out b, out c, out layer);
            a = b = c = Vector3.zero;
            layer = 0;
            return false;
        }

        internal static string StateName(WearState s)
        {
            return s == WearState.Dressed ? "着衣用" : "半脱用";
        }

        /// <summary>
        /// 選択中の枠の割り当てを解除する(仕様書 3.1)。**アクセを元へ戻してから**忘れる。
        /// 「中止」(面選択モードを抜けるだけ)とは別物。
        ///
        /// **持ち主はここで引き直す。`_data` は使わない** ―― あれは追従が動いている間しか
        /// 更新されない。追従を切ったまま起動すると空のままで、「解除した」とログに出るのに
        /// 設定が残り、面を選び直すと古い座標がそのまま効いていた(2026-12-27)。
        /// 切っている間にキャラを替えたときも、前のキャラのものを消してしまう。
        /// </summary>
        internal void ClearAssignment()
        {
            int slot = BachiBittanPlugin.CurrentSlot;
            string name = "枠" + (slot + 1).ToString("00");

            BachiBittanController data = MakerAPI.InsideMaker
                ? BachiBittanController.For(MakerAPI.GetCharacterControl())
                : _data;
            bool had = ForgetSlot(data, slot);

            // **消えたときだけ「解除した」と書く。** 消せていないのに書くと、ログが嘘になる
            if (data == null)
                BbLog.Warn(LC("解除できなかった。キャラに BachiBittan のデータ置き場が無い"));
            else
                BbLog.Info(name
                    + (had ? " の割り当てを解除した(面も座標も消した。アクセはバニラの位置)"
                           : " には解除する割り当てが無かった"));
        }

        /// <summary>
        /// 枠1つを手放し、設定(面・座標)も捨てる。**アクセを元へ戻すのが先。**
        /// 通るのは「解除」だけ。バニラのコピーでは呼ばない ―― コピー元の設定には触らない(3.4)。
        /// </summary>
        /// <returns>設定があったか。</returns>
        internal bool ForgetSlot(BachiBittanController data, int slot)
        {
            SlotFollower f;
            if (_followers.TryGetValue(slot, out f))
            {
                f.Dispose();
                _followers.Remove(slot);
            }
            if (data == null) return false;

            bool had = data.Has(slot);
            data.Clear(slot);
            return had;
        }

        /// <summary>
        /// キャラメイクを出るときの後始末。**追従の器だけ捨てて、記録は捨てない。**
        ///
        /// v0.7.1.0 までは記録も捨てていた ―― プロセスに1組しか持てず、残すと次のキャラに
        /// 前のキャラの面を当てにいったため。**記録がキャラごと(7章)になったのでその必要がない。**
        /// 捨てると、キャラメイクを出入りするたびに割り当てが消えてしまう。
        /// </summary>
        internal void ResetAll()
        {
            foreach (SlotFollower f in _followers.Values) f.Dispose();
            _followers.Clear();
            _cha = null;
            _data = null;
        }

        private void Warn(string msg)
        {
            if (_warnGate.Pass(msg)) BbLog.Warn(msg);
        }
    }
}
