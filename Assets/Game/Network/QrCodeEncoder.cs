using System;
using System.Collections.Generic;
using System.Text;

namespace RobaColores.Game.Network
{
    // Codificador QR autocontenido: byte mode (UTF-8), correccion ECC nivel L y version >= 2.
    // Devuelve true = modulo negro, false = blanco, con zona tranquila alrededor.
    public static class QrCodeEncoder
    {
        const int MinVersion = 2;      // versiones pequenas suficientes para una URL LAN
        const int MaxVersion = 40;
        const int EccL = 0;            // indice de la tabla de nivel L (format bits = 1)

        // Tablas del nivel L: codigos de correccion por bloque y numero de bloques.
        static readonly int[] EccCodewordsPerBlockL = new int[]
        {
            -1,
            7, 10, 15, 20, 26, 18, 20, 24, 30, 18,
            20, 24, 26, 30, 22, 24, 28, 30, 28, 28,
            28, 28, 30, 30, 26, 28, 30, 30, 30, 30,
            30, 30, 30, 30, 30, 30, 30, 30, 30, 30
        };

        static readonly int[] NumErrorCorrectionBlocksL = new int[]
        {
            -1,
            1, 1, 1, 1, 1, 2, 2, 2, 2, 4,
            4, 4, 4, 4, 6, 6, 6, 6, 7, 8,
            8, 9, 9, 10, 12, 12, 12, 13, 14, 15,
            16, 17, 18, 19, 19, 20, 21, 22, 24, 25
        };

        public static bool[,] Encode(string text, int quietZone = 4)
        {
            if (text == null) throw new ArgumentNullException("text");
            if (quietZone < 0) quietZone = 0;

            byte[] bytes = Encoding.UTF8.GetBytes(text);
            int version = ChooseVersion(bytes.Length);
            int size = version * 4 + 17;

            bool[][] modules = new bool[size][];
            bool[][] isFunction = new bool[size][];
            for (int i = 0; i < size; i++)
            {
                modules[i] = new bool[size];
                isFunction[i] = new bool[size];
            }

            // Patrones fijos (finders, timing, alignment, formato/version).
            DrawFunctionPatterns(modules, isFunction, version);

            // Datos + Reed-Solomon + entrelazado.
            byte[] data = CreateDataCodewords(bytes, version);
            byte[] allCodewords = AddEccAndInterleave(data, version);
            DrawCodewords(modules, isFunction, allCodewords);

            // Prueba las 8 mascaras y se queda con la de menor penalizacion.
            int bestMask = 0;
            int minPenalty = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                DrawFormatBits(modules, isFunction, mask, version);
                ApplyMask(modules, isFunction, mask);
                int penalty = GetPenaltyScore(modules);
                if (penalty < minPenalty) { minPenalty = penalty; bestMask = mask; }
                ApplyMask(modules, isFunction, mask); // deshacer para probar la siguiente
            }
            DrawFormatBits(modules, isFunction, bestMask, version);
            ApplyMask(modules, isFunction, bestMask);

            // Copia al resultado con zona tranquila (siempre blanca).
            bool[,] result = new bool[size + quietZone * 2, size + quietZone * 2];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    result[y + quietZone, x + quietZone] = modules[y][x];
            return result;
        }

        // ---------- seleccion de version y datos ----------

        static int ChooseVersion(int byteCount)
        {
            for (int ver = MinVersion; ver <= MaxVersion; ver++)
            {
                int countBits = ver <= 9 ? 8 : 16;
                if (byteCount >= (1 << countBits)) continue;
                int capacityBits = GetNumDataCodewords(ver) * 8;
                int neededBits = 4 + countBits + byteCount * 8; // modo + longitud + datos
                if (neededBits <= capacityBits) return ver;
            }
            throw new ArgumentException("El texto es demasiado largo para un QR.");
        }

