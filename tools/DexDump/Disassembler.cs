using System;
using System.Collections.Generic;
using System.IO;

namespace DexDump
{
    // Дизассемблер Dalvik: покрывает форматы, встречающиеся в реальном коде.
    // Индексный тип (string/type/field/method) выбирается по опкоду — это важно для читаемости.
    internal static class Disassembler
    {
        public static void Disassemble(DexFile dex, CodeItem code, TextWriter w)
        {
            w.WriteLine($"  registers={code.RegistersSize} ins={code.InsSize} outs={code.OutsSize} tries={code.TriesSize} insns={code.InsnsSize}");
            var insns = code.Insns;
            int pc = 0;
            while (pc < insns.Length)
            {
                int startPc = pc;
                ushort unit = insns[pc];
                int op = unit & 0xFF;

                // payload-псевдоинструкции: nop с идентификатором в старшем байте.
                if (op == 0x00 && unit != 0x0000)
                {
                    int ident = unit >> 8;
                    if (ident == 0x01) // packed-switch-payload
                    {
                        int size = insns[pc + 1];
                        w.WriteLine($"    {startPc:x4}: packed-switch-payload size={size}");
                        pc += (size * 2) + 4;
                        continue;
                    }
                    if (ident == 0x02) // sparse-switch-payload
                    {
                        int size = insns[pc + 1];
                        w.WriteLine($"    {startPc:x4}: sparse-switch-payload size={size}");
                        pc += (size * 4) + 2;
                        continue;
                    }
                    if (ident == 0x03) // fill-array-data-payload
                    {
                        int width = insns[pc + 1];
                        int size = (insns[pc + 2] | (insns[pc + 3] << 16));
                        int units = ((size * width) + 1) / 2;
                        w.WriteLine($"    {startPc:x4}: fill-array-data-payload width={width} size={size}");
                        pc += units + 4;
                        continue;
                    }
                }

                string name = OpNames.TryGetValue(op, out var n) ? n : $"op_{op:x2}";
                var info = FormatInfo(op);
                int len = info.units;
                try
                {
                    string operands = info.kind switch
                    {
                        'A' => "",                               // 10x
                        'B' => Fmt12x(insns, pc),                // 12x
                        'C' => Fmt11n(insns, pc),                // 11n
                        'D' => Fmt11x(insns, pc),                // 11x
                        'E' => Fmt10t(insns, pc),                // 10t
                        'F' => Fmt20t(insns, pc),                // 20t
                        'G' => Fmt22x(insns, pc),                // 22x
                        'H' => Fmt21t(insns, pc),                // 21t
                        'I' => Fmt21s(insns, pc),                // 21s
                        'J' => Fmt21h(insns, pc),                // 21h
                        'K' => Fmt21c(insns, pc, dex),           // 21c
                        'L' => Fmt23x(insns, pc),                // 23x
                        'M' => Fmt22b(insns, pc),                // 22b
                        'N' => Fmt22s(insns, pc),                // 22s
                        'O' => Fmt22c(insns, pc, dex),           // 22c
                        'Q' => Fmt30t(insns, pc),                // 30t
                        'R' => Fmt32x(insns, pc),                // 32x
                        'S' => Fmt31i(insns, pc),                // 31i
                        'T' => Fmt31t(insns, pc),                // 31t
                        'U' => Fmt31c(insns, pc, dex),           // 31c
                        'V' => Fmt35c(insns, pc, dex),           // 35c
                        'X' => Fmt3rc(insns, pc, dex),           // 3rc
                        'Z' => Fmt51l(insns, pc),                // 51l
                        _ => ""
                    };
                    w.WriteLine($"    {startPc:x4}: {name,-20} {operands}");
                }
                catch (Exception ex)
                {
                    w.WriteLine($"    {startPc:x4}: {name,-20} <err {ex.Message}>");
                }
                pc += len;
            }
        }

