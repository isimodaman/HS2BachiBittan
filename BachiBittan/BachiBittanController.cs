using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AIChara;
using KKAPI;
using KKAPI.Chara;
using UnityEngine;
using static HS2_BachiBittan.Localize;

namespace HS2_BachiBittan
{
    /// <summary>
    /// 割り当ての持ち主(仕様書 7章)。**キャラ1人につき1つ**付く。
    ///
    /// **保存先はキャラそのもの(`ChaFile`)。** `SetExtendedData` が書く `ChaFileControl` は
    /// `ChaControl.chaFile` ―― **カードに書き出される正本そのもの**なので、確実に残る。
    /// 枠ごと(`SetAccessoryExtData`)に書いていた v0.8.0.0 では、書き先の `nowCoordinate` が
    /// カードに出る `chaFile.coordinate` と別インスタンスで、**キャラ保存では同期されず**、
    /// 面がカードに残らなかった(経緯は <see cref="ExtData"/>)。
    ///
    /// **この辞書が正本。** 読むのはキャラが読み込まれたときだけ、書くのは保存のときだけ。
    /// 枠ごとだった頃は「枠が正本・辞書は控え」だったが、キャラ単位では横から書き換わる口が
    /// 無いので、持ち方が逆になった。
    ///
    /// **だから保存せずにキャラメイクを出ると割り当ては消える**(バニラの他の項目と同じ)。
    /// </summary>
    internal class BachiBittanController : CharaCustomFunctionController
    {
        /// <summary>
        /// 保存した書式の版数。列を増やすときに上げる。
        /// **2 = 面に「上」の2列が付いた**(v0.11.0.0。<see cref="FaceRecord.Up"/>)。
        /// </summary>
        private const int DataVersion = 2;

        // 枠 × 状態ごとに1項目。キーは接頭辞＋枠番号。
        //   "d3" = 枠4の着衣用の面 / "h3" = 同じ枠の半脱用の面
        //   "pd3" / "ph3" = その面からの相対座標(5.3)。**初期値のときは書かない**
        // 座標を面の列に足さず別の項目にしたのは、面の書式を変えずに済むから
        private const string KeyDressed = "d";
        private const string KeyHalfOff = "h";
        private const string KeyOffset  = "p";

        /// <summary>
        /// 対象にする枠の数。**21枠以降(MoreAccessories)は対象外**(2026-12-27 の判断)。
        /// `objAccessory` / `trfAcsMove` / `accessory.parts` はどれも20個で固定(`ChaInfo.cs:524`)
        /// なので、その先の枠は面を記録できても追従できない。
        /// </summary>
        internal const int MaxSlots = 20;

        /// <summary>枠番号 → [着衣用, 半脱用]。**これが正本。**</summary>
        private readonly Dictionary<int, FaceRecord[]> _records = new Dictionary<int, FaceRecord[]>();

        /// <summary>枠番号 → [着衣用, 半脱用] の相対座標(5.3)。無ければ 0。**これも正本。**</summary>
        private readonly Dictionary<int, SlotOffset[]> _offsets = new Dictionary<int, SlotOffset[]>();

        /// <summary>
        /// 知らない(新しい)版で書かれたデータを読み飛ばした。**この間は保存でも触らない** ――
        /// キャラ単位では保存のたびに項目を丸ごと書き換えるので、黙って上書きすると
        /// 新しい版のデータを壊す。読めないまま残して、新しい版で開き直せば生き返るようにする。
        /// </summary>
        private bool _foreignVersion;

        // ------------------------------------------------------------------
        // KKAPI から呼ばれるもの
        // ------------------------------------------------------------------

        /// <summary>
        /// **ここで書く。** カード・シーンを問わず、あらゆる保存の直前に飛ぶ(API の説明)。
        /// </summary>
        protected override void OnCardBeingSaved(GameMode currentGameMode)
        {
            SaveAll();
        }

        protected override void OnReload(GameMode currentGameMode, bool maintainState)
        {
            // **maintainState のときは読み直さない**(API の指示)。いま持っているものを使う
            if (maintainState) return;
            LoadAll("キャラの読み込み");
        }

