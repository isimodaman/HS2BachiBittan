using System;
using System.Globalization;
using System.Text;
using AIChara;
using KKAPI.Maker;
using UnityEngine;
using static HS2_BachiBittan.Localize;

namespace HS2_BachiBittan
{
    /// <summary>
    /// **アクセ枠1つぶんの追従。** 設定のある枠はそれぞれこれを1つ持ち、同時に動く ――
    /// 左右セットのアクセや、いくつもの飾りを付ける使い方が本来の姿なので、
    /// 追従できるのが1枠だけでは意味を成さない。
    ///
    /// 追従の計算(13.3):
    ///   SkinnedMeshRenderer なら線形ブレンドスキニング。頂点ごとに最大4本の boneWeights について
    ///   bones[i].localToWorldMatrix * bindposes[i] * 元位置 を重みで混ぜる。
    ///   **体型値もABMXもPush-Upも揺れも、全部 bones[i] の行列に入っている**ので、これだけで足りる(13.2)。
    ///   MeshRenderer(剛体パーツ)なら transform.localToWorldMatrix * 元位置 だけ(V21)。
    ///   ブレンドシェイプを持つメッシュは足し込まない(警告だけ出す)。
    ///
    /// **置き場所は3頂点と「面の上」の記録だけで決まる**(5.2 / v0.11.0.0)。追従中のアクセは
    /// 骨の下から専用の土台(<see cref="_stand"/>)へ移すので、元の親の骨もキャラの姿勢も混ざらない。
    ///
    /// **これは MonoBehaviour ではない。** いつ動かすか(描画の直前)は <see cref="Proto1Follower"/> が決める。
    /// </summary>
    internal class SlotFollower
    {
        /// <summary>対象を見失ったときに探し直す間隔(秒)。毎フレーム探すと重い。</summary>
        private const float ResolveInterval = 1.0f;

        /// <summary>
        /// 形の計測(<see cref="LogShape"/>)の間隔。「ログの間隔」の何倍か。
        /// **全枠ぶん出す**ので、選択中の枠だけの毎秒ログより間を空ける。
        /// </summary>
        private const float ShapeLogEvery = 5.0f;

        private readonly int _slot;

        /// <summary>
        /// メッシュ1つぶんの、頂点を評価するのに要るもの(13.3 のとおり割り当て時に一度だけ読む)。
        /// **3点が同じメッシュを指すときは、1つの器を3点で共有する** ―― 読み直しも焼き直しもしない。
        /// </summary>
        private class MeshSource
        {
            internal Renderer Rend;
            internal SkinnedMeshRenderer Smr;      // 剛体パーツ(V21)なら null
            internal Vector3[] BaseVerts;
            internal BoneWeight[] Weights;
            internal Matrix4x4[] Bindposes;
            internal Transform[] Bones;
            internal Mesh BakeMesh;                // 突き合わせ用。選択枠のときだけ作る

            internal bool Visible
            {
                get { return Rend != null && Rend.enabled && Rend.gameObject.activeInHierarchy; }
            }

            internal void DropBake()
            {
                if (BakeMesh == null) return;
                UnityEngine.Object.Destroy(BakeMesh);
                BakeMesh = null;
            }
        }

        private ChaControl _cha;

        /// <summary>割り当ての持ち主。**取りまとめから毎フレーム渡される**(7章)。</summary>
        private BachiBittanController _data;

        /// <summary>3点ぶんの読み取り元。**同じメッシュを指す点は同じ器を共有する**。</summary>
        private readonly MeshSource[] _src = new MeshSource[3];
        private readonly int[] _vi = new int[3];

        /// <summary>いま使っている記録。**「面の上」が決まっていなければ、ここへ書き込む**(5.2)。</summary>
        private FaceRecord _rec;

        private bool _ready;
        private bool _selected;             // アクセ画面で選ばれている枠か。重い診断をこの枠だけに絞る
        private float _nextResolve;
        private float _nextLog;
        private float _nextShapeLog;
        private readonly WarnGate _warnGate = new WarnGate();

        // 記録はあるのに、指す面がキャラに無い(服や髪を替えた・MODの形が変わった)。4.2
        private bool _surfaceMissing;
        private GameObject _missingAcc;     // そのとき枠に在ったアクセ。作り直されたら、すぐ見直す
        private string _why;                // 見つからなかった理由(警告用)

        // 掴んでいるアクセと、掴む前の位置・向きの控え。
        // **やめるときは必ず戻す。** 戻さないと、掴むのをやめたアクセが置き去りになる(実機で踏んだ)。
        private GameObject _followed;
        private Transform _savedParent;
        private Vector3 _savedLocalPos;
        private Quaternion _savedLocalRot;
        private Vector3 _savedLocalScl;

        /// <summary>
        /// 追従中のアクセを載せる土台(5.4)。**面の位置と向きだけを持ち、倍率は持たない。**
        ///
        /// 骨の子のまま位置と向きを上書きしても、骨の倍率は掛かり続ける。胸まわりは
        /// 縦横奥行きで倍率が違うので(実測 1.66 / 1.67 / 2.68)、体位で骨の向きが変わるたびに
        /// **大きさと歪み方が変わっていた**(2026-12-27)。断つには骨の下から出すしかない。
        ///
        /// 掴むときに作り、放すときに捨てる。
        /// </summary>
        private Transform _stand;

        private Quaternion _faceRot = Quaternion.identity;
        private WearState _usingState;      // いま使っている記録(4.1 で選ぶ)
        private string _loggedKey;          // 同じ解決を毎秒ログに出さないための控え(3点ぶんの顔つき)
        private WearState _loggedState;

        // 4.1 の表示判定。描画部品を止めているアクセと、止める前の状態の控え。
        // **掴んでいるアクセ(_followed)とは別に持つ** ―― 面が無いときは、放したうえで隠す
        private GameObject _hiddenAcc;
        private Renderer[] _accRends;
        private bool[] _accRendWasEnabled;

        // バニラの調整が乗る N_move。**追従中は BB の座標(5.3)をここへ書き続ける**(ApplyOffset)
        private Transform _move;
        private ChaControl _moveOwner;      // 戻すときに要る。_cha は先に差し替わりうるので別に持つ

        // BakeMesh との突き合わせ。**選択中の枠だけ**で回す(毎フレーム焼くので重い)
        private float _diffMax;
        private double _diffSum;
        private int _diffCount;

        internal SlotFollower(int slot)
        {
            _slot = slot;
        }

        internal int Slot { get { return _slot; } }