        // ------- formats -------
        private static string Fmt12x(ushort[] i, int pc) => $"v{(i[pc] >> 8) & 0xF}, v{(i[pc] >> 12) & 0xF}";
        private static string Fmt11n(ushort[] i, int pc) { int lit = (i[pc] >> 12) & 0xF; if (lit > 7) lit -= 16; return $"v{(i[pc] >> 8) & 0xF}, #{lit}"; }
        private static string Fmt11x(ushort[] i, int pc) => $"v{i[pc] >> 8}";
        private static string Fmt10t(ushort[] i, int pc) { sbyte off = (sbyte)(i[pc] >> 8); return $"{pc + off:x4}"; }
        private static string Fmt20t(ushort[] i, int pc) { short off = (short)i[pc + 1]; return $"{pc + off:x4}"; }
        private static string Fmt22x(ushort[] i, int pc) => $"v{i[pc] >> 8}, v{i[pc + 1]}";
        private static string Fmt21t(ushort[] i, int pc) { short off = (short)i[pc + 1]; return $"v{i[pc] >> 8}, {pc + off:x4}"; }
        private static string Fmt21s(ushort[] i, int pc) => $"v{i[pc] >> 8}, #{(short)i[pc + 1]}";
        private static string Fmt21h(ushort[] i, int pc) => $"v{i[pc] >> 8}, #{(short)i[pc + 1]}";
        private static string Fmt21c(ushort[] i, int pc, DexFile dex) => $"v{i[pc] >> 8}, {IdxByOp(dex, (byte)(i[pc] & 0xFF), i[pc + 1])}";
        private static string Fmt23x(ushort[] i, int pc) => $"v{i[pc] >> 8}, v{(i[pc] >> 12) & 0xF}, v{i[pc + 1]}";
        private static string Fmt22b(ushort[] i, int pc) => $"v{i[pc] >> 8}, v{i[pc + 1] & 0xFF}, #{(sbyte)(i[pc + 1] >> 8)}";
        private static string Fmt22s(ushort[] i, int pc) => $"v{i[pc] >> 8}, v{i[pc + 1] & 0xFF}, #{(short)(i[pc + 1] >> 8)}";
        private static string Fmt22c(ushort[] i, int pc, DexFile dex) => $"v{i[pc] >> 8}, v{i[pc + 1] & 0xFF}, {IdxByOp(dex, (byte)(i[pc] & 0xFF), i[pc + 1] >> 8)}";
        private static string Fmt30t(ushort[] i, int pc) { int off = (int)((uint)i[pc + 1] | ((uint)i[pc + 2] << 16)); return $"{pc + off:x4}"; }
        private static string Fmt32x(ushort[] i, int pc) => $"v{i[pc + 1]}, v{i[pc + 2]}";
        private static string Fmt31i(ushort[] i, int pc) { int lit = i[pc + 1] | (i[pc + 2] << 16); return $"v{i[pc] >> 8}, #{lit}"; }
        private static string Fmt31t(ushort[] i, int pc) { int off = (int)((uint)i[pc + 1] | ((uint)i[pc + 2] << 16)); return $"{pc + off:x4}"; }
        private static string Fmt31c(ushort[] i, int pc, DexFile dex) { int idx = i[pc + 1] | (i[pc + 2] << 16); return $"v{i[pc] >> 8}, {Str(dex, idx)}"; }
        private static string Fmt51l(ushort[] i, int pc)
        {
            long v = (long)i[pc + 1] | ((long)i[pc + 2] << 16) | ((long)i[pc + 3] << 32) | ((long)i[pc + 4] << 48);
            return $"v{i[pc] >> 8}, #{v}L";
        }

