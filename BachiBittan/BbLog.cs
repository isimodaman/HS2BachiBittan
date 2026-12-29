using System.Collections.Generic;
using UnityEngine;

namespace HS2_BachiBittan
{
    /// <summary>
    /// ログの出し口。**ふだん書くのは警告だけ。** 調査用の細かい行(<see cref="Info"/>)は、
    /// Config の「ログの間隔」を 0 より大きくしたときだけ出す。
    ///
    /// 警告は利用者が読むので `Localize.LC` を通す。調査用の行は日本語のまま。
    /// </summary>
    internal static class BbLog
    {
        /// <summary>調査用の細かい行も書くか。**組み立てが重い行は、作る前にこれを見る。**</summary>
        internal static bool Detail
        {
            get { return BachiBittanPlugin.LogInterval != null && BachiBittanPlugin.LogInterval.Value > 0f; }
        }

        /// <summary>調査用の行。</summary>
        internal static void Info(string msg)
        {
            if (Detail) Always(msg);
        }

        /// <summary>利用者が自分で頼んだ出力。いつでも書く。</summary>
        internal static void Always(string msg)
        {
            BachiBittanPlugin.Log.LogInfo(BachiBittanPlugin.LogTag + msg);
        }

        internal static void Warn(string msg)
        {
            BachiBittanPlugin.Log.LogWarning(BachiBittanPlugin.LogTag + msg);
        }
    }

    /// <summary>
    /// 同じ警告を毎フレーム書かないための関所。**二度と出さない作りにはしない** ――
    /// 黙ると「直ったのか詰まったままなのか」が分からないので、間を空けて出し直す。
    ///
    /// **文面ごとに時刻を控える。** 直前の1つだけを覚えていた v0.12.0.0 までは、
    /// 2つの警告が交互に出ると互いに「別の文面」になり、毎秒2行ずつ出続けていた。
    /// </summary>
    internal sealed class WarnGate
    {
        private const float Interval = 60f;
        private const float DetailInterval = 10f;

        /// <summary>控えの上限。例外の文面などで際限なく増えないように。</summary>
        private const int Limit = 50;

        private readonly Dictionary<string, float> _next = new Dictionary<string, float>();

        /// <summary>いま書いてよければ true。</summary>
        internal bool Pass(string msg)
        {
            float next;
            if (_next.TryGetValue(msg, out next) && Time.unscaledTime < next) return false;
            if (_next.Count >= Limit) _next.Clear();
            _next[msg] = Time.unscaledTime + (BbLog.Detail ? DetailInterval : Interval);
            return true;
        }

        /// <summary>控えを捨てる。状況が変わったので、次は同じ文面でもすぐ書く。</summary>
        internal void Reset() { _next.Clear(); }
    }
}