        // **コーデの読み込みでは読み直さない。** 割り当てはキャラに属するのでコーデには入っておらず、
        // ここで読み直すと「カードを読み込んだ時点」まで巻き戻る(`GetExtendedData()` が
        // `MakerAPI.LastLoadedChaFile` を見るため)。コーデを読むとアクセ枠の中身は入れ替わるので、
        // 枠と割り当ての食い違いは残る ―― コーデカードへの保存は後の段で詰める。

        // ------------------------------------------------------------------
        // カードとの読み書き
        // ------------------------------------------------------------------

        /// <summary>
        /// カードから全枠ぶんを読み直す。**契機でだけ呼ぶ**(毎フレーム呼ばない)。
        /// </summary>
        internal void LoadAll(string why)
        {
            _records.Clear();
            _offsets.Clear();
            _foreignVersion = false;

            if (!ExtData.Available) return;

            int version;
            Dictionary<string, object> data = ExtData.Read(this, out version);
            if (data == null) return;

            // 知らない版で書かれたものは読まない。**読めないだけで消しはしない**
            if (version > DataVersion)
            {
                _foreignVersion = true;
                Warn(LC("このカードの設定は、新しい版の BachiBittan で保存されている。"
                        + "この版では読まず、壊さないように上書きもしない"));
                return;
            }

            foreach (KeyValuePair<string, object> kv in data)
            {
                int slot;
                WearState state;
                bool isOffset;
                if (!ParseKey(kv.Key, out slot, out state, out isOffset)) continue;

                if (slot >= MaxSlots)
                {
                    // 前の版で記録できてしまった枠。追従できないので持ち込まない
                    Info("枠" + SlotLabel(slot) + " は対象外(21枠以降)なので読み飛ばした。次に保存すると消える");
                    continue;
                }

                if (isOffset)
                {
                    SlotOffset ofs;
                    if (SlotOffset.TryDecode(kv.Value as string, out ofs)) PutOffset(slot, state, ofs);
                    else Warn(string.Format(LC("枠 {0}({1})の座標が読めない。初期値として扱う"),
                                            SlotLabel(slot), LC(Proto1Follower.StateName(state))));
                    continue;
                }

                FaceRecord rec = FaceRecord.Decode(kv.Value as string);
                if (rec == null) continue;

                FaceRecord[] pair;
                if (!_records.TryGetValue(slot, out pair))
                {
                    pair = new FaceRecord[2];
                    _records[slot] = pair;
                }
                pair[(int)state] = rec;
            }

            int count = StoredSlots().Count;
            if (count > 0 && BbLog.Detail)
                Info(string.Format("カードから {0}枠ぶんを読んだ({1}) ―― {2}", count, why, Describe()));
        }

        /// <summary>
        /// 辞書をまるごとカードへ書く。**保存の直前にだけ呼ぶ。**
        /// 記録が1つも無ければ項目ごと消す ―― 消したつもりの割り当てが残らないように。
        /// </summary>
        private void SaveAll()
        {
            if (!ExtData.Available) return;

            if (_foreignVersion)
            {
                // 読めなかったものを握りつぶさない。**触らずに残す**
                Warn(LC("このカードには新しい版の設定が入っているので、BachiBittan の設定は保存しなかった"));
                return;
            }

            Dictionary<string, object> data = new Dictionary<string, object>();

            List<int> slots = StoredSlots();
            foreach (int slot in slots)
            {
                PutState(data, slot, WearState.Dressed, KeyDressed);
                PutState(data, slot, WearState.HalfOff, KeyHalfOff);
            }

            // **0件なら null。** `SetExtendedData(null)` でこちらの項目が消える
            if (!ExtData.Write(this, DataVersion, data.Count > 0 ? data : null)) return;

            if (BbLog.Detail) Info(data.Count > 0
                ? string.Format("カードへ {0}枠ぶんを書いた ―― {1}", slots.Count, Describe())
                : "カードから割り当てを消した(割り当て無し)");
        }