        // format 35c: A|G|op BBBB F|E|D|C
        private static string Fmt35c(ushort[] i, int pc, DexFile dex)
        {
            int a = (i[pc] >> 12) & 0xF;   // count
            int g = (i[pc] >> 8) & 0xF;    // 5th reg
            int idx = i[pc + 1];
            int regsUnit = i[pc + 2];
            int c = regsUnit & 0xF;
            int d = (regsUnit >> 4) & 0xF;
            int e = (regsUnit >> 8) & 0xF;
            int f = (regsUnit >> 12) & 0xF;

            var regs = new List<int>();
            if (a >= 1) regs.Add(c);
            if (a >= 2) regs.Add(d);
            if (a >= 3) regs.Add(e);
            if (a >= 4) regs.Add(f);
            if (a >= 5) regs.Add(g);

            var regStr = string.Join(", ", regs.ConvertAll(r => "v" + r));
            return $"{{ {regStr} }}, {IdxByOp(dex, (byte)(i[pc] & 0xFF), idx)}";
        }

        // format 3rc: AA|op BBBB CCCC
        private static string Fmt3rc(ushort[] i, int pc, DexFile dex)
        {
            int count = i[pc] >> 8;
            int first = i[pc + 2];
            int idx = i[pc + 1];
            string regStr = count == 0 ? "" : (count == 1 ? $"v{first}" : $"v{first}..v{first + count - 1}");
            return $"{{ {regStr} }}, {IdxByOp(dex, (byte)(i[pc] & 0xFF), idx)}";
        }

        // Индексный тип по опкоду.
        private static string IdxByOp(DexFile dex, byte op, int idx)
        {
            try
            {
                // method refs
                if ((op >= 0x6e && op <= 0x72) || (op >= 0x74 && op <= 0x78) || op == 0x24 || op == 0x25 ||
                    op == 0xfa || op == 0xfb || op == 0xfc || op == 0xfd)
                    return "M:" + dex.GetMethodRef((uint)idx);

                // field refs
                if ((op >= 0x52 && op <= 0x6d) || (op >= 0x90 && op <= 0xaf) || (op >= 0xd0 && op <= 0xe2) ||
                    op == 0x22)
                    return "F:" + dex.GetFieldRef((uint)idx);

                // type refs
                if (op == 0x1c || op == 0x1f || op == 0x20 || op == 0x23 || op == 0x24 || op == 0x25)
                    return "T:" + dex.GetTypeName((uint)idx);

                // const-string (0x1a), jumbo (0x1b)
                if (op == 0x1a || op == 0x1b)
                    return Str(dex, idx);

                return $"0x{idx:x4}";
            }
            catch { return $"0x{idx:x4}"; }
        }

        private static string Str(DexFile dex, int idx)
        {
            try { return "\"" + dex.GetString((uint)idx) + "\""; } catch { return null; }
        }