        /// <summary>
        /// 1フレームぶん。<paramref name="selected"/> はアクセ画面で選ばれている枠かどうかで、
        /// **重い突き合わせと毎秒ログをこの枠だけに絞る**ために使う。
        /// </summary>
        internal void Tick(ChaControl cha, BachiBittanController data, bool selected)
        {
            _cha = cha;
            _data = data;
            _selected = selected;

            // **服や髪が作り直されたら、待たずに掴み直す。** 前の部品はもう消えているので、
            // 触ると例外になる ―― バニラのコピーの直後に1フレームだけ出ていた(v0.10.2.0)。
            // **記録が差し替わったときも同じ。** カードを読み直すと記録は別の実体になるので、
            // 前のものを握ったままだと、決めた「面の上」が捨てたほうの記録に入ってしまう
            if (_ready && (SourceGone || !ReferenceEquals(_data.Get(_slot, _usingState), _rec)))
            {
                _ready = false;
                _nextResolve = 0f;
            }

            // **面が無くて隠している間に、アクセが作り直されたら待たない。** 新しいほうは
            // 描画部品を止めていないので、待つとその間だけバニラの位置に見えてしまう
            if (_surfaceMissing && !ReferenceEquals(GetAccessory(), _missingAcc)) _nextResolve = 0f;

            // **非表示は失敗ではない**(4.1 で扱う状態になった)ので、やり直しの合図にしない。
            // 以前はここで毎秒解決し直し、名前で同じ非表示の部品を拾い直していた
            if (!_ready || _cha == null)
            {
                if (Time.unscaledTime < _nextResolve) return;
                if (!ResolveNow()) return;
            }

            // **布が隠れたら、別の状態の記録へ移れるか見る**(4.1)。
            // 着衣⇄半脱の切り替えはいつでも起きるので、解決し直さないと
            // 隠れた布を掴んだままになる。毎フレームではなく間引いて見る
            if (_ready && !ClothVisible && Time.unscaledTime >= _nextResolve)
            {
                if (!ResolveNow()) return;
            }

            Vector3 p0 = EvalVertex(0);
            Vector3 p1 = EvalVertex(1);
            Vector3 p2 = EvalVertex(2);

            // 面の軸(5.2)。正面=面の外向き、上=記録してある向き
            Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
            if (n.sqrMagnitude < 1e-12f) { Warn(LC("3頂点が一直線に潰れていて、面の向きが決まらない")); return; }
            n.Normalize();
            if (BachiBittanPlugin.FlipNormal.Value) n = -n;

            Vector3 v;
            if (!FaceUp(p0, p1, p2, n, out v)) return;

            GameObject acc = GetAccessory();
            if (acc == null) { Release(); _ready = false; return; }
            Follow(acc);   // 掴む対象が変わったら、前のものを元の位置へ戻してから乗り換える

            Vector3 centroid = (p0 + p1 + p2) / 3f;
            _faceRot = Quaternion.LookRotation(n, v);
            _stand.SetPositionAndRotation(centroid, _faceRot);
            ApplyOffset(acc);

            // 4.1 の表示判定。**基準面の布が描かれていないなら、アクセも描かない**
            // **跨いでいるときは1枚でも隠れたら隠す**(ClothVisible) ―― 面として成り立たないので
            if (BachiBittanPlugin.UseVisibilityGate.Value && !ClothVisible)
                HideAccessory(acc, "基準面が非表示");
            else
                ShowAccessory();

            if (selected && BbLog.Detail && BachiBittanPlugin.CompareWithBakeMesh.Value)
                CompareWithBake(p0, p1, p2);
            else if (!selected)
                DropBakes();   // 枠を切り替えたら焼いたメッシュは要らない

            if (selected) LogTick(centroid, n);
            LogShape(acc, p0, p1, p2, centroid, n, v);
        }

        /// <summary>
        /// 面の「上」を、いまのワールドの向きで返す(5.2)。
        ///
        /// **まだ決まっていなければ、ここで一度だけ決めて記録へ書く。** ピッカーではなく追従側で
        /// 決めるのは、3点を同じフレームで読めるから ―― 3点指定は1点ずつクリックするので、
        /// クリックした時点の座標を集めると、待機モーションのぶんだけ三角形が崩れる。
        ///
        /// **決めるのはキャラメイクの中だけ。** 立ち姿が前提なので、H の体位で決めて
        /// カードに残すと、そのずれが焼き付いてしまう。
        ///
        /// **キャラメイクの外で未記録なら、面には付けない**(v0.11.3.0)。以前はキャラの体の向きで
        /// 代用していたが、それは「3頂点と記録だけで決める」の外側の要素で、体位でねじれる元になる。
        /// 半端に付けるより、バニラの位置に置いてログで知らせる。
        /// </summary>
        private bool FaceUp(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 n, out Vector3 v)
        {
            v = Vector3.zero;
            Vector2 mix = _rec.Up;
            if (!_rec.HasUp)
            {
                if (!MakerAPI.InsideMaker)
                {
                    Warn(string.Format(LC("面の「上」が記録されていない({0})。面には付けず、バニラの位置に置く。"
                                          + "キャラメイクで開いて保存し直すこと"),
                                       LC(Proto1Follower.StateName(_usingState))));
                    Release();
                    return false;
                }

                Vector3 up = _cha.transform.up;
                if (Mathf.Abs(Vector3.Dot(up, n)) > 0.99f) up = _cha.transform.forward;   // 肩の上など
                if (!FaceRecord.TrySolveUp(p0, p1, p2, up, out mix))
                {
                    Warn(LC("面の「上」が決められない。面を選び直すこと"));
                    return false;
                }

                if (MakerAPI.InsideAndLoaded)
                {
                    _rec.Up = mix;
                    Info(string.Format("面の「上」を決めた[{0}]: 辺の混ぜ方({1:F3},{2:F3}) → 向き{3}。保存すればカードに残る",
                                       Proto1Follower.StateName(_usingState), mix.x, mix.y,
                                       Vec(FaceRecord.UpOn(mix, p0, p1, p2))));
                }
            }

            v = FaceRecord.UpOn(mix, p0, p1, p2);
            return v != Vector3.zero;
        }

        /// <summary>頂点の読み取り元が消えたか(服・髪・頭の作り直しや着せ替え)。</summary>
        private bool SourceGone
        {
            get
            {
                for (int k = 0; k < 3; k++) if (_src[k] == null || _src[k].Rend == null) return true;
                return false;
            }
        }