        /// <summary>
        /// 1枠 × 1状態ぶんの面と座標を、書き出す辞書へ入れる。
        ///
        /// **面の無い座標も書く** ―― コピーで受け取って、面が決まるのを待っているもの(3.4)。
        /// 面が在るのに書けない(<see cref="WarnIfUnencodable"/>)ときは、座標だけ残しても
        /// 意味が無いので両方書かない。
        /// </summary>
        private void PutState(Dictionary<string, object> data, int slot, WearState state, string prefix)
        {
            FaceRecord rec = Get(slot, state);
            if (rec != null)
            {
                string face = rec.Encode();
                if (face == null) return;
                data[Key(prefix, slot)] = face;
            }

            SlotOffset ofs = GetOffset(slot, state);
            if (!ofs.IsDefault) data[Key(KeyOffset + prefix, slot)] = ofs.Encode();
        }

        /// <summary>面か座標のどちらかを持つ枠。初期値の座標だけなら、持っていないのと同じ。</summary>
        private List<int> StoredSlots()
        {
            List<int> slots = new List<int>(_records.Keys);
            foreach (KeyValuePair<int, SlotOffset[]> kv in _offsets)
            {
                if (_records.ContainsKey(kv.Key)) continue;
                if (!kv.Value[0].IsDefault || !kv.Value[1].IsDefault) slots.Add(kv.Key);
            }
            return slots;
        }

        /// <summary>
        /// ログ用の並び。**座標の値まで出す** ―― 「保存した値と読んだ値が同じか」は、
        /// 書いたときと読んだときの2行を見比べるのがいちばん早い。
        /// </summary>
        private string Describe()
        {
            StringBuilder sb = new StringBuilder();
            foreach (int slot in StoredSlots())
            {
                if (sb.Length > 0) sb.Append(" / ");
                sb.Append(SlotLabel(slot)).Append(':');
                DescribeState(sb, slot, WearState.Dressed, "着衣");
                DescribeState(sb, slot, WearState.HalfOff, "半脱");
            }
            return sb.ToString();
        }

        private void DescribeState(StringBuilder sb, int slot, WearState state, string name)
        {
            SlotOffset ofs = GetOffset(slot, state);
            bool hasFace = Get(slot, state) != null;
            if (!hasFace && ofs.IsDefault) return;
            sb.Append(name);
            if (!hasFace) sb.Append("(面は未設定)");
            if (!ofs.IsDefault) sb.Append('[').Append(ofs).Append(']');
        }

