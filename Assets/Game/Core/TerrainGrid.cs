using System;

namespace Window.Core
{
    /// <summary>
    /// 当たり判定の升目。ネコが動く縦の面（横位置 x と高さ y）のうち、どこが固いか。
    /// 景色の粒から作る（tools/splat_terrain.py）。掘れば固さも消える。
    /// </summary>
    public sealed class TerrainGrid
    {
        public int Cols { get; }
        public int Rows { get; }
        public float OriginX { get; }
        public float OriginY { get; }
        public float Cell { get; }

        readonly byte[] _cells;   // 行は下から上

        public TerrainGrid(int cols, int rows, float originX, float originY, float cell, byte[] cells)
        {
            if (cells.Length != cols * rows) throw new ArgumentException("升目の数が合わない");
            Cols = cols;
            Rows = rows;
            OriginX = originX;
            OriginY = originY;
            Cell = cell;
            _cells = cells;
        }

        /// <summary>tools/splat_terrain.py が書いたファイルを読む。</summary>
        public static TerrainGrid FromBytes(byte[] raw)
        {
            if (raw.Length < 24 || raw[0] != 'W' || raw[1] != 'T' || raw[2] != 'E' || raw[3] != 'R')
                throw new InvalidOperationException("当たり判定のファイルではない");
            int cols = BitConverter.ToInt32(raw, 4), rows = BitConverter.ToInt32(raw, 8);
            var cells = new byte[cols * rows];
            Buffer.BlockCopy(raw, 24, cells, 0, cells.Length);
            return new TerrainGrid(cols, rows, BitConverter.ToSingle(raw, 12), BitConverter.ToSingle(raw, 16),
                BitConverter.ToSingle(raw, 20), cells);
        }

        /// <summary>升目の外は、横は端の形が続き、下は固く、上は空いているものとする。</summary>
        public bool Solid(float x, float y)
        {
            int row = (int)Math.Floor((y - OriginY) / Cell);
            if (row < 0) return true;
            if (row >= Rows) return false;
            int col = Math.Min(Cols - 1, Math.Max(0, (int)Math.Floor((x - OriginX) / Cell)));
            return _cells[row * Cols + col] != 0;
        }

        /// <summary>四角の中に固い升目が1つでもあるか。</summary>
        public bool SolidBox(float minX, float minY, float maxX, float maxY)
        {
            int c0 = Col(minX), c1 = Col(maxX - 1e-4f);
            int r0 = (int)Math.Floor((minY - OriginY) / Cell), r1 = (int)Math.Floor((maxY - 1e-4f - OriginY) / Cell);
            if (r0 < 0) return true;
            for (int r = r0; r <= Math.Min(r1, Rows - 1); r++)
                for (int c = c0; c <= c1; c++)
                    if (_cells[r * Cols + c] != 0) return true;
            return false;
        }

        /// <summary>x の位置で、高さ y 以下にあるいちばん上の固い面の高さ。</summary>
        public float GroundBelow(float x, float y)
        {
            int col = Col(x);
            int row = Math.Min(Rows - 1, (int)Math.Floor((y - OriginY) / Cell));
            for (; row >= 0; row--)
                if (_cells[row * Cols + col] != 0) return OriginY + (row + 1) * Cell;
            return OriginY;
        }

        /// <summary>四角の中を掘る。固さが消えた升目の数を返す。</summary>
        public int Dig(float minX, float minY, float maxX, float maxY)
        {
            int dug = 0;
            // 升目の境目ちょうどを指定したときに、計算の誤差で隣の升目まで掘らないよう、少し内側で数える
            int r0 = Math.Max(0, (int)Math.Floor((minY + 1e-4f - OriginY) / Cell));
            int r1 = Math.Min(Rows - 1, (int)Math.Floor((maxY - 1e-4f - OriginY) / Cell));
            for (int r = r0; r <= r1; r++)
            {
                for (int c = Col(minX + 1e-4f); c <= Col(maxX - 1e-4f); c++)
                {
                    if (_cells[r * Cols + c] == 0) continue;
                    _cells[r * Cols + c] = 0;
                    dug++;
                }
            }
            return dug;
        }

        int Col(float x) => Math.Min(Cols - 1, Math.Max(0, (int)Math.Floor((x - OriginX) / Cell)));
    }
}
