namespace Window.Core
{
    /// <summary>
    /// 景色の寸法の表。単位はメートル。
    /// 「要照合」は記憶している規格の代表値で、資料や参考画像とまだ突き合わせていない。
    /// </summary>
    public static class RoadSpec
    {
        // 見る側
        public const float EyeHeight = 1.2f;            // 仮: 乗用車の助手席の目の高さ
        public const float EyeToLaneEdge = 1.35f;       // 仮: 車線3.5、目は車の中心から0.4左
        public const float HorizontalFovDeg = 69f;      // スマホの広角カメラ（26mm相当）の動画
        public const float SpeedKmh = 80f;              // 仮

        // 路面（道路構造令 第1種第2級。要照合）
        public const float LaneWidth = 3.5f;
        public const float EdgeLineWidth = 0.2f;
        public const float ShoulderWidth = 2.5f;

        // 壁高欄（要照合）
        public const float ParapetHeight = 1.1f;
        public const float ParapetTopWidth = 0.25f;
        public const float ParapetBaseWidth = 0.45f;
        public const float JointSpacing = 10f;

        // 壁の上と外に立つ物（要照合）
        public const float DelineatorSpacing = 50f;
        public const float DelineatorHeight = 0.3f;
        public const float DelineatorDiscDiameter = 0.1f;
        public const float LightPoleSpacing = 50f;
        public const float LightPoleHeight = 12f;
        public const float LightPoleBaseDiameter = 0.2f;
        public const float LightPoleTopDiameter = 0.1f;

        // 高架（仮）
        public const float ViaductHeight = 10f;

        /// <summary>同じ景色がくり返す長さ。上の間隔の公倍数にする。</summary>
        public const float SegmentLength = 50f;

        public static float ParapetBaseDistance => EyeToLaneEdge + ShoulderWidth;
        public static float SpeedMps => SpeedKmh / 3.6f;
    }
}