        private static (int units, char kind) FormatInfo(int op)
        {
            if (op >= 0x100) return FormatExtended(op);
            return op switch
            {
                // 10x (1 unit, no operands)
                0x00 => (1, 'A'), 0x0e => (1, 'A'), 0x1d => (1, 'A'), 0x1e => (1, 'A'),
                0x27 => (1, 'A'), 0x3e => (1, 'A'), 0x3f => (1, 'A'), 0x40 => (1, 'A'),
                0x41 => (1, 'A'), 0x42 => (1, 'A'), 0x43 => (1, 'A'), 0x73 => (3, 'X'),

                // 12x (1 unit)
                0x01 => (1, 'B'), 0x04 => (1, 'B'), 0x07 => (1, 'B'),
                // 11n
                0x12 => (1, 'C'),
                // 11x
                0x0a => (1, 'D'), 0x0b => (1, 'D'), 0x0c => (1, 'D'), 0x0d => (1, 'D'),
                0x0f => (1, 'D'), 0x10 => (1, 'D'), 0x11 => (1, 'D'),

                // 10t
                0x28 => (1, 'E'),
                // 20t
                0x29 => (2, 'F'),
                // 22x
                0x02 => (2, 'G'), 0x05 => (2, 'G'), 0x08 => (2, 'G'),
                // 21t
                0x38 => (2, 'H'), 0x39 => (2, 'H'), 0x3a => (2, 'H'), 0x3b => (2, 'H'),
                0x3c => (2, 'H'), 0x3d => (2, 'H'),
                // 21s
                0x13 => (2, 'I'),
                // 21h
                0x15 => (2, 'J'), 0x19 => (2, 'J'),
                // 21c
                0x1a => (2, 'K'), 0x1c => (2, 'K'), 0x1f => (2, 'K'),
                // 23x
                0x2d => (2, 'L'), 0x2e => (2, 'L'), 0x2f => (2, 'L'), 0x30 => (2, 'L'), 0x31 => (2, 'L'),
                // 22b
                0xd8 => (2, 'M'), 0xd9 => (2, 'M'), 0xda => (2, 'M'), 0xdb => (2, 'M'),
                0xdc => (2, 'M'), 0xdd => (2, 'M'), 0xde => (2, 'M'), 0xdf => (2, 'M'),
                0xe0 => (2, 'M'), 0xe1 => (2, 'M'), 0xe2 => (2, 'M'),
                // 22s
                0xd0 => (2, 'N'), 0xd1 => (2, 'N'), 0xd2 => (2, 'N'), 0xd3 => (2, 'N'),
                0xd4 => (2, 'N'), 0xd5 => (2, 'N'), 0xd6 => (2, 'N'), 0xd7 => (2, 'N'),
                // 22c (field / type)
                0x23 => (2, 'O'), 0x52 => (2, 'O'), 0x53 => (2, 'O'), 0x54 => (2, 'O'),
                0x55 => (2, 'O'), 0x56 => (2, 'O'), 0x57 => (2, 'O'), 0x58 => (2, 'O'),
                0x59 => (2, 'O'), 0x5a => (2, 'O'), 0x5b => (2, 'O'), 0x5c => (2, 'O'),
                0x5d => (2, 'O'), 0x5e => (2, 'O'), 0x5f => (2, 'O'), 0x60 => (2, 'O'),
                0x61 => (2, 'O'), 0x62 => (2, 'O'), 0x63 => (2, 'O'), 0x64 => (2, 'O'),
                0x65 => (2, 'O'), 0x66 => (2, 'O'), 0x67 => (2, 'O'), 0x68 => (2, 'O'),
                0x69 => (2, 'O'), 0x6a => (2, 'O'), 0x6b => (2, 'O'), 0x6c => (2, 'O'),
                0x6d => (2, 'O'),
                // 30t
                0x2a => (3, 'Q'),
                // 32x
                0x03 => (3, 'R'), 0x06 => (3, 'R'), 0x09 => (3, 'R'),
                // 31i
                0x14 => (3, 'S'), 0x17 => (3, 'S'),
                // 31t
                0x26 => (3, 'T'), 0x2b => (3, 'T'), 0x2c => (3, 'T'),
                // 31c
                0x1b => (3, 'U'),
                // 35c
                0x24 => (3, 'V'), 0x6e => (3, 'V'), 0x6f => (3, 'V'), 0x70 => (3, 'V'),
                0x71 => (3, 'V'), 0x72 => (3, 'V'), 0x74 => (3, 'V'), 0x75 => (3, 'V'),
                0x76 => (3, 'V'), 0x77 => (3, 'V'), 0x78 => (3, 'V'),
                // 3rc
                0x25 => (3, 'X'),
                // 51l
                0x18 => (5, 'Z'),

                // 12x (unary/convert)
                _ when op >= 0x7b && op <= 0x8f => (1, 'B'),
                // 23x (binary ops)
                _ when op >= 0x90 && op <= 0xaf => (2, 'L'),
                // 12x (binary /2addr)
                _ when op >= 0xb0 && op <= 0xcf => (1, 'B'),

                _ => (1, 'A')
            };
        }

        private static (int units, char kind) FormatExtended(int op) => op switch
        {
            _ => (3, 'V')
        };

