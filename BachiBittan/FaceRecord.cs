using System.Globalization;
using System.Text;
using AIChara;
using UnityEngine;

namespace HS2_BachiBittan
{
    /// <summary>着衣状態。**脱衣は常に非表示なので記録を持たない**(仕様書 4.1)。</summary>
    internal enum WearState
    {
        Dressed = 0,   // 着衣用
        HalfOff = 1,   // 半脱用
    }

    /// <summary>
    /// 基準面を取れる対象(仕様書 3.2 / 12章)。
    ///
    /// **他のアクセは入れない。** A が B の面に、B が A の面に従属すると無限ループになり、
    /// どちらを先に動かすかも決まらない。VerUP 時の課題として残す(2026-12-26 の判断)。
    /// </summary>
    internal enum TargetKind
    {
        Clothes = 0,   // 服。Index = ChaFileDefine.ClothesKind 0〜7
        Body    = 1,   // 素体。Index = 0
        Head    = 2,   // 頭部。**耳はここ。** Index = 0
        Hair    = 3,   // 髪。Index = ChaFileDefine.HairKind 0〜3(back / front / side / option)
    }

    /// <summary>
    /// 対象の根のオブジェクトを引く。**走査(FacePicker)と解決(SlotFollower)で同じものを使う** ――
    /// 片方だけ対象が増えると、選べるのに追従しない面ができてしまう。
    /// </summary>
    internal static class FaceTarget
    {
        /// <summary>走査する順。服を先に見るのは、いちばん使うのが服の面だから。</summary>
        internal static readonly TargetKind[] All =
        { TargetKind.Clothes, TargetKind.Body, TargetKind.Head, TargetKind.Hair };

        /// <summary>その種別が持つ番号の数。</summary>
        internal static int CountOf(TargetKind target)
        {
            switch (target)
            {
                case TargetKind.Clothes: return 8;   // ClothesKind
                case TargetKind.Hair:    return 4;   // HairKind
                default:                 return 1;   // 素体・頭部は1つきり
            }
        }

        /// <summary>その対象の根のオブジェクト。無ければ null。</summary>
        internal static GameObject Root(ChaControl cha, TargetKind target, int index)
        {
            if (cha == null || index < 0) return null;
            switch (target)
            {
                case TargetKind.Body:
                    return index == 0 ? cha.objBody : null;
                case TargetKind.Head:
                    return index == 0 ? cha.objHead : null;
                case TargetKind.Hair:
                    return (cha.objHair != null && index < cha.objHair.Length) ? cha.objHair[index] : null;
                default:
                    return (cha.objClothes != null && index < cha.objClothes.Length) ? cha.objClothes[index] : null;
            }
        }

        /// <summary>
        /// その数値が今の版で扱える種別か(保存の読み戻し用)。**`All` と照合する** ――
        /// 範囲を直書きすると、種別を足したときにここを直し忘れる。
        /// 新しい版で保存したカードを古い版で開くと、知らない種別はここで落ちる。
        /// </summary>
        internal static bool IsKnown(int value)
        {
            foreach (TargetKind k in All) if ((int)k == value) return true;
            return false;
        }

        private static readonly string[] HairNames = { "髪(後ろ)", "髪(前)", "髪(横)", "髪(オプション)" };

        /// <summary>ログに出す名前(日本語のまま)。</summary>
        internal static string Name(TargetKind target, int index)
        {
            bool numbered;
            string name = BaseName(target, index, out numbered);
            return numbered ? name + index : name;
        }

        /// <summary>画面に出す名前(選んだ言語)。</summary>
        internal static string DisplayName(TargetKind target, int index)
        {
            bool numbered;
            string name = Localize.LC(BaseName(target, index, out numbered));
            return numbered ? name + index : name;
        }

        /// <param name="numbered">後ろに番号を付けて言うものか</param>
        private static string BaseName(TargetKind target, int index, out bool numbered)
        {
            numbered = false;
            switch (target)
            {
                case TargetKind.Body: return "素体";
                case TargetKind.Head: return "頭部";
                case TargetKind.Hair:
                    if (index >= 0 && index < HairNames.Length) return HairNames[index];
                    numbered = true;
                    return "髪";
                default:
                    numbered = true;
                    return "部位";
            }
        }
    }

    /// <summary>
    /// 基準面の頂点1つぶん。**どのメッシュの何番か**を点ごとに持つ。
    ///
    /// **3点が同じメッシュに収まるとは限らない**(v0.7.1.0 で制限を外した)。髪は
    /// `s4studio_mesh_2.003` のように細かいメッシュへ分かれていることがあり、同じメッシュ
    /// だけで3点を揃えるのは実機で無理だった ―― 広く取りたい髪ほどメッシュが割れている。
    /// </summary>
    internal class FacePoint
    {
        public TargetKind Target = TargetKind.Clothes;
        public int Index = -1;             // 種別の中の番号(服なら部位、髪なら髪の種類)
        public string RendererName = "";   // メッシュの名前
        public int Vertex = -1;            // 頂点番号
        public int VertexCount;            // そのメッシュの頂点総数(4.2 D)