        /// <summary>次のフレームで解決し直す。**掴んでいるアクセは放さない**ので、見た目は飛ばない。</summary>
        internal void Invalidate()
        {
            _ready = false;
            _warnGate.Reset();
            _nextResolve = 0f;
        }

        // ------------------------------------------------------------------
        // 追従の計算
        // ------------------------------------------------------------------

        /// <summary>3点のうち k 番目(0〜2)の、いまのワールド座標。</summary>
        private Vector3 EvalVertex(int k)
        {
            return EvalVertexOf(_src[k], _vi[k]);
        }

        /// <summary>そのメッシュの頂点 vi の、いまのワールド座標を返す。</summary>
        private static Vector3 EvalVertexOf(MeshSource s, int vi)
        {
            Vector3 p = s.BaseVerts[vi];

            // 剛体パーツ(V21)。スキニングが無いので、そのまま行列を掛ける
            if (s.Smr == null || s.Weights == null || s.Weights.Length <= vi || s.Bones == null)
                return s.Rend.transform.localToWorldMatrix.MultiplyPoint3x4(p);

            BoneWeight bw = s.Weights[vi];
            float total = 0f;
            Vector3 acc = Vector3.zero;
            acc += Blend(s, bw.boneIndex0, bw.weight0, p, ref total);
            acc += Blend(s, bw.boneIndex1, bw.weight1, p, ref total);
            acc += Blend(s, bw.boneIndex2, bw.weight2, p, ref total);
            acc += Blend(s, bw.boneIndex3, bw.weight3, p, ref total);

            if (total <= 1e-6f)   // ウェイトの無い頂点
                return s.Rend.transform.localToWorldMatrix.MultiplyPoint3x4(p);

            return acc / total;   // 合計が 1 でない個体があるので正規化しておく
        }

        private static Vector3 Blend(MeshSource s, int idx, float wgt, Vector3 p, ref float total)
        {
            if (wgt <= 0f || idx < 0 || idx >= s.Bones.Length || idx >= s.Bindposes.Length) return Vector3.zero;
            Transform b = s.Bones[idx];
            if (b == null) return Vector3.zero;
            total += wgt;
            return (b.localToWorldMatrix * s.Bindposes[idx]).MultiplyPoint3x4(p) * wgt;
        }

        /// <summary>
        /// 同じ3頂点を BakeMesh からも取り、自前計算との差を貯める。
        /// BakeMesh の結果はレンダラのローカル空間。拡大率がどう入るかは V20。
        /// vertices は毎フレーム配列を確保するので、突き合わせている間だけの手段。
        /// </summary>
        private void CompareWithBake(Vector3 p0, Vector3 p1, Vector3 p2)
        {
            // **同じメッシュを指す点はまとめて焼く。** 跨いでいても、焼くのはメッシュの数だけ
            for (int k = 0; k < 3; k++)
            {
                MeshSource s = _src[k];
                if (s == null || s.Smr == null) continue;

                bool already = false;
                for (int j = 0; j < k; j++) if (ReferenceEquals(_src[j], s)) { already = true; break; }
                if (already) continue;

                if (s.BakeMesh == null) s.BakeMesh = new Mesh { name = "BBT_Bake_" + _slot + "_" + k };
                s.Smr.BakeMesh(s.BakeMesh);
            }

            CompareOne(0, p0);
            CompareOne(1, p1);
            CompareOne(2, p2);
        }

        private void CompareOne(int k, Vector3 mine)
        {
            MeshSource s = _src[k];
            if (s == null || s.Smr == null || s.BakeMesh == null) return;

            Vector3[] bv = s.BakeMesh.vertices;
            if (bv == null || bv.Length <= _vi[k]) return;

            Accumulate(mine, s.Smr.transform.localToWorldMatrix.MultiplyPoint3x4(bv[_vi[k]]));
        }

        /// <summary>焼いたメッシュを捨てる。器を共有していても二重には消さない(DropBake が見る)。</summary>
        private void DropBakes()
        {
            for (int k = 0; k < 3; k++) if (_src[k] != null) _src[k].DropBake();
        }

        private void Accumulate(Vector3 mine, Vector3 baked)
        {
            float mm = (mine - baked).magnitude * 1000f;   // 1ユニット = 1m 前提
            if (mm > _diffMax) _diffMax = mm;
            _diffSum += mm;
            _diffCount++;
        }

        // ------------------------------------------------------------------
        // 対象の解決
        // ------------------------------------------------------------------

        /// <summary>解決し直し、だめなら後始末までする。追従できるなら true。</summary>
        private bool ResolveNow()
        {
            _nextResolve = Time.unscaledTime + ResolveInterval;
            TryResolve();
            if (_ready) return true;

            if (_surfaceMissing) LoseSurface();
            else Release();
            return false;
        }

        /// <summary>
        /// **指定した面が無ければ、アクセは表示しない**(4.2)。記録には触らない ――
        /// 元の服や髪に戻せば、また見つかって表示に戻る。
        ///
        /// 掴んでいたら先に放し、バニラの位置へ戻したうえで隠す。隠さない設定
        /// (Config「面が非表示ならアクセも隠す」が切)のときに、中途半端な位置へ残さないため。
        /// **毎秒ここを通る**ので、二度目からは何も起きないようにしてある。
        /// </summary>
        private void LoseSurface()
        {
            _missingAcc = GetAccessory();
            LetGo();
            if (BachiBittanPlugin.UseVisibilityGate.Value) HideAccessory(_missingAcc, "基準面が無い");
            else ShowAccessory();
        }

        /// <summary>
        /// 対象を解決する。
        ///
        /// **どの記録を使うかは、着衣状態の数値ではなく「表示されている布」で決める**(仕様書 4.1)。
        /// 着衣用 → 半脱用 の順に見て、布が描かれている最初のものを採る。脱衣も半脱も喪失も、
        /// この一文の一例として同じ判定で落ちるので、状態の数値を部位ごとに解釈しないで済む。
        ///
        /// どちらも非表示のときは、**追えるほうを掴んだうえで表示判定に隠させる**。
        /// 記録には触らない(4.2)。どちらの面も見つからないときは <see cref="_surfaceMissing"/> を立てる。
        /// </summary>
        private void TryResolve()
        {
            bool missingBefore = _surfaceMissing;
            _ready = false;
            _surfaceMissing = false;
            _why = null;
            DropBakes();
            for (int k = 0; k < 3; k++) _src[k] = null;

            if (_cha == null) return;

            GameObject acc = GetAccessory();
            if (acc == null)
            {
                // アクセを外しただけのこともあるので、警告にはしない
                InfoOnce("アクセの枠が空");
                return;
            }

            if (_data == null || !_data.Has(_slot))
            {
                InfoOnce("基準面が未指定");   // 設定が消えた枠は、取りまとめが次に片付ける
                return;
            }

            if (Resolve(WearState.Dressed, true,  acc)) return;
            if (Resolve(WearState.HalfOff, true,  acc)) return;
            if (Resolve(WearState.Dressed, false, acc)) return;
            if (Resolve(WearState.HalfOff, false, acc)) return;

            // 服の作り直しやロードの途中は、面が在っても一瞬取れない。**続けて見つからないときだけ知らせる**(4.2)
            _surfaceMissing = true;
            if (missingBefore)
                Warn(string.Format(LC("基準面が見つからない。服や髪型を替えたなら、面を選び直すこと: {0}"), _why));
        }

