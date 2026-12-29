using System;
using System.Reflection;
using AIChara;
using CharaCustom;
using HarmonyLib;
using KKAPI.Maker;
using UnityEngine;
using static HS2_BachiBittan.Localize;

namespace HS2_BachiBittan
{
    /// <summary>
    /// バニラの「スロットのコピー」への対応(仕様書 3.4)。
    ///
    /// **コピー元の設定には一切触らない。コピー先へは座標だけを写す**(2026-12-27 の判断)。
    /// 面は写さない。画面の「左右反転」が入っていれば、写す座標も左右反転する。
    ///
    /// バニラのコピーは `ChaControl.Reload` を呼び、**服と全枠のアクセを一度捨てて作り直す**
    /// (`CvsA_Copy.cs:86`)。コピー元を掴み直すのは追従側がいつもやっていること
    /// (`SlotFollower.Follow`)なので、ここでは何もしない。
    /// </summary>
    internal static class CopyHook
    {
        /// <summary>
        /// `CopyAccessory` は **private** なので名前で狙う。HS2API の
        /// `AccessoriesApi.AccessoryTransferred` を使わないのは、**左右反転かどうかを
        /// 教えてくれない**ため。
        /// </summary>
        [HarmonyPatch(typeof(CvsA_Copy), "CopyAccessory")]
        internal static class CopyAccessoryPatch
        {
            /// <summary>**何があってもバニラのコピーは止めない**(戻り値を持たせず、例外も外へ出さない)。</summary>
            private static void Prefix(object __instance, int ___selSrc, int ___selDst)
            {
                try { BeforeCopy(__instance, ___selSrc, ___selDst); }
                catch (Exception ex) { BbLog.Warn(LC("アクセのコピーで例外: ") + ex); }
            }

            /// <summary>**Postfix ではなく Finalizer。** バニラのコピーが例外で終わったことも知るため。</summary>
            private static void Finalizer(Exception __exception)
            {
                try { AfterCopy(__exception); }
                catch (Exception ex) { BbLog.Warn(LC("アクセのコピーで例外: ") + ex); }
            }
        }

        // ------------------------------------------------------------------
        // コピーの前後
        // ------------------------------------------------------------------

        /// <summary>画面の「左右反転」。**null は「読めなかった」**(切れているのとは別)。</summary>
        private static bool? _mirror;

        // コピーの前に控えて、後で使う。対象外のときは _cha が null のまま
        private static ChaControl _cha;
        private static int _src;
        private static int _dst;

        private static void BeforeCopy(object window, int src, int dst)
        {
            _cha = null;
            if (!MakerAPI.InsideMaker || src == dst) return;

            _mirror = ReadMirror(window);
            _src = src;
            _dst = dst;
            _cha = MakerAPI.GetCharacterControl();
        }

        private static void AfterCopy(Exception thrown)
        {
            ChaControl cha = _cha;
            _cha = null;
            if (cha == null) return;   // 前段が見送った

            if (thrown != null) BbLog.Warn(LC("バニラのコピーが例外で終わったので、BachiBittan の座標は写さない: ") + thrown);
            else CopyOffsets(cha, _src, _dst);
        }

        private static void CopyOffsets(ChaControl cha, int src, int dst)
        {
            BachiBittanController data = BachiBittanController.For(cha);
            if (data == null) { BbLog.Warn(LC("座標を写せなかった。キャラに BachiBittan のデータ置き場が無い")); return; }
            if (_mirror == null)
            {
                // **向きを当て推量で決めない。** 逆に写すと、詰め直しがかえって面倒になる
                BbLog.Warn(LC("コピー画面の左右反転の指定を読めなかったので、座標は写さない"));
                return;
            }

            string copied = data.CopyOffsets(src, dst, _mirror.Value);
            BbLog.Info(string.Format("アクセのコピー 枠{0}→枠{1}: ", Label(src), Label(dst)) + (copied == null
                ? "コピー元に写す座標が無い"
                : "座標だけを写した(" + (_mirror.Value ? "左右反転" : "そのまま") + "): " + copied));

            // コピー先が「枠が空」で待っていたとき、次の見直し(1秒後)を待たせない
            if (copied != null && BachiBittanPlugin.Follower != null) BachiBittanPlugin.Follower.FaceChanged(dst);
        }

        /// <summary>
        /// 画面の「左右反転」(`CvsA_Copy.tglChgParentLR`)を読む。
        ///
        /// **リフレクションで触る理由**は `MakerEntry.AddClickListener` と同じ ―― 型が
        /// `UnityEngine.UI.Toggle` で、書くと UnityEngine.UI.dll への参照が要る。
        /// </summary>
        private static bool? ReadMirror(object window)
        {
            FieldInfo field = AccessTools.Field(typeof(CvsA_Copy), "tglChgParentLR");
            object toggle = field != null ? field.GetValue(window) : null;
            PropertyInfo isOn = toggle != null ? toggle.GetType().GetProperty("isOn") : null;
            return isOn != null ? (bool?)isOn.GetValue(toggle, null) : null;
        }

        private static string Label(int slot)
        {
            return (slot + 1).ToString("00");
        }
    }
}
