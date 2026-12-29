using System;
using System.Collections.Generic;
using System.Text;
using AIChara;
using KKAPI.Maker;
using UnityEngine;
using static HS2_BachiBittan.Localize;

namespace HS2_BachiBittan
{
    /// <summary>
    /// 基準面の選択(仕様書 3.2)。単一ポリゴン指定と3点指定の両方。
    ///
    /// **HS2 の服に MeshCollider は付いていないので `Physics.Raycast` は使えない。**
    /// カーソルからレイを飛ばし、服メッシュの三角形との交差を自前で計算する(Moller-Trumbore)。
    ///
    /// 全頂点の現在位置は **`BakeMesh` で一括して取る**。自前の線形ブレンドスキニング(Proto1Follower)と
    /// 0.003mm で一致することを実測済みなので、毎フレーム数千回まわすより速いほうを当たり判定に使う。
    ///   当たり判定(全頂点・毎フレーム)   -> BakeMesh
    ///   追従の計算(3頂点だけ・毎フレーム) -> 自前スキニング
    ///
    /// 決まった面は **キャラの割り当て(<see cref="BachiBittanController"/>)へ書き**、追従側へ知らせる。
    /// </summary>
    [DefaultExecutionOrder(31000)]   // 変形が終わってから当たり判定する(追従は描画の直前なので、これより後)
    internal class FacePicker : MonoBehaviour
    {
        /// <summary>ハイライトに使う材質の候補。ビルドに含まれていないシェーダは Shader.Find が null を返す。</summary>
        private static readonly string[] ShaderCandidates =
        {
            "Hidden/Internal-Colored", "Sprites/Default", "Unlit/Color", "GUI/Text Shader"
        };

        private ChaControl _cha;

        // 当たっている面
        private bool _hasHit;
        private Renderer _hitRend;
        private TargetKind _hitTarget = TargetKind.Clothes;
        private int _hitIndex = -1;
        private readonly int[] _hitVi = new int[3];
        private readonly Vector3[] _hitPos = new Vector3[3];
        private float _hitDist;

        // BakeMesh の結果を1フレームだけ使い回す
        private readonly Dictionary<Renderer, Vector3[]> _vertCache = new Dictionary<Renderer, Vector3[]>();
        private readonly Dictionary<Renderer, int[]> _triCache = new Dictionary<Renderer, int[]>();
        private int _cacheFrame = -1;
        private Mesh _bake;

        // カメラ操作の抑止
        private BaseCameraControl_Ver2 _cam;
        private BaseCameraControl_Ver2.NoCtrlFunc _savedNoCtrl;
        private bool _hooked;

        private Material _matHover;      // カーソルの下の面(黄)
        private Material _matHeld;       // 追従中の面(緑)
        private Mesh _hoverMesh;
        private Mesh _heldMesh;
        private Mesh _axisMesh;
        private Material _matAxis;
        private bool _matTried;      // シェーダ名を一度だけログに出すため
        /// <summary>
        /// シェーダの候補が尽きた。**「成功した」と「失敗した」を1つのフラグで兼ねない** ――
        /// 兼ねていたせいで、軸のマテリアルが先に作られた時点で面のマテリアルが
        /// 二度と作れなくなっていた(v0.3.1.0 で補助3軸を足したときに埋め込んだ)。
        /// </summary>
        private bool _matFailed;

        private Proto1Follower _follower;
        private bool _hasHeld;
        private readonly Vector3[] _heldPos = new Vector3[3];

        private Texture2D _dot;
        private GUIStyle _label;

        // 3点指定(3.2)。**メッシュを跨いでよい**(v0.7.1.0 で初版の制限を外した)
        // **点ごとにメッシュを持つ。** 3点が同じメッシュに収まる前提を外した(FacePoint の注記)
        private readonly Renderer[] _pickedRends = new Renderer[3];
        private readonly TargetKind[] _pickedTargets = new TargetKind[3];
        private readonly int[] _pickedIndices = { -1, -1, -1 };
        private readonly int[] _pickedVi = new int[3];
        private readonly Vector3[] _pickedPos = new Vector3[3];
        private int _pickedCount;

        // 右ボタンの押し下ろし(1点戻す / カメラ操作の切り分け。下の Tick の注記)
        private bool _rightDown;
        private Vector2 _rightDownPos;
        private float _rightDownAt;

        /// <summary>これを超えて動いたらカメラ操作とみなす(px)。手ぶれの幅。</summary>
        private const float RightClickSlopPx = 4f;

        /// <summary>これより長く押していたらカメラ操作とみなす(秒)。</summary>
        private const float RightClickHoldSec = 0.3f;

        // カーソルの下の頂点(3点指定のときだけ使う)
        private bool _hasCand;
        private int _candVi;
        private Vector3 _candPos;

        private bool _loggedDraw;

        private readonly WarnGate _warnGate = new WarnGate();

        /// <summary>カーソルの下の面の色(黄)。面も画面塗りも点もこれで揃える。</summary>
        private static readonly Color HighlightColor = new Color(1f, 0.9f, 0.2f, 0.45f);

        /// <summary>追従中の面の色(緑)。選択中の黄と見分けるため。</summary>
        private static readonly Color HeldColor = new Color(0.3f, 1f, 0.4f, 0.45f);

        /// <summary>まだ掴んでいない頂点の色。**的が見えないと狙えない**ので薄く出す。</summary>
        private static readonly Color DimVertex = new Color(1f, 1f, 1f, 0.55f);

        /// <summary>既に拾った頂点の色。これから拾うもの(黄)と**別の色にする**(3.2)。</summary>
        private static readonly Color PickedColor = new Color(0.3f, 0.8f, 1f, 0.95f);

        /// <summary>補助3軸の色。標準に倣う(X=赤・Y=緑・Z=青。仕様書 3.3)。</summary>
        private static readonly Color AxisX = new Color(1f, 0.25f, 0.25f, 0.9f);
        private static readonly Color AxisY = new Color(0.3f, 1f, 0.3f, 0.9f);
        private static readonly Color AxisZ = new Color(0.35f, 0.5f, 1f, 0.9f);