        /// <summary>
        /// 面が見つからなかった理由を控える。**着衣用と半脱用をまとめて1行で書く** ――
        /// 別々に書くと、同じことを2行ずつ繰り返すことになる。
        /// </summary>
        private void Miss(WearState state, string why)
        {
            string line = LC(Proto1Follower.StateName(state)) + " = " + why;
            _why = _why == null ? line : _why + " / " + line;
        }

        /// <summary>
        /// 記録1つを解決する。<paramref name="requireVisible"/> なら、布が描かれているものだけ採る。
        /// </summary>
        private bool Resolve(WearState state, bool requireVisible, GameObject acc)
        {
            FaceRecord rec = _data != null ? _data.Get(_slot, state) : null;
            if (rec == null) return false;

            // **3点ぶんを別々に解決する**(メッシュを跨いでよい。FacePoint の注記)。
            // **自分の持ち物(_src)は、3点すべて揃うまで書き換えない** ―― 途中で失敗したときに
            // 半分だけ新しい器が入っていると、次のフレームが混ざった状態で動いてしまう
            MeshSource[] src = new MeshSource[3];
            for (int k = 0; k < 3; k++)
            {
                FacePoint pt = rec.Points[k];

                // 同じメッシュを指す点は器を使い回す(読み直しも焼き直しもしない)
                bool shared = false;
                for (int j = 0; j < k; j++)
                {
                    if (!rec.Points[j].SameMesh(pt)) continue;
                    src[k] = src[j];
                    shared = true;
                    break;
                }
                if (shared) continue;

                // **対象の引き方は FacePicker と同じ FaceTarget を通す**(服・素体・頭部・髪)。
                // 片方だけ対象が増えると、選べるのに追従しない面ができる
                GameObject root = FaceTarget.Root(_cha, pt.Target, pt.Index);
                if (root == null)
                {
                    if (!requireVisible)
                        Miss(state, string.Format(LC("{0} が無い"), FaceTarget.DisplayName(pt.Target, pt.Index)));
                    return false;
                }

                if (BachiBittanPlugin.DumpRenderers.Value)
                {
                    DumpRenderers(root, pt.Target, pt.Index);
                    BachiBittanPlugin.DumpRenderers.Value = false;
                }

                // **名前で引くだけ。自動選択はしない。**
                // 「アクセに一番近い面」を探す手は使えない。アクセの原点は親骨の位置で、
                // 見た目のリボンの位置ではない(調整値は子の N_move に乗る)ので、
                // 関係の無い面を掴む元になる。面は FacePicker が決める(3.2)
                Renderer target = null;
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r.name != pt.RendererName) continue;
                    if (requireVisible && !(r.enabled && r.gameObject.activeInHierarchy)) continue;
                    target = r;
                    break;
                }
                if (target == null)
                {
                    if (!requireVisible)
                        Miss(state, string.Format(LC("{0} に「{1}」が無い"),
                            FaceTarget.DisplayName(pt.Target, pt.Index), pt.RendererName));
                    return false;
                }

                string why;
                src[k] = BuildSource(target, out why);
                if (src[k] == null)
                {
                    if (!requireVisible) Miss(state, why);
                    return false;
                }
            }

            // **服MODの更新で形が変わったことを見分ける**(4.2 D / 7章)。
            // **判定結果は記録に書き戻さない** ―― MODを戻せば復活させたいので、毎回見直す
            for (int k = 0; k < 3; k++)
            {
                FacePoint pt = rec.Points[k];
                int nv = src[k].BaseVerts.Length;

                if (pt.VertexCount > 0 && pt.VertexCount != nv)
                {
                    if (!requireVisible)
                        Miss(state, string.Format(LC("「{0}」の頂点数が違う(記録 {1} / いま {2})"),
                            pt.RendererName, pt.VertexCount, nv));
                    return false;
                }
                if (pt.Vertex >= nv)
                {
                    if (!requireVisible)
                        Miss(state, string.Format(LC("「{0}」に頂点 {1} が無い(全{2}頂点)"),
                            pt.RendererName, pt.Vertex, nv));
                    return false;
                }
            }

            DropBakes();   // 前の器で焼いたものは使えない
            for (int k = 0; k < 3; k++)
            {
                _src[k] = src[k];
                _vi[k] = rec.Points[k].Vertex;
            }
            _rec = rec;
            _usingState = state;
            _ready = true;
            _missingAcc = null;
            _warnGate.Reset();

            // 隠れている間は毎秒ここを通るので、**変わったときだけ**書く。
            // 記録の顔つきで見る ―― 跨いでいるとレンダラは3つあるので、1つでは足りない
            string key = rec.ToString();
            bool changed = _loggedKey != key || _loggedState != state;
            _loggedKey = key;
            _loggedState = state;
            if (!changed || !BbLog.Detail) return true;

            Info(string.Format(
                "対象を決めた[{0}]: {1}({2}) / 1点目は全{3}頂点 / アクセ「{4}」 / 面の上={5}",
                Proto1Follower.StateName(state), rec,
                _src[0].Smr != null ? "Skinned" : "剛体",
                _src[0].BaseVerts.Length, acc.name,
                rec.HasUp ? string.Format("記録済み({0:F3},{1:F3})", rec.Up.x, rec.Up.y) : "まだ無い"));

            for (int k = 0; k < 3; k++)
            {
                SkinnedMeshRenderer smr = _src[k].Smr;
                if (smr != null && smr.sharedMesh.blendShapeCount > 0)
                    Info(string.Format("{0}点目の {1} はブレンドシェイプを {2} 個持っている。"
                                       + "足し込まないので、ずれたらこれを疑う(13.3)",
                                       k + 1, smr.name, smr.sharedMesh.blendShapeCount));
            }

