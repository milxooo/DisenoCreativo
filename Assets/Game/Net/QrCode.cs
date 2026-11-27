using System;
using System.Collections.Generic;
using System.Text;

namespace RobaColores.Game.Net
{
    // Generador de codigos QR (modo byte, versiones 1 a 6, correccion de errores Media o Baja). Suficiente para una URL corta.
    // Sigue el algoritmo del estandar ISO/IEC 18004 (mismo orden de pasos que la implementacion de referencia de Nayuki, licencia MIT).
    public sealed class QrCode
    {
        public const int MaxVersion = 6;

        // Indice 0 = version 1.
        static readonly int[] EccPerBlockLow = { 7, 10, 15, 20, 26, 18 };
        static readonly int[] EccPerBlockMedium = { 10, 16, 26, 18, 24, 16 };
        static readonly int[] BlocksLow = { 1, 1, 1, 1, 1, 2 };
        static readonly int[] BlocksMedium = { 1, 1, 1, 2, 2, 4 };

        readonly bool[,] modules;       // [y, x], true = oscuro
        readonly bool[,] isFunction;

        public int Version { get; private set; }
        public int Size { get; private set; }
        public int Mask { get; private set; }
        public bool Medium { get; private set; }

        public bool GetModule(int x, int y) { return x >= 0 && y >= 0 && x < Size && y < Size && modules[y, x]; }

        // Codifica el texto con la menor version posible, prefiriendo correccion Media.
        public static QrCode Encode(string text)
        {
            var data = Encoding.UTF8.GetBytes(text);
            foreach (bool medium in new[] { true, false })
                for (int ver = 1; ver <= MaxVersion; ver++)
                    if (4 + 8 + data.Length * 8 <= NumDataCodewords(ver, medium) * 8) return new QrCode(ver, medium, data);
            throw new ArgumentException("El texto es demasiado largo para el QR (maximo " + (NumDataCodewords(MaxVersion, false) - 2) + " bytes).");
        }

        static int NumRawDataModules(int ver)
        {
            int result = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int numAlign = ver / 7 + 2;
                result -= (25 * numAlign - 10) * numAlign - 55;
            }
            return result;
        }

        static int NumDataCodewords(int ver, bool medium)
        {
            int blocks = (medium ? BlocksMedium : BlocksLow)[ver - 1];
            int ecc = (medium ? EccPerBlockMedium : EccPerBlockLow)[ver - 1];
            return NumRawDataModules(ver) / 8 - ecc * blocks;
        }

        QrCode(int version, bool medium, byte[] data)
        {
            Version = version; Medium = medium; Size = version * 4 + 17;
            modules = new bool[Size, Size];
            isFunction = new bool[Size, Size];

            DrawFunctionPatterns();
            var allCodewords = AddEccAndInterleave(MakeDataCodewords(data));
            DrawCodewords(allCodewords);

            int bestMask = 0, bestPenalty = int.MaxValue;
            for (int m = 0; m < 8; m++)
            {
                ApplyMask(m);
                DrawFormatBits(m);
                int penalty = Penalty();
                if (penalty < bestPenalty) { bestMask = m; bestPenalty = penalty; }
                ApplyMask(m);   // deshacer (XOR)
            }
            Mask = bestMask;
            ApplyMask(bestMask);
            DrawFormatBits(bestMask);
        }

        // ---------------- Datos ----------------