        private void OnDestroy()
        {
            Unhook();
            if (_bake      != null) UnityEngine.Object.Destroy(_bake);
            if (_hoverMesh != null) UnityEngine.Object.Destroy(_hoverMesh);
            if (_heldMesh  != null) UnityEngine.Object.Destroy(_heldMesh);
            if (_axisMesh  != null) UnityEngine.Object.Destroy(_axisMesh);
            if (_matAxis   != null) UnityEngine.Object.Destroy(_matAxis);
            if (_matHover  != null) UnityEngine.Object.Destroy(_matHover);
            if (_matHeld   != null) UnityEngine.Object.Destroy(_matHeld);
            if (_dot       != null) UnityEngine.Object.Destroy(_dot);
        }

        private void LateUpdate()
        {
            // Unity は MonoBehaviour から漏れた例外を LogOutput.log に残さない(CLAUDE.md §9)
            try { Tick(); }
            catch (Exception ex)
            {
                Warn(LC("面の選択で例外: ") + ex);
                BachiBittanPlugin.SelectMode.Value = false;
            }
        }

        private void Tick()
        {
            DrawHeldFace();   // **選択モードに関係なく描く。** どの面を掴んでいるかが常に見えるように

            if (BachiBittanPlugin.SelectMode == null || !BachiBittanPlugin.SelectMode.Value)
            {
                _hasHit = false;
                _hasCand = false;
                ClearPicked();
                Unhook();
                return;
            }

            if (!MakerAPI.InsideMaker)
            {
                ClearPicked();
                Warn(LC("面を選べるのはキャラメイクの中だけ"));
                BachiBittanPlugin.SelectMode.Value = false;
                return;
            }

            // **21枠以降は選ばせない。** 記録はできても追従できない(MaxSlots の注記)。
            // 選択中に枠を移ることもあるので、パネルのボタンだけでなくここでも見る
            if (BachiBittanPlugin.CurrentSlot >= BachiBittanController.MaxSlots)
            {
                ClearPicked();
                Warn(LC("21枠以降(MoreAccessories)には対応していない"));
                BachiBittanPlugin.SelectMode.Value = false;
                return;
            }

            _cha = MakerAPI.GetCharacterControl();
            if (_cha == null) { InfoOnce("キャラが取れない"); return; }

            Hook();

            Camera cam = Camera.main;
            if (cam == null) { InfoOnce("Camera.main が無い"); return; }

            _hasHit = RayPick(cam.ScreenPointToRay(Input.mousePosition));

            bool three = BachiBittanPlugin.ThreePointMode.Value;

            if (_hasHit)
            {
                if (three) UpdateCandidate(cam);
                else DrawOverlay();           // 単一ポリゴン指定は面を光らせる(3.2)

                if (Input.GetMouseButtonDown(0))
                {
                    if (three) AddPickedPoint();
                    else Commit();
                }
            }
            else
            {
                _hasCand = false;
            }

            // 右クリックで1点戻す(3.2「1点ずつ取り消せる」)。
            // **押した瞬間に戻してはいけない** ―― HS2 のカメラは右ドラッグで動くので、
            // ズームや回り込みのために右ボタンを押しただけで点が消えていた(v0.8.0.0 の不具合)。
            // **動かずに素早く離したときだけ**戻す。取りこぼしてもパネルの「1点戻す」で戻せる
            if (three)
            {
                if (Input.GetMouseButtonDown(1))
                {
                    _rightDown = true;
                    _rightDownPos = Input.mousePosition;
                    _rightDownAt = Time.unscaledTime;
                }
                else if (_rightDown && Input.GetMouseButtonUp(1))
                {
                    _rightDown = false;
                    float moved = ((Vector2)Input.mousePosition - _rightDownPos).magnitude;
                    if (moved <= RightClickSlopPx
                        && Time.unscaledTime - _rightDownAt <= RightClickHoldSec)
                        UndoPickedPoint();
                }
            }
            else
            {
                _rightDown = false;   // 3点指定から出たら押し下ろしを捨てる
            }
        }

        // ------------------------------------------------------------------
        // 当たり判定
        // ------------------------------------------------------------------

        /// <summary>
        /// **服・素体・頭部・髪のすべてから**、レイに当たった一番手前の三角形を探す(3.2 / 12章)。
        /// 対象の引き方は <see cref="FaceTarget"/> に寄せてある ―― ここと
        /// <see cref="SlotFollower"/> で対象がずれると、選べるのに追従しない面ができる。
        /// **他のアクセは対象外**(循環するため。<see cref="TargetKind"/> の注記)。
        /// </summary>
        private bool RayPick(Ray ray)
        {
            RefreshCache();

            float best = float.MaxValue;
            bool found = false;

            foreach (TargetKind target in FaceTarget.All)
            {
                int count = FaceTarget.CountOf(target);
                for (int index = 0; index < count; index++)
                {
                    GameObject root = FaceTarget.Root(_cha, target, index);
                    if (root == null) continue;

                    Renderer[] rends = root.GetComponentsInChildren<Renderer>(false);
                    for (int i = 0; i < rends.Length; i++)
                    {
                        Renderer r = rends[i];
                        if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;

                        // **AABB で先に弾く。** これが無いと全部の対象を毎フレーム焼くことになる
                        if (!r.bounds.IntersectRay(ray)) continue;

                        Vector3[] verts;
                        int[] tris;
                        if (!GetGeometry(r, out verts, out tris)) continue;

                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                            if (i0 >= verts.Length || i1 >= verts.Length || i2 >= verts.Length) continue;

                            float dist;
                            if (!RayTriangle(ray, verts[i0], verts[i1], verts[i2], out dist)) continue;
                            if (dist >= best) continue;

                            best = dist;
                            found = true;
                            _hitRend = r;
                            _hitTarget = target;
                            _hitIndex = index;
                            _hitDist = dist;
                            _hitVi[0] = i0; _hitVi[1] = i1; _hitVi[2] = i2;
                            _hitPos[0] = verts[i0]; _hitPos[1] = verts[i1]; _hitPos[2] = verts[i2];
                        }
                    }
                }
            }
            return found;
        }