        static int GetNumRawDataModules(int ver)
        {
            int result = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int numAlign = ver / 7 + 2;
                result -= (25 * numAlign - 10) * numAlign - 55;
                if (ver >= 7) result -= 36; // informacion de version
            }
            return result;
        }

        static int GetNumDataCodewords(int ver)
        {
            return GetNumRawDataModules(ver) / 8
                - EccCodewordsPerBlockL[ver] * NumErrorCorrectionBlocksL[ver];
        }

        static byte[] CreateDataCodewords(byte[] bytes, int ver)
        {
            int capacityBits = GetNumDataCodewords(ver) * 8;
            List<int> bits = new List<int>(capacityBits);
            AppendBits(bits, 4, 0x4); // byte mode = 0100
            AppendBits(bits, ver <= 9 ? 8 : 16, bytes.Length);
            for (int i = 0; i < bytes.Length; i++) AppendBits(bits, 8, bytes[i]);

            // Terminador, alineacion a byte y palabras de relleno alternadas EC/11.
            AppendBits(bits, Math.Min(4, capacityBits - bits.Count), 0);
            AppendBits(bits, (8 - bits.Count % 8) % 8, 0);
            byte pad = 0xEC;
            while (bits.Count < capacityBits)
            {
                AppendBits(bits, 8, pad);
                pad = (byte)(pad ^ 0xFD); // 0xEC -> 0x11 -> 0xEC ...
            }

            byte[] result = new byte[capacityBits / 8];
            for (int i = 0; i < result.Length; i++)
            {
                int value = 0;
                for (int j = 0; j < 8; j++) value = (value << 1) | bits[i * 8 + j];
                result[i] = (byte)value;
            }
            return result;
        }

        static void AppendBits(List<int> bits, int length, int value)
        {
            for (int i = length - 1; i >= 0; i--) bits.Add((int)((uint)value >> i) & 1);
        }

        // ---------- Reed-Solomon sobre GF(256) ----------

        static byte[] ReedSolomonComputeDivisor(int degree)
        {
            byte[] result = new byte[degree];
            result[degree - 1] = 1;
            byte root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    result[j] = ReedSolomonMultiply(result[j], root);
                    if (j + 1 < degree) result[j] = (byte)(result[j] ^ result[j + 1]);
                }
                root = ReedSolomonMultiply(root, 0x02);
            }
            return result;
        }

        static byte[] ReedSolomonComputeRemainder(byte[] data, byte[] divisor)
        {
            byte[] result = new byte[divisor.Length];
            for (int i = 0; i < data.Length; i++)
            {
                byte factor = (byte)(data[i] ^ result[0]);
                for (int j = 0; j < result.Length - 1; j++) result[j] = result[j + 1];
                result[result.Length - 1] = 0;
                for (int j = 0; j < result.Length; j++)
                    result[j] = (byte)(result[j] ^ ReedSolomonMultiply(divisor[j], factor));
            }
            return result;
        }

        static byte ReedSolomonMultiply(byte x, byte y)
        {
            byte z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (byte)((z << 1) ^ ((z >> 7) * 0x11D));
                z = (byte)(z ^ (((y >> i) & 1) * x));
            }
            return z;
        }

        static byte[] AddEccAndInterleave(byte[] data, int ver)
        {
            int numBlocks = NumErrorCorrectionBlocksL[ver];
            int eccLen = EccCodewordsPerBlockL[ver];
            int rawCodewords = GetNumRawDataModules(ver) / 8;
            int numShortBlocks = numBlocks - rawCodewords % numBlocks;
            int shortBlockLen = rawCodewords / numBlocks; // incluye los codewords ECC

            // Los bloques cortos guardan un byte de relleno delante del ECC; se salta al entrelazar.
            byte[][] blocks = new byte[numBlocks][];
            byte[] divisor = ReedSolomonComputeDivisor(eccLen);
            int k = 0;
            for (int i = 0; i < numBlocks; i++)
            {
                int dataLen = shortBlockLen - eccLen + (i < numShortBlocks ? 0 : 1);
                byte[] dat = new byte[dataLen];
                Array.Copy(data, k, dat, 0, dataLen);
                k += dataLen;

                blocks[i] = new byte[shortBlockLen + 1];
                Array.Copy(dat, 0, blocks[i], 0, dataLen);
                byte[] ecc = ReedSolomonComputeRemainder(dat, divisor);
                Array.Copy(ecc, 0, blocks[i], blocks[i].Length - eccLen, eccLen);
            }

            byte[] result = new byte[rawCodewords];
            k = 0;
            for (int i = 0; i < blocks[0].Length; i++)
            {
                for (int j = 0; j < numBlocks; j++)
                {
                    if (i == shortBlockLen - eccLen && j < numShortBlocks) continue; // padding del bloque corto
                    result[k++] = blocks[j][i];
                }
            }
            return result;
        }

        // ---------- dibujo de patrones ----------

        static void SetFunctionModule(bool[][] modules, bool[][] function, int x, int y, bool dark)
        {
            if (x < 0 || y < 0 || x >= modules.Length || y >= modules.Length) return;
            modules[y][x] = dark;
            function[y][x] = true;
        }

        static void DrawFunctionPatterns(bool[][] modules, bool[][] function, int ver)
        {
            int size = modules.Length;
            // Lineas de sincronizacion.
            for (int i = 0; i < size; i++)
            {
                SetFunctionModule(modules, function, 6, i, i % 2 == 0);
                SetFunctionModule(modules, function, i, 6, i % 2 == 0);
            }
            // Tres localizadores con su separador blanco.
            DrawFinderPattern(modules, function, 3, 3);
            DrawFinderPattern(modules, function, size - 4, 3);
            DrawFinderPattern(modules, function, 3, size - 4);

            // Patrones de alineacion (version >= 2), excepto donde hay localizador.
            int[] pos = GetAlignmentPatternPositions(ver);
            for (int i = 0; i < pos.Length; i++)
            {
                for (int j = 0; j < pos.Length; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == pos.Length - 1) || (i == pos.Length - 1 && j == 0)) continue;
                    DrawAlignmentPattern(modules, function, pos[i], pos[j]);
                }
            }

            DrawFormatBits(modules, function, 0, ver); // valor provisional
            DrawVersion(modules, function, ver);
        }

        static void DrawFinderPattern(bool[][] modules, bool[][] function, int x, int y)
        {
            for (int dy = -4; dy <= 4; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    SetFunctionModule(modules, function, x + dx, y + dy, dist != 2 && dist != 4);
                }
            }
        }

        static void DrawAlignmentPattern(bool[][] modules, bool[][] function, int x, int y)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    SetFunctionModule(modules, function, x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        static int[] GetAlignmentPatternPositions(int ver)
        {
            if (ver == 1) return new int[0];
            int count = ver / 7 + 2;
            int step = (ver * 8 + count * 3 + 5) / (count * 4 - 4) * 2;
            int[] result = new int[count];
            result[0] = 6;
            int pos = ver * 4 + 10; // size - 7
            for (int i = count - 1; i >= 1; i--, pos -= step) result[i] = pos;
            return result;
        }

        static void DrawFormatBits(bool[][] modules, bool[][] function, int mask, int ver)
        {
            int size = modules.Length;
            int data = EccL == 0 ? 1 << 3 | mask : mask; // ECC L = 01
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = (data << 10 | rem) ^ 0x5412;

            // Primera copia alrededor del localizador superior izquierdo.
            for (int i = 0; i <= 5; i++) SetFunctionModule(modules, function, 8, i, GetBit(bits, i));
            SetFunctionModule(modules, function, 8, 7, GetBit(bits, 6));
            SetFunctionModule(modules, function, 8, 8, GetBit(bits, 7));
            SetFunctionModule(modules, function, 7, 8, GetBit(bits, 8));
            for (int i = 9; i < 15; i++) SetFunctionModule(modules, function, 14 - i, 8, GetBit(bits, i));

            // Segunda copia: fila superior derecha y columna inferior izquierda.
            for (int i = 0; i < 8; i++) SetFunctionModule(modules, function, size - 1 - i, 8, GetBit(bits, i));
            for (int i = 8; i < 15; i++) SetFunctionModule(modules, function, 8, size - 15 + i, GetBit(bits, i));
            SetFunctionModule(modules, function, 8, size - 8, true); // modulo oscuro fijo
        }

        static void DrawVersion(bool[][] modules, bool[][] function, int ver)
        {
            if (ver < 7) return;
            int size = modules.Length;
            int rem = ver;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = ver << 12 | rem;
            for (int i = 0; i < 18; i++)
            {
                int a = size - 11 + i % 3;
                int b = i / 3;
                SetFunctionModule(modules, function, a, b, GetBit(bits, i));
                SetFunctionModule(modules, function, b, a, GetBit(bits, i));
            }
        }

        static bool GetBit(int value, int index)
        {
            return ((value >> index) & 1) != 0;
        }

        static void DrawCodewords(bool[][] modules, bool[][] function, byte[] data)
        {
            int size = modules.Length;
            int i = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5; // salta la columna de sincronizacion
                for (int vert = 0; vert < size; vert++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - vert : vert;
                        if (!function[y][x] && i < data.Length * 8)
                        {
                            modules[y][x] = GetBit(data[i >> 3], 7 - (i & 7));
                            i++;
                        }
                    }
                }
            }
        }

        // ---------- mascaras y penalizacion ----------

        static void ApplyMask(bool[][] modules, bool[][] function, int mask)
        {
            int size = modules.Length;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (function[y][x]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = (x * y) % 2 + (x * y) % 3 == 0; break;
                        case 6: invert = ((x * y) % 2 + (x * y) % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + (x * y) % 3) % 2 == 0; break;
                    }
                    if (invert) modules[y][x] = !modules[y][x];
                }
            }
        }

        static int GetPenaltyScore(bool[][] modules)
        {
            int size = modules.Length;
            int result = 0;

            // Regla 1 y 2: corridas del mismo color y patrones parecidos a localizadores.
            for (int y = 0; y < size; y++)
            {
                bool runColor = false;
                int runLength = 0;
                int[] history = new int[7];
                for (int x = 0; x < size; x++)
                {
                    if (modules[y][x] == runColor)
                    {
                        runLength++;
                        if (runLength == 5) result += 3;
                        else if (runLength > 5) result++;
                    }
                    else
                    {
                        AddFinderHistory(runLength, history, size);
                        if (!runColor) result += CountFinderPatterns(history) * 40;
                        runColor = modules[y][x];
                        runLength = 1;
                    }
                }
                result += TerminateFinderRun(runColor, runLength, history, size) * 40;
            }

            for (int x = 0; x < size; x++)
            {
                bool runColor = false;
                int runLength = 0;
                int[] history = new int[7];
                for (int y = 0; y < size; y++)
                {
                    if (modules[y][x] == runColor)
                    {
                        runLength++;
                        if (runLength == 5) result += 3;
                        else if (runLength > 5) result++;
                    }
                    else
                    {
                        AddFinderHistory(runLength, history, size);
                        if (!runColor) result += CountFinderPatterns(history) * 40;
                        runColor = modules[y][x];
                        runLength = 1;
                    }
                }
                result += TerminateFinderRun(runColor, runLength, history, size) * 40;
            }

            // Regla 4: bloques 2x2 monocromos.
            for (int y = 0; y < size - 1; y++)
                for (int x = 0; x < size - 1; x++)
                {
                    bool c = modules[y][x];
                    if (c == modules[y][x + 1] && c == modules[y + 1][x] && c == modules[y + 1][x + 1]) result += 3;
                }

            // Regla 5: equilibrio de modulos oscuros (ideal 50%).
            int dark = 0;
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) if (modules[y][x]) dark++;
            int k = (Math.Abs(dark * 20 - size * size * 10) + size * size - 1) / (size * size) - 1;
            if (k < 0) k = 0;
            result += k * 10;
            return result;
        }

        static int CountFinderPatterns(int[] history)
        {
            int n = history[1];
            bool core = n > 0 && history[2] == n && history[3] == n * 3 && history[4] == n && history[5] == n;
            return (core && history[0] >= n * 4 && history[6] >= n ? 1 : 0)
                 + (core && history[6] >= n * 4 && history[0] >= n ? 1 : 0);
        }

        static int TerminateFinderRun(bool currentRunColor, int currentRunLength, int[] history, int size)
        {
            if (currentRunColor)
            {
                AddFinderHistory(currentRunLength, history, size);
                currentRunLength = 0;
            }
            AddFinderHistory(currentRunLength + size, history, size); // borde claro al final
            return CountFinderPatterns(history);
        }

        static void AddFinderHistory(int currentRunLength, int[] history, int size)
        {
            if (history[0] == 0) currentRunLength += size; // borde claro al inicio
            for (int i = history.Length - 1; i >= 1; i--) history[i] = history[i - 1];
            history[0] = currentRunLength;
        }
    }
}