            LogWhere();
            // **全頂点を舐めるので選択中の枠だけ。** 20枠ぶん回すと数万頂点になる
            if (_selected) LogSpaceCheck(acc);
            return true;
        }

        /// <summary>
        /// そのメッシュの、頂点の計算に要るものを読む(13.3)。読み取り禁止メッシュ(V2)と
        /// メッシュ無しはここで弾く。読めなければ null で、<paramref name="why"/> に理由が入る。
        /// </summary>
        private static MeshSource BuildSource(Renderer r, out string why)
        {
            why = null;
            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            Mesh mesh = null;
            if (smr != null)
            {
                mesh = smr.sharedMesh;
            }
            else
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf != null) mesh = mf.sharedMesh;
            }
            if (mesh == null) { why = string.Format(LC("「{0}」にメッシュが無い"), r.name); return null; }

            // 読み取り禁止の服は V2。頂点が読めないので扱えない
            if (!mesh.isReadable) { why = string.Format(LC("「{0}」は読み取り禁止"), r.name); return null; }

            MeshSource s = new MeshSource
            {
                Rend = r,
                Smr = smr,
                BaseVerts = mesh.vertices,
            };
            if (smr != null)
            {
                s.Weights = mesh.boneWeights;
                s.Bindposes = mesh.bindposes;
                s.Bones = smr.bones;
            }

            return s;
        }

        // ------------------------------------------------------------------
        // アクセの掴み替えと復帰
        // ------------------------------------------------------------------

        /// <summary>掴む対象を切り替え、土台に載せる。前のものは元の親の、元の位置へ戻す。</summary>
        private void Follow(GameObject acc)
        {
            if (!ReferenceEquals(_followed, acc))
            {
                Release();
                Transform t = acc.transform;
                _followed = acc;
                _savedParent = t.parent;
                _savedLocalPos = t.localPosition;
                _savedLocalRot = t.localRotation;
                _savedLocalScl = t.localScale;
                TakeMove();
            }
            Mount();
        }

        /// <summary>
        /// アクセを土台(5.4)に載せる。**載っていれば何もしない** ―― ふだんは親を見比べるだけ。
        ///
        /// 載せたあとで親が変わっていたら、**バニラの調整画面で親を変えた**ということ
        /// (`ChaControl.ChangeAccessoryParent` が `SetParent` する)。戻す先をそちらへ改めて載せ直す。
        ///
        /// **土台は `BodyTop` の直下に置く。** ABMX が触る骨の外なので倍率を受けず、
        /// キャラの表示・非表示と破棄にはアクセごと付き合う。HS2API はアクセの持ち主を
        /// 親をたどって探すので、キャラの外へは出せない。
        /// </summary>
        private void Mount()
        {
            Transform t = _followed.transform;
            if (_stand == null)
            {
                _stand = new GameObject("BBT_Stand" + (_slot + 1).ToString("00")).transform;
                _stand.SetParent((_cha.objTop != null ? _cha.objTop : _cha.gameObject).transform, false);
            }
            else if (t.parent == _stand)
            {
                return;
            }
            else
            {
                _savedParent = t.parent;
                Info("バニラの親が「" + (_savedParent != null ? _savedParent.name : "無し")
                     + "」に変わった。放すときはそちらへ戻す");
            }

            t.SetParent(_stand, false);
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = _savedLocalScl;
        }

        /// <summary>
        /// バニラの調整が乗る `N_move` を押さえる。**調整値はアクセ本体ではなく、この子に乗る**
        /// (`CmpAccessory.cs:85` の `trfMove01`、書くのは `ChaControl.SetAccessoryPos` / `Rot` / `Scl`)。
        ///
        /// **2つ目の調整(`correctNo` = 1)は触らない** ―― 作り込んだアクセの見た目を
        /// 壊さないため(5.1 / V17)。バニラの調整画面がそのまま効く。
        /// </summary>
        private void TakeMove()
        {
            _move = null;
            _moveOwner = null;

            Transform[,] move = _cha != null ? _cha.trfAcsMove : null;
            if (move != null && _slot >= 0 && _slot < move.GetLength(0)) _move = move[_slot, 0];
            if (_move != null) _moveOwner = _cha;   // p_dummy などでは N_move が無い

            SlotOffset vanilla;
            bool hasVanilla = SlotOffset.TryFromVanilla(_cha, _slot, out vanilla);
            Info(string.Format("アクセを掴んだ[{0}]: BBの座標 {1} / バニラの調整 {2}(追従中は使わない){3}",
                               Proto1Follower.StateName(_usingState), CurrentOffset,
                               hasVanilla ? vanilla.ToString() : "無し",
                               _move == null ? " / N_move が無いので本体を動かす" : ""));
        }

        /// <summary>いま使っている状態の相対座標(5.3)。</summary>
        private SlotOffset CurrentOffset
        {
            get { return _data != null ? _data.GetOffset(_slot, _usingState) : default(SlotOffset); }
        }

        /// <summary>
        /// 相対座標を乗せる(5.3)。**本体は土台に載せたまま、子の `N_move` をずらす。**
        ///
        /// **毎フレーム書く。** v0.8.1.0 までは掴んだときに一度 0 にするだけだったので、
        /// そのあとバニラの調整を触るとゲームが `N_move` を書き直し、**編集中だけ効いて見えて、
        /// カードを読み直すと 0 に戻っていた**(2026-12-27)。書き続ければ、見えている位置は
        /// いつも BB の座標だけで決まる。
        ///
        /// 本体ではなく `N_move` へ書くのは、バニラの調整が同じ場所に乗っているから。
        /// 本体へ書くと、残っているバニラの調整と二重に掛かる。
        /// </summary>
        private void ApplyOffset(GameObject acc)
        {
            SlotOffset ofs = CurrentOffset;

            if (_move != null)
            {
                _move.localPosition = ofs.LocalPosition;
                _move.localRotation = ofs.LocalRotation;
                _move.localScale = ofs.Scl;
                return;
            }

            // N_move の無いアクセ。**本体で同じことをする**
            Transform t = acc.transform;
            t.localPosition = ofs.LocalPosition;
            t.localRotation = ofs.LocalRotation;
            t.localScale = Vector3.Scale(_savedLocalScl, ofs.Scl);
        }

        /// <summary>アクセをバニラの状態へ戻す。**位置だけでなく、隠していた描画部品も戻す。**</summary>
        internal void Release()
        {
            ShowAccessory();
            LetGo();

            // 追従を入れ直したときに待たせない(その間、隠すはずのアクセが見えてしまう)
            if (_surfaceMissing) _nextResolve = 0f;
            _surfaceMissing = false;
            _missingAcc = null;
        }

        /// <summary>
        /// 掴んでいたアクセを元の親の、元の位置・向きへ戻し、土台を捨てる。掴んでいなければ何もしない。
        ///
        /// **`N_move` はカードの値(`addMove`)から書き直す。** 掴んだ時点の控えへ戻すと、
        /// 追従中にバニラの調整を変えていた場合に古い値へ戻ってしまう。
        /// </summary>
        private void LetGo()
        {
            if (_move != null && _moveOwner != null && _moveOwner.nowCoordinate != null)
                _moveOwner.UpdateAccessoryMoveFromInfo(_slot);
            _move = null;
            _moveOwner = null;

            if (_followed != null)
            {
                PutBack(_followed.transform);
                Info("「" + _followed.name + "」を元の位置へ戻した");
            }
            _followed = null;
            _savedParent = null;

            if (_stand != null) UnityEngine.Object.Destroy(_stand.gameObject);
            _stand = null;
        }

        /// <summary>
        /// アクセを元の親へ戻す。
        ///
        /// - **土台に載っていないなら親には触らない。** ゲームが付け替えたか、捨てるために
        ///   外したところ(`ChaInfo.SafeDestroy`)で、どちらもゲームの置いた場所が正しい
        /// - **元の親の骨が消えていたら戻さない。** 土台と一緒に消える ―― 骨の下に居たままでも
        ///   同じように消えていた。戻すと親無しになり、画面に置き去りになる
        /// </summary>
        private void PutBack(Transform t)
        {
            bool parentDestroyed = _savedParent == null && !ReferenceEquals(_savedParent, null);
            if (_stand != null && t.parent == _stand && !parentDestroyed) t.SetParent(_savedParent, false);
            t.localPosition = _savedLocalPos;
            t.localRotation = _savedLocalRot;
            t.localScale = _savedLocalScl;
        }

        /// <summary>この枠を手放す。<see cref="Release"/> に加えて焼いたメッシュも捨てる。</summary>
        internal void Dispose()
        {
            Release();
            _ready = false;
            DropBakes();
            for (int k = 0; k < 3; k++) _src[k] = null;
            _rec = null;
            _loggedKey = null;
        }

        /// <summary>
        /// 4.1 の表示判定。**アクセ本体の `SetActive` は使わない** ―― ゲームが毎フレーム
        /// 表示状態を書き直すので、切っても点滅し続ける(13.2)。代わりに **描画部品の
        /// `Renderer.enabled` だけを落とす**。これが V6 の候補そのもの。
        ///
        /// **元の状態を控えてから落とす。** アクセには最初から無効な描画部品(αマスク用など)が
        /// 混ざっていて、一律に true で戻すと余計なものを表示させてしまう。
        ///
        /// 切り替わったときだけログに出す。**同じ行が延々と並ぶなら、ゲームに書き戻されている**
        /// ということで、V6 はこの手では決着しない。
        /// </summary>
        private void HideAccessory(GameObject acc, string why)
        {
            if (acc == null || ReferenceEquals(_hiddenAcc, acc)) return;
            ShowAccessory();   // 別のアクセを隠したままにしない

            _hiddenAcc = acc;
            _accRends = acc.GetComponentsInChildren<Renderer>(true);
            _accRendWasEnabled = new bool[_accRends.Length];
            int off = 0;
            for (int i = 0; i < _accRends.Length; i++)
            {
                if (_accRends[i] == null) continue;
                _accRendWasEnabled[i] = _accRends[i].enabled;
                if (_accRends[i].enabled) { _accRends[i].enabled = false; off++; }
            }
            Info(string.Format("{0}ので、アクセも非表示へ(4.1): 描画部品 {1}/{2} を止めた",
                               why, off, _accRends.Length));
        }

        /// <summary>隠していたアクセを、控えた状態へ戻す。**隠していなければ何もしない。**</summary>
        private void ShowAccessory()
        {
            if (ReferenceEquals(_hiddenAcc, null)) return;

            // 作り直しで消えた部品は飛ばす
            for (int i = 0; i < _accRends.Length; i++)
                if (_accRends[i] != null) _accRends[i].enabled = _accRendWasEnabled[i];

            _hiddenAcc = null;
            _accRends = null;
            _accRendWasEnabled = null;
            Info("アクセを表示へ戻した(4.1)");
        }

        private GameObject GetAccessory()
        {
            GameObject[] accs = _cha != null ? _cha.objAccessory : null;
            if (accs == null || _slot < 0 || _slot >= accs.Length) return null;
            return accs[_slot];
        }

        // ------------------------------------------------------------------
        // パネル・ピッカーへの口
        // ------------------------------------------------------------------

        /// <summary>いま追従できているか。</summary>
        internal bool Ready { get { return _ready; } }

        /// <summary>
        /// アクセを掴んでいるか。**座標を触れるかはこちらで見る** ―― `Ready` は解決し直すたびに
        /// 一度落ちるので、それで欄を無効にすると触っている途中でちらつく。
        /// </summary>
        internal bool Holding { get { return _followed != null; } }

        /// <summary>記録はあるのに、指す面がキャラに無い(4.2)。</summary>
        internal bool SurfaceMissing { get { return _surfaceMissing; } }

        /// <summary>基準面の描画部品が描かれているか(4.1)。</summary>
        internal bool ClothVisible
        {
            get
            {
                // **跨いでいるときは1枚でも隠れたら false。** 1枚欠けたら面として成り立たない
                for (int k = 0; k < 3; k++) if (_src[k] == null || !_src[k].Visible) return false;
                return true;
            }
        }

        /// <summary>
        /// **実際にアクセへ適用した回転。** 補助3軸はこれを使う ―― 自分で組み直すと
        /// 「法線を裏返す」を取りこぼして、見えている軸と動く向きが食い違う。
        /// </summary>
        internal Quaternion FaceRotation { get { return _faceRot; } }

        /// <summary>いまどちらの記録で追従しているか(4.1)。</summary>
        internal WearState UsingState { get { return _usingState; } }

        /// <summary>追従中の面の、いまのワールド座標。FacePicker が常時ハイライトに使う。</summary>
        internal bool TryGetFace(out Vector3 a, out Vector3 b, out Vector3 c, out int layer)
        {
            a = b = c = Vector3.zero;
            layer = 0;
            if (!_ready || SourceGone) return false;
            a = EvalVertex(0);
            b = EvalVertex(1);
            c = EvalVertex(2);
            layer = _src[0].Rend.gameObject.layer;   // 跨いでいても1点目のレイヤーで描く
            return true;
        }

        // ------------------------------------------------------------------
        // ログ
        // ------------------------------------------------------------------

        /// <summary>**どの枠の話かを必ず添える。** 全枠ぶんのログが混ざるので、無いと読めない。</summary>
        private string Tag()
        {
            return "[" + LC("枠") + " " + (_slot + 1).ToString("00") + "] ";
        }

        /// <summary>調査用の行。ふだんは出ない(<see cref="BbLog.Info"/>)。</summary>
        private void Info(string msg)
        {
            if (BbLog.Detail) BbLog.Info(Tag() + msg);
        }

        private void InfoOnce(string msg)
        {
            if (BbLog.Detail && _warnGate.Pass(msg)) BbLog.Info(Tag() + msg);
        }

        private void Warn(string msg)
        {
            if (_warnGate.Pass(msg)) BbLog.Warn(Tag() + msg);
        }

        private void DumpRenderers(GameObject root, TargetKind target, int index)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("レンダラ一覧 ").Append(FaceTarget.Name(target, index))
              .Append(" / ").Append(root.name).AppendLine();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
                MeshFilter mf = r.GetComponent<MeshFilter>();
                Mesh m = smr != null ? smr.sharedMesh : (mf != null ? mf.sharedMesh : null);
                sb.Append("  ").Append(r.name)
                  .Append(" [").Append(smr != null ? "Skinned" : r.GetType().Name).Append("]")
                  .Append(r.gameObject.activeInHierarchy ? " 表示中" : " 非表示")
                  .Append(m == null ? " メッシュ無し"
                        : string.Format(" 頂点={0} 読取={1} ブレンドシェイプ={2} 骨={3}",
                                        m.vertexCount, m.isReadable ? "可" : "不可", m.blendShapeCount,
                                        smr != null && smr.bones != null ? smr.bones.Length : 0))
                  .AppendLine();
            }
            BbLog.Always(Tag() + sb);   // 利用者が頼んだものなので、ログを止めていても出す
        }

        /// <summary>
        /// **自前の計算がワールド座標になっているかを一発で確かめる。**
        /// 自前で出した全頂点のAABBと、Unity 自身が持っている `smr.bounds`(ワールド) を並べる。
        /// 食い違っていれば自前の空間が違う。一致していればメッシュが本当にそこに在る。
        /// </summary>
        private void LogSpaceCheck(GameObject acc)
        {
            // **1点目のメッシュについて出す。** 跨いでいるときの残り2枚は見ない ――
            // 「自前の空間が合っているか」を見る道具なので、1枚で足りる
            MeshSource s = _src[0];
            if (s == null || s.Smr == null)
            {
                Info("空間の確認: 剛体パーツなので省略");
                return;
            }

            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < s.BaseVerts.Length; i++)
            {
                Vector3 w = EvalVertexOf(s, i);
                mn = Vector3.Min(mn, w);
                mx = Vector3.Max(mx, w);
            }
            Vector3 myCenter = (mn + mx) * 0.5f;
            Vector3 mySize = mx - mn;

            Bounds b = s.Smr.bounds;                     // Unity が見ているワールドAABB
            Transform rb = s.Smr.rootBone;
            Mesh sm = s.Smr.sharedMesh;
            Vector3 c = (EvalVertex(0) + EvalVertex(1) + EvalVertex(2)) / 3f;

            Info(string.Format(
                "空間の確認(1点目「" + s.Rend.name + "」について):\n"
                + "  自前AABB     中心=({0:F2},{1:F2},{2:F2}) 大きさ=({3:F2},{4:F2},{5:F2})\n"
                + "  smr.bounds   中心=({6:F2},{7:F2},{8:F2}) 大きさ=({9:F2},{10:F2},{11:F2})  ←ここがずれていれば自前の空間が違う\n"
                + "  smr.transform pos=({12:F2},{13:F2},{14:F2}) scale=({15:F3},{16:F3},{17:F3})\n"
                + "  rootBone={18} pos=({19:F2},{20:F2},{21:F2})\n"
                + "  配列長 verts={22} weights={23} bindposes={24} bones={25}  submesh={26}\n"
                + "  面の重心=({27:F2},{28:F2},{29:F2}) アクセ=({30:F2},{31:F2},{32:F2}) 重心までの距離={33:F0}mm",
                myCenter.x, myCenter.y, myCenter.z, mySize.x, mySize.y, mySize.z,
                b.center.x, b.center.y, b.center.z, b.size.x, b.size.y, b.size.z,
                s.Smr.transform.position.x, s.Smr.transform.position.y, s.Smr.transform.position.z,
                s.Smr.transform.lossyScale.x, s.Smr.transform.lossyScale.y, s.Smr.transform.lossyScale.z,
                rb == null ? "(なし)" : rb.name,
                rb == null ? 0f : rb.position.x, rb == null ? 0f : rb.position.y, rb == null ? 0f : rb.position.z,
                s.BaseVerts.Length, s.Weights == null ? 0 : s.Weights.Length,
                s.Bindposes == null ? 0 : s.Bindposes.Length, s.Bones == null ? 0 : s.Bones.Length,
                sm == null ? 0 : sm.subMeshCount,
                c.x, c.y, c.z,
                acc.transform.position.x, acc.transform.position.y, acc.transform.position.z,
                (c - acc.transform.position).magnitude * 1000f));
        }

        /// <summary>
        /// **掴んでいる面がキャラのどの辺りなのか**をログに出す。座標だけでは分からないので、
        /// 頂点が寄りかかっている骨の名前で言う(cf_J_Mune.. なら胸、cf_J_Spine.. なら背骨の前面、など)。
        /// </summary>
        private void LogWhere()
        {
            Vector3 c = (EvalVertex(0) + EvalVertex(1) + EvalVertex(2)) / 3f;

            float bd;
            string bn = NearestBone(c, out bd);

            // **点ごとに、その点のメッシュで骨を言う。** 跨いでいると骨の並びがメッシュごとに違う
            Info(string.Format(
                "この面の居場所: 重心の最寄りの骨={0}({1:F0}mm) / 三角形の一辺={2:F1}mm"
                + " / 頂点{3}<-{4} / 頂点{5}<-{6} / 頂点{7}<-{8}",
                bn, bd * 1000f,
                (EvalVertex(1) - EvalVertex(0)).magnitude * 1000f,
                _vi[0], DescribeVertexBones(0),
                _vi[1], DescribeVertexBones(1),
                _vi[2], DescribeVertexBones(2)));
        }

        /// <summary>k 番目の点が寄りかかっている骨を、重みの大きい順ではなく格納順に並べて返す。</summary>
        private string DescribeVertexBones(int k)
        {
            MeshSource s = _src[k];
            int vi = _vi[k];
            if (s == null || s.Smr == null || s.Weights == null || s.Weights.Length <= vi || s.Bones == null)
                return "(剛体)";

            BoneWeight bw = s.Weights[vi];
            StringBuilder sb = new StringBuilder();
            AppendBone(sb, s, bw.boneIndex0, bw.weight0);
            AppendBone(sb, s, bw.boneIndex1, bw.weight1);
            AppendBone(sb, s, bw.boneIndex2, bw.weight2);
            AppendBone(sb, s, bw.boneIndex3, bw.weight3);
            return sb.Length == 0 ? "(ウェイト無し)" : sb.ToString();
        }

        private static void AppendBone(StringBuilder sb, MeshSource s, int idx, float w)
        {
            if (w <= 0.001f || idx < 0 || idx >= s.Bones.Length || s.Bones[idx] == null) return;
            if (sb.Length > 0) sb.Append("+");
            sb.Append(s.Bones[idx].name).Append(":").Append(w.ToString("F2"));
        }

        /// <summary>p に一番近い骨の名前。距離はメートル。**1点目のメッシュの骨から探す**。</summary>
        private string NearestBone(Vector3 p, out float dist)
        {
            dist = float.MaxValue;
            string name = "(骨なし)";
            if (_src[0] == null || _src[0].Bones == null) return name;
            foreach (Transform b in _src[0].Bones)
            {
                if (b == null) continue;
                float d = (b.position - p).magnitude;
                if (d < dist) { dist = d; name = b.name; }
            }
            return name;
        }

        /// <summary>どの面がなぜ隠れているか。**跨いでいると1枚ずつ事情が違う**ので全部言う。</summary>
        private string HiddenDetail()
        {
            StringBuilder sb = new StringBuilder();
            for (int k = 0; k < 3; k++)
            {
                MeshSource s = _src[k];
                if (s == null || s.Visible) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(k + 1).Append('=');
                if (s.Rend == null) sb.Append("部品なし");
                else sb.AppendFormat("{0}(enabled={1} active={2})",
                                     s.Rend.name, s.Rend.enabled, s.Rend.gameObject.activeInHierarchy);
            }
            return sb.Length == 0 ? "" : "(" + sb + ")";
        }

        private void LogTick(Vector3 centroid, Vector3 n)
        {
            float iv = BachiBittanPlugin.LogInterval.Value;
            if (iv <= 0f) return;
            if (Time.unscaledTime < _nextLog) return;
            _nextLog = Time.unscaledTime + iv;

            string diff = _diffCount > 0
                ? string.Format(" / bake差 max={0:F3}mm avg={1:F3}mm ({2}点)",
                                _diffMax, _diffSum / _diffCount, _diffCount)
                : "";
            Info(string.Format(
                "重心=({0:F4},{1:F4},{2:F4}) 法線=({3:F3},{4:F3},{5:F3}) / 面={6}{7}",
                centroid.x, centroid.y, centroid.z, n.x, n.y, n.z,
                _src[0] == null ? "不明" : (ClothVisible ? "表示" : "非表示" + HiddenDetail()),
                diff));

            _diffMax = 0f;
            _diffSum = 0.0;
            _diffCount = 0;
        }

        /// <summary>
        /// 面の形と、アクセが面に対してどう付いているかを**全枠ぶん**出す(タグは「[計測]」)。
        ///
        /// 場面や体位が変わっても、**「面から」の位置・回転・軸は同じ値のまま**になるはず。
        /// ここが変わらないのに見た目がずれるなら、三角形そのものの形が変わっている(辺と角度を見る)。
        /// 「描画の中心」だけが動くのは、揺れ物の揺れ。
        /// </summary>
        private void LogShape(GameObject acc, Vector3 p0, Vector3 p1, Vector3 p2,
                              Vector3 centroid, Vector3 n, Vector3 v)
        {
            float iv = BachiBittanPlugin.LogInterval.Value;
            if (iv <= 0f || Time.unscaledTime < _nextShapeLog) return;
            _nextShapeLog = Time.unscaledTime + iv * ShapeLogEvery;

            Transform t = _move != null ? _move : acc.transform;
            Quaternion inv = Quaternion.Inverse(_faceRot);

            string center = "無し";
            foreach (Renderer r in acc.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                center = Vec(inv * (r.bounds.center - centroid));
                break;
            }

            Info(string.Format(
                "[計測] 面[{0}]: 辺{1} 角度{2} 法線{3} 上{4} / アクセ(面から): 位置{5} 回転{6} {7} 描画の中心{8}",
                Proto1Follower.StateName(_usingState),
                Vec(new Vector3((p1 - p0).magnitude, (p2 - p1).magnitude, (p0 - p2).magnitude)),
                Vec(new Vector3(Vector3.Angle(p1 - p0, p2 - p0), Vector3.Angle(p2 - p1, p0 - p1),
                                         Vector3.Angle(p0 - p2, p1 - p2))),
                Vec(n), Vec(v),
                Vec(inv * (t.position - centroid)), Vec((inv * t.rotation).eulerAngles),
                Axes(t), center));
        }

        /// <summary>
        /// 軸の長さと、軸どうしの角度。**歪んでいなければ角度は3つとも 90。** 親の倍率が縦横奥行きで
        /// 違うと子は斜めに歪むが、`lossyScale` はそれを表せないので、行列から直に測る。
        /// </summary>
        private static string Axes(Transform t)
        {
            Matrix4x4 m = t.localToWorldMatrix;
            Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
            return "軸の長さ" + Vec(new Vector3(x.magnitude, y.magnitude, z.magnitude))
                 + " 軸の角度(xy,yz,zx)"
                 + Vec(new Vector3(Vector3.Angle(x, y), Vector3.Angle(y, z), Vector3.Angle(z, x)));
        }

        private static string Vec(Vector3 v)
        {
            return "(" + Num(v.x) + "," + Num(v.y) + "," + Num(v.z) + ")";
        }

        private static string Num(float v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