        /// <summary>
        /// レイと三角形の交差(Moller-Trumbore)。**表裏どちらからでも当てる** ―― 布の法線の向きは
        /// メッシュによってまちまちで、裏面を落とすと当たらない面が出る。
        /// </summary>
        private static bool RayTriangle(Ray ray, Vector3 a, Vector3 b, Vector3 c, out float dist)
        {
            dist = 0f;
            Vector3 e1 = b - a;
            Vector3 e2 = c - a;
            Vector3 p = Vector3.Cross(ray.direction, e2);
            float det = Vector3.Dot(e1, p);
            if (det > -1e-9f && det < 1e-9f) return false;        // レイと平行

            float inv = 1f / det;
            Vector3 tv = ray.origin - a;
            float u = Vector3.Dot(tv, p) * inv;
            if (u < 0f || u > 1f) return false;

            Vector3 q = Vector3.Cross(tv, e1);
            float v = Vector3.Dot(ray.direction, q) * inv;
            if (v < 0f || u + v > 1f) return false;

            dist = Vector3.Dot(e2, q) * inv;
            return dist > 1e-4f;                                  // 背後は採らない
        }

        private void RefreshCache()
        {
            if (_cacheFrame == Time.frameCount) return;
            _cacheFrame = Time.frameCount;
            _vertCache.Clear();
            _triCache.Clear();
        }