        byte[] MakeDataCodewords(byte[] data)
        {
            var bits = new List<bool>();
            Append(bits, 0x4, 4);                       // modo byte
            Append(bits, data.Length, 8);               // versiones 1-9: contador de 8 bits
            foreach (var b in data) Append(bits, b, 8);
            int capacityBits = NumDataCodewords(Version, Medium) * 8;
            Append(bits, 0, Math.Min(4, capacityBits - bits.Count));
            Append(bits, 0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < capacityBits; pad ^= 0xEC ^ 0x11) Append(bits, pad, 8);

            var result = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) result[i >> 3] |= (byte)(1 << (7 - (i & 7)));
            return result;
        }

        static void Append(List<bool> bits, int value, int length)
        {
            for (int i = length - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        byte[] AddEccAndInterleave(byte[] data)
        {
            int numBlocks = (Medium ? BlocksMedium : BlocksLow)[Version - 1];
            int blockEccLen = (Medium ? EccPerBlockMedium : EccPerBlockLow)[Version - 1];
            int rawCodewords = NumRawDataModules(Version) / 8;
            int numShortBlocks = numBlocks - rawCodewords % numBlocks;
            int shortBlockLen = rawCodewords / numBlocks;

            var blocks = new byte[numBlocks][];
            var divisor = ReedSolomonDivisor(blockEccLen);
            for (int i = 0, k = 0; i < numBlocks; i++)
            {
                int datLen = shortBlockLen - blockEccLen + (i < numShortBlocks ? 0 : 1);
                var dat = new byte[datLen];
                Array.Copy(data, k, dat, 0, datLen);
                k += datLen;
                var block = new byte[shortBlockLen + (i < numShortBlocks ? 0 : 1)];
                Array.Copy(dat, block, datLen);
                var ecc = ReedSolomonRemainder(dat, divisor);
                Array.Copy(ecc, 0, block, block.Length - blockEccLen, blockEccLen);
                blocks[i] = block;
            }

            var result = new byte[rawCodewords];
            int r = 0;
            for (int i = 0; i < blocks[0].Length; i++)
                for (int j = 0; j < numBlocks; j++)
                    if (i != shortBlockLen - blockEccLen || j >= numShortBlocks) result[r++] = blocks[j][i];
            return result;
        }

        // ---------------- Reed-Solomon en GF(256), polinomio 0x11D ----------------

        public static byte[] ReedSolomonDivisor(int degree)
        {
            var result = new byte[degree];
            result[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    result[j] = (byte)Multiply(result[j], root);
                    if (j + 1 < degree) result[j] ^= result[j + 1];
                }
                root = Multiply(root, 0x02);
            }
            return result;
        }

        public static byte[] ReedSolomonRemainder(byte[] data, byte[] divisor)
        {
            var result = new byte[divisor.Length];
            foreach (var b in data)
            {
                int factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (int i = 0; i < result.Length; i++) result[i] ^= (byte)Multiply(divisor[i], factor);
            }
            return result;
        }

        static int Multiply(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z;
        }

        // ---------------- Dibujo ----------------

        void SetFunction(int x, int y, bool dark)
        {
            modules[y, x] = dark;
            isFunction[y, x] = true;
        }

        void DrawFunctionPatterns()
        {
            for (int i = 0; i < Size; i++) { SetFunction(6, i, i % 2 == 0); SetFunction(i, 6, i % 2 == 0); }   // lineas de sincronia
            DrawFinder(3, 3); DrawFinder(Size - 4, 3); DrawFinder(3, Size - 4);
            var align = AlignmentPositions();
            int n = align.Length;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == n - 1) || (i == n - 1 && j == 0)) continue;   // chocan con los buscadores
                    DrawAlignment(align[i], align[j]);
                }
            DrawFormatBits(0);   // reserva el sitio; se reescribe con la mascara elegida
        }

        int[] AlignmentPositions()
        {
            if (Version == 1) return new int[0];
            int numAlign = Version / 7 + 2;
            int step = (Version * 8 + numAlign * 3 + 5) / (numAlign * 4 - 4) * 2;
            var result = new int[numAlign];
            result[0] = 6;
            for (int i = numAlign - 1, pos = Size - 7; i >= 1; i--, pos -= step) result[i] = pos;
            return result;
        }

        void DrawFinder(int cx, int cy)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    int x = cx + dx, y = cy + dy;
                    if (x >= 0 && x < Size && y >= 0 && y < Size) SetFunction(x, y, dist != 2 && dist != 4);
                }
        }

        void DrawAlignment(int cx, int cy)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++) SetFunction(cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        // Los 15 bits de formato (nivel de correccion + mascara) con su codigo BCH.
        public static int FormatBits(bool medium, int mask)
        {
            int data = ((medium ? 0 : 1) << 3) | mask;   // L = 01, M = 00
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            return ((data << 10) | rem) ^ 0x5412;
        }

        void DrawFormatBits(int mask)
        {
            int bits = FormatBits(Medium, mask);
            for (int i = 0; i <= 5; i++) SetFunction(8, i, Bit(bits, i));
            SetFunction(8, 7, Bit(bits, 6));
            SetFunction(8, 8, Bit(bits, 7));
            SetFunction(7, 8, Bit(bits, 8));
            for (int i = 9; i < 15; i++) SetFunction(14 - i, 8, Bit(bits, i));
            for (int i = 0; i < 8; i++) SetFunction(Size - 1 - i, 8, Bit(bits, i));
            for (int i = 8; i < 15; i++) SetFunction(8, Size - 15 + i, Bit(bits, i));
            SetFunction(8, Size - 8, true);   // modulo siempre oscuro
        }

        static bool Bit(int value, int i) { return ((value >> i) & 1) != 0; }

        void DrawCodewords(byte[] data)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < Size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? Size - 1 - vert : vert;
                        if (!isFunction[y, x] && i < data.Length * 8)
                        {
                            modules[y, x] = Bit(data[i >> 3], 7 - (i & 7));
                            i++;
                        }
                    }
            }
        }

        void ApplyMask(int mask)
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = x * y % 2 + x * y % 3 == 0; break;
                        case 6: invert = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (invert && !isFunction[y, x]) modules[y, x] = !modules[y, x];
                }
        }

        // Penalizacion simplificada (rachas largas, bloques 2x2 y equilibrio de colores) para elegir la mascara.
        int Penalty()
        {
            int result = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < Size; a++)
                {
                    int run = 1;
                    for (int b = 1; b < Size; b++)
                    {
                        bool same = pass == 0 ? modules[a, b] == modules[a, b - 1] : modules[b, a] == modules[b - 1, a];
                        if (same) { run++; if (run == 5) result += 3; else if (run > 5) result++; }
                        else run = 1;
                    }
                }
            for (int y = 0; y < Size - 1; y++)
                for (int x = 0; x < Size - 1; x++)
                    if (modules[y, x] == modules[y, x + 1] && modules[y, x] == modules[y + 1, x] && modules[y, x] == modules[y + 1, x + 1]) result += 3;
            int dark = 0;
            foreach (bool m in modules) if (m) dark++;
            int total = Size * Size;
            int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            return result + k * 10;
        }
    }
}