        public bool IsEmpty
        {
            get { return Index < 0 || string.IsNullOrEmpty(RendererName) || Vertex < 0; }
        }

        /// <summary>同じメッシュを指しているか。**同じなら器を使い回す**(読み直しも焼き直しもしない)。</summary>
        public bool SameMesh(FacePoint o)
        {
            return o != null && o.Target == Target && o.Index == Index && o.RendererName == RendererName;
        }

        public void CopyFrom(FacePoint o)
        {
            Target = o.Target; Index = o.Index;
            RendererName = o.RendererName; Vertex = o.Vertex; VertexCount = o.VertexCount;
        }

        /// <summary>保存の列の区切り。**メッシュ名に混じらないものを選ぶ**(Unity のオブジェクト名)。</summary>
        internal const char Sep = '\t';

        /// <summary>1点ぶんの列数(種別・番号・メッシュ名・頂点・頂点総数)。</summary>
        internal const int Columns = 5;

        /// <summary>
        /// 保存用に書き出す(仕様書 7章)。**メッシュ名に区切りが混じるなら false** ――
        /// 読み戻せないものを黙って書くより、保存しないで warn したほうがよい。
        /// </summary>
        internal bool Encode(StringBuilder sb)
        {
            if (RendererName == null) return false;
            if (RendererName.IndexOf(Sep) >= 0 || RendererName.IndexOf('\n') >= 0
                || RendererName.IndexOf('\r') >= 0) return false;

            sb.Append((int)Target).Append(Sep)
              .Append(Index).Append(Sep)
              .Append(RendererName).Append(Sep)
              .Append(Vertex).Append(Sep)
              .Append(VertexCount);
            return true;
        }

        /// <summary>
        /// 保存から読み戻す。**1つでも読めなければ false** ―― 半端に埋まった点は、
        /// 「無い」より質が悪い(別のメッシュの番号を指して追従してしまう)。
        /// </summary>
        internal bool Decode(string[] col, int at)
        {
            if (col == null || at < 0 || at + Columns > col.Length) return false;

            int kind, index, vertex, count;
            if (!int.TryParse(col[at],     out kind))   return false;
            if (!int.TryParse(col[at + 1], out index))  return false;
            if (!int.TryParse(col[at + 3], out vertex)) return false;
            if (!int.TryParse(col[at + 4], out count))  return false;
            if (!FaceTarget.IsKnown(kind)) return false;
            if (index < 0 || index >= FaceTarget.CountOf((TargetKind)kind)) return false;
            if (string.IsNullOrEmpty(col[at + 2]) || vertex < 0) return false;

            Target = (TargetKind)kind;
            Index = index;
            RendererName = col[at + 2];
            Vertex = vertex;
            VertexCount = count;
            return true;
        }
    }

    /// <summary>
    /// 基準面1つぶんの記録(仕様書 7章)。**3点の並び順が法線の向きを表す**(3.2)。
    /// **指定モード(単一ポリゴン / 3点)は記録しない** ―― どちらでも形は同じ。
    /// </summary>
    internal class FaceRecord
    {
        public readonly FacePoint[] Points = { new FacePoint(), new FacePoint(), new FacePoint() };

        /// <summary>
        /// 面の「上」(5.2)。**ワールドの向きではなく、三角形の2辺の混ぜ方**で持つ:
        ///   上 = Up.x * (2点目 - 1点目) + Up.y * (3点目 - 1点目)
        ///
        /// 3頂点から決まるのは重心と法線までで、**法線まわりにどちらを向くかは決まらない**。
        /// 選んだ直後に一度だけ決めてここへ記録し、あとは三角形と一緒に回す。
        /// v0.10.2.0 まではキャラの根元の上方向から毎フレーム作り直していたので、
        /// **上体が傾くとアクセが面の上でねじれた**(2026-12-27)。
        ///
        /// (0,0) は「まだ決めていない」。
        /// </summary>
        public Vector2 Up;

        public bool HasUp { get { return Up != Vector2.zero; } }

