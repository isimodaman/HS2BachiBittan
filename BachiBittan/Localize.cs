using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using UnityEngine;

namespace HS2_BachiBittan
{
    /// <summary>
    /// 表示の言語。**足すときは、ここに1行と、XML に同じ名前の localize を1つ。**
    /// 値の名前がそのまま XML の `language` 属性と突き合わされる。
    /// </summary>
    internal enum UiLanguage
    {
        Auto,       // OS が日本語なら日本語、それ以外は英語
        Japanese,   // 原文。XML は引かない
        English,
    }

    /// <summary>
    /// 画面と警告の文字の訳(CLAUDE.md §6)。**日本語の原文がそのまま見出しになる。**
    /// 訳は DLL の隣の `HS2_BachiBittan.xml` から引き、無ければ原文を出す ―― 訳が欠けても壊れない。
    ///
    /// **通すのは利用者が読むもの**(画面・Config・ログの警告)。調査用の行(`BbLog.Info`)は日本語のまま。
    /// 訳そのものの不具合を知らせる警告だけは、訳せないので英語で直に書く。
    /// </summary>
    internal static class Localize
    {
        private static readonly Dictionary<UiLanguage, Dictionary<string, string>> _tables =
            new Dictionary<UiLanguage, Dictionary<string, string>>();

        /// <summary>いまの言語の訳。**日本語のときと、訳が読めないときは null**(原文を出す)。</summary>
        private static Dictionary<string, string> _table;

        /// <summary>訳が無いと知らせた見出し。毎フレーム引くので、1つにつき1回だけ書く。</summary>
        private static readonly HashSet<string> _missing = new HashSet<string>();

        /// <summary>
        /// 言語を切り替えるたびに増える。**寸法を測って控えている側は、これが変わったら測り直す。**
        /// </summary>
        internal static int Revision { get; private set; }

        /// <summary>原文に対する訳。訳が無ければ原文をそのまま返す。</summary>
        internal static string LC(string japanese)
        {
            if (_table == null) return japanese;

            string translated;
            if (_table.TryGetValue(japanese, out translated)) return translated;

            if (_missing.Add(japanese))
                BbLog.Warn("No translation, showing the Japanese text: " + japanese);
            return japanese;
        }

        /// <summary>
        /// 訳を読む。**Awake で一度だけ、Config.Bind より前に呼ぶ**(Config の説明文も訳を通すため)。
        /// 読めなくても原文で動くので、例外は外へ出さない。
        /// </summary>
        internal static void Load()
        {
            string path = null;
            try
            {
                path = Path.ChangeExtension(typeof(Localize).Assembly.Location, ".xml");
                XmlDocument xml = new XmlDocument();
                xml.Load(path);

                foreach (XmlNode localize in xml.SelectNodes("/HS2_BachiBittan/localize"))
                {
                    UiLanguage lang;
                    string name = Attribute(localize, "language");
                    if (name == null || !Enum.IsDefined(typeof(UiLanguage), name))
                    {
                        BbLog.Warn("Unknown language in the translation file: " + (name ?? "(no language attribute)"));
                        continue;
                    }
                    lang = (UiLanguage)Enum.Parse(typeof(UiLanguage), name);

                    Dictionary<string, string> table = new Dictionary<string, string>();
                    foreach (XmlNode replace in localize.SelectNodes("replace"))
                    {
                        string target = Attribute(replace, "target");
                        string value = Attribute(replace, "value");
                        if (target != null && value != null) table[target] = value;
                    }
                    _tables[lang] = table;
                }
            }
            catch (Exception ex)
            {
                BbLog.Warn("Could not read the translation file; the UI stays in Japanese: "
                           + (path ?? "(unknown path)") + " / " + ex.Message);
            }
        }

        /// <summary>言語を切り替える。</summary>
        internal static void Apply(UiLanguage language)
        {
            if (language == UiLanguage.Auto)
                language = Application.systemLanguage == SystemLanguage.Japanese
                    ? UiLanguage.Japanese : UiLanguage.English;

            _table = null;
            // **日本語は原文そのもの。** 表が無いのが正しいので、知らせない
            if (language != UiLanguage.Japanese && !_tables.TryGetValue(language, out _table))
                BbLog.Warn("No translation table for " + language + "; the UI stays in Japanese");

            _missing.Clear();
            Revision++;
        }

        private static string Attribute(XmlNode node, string name)
        {
            XmlAttribute a = node.Attributes != null ? node.Attributes[name] : null;
            return a != null ? a.Value : null;
        }
    }
}
