using System;
using System.Reflection;
using KKAPI.Maker;
using KKAPI.Maker.UI;
using UnityEngine.Events;

namespace HS2_BachiBittan
{
    /// <summary>
    /// キャラメイクのアクセサリー画面「Mods」タブへの入口(仕様書 3.0)。
    ///
    /// **ホットキーは作らない**(CLAUDE.md §14 A5)。入口はこのボタン1つだけ。
    /// BepInEx のプラグインは互いのキー監視を知らないので、同じキーを見ていれば両方が反応する。
    ///
    /// `MakerAPI.AddAccessoryWindowControl` は Material Editor や AAC の Advanced Parent と
    /// 同じ場所にコントロールを足す口(HS2API.xml で確認)。
    /// </summary>
    internal static class MakerEntry
    {
        private static MakerButton _button;

        internal static void Register()
        {
            // 型名を書かずに済ませる(HS2API の版によって型名が動くため)
            MakerAPI.RegisterCustomSubCategories += (sender, e) =>
            {
                try
                {
                    _button = MakerAPI.AddAccessoryWindowControl(
                        new MakerButton(Localize.LC("バチビッタン"), null, BachiBittanPlugin.Instance));
                    AddClickListener(_button, BachiBittanPanel.Toggle);
                }
                catch (Exception ex)
                {
                    BbLog.Warn(Localize.LC("「Mods」タブにボタンを足せなかった: ") + ex.Message);
                }
            };

            // **カードからの読み直しはここでしない。** 割り当てはキャラ単位で持つようになり
            // (7章)、読むのは `OnReload` の一度だけになった。`ReloadCustomInterface` や
            // 枠の選び直しで読み直すと、**作業中の割り当てが「カードを読み込んだ時点」へ
            // 巻き戻る** ―― `GetExtendedData()` が見るのは `MakerAPI.LastLoadedChaFile` で、
            // こちらが足した分はそこに入っていないため。
            //
            // **アクセのコピーもここでは受けない。** `CopyHook` がバニラの処理を直接挟み、
            // 座標だけをコピー先へ写す(3.4)。知らせる口(`AccessoriesApi.AccessoryTransferred`)も
            // 在るが、左右反転かどうかが分からないので使わない。

            MakerAPI.MakerExiting += (sender, e) =>
            {
                _button = null;
                BachiBittanPanel.Hide();
                // **表示モードはキャラメイクを抜けたら必ず切る**(4.3)。
                // 本編へ持ち越すと、人が触っていないのに服の見え方が変わる
                ClothesStateHook.Off();
                // **追従の器は捨てるが、記録は捨てない。** 記録はキャラが持つようになった(7章)ので、
                // ここで捨てると、キャラメイクを出入りするたびに割り当てが消える
                if (BachiBittanPlugin.Follower != null) BachiBittanPlugin.Follower.ResetAll();
            };
        }

        /// <summary>
        /// ボタンの OnClick にリスナーを足す。
        ///
        /// **リフレクションで触る理由。** `MakerButton.OnClick` の型は
        /// `UnityEngine.UI.Button.ButtonClickedEvent` で、**書いた瞬間に UnityEngine.UI.dll への
        /// 参照が要る**。これは IllusionLibs に NuGet パッケージが無く
        /// (`IllusionLibs.HoneySelect2.UnityEngine.UI` は存在しない。2026-12-26 に確認)、
        /// ゲームフォルダへ HintPath を張ると自分の環境でしかビルドできなくなる(CLAUDE.md §6)。
        /// `AddListener(UnityAction)` は基底の `UnityEvent` のものなので、名前で呼べば足りる。
        /// </summary>
        private static void AddClickListener(MakerButton button, UnityAction action)
        {
            PropertyInfo prop = typeof(MakerButton).GetProperty("OnClick");
            if (prop == null) throw new MissingMemberException("MakerButton.OnClick");

            object ev = prop.GetValue(button, null);
            if (ev == null) throw new NullReferenceException("MakerButton.OnClick が null");

            MethodInfo add = ev.GetType().GetMethod("AddListener", new[] { typeof(UnityAction) });
            if (add == null) throw new MissingMethodException("AddListener(UnityAction)");

            add.Invoke(ev, new object[] { action });
        }
    }
}