        /// <summary>
        /// ワールドの向き <paramref name="up"/> を面へ落とし、2辺の混ぜ方に直す。
        /// 三角形が潰れているか、向きが面に垂直で落とせなければ false。
        /// </summary>
        internal static bool TrySolveUp(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 up, out Vector2 mix)
        {
            mix = Vector2.zero;
            Vector3 e1 = p1 - p0, e2 = p2 - p0;
            float g11 = Vector3.Dot(e1, e1), g12 = Vector3.Dot(e1, e2), g22 = Vector3.Dot(e2, e2);
            float det = g11 * g22 - g12 * g12;
            if (det <= g11 * g22 * 1e-6f) return false;   // 辺の長さとの比で見る(世界の倍率に依存しない)

            float b1 = Vector3.Dot(up, e1), b2 = Vector3.Dot(up, e2);
            Vector2 m = new Vector2(b1 * g22 - b2 * g12, b2 * g11 - b1 * g12) / det;

            // **長さは要らない(向きだけ)ので、大きいほうを 1 に揃える。** 保存した数字が読みやすい
            float max = Mathf.Max(Mathf.Abs(m.x), Mathf.Abs(m.y));
            if (max <= 0f) return false;
            mix = m / max;
            return true;
        }

        /// <summary>混ぜ方を、いまの三角形の上での向きに戻す。**必ず面の中に収まる。**</summary>
        internal static Vector3 UpOn(Vector2 mix, Vector3 p0, Vector3 p1, Vector3 p2)
        {
            return ((p1 - p0) * mix.x + (p2 - p0) * mix.y).normalized;
        }

        public bool IsEmpty
        {
            get
            {
                for (int k = 0; k < 3; k++) if (Points[k].IsEmpty) return true;
                return false;
            }
        }

        /// <summary>3点とも同じメッシュか。診断(BakeMesh の突き合わせ)を出すかの判断に使う。</summary>
        public bool SingleMesh
        {
            get { return Points[0].SameMesh(Points[1]) && Points[0].SameMesh(Points[2]); }
        }

        /// <summary>跨いでいるメッシュの数(1〜3)。</summary>
        public int MeshCount
        {
            get
            {
                int n = 1;
                if (!Points[1].SameMesh(Points[0])) n++;
                if (!Points[2].SameMesh(Points[0]) && !Points[2].SameMesh(Points[1])) n++;
                return n;
            }
        }

        public override string ToString()
        {
            if (IsEmpty) return "無し";
            FacePoint p = Points[0];
            string where = SingleMesh
                ? FaceTarget.Name(p.Target, p.Index) + " / " + p.RendererName
                : FaceTarget.Name(p.Target, p.Index) + " ほか" + MeshCount + "メッシュに跨る";
            return string.Format("{0} / 頂点{1},{2},{3}",
                                 where, Points[0].Vertex, Points[1].Vertex, Points[2].Vertex);
        }

        /// <summary>3点ぶんの列数(1点5列 × 3点)。</summary>
        private const int PointColumns = FacePoint.Columns * 3;

        /// <summary>「上」まで入ったときの列数。**決まる前に保存されたものは 3点ぶんだけ**になる。</summary>
        private const int FullColumns = PointColumns + 2;

        /// <summary>
        /// 保存用に書き出す(仕様書 7章)。**書けないときは null** ――
        /// 中身の無い記録や、メッシュ名に区切りが混じるものは保存しない。
        /// </summary>
        internal string Encode()
        {
            if (IsEmpty) return null;
            StringBuilder sb = new StringBuilder();
            for (int k = 0; k < 3; k++)
            {
                if (k > 0) sb.Append(FacePoint.Sep);
                if (!Points[k].Encode(sb)) return null;
            }
            if (HasUp)
                sb.Append(FacePoint.Sep).Append(Up.x.ToString("R", CultureInfo.InvariantCulture))
                  .Append(FacePoint.Sep).Append(Up.y.ToString("R", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>
        /// 保存から読み戻す。読めなければ null。
        ///
        /// **ここで見るのは「読めるか」だけで、「今のキャラに当たるか」は見ない**(仕様書 4.2)。
        /// 服やMODが変わって頂点数が合わないかどうかは `SlotFollower` が毎回見直す ――
        /// MODを戻せば復活してほしいので、無効の判定を記録に焼き付けない。
        /// </summary>
        internal static FaceRecord Decode(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;

            string[] col = line.Split(FacePoint.Sep);
            if (col.Length != PointColumns && col.Length != FullColumns) return null;

            FaceRecord rec = new FaceRecord();
            for (int k = 0; k < 3; k++)
                if (!rec.Points[k].Decode(col, k * FacePoint.Columns)) return null;

            // 「上」が読めないだけなら面は活かす。**決まっていないのと同じ扱い**になる
            Vector2 up;
            if (col.Length == FullColumns
                && TryFloat(col[PointColumns], out up.x) && TryFloat(col[PointColumns + 1], out up.y))
                rec.Up = up;

            return rec.IsEmpty ? null : rec;
        }

        private static bool TryFloat(string text, out float value)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                   && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