        /// <summary>その描画部品の、いまのワールド座標の頂点と三角形。1フレーム分だけ覚える。</summary>
        private bool GetGeometry(Renderer r, out Vector3[] verts, out int[] tris)
        {
            if (_vertCache.TryGetValue(r, out verts))
            {
                tris = _triCache[r];
                return verts != null;
            }

            verts = null;
            tris = null;

            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            Mesh mesh = smr != null ? smr.sharedMesh : null;
            if (mesh == null)
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf != null) mesh = mf.sharedMesh;
            }

            if (mesh != null && mesh.isReadable)
            {
                tris = mesh.triangles;
                if (smr != null)
                {
                    // **BakeMesh はレンダラのローカル空間で返る。** ワールドへ送るのは呼ぶ側の仕事
                    if (_bake == null) _bake = new Mesh();
                    smr.BakeMesh(_bake);
                    verts = _bake.vertices;
                    Matrix4x4 m = smr.transform.localToWorldMatrix;
                    for (int i = 0; i < verts.Length; i++) verts[i] = m.MultiplyPoint3x4(verts[i]);
                }
                else
                {
                    // 骨にぶら下がった剛体パーツ(V21)
                    verts = mesh.vertices;
                    Matrix4x4 m = r.transform.localToWorldMatrix;
                    for (int i = 0; i < verts.Length; i++) verts[i] = m.MultiplyPoint3x4(verts[i]);
                }
            }

            _vertCache[r] = verts;
            _triCache[r] = tris;
            return verts != null;
        }

        // ------------------------------------------------------------------
        // 3点指定(仕様書 3.2)
        // ------------------------------------------------------------------

        /// <summary>
        /// カーソルの下の頂点を1つ決める。
        ///
        /// **候補にするのは、レイが当たった三角ポリゴンの3頂点だけ**(3.2)。服のメッシュは
        /// 数千〜数万頂点あるので全部を毎フレーム投影しない。しかも候補を手前のポリゴンに
        /// 絞ることで、**布の裏側の頂点を拾う事故が同時に消える**。
        ///
        /// 判定は画面上の距離で、**直径は既定16px**(Config 8〜32px)。**半分を超えて離れていれば
        /// 「頂点なし」** ―― ポリゴンが画面上で大きければ中心付近で「なし」になるが、それは
        /// 「どの頂点も狙っていない」という正しい状態。
        /// </summary>
        private void UpdateCandidate(Camera cam)
        {
            _hasCand = false;

            Vector2[] sp = new Vector2[3];
            bool allFront = true;
            for (int k = 0; k < 3; k++)
            {
                Vector3 p = cam.WorldToScreenPoint(_hitPos[k]);
                sp[k] = new Vector2(p.x, p.y);
                if (p.z <= 0f) { allFront = false; sp[k] = new Vector2(float.NaN, float.NaN); }
            }

            // **掴む範囲は三角形の画面上の大きさに比例させる。** Config の px は下限。
            // 16px 固定だと、寄って見てポリゴンが画面上で大きいときに的が小さすぎた。
            // 候補はこの三角形の3頂点だけなので、広げても隣を誤爆しない
            float radius = Mathf.Max(1f, BachiBittanPlugin.VertexHitDiameter.Value * 0.5f);
            if (allFront)
            {
                float shortest = Mathf.Min(Vector2.Distance(sp[0], sp[1]),
                                  Mathf.Min(Vector2.Distance(sp[1], sp[2]),
                                            Vector2.Distance(sp[2], sp[0])));
                radius = Mathf.Max(radius, shortest * 0.35f);
            }

            Vector2 mouse = Input.mousePosition;
            float best = radius;
            for (int k = 0; k < 3; k++)
            {
                if (float.IsNaN(sp[k].x)) continue;
                float d = Vector2.Distance(mouse, sp[k]);
                if (d >= best) continue;
                best = d;
                _hasCand = true;
                _candVi = _hitVi[k];
                _candPos = _hitPos[k];
            }
        }

        /// <summary>拾った頂点を1つ足す。3つ揃ったら決定する。</summary>
        private void AddPickedPoint()
        {
            if (!_hasCand) return;

            // **メッシュを跨いでよい**(v0.7.1.0 で初版の制限を外した)。髪は細かいメッシュへ
            // 割れていて、同じメッシュだけで3点を揃えるのが実機で無理だった ――
            // 広く取りたい髪ほどメッシュが割れている(FacePoint の注記)
            for (int i = 0; i < _pickedCount; i++)
            {
                // **別のメッシュなら同じ番号でも別の頂点。** レンダラまで見て判断する
                if (_pickedVi[i] == _candVi && ReferenceEquals(_pickedRends[i], _hitRend)) return;
            }

            _pickedRends[_pickedCount] = _hitRend;
            _pickedTargets[_pickedCount] = _hitTarget;
            _pickedIndices[_pickedCount] = _hitIndex;
            _pickedVi[_pickedCount] = _candVi;
            _pickedPos[_pickedCount] = _candPos;
            _pickedCount++;

            // **どのメッシュの点かを必ず添える。** 跨いだかどうかはこれでしか分からない
            BbLog.Info(string.Format(
                "{0}点目: {1} / {2} / 頂点{3}", _pickedCount,
                FaceTarget.Name(_hitTarget, _hitIndex), _hitRend.name, _candVi));

            if (_pickedCount >= 3) CommitThreePoint();
        }

        /// <summary>1点ずつ取り消す(3.2)。離れた頂点をクリックで拾う以上、拾い間違いは必ず起きる。</summary>
        internal void UndoPickedPoint()
        {
            if (_pickedCount <= 0) return;
            _pickedCount--;
            BbLog.Info("1点戻した(残り " + _pickedCount + "点)");
            _pickedRends[_pickedCount] = null;   // 参照を残さない
        }

        internal void ClearPicked()
        {
            _pickedCount = 0;
            for (int i = 0; i < 3; i++) { _pickedRends[i] = null; _pickedIndices[i] = -1; }
            _hasCand = false;
        }

        internal int PickedCount { get { return _pickedCount; } }

        /// <summary>
        /// 3点を決定する。**法線が外を向く並び順で保存する**(3.2) ―― 並び順そのものが向きを表すので、
        /// 読む側は並び順どおりに外積を取るだけでよい。外向きはメッシュの法線から取り、
        /// 法線が無ければ根元の骨から重心への向きで代用する。
        /// </summary>
        private void CommitThreePoint()
        {
            Vector3 a = _pickedPos[0], b = _pickedPos[1], c = _pickedPos[2];

            // **退化のガード**(3.2)。最小角で見る ―― 角度なら世界の倍率に依存しない
            float minAngle = MinAngle(a, b, c);
            if (minAngle < 8f)
            {
                BbLog.Warn(string.Format(
                    LC("3点がほぼ一直線に並んでいて、面の向きが決まらない(最小の角 {0:F1}度)。選び直すこと"), minAngle));
                ClearPicked();
                return;
            }

            Vector3 n = Vector3.Cross(b - a, c - a);
            Vector3 outward = OutwardHint((a + b + c) / 3f);
            bool flipped = Vector3.Dot(n, outward) < 0f;
            if (flipped)
            {
                // **メッシュの対応も一緒に入れ替える。** 頂点番号だけ入れ替えると、
                // 跨いでいるときに別メッシュの番号を指すことになる
                int t = _pickedVi[1]; _pickedVi[1] = _pickedVi[2]; _pickedVi[2] = t;
                Vector3 tp = _pickedPos[1]; _pickedPos[1] = _pickedPos[2]; _pickedPos[2] = tp;
                Renderer tr = _pickedRends[1]; _pickedRends[1] = _pickedRends[2]; _pickedRends[2] = tr;
                TargetKind tk = _pickedTargets[1]; _pickedTargets[1] = _pickedTargets[2]; _pickedTargets[2] = tk;
                int ti = _pickedIndices[1]; _pickedIndices[1] = _pickedIndices[2]; _pickedIndices[2] = ti;
            }

            FaceRecord rec = new FaceRecord();
            for (int k = 0; k < 3; k++)
            {
                FacePoint p = rec.Points[k];
                p.Target = _pickedTargets[k];
                p.Index = _pickedIndices[k];
                p.RendererName = _pickedRends[k].name;
                p.Vertex = _pickedVi[k];
                p.VertexCount = VertexCountOf(_pickedRends[k]);
            }

            Store(rec, string.Format(
                "3点指定 / 一辺={0:F1}mm / 最小角={1:F1}度{2}",
                ((_pickedPos[1] - _pickedPos[0]).magnitude
                 + (_pickedPos[2] - _pickedPos[1]).magnitude
                 + (_pickedPos[0] - _pickedPos[2]).magnitude) / 3f * 1000f,
                minAngle, flipped ? " / 並びを入れ替えて外向きに揃えた" : ""));

            ClearPicked();
            _hasHit = false;
        }

        /// <summary>三角形の最小角(度)。</summary>
        private static float MinAngle(Vector3 a, Vector3 b, Vector3 c)
        {
            float x = Vector3.Angle(b - a, c - a);
            float y = Vector3.Angle(a - b, c - b);
            float z = 180f - x - y;
            return Mathf.Min(x, Mathf.Min(y, z));
        }

        /// <summary>
        /// 「外」がどちらかの手がかり。**点ごとに、その点のメッシュから法線を取って平均する**
        /// ―― 3点がメッシュを跨ぐので、1つの法線配列から3つ読むことはできない。
        /// 取れなければ根元の骨から重心への向きで代用する(布なら体の外向きになる)。
        /// </summary>
        private Vector3 OutwardHint(Vector3 centroid)
        {
            Vector3 sum = Vector3.zero;
            int used = 0;
            for (int k = 0; k < 3; k++)
            {
                Vector3 nk;
                if (!VertexNormal(_pickedRends[k], _pickedVi[k], out nk)) continue;
                sum += nk;
                used++;
            }
            if (used > 0 && sum.sqrMagnitude > 1e-12f) return sum.normalized;

            // 代用。**1点目のメッシュで見る** ―― 根元の骨はメッシュごとに違うが、
            // 外向きのおおよその向きを知るには1つで足りる
            Renderer r = _pickedRends[0];
            if (r == null) return Vector3.forward;
            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            Transform root = smr != null ? smr.rootBone : null;
            Vector3 from = root != null ? root.position : r.transform.position;
            Vector3 d = centroid - from;
            return d.sqrMagnitude > 1e-12f ? d.normalized : Vector3.forward;
        }

        /// <summary>その頂点のワールド法線。読めなければ false。</summary>
        private static bool VertexNormal(Renderer r, int vi, out Vector3 n)
        {
            n = Vector3.zero;
            if (r == null || vi < 0) return false;

            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            Mesh mesh = smr != null ? smr.sharedMesh : null;
            if (mesh == null)
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf != null) mesh = mf.sharedMesh;
            }
            if (mesh == null || !mesh.isReadable) return false;

            Vector3[] normals = mesh.normals;
            if (normals == null || vi >= normals.Length) return false;

            Vector3 w = r.transform.localToWorldMatrix.MultiplyVector(normals[vi]);
            if (w.sqrMagnitude < 1e-12f) return false;
            n = w.normalized;
            return true;
        }

        // ------------------------------------------------------------------
        // 決定
        // ------------------------------------------------------------------

        /// <summary>当たっている面を記録へ書き、選択モードを抜ける。</summary>
        private void Commit()
        {
            Vector3 c = (_hitPos[0] + _hitPos[1] + _hitPos[2]) / 3f;

            // 単一ポリゴン指定は3点とも同じメッシュ。**頂点総数は1回だけ数える**
            FaceRecord rec = new FaceRecord();
            int nv = VertexCountOf(_hitRend);
            for (int k = 0; k < 3; k++)
            {
                FacePoint p = rec.Points[k];
                p.Target = _hitTarget;
                p.Index = _hitIndex;
                p.RendererName = _hitRend.name;
                p.Vertex = _hitVi[k];
                p.VertexCount = nv;
            }

            Store(rec, string.Format(
                "一辺={0:F1}mm / 重心=({1:F3},{2:F3},{3:F3})",
                (_hitPos[1] - _hitPos[0]).magnitude * 1000f, c.x, c.y, c.z));

            _hasHit = false;
        }

        /// <summary>
        /// 決めた面を記録に書く。
        ///
        /// **割り当て先の枠は「画面で選んでいる枠」**(`BachiBittanPlugin.CurrentSlot`)。
        /// 枠ごとに別の面を持てるので、あとで別の枠を選んでも乗っ取らない。
        ///
        /// **どちらの状態に入れるかは、ゲームの着衣状態に従う**(仕様書 4.3)。パネルのタブで
        /// 選ばせない ―― 人が選ぶ方式だと、半脱に切り替えたのに気づかず着衣用を上書きする
        /// 事故が起きる。4.1 の「表示されている布を見る」と一貫させる。
        /// </summary>
        private void Store(FaceRecord rec, string detail)
        {
            int slot = BachiBittanPlugin.CurrentSlot;

            // **記録はキャラが持つ**(7章)。持ち主が居なければ書く先が無い
            BachiBittanController data = BachiBittanController.For(_cha);
            if (data == null)
            {
                Warn(LC("面を記録できなかった。キャラに BachiBittan のデータ置き場が無い"));
                return;
            }

            // **着衣状態があるのは服だけ。** 素体・頭部・髪は脱ぎ着しないので着衣用へ入れる。
            // 跨いでいるときは**服の点があれば、その部位で見る**(最初に見つかったもの)。
            // 4.1 の解決は「着衣用 → 半脱用」の順に表示中のものを探すから、これで必ず当たる
            WearState state = WearState.Dressed;
            for (int k = 0; k < 3; k++)
            {
                if (rec.Points[k].Target != TargetKind.Clothes) continue;
                if (ClothesStateHook.EffectiveState(_cha, rec.Points[k].Index) == 1) state = WearState.HalfOff;
                break;
            }

            // **ここで記録する。** カードへ書くのは保存のとき(`OnCardBeingSaved`)なので、
            // 保存せずにキャラメイクを出れば消える ―― バニラの他の項目と同じ
            data.Set(slot, state, rec);
            if (BachiBittanPlugin.Follower != null) BachiBittanPlugin.Follower.FaceChanged(slot);

            BachiBittanPlugin.SelectMode.Value = false;
            BachiBittanPlugin.Enabled.Value = true;

            BbLog.Info(string.Format(
                "面を決めた[{0}]: スロット{1}(画面 {2}) / {3} / {4} / {5}",
                Proto1Follower.StateName(state), slot, (slot + 1).ToString("00"), rec, detail,
                BachiBittanController.Saveable ? "保存すればカードに残る" : "**カードには保存されない**"));

            // **跨いでいるなら内訳を出す。** まとめた1行では、どの点がどこなのか分からない
            if (!rec.SingleMesh)
            {
                StringBuilder sb = new StringBuilder("  跨ぎの内訳:");
                for (int k = 0; k < 3; k++)
                {
                    FacePoint p = rec.Points[k];
                    sb.Append(' ').Append(k + 1).Append('=')
                      .Append(FaceTarget.Name(p.Target, p.Index)).Append('/')
                      .Append(p.RendererName).Append('#').Append(p.Vertex)
                      .Append("(全").Append(p.VertexCount).Append("頂点)");
                }
                BbLog.Info(sb.ToString());
            }
        }

        /// <summary>記録に残す頂点総数(服MODの更新で形が変わったことを見分けるため。4.2 D)。</summary>
        private static int VertexCountOf(Renderer r)
        {
            SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
            if (smr != null && smr.sharedMesh != null) return smr.sharedMesh.vertexCount;
            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) return mf.sharedMesh.vertexCount;
            return 0;
        }

        // ------------------------------------------------------------------
        // ハイライト
        // ------------------------------------------------------------------

        /// <summary>
        /// 当たっている三角形を重ねて描く(仕様書 3.2 / V15)。
        ///
        /// **描くレイヤーは服と同じものを使う。** HS2 には "Chara" という専用レイヤーがあり
        /// (`DebugChaControl.cs:325` が `LayerMask.NameToLayer("Chara")` でマスクを組んでいる)、
        /// レイヤー 0 に描いてもキャラメイクのカメラが映さない ―― 最初に出なかったのはこれ。
        ///
        /// **浮かせる量は辺の長さに対する比で持つ。** キャラメイクのキャラはワールド約10倍で
        /// 置かれているので、1mm のつもりが実寸 0.1mm にしかならず Z ファイティングに負ける。
        /// </summary>
        private void DrawOverlay()
        {
            if (_matHover == null) _matHover = MakeMaterial(HighlightColor);
            if (_matHover == null) return;   // シェーダが取れないときは点と文字だけ

            DrawFace(ref _hoverMesh, _matHover, HighlightColor,
                     _hitPos[0], _hitPos[1], _hitPos[2], _hitRend.gameObject.layer);
        }

        /// <summary>
        /// 追従中の面を緑で描く(選択中の黄と見分けるため)。**選択モードを抜けても描き続ける** ――
        /// 「いまどの面を掴んでいるのか」が分からない、という実機の指摘への答え。
        /// </summary>
        private void DrawHeldFace()
        {
            _hasHeld = false;
            // **パネルを閉じている間は描かない。** Config の値は書き換えないので、
            // 開き直せば元の設定のまま出る
            if (!BachiBittanPanel.Visible) return;
            if (BachiBittanPlugin.ShowHeldFace == null || !BachiBittanPlugin.ShowHeldFace.Value) return;

            if (_follower == null) _follower = GetComponent<Proto1Follower>();
            if (_follower == null) return;

            Vector3 a, b, c;
            int layer;
            if (!_follower.TryGetFace(out a, out b, out c, out layer)) return;

            _hasHeld = true;
            _heldPos[0] = a; _heldPos[1] = b; _heldPos[2] = c;

            DrawAxes(a, b, c, layer);

            if (BachiBittanPlugin.HighlightOnScreen.Value) return;   // 画面塗りは OnGUI でやる

            if (_matHeld == null) _matHeld = MakeMaterial(HeldColor);
            if (_matHeld == null) return;

            DrawFace(ref _heldMesh, _matHeld, HeldColor, a, b, c, layer);
        }

        /// <summary>
        /// 三角形1枚を重ねて描く。
        ///
        /// **描くレイヤーは服と同じものを使う。** HS2 には "Chara" という専用レイヤーがあり
        /// (`DebugChaControl.cs:325` が `LayerMask.NameToLayer("Chara")` でマスクを組んでいる)、
        /// レイヤー 0 に描いてもキャラメイクのカメラが映さない ―― 最初に出なかったのはこれ。
        ///
        /// **浮かせる量は辺の長さに対する比で持つ。** キャラメイクのキャラはワールド約10倍で
        /// 置かれているので、1mm のつもりが実寸 0.1mm にしかならず Z ファイティングに負ける。
        /// </summary>
        private void DrawFace(ref Mesh mesh, Material mat, Color col, Vector3 a, Vector3 b, Vector3 c, int layer)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-12f) return;

            float edge = ((b - a).magnitude + (c - b).magnitude + (a - c).magnitude) / 3f;
            n = n.normalized * edge * 0.015f;

            if (mesh == null) { mesh = new Mesh(); mesh.MarkDynamic(); }
            mesh.Clear();
            mesh.vertices = new[] { a + n, b + n, c + n };
            // **頂点カラーを必ず持たせる。** Hidden/Internal-Colored は頂点カラーを掛けるので、
            // 色の無いメッシュは環境によって真っ黒(=透明)になる
            mesh.colors = new[] { col, col, col };
            // 表裏の両方を張って、どちらから見ても光るようにする
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 1 };
            mesh.RecalculateBounds();

            if (!_loggedDraw)
            {
                _loggedDraw = true;
                BbLog.Info(string.Format(
                    "ハイライトを描くレイヤー={0}「{1}」/ 浮かせる量={2:F2}mm(辺の1.5%)",
                    layer, LayerMask.LayerToName(layer), n.magnitude * 1000f));
            }

            Graphics.DrawMesh(mesh, Matrix4x4.identity, mat, layer, null, 0, null, false, false, false);
        }

        private Material MakeMaterial(Color col)
        {
            // **見るのは「失敗したか」だけ。** 作り終えたフィールドを条件に混ぜると、
            // 先に作られたものがあるだけで後続を塞いでしまう
            if (_matFailed) return null;

            for (int i = 0; i < ShaderCandidates.Length; i++)
            {
                Shader sh = Shader.Find(ShaderCandidates[i]);
                if (sh == null) continue;

                Material m = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                m.SetInt("_ZWrite", 0);
                // **選択中は手前に出す。** 仕様書 3.2 は「隠れた面まで光る」ことを心配していたが、
                // 描くのは **レイが当たった1枚だけ** ―― 定義上いちばん手前の面なので、その心配は起きない
                m.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Overlay;
                m.color = col;

                if (!_matTried)
                {
                    _matTried = true;
                    BbLog.Info("ハイライトのシェーダ: " + ShaderCandidates[i]);
                }
                return m;
            }

            _matFailed = true;
            BbLog.Warn(LC("面を光らせるシェーダが見つからない。Config の「ハイライトを画面に描く」を入れると、別の方法で描く"));
            return null;
        }

        /// <summary>
        /// 3頂点を画面座標へ落として点で描き、当たっている面の中身を文字で出す。
        /// **こちらはシェーダに依存しないので必ず出る。**
        /// </summary>
        private void OnGUI()
        {
            bool select = BachiBittanPlugin.SelectMode != null && BachiBittanPlugin.SelectMode.Value;
            if (!_hasHeld && (!_hasHit || !select)) return;

            Camera cam = Camera.main;
            if (cam == null) return;

            if (_dot == null)
            {
                _dot = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                _dot.SetPixel(0, 0, Color.white);
                _dot.Apply();
            }
            if (_label == null)
            {
                _label = new GUIStyle(GUI.skin.label);
                _label.normal.textColor = Color.white;
            }

            if (BachiBittanPlugin.HighlightOnScreen.Value)
            {
                if (_hasHeld) FillTriangleOnScreen(cam, _heldPos, HeldColor);
                if (_hasHit && select) FillTriangleOnScreen(cam, _hitPos, HighlightColor);
            }

            if (!select) { GUI.color = Color.white; return; }

            if (BachiBittanPlugin.ThreePointMode.Value)
            {
                // **当たっている三角形の3頂点を薄く出す。** これが無いと見えない的を手探りになる
                if (_hasHit)
                    for (int i = 0; i < 3; i++)
                        DrawDot(cam, _hitPos[i], DimVertex, 4f, null);

                // 既に拾った点は**別の色で、何個目かを添える**(3.2)
                for (int i = 0; i < _pickedCount; i++)
                    DrawDot(cam, _pickedPos[i], PickedColor, 6f, (i + 1).ToString());

                if (_hasCand)
                {
                    DrawGuide(cam, _candPos);                       // どれを掴んでいるかの案内線
                    DrawDot(cam, _candPos, HighlightColor, 7f, null);
                }
                GUI.color = Color.white;
                if (!_hasHit) return;
            }
            else if (_hasHit)
            {
                for (int i = 0; i < 3; i++)
                    DrawDot(cam, _hitPos[i], HighlightColor, 4f, null);
                GUI.color = Color.white;
            }
            else
            {
                GUI.color = Color.white;
                return;
            }

            string text = FaceTarget.DisplayName(_hitTarget, _hitIndex) + " / " + _hitRend.name
                + "\n" + string.Format(Localize.LC("頂点 {0}, {1}, {2}"), _hitVi[0], _hitVi[1], _hitVi[2])
                + "\n" + string.Format(Localize.LC("一辺 {0:F1}mm / 距離 {1:F2}m"),
                                       (_hitPos[1] - _hitPos[0]).magnitude * 1000f, _hitDist);

            Vector2 size = _label.CalcSize(new GUIContent(text));
            Rect box = new Rect(Input.mousePosition.x + 16f,
                                Screen.height - Input.mousePosition.y + 16f,
                                size.x + 10f, size.y + 8f);
            GUI.color = new Color(0f, 0f, 0f, 0.75f);
            GUI.DrawTexture(box, _dot);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + 5f, box.y + 4f, size.x, size.y), text, _label);
        }

        /// <summary>
        /// 補助の3軸(仕様書 3.3)。**X=赤 / Y=緑 / Z=青** の標準色。
        ///
        /// バニラのスライダーが動かす向きは、BB が面の軸を当てているので
        /// **Z=法線(沈み・浮き) / Y=面に沿った上 / X=面に沿った横** になる。
        /// 三軸の意味が骨のときと変わるので、見えるようにして慣れを助ける。
        ///
        /// 軸の向きは **追従側が実際に適用した回転から取る** ―― 自分で組み直すと
        /// 「法線を裏返す」を取りこぼす。
        ///
        /// 線は細い四角板で作り、**カメラのほうを向かせる**(どこから見ても同じ太さに見える)。
        /// </summary>
        private void DrawAxes(Vector3 a, Vector3 b, Vector3 c, int layer)
        {
            if (!BachiBittanPanel.Visible) return;   // パネルを閉じている間は描かない
            if (BachiBittanPlugin.ShowAxes == null || !BachiBittanPlugin.ShowAxes.Value) return;
            if (_follower == null) return;

            Camera cam = Camera.main;
            if (cam == null) return;

            if (_matAxis == null) _matAxis = MakeMaterial(Color.white);
            if (_matAxis == null) return;

            Vector3 o = (a + b + c) / 3f;
            float edge = ((b - a).magnitude + (c - b).magnitude + (a - c).magnitude) / 3f;
            float len = edge * 1.2f;
            float half = Mathf.Max(len * 0.025f, 1e-5f);

            Quaternion rot = _follower.FaceRotation;
            Vector3 view = cam.transform.forward;

            Vector3[] verts = new Vector3[12];
            Color[] cols = new Color[12];
            int[] tris = new int[36];

            AddAxis(0, verts, cols, tris, o, rot * Vector3.right,   len, half, view, AxisX);
            AddAxis(1, verts, cols, tris, o, rot * Vector3.up,      len, half, view, AxisY);
            AddAxis(2, verts, cols, tris, o, rot * Vector3.forward, len, half, view, AxisZ);

            if (_axisMesh == null) { _axisMesh = new Mesh(); _axisMesh.MarkDynamic(); }
            _axisMesh.Clear();
            _axisMesh.vertices = verts;
            _axisMesh.colors = cols;
            _axisMesh.triangles = tris;
            _axisMesh.RecalculateBounds();

            Graphics.DrawMesh(_axisMesh, Matrix4x4.identity, _matAxis, layer, null, 0, null, false, false, false);
        }

        /// <summary>軸1本ぶんの細い板を、頂点4個・三角形4枚(表裏)で足す。</summary>
        private static void AddAxis(int i, Vector3[] verts, Color[] cols, int[] tris,
                                    Vector3 o, Vector3 dir, float len, float half,
                                    Vector3 view, Color col)
        {
            Vector3 p = Vector3.Cross(dir, view);
            if (p.sqrMagnitude < 1e-12f) p = Vector3.Cross(dir, Vector3.up);
            if (p.sqrMagnitude < 1e-12f) p = Vector3.Cross(dir, Vector3.right);
            p = p.normalized * half;

            Vector3 tip = o + dir * len;
            int v = i * 4;
            verts[v + 0] = o - p;
            verts[v + 1] = o + p;
            verts[v + 2] = tip + p;
            verts[v + 3] = tip - p;
            for (int k = 0; k < 4; k++) cols[v + k] = col;

            int t = i * 12;
            tris[t + 0] = v + 0; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
            tris[t + 3] = v + 0; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            tris[t + 6] = v + 2; tris[t + 7] = v + 1; tris[t + 8] = v + 0;   // 裏
            tris[t + 9] = v + 3; tris[t + 10] = v + 2; tris[t + 11] = v + 0;
        }

        /// <summary>
        /// 3Dで重ねるのが効かない環境のための逃げ道。三角形を画面座標へ落として、
        /// 横1pxの帯を積んで塗る(走査線)。**IMGUI なので点や文字と同じく必ず描ける。**
        /// </summary>
        private void FillTriangleOnScreen(Camera cam, Vector3[] pos, Color col)
        {
            Vector3 a = cam.WorldToScreenPoint(pos[0]);
            Vector3 b = cam.WorldToScreenPoint(pos[1]);
            Vector3 c = cam.WorldToScreenPoint(pos[2]);
            if (a.z <= 0f || b.z <= 0f || c.z <= 0f) return;   // カメラの後ろ

            Vector2 p0 = new Vector2(a.x, Screen.height - a.y);   // GUI は y が逆
            Vector2 p1 = new Vector2(b.x, Screen.height - b.y);
            Vector2 p2 = new Vector2(c.x, Screen.height - c.y);

            float top    = Mathf.Max(0f, Mathf.Min(p0.y, Mathf.Min(p1.y, p2.y)));
            float bottom = Mathf.Min(Screen.height, Mathf.Max(p0.y, Mathf.Max(p1.y, p2.y)));
            if (bottom <= top) return;
            if (bottom - top > Screen.height) return;             // 画面いっぱいなら塗らない

            GUI.color = col;
            for (float y = top; y <= bottom; y += 1f)
            {
                float xmin = float.MaxValue;
                float xmax = float.MinValue;
                EdgeX(p0, p1, y, ref xmin, ref xmax);
                EdgeX(p1, p2, y, ref xmin, ref xmax);
                EdgeX(p2, p0, y, ref xmin, ref xmax);
                if (xmax < xmin) continue;
                GUI.DrawTexture(new Rect(xmin, y, Mathf.Max(1f, xmax - xmin), 1f), _dot);
            }
            GUI.color = Color.white;
        }

        /// <summary>辺が走査線 y と交わる x を、左右の端に取り込む。</summary>
        private static void EdgeX(Vector2 a, Vector2 b, float y, ref float xmin, ref float xmax)
        {
            if ((y < a.y && y < b.y) || (y > a.y && y > b.y)) return;
            if (Mathf.Abs(b.y - a.y) < 1e-4f) return;
            float x = a.x + (b.x - a.x) * ((y - a.y) / (b.y - a.y));
            if (x < xmin) xmin = x;
            if (x > xmax) xmax = x;
        }

        /// <summary>
        /// カーソルから、いま掴んでいる頂点へ細い線を引く。
        /// 範囲を画面上の大きさに比例させたぶん離れた頂点も掴めるので、
        /// **どれを掴んでいるかを一目で分かるようにする**。
        /// </summary>
        private void DrawGuide(Camera cam, Vector3 world)
        {
            Vector3 p = cam.WorldToScreenPoint(world);
            if (p.z <= 0f) return;

            Vector2 to = new Vector2(p.x, Screen.height - p.y);
            Vector2 from = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            Vector2 d = to - from;
            float len = d.magnitude;
            if (len < 2f) return;

            Matrix4x4 saved = GUI.matrix;
            try
            {
                GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, from);
                GUI.color = new Color(HighlightColor.r, HighlightColor.g, HighlightColor.b, 0.7f);
                GUI.DrawTexture(new Rect(from.x, from.y - 0.75f, len, 1.5f), _dot);
            }
            finally
            {
                GUI.matrix = saved;   // **必ず戻す**(戻さないと他プラグインの GUI まで歪む。§8)
            }
        }

        /// <summary>ワールド座標の1点を、画面に点で描く。番号を添えることもできる。</summary>
        private void DrawDot(Camera cam, Vector3 world, Color col, float r, string label)
        {
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0f) return;
            float y = Screen.height - sp.y;

            GUI.color = new Color(col.r, col.g, col.b, 0.95f);
            GUI.DrawTexture(new Rect(sp.x - r, y - r, r * 2f, r * 2f), _dot);

            if (!string.IsNullOrEmpty(label))
            {
                GUI.color = Color.white;
                GUI.Label(new Rect(sp.x + r + 2f, y - 9f, 20f, 18f), label, _label);
            }
        }

        // ------------------------------------------------------------------
        // カメラ操作の抑止(仕様書 3.1 手順3)
        // ------------------------------------------------------------------

        /// <summary>
        /// 選択中はクリックでカメラが動かないようにする。
        /// **`BaseCameraControl_Ver2` には `NoCtrlCondition` という抑止用の口が最初からある**
        /// (`BaseCameraControl_Ver2.cs:589`。true を返すと操作を飛ばす)。
        /// 元から入っていたものは控えて、自分の次に呼ぶ。
        /// </summary>
        private void Hook()
        {
            if (_hooked) return;

            Camera cam = Camera.main;
            if (cam == null) return;
            _cam = cam.GetComponent<BaseCameraControl_Ver2>();
            if (_cam == null)
            {
                Warn(LC("カメラの操作を止められない。面を選んでいる間もカメラが動く"));
                _hooked = true;      // 毎フレーム警告しない
                return;
            }

            _savedNoCtrl = _cam.NoCtrlCondition;
            _cam.NoCtrlCondition = SuppressCameraControl;
            _hooked = true;
        }

        private void Unhook()
        {
            if (!_hooked) return;
            _hooked = false;
            if (_cam == null) return;
            if (_cam.NoCtrlCondition == (BaseCameraControl_Ver2.NoCtrlFunc)SuppressCameraControl)
                _cam.NoCtrlCondition = _savedNoCtrl;
            _savedNoCtrl = null;
            _cam = null;
        }

        private bool SuppressCameraControl()
        {
            if (BachiBittanPlugin.SelectMode != null && BachiBittanPlugin.SelectMode.Value) return true;
            return _savedNoCtrl != null && _savedNoCtrl();
        }

        private void Warn(string msg)
        {
            if (_warnGate.Pass(msg)) BbLog.Warn(msg);
        }

        private void InfoOnce(string msg)
        {
            if (BbLog.Detail && _warnGate.Pass(msg)) BbLog.Info(msg);
        }
    }
}
