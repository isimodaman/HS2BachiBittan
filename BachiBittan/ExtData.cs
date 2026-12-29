using System;
using System.Collections.Generic;
using System.Reflection;
using KKAPI.Chara;
using static HS2_BachiBittan.Localize;

namespace HS2_BachiBittan
{
    /// <summary>
    /// ESF(ExtensibleSaveFormat)の拡張データを、**型を参照せずに**読み書きする(仕様書 7章)。
    ///
    /// **なぜリフレクションか。** `CharaCustomFunctionController.SetExtendedData` の引数は
    /// `ExtensibleSaveFormat.PluginData` で、**呼ぶコードを書いた瞬間に ESF への参照が要る**。
    /// ESF は NuGet(IllusionLibs)に無く、ゲームの `BepInEx\Plugins\HS2_BepisPlugins\` にある
    /// BepisPlugins(GPL)の一部なので、`lib\` へ置いてリポジトリに入れたくない。
    /// `MakerEntry` が `UnityEngine.UI` を避けたのと同じ手(CLAUDE.md §6)。
    ///
    /// `PluginData` は `int version` と `Dictionary&lt;string, object&gt; data` の2フィールドだけ
    /// (2026-12-27 に逆コンパイルで確認)。触る面はごく狭い。
    ///
    /// **なぜ枠ごとではなくキャラ単位(ChaFile)か。** 枠ごとの `SetAccessoryExtData` が書くのは
    /// `ChaControl.nowCoordinate.accessory.parts[枠]` だが、**カードに書き出されるのは
    /// `chaFile.coordinate`** ―― この2つは別インスタンス(`ChaControl.cs:220, 2240`)で、
    /// 同期は `AssignCoordinate()` のバイト列コピーだけ。その呼び出し元はアクセのコピー窓
    /// (`CvsA_Copy`)とコーデ読み込み(`CvsC_ClothesLoad`)などに限られ、**キャラの保存では
    /// 呼ばれない**(2026-12-27 に逆コンパイルと実機ログで確定)。だから枠へ書いた面は
    /// カードに残らなかった。`SetExtendedData` が書く `ChaFileControl` は `ChaControl.chaFile`
    /// そのものなので、カードへ確実に届く。
    ///
    /// **安くない。** ESF は patcher が足した `byte[]` を読むたびに MessagePack で展開する。
    /// **毎フレーム呼ばないこと** ―― 読むのはキャラの読み込みのときだけ、書くのは保存のときだけ。
    /// </summary>
    internal static class ExtData
    {
        private static bool _resolved;
        private static bool _failed;

        private static Type _dataType;
        private static FieldInfo _fVersion;
        private static FieldInfo _fData;
        private static MethodInfo _mGet;
        private static MethodInfo _mSet;

        /// <summary>
        /// 口が揃っているか。**揃わなくても追従は動く** ―― 保存だけを諦める。
        /// ESF が入っていない環境は依存で弾かれるので、ここが false になるのは版違いのとき。
        /// </summary>
        internal static bool Available { get { Resolve(); return !_failed; } }

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            try
            {
                Type ctrl = typeof(CharaCustomFunctionController);

                // **引数なしの `GetExtendedData()` を名指しで取る。** bool を取る多重定義があるので
                // 名前だけでは曖昧になる。引数なしの版はキャラメイクで
                // `MakerAPI.LastLoadedChaFile`(読み込み中のカード)を見てくれる ―― これが定石
                _mGet = ctrl.GetMethod("GetExtendedData",
                                       BindingFlags.Instance | BindingFlags.Public,
                                       null, Type.EmptyTypes, null);
                _mSet = ctrl.GetMethod("SetExtendedData", BindingFlags.Instance | BindingFlags.Public);
                if (_mGet == null || _mSet == null)
                    throw new MissingMethodException("Get/SetExtendedData");

                // **型は戻り値から取る。** アセンブリ名("HS2_ExtensibleSaveFormat")を書くと、
                // 名前が変わったときに黙って壊れる
                _dataType = _mGet.ReturnType;
                _fVersion = _dataType.GetField("version");
                _fData    = _dataType.GetField("data");
                if (_fVersion == null || _fData == null)
                    throw new MissingFieldException(_dataType.FullName + ".version/.data");
            }
            catch (Exception ex)
            {
                _failed = true;
                BbLog.Warn(LC("カードへの保存が使えない(ExtensibleSaveFormat の版違いの可能性)。面への追従は動く: ") + ex.Message);
            }
        }

        /// <summary>
        /// キャラの拡張データを読む。無ければ null。<paramref name="version"/> は書式の版数。
        /// </summary>
        internal static Dictionary<string, object> Read(CharaCustomFunctionController ctrl, out int version)
        {
            version = 0;
            Resolve();
            if (_failed || ctrl == null) return null;
            try
            {
                object pd = _mGet.Invoke(ctrl, null);
                if (pd == null) return null;
                version = (int)_fVersion.GetValue(pd);
                return _fData.GetValue(pd) as Dictionary<string, object>;
            }
            catch (Exception ex)
            {
                BbLog.Warn(LC("カードの設定を読めなかった: ") + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// キャラの拡張データを書く。**<paramref name="data"/> に null を渡すとこちらの項目を消す**
        /// (`ExtendedSave.SetExtendedDataById` が `Remove` する)。
        /// </summary>
        internal static bool Write(CharaCustomFunctionController ctrl, int version,
                                   Dictionary<string, object> data)
        {
            Resolve();
            if (_failed || ctrl == null) return false;
            try
            {
                object pd = null;
                if (data != null)
                {
                    pd = Activator.CreateInstance(_dataType);
                    _fVersion.SetValue(pd, version);
                    _fData.SetValue(pd, data);
                }
                _mSet.Invoke(ctrl, new object[] { pd });
                return true;
            }
            catch (Exception ex)
            {
                BbLog.Warn(LC("カードへ設定を書けなかった: ") + ex.Message);
                return false;
            }
        }
    }
}
