using System;
using System.Runtime.InteropServices;
using KKAPI.Utilities;
using UnityEngine;
using static HS2_BachiBittan.Localize;

namespace HS2_BachiBittan
{
    /// <summary>
    /// 座標を動かすゲージの絵(仕様書 3.3 の「くさび」)。素材は isimodaman 作の `Assets/gauge.png`
    /// (240x24。灰色の枠の中に、右ほど高い白い棒が7段)。
    ///
    /// **押した段が速さを決める。** 感度を別のつまみに分けず、ドラッグを始める1回の押し下げで
    /// 「どの軸を」「どれくらいの速さで」を同時に決める(Studio Map Editor と同じ考え方)。
    /// </summary>
    internal static class GaugeArt
    {
        internal const int Width = 240;
        internal const int Height = 24;
        internal const int Steps = 7;

        // 棒の左右の端(px)。**素材を実測した値。** 絵を描き直したらここも合わせる
        private static readonly int[] BarLeft  = {  6, 36,  71, 105, 135, 170, 204 };
        private static readonly int[] BarRight = { 33, 67, 101, 132, 166, 200, 233 };

        // 色を重ねる範囲。**枠に掛からないところだけ** ―― 掛かると枠まで染まる
        private const int InnerLeft = 4;
        private const int InnerTop = 4;
        private const int InnerBottom = 20;

        private const float DisabledAlpha = 0.35f;

        private static Texture2D _tex;
        private static bool _failed;

        /// <summary>
        /// 素材。**消されていたら読み直す**(他のプラグインがテクスチャを片付けた実例がある。
        /// CLAUDE.md §8)。読めないときは null ―― 絵が無くても操作はできるようにしておく。
        /// </summary>
        private static Texture2D Texture
        {
            get
            {
                if (_tex != null || _failed) return _tex;
                try
                {
                    byte[] png = ResourceUtils.GetEmbeddedResource("Assets.gauge.png", typeof(GaugeArt).Assembly);
                    _tex = png.LoadTexture();
                    _tex.hideFlags = HideFlags.HideAndDontSave;
                    _tex.wrapMode = TextureWrapMode.Clamp;
                }
                catch (Exception ex)
                {
                    _failed = true;
                    BbLog.Warn(LC("ゲージの絵を読めなかった: ") + ex.Message);
                }
                return _tex;
            }
        }

        internal static void Release()
        {
            if (_tex != null) UnityEngine.Object.Destroy(_tex);
            _tex = null;
        }

        /// <summary>左端からの距離(px)が何段目か(0〜6)。**棒の間はその真ん中で分ける**ので、隙間は無い。</summary>
        internal static int StepAt(float x)
        {
            for (int i = 0; i < Steps - 1; i++)
                if (x < (BarRight[i] + BarLeft[i + 1]) * 0.5f) return i;
            return Steps - 1;
        }

        /// <summary>ゲージを描く。左から <paramref name="lit"/> 段ぶんを <paramref name="color"/> で光らせる。</summary>
        internal static void Draw(Rect r, int lit, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;

            Texture2D tex = Texture;
            // **`GUI.enabled` は絵には効かない**ので、薄くするのは自分でやる
            float alpha = GUI.enabled ? 1f : DisabledAlpha;
            Color saved = GUI.color;

            GUI.color = new Color(1f, 1f, 1f, alpha);
            if (tex == null) GUI.Box(r, GUIContent.none);
            else
            {
                GUI.DrawTexture(r, tex);
                if (lit > 0)
                {
                    float right = BarRight[Mathf.Min(lit, Steps) - 1] + 2f;
                    Rect part = new Rect(r.x + InnerLeft, r.y + InnerTop, right - InnerLeft, InnerBottom - InnerTop);
                    // テクスチャの縦は下が 0
                    Rect uv = new Rect(InnerLeft / (float)Width, 1f - InnerBottom / (float)Height,
                                       part.width / Width, part.height / Height);
                    GUI.color = new Color(color.r, color.g, color.b, alpha);
                    GUI.DrawTextureWithTexCoords(part, tex, uv);
                }
            }
            GUI.color = saved;
        }
    }

    /// <summary>
    /// ゲージのドラッグ1回ぶん。**カーソルの位置ではなく、マウスの移動量で測る** ――
    /// 位置の差で測ると、カーソルが画面の端に着いたところで止まる。
    /// 毎フレーム「押した位置からの差」を取り、取ったらカーソルを押した位置へ戻す。
    ///
    /// **ボタンが押されているかは Windows に直接聞く。** パネルの上では KKAPI の
    /// `EatInputInRect` が `Input.ResetInputAxes()` を呼ぶので、`Input.GetMouseButton` は
    /// 押していても false になり、押した直後にドラッグが終わってしまう。
    ///
    /// どちらも Studio Map Editor(`TransformPad.cs`)で実際に踏んで直した作り。
    /// </summary>
    internal class GaugeDrag
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Point { public int X, Y; }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);

        private static bool LeftButtonDown { get { return IsDown(0x01); } }

        /// <summary>左・右・中のどれかが、いま実際に押されているか。</summary>
        internal static bool AnyButtonDown { get { return IsDown(0x01) || IsDown(0x02) || IsDown(0x04); } }

        private static bool IsDown(int vKey) { return (GetAsyncKeyState(vKey) & 0x8000) != 0; }

        private Vector2 _anchorUnity;   // 押した位置(Unity の画面座標)
        private Point _anchorDesk;      // 同じ位置(デスクトップの座標)
        private float _speed;
        private float _value;           // **丸める前の値。** 丸めた値から足すと、細かい動きが消える
        private float _min;
        private float _max;

        internal bool Active { get; private set; }

        /// <summary>動かしている欄の名前。</summary>
        internal string Id { get; private set; }

        /// <summary>押した段(0〜6)。</summary>
        internal int Step { get; private set; }

        internal void Begin(string id, int step, float speed, float value, float min, float max)
        {
            Id = id;
            Step = step;
            _speed = speed;
            _value = value;
            _min = min;
            _max = max;
            _anchorUnity = Input.mousePosition;
            GetCursorPos(out _anchorDesk);
            Cursor.visible = false;
            Active = true;
        }

        internal void End()
        {
            if (!Active) return;
            Active = false;
            Cursor.visible = true;
        }

        /// <summary>1フレームぶん。値が動いたら true。**離していたらここで終わる。**</summary>
        internal bool Tick(out float value)
        {
            value = _value;
            if (!Active) return false;
            if (!LeftButtonDown) { End(); return false; }

            Vector2 d = (Vector2)Input.mousePosition - _anchorUnity;
            Input.ResetInputAxes();   // カメラへ渡さない
            if (d.sqrMagnitude <= 0f) return false;

            SetCursorPos(_anchorDesk.X, _anchorDesk.Y);
            if (d.x == 0f) return false;

            // **範囲で止めた値を持つ。** 行き過ぎたぶんを溜めると、戻しても動かない区間ができる
            _value = Mathf.Clamp(_value + d.x * _speed, _min, _max);
            value = _value;
            return true;
        }
    }
}
