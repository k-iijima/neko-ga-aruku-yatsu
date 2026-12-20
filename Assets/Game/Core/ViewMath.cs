using System;

namespace Window.Core
{
    /// <summary>真横を向いた固定カメラで、物がどう見えるかの計算。</summary>
    public static class ViewMath
    {
        const double Deg2Rad = Math.PI / 180.0;

        /// <summary>距離 distance の所で、画面の横幅に収まる長さ。</summary>
        public static float VisibleWidth(float distance, float horizontalFovDeg)
        {
            return (float)(2.0 * distance * Math.Tan(horizontalFovDeg * 0.5 * Deg2Rad));
        }

        /// <summary>
        /// 障害物が画面の端に現れてから、忍者の所に届くまでの秒数。
        /// ninjaScreenX は忍者の位置（0 = 障害物が出てくる端の反対側、1 = 出てくる端）。
        /// </summary>
        public static float LeadTime(float distance, float horizontalFovDeg, float speedMps, float ninjaScreenX)
        {
            float width = VisibleWidth(distance, horizontalFovDeg);
            return width * (1f - ninjaScreenX) / speedMps;
        }

        /// <summary>露光時間のあいだに、距離 distance の物が画面の横幅の何割ぶん流れるか。</summary>
        public static float BlurFraction(float distance, float horizontalFovDeg, float speedMps, float shutterSeconds)
        {
            return speedMps * shutterSeconds / VisibleWidth(distance, horizontalFovDeg);
        }

        /// <summary>高さ height の点が、画面の下から何割の所に見えるか（0 = 下の端、1 = 上の端）。</summary>
        public static float ScreenY(float height, float distance, float eyeHeight, float verticalFovDeg)
        {
            double tan = (height - eyeHeight) / distance;
            return (float)(0.5 + 0.5 * tan / Math.Tan(verticalFovDeg * 0.5 * Deg2Rad));
        }

        public static float VerticalFov(float horizontalFovDeg, float aspect)
        {
            double t = Math.Tan(horizontalFovDeg * 0.5 * Deg2Rad) / aspect;
            return (float)(2.0 * Math.Atan(t) / Deg2Rad);
        }
    }
}
