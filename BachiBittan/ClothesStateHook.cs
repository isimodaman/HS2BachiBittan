using System;
using System.Reflection;
using AIChara;
using HarmonyLib;
using KKAPI.Maker;

namespace HS2_BachiBittan
{
    /// <summary>
    /// 設定中の表示モード(仕様書 4.3)。
    ///
    /// **実体を書き換えない。** `clothesState` の実体を半脱にしたまま保存すると
    /// カードに焼き付く(`ChaFile.SaveFile` が `statusBytes` を書き出す)。しかも
    /// `autoClothesState` が true だと `ChangeClothesStateAuto` 経由で勝手に書き換わるので、
    /// 実体を持つ方式は人がカテゴリを触った瞬間に設定が飛ぶ。
    ///
    /// 代わりに **`ChaControl.UpdateVisible` の前後で差し替える**。
    /// Prefix で表示モードの値に差し替え、**Finalizer で必ず戻す**(例外で戻し忘れないため)。
    /// 控えは `__state` で受け渡すので、入れ子で呼ばれても壊れない。
    ///
    /// `UpdateVisible` は **private**(`ChaControl.cs:1820`)なので、名前で狙う。
    /// 他のプラグインも挟んでいた場合の順序は【要検証 V12】。
    /// </summary>
    internal static class ClothesStateHook
    {
        /// <summary>
        /// 使っている表示モード(下の4つのどれか)。null なら使っていない。
        ///
        /// **パネルを開いている間だけのもの。** 設定のための一時的な見え方なので、
        /// パネルを閉じれば必ず切れる(`BachiBittanPanel.Hide`)。切るボタンは置かない。
        /// </summary>
        internal static byte[] Mode { get; private set; }

        /// <summary>表示モードを使っているか。false なら何もしない。</summary>
        internal static bool Active { get { return Mode != null; } }

        /// <summary>差し替える値(8部位)。</summary>
        internal static readonly byte[] Override = new byte[8];

        internal static readonly byte[] AllDressed = { 0, 0, 0, 0, 0, 0, 0, 0 };
        internal static readonly byte[] AllHalfOff = { 1, 1, 1, 1, 1, 1, 1, 1 };   // **バニラに無い**(4.3)
        internal static readonly byte[] Underwear  = { 2, 2, 0, 0, 0, 0, 0, 2 };
        internal static readonly byte[] Naked      = { 2, 2, 2, 2, 2, 2, 2, 2 };

        internal static void SetMode(byte[] values)
        {
            Array.Copy(values, Override, Math.Min(values.Length, Override.Length));
            Mode = values;
        }

        /// <summary>
        /// その部位が**いま画面でどう見えているか**。表示モード中はモードの値、
        /// でなければ実体の値。**Prefix と同じ規則で判定する**(半脱モデルが無ければ実体のまま)。
        ///
        /// 面を割り当てるときは、人が「見ている」布に対して割り当てたいので、
        /// 実体ではなくこちらを使う(仕様書 4.3)。
        /// </summary>
        internal static byte EffectiveState(ChaControl cha, int kind)
        {
            if (cha == null || kind < 0) return 0;
            ChaFileStatus st = cha.fileStatus;
            byte real = 0;
            if (st != null && st.clothesState != null && kind < st.clothesState.Length)
                real = st.clothesState[kind];

            if (!Active || kind >= Override.Length) return real;

            byte want = Override[kind];
            if (want == 1 && !cha.IsClothesStateType(kind, 1)) return real;
            return want;
        }

        internal static void Off()
        {
            Mode = null;
        }

        [HarmonyPatch]
        internal static class UpdateVisiblePatch
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(typeof(ChaControl), "UpdateVisible");
            }

            private static void Prefix(ChaControl __instance, out byte[] __state)
            {
                __state = null;
                if (!Active || __instance == null) return;
                if (!MakerAPI.InsideMaker) return;
                if (__instance != MakerAPI.GetCharacterControl()) return;   // 編集中のキャラだけ

                ChaFileStatus st = __instance.fileStatus;
                if (st == null) return;
                byte[] cs = st.clothesState;
                if (cs == null || cs.Length == 0) return;

                __state = (byte[])cs.Clone();

                int n = Math.Min(cs.Length, Override.Length);
                for (int i = 0; i < n; i++)
                {
                    byte want = Override[i];
                    // **半脱モデルの無い部位に 1 を入れない**(4.3)。
                    // 入れると表示が壊れる・全半脱のつもりが部分的に脱衣になる
                    if (want == 1 && !__instance.IsClothesStateType(i, 1)) continue;
                    cs[i] = want;
                }
            }

            /// <summary>**Postfix ではなく Finalizer で戻す。** 例外が出ても必ず通るため(4.3)。</summary>
            private static void Finalizer(ChaControl __instance, byte[] __state)
            {
                if (__state == null || __instance == null) return;
                ChaFileStatus st = __instance.fileStatus;
                if (st == null) return;
                byte[] cs = st.clothesState;
                if (cs == null) return;
                Array.Copy(__state, cs, Math.Min(__state.Length, cs.Length));
            }
        }
    }
}
