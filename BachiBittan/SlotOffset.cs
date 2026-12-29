using System;
using System.Globalization;
using System.Text;
using AIChara;
using UnityEngine;

namespace HS2_BachiBittan
{
    /// <summary>
    /// 面からの相対座標1組ぶん(仕様書 5.3)。**枠 × 着衣状態ごとに1つ**持つ ――
    /// バニラの器(`addMove`)は1枠に1組しか無く、着衣用と半脱用を別に持てないため。
    ///
    /// **軸は面の軸**(5.2): X=横 / Y=面の上 / Z=法線(沈み・浮き)。
    ///
    /// **単位はバニラの調整画面と同じにする。** 位置は画面の数字そのままで、`localPosition` は
    /// その 0.1 倍(`ChaControl.SetAccessoryPos`)。回転は度。画面で見慣れた数字のまま扱え、
    /// バニラの値を取り込んでも同じ数字が出る。
    ///
    /// **大きさも持つ**(v0.10.0.0)。位置・回転と同じ場所で詰められないと、状態ごとに
    /// 大きさを変えられず、バニラの画面との往復も要るため。
    /// </summary>
    internal struct SlotOffset
    {
        /// <summary>位置。バニラの画面と同じ単位。</summary>
        internal Vector3 Pos;

        /// <summary>回転(度)。バニラの画面と同じく 0〜360。</summary>
        internal Vector3 Rot;

        private Vector3 _scl;

        /// <summary>
        /// 大きさ(倍率)。**何も入れていなければ等倍** ―― 構造体の既定値は 0 なので、
        /// そのまま使うとアクセが潰れて消える。0 は範囲の外(<see cref="SclMin"/>)で、
        /// 本物の値とは紛れない。
        /// </summary>
        internal Vector3 Scl
        {
            get { return _scl == Vector3.zero ? Vector3.one : _scl; }
            set { _scl = value; }
        }

        /// <summary>画面の数字 → `localPosition`(`ChaControl.SetAccessoryPos` と同じ倍率)。</summary>
        private const float PosToLocal = 0.1f;

        /// <summary>位置の範囲。バニラと同じ ±100。</summary>
        internal const float PosLimit = 100f;

        /// <summary>大きさの範囲。バニラと同じ(`ChaControl.SetAccessoryScl`)。</summary>
        internal const float SclMin = 0.01f;
        internal const float SclMax = 100f;

        internal Vector3 LocalPosition { get { return Pos * PosToLocal; } }
        internal Quaternion LocalRotation { get { return Quaternion.Euler(Rot); } }

        /// <summary>何も動かしていないか(位置0・回転0・等倍)。</summary>
        internal bool IsDefault
        {
            get { return Pos == Vector3.zero && Rot == Vector3.zero && Scl == Vector3.one; }
        }

        /// <summary>
        /// 範囲と端数を整える。**足し引きの誤差を溜めない** ―― 0.1 を10回足して 0.9999999 に
        /// ならないように、位置と大きさは 0.001、回転は 0.01 で丸める。
        /// </summary>
        internal SlotOffset Normalized()
        {
            SlotOffset o = this;
            Vector3 scl = Scl;
            for (int i = 0; i < 3; i++)
            {
                scl[i] = Mathf.Clamp((float)Math.Round(scl[i], 3), SclMin, SclMax);
                o.Pos[i] = Mathf.Clamp((float)Math.Round(o.Pos[i], 3), -PosLimit, PosLimit);
                // **丸めてから巻く。** 逆だと 359.999 が 360 のまま残る
                o.Rot[i] = Mathf.Repeat((float)Math.Round(o.Rot[i], 2), 360f);
            }
            o.Scl = scl;
            return o;
        }