        private static readonly Dictionary<int, string> OpNames = new()
        {
            [0x00] = "nop", [0x01] = "move", [0x02] = "move/from16", [0x03] = "move/16",
            [0x04] = "move-wide", [0x05] = "move-wide/from16", [0x06] = "move-wide/16",
            [0x07] = "move-object", [0x08] = "move-object/from16", [0x09] = "move-object/16",
            [0x0A] = "move-result", [0x0B] = "move-result-wide", [0x0C] = "move-result-object",
            [0x0D] = "move-exception", [0x0E] = "return-void", [0x0F] = "return",
            [0x10] = "return-wide", [0x11] = "return-object", [0x12] = "const/4", [0x13] = "const/16",
            [0x14] = "const", [0x15] = "const/high16", [0x16] = "const-wide/16", [0x17] = "const-wide/32",
            [0x18] = "const-wide", [0x19] = "const-wide/high16", [0x1A] = "const-string",
            [0x1B] = "const-string/jumbo", [0x1C] = "const-class", [0x1D] = "monitor-enter",
            [0x1E] = "monitor-exit", [0x1F] = "check-cast", [0x20] = "instance-of", [0x21] = "array-length",
            [0x22] = "new-instance", [0x23] = "new-array", [0x24] = "filled-new-array",
            [0x25] = "filled-new-array/range", [0x26] = "fill-array-data", [0x27] = "throw",
            [0x28] = "goto", [0x29] = "goto/16", [0x2A] = "goto/32", [0x2B] = "packed-switch",
            [0x2C] = "sparse-switch", [0x2D] = "cmpl-float", [0x2E] = "cmpg-float", [0x2F] = "cmpl-double",
            [0x30] = "cmpg-double", [0x31] = "cmp-long", [0x32] = "if-eq", [0x33] = "if-ne",
            [0x34] = "if-lt", [0x35] = "if-ge", [0x36] = "if-gt", [0x37] = "if-le", [0x38] = "if-eqz",
            [0x39] = "if-nez", [0x3A] = "if-ltz", [0x3B] = "if-gez", [0x3C] = "if-gtz", [0x3D] = "if-lez",
            [0x44] = "aget", [0x45] = "aget-wide", [0x46] = "aget-object", [0x47] = "aget-boolean",
            [0x48] = "aget-byte", [0x49] = "aget-char", [0x4A] = "aget-short", [0x4B] = "aput",
            [0x4C] = "aput-wide", [0x4D] = "aput-object", [0x4E] = "aput-boolean", [0x4F] = "aput-byte",
            [0x50] = "aput-char", [0x51] = "aput-short", [0x52] = "iget", [0x53] = "iget-wide",
            [0x54] = "iget-object", [0x55] = "iget-boolean", [0x56] = "iget-byte", [0x57] = "iget-char",
            [0x58] = "iget-short", [0x59] = "iput", [0x5A] = "iput-wide", [0x5B] = "iput-object",
            [0x5C] = "iput-boolean", [0x5D] = "iput-byte", [0x5E] = "iput-char", [0x5F] = "iput-short",
            [0x60] = "sget", [0x61] = "sget-wide", [0x62] = "sget-object", [0x63] = "sget-boolean",
            [0x64] = "sget-byte", [0x65] = "sget-char", [0x66] = "sget-short", [0x67] = "sput",
            [0x68] = "sput-wide", [0x69] = "sput-object", [0x6A] = "sput-boolean", [0x6B] = "sput-byte",
            [0x6C] = "sput-char", [0x6D] = "sput-short", [0x6E] = "invoke-virtual", [0x6F] = "invoke-super",
            [0x70] = "invoke-direct", [0x71] = "invoke-static", [0x72] = "invoke-interface",
            [0x73] = "invoke-interface/range",
            [0x74] = "invoke-virtual/range", [0x75] = "invoke-super/range", [0x76] = "invoke-direct/range",
            [0x77] = "invoke-static/range", [0x78] = "invoke-interface/range",
            [0x7B] = "neg-int", [0x7C] = "not-int", [0x7D] = "neg-long", [0x7E] = "not-long",
            [0x7F] = "neg-float", [0x80] = "neg-double", [0x81] = "int-to-long", [0x82] = "int-to-float",
            [0x83] = "int-to-double", [0x84] = "long-to-int", [0x85] = "long-to-float",
            [0x86] = "long-to-double", [0x87] = "float-to-int", [0x88] = "float-to-long",
            [0x89] = "float-to-double", [0x8A] = "double-to-int", [0x8B] = "double-to-long",
            [0x8C] = "double-to-float", [0x8D] = "int-to-byte", [0x8E] = "int-to-char", [0x8F] = "int-to-short",
            [0x90] = "add-int", [0x91] = "sub-int", [0x92] = "mul-int", [0x93] = "div-int",
            [0x94] = "rem-int", [0x95] = "and-int", [0x96] = "or-int", [0x97] = "xor-int",
            [0x98] = "shl-int", [0x99] = "shr-int", [0x9A] = "ushr-int", [0x9B] = "add-long",
            [0x9C] = "sub-long", [0x9D] = "mul-long", [0x9E] = "div-long", [0x9F] = "rem-long",
            [0xA0] = "and-long", [0xA1] = "or-long", [0xA2] = "xor-long", [0xA3] = "shl-long",
            [0xA4] = "shr-long", [0xA5] = "ushr-long", [0xA6] = "add-float", [0xA7] = "sub-float",
            [0xA8] = "mul-float", [0xA9] = "div-float", [0xAA] = "rem-float", [0xAB] = "add-double",
            [0xAC] = "sub-double", [0xAD] = "mul-double", [0xAE] = "div-double", [0xAF] = "rem-double",
            [0xB0] = "add-int/2addr", [0xB1] = "sub-int/2addr", [0xB2] = "mul-int/2addr",
            [0xB3] = "div-int/2addr", [0xB4] = "rem-int/2addr", [0xB5] = "and-int/2addr",
            [0xB6] = "or-int/2addr", [0xB7] = "xor-int/2addr", [0xB8] = "shl-int/2addr",
            [0xB9] = "shr-int/2addr", [0xBA] = "ushr-int/2addr", [0xBB] = "add-long/2addr",
            [0xBC] = "sub-long/2addr", [0xBD] = "mul-long/2addr", [0xBE] = "div-long/2addr",
            [0xBF] = "rem-long/2addr", [0xC0] = "and-long/2addr", [0xC1] = "or-long/2addr",
            [0xC2] = "xor-long/2addr", [0xC3] = "shl-long/2addr", [0xC4] = "shr-long/2addr",
            [0xC5] = "ushr-long/2addr", [0xC6] = "add-float/2addr", [0xC7] = "sub-float/2addr",
            [0xC8] = "mul-float/2addr", [0xC9] = "div-float/2addr", [0xCA] = "rem-float/2addr",
            [0xCB] = "add-double/2addr", [0xCC] = "sub-double/2addr", [0xCD] = "mul-double/2addr",
            [0xCE] = "div-double/2addr", [0xCF] = "rem-double/2addr",
            [0xD0] = "add-int/lit16", [0xD1] = "rsub-int", [0xD2] = "mul-int/lit16",
            [0xD3] = "div-int/lit16", [0xD4] = "rem-int/lit16", [0xD5] = "and-int/lit16",
            [0xD6] = "or-int/lit16", [0xD7] = "xor-int/lit16",
            [0xD8] = "add-int/lit8", [0xD9] = "rsub-int/lit8", [0xDA] = "mul-int/lit8",
            [0xDB] = "div-int/lit8", [0xDC] = "rem-int/lit8", [0xDD] = "and-int/lit8",
            [0xDE] = "or-int/lit8", [0xDF] = "xor-int/lit8", [0xE0] = "shl-int/lit8",
            [0xE1] = "shr-int/lit8", [0xE2] = "ushr-int/lit8",
            [0xFA] = "invoke-polymorphic", [0xFB] = "invoke-polymorphic/range",
            [0xFC] = "invoke-custom", [0xFD] = "invoke-custom/range",
            [0xFE] = "const-method-handle", [0xFF] = "const-method-type",
        };
    }
}