        private static string Key(string prefix, int slot)
        {
            return prefix + slot.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// キーを枠番号と状態へ戻す。<paramref name="isOffset"/> なら座標の項目。
        /// 知らない形なら false(他の版の項目かもしれない)。
        /// </summary>
        private static bool ParseKey(string key, out int slot, out WearState state, out bool isOffset)
        {
            slot = -1;
            state = WearState.Dressed;
            isOffset = false;
            if (string.IsNullOrEmpty(key)) return false;

            isOffset = key.StartsWith(KeyOffset, StringComparison.Ordinal);
            string rest = isOffset ? key.Substring(KeyOffset.Length) : key;

            if (rest.StartsWith(KeyDressed, StringComparison.Ordinal)) state = WearState.Dressed;
            else if (rest.StartsWith(KeyHalfOff, StringComparison.Ordinal)) state = WearState.HalfOff;
            else return false;

            // **桁は不変文化で読む。** 書くときも同じ(環境によって数字の形が変わらないように)
            return int.TryParse(rest.Substring(1), NumberStyles.None,
                                CultureInfo.InvariantCulture, out slot) && slot >= 0;
        }

        /// <summary>
        /// 書き出せなかった記録を言う。**メッシュ名に区切り(タブ・改行)が混じると
        /// 読み戻せない**ので保存しない ―― 黙って壊すより、言って捨てる。
        /// </summary>
        private void WarnIfUnencodable(int slot, WearState state, FaceRecord rec)
        {
            if (rec == null || rec.Encode() != null) return;
            Warn(string.Format(LC("枠 {0}({1})の面はカードに保存できない(メッシュの名前に使えない文字がある)。"
                                  + "ゲームを終えるまでは追従する"),
                               SlotLabel(slot), LC(Proto1Follower.StateName(state))));
        }

        // ------------------------------------------------------------------
        // 外から触る口
        // ------------------------------------------------------------------

        internal FaceRecord Get(int slot, WearState state)
        {
            FaceRecord[] pair;
            if (!_records.TryGetValue(slot, out pair)) return null;
            FaceRecord r = pair[(int)state];
            return (r == null || r.IsEmpty) ? null : r;
        }

        internal void Set(int slot, WearState state, FaceRecord rec)
        {
            FaceRecord[] pair;
            if (!_records.TryGetValue(slot, out pair))
            {
                pair = new FaceRecord[2];
                _records[slot] = pair;
            }
            pair[(int)state] = rec;
            WarnIfUnencodable(slot, state, rec);
        }

        /// <summary>そのスロットの割り当てを全部捨てる(3.1 の「解除」)。</summary>
        internal void Clear(int slot)
        {
            _records.Remove(slot);
            _offsets.Remove(slot);
        }

        /// <summary>面からの相対座標(5.3)。決めていなければ初期値(位置0・回転0・等倍)。</summary>
        internal SlotOffset GetOffset(int slot, WearState state)
        {
            SlotOffset[] pair;
            return _offsets.TryGetValue(slot, out pair) ? pair[(int)state] : default(SlotOffset);
        }

        /// <summary>
        /// 相対座標を決める。**面の無い状態には持たせない** ―― 何からの相対かが無い
        /// (例外はコピーで受け取った座標だけ。<see cref="CopyOffsets"/>)。
        /// **面を選び直しても座標は残る**(5.1 の表)。捨てるのは「解除」のときだけ。
        /// </summary>
        internal void SetOffset(int slot, WearState state, SlotOffset ofs)
        {
            if (Get(slot, state) == null) return;
            PutOffset(slot, state, ofs.Normalized());
        }

        /// <summary>
        /// バニラの「スロットのコピー」に合わせて、**座標だけ**をコピー先へ写す(3.4)。
        ///
        /// **コピー元には一切触らない。コピー先の面にも触らない** ―― 面が在ればそのまま使い、
        /// 無ければ座標だけを控える。控えた座標は、面が決まった時点でひとりでに効く
        /// (面を決めても座標は消えない。5.1)。
        ///
        /// コピー元が持っていない状態は飛ばす。渡すものが無いのに、コピー先の値を消さない。
        /// </summary>
        /// <returns>写した中身(ログ用)。写すものが無ければ null。</returns>
        internal string CopyOffsets(int src, int dst, bool mirror)
        {
            if (src == dst || src < 0 || dst < 0 || src >= MaxSlots || dst >= MaxSlots) return null;

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 2; i++)
            {
                WearState state = (WearState)i;
                SlotOffset ofs = GetOffset(src, state);
                if (Get(src, state) == null && ofs.IsDefault) continue;

                if (mirror) ofs = ofs.Mirrored();
                PutOffset(dst, state, ofs);

                if (sb.Length > 0) sb.Append(" / ");
                sb.Append(Proto1Follower.StateName(state)).Append(' ').Append(ofs)
                  .Append(Get(dst, state) != null ? " → 今ある面に効く" : " → 面が決まるまで控えておく");
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }

        private void PutOffset(int slot, WearState state, SlotOffset ofs)
        {
            SlotOffset[] pair;
            if (!_offsets.TryGetValue(slot, out pair))
            {
                pair = new SlotOffset[2];
                _offsets[slot] = pair;
            }
            pair[(int)state] = ofs;
        }

        internal bool Has(int slot)
        {
            return Get(slot, WearState.Dressed) != null || Get(slot, WearState.HalfOff) != null;
        }

        internal IEnumerable<int> Slots { get { return _records.Keys; } }

        /// <summary>割り当てがカードに残るか(パネルの表示用)。</summary>
        internal static bool Saveable { get { return ExtData.Available; } }

        // ------------------------------------------------------------------
        // 引き方
        // ------------------------------------------------------------------

        /// <summary>
        /// そのキャラの持ち主を引く。**無ければ null**(キャラがまだ出来ていない、
        /// あるいは登録に失敗した)。**毎フレーム呼ばないこと** ―― `GetComponent` が要る。
        /// </summary>
        internal static BachiBittanController For(ChaControl cha)
        {
            return cha == null ? null : cha.GetComponent<BachiBittanController>();
        }

        private static string SlotLabel(int slot)
        {
            return (slot + 1).ToString("00");
        }

        private static void Info(string msg)
        {
            BbLog.Info(msg);
        }

        private static void Warn(string msg)
        {
            BbLog.Warn(msg);
        }
    }
}