        /// <summary>
        /// 左右反転(仕様書 3.4)。面の軸で鏡に映す ―― **横の位置と、面の上・法線まわりの回転だけ
        /// 符号が変わる。** 横まわりの回転と大きさはそのまま。
        ///
        /// `-x` ではなく `0 - x` と書くのは、0 を負の 0 にしないため(保存すると "-0" になりうる)。
        /// </summary>
        internal SlotOffset Mirrored()
        {
            SlotOffset o = this;
            o.Pos.x = 0f - o.Pos.x;
            o.Rot.y = 0f - o.Rot.y;
            o.Rot.z = 0f - o.Rot.z;
            return o.Normalized();
        }

        /// <summary>
        /// バニラの調整値(1つ目の調整箇所)を読む。
        ///
        /// **掴んだあとに詰めた値なら、見た目を変えずにそのまま移せる** ―― バニラの調整は
        /// アクセ本体の子 `N_move` に乗り、本体は面に貼り付いているので、値は既に面の軸で
        /// 測ったものになっている。BB も同じ `N_move` へ同じ単位で書く。
        /// </summary>
        internal static bool TryFromVanilla(ChaControl cha, int slot, out SlotOffset ofs)
        {
            ofs = default(SlotOffset);
            if (cha == null || cha.nowCoordinate == null) return false;

            ChaFileAccessory.PartsInfo[] parts = cha.nowCoordinate.accessory.parts;
            if (parts == null || slot < 0 || slot >= parts.Length) return false;

            Vector3[,] move = parts[slot].addMove;
            if (move == null) return false;

            ofs.Pos = move[0, 0];
            ofs.Rot = move[0, 1];
            ofs.Scl = move[0, 2];
            ofs = ofs.Normalized();
            return true;
        }

        // ------------------------------------------------------------------
        // 保存(7章)
        // ------------------------------------------------------------------

        private const char Sep = '\t';

        /// <summary>位置3・回転3。**大きさ3は等倍なら書かない**ので、列は6か9になる。</summary>
        private const int Columns = 6;
        private const int ColumnsWithScale = 9;

        internal string Encode()
        {
            StringBuilder sb = new StringBuilder();
            Append(sb, Pos);
            Append(sb, Rot);
            if (Scl != Vector3.one) Append(sb, Scl);
            return sb.ToString();
        }

        private static void Append(StringBuilder sb, Vector3 v)
        {
            for (int i = 0; i < 3; i++)
            {
                if (sb.Length > 0) sb.Append(Sep);
                sb.Append(Num(v[i]));
            }
        }

        /// <summary>**1つでも読めなければ false。** 半端に埋まった座標はアクセを変な所へ飛ばす。</summary>
        internal static bool TryDecode(string line, out SlotOffset ofs)
        {
            ofs = default(SlotOffset);
            if (string.IsNullOrEmpty(line)) return false;

            string[] col = line.Split(Sep);
            if (col.Length != Columns && col.Length != ColumnsWithScale) return false;

            SlotOffset o = default(SlotOffset);
            if (!TryVector(col, 0, out o.Pos) || !TryVector(col, 3, out o.Rot)) return false;
            if (col.Length == ColumnsWithScale)
            {
                Vector3 scl;
                if (!TryVector(col, 6, out scl)) return false;
                o.Scl = scl;
            }
            ofs = o.Normalized();
            return true;
        }

        private static bool TryVector(string[] col, int at, out Vector3 v)
        {
            v = Vector3.zero;
            for (int i = 0; i < 3; i++)
            {
                float n;
                if (!TryNum(col[at + i], out n)) return false;
                v[i] = n;
            }
            return true;
        }

        /// <summary>数字の書き方。**環境の言語設定で小数点が変わらないよう、不変文化に固定する。**</summary>
        internal static string Num(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        internal static bool TryNum(string s, out float v)
        {
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                   && !float.IsNaN(v) && !float.IsInfinity(v);
        }

        /// <summary>ログ用。</summary>
        public override string ToString()
        {
            return "位置(" + Csv(Pos) + ") 回転(" + Csv(Rot) + ") 大きさ(" + Csv(Scl) + ")";
        }

        private static string Csv(Vector3 v)
        {
            return Num(v.x) + "," + Num(v.y) + "," + Num(v.z);
        }
    }
}
