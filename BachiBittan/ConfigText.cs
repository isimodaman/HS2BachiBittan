using System.Collections.Generic;
using BepInEx.Configuration;

namespace HS2_BachiBittan
{
    /// <summary>
    /// ConfigurationManager に渡す表示の指定。**型の名前とフィールドの名前で見つけられる**ので、
    /// 向こうの DLL は参照しない(`SettingEntryBase.SetFromAttributes` が型名とフィールド名で写し取る。
    /// 逆コンパイルで確認)。入っていない環境では、ただ使われないだけ。
    /// </summary>
    internal sealed class ConfigurationManagerAttributes
    {
        public string Category;
        public string DispName;
        public string Description;
        public int? Order;
    }

    /// <summary>
    /// Config の項目を作り、**画面に出す名前だけ**を訳す。
    ///
    /// **cfg の見出しと項目名は英語で固定する。** cfg の中では、それが設定を見分ける名前そのもの。
    /// 言語に合わせて変えると、切り替えるたびに別の項目になり、設定が既定値へ戻る。
    ///
    /// ConfigurationManager は画面を開くたびに表示名を読み直すので、
    /// 言語を変えたら <see cref="Refresh"/> で中身を差し替えておけば、次に開いたとき変わる。
    /// </summary>
    internal sealed class ConfigText
    {
        private sealed class Item
        {
            internal ConfigurationManagerAttributes Attributes;
            internal string Category, Name, Description;   // どれも日本語の原文
        }

        private readonly ConfigFile _config;
        private readonly List<Item> _items = new List<Item>();

        internal ConfigText(ConfigFile config) { _config = config; }

        /// <param name="section">cfg の見出し(固定)</param>
        /// <param name="key">cfg の項目名(固定)</param>
        /// <param name="category">画面の見出し(日本語の原文)</param>
        /// <param name="name">画面の項目名(日本語の原文)</param>
        internal ConfigEntry<T> Bind<T>(string section, string key, T defaultValue,
                                        string category, string name, string description,
                                        AcceptableValueBase range = null)
        {
            Item item = new Item
            {
                // **並びは作った順に固定する。** 任せると名前順なので、言語を変えるたびに並びも変わる
                Attributes = new ConfigurationManagerAttributes { Order = -_items.Count },
                Category = category, Name = name, Description = description,
            };
            _items.Add(item);
            Translate(item);

            // 渡した説明は cfg のコメントになる。そちらは起動したときの言語で書かれる
            return _config.Bind(section, key, defaultValue,
                                new ConfigDescription(item.Attributes.Description, range, item.Attributes));
        }

        /// <summary>言語を変えたあとに呼ぶ。</summary>
        internal void Refresh()
        {
            foreach (Item item in _items) Translate(item);
        }

        private static void Translate(Item item)
        {
            item.Attributes.Category    = Localize.LC(item.Category);
            item.Attributes.DispName    = Localize.LC(item.Name);
            item.Attributes.Description = Localize.LC(item.Description);
        }
    }
}
